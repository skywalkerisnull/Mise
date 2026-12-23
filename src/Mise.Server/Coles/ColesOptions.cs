namespace Mise.Server.Coles;

/// <summary>
/// The Coles trolley integration (ADR-0001), as a feature flag (section "Coles"). The whole integration is
/// behind <see cref="Enabled"/>, off by default, so a stock install shows nothing Coles-specific.
/// </summary>
public sealed class ColesOptions
{
    public const string Section = "Coles";

    /// <summary>Whether the Coles integration is switched on at all. Off hides it and refuses its endpoints.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The name the link that fills the trolley gives as where the visit came from (<see cref="ColesTrolleyLink"/>). Any name works.
    /// </summary>
    public string PartnerHost { get; set; } = "mise";

    /// <summary>
    /// The partner name the product search is asked under (<see cref="ProductSearch"/>, ADR-0001 D9). Empty, the default, is no
    /// search: "Find on Coles" then only opens Coles' own.
    /// </summary>
    public string SearchPartner { get; set; } = "";

    public bool CanSearch => Enabled && SearchPartner.Length > 0;
}
