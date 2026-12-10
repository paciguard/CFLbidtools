using System;
using System.Collections.Generic;
using System.Linq;
using OxyPlot;
using OxyPlot.Series;

namespace PumpSelectionTools
{
    public static class PlotCurveFit
    {
        public static void Apply(PlotModel model, double? digitizedNpshDutyFlow = null)
        {
            foreach (var line in model.Series.OfType<LineSeries>())
            {
                if (HydcalcSelectionPlotter.IsFlowGuide(line.Title)) continue;
                Smooth(line.Points, digitizedNpshDutyFlow is double duty ?
                    segment => FitDigitized(segment, 64, new[] { duty }) : null);
                if (line is AreaSeries area) Smooth(area.Points2, null);
            }
        }

        public static void FitDigitizedLine(LineSeries line, bool bridgeEfficiencyGaps, params double[] anchors)
        {
            if (bridgeEfficiencyGaps) BridgeEfficiencyGaps(line.Points);
            Smooth(line.Points, segment => FitDigitized(segment, 32, anchors, roundJoins: true));
            if (line is AreaSeries area) Smooth(area.Points2, segment => FitDigitized(segment, 32, anchors, roundJoins: true));
        }

        private static void BridgeEfficiencyGaps(List<DataPoint> points)
        {
            int first = points.FindIndex(Valid), last = points.FindLastIndex(Valid);
            if (first < 0 || first == last) return;
            // Only bridge a short internal break between comparable contour estimates.
            double maxSpan = (points[last].X - points[first].X) * .12;
            for (int i = last - 1; i > first;)
            {
                if (Valid(points[i])) { i--; continue; }
                int right = i + 1;
                while (!Valid(points[i])) i--;
                var a = points[i];
                var b = points[right];
                if (b.X > a.X && b.X - a.X <= maxSpan && Math.Abs(a.Y - b.Y) <= 6)
                    points.RemoveRange(i + 1, right - i - 1);
            }
        }

        private static void Smooth(List<DataPoint> points, Func<List<DataPoint>, List<DataPoint>> fit)
        {
            var smoothed = new List<DataPoint>(points.Count);
            for (int start = 0; start < points.Count;)
            {
                if (!Valid(points[start]))
                {
                    smoothed.Add(points[start++]);
                    continue;
                }
                int end = start + 1;
                while (end < points.Count && Valid(points[end])) end++;
                var segment = points.GetRange(start, end - start);
                if (segment.Count >= 3 && segment.Zip(segment.Skip(1), (a, b) => b.X > a.X).All(increasing => increasing))
                {
                    if (fit != null && segment.Count >= 7) segment = fit(segment);
                    AddSpline(smoothed, segment);
                }
                else smoothed.AddRange(segment);
                start = end;
            }
            points.Clear();
            points.AddRange(smoothed);
        }

        private static List<DataPoint> FitDigitized(List<DataPoint> raw, int filterDivisions, double[] anchorFlows,
            bool roundJoins = false)
        {
            const int intervals = 64;
            double first = raw[0].X, last = raw[^1].X, step = (last - first) / intervals;
            double window = (last - first) / filterDivisions;
            double minimum = raw.Min(point => point.Y), maximum = raw.Max(point => point.Y);
            var profile = raw;
            if (roundJoins)
            {
                // Uniform samples on the same straight segment are not independent measurements.
                // Fit the changes of slope first, so the sampling grid does not force sharp corners.
                var knots = new List<DataPoint> { raw[0] };
                for (int i = 1; i < raw.Count - 1; i++)
                {
                    var a = knots[^1];
                    var b = raw[i];
                    var c = raw[i + 1];
                    double y = a.Y + (c.Y - a.Y) * ((b.X - a.X) / (c.X - a.X));
                    if (Math.Abs(b.Y - y) > 1e-9 * Math.Max(1, maximum - minimum))
                        knots.Add(b);
                }
                knots.Add(raw[^1]);
                profile = new List<DataPoint>();
                AddSpline(profile, knots, subdivisions: 16);
            }
            double Filter(double q)
            {
                // Filter in flow space so extra samples near a contour crossing cannot bias the fit.
                double h = Math.Min(window, Math.Min(q - first, last - q) / 3);
                double Median(double x)
                {
                    double a = Sample(profile, x - 2 * h), b = Sample(profile, x), c = Sample(profile, x + 2 * h);
                    return Math.Max(Math.Min(a, b), Math.Min(Math.Max(a, b), c));
                }
                return (Median(q - h) + 2 * Median(q) + Median(q + h)) / 4;
            }

            var pinned = anchorFlows.Where(q => q > first && q < last).Distinct().Order().ToArray();
            var anchors = pinned.Select((q, i) =>
            {
                double previous = i == 0 ? first : pinned[i - 1];
                double next = i == pinned.Length - 1 ? last : pinned[i + 1];
                double radius = Math.Min(4 * window, Math.Min(q - previous, next - q));
                double value = Sample(raw, q);
                return (Flow: q, Value: value, Radius: radius, Correction: value - Filter(q));
            }).ToArray();
            var fitted = new List<DataPoint>(intervals + anchors.Length + 1) { raw[0] };
            for (int i = 1; i < intervals; i++)
            {
                double q = first + i * step;
                if (anchors.Any(anchor => Math.Abs(q - anchor.Flow) < step * 1e-6)) continue;
                double y = Filter(q);
                foreach (var anchor in anchors)
                {
                    double weight = Math.Max(0, 1 - Math.Abs(q - anchor.Flow) / anchor.Radius);
                    y += anchor.Correction * weight * weight * (3 - 2 * weight);
                }
                fitted.Add(new DataPoint(q, Math.Clamp(y, minimum, maximum)));
            }
            fitted.AddRange(anchors.Select(anchor => new DataPoint(anchor.Flow, anchor.Value)));
            fitted.Add(raw[^1]);
            return fitted.OrderBy(point => point.X).ToList();
        }

        private static double Sample(List<DataPoint> points, double q)
        {
            int lo = 0, hi = points.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (q < points[mid].X) hi = mid;
                else lo = mid;
            }
            var a = points[lo];
            var b = points[hi];
            return a.Y + (b.Y - a.Y) * Math.Clamp((q - a.X) / (b.X - a.X), 0, 1);
        }

        private static void AddSpline(List<DataPoint> result, List<DataPoint> points, int subdivisions = 4)
        {
            var widths = new double[points.Count - 1];
            var slopes = new double[widths.Length];
            for (int i = 0; i < widths.Length; i++)
            {
                widths[i] = points[i + 1].X - points[i].X;
                slopes[i] = (points[i + 1].Y - points[i].Y) / widths[i];
            }
            // Shape-preserving cubic Hermite slopes: plateaus and extrema do not introduce overshoot.
            var tangents = new double[points.Count];
            tangents[0] = slopes[0];
            tangents[^1] = slopes[^1];
            for (int i = 1; i < tangents.Length - 1; i++)
            {
                double left = slopes[i - 1], right = slopes[i];
                if (left == 0 || right == 0 || Math.Sign(left) != Math.Sign(right)) continue;
                double w1 = 2 * widths[i] + widths[i - 1], w2 = widths[i] + 2 * widths[i - 1];
                tangents[i] = (w1 + w2) / (w1 / left + w2 / right);
            }
            for (int i = 0; i < widths.Length; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                result.Add(a);
                for (int j = 1; j < subdivisions; j++)
                {
                    double t = (double)j / subdivisions, u = 1 - t;
                    double y = a.Y + t * t * (3 - 2 * t) * (b.Y - a.Y) +
                        t * u * widths[i] * (u * tangents[i] - t * tangents[i + 1]);
                    result.Add(new DataPoint(a.X + t * widths[i], Math.Clamp(y, Math.Min(a.Y, b.Y), Math.Max(a.Y, b.Y))));
                }
            }
            result.Add(points[^1]);
        }

        private static bool Valid(DataPoint point) => double.IsFinite(point.X) && double.IsFinite(point.Y);
    }
}
