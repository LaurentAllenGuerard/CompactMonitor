namespace CompactPerf;

/// <summary>
/// The project's public addresses, shown in the About dialog. The same account names are in .github/FUNDING.yml
/// and README.md: replace KOFI_NAME and PATREON_NAME in all three once the pages exist. Until then the About
/// dialog leaves those links out (<see cref="IsSet"/>).
/// </summary>
public static class Links
{
    public static Uri Repo { get; } = new("https://github.com/LaurentAllenGuerard/CompactMonitor");
    public static Uri KoFi { get; } = new("https://ko-fi.com/KOFI_NAME");
    public static Uri Patreon { get; } = new("https://www.patreon.com/PATREON_NAME");

    /// <summary>False while the address still ends in its placeholder account name (KOFI_NAME, PATREON_NAME).</summary>
    public static bool IsSet(Uri link) => !link.AbsoluteUri.EndsWith("_NAME", StringComparison.Ordinal);
}
