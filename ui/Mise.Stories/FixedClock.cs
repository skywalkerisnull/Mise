namespace Mise.Stories;

/// <summary>
/// The catalogue's clock, stopped at 5:30 pm on Saturday 19 December 2026 in Brisbane, so stories that show ages,
/// "Tonight" or "Rest of the week" read the same every day.
/// </summary>
public sealed class FixedClock : TimeProvider
{
    public static readonly DateTimeOffset Now = new(2026, 12, 19, 7, 30, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;
}
