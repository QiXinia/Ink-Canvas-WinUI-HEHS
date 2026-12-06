using System.Globalization;
using System.Text;
using InkCanvas.Core.Localization;

namespace InkCanvas.Core.AiAssistant;

public enum VerificationStatus
{
    Verified,
    Unverified,
    LowConfidence,
}

public sealed record VerificationResult(VerificationStatus Status, string Note);

/// <summary>
/// 求解自检：对一元一次/一元二次代数方程做纯字符串解析，把求出的根代回原式校验。
/// 不依赖第三方库，任何异常输入都返回 Unverified 而不是抛出。
/// </summary>
public static class EquationVerifier
{
    private const double Tolerance = 1e-6;

    public static VerificationResult Verify(string formulaOrText)
    {
        try
        {
            return VerifyCore(formulaOrText);
        }
        catch (Exception)
        {
            return new VerificationResult(VerificationStatus.Unverified, Loc.T("modules.ai.verifier.unparsable"));
        }
    }

    public static VerificationResult Verify(string formulaOrText, double confidence)
    {
        if (confidence >= 0 && confidence < 0.5)
        {
            return new VerificationResult(
                VerificationStatus.LowConfidence,
                Loc.T("modules.ai.verifier.lowConfidence", Number(confidence)));
        }

        return Verify(formulaOrText);
    }

    private static VerificationResult VerifyCore(string formulaOrText)
    {
        if (!TryNormalize(formulaOrText, out string normalized, out string error))
        {
            return Unverified(error);
        }

        int equals = normalized.IndexOf('=');
        if (equals < 0) return Unverified(Loc.T("modules.ai.verifier.noEquals"));
        if (normalized.IndexOf('=', equals + 1) >= 0) return Unverified(Loc.T("modules.ai.verifier.multipleEquals"));

        string lhs = normalized.Substring(0, equals);
        string rhs = normalized.Substring(equals + 1);
        if (lhs.Length == 0 || rhs.Length == 0) return Unverified(Loc.T("modules.ai.verifier.incompleteSides"));

        if (!TryDetectVariable(lhs, out char leftVariable, out error)) return Unverified(error);
        if (!TryDetectVariable(rhs, out char rightVariable, out error)) return Unverified(error);
        if (leftVariable != '\0' && rightVariable != '\0' && leftVariable != rightVariable)
        {
            return Unverified(Loc.T("modules.ai.verifier.inconsistentUnknowns", leftVariable + " / " + rightVariable));
        }

        char variable = leftVariable != '\0' ? leftVariable : rightVariable;
        string name = variable == '\0' ? "x" : variable.ToString();

        if (!TryParsePolynomial(lhs, variable, out var left, out error)) return Unverified(error);
        if (!TryParsePolynomial(rhs, variable, out var right, out error)) return Unverified(error);

        var difference = new Dictionary<int, double>();
        foreach (var (power, coefficient) in left)
        {
            difference[power] = Get(difference, power) + coefficient;
        }

        foreach (var (power, coefficient) in right)
        {
            difference[power] = Get(difference, power) - coefficient;
        }

        foreach (int power in difference.Keys)
        {
            if (power > 2) return Unverified(Loc.T("modules.ai.verifier.onlyLinearQuadratic"));
        }

        double a = Get(difference, 2);
        double b = Get(difference, 1);
        double c = Get(difference, 0);

        if (Math.Abs(a) > 1e-12)
        {
            return SolveQuadratic(a, b, c, left, right, name);
        }

        if (Math.Abs(b) > 1e-12)
        {
            return CheckRoots(new List<double> { -c / b }, left, right, name);
        }

        if (Math.Abs(c) <= Tolerance)
        {
            return new VerificationResult(VerificationStatus.Verified, Loc.T("modules.ai.verifier.identity"));
        }

        return Unverified(Loc.T("modules.ai.verifier.noSolution", Number(c) + " ≠ 0"));
    }

    private static VerificationResult SolveQuadratic(
        double a,
        double b,
        double c,
        Dictionary<int, double> left,
        Dictionary<int, double> right,
        string name)
    {
        double discriminant = b * b - 4 * a * c;
        if (discriminant < -Tolerance)
        {
            return Unverified(Loc.T("modules.ai.verifier.negativeDiscriminant", Number(discriminant)));
        }

        double root = Math.Sqrt(Math.Max(0, discriminant));
        var roots = new List<double>();

        if (root <= Tolerance)
        {
            roots.Add(-b / (2 * a));
        }
        else
        {
            roots.Add((-b - root) / (2 * a));
            roots.Add((-b + root) / (2 * a));
        }

        return CheckRoots(roots, left, right, name);
    }

    private static VerificationResult CheckRoots(
        List<double> roots,
        Dictionary<int, double> left,
        Dictionary<int, double> right,
        string name)
    {
        var confirmed = new List<double>();
        foreach (double root in roots)
        {
            double error = Math.Abs(Evaluate(left, root) - Evaluate(right, root));
            if (error > Tolerance)
            {
                return Unverified(Loc.T("modules.ai.verifier.substitutionFailed", name + "=" + Number(root), Number(error)));
            }

            confirmed.Add(root);
        }

        confirmed.Sort();
        var parts = new List<string>(confirmed.Count);
        foreach (double value in confirmed)
        {
            parts.Add(name + "=" + Number(value));
        }

        return new VerificationResult(
            VerificationStatus.Verified,
            Loc.T("modules.ai.verifier.substitutionHolds", string.Join("、", parts)));
    }

    private static bool TryNormalize(string raw, out string text, out string error)
    {
        text = "";
        error = "";

        string plain = AssistantText.LatexToPlain(raw ?? "");
        if (string.IsNullOrEmpty(plain))
        {
            error = Loc.T("modules.ai.verifier.empty");
            return false;
        }

        var output = new StringBuilder(plain.Length);
        for (int i = 0; i < plain.Length; i++)
        {
            char c = plain[i];
            switch (c)
            {
                case '＝':
                    output.Append('=');
                    continue;
                case '＋':
                    output.Append('+');
                    continue;
                case '－':
                case '−':
                case '–':
                case '—':
                    output.Append('-');
                    continue;
                case '×':
                case '·':
                    output.Append('*');
                    continue;
                case ' ':
                case '\t':
                case '\u3000':
                case '$':
                    continue;
                case '⁰':
                    output.Append("^0");
                    continue;
                case '¹':
                    output.Append("^1");
                    continue;
                case '²':
                    output.Append("^2");
                    continue;
                case '³':
                    output.Append("^3");
                    continue;
                case '⁴':
                    output.Append("^4");
                    continue;
                case '⁵':
                    output.Append("^5");
                    continue;
                case '⁶':
                    output.Append("^6");
                    continue;
                case '⁷':
                    output.Append("^7");
                    continue;
                case '⁸':
                    output.Append("^8");
                    continue;
                case '⁹':
                    output.Append("^9");
                    continue;
            }

            bool allowed = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'z')
                || (c >= 'A' && c <= 'Z')
                || c == '+'
                || c == '-'
                || c == '*'
                || c == '^'
                || c == '='
                || c == '.';
            if (!allowed)
            {
                error = Loc.T("modules.ai.verifier.nonAlgebraicSymbol", c);
                return false;
            }

            output.Append(c);
        }

        text = output.ToString();
        if (text.Length == 0)
        {
            error = Loc.T("modules.ai.verifier.empty");
            return false;
        }

        return true;
    }

    private static bool TryDetectVariable(string expression, out char variable, out string error)
    {
        variable = '\0';
        error = "";

        foreach (char c in expression)
        {
            if (c < 'a' || c > 'z')
            {
                if (c < 'A' || c > 'Z') continue;
            }

            char lower = char.ToLowerInvariant(c);
            if (variable == '\0')
            {
                variable = lower;
                continue;
            }

            if (variable != lower)
            {
                error = Loc.T("modules.ai.verifier.multipleUnknowns", variable + "、" + lower);
                return false;
            }
        }

        return true;
    }

    private static bool TryParsePolynomial(
        string expression,
        char variable,
        out Dictionary<int, double> coefficients,
        out string error)
    {
        coefficients = new Dictionary<int, double>();
        error = "";

        int index = 0;
        int sign = 1;
        bool anyTerm = false;
        bool needTerm = true;

        while (index < expression.Length)
        {
            char current = expression[index];
            if (current == '+')
            {
                sign = 1;
                index++;
                needTerm = true;
                continue;
            }

            if (current == '-')
            {
                sign = -1;
                index++;
                needTerm = true;
                continue;
            }

            if (!needTerm)
            {
                error = Loc.T("modules.ai.verifier.missingOperator");
                return false;
            }

            double number = 0;
            bool hasNumber = false;
            if (char.IsDigit(current) || current == '.')
            {
                int start = index;
                while (index < expression.Length && (char.IsDigit(expression[index]) || expression[index] == '.'))
                {
                    index++;
                }

                string token = expression.Substring(start, index - start);
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                {
                    error = Loc.T("modules.ai.verifier.badCoefficient", token);
                    return false;
                }

                hasNumber = true;
            }

            if (index < expression.Length && expression[index] == '*')
            {
                index++;
                if (variable == '\0' ||
                    index >= expression.Length ||
                    char.ToLowerInvariant(expression[index]) != variable)
                {
                    error = Loc.T("modules.ai.verifier.unsupportedMultiplication");
                    return false;
                }
            }

            bool hasVariable = false;
            int power = 0;
            if (index < expression.Length && variable != '\0' &&
                char.ToLowerInvariant(expression[index]) == variable)
            {
                hasVariable = true;
                index++;
                power = 1;

                if (index < expression.Length && expression[index] == '^')
                {
                    index++;
                    int start = index;
                    while (index < expression.Length && char.IsDigit(expression[index]))
                    {
                        index++;
                    }

                    if (start == index)
                    {
                        error = Loc.T("modules.ai.verifier.missingExponent");
                        return false;
                    }

                    if (!int.TryParse(
                            expression.Substring(start, index - start),
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out power) || power < 0)
                    {
                        error = Loc.T("modules.ai.verifier.invalidExponent");
                        return false;
                    }
                }
            }

            if (hasVariable)
            {
                if (!hasNumber) number = 1;
                coefficients[power] = Get(coefficients, power) + sign * number;
            }
            else if (hasNumber)
            {
                coefficients[0] = Get(coefficients, 0) + sign * number;
            }
            else
            {
                error = Loc.T("modules.ai.verifier.badFragment");
                return false;
            }

            anyTerm = true;
            needTerm = false;
            sign = 1;
        }

        if (!anyTerm || needTerm)
        {
            error = Loc.T("modules.ai.verifier.incompleteExpression");
            return false;
        }

        return true;
    }

    private static double Get(Dictionary<int, double> coefficients, int power)
    {
        return coefficients.TryGetValue(power, out double value) ? value : 0;
    }

    private static double Evaluate(Dictionary<int, double> coefficients, double variable)
    {
        double result = 0;
        foreach (var (power, coefficient) in coefficients)
        {
            result += coefficient * Math.Pow(variable, power);
        }

        return result;
    }

    private static string Number(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "NaN";

        double rounded = Math.Round(value);
        return Math.Abs(value - rounded) <= 1e-9
            ? rounded.ToString("0", CultureInfo.InvariantCulture)
            : value.ToString("0.######", CultureInfo.InvariantCulture);
    }

    private static VerificationResult Unverified(string note)
    {
        return new VerificationResult(VerificationStatus.Unverified, note);
    }
}