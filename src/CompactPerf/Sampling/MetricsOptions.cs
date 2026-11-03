namespace CompactPerf.Sampling;

/// <summary>Settings the samplers read on every refresh; written by the window when the user changes them.</summary>
public static class MetricsOptions
{
    /// <summary>
    /// Task Manager lists every adapter that is up, including Hyper-V switches, WSL and VPN adapters.
    /// False keeps only physical Ethernet and Wi-Fi.
    /// </summary>
    public static volatile bool IncludeVirtualAdapters = true;

    /// <summary>Drop the wired adapters (Ethernet, VPN, TAP) from the snapshot while a Wi-Fi adapter is connected.</summary>
    public static volatile bool HideWiredWhenWifi = true;

    /// <summary>Run the InternetCheck rounds; false leaves Snapshot.InternetFailures null.</summary>
    public static volatile bool CheckInternet = true;
}
