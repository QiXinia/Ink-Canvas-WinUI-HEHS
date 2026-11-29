using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using InkCanvas.Core.Shapes;
using InkCanvas.Extensibility;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.ShapeExpansion;

public sealed partial class ShapeExpansionModule
{
    private static readonly JsonSerializerOptions TeachingToolJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private void RegisterAssistantTools(IModuleContext context, ICanvasToolsHost host)
    {
        const string owner = "inkcanvas.shape-expansion";
        AssistantPlugin.Tool(context, new("teaching_shapes_list", "查找图形拓展包的数学和物理教学图形，例如统计图、受力、电路与光路。search 匹配中英文图形名称，offset 从 0 开始分页。",
            """{"type":"object","properties":{"search":{"type":"string"},"offset":{"type":"integer","minimum":0}},"additionalProperties":false}""")
            { Owner = owner, ReadOnly = true }, (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string query = args.TryGetProperty("search", out var search) ? search.GetString()?.Trim() ?? "" : "";
            int offset = args.TryGetProperty("offset", out var offsetValue) ? offsetValue.GetInt32() : 0;
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            var matching = AdditionalShapes.Select(kind => new
            {
                kind = kind.ToString(), name = TeachingDiagrams.Contains(kind) ? TeachingDiagrams.Name(kind) : BasicTeachingName(kind),
                subject = TeachingDiagrams.Contains(kind) ? TeachingDiagrams.Subject(kind).ToString() : "Geometry",
            }).Where(shape => (shape.kind + " " + shape.name + " " + shape.subject).Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            return Task.FromResult(new AssistantToolResult(JsonSerializer.Serialize(new
            {
                total = matching.Length, nextOffset = matching.Length - offset > 7 ? (int?)(offset + 7) : null, shapes = matching.Skip(offset).Take(7),
            }, TeachingToolJson)));
        });
        AssistantPlugin.Tool(context, new("teaching_shapes_insert", "把图形拓展包中的教学图形插入当前画布并保留可编辑控制点。kind 使用列表返回的类别 ID。bounds 可选，提供画布坐标 x、y、width、height。省略时在当前视口居中。",
            """
            {"type":"object","properties":{"kind":{"type":"string"},"bounds":{"type":"object","properties":{"x":{"type":"number"},"y":{"type":"number"},"width":{"type":"number","exclusiveMinimum":0},"height":{"type":"number","exclusiveMinimum":0}},"required":["x","y","width","height"],"additionalProperties":false}},"required":["kind"],"additionalProperties":false}
            """) { Owner = owner }, (args, token) =>
        {
            token.ThrowIfCancellationRequested();
            string name = args.GetProperty("kind").GetString();
            if (!Enum.TryParse(name, true, out ShapeKind kind) || !AdditionalShapes.Contains(kind)
                || !kind.ToString().Equals(name, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请使用教学图形目录返回的 kind。");
            var target = host.CaptureTarget();
            if (!target.CanEdit || target.Controller.HasActiveInteraction)
                throw new InvalidOperationException("当前画布不可编辑。");
            var controller = target.Controller;
            Vector2 start, end;
            if (args.TryGetProperty("bounds", out var bounds))
            {
                start = new(bounds.GetProperty("x").GetSingle(), bounds.GetProperty("y").GetSingle());
                var size = new Vector2(bounds.GetProperty("width").GetSingle(), bounds.GetProperty("height").GetSingle());
                if (!(size.X > 0 && size.Y > 0)) throw new ArgumentException("图形宽度和高度必须大于零。");
                end = start + size;
            }
            else
            {
                if (!Matrix3x2.Invert(controller.ViewTransform, out var inverse)) throw new InvalidOperationException("当前视图无法定位图形。");
                var center = Vector2.Transform(controller.ViewCenter, inverse);
                float scale = MathF.Sqrt(MathF.Abs(controller.ViewTransform.GetDeterminant()));
                var half = new Vector2(170, TeachingDiagrams.HasTerminals(kind) || kind == ShapeKind.NumberLine ? 0 : 115) / scale;
                start = center - half;
                end = center + half;
            }
            if (!ValidPoint(start) || !ValidPoint(end)) throw new ArgumentException("图形坐标超出支持范围。");
            var strokes = ShapeGenerator.Generate(kind, start, end, controller.CurrentAttributes);
            if (!host.CommitShape(target, strokes)) throw new InvalidOperationException("图形未能写入当前画布。");
            host.EnsureVisible(target);
            return Task.FromResult(new AssistantToolResult(JsonSerializer.Serialize(new
            {
                kind = kind.ToString(), shapeId = strokes[0].ShapeSource?.GroupId, editable = strokes[0].ShapeSource?.Geometry?.IsEditable == true,
            }, TeachingToolJson)));
        });
    }

    private static bool ValidPoint(Vector2 point) => MathF.Abs(point.X) <= 1_000_000 && MathF.Abs(point.Y) <= 1_000_000;

    private static string BasicTeachingName(ShapeKind kind) => kind switch
    {
        ShapeKind.RoundedRectangle => "圆角矩形", ShapeKind.SuperRoundedRectangle => "超圆角矩形",
        ShapeKind.RoundedRectangleRing => "圆角矩形环", ShapeKind.SquareGrid => "方格", ShapeKind.RuledLines => "横线",
        ShapeKind.TableGrid => "表格", ShapeKind.PolarGrid => "极坐标格", ShapeKind.NumberLine => "数轴",
        ShapeKind.IsoscelesTriangle => "等腰三角形", ShapeKind.EquilateralTriangle => "等边三角形",
        ShapeKind.RightTrapezoid => "直角梯形", ShapeKind.CircularArc => "圆弧", ShapeKind.CircularSegment => "弓形",
        _ => kind.ToString(),
    };
}
