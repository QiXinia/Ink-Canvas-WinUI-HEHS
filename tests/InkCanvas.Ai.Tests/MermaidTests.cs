using InkCanvas.Modules.AiAssistant.Mermaid;
using Xunit;

namespace InkCanvas.Ai.Tests;

public sealed class MermaidTests
{
    [Theory]
    [InlineData("flowchart TD\nA[提出问题] --> B[讨论与验证]", "讨论与验证")]
    [InlineData("sequenceDiagram\nactor T as 老师\nparticipant S as 学生\nT->>S: 提问\nS-->>T: 回答", "回答")]
    [InlineData("classDiagram\nAnimal <|-- Dog\nclass Dog {\n+String name\n+bark()\n}", "+bark()")]
    [InlineData("stateDiagram-v2\n[*] --> Rest\nRest --> Move: start\nMove --> [*]", "start")]
    [InlineData("erDiagram\nCUSTOMER ||--o{ ORDER : places\nORDER {\nint id PK\n}", "int id PK")]
    [InlineData("mindmap\n  root((数学))\n    algebra[代数]\n    geometry[几何]", "几何")]
    [InlineData("pie showData\n\"苹果\": 40\n\"梨\": 60", "苹果  40")]
    [InlineData("timeline\ntitle 实验时间线\nsection 春季\n第一周 : 准备 : 分组\n: 检查", "检查")]
    [InlineData("journey\nsection In class\nExercise: 5: Teacher, Students", "Exercise")]
    [InlineData("gantt\ndateFormat YYYY-MM-DD\nsection 备课\n提纲 :a, 2026-11-27, 2d\n演示 :crit, b, after a, 1d", "演示")]
    [InlineData("xychart-beta\nx-axis [A,B,C]\ny-axis \"分数\" 0 --> 100\nbar [21,42,84]\nline [25,50,75]", "分数")]
    [InlineData("quadrantChart\nx-axis Low --> High\nquadrant-1 优先\n任务: [0.6, 0.8]", "优先")]
    [InlineData("gitGraph\ncommit id: \"初稿\"\nbranch lesson\ncheckout lesson\ncommit id: \"补充\"\ncheckout main\nmerge lesson", "补充")]
    [InlineData("requirementDiagram\nrequirement progress {\nid: 1\ntext: 保存进度\n}\nelement board {\ntype: app\n}\nboard - satisfies -> progress", "satisfies")]
    [InlineData("block-beta\ncolumns 2\nA[输入] B[输出]\nA --> B", "输出")]
    [InlineData("packet-beta\n0-7: \"命令\"\n8-15: \"长度\"\n16-39: \"数据\"", "数据")]
    [InlineData("kanban\ntodo[待办]\n  a[备课]@{ assigned: '李老师', priority: 'High' }\ndone[完成]", "备课")]
    [InlineData("sankey-beta\nA,B,10\nB,C,7\nB,D,3", "C")]
    [InlineData("architecture-beta\ngroup service_layer(cloud)[服务层]\nservice api(server)[接口] in service_layer\nservice db(database)[数据库] in service_layer\napi:R --> L:db", "数据库\ndatabase")]
    [InlineData("radar-beta\naxis reading[阅读], writing[写作], math[计算]\ncurve classA[\"甲组\"]{3, 4, 5}\nmax 5", "甲组")]
    [InlineData("treemap-beta\n\"课堂\"\n  \"复习\": 10\n  \"新课\": 30", "复习\n10")]
    [InlineData("C4Context\nPerson(t, \"Teacher\")\nSystem(b, \"Board\", \"Ink Canvas\")\nRel(t, b, \"Uses\")", "Board\nInk Canvas")]
    [InlineData("venn-beta\nset A[集合甲]\nset B[集合乙]\nunion A,B[公共元素]", "公共元素")]
    [InlineData("ishikawa-beta\n误差偏大\n仪器\n  未校准\n流程\n  样本不足", "未校准")]
    [InlineData("treeView-beta\nsrc/\n  Board.cs ## 画板逻辑", "画板逻辑")]
    [InlineData("swimlane-beta LR\nsubgraph First[学生]\nA[见题]\nend\nsubgraph Second[教师]\nB[反馈]\nend\nA --> B", "教师")]
    [InlineData("usecase-beta\nactor Teacher(\"老师\")\nsystemBoundary \"教室系统\"\nLesson(\"讲课\")\nend\nTeacher --> Lesson", "讲课")]
    [InlineData("eventmodeling\ntf 01 ui CartUI\ntf 02 cmd AddItem { description: string }\ntf 03 evt ItemAdded", "description: string")]
    [InlineData("cynefin-beta\ncomplex\n\"课题探索\"\nclear\n\"常规操作\"\ncomplex --> clear : \"发现规律\"", "发现规律")]
    [InlineData("wardley-beta\nanchor User [0.9,0.8]\ncomponent App [0.7,0.6]\nUser -> App\nevolve App 0.8", "App")]
    [InlineData("agentflow TB\nconnector source[\"材料\"]@{ protocol: \"mcp\" }\nflow lesson[\"备课\"]\nread[\"阅读\"]@{ instruction: \"read\" }\nanswer[\"组织讲解\"]\nread --> answer\nread -.- source\nend", "组织讲解")]
    [InlineData("zenuml\nClient->Board.open() {\nStore.read()\nreturn doc\n}", "read()")]
    [InlineData("railroad-beta\nword = sequence(terminal(\"a\"),\noptional(nonterminal(\"suffix\"))) ;", "suffix")]
    [InlineData("railroad-ebnf-beta\nword = letter (\"-\" | \"_\")* ;", "letter")]
    [InlineData("railroad-abnf-beta\nword = 1*(ALPHA / \"-\") ;", "ALPHA")]
    [InlineData("railroad-peg-beta\nWord <- !Number Letter+ ;", "Number")]
    [InlineData("info", "Ink Canvas · Mermaid")]
    public void DiagramFamiliesProduceSizedScenes(string source, string label)
    {
        var scene = MermaidParser.Parse(source);
        Assert.True(scene.Width >= 160 && scene.Height >= 95);
        Assert.Contains(scene.Parts.OfType<LabelPart>(), part => part.Text == label || part.Text.Contains(label.Trim(), StringComparison.Ordinal));
        Assert.Contains(scene.Parts, part => part is ShapePart or PathPart);
    }

    [Fact]
    public void FlowchartKeepsChainsLabelsGroupsShapesAndClasses()
    {
        var scene = MermaidParser.Parse("""
            flowchart LR
              subgraph group1[准备]
                A@{shape: cylinder, label: "起点"}
                B{"是否完成？"}
                A -->|开始| B
              end
              B -.->|否| A
              B -->|是| C([结束]):::done
              classDef done fill:#0fa,stroke:#234;
            """);
        var parts = scene.Parts.ToArray();
        Assert.Contains(parts.OfType<ShapePart>(), part => part.Shape == Shape.Cylinder);
        Assert.Contains(parts.OfType<ShapePart>(), part => part.Shape == Shape.Diamond);
        Assert.Contains(parts.OfType<ShapePart>(), part => part.Shape == Shape.Pill && part.Fill.Custom == 0x00FFAA);
        Assert.Contains(parts.OfType<PathPart>(), part => part.Style == LineStyle.Dashed && part.End == Tip.Arrow);
        Assert.Contains(parts.OfType<LabelPart>(), part => part.Text == "准备");
        Assert.Contains(parts.OfType<LabelPart>(), part => part.Text == "是");
        Assert.True(scene.Width > scene.Height);
    }

    [Fact]
    public void SequenceKeepsDashedRepliesNestedFramesActivationsAndNotes()
    {
        var scene = MermaidParser.Parse("""
            sequenceDiagram
              participant A as Alice
              participant B as Bob
              autonumber
              alt Valid
                A->>+B: Check
                Note right of B: Confirm<br/>details
                B-->>-A: OK
              else Invalid
                A->>A: Retry
              end
            """);
        Assert.Contains(scene.Parts.OfType<LabelPart>(), item => item.Text == "else   Invalid");
        Assert.Contains(scene.Parts.OfType<LabelPart>(), item => item.Text == "Confirm\ndetails");
        Assert.Contains(scene.Parts.OfType<PathPart>(), item => item.Style == LineStyle.Dashed && item.End == Tip.Arrow);
        Assert.Contains(scene.Parts.OfType<ShapePart>(), item => item.Area.Width == 8 && item.Shape == Shape.Box);
        Assert.DoesNotContain(scene.Parts.OfType<LabelPart>(), item => item.Text == "B-");
    }

    [Theory]
    [InlineData("flowchart LR\nA -->", 2)]
    [InlineData("unsupported fixture", 1)]
    [InlineData("sequenceDiagram\nend", 2)]
    [InlineData("flowchart TD\nA[unclosed", 2)]
    public void ReportsUnsupportedOrMalformedStatementsWithLineNumbers(string source, int line)
    {
        Assert.Contains($"第 {line} 行", Assert.Throws<FormatException>(() => MermaidParser.Parse(source)).Message);
    }

    [Fact]
    public void CancelsParsingAndKeepsLabelsAsPlainText()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => MermaidParser.Parse("flowchart LR\nA --> B", cancellation.Token));
        var scene = MermaidParser.Parse("flowchart LR\nA[\"<script>内容</script>\"]\nclick A \"https://example.invalid/\"");
        Assert.Contains(scene.Parts.OfType<LabelPart>(), part => part.Text == "<script>内容</script>");
    }

    [Fact]
    public void FrontMatterAndAccessibilityWorkWithNoBrowserSettings()
    {
        var scene = MermaidParser.Parse("""
            ---
            title: 课堂图表
            config:
              theme: forest
            ---
            graph TD
            accDescr {
                描述教学流程
            }
            A --> B
            """);
        Assert.Equal("课堂图表", scene.Name);
        Assert.Equal("描述教学流程", scene.Description);
    }

    [Fact]
    public void FlowchartUsesRichLabelsNamedEdgeStylesAndOrderedMotion()
    {
        var scene = MermaidParser.Parse("""
            ---
            config:
              theme: base
              themeVariables:
                primaryColor: '#decafe'
              flowchart:
                nodeSpacing: 50
                stepNumbers: true
            ---
            %%{init: {flowchart: {curve: 'linear', rankSpacing: 90}}}%%
            flowchart LR
            A["`**原理**与*应用*
            下一行 #9829;`"] e1@-->|`**验证**`| B[结论]
            B e2@--> C[练习]
            e1@{
              animation: slow,
              step: 3
            }
            e2@{ step: 1 }
            classDef plain, edge stroke:#089,stroke-width:3px,stroke-dasharray:6\,3,color:#272727
            class e1 edge
            linkStyle 0, 1 stroke:#123456
            """);
        var labels = scene.Parts.OfType<LabelPart>().ToArray();
        var node = Assert.Single(labels, label => label.Text == "原理与应用\n下一行 ♥");
        Assert.Contains(node.Runs, run => run.Bold && node.Text.Substring(run.Start, run.Length) == "原理");
        Assert.Contains(node.Runs, run => run.Italic && node.Text.Substring(run.Start, run.Length) == "应用");
        Assert.Equal(0x272727u, Assert.Single(labels, label => label.Text == "验证").Ink.Custom);
        var edges = scene.Parts.OfType<PathPart>().ToArray();
        Assert.Equal(2, edges.Length);
        Assert.All(edges, edge => Assert.Equal(0x123456u, edge.Ink.Custom));
        Assert.Equal(3f, edges[0].StrokeWidth);
        Assert.Equal(new[] { 6f, 3f }, edges[0].Dashes);
        Assert.Equal(2, edges[0].Points.Length);
        Assert.True(edges[0].DashSpeed > 0 && scene.HasMotion);
        Assert.Equal(new[] { 1, 3 }, scene.Steps);
        Assert.Contains(labels, label => label.Text == "3");
        Assert.DoesNotContain(labels, label => label.Text is "e1" or "e2");
        Assert.Equal((byte)0xde, MermaidPainter.ColorOf(Mark.Tint(0), false, scene.Settings).R);
        Assert.Equal("50", scene.Settings.Get("flowchart.nodeSpacing"));
        Assert.Equal("90", scene.Settings.Get("flowchart.rankSpacing"));
    }

    [Fact]
    public void FlowchartResolvesNestedDirectionsAndCollapsedBoundaryEdges()
    {
        var scene = MermaidParser.Parse("""
            flowchart TB
            subgraph outer[Outer]
              direction LR
              subgraph inner[Inner]
                direction RL
                A[Left-origin] --> B[Right-target]
              end
              inner --> C[Sibling]
            end
            Outside --> outer
            subgraph hidden[Closed]
              secret[Secret] --> secretEnd[Drop this]
            end
            hidden@{ view: collapsed }
            C --> secret
            secretEnd --> Done
            style inner fill:#def,stroke:#123
            """);
        var labels = scene.Parts.OfType<LabelPart>().ToDictionary(label => label.Text);
        Assert.True(labels["Left-origin"].Area.X > labels["Right-target"].Area.X);
        var inner = Assert.Single(scene.Parts.OfType<ShapePart>(), part => part.Fill.Custom == 0xDDEEFF);
        Assert.True(inner.Area.Left <= labels["Right-target"].Area.Left && inner.Area.Right >= labels["Left-origin"].Area.Right);
        Assert.DoesNotContain("Secret", labels.Keys);
        Assert.DoesNotContain("Drop this", labels.Keys);
        Assert.Contains("Closed", labels.Keys);
        Assert.Equal(5, scene.Parts.OfType<PathPart>().Count());
    }

    [Fact]
    public void SequenceRendersLifecycleAndHalfArrowsOverActivationBars()
    {
        var scene = MermaidParser.Parse("""
            %%{init: {sequence: {mirrorActors: false, showSequenceNumbers: true, width: 140}}}%%
            sequenceDiagram
            box rgba(20, 30, 40, 0.2) Classroom
              actor A as Teacher
              participant B@{ "type": "database", "alias": "Board" }
            end
            activate A
            rect rgb(10, 20, 30)
              A()->>+B: Open
              create participant C as Student
              B<<-->>C: Invite
              autonumber off
              C-|\B: Compare
              A//-B: Think
              destroy C
              B--xC: Goodbye
            end
            """);
        var parts = scene.Parts.ToArray();
        var labels = parts.OfType<LabelPart>().ToArray();
        Assert.Single(labels, label => label.Text == "Board");
        var student = Assert.Single(labels, label => label.Text == "Student");
        Assert.True(student.Area.Top > Assert.Single(labels, label => label.Text == "Teacher").Area.Bottom);
        Assert.Contains(parts.OfType<ShapePart>(), part => part.Fill.Custom == 0x141E28 && part.Fill.Opacity == 51);
        Assert.Contains(parts.OfType<ShapePart>(), part => part.Fill.Custom == 0x0A141E);
        Assert.Contains(parts.OfType<PathPart>(), part => part.Start == Tip.Arrow && part.End == Tip.Arrow && part.Style == LineStyle.Dashed);
        Assert.Contains(parts.OfType<PathPart>(), part => part.End == Tip.HalfTop);
        Assert.Contains(parts.OfType<PathPart>(), part => part.Start == Tip.StickTop);
        Assert.Contains(parts.OfType<PathPart>(), part => part.End == Tip.Cross);
        Assert.Equal(2, labels.Count(label => label.Text is "1" or "2"));
        Assert.True(Array.FindIndex(parts, part => part is ShapePart { Shape: Shape.Box } bar && bar.Area.Width == 8)
            < Array.FindIndex(parts, part => part is LabelPart { Text: "Open" }));
    }

    [Fact]
    public void GanttCalendarAndForwardDependenciesAlignWithAxisDates()
    {
        var scene = MermaidParser.Parse("""
            gantt
            dateFormat YYYY-MM-DD
            axisFormat %m-%d
            tickInterval 1day
            todayMarker off
            excludes weekends
            excludes 2026-11-30
            includes 2026-11-28
            weekend friday
            Review :r, after a b, until deadline
            Prep :a, 2026-11-26, 2d
            Sample :b, 2026-11-29, 1d
            Marker :vert, m, 2026-11-30, 0d
            Deadline :milestone, deadline, 2026-12-02, 0d
            """);
        var labels = scene.Parts.OfType<LabelPart>().ToDictionary(label => label.Text);
        var bars = scene.Parts.OfType<ShapePart>().Where(part => part.Shape is Shape.Round or Shape.Diamond).ToArray();
        Assert.Equal(4, bars.Length);
        Assert.Equal(Center(labels["11-29"].Area), bars[1].Area.Right, 2);
        Assert.Equal(Center(labels["12-01"].Area), bars[2].Area.Right, 2);
        Assert.Equal(bars[2].Area.Right, bars[0].Area.Left, 2);
        Assert.Equal(Center(bars[3].Area), bars[0].Area.Right, 0);
        var marker = Assert.Single(scene.Parts.OfType<PathPart>(), part => part.Style == LineStyle.Dashed);
        Assert.Equal(Center(labels["11-30"].Area), marker.Points[0].X, .01);
        Assert.Equal(2, scene.Parts.OfType<ShapePart>().Count(part => part.Fill.Opacity == 90));

        static double Center(Windows.Foundation.Rect area) => area.Left + area.Width / 2;
    }

    [Fact]
    public void GanttRejectsCircularDependenciesAndBoundsLongTimeAxes()
    {
        var error = Assert.Throws<FormatException>(() => MermaidParser.Parse("gantt\nA :a, after b, 1d\nB :b, after a, 1d"));
        Assert.Contains("循环依赖", error.Message);
        var scene = MermaidParser.Parse("gantt\ntickInterval 2147483647week\nexcludes weekends\nA :a, 0100-01-01, 800000d");
        Assert.InRange(scene.Parts.Count, 1, 30);
    }
}
