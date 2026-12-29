using System.Text.Json;

if (args is ["--read-android-pdf" or "--read-harmony-pdf" or "--read-organized-pdf", var mobilePdf])
{
    var platform = args[0] == "--read-harmony-pdf" ? "HarmonyOS" : "Android";
    try { await FileInterop.CheckMobilePdfAsync(mobilePdf, platform, organized: args[0] == "--read-organized-pdf"); }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL {platform} PDF: {error.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args is ["--verify-office-ink", var officePdf, var count] &&
    int.TryParse(count, out var pages) && pages is >= 1 and <= 40)
{
    try { await FileInterop.CheckOfficeInkAsync(officePdf, pages); }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL Office PDF: {error.Message}");
        Environment.ExitCode = 1;
    }
    return;
}

if (args is ["--verify-formula-boards", var folder, var casesFile])
{
    await FormulaInterop.RunAsync(folder, casesFile);
    return;
}

if (args is ["--slide-interop", "write" or "verify", var slideDirectory, var slideFixture])
{
    await EnbInterop.RunAsync(args[1], slideDirectory, slideFixture);
    return;
}

if (args is ["--file-interop", "write" or "read", var fixtureDirectory])
{
    await FileInterop.RunAsync(args[1], fixtureDirectory);
    return;
}

var outDir = "parity/vectors";
for (var i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--out")
    {
        outDir = args[i + 1];
    }
}

Directory.CreateDirectory(outDir);
InkColorVectors.Write(outDir);
StrokeAttributesVectors.Write(outDir);
TaperVectors.Write(outDir);
GeometryVectors.Write(outDir);
TransformVectors.Write(outDir);
SettingsVectors.Write(outDir);
ShapeVectors.Write(outDir);
MiscVectors.Write(outDir);
PersistenceVectors.Write(outDir);
InkCoreVectors.Write(outDir);
ControllerVectors.Write(outDir);
BoardVectors.Write(outDir);
AnalyticVectors.Write(outDir);
Console.WriteLine($"vectors written to {outDir}");
