using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Google.Protobuf;
using Mise.Contracts.Cooking.V1;
using Mise.Contracts.Plans.V1;

namespace Mise.Server.Mcp;

/// <summary>Tool answers: the API's own messages in proto JSON, so an assistant reads the same names the proto documents.</summary>
internal static class McpJson
{
    public static string Of(IMessage message) => JsonFormatter.Default.Format(message);

    public static string Of(params (string Name, object? Value)[] parts)
    {
        var json = new JsonObject();
        foreach (var (name, value) in parts) json[name] = Node(value);
        return json.ToJsonString();
    }

    private static JsonNode? Node(object? value) => value switch
    {
        null => null,
        IMessage m => JsonNode.Parse(JsonFormatter.Default.Format(m)),
        IEnumerable<IMessage> many => new JsonArray([.. many.Select(m => JsonNode.Parse(JsonFormatter.Default.Format(m)))]),
        bool b => b,
        int i => i,
        _ => value.ToString(),
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<Meal>))]
public enum Meal { Breakfast, Lunch, Snacks, Dinner, Supper }

[JsonConverter(typeof(JsonStringEnumConverter<ServedAs>))]
public enum ServedAs { Entree = 1, Main, Sauce, Side, Dessert }

[JsonConverter(typeof(JsonStringEnumConverter<Place>))]
public enum Place { Pantry, Fridge, Garden, Freezer }

[JsonConverter(typeof(JsonStringEnumConverter<Done>))]
public enum Done { Rare, MediumRare, Medium, MediumWell, WellDone }

/// <summary>The API methods a tool covers. A test fails when one has no tool, so MCP can always do what the app can.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class RpcAttribute(params string[] names) : Attribute
{
    public IReadOnlyList<string> Names { get; } = names;
}

internal static class McpEnums
{
    public static Doneness ToDoneness(this Done? done) => done switch
    {
        Done.Rare => Doneness.Rare,
        Done.MediumRare => Doneness.MediumRare,
        Done.Medium => Doneness.Medium,
        Done.MediumWell => Doneness.MediumWell,
        Done.WellDone => Doneness.WellDone,
        _ => Doneness.Unspecified,
    };

    public static MealSlot Slot(this Meal meal) => meal switch
    {
        Meal.Breakfast => MealSlot.Breakfast,
        Meal.Lunch => MealSlot.Lunch,
        Meal.Snacks => MealSlot.Snacks,
        Meal.Supper => MealSlot.Supper,
        _ => MealSlot.Dinner,
    };
}
