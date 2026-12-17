namespace Mise.Server.Web;

public static class Time
{
    public static string Format(int minutes) => minutes switch
    {
        <= 0 => "",
        < 60 => $"{minutes} min",
        _ when minutes % 60 == 0 => $"{minutes / 60} h",
        _ => $"{minutes / 60} h {minutes % 60} min",
    };
}
