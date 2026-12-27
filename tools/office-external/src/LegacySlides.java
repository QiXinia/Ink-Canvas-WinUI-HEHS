import java.awt.Color;
import java.io.*;
import java.nio.*;
import java.nio.file.*;
import java.security.MessageDigest;
import java.util.*;

import org.apache.poi.hslf.usermodel.*;
import org.apache.poi.sl.usermodel.PictureData;

/** Independent structural evidence for blank pages and DIB failures. Never used for scoring. */
public final class LegacySlides {
    private static boolean emptyPlaceholder(HSLFShape shape) {
        if (!(shape instanceof HSLFTextShape text) || !shape.isPlaceholder()) return false;
        return text.getText().isBlank() && text.getLineColor() == null &&
            (text.getFillColor() == null || Color.WHITE.equals(text.getFillColor()));
    }

    private static String picture(HSLFPictureData image) {
        if (image.getType() == PictureData.PictureType.DIB) {
            var data = ByteBuffer.wrap(image.getData()).order(ByteOrder.LITTLE_ENDIAN);
            if (data.limit() >= 30 && data.get(0) == 'B' && data.get(1) == 'M' && data.getInt(14) >= 40) {
                return "DIB-" + data.getInt(18) + "x" + data.getInt(22) + "-" + data.getShort(28) + "bpp";
            }
        }
        return image.getType().name();
    }

    public static void main(String[] args) throws Exception {
        var root = Path.of(args[0]).toRealPath();
        for (var row : Files.readAllLines(root.resolve("reference.tsv"))) {
            var fields = row.split("\t", 3);
            var name = fields[0];
            if (!name.endsWith(".ppt")) continue;
            var file = root.resolve(name);
            if (!name.matches("[\\w-]+\\.ppt") || !file.equals(file.toRealPath()) || Files.size(file) > 2_000_000) {
                throw new IOException("Unexpected path");
            }
            byte[] data = Files.readAllBytes(file);
            String hash = HexFormat.of().formatHex(MessageDigest.getInstance("SHA-256").digest(data));
            if (!hash.equals(fields[1])) throw new IOException("Changed document " + name);
            try (var deck = new HSLFSlideShow(new ByteArrayInputStream(data))) {
                var images = new TreeMap<String, Integer>();
                for (var image : deck.getPictureData()) images.merge(picture(image), 1, Integer::sum);
                System.out.println(name + " picture resources " + images);
                for (var slide : deck.getSlides()) {
                    var shapes = slide.getShapes();
                    var master = slide.getMasterSheet();
                    var footer = slide.getHeadersFooters();
                    var background = slide.getBackground();
                    System.out.printf(Locale.ROOT,
                        "Page %d shapes=%d emptyPlaceholders=%d masterNonPlaceholders=%d whiteBackground=%b footer=%b%n",
                        slide.getSlideNumber(), shapes.size(), shapes.stream().filter(LegacySlides::emptyPlaceholder).count(),
                        master == null ? 0 : master.getShapes().stream().filter(s -> !s.isPlaceholder()).count(),
                        background != null && Color.WHITE.equals(background.getFill().getForegroundColor()),
                        footer.isDateTimeVisible() || footer.isFooterVisible() || footer.isSlideNumberVisible());
                }
            }
        }
    }
}
