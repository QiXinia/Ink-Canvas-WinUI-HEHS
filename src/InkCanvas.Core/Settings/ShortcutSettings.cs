namespace InkCanvas.Core.Settings;

public enum ShortcutAction
{
    Undo, Redo, Clear, Eraser, Select, Line, Annotate, Mouse, Board, Fold, Screenshot,
    NextSlide, PreviousSlide, ExitPresentation, BlackScreen, PresentationBlackScreen,
}

[Flags]
public enum ShortcutModifiers : uint { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

public readonly record struct ShortcutChord(uint Key, ShortcutModifiers Modifiers = ShortcutModifiers.None)
{
    public override string ToString()
    {
        string key = Key switch
        {
            >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)Key).ToString(),
            >= 0x70 and <= 0x87 => $"F{Key - 0x6F}",
            >= 0x60 and <= 0x69 => $"小键盘 {Key - 0x60}",
            0x1B => "Esc", 0x20 => "Space", 0x21 => "Page Up", 0x22 => "Page Down",
            0x23 => "End", 0x24 => "Home", 0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
            0x2D => "Insert", 0x2E => "Delete", 0x6A => "小键盘 *", 0x6B => "小键盘 +",
            0x6D => "小键盘 −", 0x6E => "小键盘 .", 0x6F => "小键盘 /",
            0xBA => "；", 0xBB => "=", 0xBC => "，", 0xBD => "-", 0xBE => ".", 0xBF => "/",
            0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'", 0xE2 => "<",
            _ => $"VK {Key:X2}",
        };
        return (Modifiers.HasFlag(ShortcutModifiers.Control) ? "Ctrl + " : "")
            + (Modifiers.HasFlag(ShortcutModifiers.Shift) ? "Shift + " : "")
            + (Modifiers.HasFlag(ShortcutModifiers.Alt) ? "Alt + " : "") + key;
    }
}

public sealed record ShortcutDefinition(ShortcutAction Action, string Label, ShortcutChord Default);

public sealed class ShortcutSettings
{
    private const ShortcutModifiers Ctrl = ShortcutModifiers.Control;
    private const ShortcutModifiers Alt = ShortcutModifiers.Alt;
    private const ShortcutModifiers Shift = ShortcutModifiers.Shift;

    public static IReadOnlyList<ShortcutDefinition> Commands { get; } = Array.AsReadOnly(new ShortcutDefinition[]
    {
        new(ShortcutAction.Undo, "撤销", new('Z', Ctrl)),
        new(ShortcutAction.Redo, "重做", new('Y', Ctrl)),
        new(ShortcutAction.Clear, "清屏", new('E', Ctrl)),
        new(ShortcutAction.Eraser, "切换到橡皮", new('E', Alt)),
        new(ShortcutAction.Select, "切换到选择工具", new('S', Alt)),
        new(ShortcutAction.Line, "绘制直线", new('L', Alt)),
        new(ShortcutAction.Annotate, "进入批注或打开调色盘", new('D', Alt)),
        new(ShortcutAction.Mouse, "切换鼠标模式", new('Q', Alt)),
        new(ShortcutAction.Board, "打开或关闭白板", new('B', Alt)),
        new(ShortcutAction.Fold, "展开或收纳工具栏", new('V', Alt)),
        new(ShortcutAction.Screenshot, "截屏", new('C', Alt)),
        new(ShortcutAction.BlackScreen, "切换黑屏", new(0x78)),
        new(ShortcutAction.NextSlide, "PPT 下一页", new(0x22)),
        new(ShortcutAction.PreviousSlide, "PPT 上一页", new(0x21)),
        new(ShortcutAction.ExitPresentation, "退出 PPT 放映", new(0x1B, Shift)),
        new(ShortcutAction.PresentationBlackScreen, "PPT 放映时切换黑屏", new('B')),
    });

    private static readonly Dictionary<ShortcutAction, ShortcutDefinition> Definitions = Commands.ToDictionary(command => command.Action);
    private readonly Dictionary<ShortcutAction, ShortcutChord> _bindings = new();

    internal Dictionary<ShortcutAction, ShortcutChord> GetOverrides() => _bindings.Count == 0 ? null : new(_bindings);

    internal void RestoreOverrides(Dictionary<ShortcutAction, ShortcutChord> overrides)
    {
        _bindings.Clear();
        if (overrides is null) return;
        foreach (var command in Commands)
            if (overrides.TryGetValue(command.Action, out var chord) && chord != command.Default && KeyError(chord) is null)
                _bindings.Add(command.Action, chord);
        // Drop conflicting overrides until every command has a unique effective chord.
        while (Commands.FirstOrDefault(command => _bindings.ContainsKey(command.Action)
            && Conflict(command.Action, Get(command.Action)) is not null) is { } duplicate)
            _bindings.Remove(duplicate.Action);
    }

    public ShortcutChord Get(ShortcutAction action) => _bindings.TryGetValue(action, out var chord) ? chord : Definitions[action].Default;

    public bool Matches(ShortcutAction action, ShortcutChord chord) => Get(action) == chord;

    public string ValidationError(ShortcutAction action, ShortcutChord chord)
    {
        if (chord != Definitions[action].Default && KeyError(chord) is { } error) return error;
        return Conflict(action, chord) is { } conflict ? $"该组合键已分配给「{conflict.Label}」。" : null;
    }

    private ShortcutDefinition Conflict(ShortcutAction action, ShortcutChord chord)
        => Commands.FirstOrDefault(command => command.Action != action && Get(command.Action) == chord);

    private static string KeyError(ShortcutChord chord)
    {
        var (key, modifiers) = chord;
        bool functionKey = key is >= 0x70 and <= 0x87 and not 0x7B;
        bool supported = key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x60 and <= 0x69
            or 0x1B or >= 0x20 and <= 0x28 or 0x2D or 0x2E or 0x6A or 0x6B or >= 0x6D and <= 0x6F
            or >= 0xBA and <= 0xC0 or >= 0xDB and <= 0xDE or 0xE2;
        if ((!functionKey && (!supported || modifiers == ShortcutModifiers.None)) || (modifiers & ~(Alt | Ctrl | Shift)) != 0)
            return "请使用 Ctrl、Alt 或 Shift 加字母、数字或常用键，也可以单独使用功能键。";
        // Keep document shortcuts, editing keys and Windows navigation available in their own contexts.
        if (modifiers.HasFlag(Ctrl) && key is 0x6B or 0x6D or 0xBB or 0xBD)
            return "该组合键已用于缩放 PDF 页面。";
        if (modifiers == Ctrl && key is 'A' or 'F' or 'N' or 'O' or 'S' or '0' or 'C' or 'V' or 'X'
            || modifiers == (Ctrl | Shift) && key == 'S'
            || modifiers == Alt && key is 0x25 or 0x27 or 0x73
            || modifiers == ShortcutModifiers.None && key is 0x71 or 0x72)
            return "该组合键已用于窗口导航、文稿操作或系统编辑。";
        return null;
    }

    public bool TrySet(ShortcutAction action, ShortcutChord chord)
    {
        if (ValidationError(action, chord) is not null) return false;
        if (chord == Definitions[action].Default) _bindings.Remove(action);
        else _bindings[action] = chord;
        return true;
    }

    public void Reset() => _bindings.Clear();
}
