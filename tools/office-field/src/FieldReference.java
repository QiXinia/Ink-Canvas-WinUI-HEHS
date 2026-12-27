import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.regex.Pattern;
import java.util.zip.ZipInputStream;

import org.apache.poi.hslf.usermodel.HSLFSlideShow;
import org.apache.poi.hwpf.usermodel.Range;
import org.apache.poi.poifs.filesystem.*;

/** Local-only candidate filtering and independent text extraction. Never starts desktop Office. */
public final class FieldReference {
    private static final int QUOTA = 16;
    private static final Pattern BINARY = Pattern.compile(
        ".*\\.(?:midi?|mp[234]|mov|avi|mpeg|mpg|m[4p]a|aac|flac|opus|wav|ogg|webm|wma|wmv|au|exe|dll|js|vbs|swf)$");
    private static final Pattern BLOCKED_XML = Pattern.compile(
        "<!(?:doctype|entity)|macroenabled|vbaproject|activex|application/(?:x-ms|vnd.ms-office.oleobject)|" +
        "(?:audio|video)/|/relationships/(?:audio|video|oleobject|control)|targetmode\\s*=\\s*['\"]external['\"]");
    private static final class Skip extends IOException {
        Skip(String reason) { super(reason); }
    }

    private static void checkZip(byte[] source, int depth, int[] budget) throws IOException {
        var names = new HashSet<String>();
        try (var zip = new ZipInputStream(new ByteArrayInputStream(source))) {
            for (var entry = zip.getNextEntry(); entry != null; entry = zip.getNextEntry()) {
                String name = entry.getName().toLowerCase(Locale.ROOT);
                if (name.contains("\\") || name.startsWith("/") || name.contains("../") ||
                    !names.add(name) || names.size() > 2000) throw new Skip("zip-structure");
                if (name.contains("activex") || name.contains("vbaproject") || name.contains("macros") ||
                    name.contains("oleobject") || BINARY.matcher(name).matches()) throw new Skip("active-or-media");
                byte[] bytes = zip.readNBytes(budget[0] + 1);
                if ((budget[0] -= bytes.length) < 0) throw new Skip("zip-limit");
                if (name.endsWith(".xml") || name.endsWith(".rels")) {
                    String xml = new String(bytes, StandardCharsets.UTF_8).replace("\0", "").toLowerCase(Locale.ROOT);
                    if (BLOCKED_XML.matcher(xml).find()) throw new Skip("active-or-linked");
                } else if (!entry.isDirectory() && name.contains("/embeddings/")) {
                    // OOXML charts often carry a small local workbook. Inspect it under the same budget.
                    if (depth != 0 || !name.endsWith(".xlsx")) throw new Skip("embedded-object");
                    checkZip(bytes, depth + 1, budget);
                }
            }
        }
        if (!names.contains("[content_types].xml")) throw new Skip("zip-type");
    }

    private static void checkStreams(DirectoryEntry dir, int depth) throws IOException {
        if (depth > 8) throw new Skip("ole-structure");
        for (Entry e : dir) {
            String name = e.getName().toLowerCase(Locale.ROOT);
            if (name.contains("vba") || name.contains("macro") || name.contains("encrypt") ||
                name.contains("objectpool") || name.contains("ole10native") || name.contains("audio") ||
                name.contains("sound") || BINARY.matcher(name).matches()) throw new Skip("active-ole");
            if (e instanceof DirectoryEntry child) checkStreams(child, depth + 1);
        }
    }

    private static List<String> read(String name, byte[] source) throws IOException {
        if (name.endsWith("x")) {
            checkZip(source, 0, new int[]{24_000_000});
        } else {
            try (var fs = new POIFSFileSystem(new ByteArrayInputStream(source))) {
                checkStreams(fs.getRoot(), 0);
                if (name.endsWith(".doc")) {
                    try (var input = fs.createDocumentInputStream("WordDocument")) {
                        byte[] fib = input.readNBytes(12);
                        if (fib.length != 12 || (fib[11] & 1) != 0) throw new Skip("protected-word");
                    }
                }
            }
            if (name.endsWith(".ppt")) {
                try (var deck = new HSLFSlideShow(new ByteArrayInputStream(source))) {
                    if (deck.getSoundData().length > 0 || deck.getEmbeddedObjects().length > 0) {
                        throw new Skip("sound-or-objects");
                    }
                }
            }
        }
        String mode = name.startsWith("Word6_") && name.endsWith(".doc") ? "Word6.doc" : name;
        List<String> pages = PublicOfficeReference.extract(mode, new ByteArrayInputStream(source), true);
        // WordExtractor exposes field instructions as well as their displayed result.
        if (name.endsWith(".doc")) pages = pages.stream().map(Range::stripFields).toList();
        if (pages.isEmpty() || pages.size() > 40) throw new Skip("page-limit");
        if (pages.stream().mapToInt(String::length).sum() > 200_000) throw new Skip("text-limit");
        return pages;
    }

    public static void main(String[] args) throws Exception {
        Path root = Path.of(args[0]).toRealPath();
        var lines = Files.readAllLines(root.resolve("verified.tsv"));
        if (lines.isEmpty() || lines.size() > 200) throw new IOException("Invalid corpus size");
        var decisions = new ArrayList<String>();
        var references = new ArrayList<String>();
        var seen = new HashSet<String>();
        var counts = new TreeMap<String, Integer>();
        for (String line : lines) {
            String[] cells = line.split("\t");
            String name = cells[0];
            if (cells.length != 3 || !name.matches("[\\w-]+\\.(?:docx?|pptx?)")) throw new IOException("Invalid name");
            Path file = root.resolve(name);
            if (!file.equals(file.toRealPath()) || Files.size(file) > 2_000_000) throw new IOException("Invalid path or length");
            byte[] source = Files.readAllBytes(file);
            String hash = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(source));
            if (!hash.equals(cells[1])) throw new IOException("Wrong hash for " + name);
            String format = name.substring(name.lastIndexOf('.') + 1);
            String reason;
            try {
                if (cells[2].equals("existing-content")) throw new Skip("existing-content");
                if (!seen.add(hash)) throw new Skip("duplicate");
                if (counts.getOrDefault(format, 0) >= QUOTA) throw new Skip("reserve");
                var pages = read(name, source);
                var columns = new ArrayList<>(List.of(name, hash));
                for (String page : pages) columns.add(Base64.getEncoder().encodeToString(page.getBytes(StandardCharsets.UTF_8)));
                references.add(String.join("\t", columns));
                counts.merge(format, 1, Integer::sum);
                reason = "selected";
            } catch (Skip expected) {
                reason = expected.getMessage();
            } catch (IOException | RuntimeException ex) {
                // Keep the failure without copying any text into the public manifest.
                reason = "reference-" + ex.getClass().getSimpleName();
            }
            decisions.add(String.join("\t", name, hash, reason));
            if (!reason.equals("selected") && !reason.equals("reserve")) System.out.println(name + " " + reason);
        }
        Files.write(root.resolve("screening.tsv"), decisions);
        Files.write(root.resolve("reference.tsv"), references);
        System.out.println("Selected " + counts);
    }
}
