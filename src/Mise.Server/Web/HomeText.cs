using System.Globalization;
using Mise.Contracts.Household.V1;
using Mise.Contracts.Plans.V1;
using Mise.Server.Plans;

namespace Mise.Server.Web;

/// <summary>Who's home copy for the plan: tiles, the day sheet, the mark-out sheet and the board (en-AU). Pure.</summary>
public static class HomeText
{
    /// <summary>The absence that has <paramref name="person"/> out for that meal, if any.</summary>
    public static Absence? AbsenceOf(IEnumerable<Absence> absences, string personId, DateOnly date, MealSlot slot)
    {
        var day = Weeks.ToText(date);
        return absences.FirstOrDefault(a => a.PersonId == personId && a.Date == day && a.Slot == slot);
    }

    /// <summary>Who's out for that meal, in the household's order (absences of people no longer here don't count).</summary>
    public static IReadOnlyList<(Person Person, Absence Absence)> Away(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date,
        MealSlot slot)
    {
        var list = new List<(Person, Absence)>();
        foreach (var person in people)
        {
            if (AbsenceOf(absences, person.Id, date, slot) is { } absence) list.Add((person, absence));
        }

        return list;
    }

    /// <summary>Who's home for that meal, in the household's order.</summary>
    public static IReadOnlyList<Person> Home(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date, MealSlot slot) =>
        people.Where(p => AbsenceOf(absences, p.Id, date, slot) is null).ToList();

    /// <summary>
    /// "3 of 4 home · Ella at Nan's", "3 of 4 home · Ella's out", "2 of 4 home · Ella and Sam are out"; null when nobody is out.
    /// </summary>
    public static string? HomeLine(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date, MealSlot slot)
    {
        var away = Away(people, absences, date, slot);
        if (away.Count == 0) return null;
        var count = Count(people.Count - away.Count, people.Count);
        if (away.Count > 1) return $"{count} · {JoinAnd(away.Select(a => a.Person.Name))} are out";
        var (person, absence) = away[0];
        return absence.Note.Trim().Length > 0 ? $"{count} · {person.Name} {Lower(absence.Note)}" : $"{count} · {person.Name}'s out";
    }

    /// <summary>"3 of 4 home".</summary>
    public static string Count(int home, int everyone) => $"{home} of {everyone} home";

    /// <summary>"Ella out, at Nan's" / "Ella out".</summary>
    public static string BoardOut(Absence absence) =>
        absence.Note.Trim().Length > 0 ? $"{absence.PersonName} out, {Lower(absence.Note)}" : $"{absence.PersonName} out";

    /// <summary>"Who's home Friday dinner: 3 of 4. Ella is out, at Nan's. Change": the board cell's link, read whole.</summary>
    public static string BoardLabel(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date, MealSlot slot)
    {
        var away = Away(people, absences, date, slot);
        var outs = away.Select(a => a.Absence.Note.Trim().Length > 0 ? $"{a.Person.Name} is out, {Lower(a.Absence.Note)}." : $"{a.Person.Name} is out.");
        return $"Who's home {MealText.DayName(date)} {SlotWord(slot)}: {people.Count - away.Count} of {people.Count}. {string.Join(" ", outs)} Change";
    }

    /// <summary>"Mum, Dad and Sam: 2½ portions, rounded up to 3." or "Mum and Dad: 2 portions."</summary>
    public static string PortionsLine(IReadOnlyList<Person> home)
    {
        if (home.Count == 0) return "Nobody's home.";
        var total = home.Sum(p => (decimal)p.Portion);
        var serves = Serves(home);
        var portions = $"{PeopleText.Portion((double)total)} {(total > 1 ? "portions" : "portion")}";
        var names = JoinAnd(home.Select(p => p.Name));
        return total == serves ? $"{names}: {portions}." : $"{names}: {portions}, rounded up to {serves.ToString(CultureInfo.InvariantCulture)}.";
    }

    /// <summary>Servings for those home: their portions added up and rounded up (the API's rule).</summary>
    public static int Serves(IEnumerable<Person> home) => (int)Math.Ceiling(home.Sum(p => (decimal)p.Portion));

    /// <summary>The other two meals of the day: "Breakfast and lunch: everyone's home." or "Breakfast: Sam's out. Lunch: …".</summary>
    public static string OtherSlotsHint(IReadOnlyList<Person> people, IReadOnlyList<Absence> absences, DateOnly date, MealSlot slot)
    {
        var others = PlanView.MainSlots.Where(s => s.Slot != slot).Take(2).ToList();
        var lines = new List<string>();
        foreach (var (other, name) in others)
        {
            var away = Away(people, absences, date, other);
            if (away.Count == 1) lines.Add($"{name}: {away[0].Person.Name}'s out.");
            else if (away.Count > 1) lines.Add($"{name}: {JoinAnd(away.Select(a => a.Person.Name))} are out.");
        }

        if (lines.Count > 0) return string.Join(" ", lines);
        return $"{others[0].Name} and {others[1].Name.ToLowerInvariant()}: everyone's home.";
    }

    /// <summary>"Mark Ella out for dinner", "Mark Ella and Sam out for lunch and dinner"; nobody → "Everyone's home".</summary>
    public static string MarkOutButton(IReadOnlyList<string> names, IReadOnlyList<MealSlot> slots)
    {
        if (names.Count == 0) return "Everyone's home";
        var meals = slots.Count == 0 ? "" : " for " + JoinAnd(slots.Order().Select(SlotWord));
        return $"Mark {JoinAnd(names)} out{meals}";
    }

    /// <summary>"Ella, out for dinner at Nan's. Mark home" / "Mum, home for dinner. Mark out".</summary>
    public static string ToggleLabel(Person person, Absence? absence, MealSlot slot)
    {
        if (absence is null) return $"{person.Name}, home for {SlotWord(slot)}. Mark out";
        var where = absence.Note.Trim().Length > 0 ? " " + Lower(absence.Note) : "";
        return $"{person.Name}, out for {SlotWord(slot)}{where}. Mark home";
    }

    /// <summary>Under the name on a day sheet toggle: "Home", "Out", "Out, at Nan's".</summary>
    public static string ToggleSub(Absence? absence) => absence switch
    {
        null => "Home",
        { Note: var note } when note.Trim().Length > 0 => $"Out, {Lower(note)}",
        _ => "Out",
    };

    /// <summary>A mark-out row: "Home · portion 1" / "Out · portion ¾".</summary>
    public static string RowSub(Person person, bool isOut) => $"{(isOut ? "Out" : "Home")} · portion {PeopleText.Portion(person.Portion)}";

    /// <summary>The mark-out sheet's note on what changes: "Friday dinner: 3 home, so it serves 3 and the shopping list buys for 3. …".</summary>
    public static string ServesAlert(DateOnly date, MealSlot slot, IReadOnlyList<Person> home)
    {
        var meal = $"{MealText.DayName(date)} {SlotWord(slot)}";
        if (home.Count == 0) return $"{meal}: nobody's home, so nothing is bought for it.";
        var serves = Serves(home);
        return $"{meal}: {home.Count} home, so it serves {serves} and the shopping list buys for {serves}. If a meal is already planned, its servings change too.";
    }

    /// <summary>"breakfast", "lunch", "dinner".</summary>
    public static string SlotWord(MealSlot slot) => PlanView.SlotName(slot).ToLowerInvariant();

    /// <summary>"Ella", "Ella and Sam", "Mum, Ella and Sam".</summary>
    public static string JoinAnd(IEnumerable<string> words)
    {
        var list = words.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    /// <summary>A note read after a name: "At Nan's" → "at Nan's".</summary>
    private static string Lower(string note)
    {
        var trimmed = note.Trim();
        return trimmed.Length == 0 ? "" : char.ToLower(trimmed[0], CultureInfo.GetCultureInfo("en-AU")) + trimmed[1..];
    }
}
