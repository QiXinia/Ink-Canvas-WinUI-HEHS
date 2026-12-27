import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.security.MessageDigest;
import java.util.*;
import java.util.regex.Pattern;
import java.util.zip.ZipInputStream;

import org.apache.poi.hslf.record.InteractiveInfoAtom;
import org.apache.poi.hslf.record.Record;
import org.apache.poi.hslf.usermodel.HSLFSlideShow;
import org.apache.poi.hwpf.usermodel.Range;
import org.apache.poi.poifs.filesystem.*;

/** Offline, static intake checks. Exclusions are fixed before any rendering results exist. */
public final class ExternalReference {
    private static final Pattern ACTIVE_PATH = Pattern.compile(
        "activex|vba|macros?|/embeddings/|oleobject|objectpool|ole10native|encrypt|audio|sound|video|" +
        "\\.(?:js|vbs|exe|dll|swf|mp[234]|mov|midi?|wav|webm|aac|flac|opus|wma|wmv|ogg|avi|au)$");
    private static final Pattern ACTIVE_XML = Pattern.compile(
        "<!(?:doctype|entity)|macroenabled|vbaproject|activex|(?:audio|video)/|targetmode\\s*=\\s*['\"]external|" +
        "/relationships/(?:audio|video|oleobject|control|package)|ppaction://(?:macro|program|ole|hlinkfile)|" +
        "<(?:[a-z0-9]+:)?(?:object|altchunk|control|audiofile|videofile|snd)\\b");
    private static final Pattern LINK_FIELD = Pattern.compile(
        "\\b(?:DDEAUTO|DDE|INCLUDETEXT|INCLUDEPICTURE|HYPERLINK|MACROBUTTON)\\b", Pattern.CASE_INSENSITIVE);
    private static final Pattern CONTACT = Pattern.compile(
        "(?:[a-zA-Z0-9_.-]{1,60}@(?:[a-zA-Z0-9-]{1,62}\\.)+[a-zA-Z]{2,10}\\b|mailto:|tel:\\+?\\d)");
    private static final class Exclusion extends IOException {
        Exclusion(String status) { super(status); }
    }

    private static void checkPackage(byte[] data) throws IOException {
        try (var zip = new ZipInputStream(new ByteArrayInputStream(data))) {
            Set<String> names = new HashSet<>();
            int budget = 24_000_000;
            for (var entry = zip.getNextEntry(); entry != null; entry = zip.getNextEntry()) {
                String name = entry.getName().toLowerCase(Locale.ROOT);
                if (!names.add(name) || name.contains("../") || name.startsWith("/") ||
                    name.contains("\\") || names.size() > 2000) throw new Exclusion("zip-structure");
                if (ACTIVE_PATH.matcher(name).find()) throw new Exclusion("active-part");
                byte[] bytes = zip.readNBytes(budget + 1);
                budget -= bytes.length;
                if (budget < 0) throw new Exclusion("zip-limit");
                if (name.endsWith(".rels") || name.endsWith(".xml") || name.endsWith(".svg")) {
                    String xml = new String(bytes, StandardCharsets.UTF_8).replace("\0", "").toLowerCase(Locale.ROOT);
                    if (ACTIVE_XML.matcher(xml).find()) throw new Exclusion("active-or-linked");
                    if (name.endsWith(".svg") && (xml.contains("<script") || xml.contains("xlink:href="))) {
                        throw new Exclusion("linked-svg");
                    }
                    if (name.startsWith("word/") && xml.contains("instrtext") && LINK_FIELD.matcher(xml).find()) {
                        throw new Exclusion("linked-field");
                    }
                }
            }
            if (!names.contains("[content_types].xml")) throw new Exclusion("not-ooxml");
        }
    }

    private static void checkStreams(DirectoryEntry dir, int depth) throws IOException {
        if (depth > 8) throw new Exclusion("ole-depth");
        for (Entry e : dir) {
            if (ACTIVE_PATH.matcher(e.getName().toLowerCase(Locale.ROOT)).find()) throw new Exclusion("active-ole");
            if (e instanceof DirectoryEntry sub) checkStreams(sub, depth + 1);
        }
    }

    private static void checkRecords(Record[] records, int depth) throws IOException {
        if (records == null) return;
        if (depth > 40) throw new Exclusion("slide-depth");
        for (var rec : records) {
            if (rec == null) continue;
            String type = rec.getClass().getSimpleName().toLowerCase(Locale.ROOT);
            if (type.startsWith("exhyperlink") || type.startsWith("exembed") || type.startsWith("exoleobj") ||
                type.startsWith("exvideo") || type.startsWith("exmedia") || type.startsWith("exaudi")) {
                throw new Exclusion("linked-or-embedded");
            }
            if (rec instanceof InteractiveInfoAtom action && action.getAction() != InteractiveInfoAtom.ACTION_NONE) {
                throw new Exclusion("slide-action");
            }
            checkRecords(rec.getChildRecords(), depth + 1);
        }
    }

    private static void checkBinary(byte[] bytes, boolean word) throws IOException {
        try (var file = new POIFSFileSystem(new ByteArrayInputStream(bytes))) {
            checkStreams(file.getRoot(), 0);
            if (word) {
                try (var stream = file.createDocumentInputStream("WordDocument")) {
                    byte[] header = stream.readNBytes(12);
                    if (header.length != 12 || (header[11] & 1) != 0) throw new Exclusion("protected-word");
                }
                if (LINK_FIELD.matcher(new String(bytes, StandardCharsets.ISO_8859_1).replace("\0", "")).find()) {
                    throw new Exclusion("linked-field");
                }
            }
        }
        if (!word) {
            try (var deck = new HSLFSlideShow(new ByteArrayInputStream(bytes))) {
                if (deck.getSoundData().length > 0 || deck.getEmbeddedObjects().length > 0) {
                    throw new Exclusion("sound-or-objects");
                }
                checkRecords(deck.getSlideShowImpl().getRecords(), 0);
            }
        }
    }

    private static List<String> text(String name, byte[] bytes) throws IOException {
        if (name.endsWith("x")) checkPackage(bytes);
        else checkBinary(bytes, name.endsWith(".doc"));
        var pages = PublicOfficeReference.extract(name, new ByteArrayInputStream(bytes), true);
        if (name.endsWith(".doc")) pages = pages.stream().map(Range::stripFields).toList();
        if (pages.isEmpty() || pages.size() > 40) throw new Exclusion("page-count-" + pages.size());
        if (pages.stream().mapToInt(String::length).sum() > 200_000) throw new Exclusion("text-limit");
        if (pages.stream().anyMatch(s -> CONTACT.matcher(s).find())) throw new Exclusion("contact");
        return pages;
    }

    public static void main(String[] args) throws Exception {
        Path root = Path.of(args[0]).toRealPath();
        var input = Files.readAllLines(root.resolve("verified.tsv"));
        if (input.isEmpty() || input.size() > 100) throw new IOException("Unexpected corpus size");
        var decisions = new ArrayList<String>();
        var reference = new ArrayList<String>();
        var seen = new HashSet<String>();
        var counts = new TreeMap<String, Integer>();
        for (var line : input) {
            String[] fields = line.split("\t");
            if (fields.length != 3 || !fields[0].matches("[\\w-]+\\.(?:docx?|pptx?)") ||
                !fields[1].matches("[a-f0-9]{64}")) throw new IOException("Invalid intake data");
            String name = fields[0], hash = fields[1], status = fields[2];
            if (status.equals("screen")) {
                var path = root.resolve(name);
                if (!path.equals(path.toRealPath()) || Files.size(path) > 2_000_000 || !seen.add(hash)) {
                    throw new IOException("Unexpected path, size or duplicate");
                }
                byte[] bytes = Files.readAllBytes(path);
                if (!hash.equals(HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(bytes)))) {
                    throw new IOException("Input changed " + name);
                }
                try {
                    var pages = text(name, bytes);
                    var columns = new ArrayList<>(List.of(name, hash));
                    for (var page : pages) columns.add(Base64.getEncoder().encodeToString(page.getBytes(StandardCharsets.UTF_8)));
                    reference.add(String.join("\t", columns));
                    counts.merge(name.substring(name.lastIndexOf('.') + 1), 1, Integer::sum);
                    status = "selected";
                } catch (Exclusion skip) {
                    status = skip.getMessage();
                } catch (IOException | RuntimeException ex) {
                    status = "reference-" + ex.getClass().getSimpleName();
                }
            }
            if (!status.equals("selected")) System.out.println(name + " " + status);
            decisions.add(String.join("\t", name, hash, status));
        }
        Files.write(root.resolve("screening.tsv"), decisions);
        Files.write(root.resolve("reference.tsv"), reference);
        System.out.println("Qualified " + counts);
    }
}
