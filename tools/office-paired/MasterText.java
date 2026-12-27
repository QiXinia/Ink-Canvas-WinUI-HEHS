import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Base64;
import java.util.HexFormat;
import org.apache.poi.hslf.usermodel.*;

/** Read static, non-placeholder master labels for edition matching only. The PDF stays unaltered. */
public final class MasterText {
    private static void labels(Iterable<HSLFShape> shapes, StringBuilder result) {
        for (var shape : shapes) {
            if (shape instanceof HSLFTextShape text && !text.isPlaceholder()) result.append(text.getText()).append('\n');
            if (shape instanceof HSLFGroupShape group) labels(group, result);
        }
    }

    public static void main(String[] args) throws Exception {
        var dir = Path.of(args[0]).toRealPath();
        var lines = new ArrayList<String>();
        for (String row : Files.readAllLines(dir.resolve("screening.tsv"))) {
            String[] cells = row.split("\t");
            if (!"selected".equals(cells[2]) || !cells[0].matches("[\\w-]+\\.ppt")) continue;
            var path = dir.resolve(cells[0]);
            if (!path.equals(path.toRealPath()) || Files.size(path) > 2_000_000) throw new IOException("Invalid PPT");
            var data = Files.readAllBytes(path);
            var hash = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(data));
            if (!hash.equals(cells[1])) throw new IOException("File changed");
            var cols = new ArrayList<String>();
            cols.add(cells[0]);
            try (var ppt = new HSLFSlideShow(new java.io.ByteArrayInputStream(data))) {
                for (var slide : ppt.getSlides()) {
                    var labels = new StringBuilder();
                    HSLFMasterSheet master = slide.getMasterSheet();
                    for (int i = 0; master != null && i < 2; i++) {
                        labels(master, labels);
                        HSLFMasterSheet next = master.getMasterSheet();
                        if (master == next) break;
                        master = next;
                    }
                    cols.add(Base64.getEncoder().encodeToString(labels.toString().getBytes(StandardCharsets.UTF_8)));
                }
            }
            lines.add(String.join("\t", cols));
        }
        Files.write(dir.resolve("masters.tsv"), lines);
    }
}
