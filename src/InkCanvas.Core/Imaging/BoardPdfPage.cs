using System.Security.Cryptography;
using System.Text.Json;

namespace InkCanvas.Core.Imaging;

public sealed record BoardPdfPageReference(string Sha256, int Length)
{
    public const string Prefix = "inkcanvas.pdf-page.v1:";
    public const int MaximumBytes = 200 * 1024 * 1024;
    public string EntryName => $"pdf-source/{Sha256}.pdf";

    public string ToMetadata() => Prefix + JsonSerializer.Serialize(new { sha256 = Sha256, length = Length });

    public static BoardPdfPageReference Parse(string metadata)
    {
        if (metadata is null || metadata.Length > 256 || !metadata.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        try
        {
            using var document = JsonDocument.Parse(metadata.AsMemory(Prefix.Length),
                new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() != 2 ||
                !root.TryGetProperty("sha256", out var hash) || hash.ValueKind != JsonValueKind.String ||
                !root.TryGetProperty("length", out var length) || length.ValueKind != JsonValueKind.Number ||
                !length.TryGetInt32(out int bytes) || bytes is <= 0 or > MaximumBytes) return null;
            string digest = hash.GetString();
            return digest is { Length: 64 } && digest.All(c => c is >= 'a' and <= 'f' or >= '0' and <= '9')
                ? new(digest, bytes) : null;
        }
        catch (JsonException) { return null; }
    }
}

/// <summary>Portable source bytes. Interpreting PDF content requires a separate safety check.</summary>
public sealed class BoardPdfPage
{
    private static Func<BoardPdfPage, CancellationToken, bool> _validator;
    private int _validation;
    public BoardPdfPageReference Reference { get; }
    public ReadOnlyMemory<byte> Data { get; }

    public static IDisposable RegisterValidator(Func<BoardPdfPage, CancellationToken, bool> validator)
    {
        ArgumentNullException.ThrowIfNull(validator);
        if (Interlocked.CompareExchange(ref _validator, validator, null) is not null)
            throw new InvalidOperationException("A board PDF page validator is already registered.");
        return new ValidatorRegistration(validator);
    }

    public bool Validate(CancellationToken token) => ValidateWith(Volatile.Read(ref _validator), token);

    public bool ValidateWith(Func<BoardPdfPage, CancellationToken, bool> validator, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int status = Volatile.Read(ref _validation);
        if (status == 0 && validator is not null)
        {
            int result = validator(this, token) ? 1 : -1;
            int previous = Interlocked.CompareExchange(ref _validation, result, 0);
            status = previous == 0 ? result : previous;
        }
        return status > 0;
    }

    private BoardPdfPage(BoardPdfPageReference reference, byte[] bytes)
    {
        Reference = reference;
        Data = bytes;
    }

    /// <summary>Transfers ownership of the supplied bytes. The caller must not change them afterwards.</summary>
    public static BoardPdfPage TakeOwnership(byte[] bytes, BoardPdfPageReference expected = null)
    {
        if (bytes is not { Length: > 0 and <= BoardPdfPageReference.MaximumBytes } ||
            !bytes.AsSpan().StartsWith("%PDF-"u8) || expected is not null && expected.Length != bytes.Length) return null;
        var reference = new BoardPdfPageReference(Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length);
        return expected is null || expected == reference ? new(reference, bytes) : null;
    }

    private sealed class ValidatorRegistration(Func<BoardPdfPage, CancellationToken, bool> validator) : IDisposable
    {
        private Func<BoardPdfPage, CancellationToken, bool> _owned = validator;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owned, null) is { } owned)
                Interlocked.CompareExchange(ref _validator, null, owned);
        }
    }
}
