using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;
using CompactPerf.Sampling;

namespace CompactPerf.Ui;

public enum TileKind { Cpu, Memory, Disk, Net, Gpu }

/// <summary>
/// One device as one rounded card with a single bold line — the name (and the CPU clock) on the left, the
/// main number (percent, or the receive rate) on the right — over its graph. The other values (used/total memory, media
/// type, send rate, dedicated GPU memory and temperature) sit in the graph's top-left corner. The CPU graph
/// is one small usage graph per logical processor on a cell colored from blue at 0 % to green at 100 %; the
/// others are 60-second graphs, memory's area split into its biggest apps' layers (MemoryLayers). Every number
/// reserves the width of its widest value, so a digit more or less never moves anything. Pointing at one of those
/// graphs marks the sample under the pointer and reads it out in a tooltip (Readout), kept current as samples come;
/// a click on one pins that sample's readout for a few seconds (PinReadout).
/// </summary>
public sealed class Tile : Control
{
    const double BarsWidth = 14;   // five 2-px bars with 1-px gaps, at scale 1
    const double KeyGap = 3;       // between a legend key and its number, at scale 1

    public TileKind Kind { get; }
    public string Key { get; }

    TileMetrics _m = TileMetrics.Default;
    bool _hover, _pinned;

    readonly Sparkline _series;    // percent (CPU, memory, disk, GPU) or receive bps (network)
    readonly Sparkline? _series2;  // network: send bps; GPU: dedicated memory used, % of the dedicated total
    Sparkline[]? _cores;           // one per logical processor
    float[]? _coreNow;             // each core's latest percent: its cell's background
    int _coreCols, _coreRows;

    readonly IImmutableBrush _seriesBrush, _areaBrush;
    IPen _linePen = null!, _dashPen = null!, _keyPen = null!, _keyDashPen = null!, _corePen = null!, _ringPen = null!;
    double _k = 1; // stroke factor: square root of the scale, so lines thicken more slowly than the text grows

    string _label;
    string _widestSub, _widestSub2 = "";
    string _value = "–", _sub = "", _sub2 = "";
    IImmutableBrush _valueBrush = Palette.Ink1, _subBrush = Palette.Ink2, _sub2Brush = Palette.Ink2;
    int _bars = -1;
    float _axisMax;
    double _alert;                 // 0 below 80 % (or internet answering), 1 at 100 % (or internet down): the card's background blends to dark red; eased over samples
    readonly MemoryLayers? _layers; // memory: the biggest apps as layers under the curve
    Rect _graphRect;                // as last drawn, for the hover readout
    Point? _pointer;                // over the card: the readout follows the samples while the pointer rests
    int? _hoverSlot;                // the graph slot the readout shows, marked on the graph; null off the graph
    readonly GraphTip _tip = new();
    double _gpuTotalGB;             // GPU: the dedicated total, to turn the dashed curve's percent back into GB
    int? _pinSlot;                  // the sample a click pinned, a slot further left at every new sample; null when none
    double _pinY;                   // where that click was, for memory's bold layer
    Popup? _pinPopup;               // the pinned readout: a popup of its own, as the tooltip service closes tooltips on clicks
    ToolTip? _pinBox;
    GraphTip? _pinTip;
    IDisposable? _pinTimer;
    static Tile? s_readoutPinned;   // one pinned readout at a time
    static readonly TimeSpan PinTime = TimeSpan.FromSeconds(5);

    readonly Dictionary<TileMetrics, Layout> _layouts = new();
    readonly CachedText _labelText = new(), _valueText = new(), _subText = new(), _sub2Text = new(), _axisText = new();

    public IReadOnlyList<(string Label, string Value)> Details { get; private set; } = Array.Empty<(string, string)>();
    public string? DetailsLeading { get; private set; }
    public string DisplayName => _label;

    /// <summary>The strings currently drawn, for the log and tests.</summary>
    public string DebugText => $"{_label}|{_value}|{_sub}|{_sub2}" + (Kind == TileKind.Cpu ? $"|cores={_cores?.Length ?? 0}" : "");

    /// <param name="NameW">The name with the Wi-Fi bars, as drawn.</param>
    /// <param name="MainW">Reserved width of the main number.</param>
    /// <param name="SecW">Reserved width of the secondary texts (with their key and gap).</param>
    sealed record Layout(double NameW, double MainW, double SecW, double Width, double Height);

    sealed class CachedText
    {
        string? _text; IBrush? _brush; TileMetrics? _metrics; double _size; Typeface _typeface; TextLayout? _layout;
        public TextLayout Get(string text, Typeface typeface, double size, IBrush brush, TileMetrics metrics)
        {
            if (_layout is null || _text != text || !ReferenceEquals(_brush, brush) || !Equals(_metrics, metrics) || _size != size || !_typeface.Equals(typeface))
            {
                _layout = new TextLayout(text, typeface, size, brush);
                _text = text; _brush = brush; _metrics = metrics; _size = size; _typeface = typeface;
            }
            return _layout;
        }
    }

    public Tile(TileKind kind, string key, string label)
    {
        Kind = kind;
        Key = key;
        _label = label;
        _widestSub = kind switch
        {
            TileKind.Cpu => "9.99 GHz",
            TileKind.Memory => "99.9/99.9 GB",
            TileKind.Disk => "SSD (NVMe)",
            TileKind.Net => "↑99.9 Mbps",
            TileKind.Gpu => "99.9/99.9 GB",
            _ => "",
        };
        if (kind == TileKind.Gpu) _widestSub2 = "99 °C";
        _series = new Sparkline();
        if (kind is TileKind.Net or TileKind.Gpu) _series2 = new Sparkline();
        if (kind == TileKind.Net) _bars = 0;
        if (kind == TileKind.Memory) _layers = new MemoryLayers();
        if (HasReadout) ToolTip.SetShowDelay(this, 150); // the readout: quick, the pointer is there to read it (and memory's layers are thin)

        var color = Palette.SeriesColor(kind);
        _seriesBrush = new ImmutableSolidColorBrush(color);
        _areaBrush = new ImmutableSolidColorBrush(color, 0.16);
        BuildPens(1);
    }

    void BuildPens(double scale)
    {
        _k = Math.Sqrt(scale);
        _linePen = new ImmutablePen(_seriesBrush, 1.5 * _k, null, PenLineCap.Round, PenLineJoin.Round);
        _dashPen = new ImmutablePen(_seriesBrush, 1.25 * _k, new ImmutableDashStyle(new[] { 2.0, 2.0 }, 0), PenLineCap.Round, PenLineJoin.Round);
        _keyPen = new ImmutablePen(_seriesBrush, 2 * _k);
        _keyDashPen = new ImmutablePen(_seriesBrush, 2 * _k, new ImmutableDashStyle(new[] { 1.5, 1.5 }, 0));
        _corePen = new ImmutablePen(Palette.CoreInk, Math.Max(1, _k), null, PenLineCap.Round, PenLineJoin.Round);
        _ringPen = new ImmutablePen(_seriesBrush, 1.25 * _k);
    }

    public TileMetrics Metrics
    {
        get => _m;
        set
        {
            if (_m.Equals(value)) return;
            if (_m.Scale != value.Scale) BuildPens(value.Scale);
            _m = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    public bool Pinned
    {
        get => _pinned;
        set { if (_pinned != value) { _pinned = value; InvalidateVisual(); } }
    }

    // ---- data ------------------------------------------------------------------------------

    public void SetCpu(CpuSample? sample)
    {
        if (sample is { } c)
        {
            _series.Push((float)c.Percent);
            _value = Fmt.Pct(c.Percent);
            _sub = c.GHz is { } g ? g.ToString("0.00") + " GHz" : "–";
            _valueBrush = Palette.Threshold(c.Percent, Palette.Ink1);
            SetAlert(c.Percent);
            if (c.Cores is { Count: > 0 } cores)
            {
                if (_cores is null || _cores.Length != cores.Count)
                {
                    _cores = new Sparkline[cores.Count];
                    for (int i = 0; i < cores.Count; i++) _cores[i] = new Sparkline();
                    _coreNow = new float[cores.Count];
                    (_coreCols, _coreRows) = CoreGrid(cores.Count);
                    _layouts.Clear(); // the card grows for its core grid
                    InvalidateMeasure();
                }
                for (int i = 0; i < cores.Count; i++) { _cores[i].Push(cores[i]); _coreNow![i] = cores[i]; }
            }
            Details = new[]
            {
                ("Base speed", c.BaseGHz > 0 ? c.BaseGHz.ToString("0.00") + " GHz" : "–"),
                ("Logical processors", c.LogicalProcessors.ToString()),
                ("Up time", Fmt.Uptime(c.UpTime)),
            };
        }
        else { _value = "–"; _sub = ""; }
        InvalidateVisual();
    }

    /// <summary>Eases the card's alert level toward the one for this percent: 0 up to 80 %, 1 at 100 %.</summary>
    void SetAlert(double? percent) => EaseAlert(percent is { } p ? Math.Clamp((p - 80) / 20, 0, 1) : 0);

    /// <summary>Moves the alert level half-way toward the target at every sample.</summary>
    void EaseAlert(double target)
    {
        _alert += (target - _alert) * 0.5;
        if (Math.Abs(target - _alert) < 0.02) _alert = target;
    }

    /// <summary>The cores' natural grid: at most 8 columns (16 beyond 64 cores) and as few rows as that allows.</summary>
    internal static (int Cols, int Rows) CoreGrid(int n)
    {
        int maxCols = n <= 64 ? 8 : 16;
        int rows = 1;
        while ((n + rows - 1) / rows > maxCols) rows++;
        return ((n + rows - 1) / rows, rows);
    }

    public void SetMemory(MemorySample? sample)
    {
        if (sample is { } m)
        {
            _series.Push((float)m.Percent);
            ShiftPin();
            _value = Fmt.Pct(m.Percent);
            _sub = $"{m.UsedGB:0.0}/{m.TotalGB:0.0} GB";
            SetWidestSub($"{m.TotalGB:0.0}/{m.TotalGB:0.0} GB");
            _valueBrush = Palette.Threshold(m.Percent, Palette.Ink1);
            SetAlert(m.Percent);
            _layers!.TotalGB = m.TotalGB;
            _layers.Push((float)m.Percent, m.TopApps);
            // single apps are thin on a 0–100 % scale: the graph zooms to the used memory, its top printed top right
            _axisMax = MemoryLayers.NiceMax(_series.Peak());
            _series.Max = _axisMax;
            Details = new[]
            {
                ("In use", Fmt.Gb(m.UsedGB)),
                ("Available", Fmt.Gb(m.AvailableGB)),
                ("Committed", $"{m.CommittedGB:0.0}/{m.CommitLimitGB:0.0} GB"),
            };
        }
        else { _value = "–"; _sub = ""; }
        RefreshReadout();
        InvalidateVisual();
    }

    public void SetDisk(DiskSample? sample)
    {
        if (sample is { } d)
        {
            SetLabel($"Disk {d.Index}" + (d.Letters.Length > 0 ? " · " + d.Letters : ""));
            _series.Push((float)d.ActivePercent);
            ShiftPin();
            _value = Fmt.Pct(d.ActivePercent);
            _sub = d.Type ?? "–";
            if (d.Type is not null) SetWidestSub(d.Type);
            _valueBrush = Palette.Threshold(d.ActivePercent, Palette.Ink1);
            SetAlert(d.ActivePercent);
            DetailsLeading = string.IsNullOrWhiteSpace(d.Model) ? null : d.Model;
            Details = new[]
            {
                ("Capacity", Fmt.Capacity(d.CapacityBytes)),
                ("Read", Fmt.Bytes(d.ReadBps)),
                ("Write", Fmt.Bytes(d.WriteBps)),
            };
        }
        else { _value = "–"; _sub = ""; }
        RefreshReadout();
        InvalidateVisual();
    }

    /// <param name="internetFailures">InternetCheck rounds failed in a row: the card is half red after one and dark red
    /// from two on (internet down), whichever adapter it shows; null while the check is off.</param>
    public void SetNet(NetSample? sample, int? internetFailures)
    {
        EaseAlert(internetFailures is { } f ? Math.Min(1, f / 2.0) : 0);
        if (sample is { } n)
        {
            SetLabel(n.Name);
            var wifi = n.Facts.Wifi;
            _bars = n.IsWifi ? (wifi is null ? 0 : BarsFor(wifi.SignalQuality)) : -1;
            if (n.ReceiveBps is { } rx && n.SendBps is { } tx)
            {
                _series.Push((float)rx);
                _series2!.Push((float)tx);
                ShiftPin();
                _axisMax = NiceMaxBps(Math.Max(rx, Math.Max(tx, Math.Max(_series.Peak(), _series2.Peak()))));
                _series.Max = _axisMax; _series2.Max = _axisMax;
                double scale = Math.Max(rx, tx) < 1e6 ? 1e3 : Math.Max(rx, tx) < 1e9 ? 1e6 : 1e9;
                string unit = scale == 1e3 ? "Kbps" : scale == 1e6 ? "Mbps" : "Gbps";
                _value = "↓" + RateNumber(rx / scale) + " " + unit;
                _sub = "↑" + RateNumber(tx / scale) + " " + unit;
            }
            else { _value = "↓–"; _sub = "↑–"; }
            DetailsLeading = n.Description;
            var fields = new List<(string, string)> { ("Internet", Fmt.Internet(internetFailures)) };
            if (wifi is not null)
            {
                fields.Add(("SSID", string.IsNullOrEmpty(wifi.Ssid) ? "–" : wifi.Ssid));
                fields.Add(("Type", wifi.PhyType));
            }
            fields.Add(("IPv4", n.Facts.IPv4 ?? "–"));
            fields.Add(("IPv6", n.Facts.IPv6 ?? "–"));
            fields.Add(("DNS", n.Facts.DnsSuffix ?? "–"));
            if (wifi is not null) fields.Add(("Signal", wifi.IsUnavailable ? "–" : $"{wifi.SignalQuality}%"));
            Details = fields;
        }
        else { _value = "↓–"; _sub = "↑–"; }
        RefreshReadout();
        InvalidateVisual();
    }

    public void SetGpu(GpuSample? sample)
    {
        if (sample is { } g)
        {
            SetLabel($"GPU {g.Index}");
            if (g.Percent is { } p) { _series.Push((float)p); ShiftPin(); }
            _value = Fmt.Pct(g.Percent);
            _valueBrush = Palette.Threshold(g.Percent, Palette.Ink1);
            SetAlert(g.Percent);
            // over the graph: dedicated memory used/total (the dashed curve is its percent), then the temperature
            if (g.DedicatedUsedGB is { } used)
            {
                if (g.DedicatedTotalGB is { } total && total > 0)
                {
                    _sub = $"{used:0.0}/{total:0.0} GB";
                    _series2!.Push((float)Math.Clamp(used / total * 100, 0, 100));
                    _gpuTotalGB = total;
                    SetWidestSub($"{total:0.0}/{total:0.0} GB");
                }
                else { _sub = $"{used:0.0} GB"; SetWidestSub("99.9 GB"); }
            }
            else _sub = "–";
            _sub2 = g.TemperatureC is { } t ? t.ToString("0") + " °C" : "–";
            _sub2Brush = Palette.Threshold(g.TemperatureC, Palette.Ink2);
            DetailsLeading = g.Name;
            var gpuFields = new List<(string, string)>();
            if (g.Kind is not null) gpuFields.Add(("Type", g.Kind));
            gpuFields.Add(("Dedicated memory", _sub));
            gpuFields.Add(("Temperature", _sub2));
            Details = gpuFields;
        }
        else { _value = "–"; _sub = ""; _sub2 = ""; }
        RefreshReadout();
        InvalidateVisual();
    }

    void SetLabel(string label)
    {
        if (label == _label) return;
        _label = label;
        _layouts.Clear();
        InvalidateMeasure();
    }

    void SetWidestSub(string widest)
    {
        if (widest == _widestSub) return;
        _widestSub = widest;
        _layouts.Clear();
        InvalidateMeasure();
    }

    static int BarsFor(int quality) => quality >= 80 ? 5 : quality >= 60 ? 4 : quality >= 40 ? 3 : quality >= 20 ? 2 : quality > 0 ? 1 : 0;

    internal static string RateNumber(double v) => v >= 100 ? v.ToString("0") : v.ToString("0.0");

    /// <summary>Round scale maximum in bits per second: 100 Kbps, 200, 500, 1 Mbps, … like Task Manager's throughput axis.</summary>
    internal static float NiceMaxBps(double peakBps)
    {
        double kbps = peakBps / 1000;
        double step = 100;
        while (true)
        {
            foreach (var mult in new[] { 1, 2, 5 })
                if (kbps <= step * mult) return (float)(step * mult * 1000);
            step *= 10;
            if (step > 1e9) return (float)(step * 1000);
        }
    }

    // ---- layout ----------------------------------------------------------------------------

    static double MeasureWidth(string text, Typeface typeface, double size) =>
        text.Length == 0 ? 0 : new TextLayout(text, typeface, size, Palette.Ink1).Width;

    bool HasKeys => Kind is TileKind.Net or TileKind.Gpu;   // two curves: solid = main number, dashed = the secondary value

    Layout GetLayout(TileMetrics m)
    {
        if (_layouts.TryGetValue(m, out var layout)) return layout;
        double keyW = m.KeyW + KeyGap * m.Scale;
        double nameW = MeasureWidth(_label, Palette.Bold, m.ValueSize) + (Kind == TileKind.Net ? (5 + BarsWidth) * m.Scale : 0);
        double mainW = Math.Ceiling(MeasureWidth(Kind == TileKind.Net ? "↓99.9 Mbps" : "100%", Palette.Bold, m.ValueSize));
        double lineW = nameW + m.Gap + (HasKeys ? keyW : 0) + mainW;
        double secW;
        if (Kind == TileKind.Cpu)
        {
            lineW += m.Gap + MeasureWidth(_widestSub, Palette.Bold, m.ValueSize); // the clock stays in the line
            secW = 0;
        }
        else
        {
            secW = (HasKeys ? keyW : 0) + MeasureWidth(_widestSub, Palette.Regular, m.SubSize)
                 + (_widestSub2.Length > 0 ? m.Gap + MeasureWidth(_widestSub2, Palette.Regular, m.SubSize) : 0);
            if (!m.Graphs) lineW += m.Gap + secW; // no graph to sit on: the secondary texts follow the number
        }
        double pad = OverlayPad(m);
        double graphW = m.Graphs ? Math.Max(m.GraphMinW, secW + 2 * pad) : 0, graphH = m.GraphH;
        if (Kind is TileKind.Net or TileKind.Memory && m.Graphs) // the axis maximum sits in the graph's top-right corner, beside the secondary values
            graphW = Math.Max(graphW, secW + 2 * pad + m.Gap + MeasureWidth(Kind == TileKind.Net ? "9.99 Mbps" : "100%", Palette.Regular, m.SubSize - 1) + 2 * pad);
        if (Kind == TileKind.Cpu && m.Graphs && _coreCols > 0)
        {
            graphW = Math.Max(graphW, _coreCols * m.CoreCellW + (_coreCols - 1) * m.CoreGap);
            graphH = Math.Max(graphH, _coreRows * m.CoreCellH + (_coreRows - 1) * m.CoreGap);
        }
        double inner = Math.Ceiling(Math.Max(lineW, graphW));
        layout = new Layout(nameW, mainW, secW, 2 * m.CardMargin + 2 * m.PadH + inner, m.TileHeight(graphH));
        if (_layouts.Count >= 32) _layouts.Clear(); // a drag-resize passes through many scales
        _layouts[m] = layout;
        return layout;
    }

    static double OverlayPad(TileMetrics m) => Math.Round(3 * m.Scale);

    /// <summary>The size this card takes at the given metrics; a pure function of its static texts and core count.</summary>
    public Size SizeFor(TileMetrics m)
    {
        var l = GetLayout(m);
        return new Size(l.Width, l.Height);
    }

    protected override Size MeasureOverride(Size availableSize) => SizeFor(_m);

    // ---- drawing ---------------------------------------------------------------------------

    public override void Render(DrawingContext context)
    {
        _graphRect = default;
        var m = _m;
        var l = GetLayout(m);
        double margin = m.CardMargin;
        var card = new Rect(margin, margin, Math.Max(0, Bounds.Width - 2 * margin), Math.Max(0, Bounds.Height - 2 * margin));
        context.DrawRectangle(Palette.CardAt(_alert, _hover), _pinned ? Palette.PinPen : null, card, m.Radius, m.Radius);

        double x0 = card.X + m.PadH, x1 = card.Right - m.PadH;
        double lineTop = card.Y + m.PadV;

        // the line: name (and Wi-Fi bars) and the CPU clock on the left, the main number with its legend key on the right
        var name = _labelText.Get(_label, Palette.Bold, m.ValueSize, Palette.Ink2, m);
        double baseline = lineTop + (m.ValueLine - name.Height) / 2 + name.Baseline;
        name.Draw(context, new Point(x0, baseline - name.Baseline));
        if (_bars >= 0) DrawBars(context, x0 + name.Width + 5 * m.Scale, baseline, m.Scale);
        double x = x0 + l.NameW + m.Gap;
        if (Kind == TileKind.Cpu)
        {
            var clock = _subText.Get(_sub, Palette.Bold, m.ValueSize, Palette.Ink2, m);
            clock.Draw(context, new Point(x, baseline - clock.Baseline));
        }
        else if (!m.Graphs)
        {
            DrawSecondary(context, x, baseline, m);
        }
        var main = _valueText.Get(_value, Palette.Bold, m.ValueSize, _valueBrush, m);
        double mx = x1 - main.Width;
        main.Draw(context, new Point(mx, baseline - main.Baseline));
        if (HasKeys)
        {
            double keyY = Math.Round(baseline - m.ValueSize * 0.33) + 0.5;
            mx -= KeyGap * m.Scale + m.KeyW;
            context.DrawLine(_keyPen, new Point(mx, keyY), new Point(mx + m.KeyW, keyY));
        }

        // the graph takes the rest of the card
        if (!m.Graphs) return;
        double gTop = lineTop + m.ValueLine + m.TextGap;
        var g = new Rect(x0, gTop, Math.Max(0, x1 - x0), Math.Max(0, card.Bottom - m.PadV - gTop));
        if (g.Width <= 0 || g.Height <= 0) return;
        if (Kind == TileKind.Cpu && _cores is not null) { DrawCores(context, g, m); return; }
        _graphRect = g;
        DrawGraph(context, g, m);
        if ((_pinSlot ?? _hoverSlot) is { } slot) DrawMarker(context, g, slot);
        if (Kind is TileKind.Net or TileKind.Memory && _series.Count > 0)
        {
            // the axis maximum in the graph's top-right corner
            var axis = _axisText.Get(Kind == TileKind.Net ? Fmt.Rate(_axisMax) : _axisMax.ToString("0") + "%", Palette.Regular, m.SubSize - 1, Palette.Ink3, m);
            double apad = OverlayPad(m), aLine = Math.Ceiling(m.SubSize * 1.2);
            var abox = new Rect(g.Right - axis.Width - 2 * apad, g.Y, axis.Width + 2 * apad, aLine + 2 * apad);
            axis.Draw(context, new Point(abox.X + apad, abox.Y + apad + (aLine - axis.Height) / 2));
        }
        if (Kind != TileKind.Cpu && _sub.Length > 0)
        {
            // the secondary values in the graph's top-left corner, straight over the graph: no backing, so the curve
            // and the memory layers stay visible under them
            double pad = OverlayPad(m);
            var box = new Rect(g.X, g.Y, Math.Min(g.Width, l.SecW + 2 * pad), Math.Ceiling(m.SubSize * 1.2) + 2 * pad);
            var sub = _subText.Get(_sub, Palette.Regular, m.SubSize, _subBrush, m);
            DrawSecondary(context, box.X + pad, box.Y + pad + (Math.Ceiling(m.SubSize * 1.2) - sub.Height) / 2 + sub.Baseline, m);
        }
    }

    /// <summary>[dashed key] secondary value [gap] second value, from x on the given baseline.</summary>
    void DrawSecondary(DrawingContext context, double x, double baseline, TileMetrics m)
    {
        if (HasKeys && _series2 is { Count: > 0 })
        {
            double keyY = Math.Round(baseline - m.SubSize * 0.33) + 0.5;
            context.DrawLine(_keyDashPen, new Point(x, keyY), new Point(x + m.KeyW, keyY));
            x += m.KeyW + KeyGap * m.Scale;
        }
        var sub = _subText.Get(_sub, Palette.Regular, m.SubSize, _subBrush, m);
        sub.Draw(context, new Point(x, baseline - sub.Baseline));
        if (_sub2.Length > 0)
        {
            x += sub.Width + m.Gap;
            var sub2 = _sub2Text.Get(_sub2, Palette.Regular, m.SubSize, _sub2Brush, m);
            sub2.Draw(context, new Point(x, baseline - sub2.Baseline));
        }
    }

    /// <summary>One cell per logical processor: its background is its current load (blue → green), the line its last minute.</summary>
    void DrawCores(DrawingContext context, Rect r, TileMetrics m)
    {
        var cores = _cores!;
        int cols = _coreCols, rows = _coreRows;
        double gap = m.CoreGap;
        double cw = (r.Width - gap * (cols - 1)) / cols, ch = (r.Height - gap * (rows - 1)) / rows;
        if (cw <= 0 || ch <= 0) return;
        double radius = 2 * _k, inset = Math.Max(1, Math.Round(1.5 * _k));
        for (int i = 0; i < cores.Length; i++)
        {
            int cr = i / cols, cc = i % cols;
            var cell = new Rect(r.X + cc * (cw + gap), r.Y + cr * (ch + gap), cw, ch);
            context.DrawRectangle(Palette.Heat(_coreNow![i]), null, cell, radius, radius);
            var inner = cell.Deflate(new Thickness(inset, inset));
            if (inner.Width > 2 && inner.Height > 2)
                cores[i].Draw(context, inner, Palette.CoreWash, _corePen, null, null);
        }
    }

    /// <summary>
    /// 60-second graph with quarter gridlines; a second series (send, dedicated memory) is dashed. Memory fills the
    /// area under its curve with the app layers instead of the wash.
    /// </summary>
    void DrawGraph(DrawingContext context, Rect r, TileMetrics m)
    {
        for (int i = 1; i <= 3; i++)
        {
            double y = Math.Round(r.Y + r.Height * i / 4) + 0.5;
            context.DrawLine(Palette.GridPen, new Point(r.X, y), new Point(r.Right, y));
        }
        context.DrawLine(Palette.BaselinePen, new Point(r.X, r.Bottom - 0.5), new Point(r.Right, r.Bottom - 0.5));
        _layers?.Draw(context, r, _series.Max);
        _series.Draw(context, r, _layers is null ? _areaBrush : null, _linePen, _seriesBrush, Palette.CardRing, 2.2 * _k);
        _series2?.Draw(context, r, null, _dashPen, null, null);
    }

    /// <summary>The sample the readout shows: a hairline across the graph and a dot on each curve, hollow on the dashed one.</summary>
    void DrawMarker(DrawingContext context, Rect g, int slot)
    {
        double x = Math.Round(Sparkline.SlotX(g, slot)) + 0.5;
        context.DrawLine(Palette.MarkerPen, new Point(x, g.Y), new Point(x, g.Bottom));
        if (_series2?.IndexInSlot(slot) is { } j)
            context.DrawEllipse(Palette.CardAt(_alert, _hover), _ringPen, _series2.PointAt(g, j), 2.2 * _k, 2.2 * _k);
        if (_series.IndexInSlot(slot) is { } i)
            context.DrawEllipse(_seriesBrush, Palette.CardRing, _series.PointAt(g, i), 2.6 * _k, 2.6 * _k);
    }

    /// <summary>Five Wi-Fi signal bars after the name, 2 DIP wide on a 3 DIP pitch at scale 1, standing on the baseline.</summary>
    void DrawBars(DrawingContext context, double x, double bottom, double scale)
    {
        double w = Math.Max(1, Math.Round(2 * scale)), pitch = Math.Max(w + 1, Math.Round(3 * scale));
        for (int i = 0; i < 5; i++)
        {
            double height = Math.Round((4 + 2 * i) * scale);
            var brush = i < _bars ? Palette.Ink2 : Palette.Ink2Dim;
            context.FillRectangle(brush, new Rect(x + i * pitch, bottom - height, w, height));
        }
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hover = true;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = false;
        _pointer = null;
        UpdateHover();
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!HasReadout) return;
        _pointer = e.GetPosition(this);
        UpdateHover();
    }

    // ---- hover readout -----------------------------------------------------------------------

    /// <summary>The cards with a 60-second graph; the CPU's per-core cells have none.</summary>
    bool HasReadout => Kind != TileKind.Cpu;

    /// <summary>
    /// A new sample moved the curves under a resting pointer: the marker and the open tooltip follow, and a pinned
    /// readout ages ("9 s ago") or goes when its sample left the graph.
    /// </summary>
    void RefreshReadout()
    {
        if (_pinSlot is not null) RefreshPin();
        if (_pointer is not null) UpdateHover();
    }

    /// <summary>
    /// Over the graph the tooltip reads out the sample under the pointer and the graph marks it; elsewhere, or while
    /// a click's readout is pinned, there is neither. The tooltip control stays the same while its lines keep their
    /// keys (GraphTip), so moving along a curve or a new sample only changes its texts.
    /// </summary>
    void UpdateHover()
    {
        var readout = _pointer is { } p && _pinSlot is null ? Readout(_graphRect, p) : null;
        int? slot = readout?.Slot;
        if (slot != _hoverSlot)
        {
            _hoverSlot = slot;
            InvalidateVisual();
        }
        object? tip = readout is { } r ? _tip.Show(r.Header, r.Rows) : null;
        if (!ReferenceEquals(tip, ToolTip.GetTip(this))) ToolTip.SetTip(this, tip);
    }

    /// <summary>
    /// The sample under the point of a graph drawn in that rect, for the tooltip: when it was taken ("Now" for the
    /// newest), then each curve's value after its key — memory: the used memory, then every layer as MemoryLayers.Rows
    /// lists them; disk: the active time; network: receive (solid) and send (dashed); GPU: utilization (solid) and
    /// dedicated memory (dashed). Null off the graph or left of the oldest sample.
    /// </summary>
    internal (int Slot, string Header, List<GraphTip.Row> Rows)? Readout(Rect graph, Point p)
    {
        if (!HasReadout || graph.Width <= 0 || graph.Height <= 0 || !graph.Contains(p)) return null;
        int slot = Sparkline.SlotAt(graph, p.X);
        int? i = _series.IndexInSlot(slot), j = _series2?.IndexInSlot(slot);
        if (i is null && j is null) return null;

        var rows = new List<GraphTip.Row>(TopApps.Count + 2);
        GraphTip.Row Solid(string text) => new(GraphTip.Key.Line, _seriesBrush, text);
        GraphTip.Row Dashed(string text) => new(GraphTip.Key.Dashed, _seriesBrush, text);
        switch (Kind)
        {
            case TileKind.Memory:
                if (i is { } m) rows.Add(Solid($"In use · {Fmt.Gb(_series[m] / 100 * _layers!.TotalGB)} ({Fmt.Pct(_series[m])})"));
                if (_layers!.Rows(graph, _series.Max, p) is { Count: > 1 } layers) // one row is the rest alone: no apps to tell apart
                    foreach (var (rank, text, hovered) in layers)
                        rows.Add(new GraphTip.Row(GraphTip.Key.Swatch, MemoryLayers.LayerBrush(rank), text, hovered, rank < 0 ? _seriesBrush : null));
                break;
            case TileKind.Disk:
                if (i is { } d) rows.Add(Solid("Active time · " + Fmt.Pct(_series[d])));
                break;
            case TileKind.Net:
                if (i is { } rx) rows.Add(Solid("Receive · " + Fmt.Rate(_series[rx])));
                if (j is { } tx) rows.Add(Dashed("Send · " + Fmt.Rate(_series2![tx])));
                break;
            case TileKind.Gpu:
                if (i is { } u) rows.Add(Solid("Utilization · " + Fmt.Pct(_series[u])));
                if (j is { } v) rows.Add(Dashed($"Dedicated memory · {_series2![v] / 100 * _gpuTotalGB:0.0}/{_gpuTotalGB:0.0} GB"));
                break;
        }
        var (series, k) = i is { } a ? (_series, a) : (_series2!, j!.Value);
        return (slot, k == series.Count - 1 ? "Now" : Ago(series.AgeAt(k)), rows);
    }

    /// <summary>
    /// A click at this point (card coordinates): on a graph sample, drops a point on it and pins its readout in a
    /// popup for PinTime, even when the pointer moves away — the hover readout steps aside meanwhile, a click on
    /// another sample moves the pin, and a pin on another card goes. On the graph left of the oldest sample (the
    /// widget's first minute, a card that just appeared) nothing happens. False off a graph (the title line, the
    /// CPU's cores): the click is the card's then.
    /// </summary>
    public bool PinReadout(Point p)
    {
        if (!HasReadout || !_graphRect.Contains(p)) return false;
        if (Readout(_graphRect, p) is not { } readout) return true;
        if (s_readoutPinned is { } other && other != this) other.UnpinReadout();
        s_readoutPinned = this;
        _pinSlot = readout.Slot;
        _pinY = p.Y;
        if (_pinPopup is null)
        {
            _pinTip = new GraphTip();
            _pinBox = new ToolTip { Opacity = 1 }; // the hover tooltip's look; Fluent keeps a ToolTip at 0 until the tooltip service opens it
            _pinPopup = new Popup
            {
                Child = _pinBox,
                PlacementTarget = this,
                Placement = PlacementMode.Pointer,
                VerticalOffset = 20, // where the hover tooltip opens
                IsLightDismissEnabled = false,
                WindowManagerAddShadowHint = false,
            };
            LogicalChildren.Add(_pinPopup);
        }
        _pinBox!.Content = _pinTip!.Show(readout.Header, readout.Rows);
        _pinPopup.IsOpen = false; // reopened at the pointer: a second click moves the popup with the pin
        _pinPopup.IsOpen = true;
        _pinTimer?.Dispose();
        _pinTimer = DispatcherTimer.RunOnce(UnpinReadout, PinTime);
        UpdateHover();
        InvalidateVisual();
        return true;
    }

    void UnpinReadout()
    {
        _pinTimer?.Dispose();
        _pinTimer = null;
        if (_pinPopup is not null) _pinPopup.IsOpen = false;
        if (s_readoutPinned == this) s_readoutPinned = null;
        if (_pinSlot is null) return;
        _pinSlot = null;
        UpdateHover(); // a pointer still on the graph gets its hover readout back
        InvalidateVisual();
    }

    /// <summary>Every sample moves one slot left, the pinned one too (also while the graph is still filling up).</summary>
    void ShiftPin()
    {
        if (_pinSlot is { } slot) _pinSlot = slot - 1;
    }

    /// <summary>The pinned sample's readout again: its age moved on; gone with its sample or with the graph.</summary>
    void RefreshPin()
    {
        var g = _graphRect;
        var p = new Point(Sparkline.SlotX(g, Math.Max(0, _pinSlot!.Value)), Math.Clamp(_pinY, g.Top, g.Bottom));
        if (_pinSlot < 0 || Readout(g, p) is not { } readout) { UnpinReadout(); return; }
        var panel = _pinTip!.Show(readout.Header, readout.Rows);
        if (!ReferenceEquals(_pinBox!.Content, panel)) _pinBox.Content = panel;
    }

    /// <summary>"0.5 s ago", "12 s ago", "2 min 5 s ago", "1 h 3 min ago".</summary>
    internal static string Ago(TimeSpan age)
    {
        double seconds = age.TotalSeconds;
        if (seconds < 1) return seconds.ToString("0.0") + " s ago";
        long s = (long)Math.Round(seconds, MidpointRounding.AwayFromZero);
        if (s < 60) return s + " s ago";
        if (s < 3600) return s % 60 == 0 ? $"{s / 60} min ago" : $"{s / 60} min {s % 60} s ago";
        return $"{s / 3600} h {s / 60 % 60} min ago";
    }
}
