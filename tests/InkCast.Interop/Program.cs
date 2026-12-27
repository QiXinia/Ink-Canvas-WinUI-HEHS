using System.Numerics;
using System.Net;
using System.Text;
using InkCanvas.Core.Ink;
using InkCanvas.Modules.InkCast;
using QRCoder;

if (args is ["serve", var mode, var source, var destination])
{
    // The parent probe uses anonymous pipes. Pairing secrets never go on the command line,
    // to a terminal, to a log, or into the fixture directory.
    bool scan = mode is "scanPush" or "scanPull" or "scanPages";
    if (scan) mode = mode == "scanPages" ? "pages" : mode == "scanPush" ? "push" : "pull";
    if (!Console.IsOutputRedirected || !Console.IsInputRedirected || mode is not ("push" or "pull" or "pages"))
        throw new InvalidOperationException();
    using var channel = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
    using var replies = new StreamReader(Console.OpenStandardInput(), Encoding.ASCII);
    var outgoing = mode == "pull" ? InkAction.Parse(File.ReadAllBytes(source)) : null;
    int page = 2;
    Task<InkCastPageState> Navigate(int step, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        page = Math.Clamp(page + step, 1, 3);
        return Task.FromResult(new InkCastPageState(page, 3, false));
    }
    using var session = new InkCastSession(IPAddress.Loopback, outgoing, TimeSpan.FromSeconds(30),
        pages: mode == "pages" ? Navigate : null);
    if (scan)
    {
        using var code = QRCodeGenerator.GenerateQrCode(session.Ticket, QRCodeGenerator.ECCLevel.M);
        var cells = code.ModuleMatrix;
        byte[] grid = new byte[cells.Count * cells.Count];
        for (int y = 0; y < cells.Count; y++)
        for (int x = 0; x < cells.Count; x++)
            grid[y * cells.Count + x] = cells[y][x] ? (byte)0 : (byte)255;
        await channel.WriteLineAsync(Convert.ToBase64String(grid));
    }
    else await channel.WriteLineAsync(session.Ticket);
    var incoming = await session.ExchangeAsync(async (peer, token) =>
    {
        await channel.WriteLineAsync(peer.Number);
        return peer.Address.Equals(IPAddress.Loopback) && await replies.ReadLineAsync(token) == peer.Number;
    });
    if (incoming is not null) File.WriteAllBytes(destination, incoming.Encode());
    return;
}

if (args is not ["edit", var input, var output]) throw new ArgumentException("Expected edit INPUT OUTPUT");
var action = InkAction.Parse(File.ReadAllBytes(input));
if (action.Strokes.Length != 5 || action.PointCount != 19) throw new InvalidDataException();
var strokes = action.Place(new Vector2(600, 300), Matrix3x2.CreateTranslation(300, 150));
if (strokes[4].Attributes.InkWashSeed != 1949 || !strokes[3].Points[1].HasPressure)
    throw new InvalidDataException();
strokes[0].Attributes.Color = InkColor.FromPackedArgb(0xffc2410c);
strokes[0].ShapeSource = new ShapeSource(Guid.NewGuid(), "private", "never-export-me");
File.WriteAllBytes(output, InkAction.Capture(strokes).Encode());
