using System.Text;

namespace InkCanvas.Core.Localization;

/// <summary>
/// Minimal placeholder formatter shared with the HarmonyOS port.
/// Only <c>{0}</c>…<c>{9}</c> are replaced; out-of-range indices stay literal.
/// Double braces are not special-cased. Use the invariant culture for arguments.
/// </summary>
public static class MessageFormatter
{
    /// <summary>Replaces <c>{n}</c> (n = 0…9) with the corresponding argument.</summary>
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
                char digit = template[index + 1];
                if (digit >= '0' && digit <= '9' && template[index + 2] == '}')
                {
                    int argument = digit - '0';
                    if (argument < argCount)
                    {
                        result.Append(args[argument] ?? string.Empty);
                        index += 2;
                        continue;
                    }
                }
            }

            result.Append(current);
        }

        return result.ToString();
    }
}
