namespace Mise.Server.Coles;

/// <summary>
/// The Coles trolley integration (ADR-0001), as a feature flag (section "Coles"). The whole integration is
/// behind <see cref="Enabled"/>: off by default, because it isn't shippable yet (the browser extension isn't
/// built and the Coles terms of service haven't been checked), and Mise is internet-facing. Turn it on, per
/// environment, only once it's ready.
/// </summary>
public sealed class ColesOptions
{
    public const string Section = "Coles";

    /// <summary>Whether the Coles integration is switched on at all. Off hides it and refuses its endpoints.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// The partner identity the integration would present itself as: Mise's own. Reserved: nothing reads it yet.
    /// </summary>
    public string PartnerHost { get; set; } = "mise";
}
