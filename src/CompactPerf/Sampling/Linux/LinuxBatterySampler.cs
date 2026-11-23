namespace CompactPerf.Sampling.Linux;

/// <summary>
/// The system battery from /sys/class/power_supply: the "Battery" supplies for the charge and the time left (a mouse's
/// or a headset's battery, scope "Device", is left out; several batteries add up), the "Mains" and "USB" supplies for
/// the power source (with none listed, a discharging battery means on battery). Null without a system battery.
/// </summary>
internal sealed class LinuxBatterySampler
{
    const string Dir = "/sys/class/power_supply";

    public BatterySample? Read()
    {
        int batteries = 0, capacitySum = 0, capacities = 0;
        bool discharging = false, summed = true;
        bool? acOnline = null;
        long now = 0, full = 0, rate = 0;
        string? unit = null; // "energy" (µWh and µW) or "charge" (µAh and µA): the same for every battery, or no sums
        foreach (var name in LinuxFs.Dirs(Dir))
        {
            string p = $"{Dir}/{name}";
            string type = Text(p + "/type");
            if (type is "Mains" or "USB")
            {
                if (LinuxFs.ReadLong(p + "/online") is { } online) acOnline = acOnline == true || online == 1;
                continue;
            }
            if (type != "Battery" || Text(p + "/scope") == "Device" || LinuxFs.ReadLong(p + "/present") == 0) continue;
            batteries++;
            if (Text(p + "/status") == "Discharging") discharging = true;
            if (LinuxFs.ReadLong(p + "/capacity") is { } capacity) { capacitySum += (int)capacity; capacities++; }
            string kind = LinuxFs.Exists(p + "/energy_now") ? "energy" : "charge";
            long? n = LinuxFs.ReadLong($"{p}/{kind}_now"), f = LinuxFs.ReadLong($"{p}/{kind}_full");
            long? r = LinuxFs.ReadLong(p + (kind == "energy" ? "/power_now" : "/current_now"));
            if (n is null || f is null || (unit is not null && unit != kind)) { summed = false; continue; }
            unit = kind;
            now += n.Value;
            full += f.Value;
            rate += Math.Abs(r ?? 0); // some drivers report a discharging current as negative
        }
        if (batteries == 0) return null;
        bool onBattery = acOnline is { } ac ? !ac : discharging;
        int? percent = summed && full > 0 ? (int)Math.Round(Math.Min(100, now * 100.0 / full))
                     : capacities > 0 ? (int)Math.Round((double)capacitySum / capacities)
                     : null;
        TimeSpan? left = onBattery && summed && rate > 0 ? TimeSpan.FromHours((double)now / rate) : null;
        return new BatterySample(onBattery, percent, left);
    }

    static string Text(string path) => (LinuxFs.ReadText(path) ?? "").Trim();
}
