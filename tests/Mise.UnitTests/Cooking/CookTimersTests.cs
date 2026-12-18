using Mise.Contracts.Cooking.V1;
using Mise.Server.Cooking;
using Mise.Server.Data;

namespace Mise.UnitTests.Cooking;

public class CookTimersTests
{
    private static readonly DateTimeOffset T = new(2032, 1, 3, 8, 0, 0, TimeSpan.Zero);

    private static CookSessionTimerEntity Timer(int seconds = 480) =>
        new() { Id = Guid.NewGuid(), DurationSeconds = seconds, State = CookSessionTimerEntity.Stopped };

    [Fact]
    public void Running_past_its_end_is_done()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        Assert.Equal(CookTimerState.Running, CookTimers.StateAt(timer, T.AddSeconds(479)));
        Assert.Equal(CookTimerState.Done, CookTimers.StateAt(timer, T.AddSeconds(480)));
        Assert.Equal(CookTimerState.Done, CookTimers.StateAt(timer, T.AddHours(1)));
        Assert.Equal(0, CookTimers.RemainingSeconds(timer, T.AddHours(1)));
    }

    [Fact]
    public void Starting_runs_it_for_its_length()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        Assert.Equal(T.AddSeconds(480), timer.EndsAt);
        Assert.Equal(480, CookTimers.RemainingSeconds(timer, T));
        Assert.Equal(380, CookTimers.RemainingSeconds(timer, T.AddSeconds(100)));
    }

    [Fact]
    public void Starting_a_running_timer_changes_nothing()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);
        CookTimers.Start(timer, T.AddSeconds(60));

        Assert.Equal(T.AddSeconds(480), timer.EndsAt);
    }

    [Fact]
    public void Pausing_keeps_whats_left()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        CookTimers.Pause(timer, T.AddSeconds(100));

        Assert.Equal(CookTimerState.Paused, CookTimers.StateAt(timer, T.AddHours(1)));
        Assert.Null(timer.EndsAt);
        Assert.Equal(380, timer.RemainingSeconds);
        Assert.Equal(380, CookTimers.RemainingSeconds(timer, T.AddHours(1)));
    }

    [Fact]
    public void Pausing_rounds_what_is_left_up()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        CookTimers.Pause(timer, T.AddSeconds(100.4));

        Assert.Equal(380, timer.RemainingSeconds);
    }

    [Fact]
    public void Starting_a_paused_timer_resumes_it()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);
        CookTimers.Pause(timer, T.AddSeconds(100));

        CookTimers.Start(timer, T.AddSeconds(1000));

        Assert.Equal(CookTimerState.Running, CookTimers.StateAt(timer, T.AddSeconds(1000)));
        Assert.Equal(T.AddSeconds(1380), timer.EndsAt);
        Assert.Equal(0, timer.RemainingSeconds);
    }

    [Fact]
    public void Starting_a_stopped_timer_restarts_it_full()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);
        CookTimers.Stop(timer);
        Assert.Equal(CookTimerState.Stopped, CookTimers.StateAt(timer, T));
        Assert.Null(timer.EndsAt);

        CookTimers.Start(timer, T.AddSeconds(200));

        Assert.Equal(T.AddSeconds(680), timer.EndsAt);
    }

    [Fact]
    public void Starting_a_done_timer_restarts_it_full()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        CookTimers.Start(timer, T.AddSeconds(600));

        Assert.Equal(T.AddSeconds(1080), timer.EndsAt);
    }

    [Fact]
    public void Pausing_a_done_timer_stops_it()
    {
        var timer = Timer();
        CookTimers.Start(timer, T);

        CookTimers.Pause(timer, T.AddSeconds(600));

        Assert.Equal(CookTimerState.Stopped, CookTimers.StateAt(timer, T.AddSeconds(600)));
        Assert.Null(timer.EndsAt);
        Assert.Equal(0, timer.RemainingSeconds);
    }

    [Fact]
    public void Pausing_a_paused_or_stopped_timer_changes_nothing()
    {
        var timer = Timer();
        CookTimers.Pause(timer, T);
        Assert.Equal(CookTimerState.Stopped, CookTimers.StateAt(timer, T));

        CookTimers.Start(timer, T);
        CookTimers.Pause(timer, T.AddSeconds(100));
        CookTimers.Pause(timer, T.AddSeconds(200));
        Assert.Equal(380, timer.RemainingSeconds);
    }
}
