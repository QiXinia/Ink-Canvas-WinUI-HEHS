using System.Xml.Linq;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.Modules.AnalyticGeometry;

internal static class HandwritingLabel
{
    public static string ToLatex(string expression, string mathMl)
    {
        try
        {
            return Format(XElement.Parse(mathMl ?? MathMarkup.ToMathML(expression)));
        }
        catch (FormatException) { return null; }
        catch (System.Xml.XmlException) { return null; }
    }

    private static string Format(XElement element)
    {
        var children = element.Elements().ToArray();
        XElement Node(int i) => i < children.Length ? children[i] : throw new FormatException();
        string Child(int i) => Format(Node(i));
        string All() => string.Concat(children.Select(Format));
        string Group(int i) => "{" + Child(i) + "}";
        string Attribute(string name, string fallback) => (string)element.Attribute(name) ?? fallback;

        return element.Name.LocalName switch
        {
            "math" or "mrow" or "mstyle" or "mpadded" or "mtd" => All(),
            "semantics" => Child(0),
            "annotation" or "annotation-xml" or "none" or "mspace" => "",
            "mfrac" when children.Length == 2 => @"\frac" + FractionGroup(children[0]) + FractionGroup(children[1]),
            "msqrt" => @"\sqrt{" + All() + "}",
            "mroot" => @"\sqrt[" + Child(1) + "]" + Group(0),
            "msub" => ScriptBase(Node(0)) + "_" + Group(1),
            "msup" => ScriptBase(Node(0)) + "^" + Group(1),
            "msubsup" => ScriptBase(Node(0)) + "_" + Group(1) + "^" + Group(2),
            "munder" => ScriptBase(Node(0)) + "_" + Group(1),
            "mover" => @"\overset" + Group(1) + Group(0),
            "munderover" => ScriptBase(Node(0)) + "_" + Group(1) + "^" + Group(2),
            "mfenced" => Atom(Attribute("open", "(")) + string.Join(Attribute("separators", ","), children.Select(Format))
                + Atom(Attribute("close", ")")),
            "mtable" => @"\begin{matrix}" + string.Join(@"\\", children.Select(Format)) + @"\end{matrix}",
            "mtr" => string.Join("&", children.Select(Format)),
            "mi" or "mn" or "mo" or "mtext" => Atom(element.Value),
            _ => throw new FormatException(),
        };
    }

    private static string FractionGroup(XElement element)
    {
        // The recognizer wraps each fraction operand in expression-syntax parentheses.
        if (element.Name.LocalName == "mfenced" && (string)element.Attribute("open") == "("
            && (string)element.Attribute("close") == ")" && element.Elements().Take(2).ToArray() is [var operand])
            element = operand;
        return "{" + Format(element) + "}";
    }

    private static string ScriptBase(XElement element)
        => element.Name.LocalName is "mi" or "mn" or "mo" or "mfenced"
            ? Format(element) : "{" + Format(element) + "}";

    private static string Atom(string value) => value switch
    {
        "⁡" or "⁢" => "",
        "−" => "-",
        "ⅆ" => "d",
        "×" => @"\times ",
        "÷" => @"\div ",
        "·" or "⋅" => @"\cdot ",
        "≤" => @"\le ",
        "≥" => @"\ge ",
        "≠" => @"\ne ",
        "≈" => @"\approx ",
        "∞" => @"\infty ",
        "∫" => @"\int ",
        "∑" => @"\sum ",
        "∏" => @"\prod ",
        "π" => @"\pi ",
        "α" => @"\alpha ",
        "β" => @"\beta ",
        "θ" => @"\theta ",
        "sin" or "cos" or "tan" or "sinh" or "cosh" or "tanh" or "log" or "ln" or "exp" or "lim" => @"\" + value + " ",
        "{" or "}" or "%" or "&" or "#" or "$" or "_" => @"\" + value,
        _ => value,
    };
}
