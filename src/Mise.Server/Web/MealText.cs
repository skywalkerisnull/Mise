namespace Mise.Server.Web;

/// <summary>
/// Words the plan screens use for meals (en-AU, sentence case). Pure: no services, no clock.
/// </summary>
public static class MealText
{
    /// <summary>How often a takeaway place has been ordered from: "Not ordered yet", "Ordered once", "Ordered twice", "Ordered 6 times".</summary>
    public static string Ordered(int count) => count switch
    {
        <= 0 => "Not ordered yet",
        1 => "Ordered once",
        2 => "Ordered twice",
        _ => $"Ordered {count} times",
    };
}
