using System.Text.Json;
using InkCanvas.Features.Board;
using InkCanvas.Features.Board.AiObjects;
using InkCanvas.Ink.Rendering;

// The Kotlin and ArkTS drivers supply these boards. Use the actual Windows
// editor and pack writer, then hand the changed file back to both clients.
internal static class FormulaInterop
{
    public static async Task RunAsync(string directory, string casesFile)
    {
        using var spec = JsonDocument.Parse(await File.ReadAllBytesAsync(casesFile));
        static string RequiredString(JsonElement sample, string key) =>
            sample.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing formula " + key);
        var samples = spec.RootElement.GetProperty("cases").EnumerateArray()
            .ToDictionary(v => RequiredString(v, "id"), v => RequiredString(v, "latex"));
        string prefix = new string('x', 4095) + "😀";
        string editable = prefix + new string('z', 15903);
        string oversized = prefix + new string('y', 15902) + "😀";
        if (editable.Length != BoardFormulaObject.MaxEditableLength || oversized.Length != editable.Length + 1)
            throw new InvalidDataException("Formula editing limits changed");
        string[] names = ["harmony-formulas", "android-from-harmony-formulas",
            "harmony-from-android-formulas", "windows-from-harmony-android-formulas"];
        string[] mainKeys = ["quadratic", "matrix", "matrix", "trig"];
        for (int step = 0; step < names.Length; step++)
        {
            var board = new BoardService();
            try
            {
                string name = names[step];
                await board.LoadBoardAsync(Path.Combine(directory, name + ".icink"));
                var main = board.CurrentFormulaObjects;
                var side = board.SideBoard?.CurrentFormulaObjects;
                if (main.Count != 3 || side?.Count != (step == 0 ? 2 : 3))
                    throw new InvalidDataException(name + " lost main or side formulas");
                string[] expected = [samples[mainKeys[step]], editable, samples["unknown"], samples["cube-root"],
                    oversized, samples[step == 1 ? "ratio" : "root"]];
                int i = 0;
                foreach (var formula in main.Concat(side))
                {
                    if (formula.Latex != expected[i] || formula.Id != Guid.Parse($"10000000-0000-4000-8000-{i + 1:000000000000}"))
                        throw new InvalidDataException(name + " changed formula " + (i + 1));
                    var layout = FormulaLayout.Create(formula.Latex, (float)formula.FontSize, out _);
                    if ((layout is null) != (i is 1 or 4))
                        throw new InvalidDataException(name + " unexpected formula fallback " + (i + 1));
                    i++;
                }
                var target = main[0];
                if (target.GroupId != "lesson-a" || target.FontSize != (step == 0 ? 32 : 42) ||
                    target.Instruction != "求根" || target.Source != "ai" || target.CreatedAt != 1700000000001L ||
                    target.TransformMatrix is null || !target.TransformMatrix.SequenceEqual(new float[] { 0, 1, -1, 0, 288, 24 }))
                    throw new InvalidDataException(name + " changed the formula properties");
                if (step == 2)
                {
                    if (!board.UpdateAiObject(target, next => next.Latex = samples["trig"], "Edit formula") ||
                        !board.Current.History.Undo() || target.Latex != samples["matrix"] ||
                        !board.Current.History.Redo() || target.Latex != samples["trig"])
                        throw new InvalidDataException("Windows formula history mismatch");
                    await board.SaveRecoveryAsync(Path.Combine(directory, names[3] + ".icink"));
                }
                Console.WriteLine($"PASS Windows verified {name} + {i} formulas");
            }
            finally
            {
                foreach (var page in board.DocumentPages) page.Dispose();
            }
        }
    }
}
