using System.Globalization;

namespace Mise.Server.Recipes;

/// <summary>Renders quantities the way a cook reads them: 1½ rather than 1.5, 0.333 as ⅓.</summary>
public static class QuantityFormatter
{
    private static readonly (decimal Value, string Glyph)[] Fractions =
    [
        (0.125m, "⅛"), (0.25m, "¼"), (1m / 3, "⅓"), (0.375m, "⅜"), (0.5m, "½"),
        (0.625m, "⅝"), (2m / 3, "⅔"), (0.75m, "¾"), (0.875m, "⅞"),
    ];

    public static string Format(double quantity)
    {
        var q = (decimal)quantity;
        if (q <= 0)
        {
            return "";
        }

        // Large amounts (usually grams or millilitres) read better as whole numbers: 333.33 g → 333 g.
        if (q >= 10)
        {
            return Math.Round(q).ToString("0", CultureInfo.InvariantCulture);
        }

        var whole = decimal.Truncate(q);
        var frac = q - whole;
        if (frac < 0.02m)
        {
            return whole.ToString("0", CultureInfo.InvariantCulture);
        }

        if (frac > 0.98m)
        {
            return (whole + 1).ToString("0", CultureInfo.InvariantCulture);
        }

        foreach (var (value, glyph) in Fractions)
        {
            if (Math.Abs(frac - value) < 0.02m)
            {
                return whole == 0 ? glyph : $"{whole:0}{glyph}";
            }
        }

        return Math.Round(q, 2).ToString("0.##", CultureInfo.InvariantCulture);
    }
}
