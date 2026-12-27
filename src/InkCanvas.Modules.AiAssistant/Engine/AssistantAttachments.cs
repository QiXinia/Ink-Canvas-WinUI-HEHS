using System.Text;
using System.Runtime.InteropServices.WindowsRuntime;
using InkCanvas.Core.Localization;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace InkCanvas.Modules.AiAssistant;

public static class AssistantAttachments
{
    public static bool IsImagePath(string path) => new[] { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff" }
        .Contains(System.IO.Path.GetExtension(path).ToLowerInvariant());

    public static async Task<AssistantAttachment> FromPathAsync(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        if (!IsImagePath(path)) return new() { Path = path };
        var file = new FileInfo(path);
        if (file.Length > 32 * 1024 * 1024) throw new InvalidDataException(Loc.T("modules.ai.attachments.imageTooLarge"));
        return await FromImageAsync(await File.ReadAllBytesAsync(path), file.Name);
    }

    public static async Task<AssistantAttachment> FromImageAsync(byte[] bytes, string name)
    {
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(bytes.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        double scale = Math.Min(1, 2048d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        using var image = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
            new BitmapTransform { ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)), ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)) },
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        using var output = new InMemoryRandomAccessStream();
        var properties = new BitmapPropertySet { ["ImageQuality"] = new BitmapTypedValue(.8f, Windows.Foundation.PropertyType.Single) };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, properties);
        encoder.SetSoftwareBitmap(image);
        await encoder.FlushAsync();
        output.Seek(0);
        using var reader = new DataReader(output.GetInputStreamAt(0));
        await reader.LoadAsync((uint)output.Size);
        var compressed = new byte[checked((int)output.Size)];
        reader.ReadBytes(compressed);
        return new() { Label = name, Image = "data:image/jpeg;base64," + Convert.ToBase64String(compressed) };
    }

    public static async Task<string> ReadTextAsync(string path, CancellationToken token)
    {
        var file = new FileInfo(path);
        if (!file.Exists) throw new FileNotFoundException(Loc.T("modules.ai.attachments.movedOrDeleted"), path);
        if (file.Length > 20 * 1024 * 1024) throw new InvalidDataException(Loc.T("modules.ai.attachments.fileTooLarge"));
        string extension = file.Extension.ToLowerInvariant();
        if (extension is ".docx" or ".pptx" or ".ppsx" or ".xlsx" or ".odt")
            return await Task.Run(() => OfficeAttachmentText.Read(path, extension, token), token);
        if (!new[] { ".txt", ".md", ".csv", ".json", ".xml", ".html", ".htm", ".log", ".cs", ".py", ".js", ".ts", ".yaml", ".yml", ".tex" }.Contains(extension)) return "";
        if (file.Length > 400000) throw new InvalidDataException(Loc.T("modules.ai.attachments.textFileLong"));
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(token);
    }

    internal static async Task<(uint PageCount, byte[] Image)> ReadPdfPageAsync(string path, int? pageNumber, CancellationToken token)
    {
        var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path).AsTask(token);
        var pdf = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file).AsTask(token);
        if (pageNumber is not { } number) return (pdf.PageCount, null);
        if (number < 1 || (uint)number > pdf.PageCount) throw new ArgumentOutOfRangeException(nameof(pageNumber), Loc.T("modules.ai.attachments.pdfPageMissing"));
        using var page = pdf.GetPage((uint)number - 1);
        double scale = Math.Min(2, 1440 / Math.Max(1, Math.Max(page.Size.Width, page.Size.Height)));
        using var stream = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions
        {
            DestinationWidth = Math.Max(1, (uint)(page.Size.Width * scale)),
            DestinationHeight = Math.Max(1, (uint)(page.Size.Height * scale)),
            BitmapEncoderId = BitmapEncoder.PngEncoderId,
        }).AsTask(token);
        using var reader = new DataReader(stream.GetInputStreamAt(0));
        await reader.LoadAsync((uint)stream.Size).AsTask(token);
        var bytes = new byte[checked((int)stream.Size)];
        reader.ReadBytes(bytes);
        return (pdf.PageCount, bytes);
    }
}
