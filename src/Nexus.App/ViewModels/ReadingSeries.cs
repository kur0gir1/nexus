namespace Nexus.App.ViewModels;

public readonly record struct Reading(DateTimeOffset Time, double? Value, bool BreakBefore = false);

public enum ReadingUnit { Percent, Rate, Battery }

// Time is the horizontal coordinate. Missing observations never become zeroes.
public sealed class ReadingSeries
{
    public Reading[] Points { get; }
    public ReadingUnit Unit { get; }
    public DateTimeOffset Start { get; }
    public DateTimeOffset End { get; }
    public double Ceiling { get; }
    public double? Average { get; }
    public double? Minimum { get; }
    public double? Maximum { get; }
    public bool HasValues => Maximum != null;
    public string Format(double? value) => Unit == ReadingUnit.Rate ? Dashboard.Rate(value) : Dashboard.Percent(value);
    public double Fraction(DateTimeOffset time) =>
        End <= Start ? 1 : Math.Clamp((time - Start).TotalSeconds / (End - Start).TotalSeconds, 0, 1);

    public ReadingSeries(IEnumerable<Reading> readings, ReadingUnit unit, DateTimeOffset end, TimeSpan span)
    {
        Unit = unit;
        End = end;
        Start = end - span;
        var points = new List<Reading>();
        double sum = 0;
        int count = 0;
        foreach (var point in readings)
        {
            if (point.Time < Start || point.Time > End) continue;
            if (point.Value is not double v || !double.IsFinite(v) || v < 0 || (unit != ReadingUnit.Rate && v > 100))
            {
                points.Add(point with { Value = null });
                continue;
            }
            Minimum = Math.Min(Minimum ?? v, v);
            Maximum = Math.Max(Maximum ?? v, v);
            sum += v;
            count++;
            points.Add(point);
        }
        Points = points.ToArray();
        Average = count > 0 ? sum / count : null;
        Ceiling = unit == ReadingUnit.Rate ? Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(1024, Maximum ?? 0)))) : 100;
    }

    public static ReadingSeries Battery(IEnumerable<(DateTimeOffset Time, double? Value)> samples)
    {
        var points = samples.OrderBy(s => s.Time).Select(s => new Reading(s.Time, s.Value)).ToArray();
        for (int i = 1; i < points.Length; i++)
            if (points[i].Time - points[i - 1].Time > TimeSpan.FromMinutes(90))
                points[i] = points[i] with { BreakBefore = true };
        var end = points.LastOrDefault().Time;
        return new(points, ReadingUnit.Battery, end, end - points.FirstOrDefault().Time);
    }

    public int Nearest(double fraction)
    {
        int index = -1;
        double best = double.PositiveInfinity;
        for (int i = 0; i < Points.Length; i++)
        {
            double delta = Math.Abs(Fraction(Points[i].Time) - fraction);
            if (delta < best) { best = delta; index = i; }
        }
        return index;
    }
}
