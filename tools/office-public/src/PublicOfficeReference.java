import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.security.MessageDigest;
import java.util.*;

import org.w3c.dom.Node;
import org.apache.poi.hwpf.extractor.Word6Extractor;
import org.apache.poi.hwpf.extractor.WordExtractor;
import org.apache.poi.sl.usermodel.*;
import org.apache.poi.xwpf.usermodel.*;

/** A second implementation extracts body text and slide counts. Never invokes desktop Office. */
public final class PublicOfficeReference {
    // XWPFParagraph.getText() injects debug markers such as "[footnoteRef:1]" that are
    // not printed by Word. Read visible runs and the note bodies separately.
    private static void visible(Node item, StringBuilder text, boolean singleBranch) {
        String name = item.getLocalName();
        if ("del".equals(name) || "instrText".equals(name) || "moveFrom".equals(name)) return;
        // A drawing and its VML compatibility fallback are alternatives, never two printed shapes.
        if (singleBranch && "AlternateContent".equals(name)) {
            Node fallback = null;
            for (Node child = item.getFirstChild(); child != null; child = child.getNextSibling()) {
                if ("Choice".equals(child.getLocalName())) { visible(child, text, true); return; }
                if ("Fallback".equals(child.getLocalName())) fallback = child;
            }
            if (fallback != null) visible(fallback, text, true);
            return;
        }
        if ("t".equals(name) && item.getFirstChild() != null) {
            text.append(item.getFirstChild().getNodeValue());
            return;
        }
        for (Node child = item.getFirstChild(); child != null; child = child.getNextSibling()) visible(child, text, singleBranch);
    }

    private static void body(IBody body, StringBuilder text, boolean singleBranch) {
        for (IBodyElement block : body.getBodyElements()) {
            if (block instanceof XWPFParagraph p) {
                visible(p.getCTP().getDomNode(), text, singleBranch);
                text.append('\n');
            }
            if (block instanceof XWPFTable table) {
                for (var row : table.getRows())
                    for (var cell : row.getTableCells()) body(cell, text, singleBranch);
            }
        }
    }

    private static void shapes(List<?> items, StringBuilder text) {
        for (Object item : items) {
            if (item instanceof TextShape<?, ?> t) text.append(t.getText()).append('\n');
            else if (item instanceof GroupShape<?, ?> g) shapes(g.getShapes(), text);
            else if (item instanceof TableShape<?, ?> table) {
                for (int r = 0; r < table.getNumberOfRows(); r++)
                    for (int c = 0; c < table.getNumberOfColumns(); c++) {
                        var cell = table.getCell(r, c);
                        if (cell != null) text.append(cell.getText()).append('\n');
                    }
            }
        }
    }

    // Also used by the independent field check, without changing the original sample manifest.
    static List<String> extract(String name, InputStream stream, boolean singleBranch) throws IOException {
        if (name.endsWith(".docx")) {
            try (var doc = new XWPFDocument(stream)) {
                var text = new StringBuilder();
                body(doc, text, singleBranch);
                for (var note : doc.getFootnotes()) body(note, text, singleBranch);
                for (var note : doc.getEndnotes()) body(note, text, singleBranch);
                return List.of(text.toString());
            }
        }
        if (name.endsWith(".doc")) {
            if (name.equals("Word6.doc") || name.equals("Word95.doc")) {
                try (var doc = new Word6Extractor(stream)) {
                    return List.of(doc.getText());
                }
            }
            try (var doc = new WordExtractor(stream)) {
                return List.of(String.join("\n", doc.getParagraphText()));
            }
        }
        try (var deck = SlideShowFactory.create(stream)) {
            var pages = new ArrayList<String>();
            for (var slide : deck.getSlides()) {
                var text = new StringBuilder();
                shapes(slide.getShapes(), text);
                pages.add(text.toString());
            }
            return pages;
        }
    }

    public static void main(String[] args) throws Exception {
        Path dir = Path.of(args[0]).toRealPath();
        var lines = Files.readAllLines(dir.resolve("verified.tsv"));
        if (lines.size() != 24) throw new IOException("Incomplete sample set");
        var rows = new ArrayList<String>();
        for (String line : lines) {
            String[] cells = line.split("\t");
            String name = cells[0];
            if (!name.matches("[\\w-]+\\.(?:docx?|pptx?)")) throw new IOException("Unexpected name");
            var path = dir.resolve(name);
            if (!path.equals(path.toRealPath()) || Files.size(path) > 2_000_000) throw new IOException("Unexpected file");
            byte[] data = Files.readAllBytes(path);
            String hash = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(data));
            if (!hash.equals(cells[1])) throw new IOException("Changed file " + name);
            var pages = extract(name, new ByteArrayInputStream(data), false);
            var columns = new ArrayList<>(List.of(name, hash));
            for (String body : pages) {
                if (body.length() > 200_000) throw new IOException("Unexpected text size");
                columns.add(Base64.getEncoder().encodeToString(body.getBytes(StandardCharsets.UTF_8)));
            }
            rows.add(String.join("\t", columns));
            System.out.println(name + " blocks=" + pages.size() + " chars=" + pages.stream().mapToInt(String::length).sum());
        }
        Files.write(dir.resolve("reference.tsv"), rows);
    }
}
