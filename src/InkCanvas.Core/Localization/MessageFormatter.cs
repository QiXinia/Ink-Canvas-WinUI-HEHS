using System.Text;

namespace InkCanvas.Core.Localization;

/// <summary>
/// Minimal placeholder formatter shared with the HarmonyOS port.
/// Numeric placeholders are replaced when their index is in range; out-of-range indices stay literal.
/// Double braces are not special-cased. Use the invariant culture for arguments.
/// </summary>
public static class MessageFormatter
{
    /// <summary>Replaces numeric <c>{n}</c> placeholders with the corresponding argument.</summary>
    public static string Format(string template, IReadOnlyList<string> args)
    {
        if (string.IsNullOrEmpty(template))
        {
            return template ?? string.Empty;
        }

        int argCount = args?.Count ?? 0;
        var result = new StringBuilder(template.Length + 16);

        for (int index = 0; index < template.Length; index++)
        {
            char current = template[index];
            if (current == '{' && index + 2 < template.Length)
            {
                int digitStart = index + 1;
                int digitEnd = digitStart;
                while (digitEnd < template.Length && template[digitEnd] >= '0' && template[digitEnd] <= '9')
                {
                    digitEnd++;
                }

                if (digitEnd > digitStart && digitEnd < template.Length && template[digitEnd] == '}'
                    && int.TryParse(template.AsSpan(digitStart, digitEnd - digitStart), out int argument))
                {
                    if (argument >= 0 && argument < argCount)
                    {
                        result.Append(args[argument] ?? string.Empty);
                        index = digitEnd;
                        continue;
                    }
                }
            }

            result.Append(current);
        }

        return result.ToString();
    }
}
