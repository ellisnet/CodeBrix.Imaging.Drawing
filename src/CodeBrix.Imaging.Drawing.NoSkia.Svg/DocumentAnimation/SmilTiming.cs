using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// SMIL timing - clock values, begin / end lists (offsets and syncbases), the active duration and
// the intervals, evaluated for a time passed in. A port of the reference crate's smil_timing.rs.
// </summary>
internal static class SmilClock
{
    // A number as the reference parses one: sign, decimals and an exponent, no white space
    public static bool TryNumber(string text, out double value)
    {
        value = 0;
        if (String.IsNullOrEmpty(text) || Char.IsWhiteSpace(text[0]) || Char.IsWhiteSpace(text[text.Length - 1])) { return false; }
        return Double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out value);
    }

    // A SMIL clock value in seconds: "02:30:03", "02:33", "3.2h", "45min", "30s", "5ms", "12.467"
    public static double? Clock(string text)
    {
        if (text == null) { return null; }
        string t = text.Trim();
        if (t.Length == 0) { return null; }
        double v;
        if (t.Contains(':'))
        {
            string[] parts = t.Split(':');
            var n = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!TryNumber(parts[i].Trim(), out n[i])) { return null; }
            }
            if (n.Length == 2) { v = (n[0] * 60.0) + n[1]; }
            else if (n.Length == 3) { v = (n[0] * 3600.0) + (n[1] * 60.0) + n[2]; }
            else { return null; }
        }
        else if (t.EndsWith("ms", StringComparison.Ordinal))
        {
            if (!TryNumber(t.Substring(0, t.Length - 2).Trim(), out v)) { return null; }
            v /= 1000.0;
        }
        else if (t.EndsWith("min", StringComparison.Ordinal))
        {
            if (!TryNumber(t.Substring(0, t.Length - 3).Trim(), out v)) { return null; }
            v *= 60.0;
        }
        else if (t.EndsWith('h'))
        {
            if (!TryNumber(t.Substring(0, t.Length - 1).Trim(), out v)) { return null; }
            v *= 3600.0;
        }
        else if (t.EndsWith('s'))
        {
            if (!TryNumber(t.Substring(0, t.Length - 1).Trim(), out v)) { return null; }
        }
        else if (!TryNumber(t, out v))
        {
            return null;
        }
        return Double.IsFinite(v) ? v : null;
    }

    // An offset with an optional sign ("+2s", "-0.5s", "1")
    public static double? SignedClock(string text)
    {
        string t = text.Trim();
        if (t.StartsWith('-')) { return -Clock(t.Substring(1)); }
        if (t.StartsWith('+')) { return Clock(t.Substring(1)); }
        return Clock(t);
    }

    // Parses a begin / end list
    public static List<SmilTimeSpec> TimeList(string text)
        => text.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0).Select(TimeSpecOf).ToList();

    private static SmilTimeSpec TimeSpecOf(string s)
    {
        if (s == "indefinite") { return SmilTimeSpec.Indefinite(); }
        double? v = SignedClock(s);
        if (v.HasValue) { return SmilTimeSpec.Offset(v.Value); }
        foreach ((string token, bool end) in new[] { (".begin", false), (".end", true) })
        {
            int at = s.IndexOf(token, StringComparison.Ordinal);
            if (at < 0) { continue; }
            string id = s.Substring(0, at);
            string rest = s.Substring(at + token.Length).Trim();
            double? offset = rest.Length == 0 ? 0.0 : SignedClock(rest.Replace(" ", String.Empty));
            if (id.Length > 0 && !id.Contains('(') && offset.HasValue)
            {
                return SmilTimeSpec.Sync(id, end, offset.Value);
            }
        }
        return SmilTimeSpec.Ignored(s);
    }
}

// One entry of a begin or end list
internal sealed class SmilTimeSpec
{
    private SmilTimeSpec(SmilTimeSpecKind kind, double offset, string id, bool end, string text)
    {
        Kind = kind;
        OffsetValue = offset;
        Id = id;
        End = end;
        Text = text;
    }

    public SmilTimeSpecKind Kind { get; }

    public double OffsetValue { get; }

    // id.begin / id.end
    public string Id { get; }

    public bool End { get; }

    // Anything that is not time-based (events, repeat(n), accessKey, wallclock): kept for the report
    public string Text { get; }

    public static SmilTimeSpec Offset(double value) => new SmilTimeSpec(SmilTimeSpecKind.Offset, value, null, false, null);

    public static SmilTimeSpec Sync(string id, bool end, double offset) => new SmilTimeSpec(SmilTimeSpecKind.Sync, offset, id, end, null);

    public static SmilTimeSpec Indefinite() => new SmilTimeSpec(SmilTimeSpecKind.Indefinite, 0, null, false, null);

    public static SmilTimeSpec Ignored(string text) => new SmilTimeSpec(SmilTimeSpecKind.Ignored, 0, null, false, text);

    public bool IsTimeBased => Kind == SmilTimeSpecKind.Offset || Kind == SmilTimeSpecKind.Sync;
}

internal enum SmilTimeSpecKind
{
    Offset = 0,
    Sync = 1,
    Indefinite = 2,
    Ignored = 3,
}

// restart
internal enum SmilRestart
{
    Always = 0,
    WhenNotActive = 1,
    Never = 2,
}

// One interval: begin and end (may be infinite)
internal readonly struct SmilInterval : IEquatable<SmilInterval>
{
    public SmilInterval(double begin, double end)
    {
        Begin = begin;
        End = end;
    }

    public double Begin { get; }

    public double End { get; }

    public bool Equals(SmilInterval other) => Begin.Equals(other.Begin) && End.Equals(other.End);

    public override bool Equals(object obj) => obj is SmilInterval other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Begin, End);
}

// Where an animation is at a time
internal readonly struct SmilPhase
{
    public SmilPhase(double begin, double simple, double iteration)
    {
        Begin = begin;
        Simple = simple;
        Iteration = iteration;
    }

    // The interval's begin (the sandwich's priority)
    public double Begin { get; }

    // The time within the simple duration (0..dur; dur itself at a frozen whole-iteration end)
    public double Simple { get; }

    // The repeat iteration (0 first)
    public double Iteration { get; }
}

// The timing attributes of one animation element
internal sealed class SmilTiming
{
    public List<SmilTimeSpec> Begin { get; set; } = new List<SmilTimeSpec>();

    public List<SmilTimeSpec> EndList { get; set; } = new List<SmilTimeSpec>();

    // The simple duration; null = indefinite (or unspecified)
    public double? Dur { get; set; }

    // null = unspecified; +infinity = indefinite
    public double? RepeatCount { get; set; }

    public double? RepeatDur { get; set; }

    public double Min { get; set; }

    public double Max { get; set; } = Double.PositiveInfinity;

    public SmilRestart Restart { get; set; }

    public bool Freeze { get; set; }

    // The intended active duration of an interval beginning at `begin`, before end cuts; null
    //   when an end list exists but has no instance after the begin
    private double? ActiveDuration(double begin, IReadOnlyList<double> ends, bool hasEnd)
    {
        double ad;
        if (!RepeatCount.HasValue && !RepeatDur.HasValue)
        {
            ad = Dur ?? Double.PositiveInfinity;
        }
        else
        {
            double? a = RepeatCount.HasValue
                ? (Double.IsInfinity(RepeatCount.Value) ? Double.PositiveInfinity : (Dur.HasValue ? Dur.Value * RepeatCount.Value : Double.PositiveInfinity))
                : null;
            double? b = RepeatDur;
            if (a.HasValue && b.HasValue) { ad = Math.Min(a.Value, b.Value); }
            else if (a.HasValue) { ad = a.Value; }
            else if (b.HasValue) { ad = b.Value; }
            else { ad = Double.PositiveInfinity; }
        }
        if (hasEnd)
        {
            double? found = null;
            foreach (double e in ends)
            {
                if (e > begin) { found = e; break; }
            }
            if (found.HasValue)
            {
                ad = Math.Min(ad, found.Value - begin);
            }
            else if (ends.Count > 0)
            {
                return null;
            }
        }
        return Math.Min(Math.Max(ad, Min), Max);
    }

    // The intervals for begin and end instance times (sorted), up to `horizon`
    public List<SmilInterval> Intervals(IReadOnlyList<double> begins, IReadOnlyList<double> ends, double horizon)
    {
        bool hasEnd = EndList.Count > 0 && EndList.Any(e => e.IsTimeBased);
        var output = new List<SmilInterval>();
        double from = Double.NegativeInfinity;
        double lastBegin = Double.NegativeInfinity;
        while (output.Count < 10_000)
        {
            double? found = null;
            foreach (double x in begins)
            {
                if (x >= from && x > lastBegin) { found = x; break; }
            }
            if (!found.HasValue) { break; }
            double b = found.Value;
            if (b > horizon) { break; }
            if (Restart == SmilRestart.Never && output.Count > 0) { break; }
            double? ad = ActiveDuration(b, ends, hasEnd);
            if (!ad.HasValue) { break; }
            double end = b + ad.Value;
            if (Restart == SmilRestart.Always)
            {
                foreach (double x in begins)
                {
                    if (x > b && x < end) { end = x; break; }
                }
            }
            output.Add(new SmilInterval(b, end));
            if (Double.IsInfinity(end)) { break; }
            from = end;
            lastBegin = b;
        }
        return output;
    }

    // The phase at `t`, or null when the animation has no effect then (before its first begin, or
    //   after an end with fill="remove")
    public SmilPhase? Phase(IReadOnlyList<SmilInterval> intervals, double t)
    {
        SmilInterval? current = null;
        for (int i = intervals.Count - 1; i >= 0; i--)
        {
            if (intervals[i].Begin <= t) { current = intervals[i]; break; }
        }
        if (!current.HasValue) { return null; }
        SmilInterval c = current.Value;
        bool active = t < c.End;
        if (!active && !Freeze) { return null; }
        double elapsed = active ? t - c.Begin : c.End - c.Begin;
        double simple, iteration;
        if (Dur.HasValue && Dur.Value > 0.0 && Double.IsFinite(elapsed))
        {
            double d = Dur.Value;
            double n = Math.Floor(elapsed / d);
            double s = elapsed - (n * d);
            if (!active && Math.Abs(s) < 1e-9 && n > 0.0)
            {
                simple = d;
                iteration = n - 1.0;
            }
            else
            {
                simple = s;
                iteration = n;
            }
        }
        else
        {
            simple = elapsed;
            iteration = 0.0;
        }
        return new SmilPhase(c.Begin, simple, iteration);
    }
}
