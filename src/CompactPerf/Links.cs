namespace CompactPerf;

/// <summary>
/// The project's public addresses, shown in the About dialog. The same account names are in .github/FUNDING.yml
/// and README.md: replace KOFI_NAME and PATREON_NAME in all three once the pages exist.
/// </summary>
public static class Links
{
    public static Uri Repo { get; } = new("https://github.com/LaurentAllenGuerard/CompactMonitor");
    public static Uri KoFi { get; } = new("https://ko-fi.com/KOFI_NAME");
    public static Uri Patreon { get; } = new("https://www.patreon.com/PATREON_NAME");
}
