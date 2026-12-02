using System.Globalization;
using System.Numerics;
using AngouriMath;
using InkCanvas.AnalyticGeometry.Algebra;

namespace InkCanvas.AnalyticGeometry.Construction;

internal sealed partial class GeometryEvaluator
{
    private GeometryValue NumberTheory(string command, string[] args)
    {
        switch (command)
        {
            case "gcd" or "hcf" or "lcm" when args.Length is 1 or 2:
                return IntegerGcd(command, args);
            case "div" or "mod" or "division" when args.Length == 2:
                return EuclideanDivision(command, args);
            case "isprime" or "nextprime" or "previousprime" or "primefactors" or "divisors" or "divisorslist" or "divisorssum"
                when args.Length == 1:
                return PrimeOrDivisors(command, ReadInteger(args[0]));
            case "extendedgcd" when args.Length == 2:
                var a = ReadInteger(args[0]);
                var b = ReadInteger(args[1]);
                return Bezout(a, b);
            case "modularexponent" when args.Length == 3:
                var exponent = ReadInteger(args[1]);
                var modulus = ReadInteger(args[2]);
                if (exponent.Sign < 0 || modulus.Sign <= 0) throw new FormatException("模数须为正整数，指数须为非负整数。");
                var residue = (ReadInteger(args[0]) % modulus + modulus) % modulus;
                return IntegerValue(BigInteger.ModPow(residue, exponent, modulus));
            case "tobase" or "frombase" when args.Length == 2:
                return ConvertBase(command, args);
            case "numerator" or "denominator" when args.Length == 1:
                var fraction = Expression(args[0]).Simplify().AsSingleFraction();
                if (fraction is Entity.Number.Rational rational)
                    return AlgebraValue((command == "numerator" ? rational.Numerator : rational.Denominator).ToString());
                var result = fraction is Entity.Divf division
                    ? command == "numerator" ? division.NodeFirstChild : division.NodeSecondChild : command == "numerator" ? fraction : (Entity)1;
                return result.Vars.Count == 1 ? Function(result.ToString(), result.Vars.Single().ToString()) : AlgebraValue(result.ToString());
            default: return null;
        }
    }

    private static GeometryValue IntegerValue(BigInteger number)
    {
        double numeric = (double)number;
        if (!double.IsFinite(numeric)) throw new FormatException("整数结果超出可表示范围。");
        string exact = number.ToString(CultureInfo.InvariantCulture);
        return GeometryValue.Scalar(numeric) with { Display = exact, Expression = exact };
    }

    private BigInteger ReadInteger(string text)
    {
        if (Expression(text).Simplify() is Entity.Number.Integer integer
            && BigInteger.TryParse(integer.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
            return result;
        throw new FormatException("需要整数。");
    }

    private GeometryValue IntegerGcd(string command, string[] args)
    {
        if (args.Length == 2 && command != "lcm")
        {
            var first = Expression(args[0]); var second = Expression(args[1]);
            if (first.Vars.Count > 0 || second.Vars.Count > 0)
            {
                var polynomial = MathS.Polynomials.Gcd(first, second) ?? throw new FormatException("需要有理系数多项式。");
                return polynomial.Vars.Count == 1 ? Function(polynomial.ToString(), polynomial.Vars.Single().ToString()) : AlgebraValue(polynomial.ToString());
            }
        }
        var items = args.Length == 1 ? RequireList(Evaluate(args[0])).Select(value =>
            ReadInteger(value.Expression.Length > 0 ? value.Expression : value.Display)).ToArray() : args.Select(ReadInteger).ToArray();
        if (items.Length == 0) throw new FormatException("需要非空整数列表。");
        var result = items.Aggregate(command == "lcm" ? BigInteger.One : BigInteger.Zero, (current, next) =>
        {
            var gcd = BigInteger.GreatestCommonDivisor(current, next);
            return command == "lcm" && gcd != 0 ? BigInteger.Abs(current / gcd * next) : gcd;
        });
        return IntegerValue(result);
    }

    private GeometryValue EuclideanDivision(string command, string[] args)
    {
        var a = Expression(args[0]).Expand().Simplify(); var b = Expression(args[1]).Expand().Simplify();
        var variables = a.Vars.Concat(b.Vars).Distinct().ToArray();
        if (variables.Length == 0)
        {
            double dividend = ComputerAlgebra.Real(a), divisor = ComputerAlgebra.Real(b);
            if (divisor == 0) throw new FormatException("除数不能为零。");
            double quotient = divisor > 0 ? Math.Floor(dividend / divisor) : Math.Ceiling(dividend / divisor);
            double remainder = dividend - quotient * divisor;
            if (a is Entity.Number.Integer integerA && b is Entity.Number.Integer integerB)
            {
                var exactA = BigInteger.Parse(integerA.ToString(), CultureInfo.InvariantCulture);
                var exactB = BigInteger.Parse(integerB.ToString(), CultureInfo.InvariantCulture);
                var exactQ = BigInteger.DivRem(exactA, exactB, out var exactR);
                if (exactR.Sign < 0) { exactQ -= exactB.Sign; exactR += BigInteger.Abs(exactB); }
                return DivisionResult(IntegerValue(exactQ), IntegerValue(exactR));
            }
            return DivisionResult(GeometryValue.Scalar(quotient), GeometryValue.Scalar(remainder));
        }
        if (variables.Length != 1 || !MathS.Utils.TryGetPolynomial(a, variables[0], out var dividendTerms)
            || !MathS.Utils.TryGetPolynomial(b, variables[0], out var divisorTerms) || divisorTerms.Count == 0)
            throw new FormatException("需要单变量多项式。");
        var leading = divisorTerms.Keys.Max();
        var coefficient = divisorTerms[leading].Simplify();
        if (coefficient.ToString() == "0") throw new FormatException("除数不能为零。");
        var remainingTerms = dividendTerms.Where(pair => pair.Value.Simplify().ToString() != "0")
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        Entity quotientPolynomial = 0;
        for (int index = 0; remainingTerms.Count > 0 && remainingTerms.Keys.Max().CompareTo(leading) >= 0; index++)
        {
            if (index == 128) throw new FormatException("多项式除法超过计算上限。");
            Sample();
            var power = remainingTerms.Keys.Max();
            var shift = power.Subtract(leading);
            var ratio = (remainingTerms[power] / coefficient).Simplify();
            quotientPolynomial += Monomial(shift, ratio);
            remainingTerms.Remove(power);
            foreach (var pair in divisorTerms)
            {
                if (pair.Key == leading) continue;
                var target = pair.Key.Add(shift);
                var updated = (remainingTerms.GetValueOrDefault(target, (Entity)0) - ratio * pair.Value).Simplify();
                if (updated.ToString() == "0") remainingTerms.Remove(target);
                else remainingTerms[target] = updated;
            }
        }
        var remainderPolynomial = remainingTerms.Aggregate((Entity)0, (total, pair) => total + Monomial(pair.Key, pair.Value));
        Entity Monomial(PeterO.Numbers.EInteger degree, Entity factor) => degree.IsZero ? factor : factor * MathS.Pow(variables[0], degree.ToInt32Checked());
        GeometryValue PolynomialValue(Entity value)
        {
            var simplified = value.Simplify();
            return simplified.Vars.Count == 0 ? AlgebraValue(simplified.ToString()) : Function(simplified.ToString(), variables[0].ToString());
        }
        return DivisionResult(PolynomialValue(quotientPolynomial), PolynomialValue(remainderPolynomial));

        GeometryValue DivisionResult(GeometryValue quotient, GeometryValue remainder) =>
            command == "div" ? quotient : command == "mod" ? remainder : Collection([quotient, remainder]);
    }

    private static GeometryValue Bezout(BigInteger a, BigInteger b)
    {
        var (r0, r1) = (BigInteger.Abs(a), BigInteger.Abs(b));
        var (s0, s1, t0, t1) = (BigInteger.One, BigInteger.Zero, BigInteger.Zero, BigInteger.One);
        while (!r1.IsZero)
        {
            var ratio = r0 / r1;
            (r0, r1) = (r1, r0 - ratio * r1);
            (s0, s1) = (s1, s0 - ratio * s1);
            (t0, t1) = (t1, t0 - ratio * t1);
        }
        return Collection([IntegerValue(s0 * a.Sign), IntegerValue(t0 * b.Sign), IntegerValue(r0)]);
    }

    private GeometryValue PrimeOrDivisors(string command, BigInteger number)
    {
        if (number < long.MinValue || number > long.MaxValue) throw new FormatException("质数指令支持 64 位整数。");
        if (command == "isprime") return GeometryBoolean(number > 1 && IsPrime((ulong)number));
        if (command is "nextprime" or "previousprime")
        {
            bool next = command == "nextprime";
            if (next && number < 2) return IntegerValue(2);
            if (!next && number <= 2) throw new FormatException("给定值之前没有质数。");
            long step = next ? 1 : -1;
            if (next && number == long.MaxValue) throw new FormatException("下一个质数超出范围。");
            long candidate = (long)number + step;
            if (candidate > 2 && (candidate & 1) == 0) candidate += step;
            for (int index = 0; index < 10000 && candidate >= 2; index++)
            {
                Sample();
                if (IsPrime((ulong)candidate)) return IntegerValue(candidate);
                if (next && candidate >= long.MaxValue - 1) break;
                candidate += step * 2;
            }
            throw new FormatException("给定范围内未找到质数。");
        }
        if (number < 1) throw new FormatException("质因数和因子要求正整数。");
        ulong remaining = (ulong)number;
        var factors = new List<ulong>();
        for (ulong divisor = 2; divisor <= remaining / divisor; divisor = divisor == 2 ? 3 : divisor + 2)
        {
            if (divisor > 1_000_000) throw new FormatException("整数分解超出计算范围。");
            if ((divisor & 127) == 1) token.ThrowIfCancellationRequested();
            while (remaining % divisor == 0)
            {
                factors.Add(divisor);
                remaining /= divisor;
            }
            if (remaining > 1 && (factors.LastOrDefault() == divisor || divisor == 2) && IsPrime(remaining)) break;
        }
        if (remaining > 1) factors.Add(remaining);
        if (command == "primefactors") return Collection(factors.Select(factor => IntegerValue(factor)));
        var divisors = new List<BigInteger> { BigInteger.One };
        foreach (var group in factors.GroupBy(factor => factor))
        {
            int count = divisors.Count;
            var power = BigInteger.One;
            for (int exponent = 0; exponent < group.Count(); exponent++)
            {
                power *= group.Key;
                for (int index = 0; index < count; index++) divisors.Add(divisors[index] * power);
            }
        }
        return command == "divisors" ? IntegerValue(divisors.Count)
            : command == "divisorssum" ? IntegerValue(divisors.Aggregate(BigInteger.Zero, (total, divisor) => total + divisor))
            : Collection(divisors.Order().Select(IntegerValue));
    }

    private static bool IsPrime(ulong value)
    {
        if (value < 2) return false;
        foreach (uint prime in new uint[] { 2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37 })
            if (value % prime == 0) return value == prime;
        ulong exponent = value - 1;
        int powers = BitOperations.TrailingZeroCount(exponent);
        exponent >>= powers;
        foreach (uint witness in new uint[] { 2, 325, 9375, 28178, 450775, 9780504, 1795265022 })
        {
            if (witness % value == 0) continue;
            ulong residue = (ulong)BigInteger.ModPow(witness, exponent, value);
            if (residue == 1 || residue == value - 1) continue;
            int power = 1;
            for (; power < powers; power++)
            {
                residue = (ulong)((UInt128)residue * residue % value);
                if (residue == value - 1) break;
            }
            if (power == powers) return false;
        }
        return true;
    }

    private GeometryValue ConvertBase(string command, string[] args)
    {
        int radix = ListIndex(N(args[1]), 2, 36);
        const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        if (command == "frombase")
        {
            var input = Evaluate(args[0]);
            if (input.Kind != GeometryKind.Text) throw new FormatException("请输入带引号的数字文本。");
            string text = input.Display.Trim().ToUpperInvariant();
            bool negative = text.StartsWith('-');
            if (negative || text.StartsWith('+')) text = text[1..];
            if (text.Length == 0) throw new FormatException("数字文本为空。");
            BigInteger result = 0;
            foreach (char digit in text)
            {
                int index = digits.IndexOf(digit);
                if (index < 0 || index >= radix) throw new FormatException("数字包含该进制中无效的字符。");
                result = result * radix + index;
            }
            return IntegerValue(negative ? -result : result);
        }
        var value = ReadInteger(args[0]);
        var remaining = BigInteger.Abs(value);
        var characters = new List<char>();
        do
        {
            remaining = BigInteger.DivRem(remaining, radix, out var residue);
            characters.Add(digits[(int)residue]);
        } while (!remaining.IsZero);
        if (value.Sign < 0) characters.Add('-');
        characters.Reverse();
        return new() { Kind = GeometryKind.Text, Display = new string(characters.ToArray()) };
    }
}
