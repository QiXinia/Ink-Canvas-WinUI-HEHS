import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.HexFormat;
import org.apache.poi.hwpf.HWPFDocument;
import org.apache.poi.xwpf.usermodel.XWPFDocument;

/** Compare a cached authoring page count, when provided, with the published PDF. Never reflow text here. */
public final class WordPageCount {
    private static int cached(byte[] data, boolean modern) throws Exception {
        try (var input = new ByteArrayInputStream(data)) {
            if (modern) {
                try (var document = new XWPFDocument(input)) {
                    return document.getProperties().getExtendedProperties().getPages();
                }
            }
            try (var document = new HWPFDocument(input)) {
                var summary = document.getSummaryInformation();
                return summary == null ? 0 : summary.getPageCount();
            }
        }
    }

    public static void main(String[] args) throws Exception {
        var root = Path.of(args[0]).toRealPath();
        for (String row : Files.readAllLines(root.resolve("screening.tsv"))) {
            String[] fields = row.split("\t");
            if (!"selected".equals(fields[2]) || !fields[0].matches("[a-z0-9-]+\\.docx?")) continue;
            var path = root.resolve(fields[0]);
            if (!path.toRealPath().equals(path) || Files.size(path) > 2_000_000) throw new IOException("Invalid input");
            var data = Files.readAllBytes(path);
            var hash = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(data));
            if (!hash.equals(fields[1])) throw new IOException("Source changed");
            int pages = cached(data, fields[0].endsWith("x"));
            System.out.println(fields[0] + "\t" + hash + "\t" + pages);
        }
    }
}
