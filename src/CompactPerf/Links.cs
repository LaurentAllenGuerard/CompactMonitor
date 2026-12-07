namespace CompactPerf;

/// <summary>
/// The project's public addresses, shown in the About dialog. The same accounts are in .github/FUNDING.yml and
/// README.md. A support link whose account name is still a placeholder (ending in _NAME) is left out of the About
/// dialog (<see cref="IsSet"/>).
/// </summary>
public static class Links
{
    public static Uri Repo { get; } = new("https://github.com/LaurentAllenGuerard/CompactMonitor");
    public static Uri KoFi { get; } = new("https://ko-fi.com/visioneeg");
    public static Uri Patreon { get; } = new("https://www.patreon.com/cw/VisionEEG");

    /// <summary>False while the address still ends in a placeholder account name (such as KOFI_NAME).</summary>
    public static bool IsSet(Uri link) => !link.AbsoluteUri.EndsWith("_NAME", StringComparison.Ordinal);
}
