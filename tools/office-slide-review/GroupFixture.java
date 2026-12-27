import java.awt.Color;
import java.awt.Dimension;
import java.awt.geom.Rectangle2D;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import org.apache.poi.hslf.usermodel.*;
import org.apache.poi.sl.usermodel.ShapeType;

/** A synthetic hierarchy with nonzero child origins and different scales on each axis. */
public final class GroupFixture {
    static Rectangle2D box(double x, double y, double width, double height) {
        return new Rectangle2D.Double(x, y, width, height);
    }

    static void block(HSLFGroupShape group, ShapeType type, Rectangle2D bounds, Color color) {
        var item = new HSLFAutoShape(type, group);
        item.setAnchor(bounds);
        item.setFillColor(color);
        item.setLineColor(Color.BLACK);
        group.addShape(item);
    }

    static void reversedMaster(HSLFSlideMaster master) {
        var xml = ("<a:clrMap xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" " +
            "bg1=\"dk1\" tx1=\"lt1\" bg2=\"dk2\" tx2=\"lt2\" accent1=\"accent1\" accent2=\"accent2\" " +
            "accent3=\"accent3\" accent4=\"accent4\" accent5=\"accent5\" accent6=\"accent6\" " +
            "hlink=\"hlink\" folHlink=\"folHlink\"/>").getBytes(StandardCharsets.UTF_8);
        var data = ByteBuffer.allocate(8 + xml.length).order(ByteOrder.LITTLE_ENDIAN);
        data.putShort((short) 0).putShort((short) 1039).putInt(xml.length).put(xml);
        master.getSheetContainer().appendChildRecord(
            org.apache.poi.hslf.record.Record.buildRecordAtOffset(data.array(), 0));
    }

    public static void main(String[] args) throws Exception {
        try (var ppt = new HSLFSlideShow()) {
            ppt.setPageSize(new Dimension(720, 540));
            var slide = ppt.createSlide();
            var heading = slide.createTextBox();
            heading.setAnchor(box(40, 24, 600, 62));
            heading.setText("Local coordinates");
            var group = slide.createGroup();
            group.setAnchor(box(120, 90, 480, 360));
            group.setInteriorAnchor(box(35, 60, 240, 180));
            block(group, ShapeType.RECT, box(35, 60, 240, 180), new Color(224, 236, 247));
            var inset = group.createGroup();
            inset.setAnchor(box(90, 115, 160, 94));
            inset.setInteriorAnchor(box(80, 20, 320, 94));
            block(inset, ShapeType.ELLIPSE, box(80, 20, 120, 60), Color.GREEN);
            var row = inset.createGroup();
            row.setAnchor(box(235, 40, 140, 60));
            row.setInteriorAnchor(box(5, 15, 140, 60));
            for (int i = 0; i < 5; i++) {
                block(row, ShapeType.ROUND_RECT, box(5 + 28 * i, 15, 20, 60), Color.BLUE);
            }
            var label = inset.createTextBox();
            label.setAnchor(box(115, 85, 80, 20));
            label.setText("Nested");
            reversedMaster(ppt.getSlideMasters().get(0));
            ppt.write(System.out);
        }
    }
}
