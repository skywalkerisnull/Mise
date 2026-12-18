namespace Mise.Server.Web.Components.Ui;

/// <summary>Helpers shared by the form field components.</summary>
internal static class Field
{
    /// <summary>The <c>aria-describedby</c> value for the given ids, or null when there are none.</summary>
    public static string? DescribedBy(params string?[] ids)
    {
        var joined = Css.Join(ids);
        return joined.Length == 0 ? null : joined;
    }
}
