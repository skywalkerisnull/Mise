using System.Net;
using System.Text.Json;
using System.Xml;
using AngleSharp.Html.Parser;
using Mise.Contracts.Recipes.V1;

namespace Mise.Server.Recipes;

public sealed class RecipeImportException(string message) : Exception(message);

/// <summary>Fetches a recipe page and reads its schema.org Recipe (JSON-LD) into a draft.</summary>
public sealed class RecipeImporter(HttpClient http, ILogger<RecipeImporter> logger)
{
    public const string HttpClientName = "recipe-import";
    private const int MaxBytes = 3 * 1024 * 1024;

    public async Task<Recipe> ImportAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new RecipeImportException("Enter a full http or https address.");
        }

        string html;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml");
            request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (compatible; MiseRecipeImport/1.0)");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new RecipeImportException($"The page returned {(int)response.StatusCode}.");
            }

            html = await ReadCappedAsync(response, ct);
        }
        catch (HttpRequestException ex)
        {
            logger.LogInformation(ex, "Recipe import fetch failed for {Host}", uri.Host);
            throw new RecipeImportException("Couldn't fetch that page.");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RecipeImportException("The page took too long to respond.");
        }

        var recipe = ExtractFromHtml(html) ?? throw new RecipeImportException("No recipe found on that page.");
        recipe.SourceUrl = uri.ToString();
        return recipe;
    }

    private static async Task<string> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
            {
                throw new RecipeImportException("That page is too large to import.");
            }

            buffer.Write(chunk, 0, read);
        }

        var charset = response.Content.Headers.ContentType?.CharSet;
        var encoding = System.Text.Encoding.UTF8;
        if (!string.IsNullOrEmpty(charset))
        {
            try { encoding = System.Text.Encoding.GetEncoding(charset.Trim('"')); } catch (ArgumentException) { }
        }

        return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Reads the first schema.org Recipe found in the page's JSON-LD blocks.</summary>
    public static Recipe? ExtractFromHtml(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        foreach (var script in document.QuerySelectorAll("script[type='application/ld+json']"))
        {
            JsonDocument json;
            try
            {
                json = JsonDocument.Parse(script.TextContent, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            }
            catch (JsonException)
            {
                continue;
            }

            using (json)
            {
                var node = FindRecipe(json.RootElement);
                if (node is { } found)
                {
                    return Map(found);
                }
            }
        }

        return null;
    }

    private static JsonElement? FindRecipe(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (FindRecipe(item) is { } r) return r;
                }

                return null;
            case JsonValueKind.Object:
                if (IsRecipeType(element)) return element;
                if (element.TryGetProperty("@graph", out var graph) && FindRecipe(graph) is { } g) return g;
                if (element.TryGetProperty("mainEntity", out var main) && FindRecipe(main) is { } m) return m;
                return null;
            default:
                return null;
        }
    }

    private static bool IsRecipeType(JsonElement obj)
    {
        if (!obj.TryGetProperty("@type", out var type)) return false;
        return type.ValueKind switch
        {
            JsonValueKind.String => string.Equals(type.GetString(), "Recipe", StringComparison.OrdinalIgnoreCase),
            JsonValueKind.Array => type.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && string.Equals(t.GetString(), "Recipe", StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };
    }

    private static Recipe Map(JsonElement r)
    {
        var recipe = new Recipe
        {
            Title = Clean(Text(r, "name")),
            Description = Clean(Text(r, "description")),
            Servings = ParseYield(r),
            PrepMinutes = Minutes(Text(r, "prepTime")),
            CookMinutes = Minutes(Text(r, "cookTime")),
        };

        if (recipe.Title.Length > 200) recipe.Title = recipe.Title[..200];
        if (recipe.Description.Length > 4000) recipe.Description = recipe.Description[..4000];

        if (r.TryGetProperty("recipeIngredient", out var ingredients) || r.TryGetProperty("ingredients", out ingredients))
        {
            recipe.Ingredients.AddRange(IngredientParser.ParseLines(Strings(ingredients).Select(Clean)));
        }

        if (r.TryGetProperty("recipeInstructions", out var instructions))
        {
            recipe.Steps.AddRange(Steps(instructions).Select(Clean).Where(s => s.Length > 0));
        }

        var tags = new List<string>();
        foreach (var key in new[] { "keywords", "recipeCategory", "recipeCuisine" })
        {
            if (r.TryGetProperty(key, out var value))
            {
                tags.AddRange(Strings(value).SelectMany(s => s.Split(',')));
            }
        }

        recipe.Tags.AddRange(tags.Select(t => Clean(t).ToLowerInvariant()).Where(t => t.Length is > 0 and <= 50).Distinct().Take(20));
        return recipe;
    }

    private static IEnumerable<string> Steps(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                // A single block of text: split on line breaks so each step stands alone.
                foreach (var line in (element.GetString() ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    yield return line;
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    foreach (var step in Steps(item))
                        yield return step;
                break;
            case JsonValueKind.Object:
                if (element.TryGetProperty("itemListElement", out var items))
                {
                    foreach (var step in Steps(items)) yield return step;
                }
                else if (Text(element, "text") is { Length: > 0 } text)
                {
                    yield return text;
                }
                else if (Text(element, "name") is { Length: > 0 } name)
                {
                    yield return name;
                }

                break;
        }
    }

    private static int ParseYield(JsonElement r)
    {
        if (!r.TryGetProperty("recipeYield", out var y)) return 4;
        foreach (var s in Strings(y))
        {
            var digits = new string(s.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n is >= 1 and <= 100) return n;
        }

        if (y.ValueKind == JsonValueKind.Number && y.TryGetInt32(out var num) && num is >= 1 and <= 100) return num;
        return 4;
    }

    private static int Minutes(string iso)
    {
        if (string.IsNullOrWhiteSpace(iso)) return 0;
        try
        {
            return (int)Math.Min(XmlConvert.ToTimeSpan(iso.Trim()).TotalMinutes, 10_000);
        }
        catch (FormatException)
        {
            return 0;
        }
    }

    private static string Text(JsonElement obj, string property) =>
        obj.TryGetProperty(property, out var value) ? Strings(value).FirstOrDefault() ?? "" : "";

    private static IEnumerable<string> Strings(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                yield return value.GetString() ?? "";
                break;
            case JsonValueKind.Number:
                yield return value.GetRawText();
                break;
            case JsonValueKind.Array:
                foreach (var item in value.EnumerateArray())
                    foreach (var s in Strings(item))
                        yield return s;
                break;
            case JsonValueKind.Object when value.TryGetProperty("name", out var name):
                foreach (var s in Strings(name)) yield return s;
                break;
        }
    }

    // JSON-LD often carries HTML entities and stray markup.
    private static string Clean(string s)
    {
        var decoded = WebUtility.HtmlDecode(WebUtility.HtmlDecode(s ?? ""));
        if (decoded.Contains('<'))
        {
            decoded = new HtmlParser().ParseDocument("<body>" + decoded + "</body>").Body?.TextContent ?? decoded;
        }

        return string.Join(' ', decoded.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
