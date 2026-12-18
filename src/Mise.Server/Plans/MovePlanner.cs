using Mise.Contracts.Plans.V1;

namespace Mise.Server.Plans;

/// <summary>An entry on the plan, as much as moving it needs.</summary>
public sealed record PlanItem(Guid Id, DateOnly Date, MealSlot Slot, MealKind Kind, MealEntryStatus Status, Guid? LeftoversOf);

/// <summary>Where an entry ends up.</summary>
public sealed record Relocation(Guid Id, DateOnly Date, MealSlot Slot);

/// <summary>What a move does: the entries it relocates (the moved one first) and the options whose vote it closes.</summary>
public sealed record MovePlan(IReadOnlyList<Relocation> Moves, IReadOnlyList<Guid> ClosedCandidates);

/// <summary>A move the plan's rules don't allow; the message says why, for the family.</summary>
public sealed class MoveRefusedException(string message) : Exception(message);

/// <summary>
/// Works out what moving a meal does: one path for dragging, "Move to…" and "didn't happen". Leftovers follow their
/// meal by the same number of days; a swap sends the target slot's planned meals back to the old night (or the next
/// free one if it has passed); a planned meal landing on an open vote closes it.
/// </summary>
public static class MovePlanner
{
    public const int FreeNightSearchDays = 14;
    public const string CannotMove = "Only planned meals and options can be moved.";
    public const string CannotSwap = "Only planned meals can swap.";
    public const string LeftoversWindow = "Leftovers have to stay 1 to 3 days after the meal they come from.";

    /// <param name="entryId">The meal to move.</param>
    /// <param name="items">Every non-skipped entry from (min(from, to, today) − 3 days) to (max(from, to, today) + 21 days).</param>
    /// <param name="today">The household's today: a swap never sends meals to a night before it.</param>
    /// <param name="titles">Meal titles for refusal messages, where known.</param>
    public static MovePlan Plan(Guid entryId, DateOnly toDate, MealSlot toSlot, bool swap, IReadOnlyList<PlanItem> items, DateOnly today,
        IReadOnlyDictionary<Guid, string>? titles = null)
    {
        var entry = items.FirstOrDefault(i => i.Id == entryId);
        if (entry is null || entry.Status is not (MealEntryStatus.Planned or MealEntryStatus.Candidate)) throw new MoveRefusedException(CannotMove);
        if (swap && entry.Status != MealEntryStatus.Planned) throw new MoveRefusedException(CannotSwap);
        if (entry.Date == toDate && entry.Slot == toSlot) return new MovePlan([], []);

        var moves = new List<Relocation>();
        var moving = new HashSet<Guid>();
        MoveWithFollowers(entry, toDate, toSlot, items, moves, moving);

        if (swap)
        {
            var others = items
                .Where(i => i.Date == toDate && i.Slot == toSlot && i.Status == MealEntryStatus.Planned && !moving.Contains(i.Id))
                .ToList();
            if (others.Count > 0)
            {
                var night = entry.Date >= today ? entry.Date : FreeNight(entry.Slot, toDate, items, moves, today, others[0], titles);
                foreach (var other in others) MoveWithFollowers(other, night, entry.Slot, items, moves, moving);
            }
        }

        var byId = items.ToDictionary(i => i.Id);
        foreach (var move in moves)
        {
            var item = byId[move.Id];
            if (item.Kind != MealKind.Leftovers || item.LeftoversOf is not { } sourceId || !byId.TryGetValue(sourceId, out var source)) continue;
            var sourceDate = moves.FirstOrDefault(m => m.Id == sourceId)?.Date ?? source.Date;
            if (LeftoversRules.CheckSource(source.Kind, source.Status, sourceDate, move.Date) is not null) throw new MoveRefusedException(LeftoversWindow);
        }

        var landings = moves.Where(m => byId[m.Id].Status == MealEntryStatus.Planned).Select(m => (m.Date, m.Slot)).ToHashSet();
        var closed = items
            .Where(i => i.Status == MealEntryStatus.Candidate && !moving.Contains(i.Id) && landings.Contains((i.Date, i.Slot)))
            .Select(i => i.Id)
            .ToList();
        return new MovePlan(moves, closed);
    }

    /// <summary>Moves a meal and its planned or proposed leftovers, which keep their own slot and shift by the same days.</summary>
    private static void MoveWithFollowers(PlanItem mover, DateOnly toDate, MealSlot toSlot, IReadOnlyList<PlanItem> items, List<Relocation> moves, HashSet<Guid> moving)
    {
        var offset = toDate.DayNumber - mover.Date.DayNumber;
        moves.Add(new Relocation(mover.Id, toDate, toSlot));
        moving.Add(mover.Id);
        foreach (var follower in items.Where(i => i.LeftoversOf == mover.Id && i.Kind == MealKind.Leftovers
                     && i.Status is MealEntryStatus.Planned or MealEntryStatus.Candidate && !moving.Contains(i.Id)))
        {
            moves.Add(new Relocation(follower.Id, follower.Date.AddDays(offset), follower.Slot));
            moving.Add(follower.Id);
        }
    }

    /// <summary>The first night from today, other than the target, whose slot has no planned meal once the moves so far are made.</summary>
    private static DateOnly FreeNight(MealSlot slot, DateOnly toDate, IReadOnlyList<PlanItem> items, List<Relocation> moves, DateOnly today,
        PlanItem firstOther, IReadOnlyDictionary<Guid, string>? titles)
    {
        var placed = moves.ToDictionary(m => m.Id);
        var taken = items
            .Where(i => i.Status == MealEntryStatus.Planned)
            .Select(i => placed.TryGetValue(i.Id, out var m) ? (m.Date, m.Slot) : (i.Date, i.Slot))
            .Where(p => p.Slot == slot)
            .Select(p => p.Date)
            .ToHashSet();
        for (var d = today; d < today.AddDays(FreeNightSearchDays); d = d.AddDays(1))
        {
            if (d != toDate && !taken.Contains(d)) return d;
        }

        var title = titles is not null && titles.TryGetValue(firstOther.Id, out var t) ? t : "that meal";
        throw new MoveRefusedException($"There's no free night in the next fortnight for {title}.");
    }
}
