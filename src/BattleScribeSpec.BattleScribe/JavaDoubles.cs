namespace BattleScribeSpec;

/// <summary>
/// HOW A DOUBLE FROM BATTLESCRIBE'S JAVA MODEL BECOMES A DECIMAL IN WHAT THIS ADAPTER REPORTS: the way
/// the cast <c>(decimal)aDouble</c> did it up to .NET 10, which rounds to 15 significant digits. The
/// specs pin that result: <c>cost/cost-fractional-double-divergence</c> records this adapter's 0.1 x 3
/// as 0.3 (the desktop driver, which passes the double through, reports 0.30000000000000004), and
/// five other fractional-cost specs expect 0.2, 0.3 and 0.8 from it. .NET 11 made the cast correctly
/// rounded, so the same double now comes out as 0.3000000000000000444089209850, and there is no
/// switch to restore the old conversion ("Decimal and BigInteger floating-point conversions are
/// correctly rounded", .NET 11 breaking changes). Hence this copy of it.
/// </summary>
/// <remarks>
/// A port of <c>Decimal.DecCalc.VarDecFromR8</c> from dotnet/runtime's release/10.0 branch (MIT
/// licence, .NET Foundation), not an approximation of it: formatting the double with "G15" and
/// parsing that, which Microsoft suggests, gives a different decimal for roughly one double in a
/// thousand that a subtraction of two short decimals produces (the old algorithm scales in double
/// arithmetic before it rounds, so -52.32000000000005 became -52.32, where "G15" gives
/// -52.3200000000001), and the scale of the result differs too (0.10 against 0.1). Checked when it was
/// written on 3.6 million doubles (cost-like sums, differences, products and quotients, random values
/// and bit patterns, the edges of decimal's range): on .NET 10 it matched the cast in every bit and in
/// every overflow, and on .NET 11 it gave the same results as .NET 10's cast, where .NET 11's own cast
/// differed for 2.4 million of them.
/// </remarks>
internal static class JavaDoubles
{
    private const int MaxScale = 28;

    // The original's table, as literals: Math.Pow is not guaranteed to produce these exact doubles.
    private static ReadOnlySpan<double> DoublePowers10 =>
    [
        1, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9,
        1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19,
        1e20, 1e21, 1e22, 1e23, 1e24, 1e25, 1e26, 1e27, 1e28,
    ];

    public static decimal ToDecimal(double value)
    {
        // The most we can scale by is 10^28, which is just above 2^93: a double with an exponent
        // below -94 rounds to zero, and one above 96 does not fit (NaN and the infinities included).
        var exp = (int)((BitConverter.DoubleToUInt64Bits(value) >> 52) & 0x7FF) - 1022;
        if (exp < -94)
        {
            return 0m;
        }

        if (exp > 96)
        {
            throw new OverflowException("Value was either too large or too small for a Decimal.");
        }

        var negative = value < 0;
        var dbl = Math.Abs(value);

        // Round to a 15-digit integer: the most powers of ten the value can have is its binary
        // exponent times log10(2), in 16.16 fixed point (0.30103 * 65536 = 19728.3).
        var power = 14 - ((exp * 19728) >> 16);
        if (power >= 0)
        {
            if (power > MaxScale)
            {
                power = MaxScale;
            }

            dbl *= DoublePowers10[power];
        }
        else if (power != -1 || dbl >= 1E15)
        {
            dbl /= DoublePowers10[-power];
        }
        else
        {
            power = 0;
        }

        if (dbl < 1E14 && power < MaxScale)
        {
            dbl *= 10;
            power++;
        }

        var mant = (ulong)(long)Math.Round(dbl);
        if (mant == 0)
        {
            return 0m;
        }

        decimal result;
        if (power < 0)
        {
            result = mant * Pow10(-power);
        }
        else
        {
            // Factor out the powers of ten the scale allows, as the original does (8, 4, 2, 1 at a
            // time, at most 14), which is why some results keep a trailing zero.
            var lmax = Math.Min(power, 14);
            FactorOut(8, 0xFF, 100_000_000);
            FactorOut(4, 0xF, 10_000);
            FactorOut(2, 3, 100);
            FactorOut(1, 1, 10);
            result = new decimal((int)(uint)mant, (int)(uint)(mant >> 32), 0, false, (byte)power);

            void FactorOut(int digits, ulong lowBits, ulong den)
            {
                if ((mant & lowBits) == 0 && lmax >= digits)
                {
                    var div = mant / den;
                    if ((uint)mant == (uint)(div * den))
                    {
                        mant = div;
                        power -= digits;
                        lmax -= digits;
                    }
                }
            }
        }

        return negative ? -result : result;
    }

    private static decimal Pow10(int power)
    {
        var p = 1m;
        for (var i = 0; i < power; i++)
        {
            p *= 10;
        }

        return p;
    }
}
