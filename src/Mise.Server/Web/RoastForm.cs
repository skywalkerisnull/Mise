using Mise.Contracts.Cooking.V1;

namespace Mise.Server.Web;

/// <summary>The roasting profile edit form: one minutes-per-kg and core temperature pair per doneness; blanks are left out.</summary>
public sealed class RoastForm
{
    public static readonly Doneness[] All = [Doneness.Rare, Doneness.MediumRare, Doneness.Medium, Doneness.MediumWell, Doneness.WellDone];

    public string? Id { get; set; }
    public string? Name { get; set; }
    public int OvenC { get; set; } = 180;
    public int BenchMinutes { get; set; }
    public int InitialMinutes { get; set; }
    public string? InitialNote { get; set; }
    public int RestMinutes { get; set; }
    public string? Notes { get; set; }
    // Indexed by doneness number - 1.
    public double?[] MinutesPerKg { get; set; } = new double?[5];
    public int?[] TargetCoreC { get; set; } = new int?[5];

    public RoastProfile ToProfile()
    {
        var p = new RoastProfile
        {
            Id = Id ?? "",
            Name = Name ?? "",
            OvenC = OvenC,
            BenchMinutes = BenchMinutes,
            InitialMinutes = InitialMinutes,
            InitialNote = InitialNote ?? "",
            RestMinutes = RestMinutes,
            Notes = Notes ?? "",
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
