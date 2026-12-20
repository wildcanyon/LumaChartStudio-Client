namespace LumaChart.Core.Vivid;

/// <summary>Accumulated transform/clipping state of one proxy object at a point in time.</summary>
public sealed class VsmProxyValues
{
    public double X { get; set; }
    public double Y { get; set; }
    public double RotationZ { get; set; }
    public double Scale { get; set; } = 1;
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public double SkewX { get; set; }
    public double Alpha { get; set; } = 1;
    public double ClipTop { get; set; }
    public double ClipBottom { get; set; } = 1;
    public double ClipLeft { get; set; }
    public double ClipRight { get; set; } = 1;
    public double FadeTop { get; set; }
    public double FadeBottom { get; set; }
    public double FadeLeft { get; set; }
    public double FadeRight { get; set; }
    public double WaveXSpeed { get; set; }
    public double WaveXPeriod { get; set; }
    public double WaveXAmp { get; set; }
    public double WaveYSpeed { get; set; }
    public double WaveYPeriod { get; set; }
    public double WaveYAmp { get; set; }

    public bool HasTransform =>
        Math.Abs(X) > 1e-9 || Math.Abs(Y) > 1e-9 || Math.Abs(RotationZ) > 1e-9 ||
        Math.Abs(Scale - 1) > 1e-9 || Math.Abs(ScaleX - 1) > 1e-9 || Math.Abs(ScaleY - 1) > 1e-9 ||
        Math.Abs(SkewX) > 1e-9 || Math.Abs(Alpha - 1) > 1e-9 ||
        ClipTop > 1e-9 || ClipBottom < 1 - 1e-9 || ClipLeft > 1e-9 || ClipRight < 1 - 1e-9;

    public bool HasWave =>
        Math.Abs(WaveXAmp) > 1e-9 || Math.Abs(WaveYAmp) > 1e-9 ||
        Math.Abs(WaveXSpeed) > 1e-9 || Math.Abs(WaveYSpeed) > 1e-9 ||
        Math.Abs(WaveXPeriod) > 1e-9 || Math.Abs(WaveYPeriod) > 1e-9;

    public void Apply(string modName, double value)
    {
        switch (modName)
        {
            case "prx": case "prxb": case "prxc": case "prxd": X += value; break;
            case "pry": case "pryb": case "pryc": case "pryd": Y += value; break;
            case "prrz": case "prrzb": RotationZ += value; break;
            case "przm": case "przmb": case "przmc": Scale *= value; break;
            case "przx": case "prrx": ScaleX *= modName == "prrx" ? Math.Cos(value * Math.PI / 180d) : value; break;
            case "przy": case "prry": ScaleY *= modName == "prry" ? Math.Cos(value * Math.PI / 180d) : value; break;
            case "prsx": SkewX += value; break;
            case "pra": Alpha *= value; break;
            case "prct": case "shct": ClipTop = Math.Max(ClipTop, Math.Clamp(value, 0, 1)); break;
            case "prcb": case "shcb": ClipBottom = Math.Min(ClipBottom, Math.Clamp(value, 0, 1)); break;
            case "prcl": case "shcl": ClipLeft = Math.Max(ClipLeft, Math.Clamp(value, 0, 1)); break;
            case "prcr": case "shcr": ClipRight = Math.Min(ClipRight, Math.Clamp(value, 0, 1)); break;
            case "shft": FadeTop = Math.Max(0, value); break;
            case "shfb": FadeBottom = Math.Max(0, value); break;
            case "shfl": FadeLeft = Math.Max(0, value); break;
            case "shfr": FadeRight = Math.Max(0, value); break;
            case "shxs": WaveXSpeed = value; break;
            case "shxp": WaveXPeriod = value; break;
            case "shxa": WaveXAmp = value; break;
            case "shys": WaveYSpeed = value; break;
            case "shyp": WaveYPeriod = value; break;
            case "shya": WaveYAmp = value; break;
        }
    }
}

/// <summary>Snapshot of every evaluated VSM parameter at one point in time (milliseconds).</summary>
public sealed class VsmState
{
    public Dictionary<string, double> Values { get; } = new(StringComparer.Ordinal);
    public VsmProxyValues[] Proxies { get; set; } = [];

    public double Get(string name, double fallback = 0) =>
        Values.TryGetValue(name, out var value) && double.IsFinite(value) ? value : fallback;

    public bool Has(string name) => Values.TryGetValue(name, out var value) && double.IsFinite(value);

    /// <summary>Scroll speed factor applied to note flow: scrollspeed × velocity × per-lane.</summary>
    public double ScrollMultiplier
    {
        get
        {
            var value = Get("scrollspeed", 1) * Get("velocity", 1);
            return double.IsFinite(value) ? Math.Clamp(value, -100, 100) : 1;
        }
    }

    public double LaneScrollMultiplier(int lane)
    {
        if (lane < 0 || lane > 6) return 1;
        var value = Get("scrollind" + lane, 1);
        return double.IsFinite(value) ? Math.Clamp(value, -100, 100) : 1;
    }

    public double NoteAlpha => Math.Clamp(Get("notealp", 1), 0, 1);
    public double NoteRotation => Get("noterot", 0);
    public double YOffset => Get("yoffset", 0);
    public double Wave => Get("wave", 0);
    public double BeatJitter => Get("beat", 0);
    public double Freeze => Get("freeze", 0);
    public bool HasDriven => Has("driven");
    public double Driven => Get("driven", double.NaN);
    public bool HasDrawDistance => Has("drawdist");
    public double DrawDistance => Get("drawdist", double.NaN);

    public double FxContrast => Get("fx_contrast", 1);
    public double FxGlow => Get("fx_glow", Get("bloom", 0));
    public double FxFilm => Get("fx_film", Get("film", 0));
    public double FxChroma => Get("fx_chroma_distort", 0);
    public double Gray => Get("gray", 0);
    public double WhiteFlash => Get("wflash", 0);
    public double Glitch => Get("glitchamp", 0);
    public double GlitchOffset => Get("glitchoffset", 0);
    public double Static => Get("static", 0);
    public double Fish => Get("fish", 0);
    public double Barrel => Get("barrel", 0) + Get("barrel2", 0);
    public double HDistort => Get("hdistort", 0);
    public double Vignette => Get("vig", 0);
    public double Bloom => Get("bloom", 0);
    public double FxHueHue => Get("fx_hue_hue", 0);
    public double FxHueSaturation => Get("fx_hue_saturation", 1);
    public double FxPosterize => Get("fx_posterize", 0);
    public double FxPosterizeVisibility => Get("fx_posterize_vis", 0);
    public double FxTwirl => Get("fx_twirl", 0);
    public double FxUnderwater => Get("fx_underwater", 0);
    public double FxZoom => Get("fx_zoom", 1);
    public double FxRed => Get("fx_red", 0);
    public double FxEdge => Get("fx_edge", 0);
    public double FxColoriseIntensity => Get("fx_colorise_intensity", 0);
    public double FxColoriseRgb => Get("fx_colorise_col_rgb", 0);
    public double UiAlpha => Math.Clamp(Get("uialpha", 1), 0, 1);

    /// <summary>All proxies aggregated into one transform (used when a single playfield is drawn).</summary>
    public VsmProxyValues CombinedProxy
    {
        get
        {
            var result = new VsmProxyValues();
            foreach (var proxy in Proxies)
            {
                result.X += proxy.X;
                result.Y += proxy.Y;
                result.RotationZ += proxy.RotationZ;
                result.Scale *= proxy.Scale;
                result.ScaleX *= proxy.ScaleX;
                result.ScaleY *= proxy.ScaleY;
                result.SkewX += proxy.SkewX;
                result.Alpha *= proxy.Alpha;
                result.ClipTop = Math.Max(result.ClipTop, proxy.ClipTop);
                result.ClipBottom = Math.Min(result.ClipBottom, proxy.ClipBottom);
                result.ClipLeft = Math.Max(result.ClipLeft, proxy.ClipLeft);
                result.ClipRight = Math.Min(result.ClipRight, proxy.ClipRight);
                result.FadeTop = Math.Max(result.FadeTop, proxy.FadeTop);
                result.FadeBottom = Math.Max(result.FadeBottom, proxy.FadeBottom);
                result.FadeLeft = Math.Max(result.FadeLeft, proxy.FadeLeft);
                result.FadeRight = Math.Max(result.FadeRight, proxy.FadeRight);
                result.WaveXSpeed += proxy.WaveXSpeed;
                result.WaveXPeriod += proxy.WaveXPeriod;
                result.WaveXAmp += proxy.WaveXAmp;
                result.WaveYSpeed += proxy.WaveYSpeed;
                result.WaveYPeriod += proxy.WaveYPeriod;
                result.WaveYAmp += proxy.WaveYAmp;
            }
            return result;
        }
    }
}

/// <summary>Evaluates a VSM chart's mods at a point in time (eased interpolation, repeat, proxies).</summary>
public static class VsmEvaluator
{
    private const int MaxInstancesPerMod = 512;
    private const int MaxTotalInstances = 20000;

    private struct Instance
    {
        public double Start;
        public int Order;
        public VsmMod Mod;
    }

    public static VsmState Evaluate(VsmChart? chart, double timeMs, Func<VsmMod, bool>? filter = null)
    {
        var maxProxy = -1;
        var state = new VsmState();
        if (chart == null || chart.Mods.Count == 0)
        {
            state.Proxies = CreateProxies(chart?.Proxies ?? 0, 0);
            return state;
        }
        foreach (var mod in chart.Mods)
        {
            if (filter != null && !filter(mod)) continue;
            maxProxy = Math.Max(maxProxy, mod.Proxy);
        }
        var proxyCount = Math.Clamp(Math.Max(chart.Proxies, maxProxy + 1), 0, 64);
        state.Proxies = CreateProxies(proxyCount, maxProxy + 1);

        if (!double.IsFinite(timeMs)) timeMs = 0;
        var instances = new List<Instance>();
        var order = 0;
        foreach (var mod in chart.Mods)
        {
            if (filter != null && !filter(mod))
            {
                order++;
                continue;
            }
            var modOrder = order++;
            if (!double.IsFinite(mod.Time)) continue;
            if (timeMs < mod.Time) continue;
            if (!mod.IsRepeat)
            {
                instances.Add(new Instance { Start = mod.Time, Order = modOrder, Mod = mod });
                continue;
            }
            var count = (long)Math.Floor((timeMs - mod.Time) / mod.Step) + 1;
            if (count <= 0) continue;
            var first = 0L;
            if (count > MaxInstancesPerMod) first = count - MaxInstancesPerMod;
            if (first < 0) first = 0;
            for (var k = first; k < count; k++)
                instances.Add(new Instance { Start = mod.Time + k * mod.Step, Order = modOrder, Mod = mod });
        }
        if (instances.Count > MaxTotalInstances)
            instances = instances.OrderByDescending(i => i.Start).Take(MaxTotalInstances).OrderBy(i => i.Start).ToList();
        instances.Sort((a, b) =>
        {
            var c = a.Start.CompareTo(b.Start);
            return c != 0 ? c : a.Order.CompareTo(b.Order);
        });

        var lastByKey = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var instance in instances)
        {
            var mod = instance.Mod;
            var key = mod.Proxy >= 0 ? mod.ModName + "@" + mod.Proxy : mod.ModName;
            var duration = Math.Max(0, mod.Duration);
            var progress = duration <= 0 ? 1d : Math.Clamp((timeMs - instance.Start) / duration, 0, 1);
            var eased = Ease(mod.Easing, progress);
            double from;
            if (mod.UsesContinueValue)
            {
                if (!lastByKey.TryGetValue(key, out from))
                    from = double.IsFinite(mod.Value2) ? mod.Value2 : 0;
            }
            else
            {
                from = double.IsNaN(mod.Value1) ? 0 : mod.Value1;
            }
            var to = double.IsNaN(mod.Value2) ? from : mod.Value2;
            var value = from + (to - from) * eased;
            if (!double.IsFinite(value)) value = 0;
            lastByKey[key] = value;
            state.Values[mod.ModName] = value;
            if (mod.Proxy >= 0 && mod.Proxy < state.Proxies.Length)
                state.Proxies[mod.Proxy].Apply(mod.ModName, value);
        }
        return state;
    }

    private static VsmProxyValues[] CreateProxies(int count, int minCount)
    {
        var length = Math.Max(Math.Max(0, count), Math.Max(0, minCount));
        length = Math.Min(length, 64);
        var proxies = new VsmProxyValues[length];
        for (var i = 0; i < length; i++) proxies[i] = new VsmProxyValues();
        return proxies;
    }

    /// <summary>Continue-from-previous sentinel helper.</summary>
    public static bool IsContinue(double value) => Math.Abs(value - VsmMod.ContinueValue) < 0.5;

    /// <summary>All 29 vivid/stasis easings (same maths as the standard Penner set).</summary>
    public static double Ease(string? easing, double t)
    {
        if (!double.IsFinite(t)) return 0;
        t = Math.Clamp(t, 0, 1);
        switch ((easing ?? "linear").Trim())
        {
            case "linear": return t;
            case "inSine": return 1 - Math.Cos(t * Math.PI / 2);
            case "outSine": return Math.Sin(t * Math.PI / 2);
            case "inOutSine": return -(Math.Cos(Math.PI * t) - 1) / 2;
            case "inQuad": return t * t;
            case "outQuad": return 1 - (1 - t) * (1 - t);
            case "inOutQuad": return t < .5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
            case "inCubic": return t * t * t;
            case "outCubic": return 1 - Math.Pow(1 - t, 3);
            case "inOutCubic": return t < .5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2;
            case "inQuart": return t * t * t * t;
            case "outQuart": return 1 - Math.Pow(1 - t, 4);
            case "inOutQuart": return t < .5 ? 8 * t * t * t * t : 1 - Math.Pow(-2 * t + 2, 4) / 2;
            case "inQuint": return t * t * t * t * t;
            case "outQuint": return 1 - Math.Pow(1 - t, 5);
            case "inOutQuint": return t < .5 ? 16 * t * t * t * t * t : 1 - Math.Pow(-2 * t + 2, 5) / 2;
            case "inExpo": return t == 0 ? 0 : Math.Pow(2, 10 * t - 10);
            case "outExpo": return t == 1 ? 1 : 1 - Math.Pow(2, -10 * t);
            case "inOutExpo": return t == 0 ? 0 : t == 1 ? 1 : t < .5
                ? Math.Pow(2, 20 * t - 10) / 2
                : (2 - Math.Pow(2, -20 * t + 10)) / 2;
            case "inCirc": return 1 - Math.Sqrt(1 - t * t);
            case "outCirc": return Math.Sqrt(1 - Math.Pow(t - 1, 2));
            case "inOutCirc": return t < .5
                ? (1 - Math.Sqrt(1 - Math.Pow(2 * t, 2))) / 2
                : (Math.Sqrt(1 - Math.Pow(-2 * t + 2, 2)) + 1) / 2;
            case "inBack": return CubicBackIn(t);
            case "outBack": return 1 - CubicBackIn(1 - t);
            case "inOutBack": return t < .5
                ? Math.Pow(2 * t, 2) * ((1.525 + 1) * 2 * t - 1.525) / 2
                : (Math.Pow(2 * t - 2, 2) * ((1.525 + 1) * (t * 2 - 2) + 1.525) + 2) / 2;
            case "inElastic": return t == 0 ? 0 : t == 1 ? 1 : -Math.Pow(2, 10 * t - 10) * Math.Sin((10 * t - 10.75) * (2 * Math.PI / 3));
            case "outElastic": return t == 0 ? 0 : t == 1 ? 1 : Math.Pow(2, -10 * t) * Math.Sin((10 * t - 0.75) * (2 * Math.PI / 3)) + 1;
            case "inOutElastic": return t == 0 ? 0 : t == 1 ? 1 : t < .5
                ? -(Math.Pow(2, 20 * t - 10) * Math.Sin((20 * t - 11.125) * (2 * Math.PI / 4.5))) / 2
                : (Math.Pow(2, -20 * t + 10) * Math.Sin((20 * t - 11.125) * (2 * Math.PI / 4.5))) / 2 + 1;
            case "inBounce": return 1 - BounceOut(1 - t);
            case "outBounce": return BounceOut(t);
            case "inOutBounce": return t < .5 ? (1 - BounceOut(1 - 2 * t)) / 2 : (1 + BounceOut(2 * t - 1)) / 2;
            default: return t;
        }
    }

    private static double CubicBackIn(double t)
    {
        const double c1 = 1.70158;
        const double c3 = c1 + 1;
        return c3 * t * t * t - c1 * t * t;
    }

    private static double BounceOut(double t)
    {
        const double n1 = 7.5625;
        const double d1 = 2.75;
        if (t < 1 / d1) return n1 * t * t;
        if (t < 2 / d1) { t -= 1.5 / d1; return n1 * t * t + .75; }
        if (t < 2.5 / d1) { t -= 2.25 / d1; return n1 * t * t + .9375; }
        t -= 2.625 / d1;
        return n1 * t * t + .984375;
    }
}

/// <summary>
/// Cumulative scroll coordinate with VSM scrollspeed/velocity integrated over the
/// chart's base scroll coordinate: S(t) = ∫ g(τ) dB(τ). Used by playtest so a
/// scrollspeed mod actually changes note spacing/motion like the original game.
/// </summary>
public sealed class VsmScrollMap
{
    private static readonly Func<VsmMod, bool> ScrollFilter = m => m.ModName is "scrollspeed" or "velocity";
    private readonly VsmChart? chart;
    private readonly Func<double, double> baseCoordinateAt;
    private readonly double[] boundaryTimes;
    private readonly double[] cumulative;
    private readonly double maxTime;
    private readonly double tailMultiplier;
    private readonly bool hasEffects;

    public bool HasScrollEffects => hasEffects;

    public VsmScrollMap(VsmChart? chart, Func<double, double> baseCoordinateAt, double maxTime = 600000)
    {
        this.chart = chart;
        this.baseCoordinateAt = baseCoordinateAt ?? throw new ArgumentNullException(nameof(baseCoordinateAt));
        this.maxTime = Math.Max(1, double.IsFinite(maxTime) ? maxTime : 600000);
        hasEffects = chart != null && chart.Mods.Any(m => m.ModName is "scrollspeed" or "velocity");
        if (!hasEffects)
        {
            boundaryTimes = [0];
            cumulative = [0];
            tailMultiplier = 1;
            return;
        }
        var set = new SortedSet<double> { 0, this.maxTime };
        foreach (var mod in chart!.Mods)
        {
            if (!ScrollFilter(mod) || !double.IsFinite(mod.Time)) continue;
            var step = mod.IsRepeat && mod.Step > 0 ? mod.Step : 0;
            var count = step > 0 ? Math.Min(mod.Repeat, (int)Math.Min(10000, (this.maxTime - mod.Time) / step + 2)) : 1;
            for (var k = 0; k < Math.Max(1, count); k++)
            {
                var start = mod.Time + k * step;
                if (start > this.maxTime) break;
                if (start >= 0) set.Add(start);
                var end = start + Math.Max(0, mod.Duration);
                if (end > 0 && end < this.maxTime) set.Add(end);
            }
        }
        // Keep the integrator cheap even for charts with thousands of repeat instances.
        if (set.Count > 3000)
        {
            var every = (set.Count + 1999) / 2000;
            var reduced = new SortedSet<double> { 0, this.maxTime };
            var index = 0;
            foreach (var point in set)
            {
                if (index++ % every == 0) reduced.Add(point);
            }
            set = reduced;
        }
        boundaryTimes = set.ToArray();
        cumulative = new double[boundaryTimes.Length];
        for (var i = 1; i < boundaryTimes.Length; i++)
            cumulative[i] = cumulative[i - 1] + Integrate(boundaryTimes[i - 1], boundaryTimes[i], 8);
        tailMultiplier = MultiplierAt(this.maxTime);
    }

    private double MultiplierAt(double timeMs)
    {
        var state = VsmEvaluator.Evaluate(chart, timeMs, ScrollFilter);
        var g = state.ScrollMultiplier;
        return double.IsFinite(g) ? g : 1;
    }

    private double Integrate(double from, double to, int steps)
    {
        if (to <= from) return 0;
        var previousTime = from;
        var previousBase = baseCoordinateAt(from);
        var previousG = MultiplierAt(from);
        var sum = 0d;
        for (var i = 1; i <= steps; i++)
        {
            var t = from + (to - from) * i / steps;
            var b = baseCoordinateAt(t);
            var g = MultiplierAt(t);
            sum += (previousG + g) * .5 * (b - previousBase);
            previousBase = b;
            previousG = g;
            previousTime = t;
        }
        return sum;
    }

    /// <summary>VSM-adjusted cumulative scroll coordinate at time t (milliseconds).</summary>
    public double PositionAtMs(double timeMs)
    {
        if (!hasEffects) return baseCoordinateAt(timeMs);
        if (timeMs <= 0) return baseCoordinateAt(timeMs) - baseCoordinateAt(0);
        if (timeMs >= maxTime)
            return cumulative[^1] + tailMultiplier * (baseCoordinateAt(timeMs) - baseCoordinateAt(maxTime));
        var index = Array.BinarySearch(boundaryTimes, timeMs);
        if (index >= 0) return cumulative[index];
        var next = ~index;
        var previous = Math.Max(0, next - 1);
        if (previous >= boundaryTimes.Length - 1) return cumulative[^1];
        return cumulative[previous] + Integrate(boundaryTimes[previous], timeMs, 4);
    }

    public double MultiplierAtTime(double timeMs) => hasEffects ? MultiplierAt(timeMs) : 1;
}
