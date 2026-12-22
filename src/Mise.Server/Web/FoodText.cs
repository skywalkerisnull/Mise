namespace Mise.Server.Web;

/// <summary>Food names as written in different recipes, shown side by side alike.</summary>
public static class FoodText
{
    /// <summary>
    /// "Parmesan Cheese" → "Parmesan cheese", "pine nuts" → "Pine nuts": a capital first letter and the other words in lower
    /// case, except words written all in capitals ("BBQ sauce").
    /// </summary>
    public static string Name(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (i == 0) words[i] = char.ToUpperInvariant(w[0]) + w[1..];
            else if (w.Length > 1 && char.IsUpper(w[0]) && !w.Skip(1).Any(char.IsUpper)) words[i] = char.ToLowerInvariant(w[0]) + w[1..];
        }

        return string.Join(' ', words);
    }
}
