using System.Runtime.Versioning;
using CompactPerf.Native;

namespace CompactPerf.Sampling.Windows;

/// <summary>
/// The power source and the charge from GetSystemPowerStatus, the numbers behind the taskbar's battery icon: one
/// call that touches no device, so it runs at every tick.
/// </summary>
internal sealed class BatterySampler
{
    [SupportedOSPlatform("windows")]
    public BatterySample? Read() =>
        Kernel32.GetSystemPowerStatus(out var s)
            ? From(s.ACLineStatus, s.BatteryFlag, s.BatteryLifePercent, s.SystemStatusFlag, s.BatteryLifeTime)
            : null;

    /// <summary>
    /// Decodes SYSTEM_POWER_STATUS: null without a system battery (flag 128, a desktop); on battery only while the AC
    /// line is offline (255, unknown, counts as plugged in); 255 percent and an all-ones time are unknown.
    /// </summary>
    internal static BatterySample? From(byte acLine, byte flag, byte percent, byte statusFlag, uint lifeTime)
    {
        if (flag != 255 && (flag & 128) != 0) return null;
        bool onBattery = acLine == 0;
        return new BatterySample(
            onBattery,
            percent <= 100 ? percent : null,
            onBattery && lifeTime != uint.MaxValue ? TimeSpan.FromSeconds(lifeTime) : null,
            statusFlag == 1);
    }
}
