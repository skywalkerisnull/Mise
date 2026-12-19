namespace Mise.Stories;

/// <summary>The catalogue's entry point: <c>dotnet run --project ui/Mise.Stories</c> (http://localhost:5610).</summary>
/// <remarks>Not static, so the e2e tests can name it in <c>WebApplicationFactory&lt;Program&gt;</c>.</remarks>
public sealed class Program
{
    private Program()
    {
    }

    public static void Main(string[] args) => StoriesHost.Build(args).Run();
}
