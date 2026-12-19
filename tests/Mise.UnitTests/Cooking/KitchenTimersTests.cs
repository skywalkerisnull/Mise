using Mise.Contracts.Cooking.V1;
using Mise.Server.Cooking;
using Mise.Server.Data;

namespace Mise.UnitTests.Cooking;

public class KitchenTimersTests
{
    private static readonly DateTimeOffset T = new(2032, 1, 3, 18, 0, 0, TimeSpan.Zero);

    private static KitchenTimerEntity Pasta(int seconds = 600) => KitchenTimers.Create("Pasta", seconds, null, null, T);

    [Fact]
    public void A_new_timer_runs_from_now_for_its_length()
    {
        var timer = Pasta();

        Assert.Equal(KitchenTimerState.Running, KitchenTimers.StateAt(timer, T));
        Assert.Equal(T, timer.StartedAt);
        Assert.Equal(T.AddMinutes(10), timer.EndsAt);
        Assert.Equal(600, KitchenTimers.RemainingSeconds(timer, T));
        Assert.Equal(599, KitchenTimers.RemainingSeconds(timer, T.AddMilliseconds(1500)));
        Assert.Equal(T, timer.UpdatedAt);
    }

    [Fact]
    public void Running_past_its_end_reads_as_done()
    {
        var timer = Pasta(1);

        Assert.Equal(KitchenTimerState.Running, KitchenTimers.StateAt(timer, T.AddMilliseconds(999)));
        Assert.Equal(KitchenTimerState.Done, KitchenTimers.StateAt(timer, T.AddSeconds(1)));
        Assert.Equal(KitchenTimerState.Done, KitchenTimers.StateAt(timer, T.AddDays(1)));
        Assert.Equal(0, KitchenTimers.RemainingSeconds(timer, T.AddDays(1)));
    }

    [Fact]
    public void Pausing_keeps_what_is_left_and_resuming_runs_it_out()
    {
        var timer = Pasta();

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.Pause(timer, T.AddSeconds(100.4)));
        Assert.Equal(KitchenTimerState.Paused, KitchenTimers.StateAt(timer, T.AddHours(2)));
        Assert.Equal(500, KitchenTimers.RemainingSeconds(timer, T.AddHours(2)));
        Assert.Null(timer.EndsAt);

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.Resume(timer, T.AddHours(2)));
        Assert.Equal(KitchenTimerState.Running, KitchenTimers.StateAt(timer, T.AddHours(2)));
        Assert.Equal(T.AddHours(2).AddSeconds(500), timer.EndsAt);
        Assert.Equal(T.AddHours(2), timer.StartedAt);
        Assert.Equal(0, timer.PausedRemainingSeconds);
    }

    [Fact]
    public void Pausing_twice_and_resuming_a_running_timer_change_nothing()
    {
        var timer = Pasta();
        Assert.Equal(KitchenTimerChange.Unchanged, KitchenTimers.Resume(timer, T.AddSeconds(5)));
        Assert.Equal(T.AddMinutes(10), timer.EndsAt);

        KitchenTimers.Pause(timer, T.AddSeconds(5));
        Assert.Equal(KitchenTimerChange.Unchanged, KitchenTimers.Pause(timer, T.AddSeconds(50)));
        Assert.Equal(595, timer.PausedRemainingSeconds);
    }

    [Fact]
    public void A_done_timer_cannot_be_paused_or_resumed()
    {
        var timer = Pasta(60);

        Assert.Equal(KitchenTimerChange.Finished, KitchenTimers.Pause(timer, T.AddMinutes(2)));
        Assert.Equal(KitchenTimerChange.Finished, KitchenTimers.Resume(timer, T.AddMinutes(2)));
        Assert.Equal(KitchenTimerState.Done, KitchenTimers.StateAt(timer, T.AddMinutes(2)));
    }

    [Fact]
    public void Adding_a_minute_to_a_running_timer_ends_it_a_minute_later()
    {
        var timer = Pasta();

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.AddTime(timer, 60, T.AddMinutes(4)));
        Assert.Equal(T.AddMinutes(11), timer.EndsAt);
        Assert.Equal(660, timer.DurationSeconds);
        Assert.Equal(T.AddMinutes(4), timer.UpdatedAt);
    }

    [Fact]
    public void Adding_a_minute_to_a_paused_timer_leaves_it_paused_with_more_left()
    {
        var timer = Pasta();
        KitchenTimers.Pause(timer, T.AddMinutes(4));

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.AddTime(timer, 60, T.AddMinutes(9)));
        Assert.Equal(KitchenTimerState.Paused, KitchenTimers.StateAt(timer, T.AddMinutes(9)));
        Assert.Equal(420, timer.PausedRemainingSeconds);
    }

    [Fact]
    public void Adding_a_minute_to_a_done_timer_runs_it_again_for_a_minute_from_now()
    {
        var timer = Pasta();
        var later = T.AddMinutes(13);

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.AddTime(timer, 60, later));
        Assert.Equal(KitchenTimerState.Running, KitchenTimers.StateAt(timer, later));
        Assert.Equal(later.AddMinutes(1), timer.EndsAt);
        Assert.Equal(later, timer.StartedAt);
        Assert.Equal(60, KitchenTimers.RemainingSeconds(timer, later));
    }

    [Fact]
    public void A_timer_cannot_run_past_a_day_in_all()
    {
        var timer = Pasta(KitchenTimers.MaxSeconds - 30);

        Assert.Equal(KitchenTimerChange.TooLong, KitchenTimers.AddTime(timer, 60, T));
        Assert.Equal(KitchenTimers.MaxSeconds - 30, timer.DurationSeconds);
        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.AddTime(timer, 30, T));
    }

    [Fact]
    public void Dismissing_silences_it_whatever_it_was_up_to_and_twice_changes_nothing()
    {
        var timer = Pasta(60);

        Assert.Equal(KitchenTimerChange.Changed, KitchenTimers.Dismiss(timer, T.AddMinutes(2)));
        Assert.Equal(KitchenTimerState.Dismissed, KitchenTimers.StateAt(timer, T.AddMinutes(2)));
        Assert.Null(timer.EndsAt);
        Assert.Equal(0, KitchenTimers.RemainingSeconds(timer, T.AddMinutes(2)));
        Assert.Equal(KitchenTimerChange.Unchanged, KitchenTimers.Dismiss(timer, T.AddMinutes(3)));
        Assert.Equal(T.AddMinutes(2), timer.UpdatedAt);
    }

    [Fact]
    public void A_dismissed_timer_takes_no_more_changes()
    {
        var timer = Pasta();
        KitchenTimers.Dismiss(timer, T);

        Assert.Equal(KitchenTimerChange.Dismissed, KitchenTimers.AddTime(timer, 60, T));
        Assert.Equal(KitchenTimerChange.Dismissed, KitchenTimers.Pause(timer, T));
        Assert.Equal(KitchenTimerChange.Dismissed, KitchenTimers.Resume(timer, T));
    }

    [Fact]
    public void Listed_are_the_running_paused_and_recently_done()
    {
        var running = Pasta();
        var paused = Pasta();
        KitchenTimers.Pause(paused, T);
        var dismissed = Pasta();
        KitchenTimers.Dismiss(dismissed, T);
        var done = Pasta(60);
        var now = T.AddMinutes(1);

        Assert.True(KitchenTimers.IsListed(running, now));
        Assert.True(KitchenTimers.IsListed(paused, now));
        Assert.True(KitchenTimers.IsListed(done, now));
        Assert.False(KitchenTimers.IsListed(dismissed, now));
        Assert.True(KitchenTimers.IsListed(done, T.AddMinutes(1).AddHours(12)));
        Assert.False(KitchenTimers.IsListed(done, T.AddMinutes(1).AddHours(12).AddSeconds(1)));
    }

    [Fact]
    public void They_are_ordered_done_first_then_soonest_to_end_then_least_left_paused()
    {
        var rice = KitchenTimers.Create("Rice", 900, null, null, T);
        var eggs = KitchenTimers.Create("Eggs", 420, null, null, T);
        var bread = KitchenTimers.Create("Bread", 2400, null, null, T);
        KitchenTimers.Pause(bread, T);
        var peas = KitchenTimers.Create("Peas", 1800, null, null, T);
        KitchenTimers.Pause(peas, T.AddMinutes(20));
        var toast = KitchenTimers.Create("Toast", 60, null, null, T);
        var now = T.AddMinutes(2);

        var order = KitchenTimers.Order([rice, eggs, bread, peas, toast], now).Select(t => t.Label);

        Assert.Equal(["Toast", "Eggs", "Rice", "Peas", "Bread"], order);
    }

    [Fact]
    public void The_stamp_is_the_change_time_in_microseconds()
    {
        Assert.Equal(T.ToUnixTimeMilliseconds() * 1000, KitchenTimers.Stamp(T));
        Assert.True(KitchenTimers.Stamp(T.AddTicks(10)) > KitchenTimers.Stamp(T));
    }

    [Fact]
    public void Times_are_kept_to_the_microsecond_as_postgres_stores_them()
    {
        var at = T.AddTicks(1234567);

        Assert.Equal(T.AddTicks(1234560), KitchenTimers.ToMicroseconds(at));
        Assert.Equal(TimeSpan.Zero, KitchenTimers.ToMicroseconds(at.ToOffset(TimeSpan.FromHours(10))).Offset);
    }
}
