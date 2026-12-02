using AngouriMath;
using PeterO.Numbers;

namespace InkCanvas.AnalyticGeometry.Algebra;

internal enum MonomialOrder { Lexicographic, GradedLexicographic, GradedReverseLexicographic }

internal sealed class GroebnerBasis
{
    // Six bits per variable leave one carry bit to detect unsupported exponents.
    private const ulong OverflowBits = 0x0820820820820820;
    private readonly Entity.Variable[] _variables;
    private readonly IComparer<ulong> _order;
    private readonly CancellationToken _token;
    private readonly List<Polynomial> _basis = [];
    private int _operations;

    private sealed class Polynomial(IComparer<ulong> comparer) : SortedDictionary<ulong, ERational>(comparer)
    {
        public KeyValuePair<ulong, ERational> Lead => this.First();
    }

    public GroebnerBasis(IEnumerable<Entity> generators, Entity.Variable[] variables, MonomialOrder order, CancellationToken token)
    {
        if (variables.Length > 10 || variables.Distinct().Count() != variables.Length)
            throw new FormatException("Gröbner 基最多支持 10 个互异变量。");
        _variables = variables;
        _token = token;
        _order = Comparer<ulong>.Create((left, right) => Compare(right, left, order));
        var inputs = generators.Take(17).ToArray();
        if (inputs.Length > 16) throw new FormatException("Gröbner 基最多支持 16 个约束。");
        var pairs = new Queue<(int First, int Second)>();
        foreach (var generator in inputs)
        {
            var remainder = Reduce(Read(generator), _basis);
            if (remainder.Count == 0) continue;
            AddGenerator(remainder);
            if (_basis[^1].Lead.Key == 0) return;
        }
        while (pairs.TryDequeue(out var pair))
        {
            Spend();
            var first = _basis[pair.First];
            var second = _basis[pair.Second];
            ulong common = LeastCommonMultiple(first.Lead.Key, second.Lead.Key);
            if (common == first.Lead.Key + second.Lead.Key) continue;
            var difference = new Polynomial(_order);
            AddProduct(difference, first, common - first.Lead.Key, ERational.One);
            AddProduct(difference, second, common - second.Lead.Key, ERational.One.Negate());
            var remainder = Reduce(difference, _basis);
            if (remainder.Count == 0) continue;
            AddGenerator(remainder);
            if (_basis[^1].Lead.Key == 0) return;
        }

        void AddGenerator(Polynomial poly)
        {
            if (_basis.Count >= 64) throw new FormatException("Gröbner 基超出 64 项。");
            if (poly.Lead.Key == 0) _basis.Clear();
            var normalized = Monic(poly);
            for (int index = 0; index < _basis.Count; index++)
                pairs.Enqueue((index, _basis.Count));
            _basis.Add(normalized);
        }
    }

    public bool UnitIdeal => _basis.Count == 1 && _basis[0].Lead.Key == 0;

    public bool Contains(Entity value) => Reduce(Read(value), _basis).Count == 0;

    public Entity[] ReducedBasis()
    {
        var ordered = _basis.OrderBy(poly => poly.Lead.Key, _order).Reverse().ToArray();
        var minimal = new List<Polynomial>();
        foreach (var poly in ordered)
            if (!minimal.Any(candidate => Divides(candidate.Lead.Key, poly.Lead.Key))) minimal.Add(poly);
        return minimal.Select(poly => Write(Monic(Reduce(Copy(poly), minimal.Where(candidate => candidate != poly).ToArray())))).ToArray();
    }

    private Polynomial Copy(Polynomial poly)
    {
        var copy = new Polynomial(_order);
        AddProduct(copy, poly, 0, ERational.One);
        return copy;
    }

    private Polynomial Monic(Polynomial poly)
    {
        var result = new Polynomial(_order);
        AddProduct(result, poly, 0, ERational.One.Divide(poly.Lead.Value));
        return result;
    }

    private Polynomial Reduce(Polynomial current, IReadOnlyList<Polynomial> divisors)
    {
        var remainder = new Polynomial(_order);
        while (current.Count > 0)
        {
            Spend();
            var term = current.Lead;
            var divisor = divisors.FirstOrDefault(poly => Divides(poly.Lead.Key, term.Key));
            if (divisor is null)
            {
                remainder.Add(term.Key, term.Value);
                current.Remove(term.Key);
            }
            else
            {
                var leading = divisor.Lead;
                AddProduct(current, divisor, term.Key - leading.Key, term.Value.Divide(leading.Value).Negate());
            }
        }
        return remainder;
    }

    private Polynomial Read(Entity value)
    {
        var result = new Polynomial(_order);
        Expand(value.Expand().Simplify(), 0, 0);
        return result;

        void Expand(Entity coefficient, int index, ulong monomial)
        {
            Spend();
            if (coefficient is Entity.Number.Rational rational)
            {
                AddTerm(result, monomial, rational.ERational);
                return;
            }
            if (index == _variables.Length || !MathS.Utils.TryGetPolynomial(coefficient, _variables[index], out var terms))
                throw new FormatException("需要指定变量的有理系数多项式。");
            int shift = 6 * (_variables.Length - index - 1);
            foreach (var (exponent, term) in terms)
            {
                if (exponent.Sign < 0 || exponent.CompareTo(EInteger.FromInt32(31)) > 0)
                    throw new FormatException("多项式单项指数超出 31。");
                Expand(term.Simplify(), index + 1, monomial | (ulong)exponent.ToInt32Checked() << shift);
            }
        }
    }

    private Entity Write(Polynomial poly)
    {
        Entity sum = 0;
        foreach (var (key, value) in poly)
        {
            Entity term = MathS.Numbers.Create(value);
            ulong monomial = key;
            for (int index = _variables.Length - 1; monomial > 0; index--, monomial >>= 6)
            {
                int exponent = (int)(monomial & 31);
                if (exponent > 0) term *= _variables[index].Pow(exponent);
            }
            sum += term;
        }
        return sum.Simplify();
    }

    private void AddProduct(Polynomial target, Polynomial source, ulong multiplier, ERational scale)
    {
        foreach (var (monomial, coefficient) in source)
        {
            ulong key = monomial + multiplier;
            if ((key & OverflowBits) != 0) throw new FormatException("消元后的单项指数超出 31。");
            AddTerm(target, key, coefficient.Multiply(scale));
        }
    }

    private void AddTerm(Polynomial polynomial, ulong monomial, ERational coefficient)
    {
        Spend();
        if (polynomial.TryGetValue(monomial, out var old)) coefficient = coefficient.Add(old);
        if (coefficient.IsZero) { polynomial.Remove(monomial); return; }
        var numerator = coefficient.Numerator;
        var denominator = coefficient.Denominator;
        var gcd = numerator.Abs().Gcd(denominator);
        numerator = numerator.Divide(gcd);
        denominator = denominator.Divide(gcd);
        if (numerator.GetUnsignedBitLengthAsInt64() > 2048 || denominator.GetUnsignedBitLengthAsInt64() > 2048
            || polynomial.Count == 1024 && !polynomial.ContainsKey(monomial))
            throw new FormatException("多项式系数或项数超出计算范围。");
        polynomial[monomial] = ERational.Create(numerator, denominator);
    }

    private void Spend()
    {
        if (++_operations > 200_000) throw new FormatException("多项式消元达到计算上限。");
        if ((_operations & 255) == 0) _token.ThrowIfCancellationRequested();
    }

    private static bool Divides(ulong first, ulong second)
    {
        for (; first > 0; first >>= 6, second >>= 6)
            if ((first & 31) > (second & 31)) return false;
        return true;
    }

    private static ulong LeastCommonMultiple(ulong first, ulong second)
    {
        ulong combined = 0;
        for (int shift = 0; first > 0 || second > 0; shift += 6, first >>= 6, second >>= 6)
            combined |= Math.Max(first & 31, second & 31) << shift;
        return combined;
    }

    private static int Compare(ulong first, ulong second, MonomialOrder order)
    {
        if (order == MonomialOrder.Lexicographic) return first.CompareTo(second);
        int degree = Degree(first).CompareTo(Degree(second));
        if (degree != 0) return degree;
        if (order == MonomialOrder.GradedLexicographic) return first.CompareTo(second);
        for (; first != second; first >>= 6, second >>= 6)
        {
            int exponent = (second & 31).CompareTo(first & 31);
            if (exponent != 0) return exponent;
        }
        return 0;
    }

    private static int Degree(ulong monomial)
    {
        int sum = 0;
        for (; monomial > 0; monomial >>= 6) sum += (int)(monomial & 31);
        return sum;
    }
}
