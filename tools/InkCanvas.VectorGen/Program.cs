using System.Text.Json;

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
