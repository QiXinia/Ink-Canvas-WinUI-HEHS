using System.Text.RegularExpressions;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.AiAssistant;

public static class AssistantToolSelection
{
    public static IReadOnlyList<AssistantToolDefinition> Select(IReadOnlyList<AssistantToolDefinition> tools, string query,
        int budget, IReadOnlySet<string> activated = null, IReadOnlySet<string> discovered = null)
    {
        int available = Math.Clamp(budget / 8, 1600, 12000);
        int Cost(AssistantToolDefinition tool) => AssistantContext.Estimate(tool.Name) + AssistantContext.Estimate(tool.Description)
            + AssistantContext.Estimate(tool.Parameters) + 24;
        if (tools.Count <= 16 && tools.Sum(Cost) <= available) return tools;
        string[] keywords = Keywords(query);
        int Score(AssistantToolDefinition tool)
        {
            if (tool.Name is "tool_catalog" or "assistant_history_read" or "read_workspace" or "read_plugin_context" or "read_visual_context") return int.MaxValue;
            if (discovered?.Contains(tool.Name) == true) return int.MaxValue - 1;
            if (activated?.Contains(tool.Name) == true) return int.MaxValue - 2;
            if (tool.Name is "board_page" or "capture_canvas" or "present_board_plan" or "invoke_plugin_command") return 1;
            return Relevance(tool, keywords);
        }
        var selected = new List<AssistantToolDefinition>();
        foreach (var entry in tools.Select(tool => (Tool: tool, Score: Score(tool))).OrderByDescending(item => item.Score)
            .ThenBy(item => item.Tool.Name, StringComparer.Ordinal))
        {
            if (selected.Count >= 32 || entry.Score == 0 && selected.Count >= 12) break;
            var tool = entry.Tool;
            int cost = Cost(tool);
            if (cost > available) continue;
            selected.Add(tool); available -= cost;
        }
        return selected;
    }

    internal static IReadOnlyList<AssistantToolDefinition> Search(IReadOnlyList<AssistantToolDefinition> tools, string search, string owner)
    {
        var keywords = Keywords(search);
        return tools.Where(tool => string.IsNullOrWhiteSpace(owner) || tool.Owner.Equals(owner, StringComparison.OrdinalIgnoreCase))
            .Select(tool => (Tool: tool, Score: Relevance(tool, keywords)))
            .Where(item => item.Score > 0 || keywords.Length == 0)
            .OrderByDescending(item => item.Score).ThenBy(item => item.Tool.Name, StringComparer.Ordinal)
            .Select(item => item.Tool).ToArray();
    }

    private static string[] Keywords(string query) => Regex.Matches(query ?? "", @"[A-Za-z_][A-Za-z_0-9.-]*|[\p{IsCJKUnifiedIdeographs}]+")
            .Select(match => match.Value).SelectMany(word => word.Any(character => character > 127)
                ? word.Length == 1 ? new[] { word } : Enumerable.Range(0, word.Length - 1).Select(index => word.Substring(index, 2)) : new[] { word })
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(128).ToArray();

    private static int Relevance(AssistantToolDefinition tool, string[] keywords)
        => keywords.Sum(keyword => tool.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ? 4
            : tool.Owner.Contains(keyword, StringComparison.OrdinalIgnoreCase) ? 2
            : tool.Description.Contains(keyword, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
}
