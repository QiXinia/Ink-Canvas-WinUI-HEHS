package hehs.inkcanvas.qiqi

import java.io.File
import java.io.RandomAccessFile

/** Generated only in the isolated build. The large attachment is represented by a file hole. */
internal enum class ScreenPdfCapacityFixture(val argument: String, val pageCount: Int, val expectedBytes: Long?) {
    BYTES("bytes", 2, 200L * 1024 * 1024),
    PAGES("pages", 2000, null);

    fun label(index: Int) = "InkCanvas capacity ${argument} page ${index + 1}"

    fun write(target: File) {
        val exact = expectedBytes
        if (exact == null) {
            writeFile(target, null)
            return
        }
        var padding = exact - 4096
        repeat(4) {
            val actual = writeFile(target, padding)
            if (actual == exact) return
            padding += exact - actual
        }
        error("Could not produce the exact capacity fixture")
    }

    private fun writeFile(target: File, attachmentBytes: Long?): Long = RandomAccessFile(target, "rw").use { file ->
        val embedded = if (attachmentBytes == null) 0 else 2
        val objectCount = 3 + pageCount * 2 + embedded
        val offsets = LongArray(objectCount + 1)
        file.setLength(0)
        file.writeBytes("%PDF-1.7\n")
        file.write(byteArrayOf(0x25, 0xe2.toByte(), 0xe3.toByte(), 0xcf.toByte(), 0xd3.toByte(), 0x0a))

        fun begin(number: Int) {
            if (Thread.currentThread().isInterrupted) throw InterruptedException()
            offsets[number] = file.filePointer
            file.writeBytes("$number 0 obj\n")
        }

        fun obj(number: Int, body: String) {
            begin(number)
            file.writeBytes(body)
            file.writeBytes("\nendobj\n")
        }

        fun pageId(index: Int) = 4 + index * 2 + if (index > 0) embedded else 0
        val catalogNames = if (attachmentBytes == null) "" else
            " /Names << /EmbeddedFiles << /Names [(ignored.bin) 7 0 R] >> >>"
        obj(1, "<< /Type /Catalog /Pages 2 0 R$catalogNames >>")
        val kids = (0 until pageCount).joinToString(" ") { "${pageId(it)} 0 R" }
        obj(2, "<< /Type /Pages /Kids [$kids] /Count $pageCount /MediaBox [0 0 612 792]" +
            " /Resources << /Font << /F1 3 0 R >> >> >>")
        obj(3, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>")
        for (index in 0 until pageCount) {
            val page = pageId(index)
            if (index == 1 && attachmentBytes != null) {
                begin(6)
                file.writeBytes("<< /Type /EmbeddedFile /Length $attachmentBytes >>\nstream\n")
                file.seek(file.filePointer + attachmentBytes)
                file.writeBytes("\nendstream\nendobj\n")
                obj(7, "<< /Type /Filespec /F (ignored.bin) /EF << /F 6 0 R >> >>")
            }
            obj(page, "<< /Type /Page /Parent 2 0 R /Contents ${page + 1} 0 R >>")
            val color = if (index == pageCount - 1) "0 0.58 0.24" else "0.78 0.11 0.13"
            val content = "BT /F1 24 Tf 50 700 Td (${label(index)}) Tj ET\n" +
                "$color RG 2.5 w 50 655 m 560 655 l S\n" +
                "$color RG 0.85 w 50 640 m 530 612 l S\n"
            obj(page + 1, "<< /Length ${content.length} >>\nstream\n${content}endstream")
        }
        val xref = file.filePointer
        file.writeBytes("xref\n0 ${offsets.size}\n0000000000 65535 f \n")
        for (i in 1 until offsets.size) file.writeBytes(offsets[i].toString().padStart(10, '0') + " 00000 n \n")
        file.writeBytes("trailer\n<< /Size ${offsets.size} /Root 1 0 R >>\nstartxref\n$xref\n%%EOF\n")
        file.filePointer
    }
}
