namespace VibeCast.Steam;

/// <summary>A version of a game besides the normal one. Steam calls them betas, also when they are old versions.</summary>
internal sealed record Beta(string Name, string? About, DateTime? Updated);

/// <summary>Which versions a game has and which one is chosen, from the files that Steam keeps on this PC. They are only read.</summary>
internal static class Betas
{
    /// <summary>What Steam calls the normal version in its files, and in its window.</summary>
    public const string Public = "public", None = "None";

    /// <summary>All but the normal one, those with the newest build first.</summary>
    public static IReadOnlyList<Beta> Of(Kv app) =>
        [.. (app["depots", "branches"]?.All ?? []).Where(b => b.Value.Children is not null && !Same(b.Key, null)).Select(b =>
        {
            var when = b.Value.Number("timebuildupdated") is > 0 and var built ? built : b.Value.Number("timeupdated");
            return new Beta(b.Key, b.Value.Text("description") is { } d && d.Trim() is { Length: > 0 } about && about != b.Key ? about : null, when > 0 ? DateTimeOffset.FromUnixTimeSeconds(when).LocalDateTime : null);
        }).OrderByDescending(b => b.Updated ?? DateTime.MinValue)];

    /// <summary>
    /// The one that is chosen for an installed game, or null for the normal one. Where Steam writes it was never seen written down by Valve, so nothing is
    /// made of a manifest that says nothing.
    /// </summary>
    public static string? Chosen(Kv? manifest) => Name(manifest?.Text("UserConfig", "BetaKey"));

    /// <summary>The same for a name: null for the normal version, whatever it is called.</summary>
    public static string? Name(string? name) => name?.Trim() is { Length: > 0 } n && !n.Equals(Public, StringComparison.OrdinalIgnoreCase) ? n : null;
    public static bool Same(string? a, string? b) => string.Equals(Name(a), Name(b), StringComparison.OrdinalIgnoreCase);
}
