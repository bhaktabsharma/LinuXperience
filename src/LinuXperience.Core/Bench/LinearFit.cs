namespace LinuXperience.Core.Bench;

public readonly record struct LinearFitResult(double Slope, double Intercept, double SlopeStdErr, int N);

public static class LinearFit
{
    /// <summary>
    /// Ordinary least squares. <paramref name="yQuantization"/> is the reading step (1 for whole-percent battery values);
    /// the slope error never drops below what rounding alone causes, so a perfectly flat series cannot claim "zero error".
    /// </summary>
    public static LinearFitResult? Fit(IReadOnlyList<(double X, double Y)> pts, double yQuantization = 0)
    {
        var n = pts.Count;
        if (n < 3) return null;
        var mx = pts.Average(p => p.X);
        var my = pts.Average(p => p.Y);
        var sxx = pts.Sum(p => (p.X - mx) * (p.X - mx));
        if (sxx <= 1e-12) return null;
        var sxy = pts.Sum(p => (p.X - mx) * (p.Y - my));
        var slope = sxy / sxx;
        var intercept = my - slope * mx;
        var sse = pts.Sum(p => { var r = p.Y - (intercept + slope * p.X); return r * r; });
        var se = Math.Sqrt(sse / (n - 2) / sxx);
        if (yQuantization > 0) se = Math.Max(se, Math.Sqrt(yQuantization * yQuantization / 12.0 / sxx));
        return new LinearFitResult(slope, intercept, se, n);
    }
}
