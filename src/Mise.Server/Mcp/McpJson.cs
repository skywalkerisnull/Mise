using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Google.Protobuf;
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
public enum Meal { Breakfast, Lunch, Dinner }

[JsonConverter(typeof(JsonStringEnumConverter<Place>))]
public enum Place { Pantry, Fridge, Garden }

[JsonConverter(typeof(JsonStringEnumConverter<Done>))]
public enum Done { Rare, MediumRare, Medium, MediumWell, WellDone }

internal static class McpEnums
{
    public static MealSlot Slot(this Meal meal) => meal switch
    {
        Meal.Breakfast => MealSlot.Breakfast,
        Meal.Lunch => MealSlot.Lunch,
        _ => MealSlot.Dinner,
    };
}
