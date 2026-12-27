import java.io.*;
import java.util.*;
import org.apache.poi.hslf.usermodel.*;

/** Offline legacy structure inventory. No slide rendering or document text output. */
public class SlideParts {
    private static int count;

    private static void inspect(HSLFShape shape, int depth) throws Exception {
        if (++count > 256 || depth > 24) throw new IOException("Excessive shape count");
        var bounds = shape.getAnchor();
        System.out.printf(Locale.ROOT, "%s%s id=%d bounds=%.2f,%.2f,%.2f,%.2f", " ".repeat(depth),
                shape.getClass().getSimpleName(), shape.getShapeId(), bounds.getX(), bounds.getY(),
                bounds.getWidth(), bounds.getHeight());
        if (shape instanceof HSLFGroupShape group) {
            System.out.println(" interior=" + group.getInteriorAnchor());
        } else if (shape instanceof HSLFPictureShape photo) {
            var data = photo.getPictureData();
            System.out.println(" " + data.getType() + " " + data.getContentType() + " length=" + data.getData().length);
        } else if (shape instanceof HSLFTextShape text) {
            var groups = new TreeMap<String, Integer>();
            for (var p : text.getTextParagraphs()) {
                String bullet = p.isBullet() ? p.getBulletFont() + ":" + Integer.toHexString(p.getBulletChar()) : "-";
                for (var r : p.getTextRuns()) {
                    String key = r.getFontFamily() + " " + r.getFontSize() + " " + bullet;
                    groups.merge(key, 1, Integer::sum);
                }
            }
            System.out.println(" " + shape.getShapeType() + " " + groups);
        } else {
            System.out.println(" " + shape.getShapeType());
        }
        if (shape instanceof HSLFGroupShape group) {
            for (var child : group.getShapes()) inspect(child, depth + 1);
        }
    }

    public static void main(String[] args) throws Exception {
        try (var ppt = new HSLFSlideShow(System.in)) {
            int index = Integer.parseInt(args[0]) - 1;
            var slide = ppt.getSlides().get(index);
            System.out.println("Dimensions " + ppt.getPageSize() + " pictures " + ppt.getPictureData().size());
            for (var shape : slide.getShapes()) inspect(shape, 0);
        }
    }
}
