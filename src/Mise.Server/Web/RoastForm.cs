using Mise.Contracts.Cooking.V1;

namespace Mise.Server.Web;

/// <summary>
/// The roasting guide edit form, as typed: blank numbers stay blank (null), so a refused save shows them as they were.
/// One minutes-per-kg and core temperature pair per doneness; a row missing either is left out of the guide.
/// </summary>
public sealed class RoastForm
{
    public static readonly Doneness[] All = [Doneness.Rare, Doneness.MediumRare, Doneness.Medium, Doneness.MediumWell, Doneness.WellDone];

    public string? Name { get; set; }
    /// <summary>Blank is sent as 0, which the API refuses beside the field.</summary>
    public int? OvenC { get; set; }
    public int? BenchMinutes { get; set; }
    public int? InitialMinutes { get; set; }
    public string? InitialNote { get; set; }
    public int? RestMinutes { get; set; }
    public string? Notes { get; set; }
    // Indexed by doneness number - 1.
    public double?[] MinutesPerKg { get; set; } = new double?[5];
    public int?[] TargetCoreC { get; set; } = new int?[5];

    /// <summary>A new guide: a 180 °C oven, everything else blank.</summary>
    public static RoastForm New() => new() { OvenC = 180 };

    public static RoastForm From(RoastProfile p)
    {
        var form = new RoastForm
        {
            Name = p.Name,
            OvenC = p.OvenC > 0 ? p.OvenC : 180,
            BenchMinutes = p.BenchMinutes,
            InitialMinutes = p.InitialMinutes,
            InitialNote = p.InitialNote,
            RestMinutes = p.RestMinutes,
            Notes = p.Notes,
        };
        foreach (var t in p.Timings)
        {
            var i = Array.IndexOf(All, t.Doneness);
            if (i < 0) continue;
            form.MinutesPerKg[i] = t.MinutesPerKg;
            form.TargetCoreC[i] = t.TargetCoreC;
        }

        return form;
    }

    /// <summary>The API's field (as it names it in a refusal) for each control on the form; <c>timings</c> is the doneness table.</summary>
    public static readonly IReadOnlyDictionary<string, string> Fields = new Dictionary<string, string>
    {
        ["name"] = "name",
        ["oven_c"] = "oven",
        ["bench_minutes"] = "bench",
        ["rest_minutes"] = "rest",
        ["initial_minutes"] = "initial",
        ["initial_note"] = "initialNote",
        ["notes"] = "notes",
        ["timings"] = "timings",
    };

    public RoastProfile ToProfile(string? id)
    {
        var p = new RoastProfile
        {
            Id = id ?? "",
            Name = Name?.Trim() ?? "",
            OvenC = OvenC ?? 0,
            BenchMinutes = BenchMinutes ?? 0,
            InitialMinutes = InitialMinutes ?? 0,
            InitialNote = InitialNote?.Trim() ?? "",
            RestMinutes = RestMinutes ?? 0,
            Notes = Notes?.Trim() ?? "",
        };
        for (var i = 0; i < All.Length; i++)
        {
            if (i < MinutesPerKg.Length && MinutesPerKg[i] is { } mpk && i < TargetCoreC.Length && TargetCoreC[i] is { } core)
            {
                p.Timings.Add(new RoastTiming { Doneness = All[i], MinutesPerKg = mpk, TargetCoreC = core });
            }
        }

        return p;
    }
}
