using System;
using System.Linq;
using System.Collections.Generic;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Annotations;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace PumpSelectionTools
{
    public static class HydcalcSelectionPlotter
    {
        public const string PreferredRegionTag = "PreferredRegion";
        public const string NpshrStartGuide = "NPSHr start (ref.)";
        public static bool IsFlowGuide(string title) =>
            title is CurveFlowLimit.Catalog or CurveFlowLimit.MsdWater or CurveFlowLimit.AhlstarWater or NpshrStartGuide;
        private static readonly OxyColor EfficiencyColor = OxyColors.Green;

        public static PlotModel[] Create(HydcalcSelection selection, double density, double? efficiencyOverride = null,
            double? dutyFlow = null, double? dutyHead = null, int? dutyRpm = null,
            double preferredMin = HydcalcSizing.PreferredMinRatio, double preferredMax = HydcalcSizing.PreferredMaxRatio, string series = null)
        {
            double viscosity = selection.ViscosityCst;
            double? firstStageRatio = selection.FirstStageTrimRatio;
            if (dutyFlow.HasValue && dutyHead.HasValue && dutyFlow > 0 && dutyHead > 0 &&
                (Math.Abs(dutyFlow.Value - selection.Flow) > 1e-8 || Math.Abs(dutyHead.Value - selection.Head) > 1e-6 ||
                 (dutyRpm.HasValue && dutyRpm.Value != selection.Rpm)))
            {
                if (selection.PdfReference != null)
                    throw new InvalidOperationException("The pump duty changed. Run selection again.");
                int rpm = dutyRpm ?? selection.Rpm;
                double dutyMinimum = HydcalcSizing.MinimumTrimRatio(selection.Curve, selection.SuctionCurve, firstStageRatio);
                double ratio, actualHead, efficiency, npshr;
                if (!HydcalcSizing.TryDiameter(selection.Curve, selection.SuctionCurve, selection.Stages, rpm,
                    dutyFlow.Value, dutyHead.Value, dutyMinimum, out ratio, viscosity, firstStageRatio) ||
                    !HydcalcSizing.TryEvaluate(selection.Curve, selection.SuctionCurve, selection.Stages, rpm,
                    ratio, dutyFlow.Value, selection.Options, out actualHead, out efficiency, out npshr, viscosity, firstStageRatio))
                    throw new InvalidOperationException("The selected pump cannot produce the current duty. Run selection again.");
                selection = new HydcalcSelection { Property = selection.Property, Curve = selection.Curve,
                    SuctionCurve = selection.SuctionCurve, Stages = selection.Stages, Rpm = rpm, DiameterRatio = ratio,
                    Efficiency = efficiency, Npshr = npshr, Flow = dutyFlow.Value, Head = actualHead, Options = selection.Options,
                    ViscosityCst = viscosity, FirstStageTrimRatio = firstStageRatio };
            }
            var head = Model((series ?? selection.Property.Field(0)) + " " + selection.Property.Field(1), "Head (m)");
            head.Legends.Add(new PreviewLegend { LegendPosition = LegendPosition.TopRight, LegendPlacement = LegendPlacement.Inside,
                LegendFontSize = 8, LegendSymbolLength = 18, LegendSymbolMargin = 4,
                LegendPadding = 5, LegendItemSpacing = 2, LegendBackground = OxyColors.White, LegendBorder = OxyColors.Gray });
            head.Axes.Add(new LinearAxis { Position = AxisPosition.Right, Key = "Efficiency", Title = "Efficiency (%)",
                Minimum = 0, Maximum = 100, IsZoomEnabled = false, IsPanEnabled = false });
            head.Subtitle = selection.Stages + " stages" +
                (string.IsNullOrWhiteSpace(selection.HydraulicGroup) ? "" : " / Group " + selection.HydraulicGroup) +
                " / " + selection.Rpm + " rpm" + (selection.Property.Field(0) == "GSG" ? " / In-line only" : "") +
                (selection.SuctionCurve == null ? " / " : "\n") + selection.HydraulicLabel;
            var npsh = Model("NPSHr", "NPSHr (m)");
            var power = Model("Shaft power", "Power (kW)");
            if (selection.PdfReference is PdfTrimCurves reference)
            {
                AddPdfTraces(head, npsh, power, selection, reference, density, preferredMin, preferredMax);
                return new[] { head, npsh, power };
            }
            if (viscosity > 1) npsh.Subtitle = "Estimated for viscosity; verify with manufacturer";
            else if (selection.SuctionCurve != null) npsh.Subtitle = "First-stage impeller " + selection.SuctionCurve.CurveNumber;
            double qFactor, hFactor, eq, ef;
            HydcalcMath.TrimFactors(selection.Curve, selection.DiameterRatio, out qFactor, out hFactor, out eq, out ef);
            double ratedScale = qFactor * HydcalcSizing.FlowCorrection(selection.Curve, selection.Rpm, selection.DiameterRatio, viscosity);
            double fullFlow = selection.Curve.Points.Last().FlowM3h * selection.Rpm / selection.Curve.Rpm.Value;
            var npshCurve = selection.SuctionCurve ?? selection.Curve;
            var inletRatio = firstStageRatio ?? HydcalcSizing.FirstStageRatio(selection.SuctionCurve, selection.DiameterRatio);
            double npshLimit = npshCurve.Points.Last().FlowM3h * selection.Rpm / npshCurve.Rpm.Value *
                (selection.Options.WithNpshCutting ? inletRatio : 1);
            double maxFlow = viscosity > 1 ? Math.Max(fullFlow, npshLimit) : fullFlow;
            var inletStart = npshCurve.Points.FirstOrDefault(p => p.Npshr > 0 && double.IsFinite(p.Npshr));
            var inletFlowScale = (double)selection.Rpm / npshCurve.Rpm.Value * (selection.Options.WithNpshCutting ? inletRatio : 1);
            var flows = Enumerable.Range(0, 241).Select(i => maxFlow * i / 240).Concat(new[] { selection.Flow, fullFlow * ratedScale })
                .Concat(inletStart == null ? Array.Empty<double>() : new[] { inletStart.FlowM3h * inletFlowScale })
                .GroupBy(q => Math.Round(q, 9)).Select(g => g.Any(q => q == selection.Flow) ? selection.Flow : g.First()).OrderBy(q => q).ToArray();
            var hRated = new LineSeries { Title = "Rated D=" + (selection.DiameterRatio * selection.Curve.MaxDiameterMm.Value).ToString("0.#") + " mm", Color = OxyColors.Blue, StrokeThickness = 3 };
            var hMax = new LineSeries { Title = "Maximum D=" + selection.Curve.MaxDiameterMm.Value.ToString("0.#") + " mm", Color = OxyColors.Black, LineStyle = LineStyle.Solid, StrokeThickness = 2 };
            var hMin = new LineSeries { Title = "Minimum diameter", Color = OxyColors.Gray, LineStyle = LineStyle.Solid, StrokeThickness = 2 };
            var nRated = new LineSeries { Title = "NPSHr", Color = OxyColors.Blue };
            var pRated = new LineSeries { Title = "Shaft power", Color = OxyColors.Blue };
            var efficiencyCurve = new LineSeries { Title = "Efficiency (%)", Color = EfficiencyColor,
                YAxisKey = "Efficiency", StrokeThickness = 2 };
            double minimum = HydcalcSizing.MinimumTrimRatio(selection.Curve, selection.SuctionCurve, firstStageRatio);
            bool canTrim = minimum < 1;
            hMin.Title = "Minimum D=" + (minimum * selection.Curve.MaxDiameterMm.Value).ToString("0.#") + " mm";
            double bestEfficiency = double.NegativeInfinity, bestFlow = double.NaN, bestHead = double.NaN;
            foreach (double flow in flows)
            {
                double h, e, n;
                HydcalcSizing.TryEvaluate(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                    selection.DiameterRatio, flow, selection.Options, out h, out e, out n, viscosity, firstStageRatio);
                if (viscosity > 1 || !double.IsFinite(n))
                    HydcalcSizing.TryNpshr(npshCurve, selection.Rpm, inletRatio,
                        flow, selection.Options, viscosity, out n);
                double ratedHead;
                bool hasRatedHead = HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                    selection.DiameterRatio, flow, out ratedHead, viscosity, firstStageRatio);
                if (hasRatedHead)
                    hRated.Points.Add(new DataPoint(flow, ratedHead));
                else hRated.Points.Add(DataPoint.Undefined);
                if (!double.IsNaN(n) && n > 0) nRated.Points.Add(new DataPoint(flow, n));
                else nRated.Points.Add(DataPoint.Undefined);
                if (flow > 0 && hasRatedHead && e > 0 && e <= 100)
                {
                    if (e > bestEfficiency) { bestEfficiency = e; bestFlow = flow; bestHead = ratedHead; }
                    if (efficiencyOverride.HasValue) e = Math.Min(100, e * efficiencyOverride.Value / selection.Efficiency);
                    efficiencyCurve.Points.Add(new DataPoint(flow, e));
                    pRated.Points.Add(new DataPoint(flow, density * 9.81 * (flow / 3600) * ratedHead / (e / 100) / 1000));
                }
                else
                {
                    if (flow == 0 && selection.Curve.Points[0].FlowM3h == 0 && selection.Curve.Points[0].Efficiency == 0)
                        efficiencyCurve.Points.Add(new DataPoint(0, 0));
                    else efficiencyCurve.Points.Add(DataPoint.Undefined);
                    if (flow > 0) pRated.Points.Add(DataPoint.Undefined);
                }
                if (canTrim)
                {
                    hMax.Points.Add(HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                        1, flow, out h, viscosity, firstStageRatio) ? new DataPoint(flow, h) : DataPoint.Undefined);
                    hMin.Points.Add(HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                        minimum, flow, out h, viscosity, firstStageRatio) ? new DataPoint(flow, h) : DataPoint.Undefined);
                }
            }
            var lowPower = new List<DataPoint>();
            foreach (var source in selection.Curve.Points.Where(p => p.FlowM3h > 0))
            {
                double q = source.FlowM3h * selection.Rpm / selection.Curve.Rpm.Value * ratedScale;
                double h, e, n;
                HydcalcSizing.TryEvaluate(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                    selection.DiameterRatio, q, selection.Options, out h, out e, out n, viscosity, firstStageRatio);
                if (h <= 0 || double.IsNaN(h) || e <= 0 || e > 100 || double.IsNaN(e)) continue;
                if (efficiencyOverride.HasValue) e = Math.Min(100, e * efficiencyOverride.Value / selection.Efficiency);
                lowPower.Add(new DataPoint(q, density * 9.81 * (q / 3600) * h / (e / 100) / 1000));
                if (lowPower.Count == 4) break;
            }
            if (lowPower.Count >= 2 && selection.Curve.Points[0].FlowM3h <= 1e-8 &&
                (selection.SuctionCurve == null || selection.SuctionCurve.Points[0].FlowM3h <= 1e-8))
            {
                double shutoff = EstimateShutoffPower(lowPower);
                while (pRated.Points.Count > 0 && double.IsNaN(pRated.Points[0].X))
                    pRated.Points.RemoveAt(0);
                pRated.Points.Insert(0, new DataPoint(0, shutoff));
            }
            if (canTrim) { head.Series.Add(hMax); head.Series.Add(hMin); }
            head.Series.Add(hRated); head.Series.Add(efficiencyCurve);
            npsh.Series.Add(nRated); power.Series.Add(pRated);
            AddConvertedAxis(npsh, 3.280839895, "NPSHr (ft)");
            AddConvertedAxis(power, 1.34102209, "Power (hp)");
            AddPreferredRegion(head, selection, minimum, preferredMin, preferredMax);
            double mcsfBase = double.NaN;
            bool isZ = string.Equals(selection.Property.Field(0).Trim(), "Z", StringComparison.OrdinalIgnoreCase);
            if (isZ)
            {
                PumpTableCache.Load();
                var row = PumpTableCache.Rows.FirstOrDefault(r => string.Equals(r.PumpType.Trim(), "Z", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(r.PumpSize.Trim(), selection.Property.Field(1).Trim(), StringComparison.OrdinalIgnoreCase) && r.MinFlow > 0);
                if (row != null) mcsfBase = row.MinimumStableFlowAt(selection.Rpm);
            }
            if (double.IsFinite(mcsfBase))
                AddMcsfCurve(head, minimum, mcsfBase,
                    ratio => ratio,
                    (ratio, q) => { double h; return HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve,
                        selection.Stages, selection.Rpm, ratio, q, out h, viscosity, firstStageRatio) ? (double?)h : null; },
                    selection.DiameterRatio);
            else
                AddNpshrStartGuide(head, nRated);
            if (canTrim)
            {
                LabelDiameter(head, hMax, "Max", selection.Curve.MaxDiameterMm.Value);
                LabelDiameter(head, hMin, "Min", minimum * selection.Curve.MaxDiameterMm.Value);
            }
            LabelDiameter(head, hRated, "Rated", selection.DiameterRatio * selection.Curve.MaxDiameterMm.Value);
            if (!double.IsNaN(bestFlow)) AddBepMarker(head, bestFlow, bestHead);
            AddDutyMarker(head, selection.Flow, selection.Head);
            AddDutyMarker(npsh, selection.Flow, selection.Npshr);
            double eta = efficiencyOverride ?? selection.Efficiency;
            AddDutyMarker(power, selection.Flow, density * 9.81 * selection.Flow / 3600 * selection.Head / (eta / 100) / 1000);
            return new[] { head, npsh, power };
        }

        private static void AddPdfTraces(PlotModel head, PlotModel npsh, PlotModel power, HydcalcSelection selection,
            PdfTrimCurves reference, double density, double preferredMin, double preferredMax)
        {
            var diameter = selection.DiameterRatio * reference.MaxDiameter;
            var viscosity = selection.ViscosityCst;
            var rated = reference.Samples(selection.Curve, selection.Rpm, diameter, selection.Flow, viscosity);
            var maximum = reference.Samples(selection.Curve, selection.Rpm, reference.MaxDiameter, selection.Flow, viscosity);
            var minimum = reference.Samples(selection.Curve, selection.Rpm, reference.MinDiameter, selection.Flow, viscosity);
            bool xoPlot = reference.VerificationOnly && ZoCatalog.NormalizeFamily(selection.Curve.Family) != null;
            PdfTrimSample[] Performance(PdfTrimSample[] samples) =>
                xoPlot ? XoPlotPerformance(samples, reference.EfficiencyContours) : samples;
            var performance = Performance(rated);
            var bep = xoPlot ? InteriorPlotPeak(performance) : Best(rated);
            LineSeries Line(PlotModel plot, string title, OxyColor color, IEnumerable<PdfTrimSample> samples,
                Func<PdfTrimSample, double?> value, double thickness = 2, string axis = null)
            {
                var line = new LineSeries { Title = title, Color = color, StrokeThickness = thickness, YAxisKey = axis };
                line.Points.AddRange(samples.Select(p => value(p) is double y ? new DataPoint(p.Flow, y) : DataPoint.Undefined));
                plot.Series.Add(line);
                return line;
            }
            var hMax = Line(head, $"Maximum D={reference.MaxDiameter:0.#} mm", OxyColors.Black, maximum, p => p.Head);
            var hMin = Line(head, $"Minimum D={reference.MinDiameter:0.#} mm", OxyColors.Gray, minimum, p => p.Head);
            var hRated = Line(head, $"Rated D={diameter:0.#} mm", OxyColors.Blue, rated, p => p.Head, 3);
            Line(head, "Efficiency (%)", EfficiencyColor, performance, p => p.Efficiency is > 0 and <= 100 ? p.Efficiency : null,
                axis: "Efficiency");
            var nRated = Line(npsh, "NPSHr", OxyColors.Blue, rated, p => p.Npshr);
            Line(power, "Shaft power", OxyColors.Blue, performance, p => p.WaterPower * density / 1000);
            var trimEstimated = reference.HasTrimEstimate(diameter);
            head.Subtitle += $" / digitized at {reference.Rpm} rpm" +
                (trimEstimated ? " / estimated trim" :
                    reference.EstimateTrimPerformance ? " / published max impeller" :
                    reference.MaximumImpellerOnly ? " / max impeller only" :
                    reference.IsPublishedDiameter(diameter) ? "" : " / interpolated trim");
            if (reference.TrimHeadAllowancePercent(diameter) is double headAllowance)
                head.Subtitle += $" / {headAllowance:0.#}% trim head allowance";
            if (reference.SharedHydraulicApiType != null)
                head.Subtitle += $"\nShared {reference.SharedHydraulicApiType} hydraulics; preliminary";
            npsh.Subtitle = viscosity > 1 ? "Estimated for viscosity; verify with manufacturer" :
                trimEstimated ? "Trim estimate; verify with manufacturer"
                : selection.NpshrSource == PdfTrimCurves.AffinityEstimatedNpshr
                ? "Affinity estimate; verify with manufacturer"
                : reference.SharedNpshr.Length > 0
                ? "Shared PDF trace; verify for selected impeller"
                : reference.SharedHydraulicApiType != null ? "Shared hydraulic trace; verify with manufacturer"
                : reference.MaximumImpellerOnly || reference.EstimateTrimPerformance ? "Published max-impeller trace; verify with manufacturer" :
                    "Estimated; verify with manufacturer";
            if (trimEstimated) power.Subtitle = "Trim estimate";
            AddConvertedAxis(npsh, 3.280839895, "NPSHr (ft)");
            AddConvertedAxis(power, 1.34102209, "Power (hp)");

            var maxBep = xoPlot ? InteriorPlotPeak(Performance(maximum)).Flow : Best(maximum).Flow;
            var minBep = xoPlot ? InteriorPlotPeak(Performance(minimum)).Flow : Best(minimum).Flow;
            if (maxBep > 0 && minBep > 0 && preferredMin >= 0 && preferredMax > preferredMin)
            {
                var maxAt = reference.Sampler(selection.Curve, selection.Rpm, reference.MaxDiameter, viscosity, out _);
                var minAt = reference.Sampler(selection.Curve, selection.Rpm, reference.MinDiameter, viscosity, out _);
                var region = new AreaSeries { Title = "Preferred region (est.)", Tag = PreferredRegionTag, Fill = OxyColor.FromArgb(220, 0, 255, 255),
                    Color = OxyColors.Cyan, StrokeThickness = 1 };
                for (int i = 0; i <= 80; i++)
                {
                    double fraction = preferredMin + (preferredMax - preferredMin) * i / 80.0;
                    double qMax = maxBep * fraction, qMin = minBep * fraction;
                    var max = maxAt(qMax);
                    var min = minAt(qMin);
                    if (max.Head is not double high || min.Head is not double low) continue;
                    region.Points.Add(new DataPoint(qMax, high));
                    region.Points2.Add(new DataPoint(qMin, low));
                }
                if (region.Points.Count >= 2) head.Series.Insert(0, region);
            }
            LabelDiameter(head, hMax, "Max", reference.MaxDiameter);
            LabelDiameter(head, hMin, "Min", reference.MinDiameter);
            LabelDiameter(head, hRated, "Rated", diameter);
            if (reference.FlowLimitAt(selection.Rpm, diameter) is { } limit)
            {
                double cut = limit.Flow;
                var bottom = reference.Sample(selection.Curve, selection.Rpm, reference.MinDiameter, cut, viscosity);
                var top = reference.Sample(selection.Curve, selection.Rpm, reference.MaxDiameter, cut, viscosity);
                AddFlowGuide(head, limit.Label, cut, bottom.Head, top.Head);
            }
            else AddNpshrStartGuide(head, nRated);
            if (bep.Head is double h) AddBepMarker(head, bep.Flow, h);
            AddDutyMarker(head, selection.Flow, selection.Head);
            AddDutyMarker(npsh, selection.Flow, selection.Npshr);
            AddDutyMarker(power, selection.Flow, selection.PowerKw);
        }

        // Plot-only: intersect the rated head polyline with the sheet's labeled contours.
        // A regular sampling grid can miss a crossing entirely, especially at the largest trim.
        public static PdfTrimSample[] XoPlotPerformance(PdfTrimSample[] rated, PdfEfficiencyContour[] contours)
        {
            var points = new List<PdfTrimSample>();
            for (int i = 0; i < rated.Length; i++)
            {
                var b = rated[i];
                var a = i > 0 ? rated[i - 1] : default;
                if (a.Head is > 0 && b.Head is > 0 && b.Flow > a.Flow)
                {
                    var crossings = new SortedDictionary<double, double>();
                    double slope = (b.Head.Value - a.Head.Value) / (b.Flow - a.Flow);
                    double Head(double q) => a.Head.Value + (q - a.Flow) * slope;
                    void Add(double q, double eta)
                    {
                        if (q < a.Flow || q > b.Flow) return;
                        if (!crossings.TryGetValue(q, out var old) || eta < old) crossings[q] = eta;
                    }
                    foreach (var contour in contours)
                    {
                        if (!(contour.Percent is > 0 and <= 100)) continue;
                        for (int j = 1; j < contour.Points.Length; j++)
                        {
                            var u = contour.Points[j - 1];
                            var v = contour.Points[j];
                            if (Math.Max(u[0], v[0]) < a.Flow || Math.Min(u[0], v[0]) > b.Flow) continue;
                            double du = u[1] - Head(u[0]), dv = v[1] - Head(v[0]);
                            if (du == 0 && dv == 0)
                            {
                                Add(Math.Max(a.Flow, Math.Min(u[0], v[0])), contour.Percent);
                                Add(Math.Min(b.Flow, Math.Max(u[0], v[0])), contour.Percent);
                            }
                            else if (Math.Sign(du) != Math.Sign(dv))
                                Add(u[0] + (v[0] - u[0]) * du / (du - dv), contour.Percent);
                        }
                    }
                    double tolerance = 1e-10 * Math.Max(1, b.Flow - a.Flow);
                    foreach (var (q, eta) in crossings)
                    {
                        if (q <= a.Flow + tolerance)
                        {
                            if (points[^1].Efficiency == null) points[^1] = points[^1] with { Efficiency = eta };
                        }
                        else if (q >= b.Flow - tolerance)
                        {
                            if (b.Efficiency == null) b = b with { Efficiency = eta };
                        }
                        else if (q > points[^1].Flow + tolerance)
                            points.Add(new PdfTrimSample(q, Head(q), null, eta, null, null));
                    }
                }
                points.Add(b);
            }

            // Interpolate only between two supported efficiency values on a continuous head trace.
            // No extrapolation beyond the outer anchors, and no bridging missing hydraulics.
            int previous = -1;
            for (int i = 0; i < points.Count; i++)
            {
                var b = points[i];
                if (b.Head is not > 0) { previous = -1; continue; }
                if (b.Efficiency is not (> 0 and <= 100)) continue;
                if (previous >= 0 && i > previous + 1)
                {
                    var a = points[previous];
                    for (int j = previous + 1; j < i; j++)
                    {
                        var p = points[j];
                        double t = (p.Flow - a.Flow) / (b.Flow - a.Flow);
                        points[j] = p with { Efficiency = a.Efficiency + t * (b.Efficiency - a.Efficiency) };
                    }
                }
                previous = i;
            }
            return points.Select(p => p with { WaterPower = p.Flow > 0 && p.Head is > 0 && p.Efficiency is > 0
                ? 9.81 * p.Flow * p.Head / (36 * p.Efficiency) : null }).ToArray();
        }

        private static PdfTrimSample InteriorPlotPeak(PdfTrimSample[] samples)
        {
            var peak = Best(samples);
            if (peak.Efficiency is not double eta) return default;
            int i = Array.IndexOf(samples, peak);
            // Contour traces can end while efficiency is still rising. An endpoint is not a verified BEP.
            bool LowerOnSide(int step)
            {
                for (int j = i + step; j >= 0 && j < samples.Length && samples[j].Efficiency is double value; j += step)
                    if (value < eta - .01) return true;
                return false;
            }
            return LowerOnSide(-1) && LowerOnSide(1) ? peak : default;
        }

        private static PdfTrimSample Best(IEnumerable<PdfTrimSample> samples) =>
            samples.Where(p => p.Efficiency is > 0 and <= 100).DefaultIfEmpty().MaxBy(p => p.Efficiency);

        private sealed class PreviewLegend : Legend
        {
            public override OxySize GetLegendSize(IRenderContext context, OxySize available)
            {
                // SVG text measurement can underestimate the width of the diameter labels.
                var size = base.GetLegendSize(context, available);
                return new OxySize(Math.Min(available.Width, size.Width + 2 * LegendFontSize), size.Height);
            }
        }

        public static double EstimateShutoffPower(IList<DataPoint> points)
        {
            var first = points[0];
            var last = points[points.Count - 1];
            double estimate = first.Y - first.X * (last.Y - first.Y) / (last.X - first.X);
            return estimate > 0 && !double.IsInfinity(estimate) ? estimate : first.Y;
        }
        public static void AddConvertedAxis(PlotModel model, double factor, string title)
        {
            var metric = model.Axes.OfType<LinearAxis>().First(a => a.Position == AxisPosition.Left);
            double maximum = model.Series.OfType<LineSeries>().Where(s => !(s is AreaSeries))
                .SelectMany(s => s.Points).Where(p => !double.IsNaN(p.Y) && !double.IsInfinity(p.Y) && p.Y > 0)
                .Select(p => p.Y).DefaultIfEmpty(0).Max();
            maximum = maximum > 0 ? maximum * 1.1 : 1;
            metric.Minimum = 0; metric.Maximum = maximum;
            metric.IsZoomEnabled = false; metric.IsPanEnabled = false;
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Right, Title = title, Minimum = 0,
                Maximum = maximum * factor, MajorGridlineStyle = LineStyle.None, MinorGridlineStyle = LineStyle.None,
                IsZoomEnabled = false, IsPanEnabled = false });
        }
        private static void AddPreferredRegion(PlotModel model, HydcalcSelection selection, double minRatio,
            double preferredMin, double preferredMax)
        {
            if (preferredMin < 0 || preferredMax <= preferredMin) return;
            var bep = HydcalcSizing.Bep(selection.Curve);
            double maxBepFlow = bep.FlowM3h * selection.Rpm / selection.Curve.Rpm.Value;
            var viscosity = selection.ViscosityCst;
            var maxCorrection = HydcalcSizing.FlowCorrection(selection.Curve, selection.Rpm, 1, viscosity);
            var minCorrection = HydcalcSizing.FlowCorrection(selection.Curve, selection.Rpm, minRatio, viscosity);
            if (maxBepFlow <= 0 || !double.IsFinite(maxCorrection) || !double.IsFinite(minCorrection)) return;
            double minFlowFactor, hFactor, effQ, effFactor;
            HydcalcMath.TrimFactors(selection.Curve, minRatio, out minFlowFactor, out hFactor, out effQ, out effFactor);
            var region = new AreaSeries { Title = "Preferred region", Tag = PreferredRegionTag, Fill = OxyColor.FromArgb(220, 0, 255, 255),
                Color = OxyColors.Cyan, StrokeThickness = 1 };
            bool started = false;
            for (int i = 0; i <= 80; i++)
            {
                double qWater = maxBepFlow * (preferredMin + (preferredMax - preferredMin) * i / 80.0);
                double qMax = qWater * maxCorrection;
                double qMin = qWater * minFlowFactor * minCorrection;
                double hMax, hMin = 0;
                bool valid = HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                    1, qMax, out hMax, viscosity, selection.FirstStageTrimRatio) &&
                    HydcalcSizing.TryHead(selection.Curve, selection.SuctionCurve, selection.Stages, selection.Rpm,
                        minRatio, qMin, out hMin, viscosity, selection.FirstStageTrimRatio);
                if (!valid) { if (started) break; continue; }
                started = true;
                region.Points.Add(new DataPoint(qMax, hMax));
                region.Points2.Add(new DataPoint(qMin, hMin));
            }
            if (region.Points.Count >= 2)
            {
                if (Math.Abs(1 - minRatio) < 1e-9)
                {
                    var segment = new LineSeries { Title = "Preferred region", Tag = PreferredRegionTag, Color = OxyColors.Cyan, StrokeThickness = 8 };
                    foreach (var point in region.Points) segment.Points.Add(point);
                    model.Series.Insert(0, segment);
                }
                else model.Series.Insert(0, region);
            }
        }
        private static void AddNpshrStartGuide(PlotModel head, LineSeries npsh)
        {
            foreach (var point in npsh.Points)
                if (double.IsFinite(point.X) && point.X >= 0 && double.IsFinite(point.Y) && point.Y >= 0)
                {
                    AddFlowGuide(head, NpshrStartGuide, point.X);
                    return;
                }
        }

        private static void AddFlowGuide(PlotModel model, string title, double flow, double? low = null, double? high = null)
        {
            // A single trim (or a flow outside one head trace) has no two head endpoints.
            // Use a chart-height guide, without extrapolating the pump head at that flow.
            double bottom = 0, top;
            if (low is > 0 && high is > 0 && Math.Abs(high.Value - low.Value) > 1e-8)
                (bottom, top) = (Math.Min(low.Value, high.Value), Math.Max(low.Value, high.Value));
            else
                top = model.Series.OfType<LineSeries>().Where(s => s.Title?.StartsWith("Rated D=") == true)
                    .SelectMany(s => s.Points).Where(p => double.IsFinite(p.Y)).Select(p => p.Y).DefaultIfEmpty(0).Max();
            if (!(top > bottom)) return;
            var line = new LineSeries { Title = title, Tag = flow, Color = OxyColors.Red,
                LineStyle = title == NpshrStartGuide ? LineStyle.Dot : LineStyle.Dash, StrokeThickness = 2 };
            line.Points.Add(new DataPoint(flow, bottom));
            line.Points.Add(new DataPoint(flow, top));
            model.Series.Add(line);
        }

        public static void AddMcsfCurve(PlotModel model, double minRatio, double baseFlow,
            Func<double, double> flowFactor, Func<double, double, double?> headAt, double ratedRatio = 1)
        {
            if (baseFlow < 0 || minRatio <= 0 || minRatio > 1) return;
            var line = new LineSeries { Title = "MCSF", Color = OxyColors.Red, LineStyle = LineStyle.Dash, StrokeThickness = 2 };
            double ratedFlow = baseFlow * flowFactor(ratedRatio);
            line.Tag = ratedFlow;
            for (int i = 0; i <= 40; i++)
            {
                double ratio = minRatio + (1 - minRatio) * i / 40.0;
                double q = baseFlow * flowFactor(ratio);
                double? h = headAt(ratio, q);
                if (h.HasValue && h.Value > 0 && !double.IsNaN(h.Value) && !double.IsInfinity(h.Value))
                    line.Points.Add(new DataPoint(q, h.Value));
                else line.Points.Add(DataPoint.Undefined);
            }
            if (line.Points.Zip(line.Points.Skip(1), (a, b) => double.IsFinite(a.X) && double.IsFinite(b.X) &&
                (Math.Abs(a.X - b.X) > 1e-8 || Math.Abs(a.Y - b.Y) > 1e-8)).Any(distinct => distinct))
                model.Series.Add(line);
            else AddFlowGuide(model, "MCSF", ratedFlow);
        }
        private static PlotModel Model(string title, string axis)
        {
            var model = new PlotModel { Title = title, TitleFontSize = 12, SubtitleFontSize = 9 };
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = "Flow (m3/h)", Minimum = 0,
                MajorGridlineStyle = LineStyle.Solid, MinorGridlineStyle = LineStyle.Dot });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = axis, Minimum = 0,
                MajorGridlineStyle = LineStyle.Solid, MinorGridlineStyle = LineStyle.Dot });
            return model;
        }
        private static void LabelDiameter(PlotModel model, LineSeries series, string label, double diameter)
        {
            var points = series.Points.Where(p => !double.IsNaN(p.Y) && !double.IsInfinity(p.Y) && p.Y > 0).ToList();
            if (points.Count == 0) return;
            model.Annotations.Add(new PlotBoundaryTextAnnotation { Text = label + " D=" + diameter.ToString("0.#") + " mm",
                TextPosition = points[points.Count / 4], CurveStart = points[0], TextColor = series.Color, Stroke = OxyColors.Transparent,
                FontSize = 10, FontWeight = FontWeights.Bold });
        }
        public static void AddDutyMarker(PlotModel model, double x, double y)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y)) return;
            model.Annotations.Add(new DutyPointTriangle(new DataPoint(x, y)) { Tag = "RatedPointTriangle" });
        }
        public static void AddBepMarker(PlotModel model, double x, double y)
        {
            if (double.IsNaN(x) || double.IsInfinity(x) || double.IsNaN(y) || double.IsInfinity(y)) return;
            var marker = new ScatterSeries { Title = "BEP", MarkerType = MarkerType.Circle,
                MarkerFill = EfficiencyColor, MarkerSize = 5 };
            marker.Points.Add(new ScatterPoint(x, y));
            model.Series.Add(marker);
        }
    }

    internal sealed class DutyPointTriangle : Annotation
    {
        private readonly DataPoint point;
        public DutyPointTriangle(DataPoint point) => this.point = point;

        public override void Render(IRenderContext context)
        {
            if (XAxis == null || YAxis == null) return;
            var anchor = Transform(point);
            var area = GetClippingRect();
            const double size = 14;
            const double stroke = 1.5;
            const double inset = stroke / 2;
            if (!area.Contains(anchor) || area.Width < size + stroke || area.Height < size + stroke) return;
            // Slide the outline within the axes rather than mirroring it near an edge.
            var right = Math.Clamp(anchor.X, area.Left + size + inset, area.Right - inset);
            var top = Math.Clamp(anchor.Y, area.Top + inset, area.Bottom - size - inset);
            context.DrawPolygon(new[] { new ScreenPoint(right, top), new ScreenPoint(right, top + size),
                    new ScreenPoint(right - size, top) },
                OxyColors.Undefined, OxyColors.Blue, stroke, EdgeRenderingMode.PreferGeometricAccuracy, null, LineJoin.Round);
        }
    }

    public sealed class PlotBoundaryTextAnnotation : TextAnnotation
    {
        internal DataPoint? CurveStart { get; init; }
        public bool PreferCurveStart { get; set; }
        public OxyRect LastRenderedBounds { get; private set; }

        private struct ScreenSegment
        {
            public double X1, Y1, X2, Y2;
        }

        private static bool Intersects(OxyRect bounds, ScreenSegment line)
        {
            double t0 = 0, t1 = 1, dx = line.X2 - line.X1, dy = line.Y2 - line.Y1;
            bool Clip(double p, double q)
            {
                if (Math.Abs(p) < 1e-12) return q >= 0;
                double t = q / p;
                if (p < 0) { if (t > t1) return false; if (t > t0) t0 = t; }
                else { if (t < t0) return false; if (t < t1) t1 = t; }
                return true;
            }
            return Clip(-dx, line.X1 - bounds.Left) && Clip(dx, bounds.Right - line.X1) &&
                Clip(-dy, line.Y1 - bounds.Top) && Clip(dy, bounds.Bottom - line.Y1);
        }

        private List<ScreenSegment> CurveSegments()
        {
            var segments = new List<ScreenSegment>();
            foreach (var series in PlotModel.Series.OfType<LineSeries>())
            {
                if (series is AreaSeries || !series.IsVisible || series.XAxis == null || series.YAxis == null) continue;
                for (int i = 1; i < series.Points.Count; i++)
                {
                    var a = series.Points[i - 1]; var b = series.Points[i];
                    if (double.IsNaN(a.X) || double.IsNaN(a.Y) || double.IsNaN(b.X) || double.IsNaN(b.Y) ||
                        double.IsInfinity(a.X) || double.IsInfinity(a.Y) || double.IsInfinity(b.X) || double.IsInfinity(b.Y)) continue;
                    segments.Add(new ScreenSegment { X1 = series.XAxis.Transform(a.X), Y1 = series.YAxis.Transform(a.Y),
                        X2 = series.XAxis.Transform(b.X), Y2 = series.YAxis.Transform(b.Y) });
                }
            }
            return segments;
        }

        public override void Render(IRenderContext rc)
        {
            if (PlotModel == null || XAxis == null || YAxis == null || string.IsNullOrEmpty(Text))
            {
                base.Render(rc);
                return;
            }
            var area = PlotModel.PlotArea;
            if (area.Width <= 8 || area.Height <= 8) return;
            var originalPosition = TextPosition;
            var originalFontSize = FontSize;
            var originalHorizontal = TextHorizontalAlignment;
            var originalVertical = TextVerticalAlignment;
            try
            {
                TextHorizontalAlignment = HorizontalAlignment.Center;
                TextVerticalAlignment = VerticalAlignment.Middle;
                double width = 0, height = 0, selectedFontSize = ActualFontSize;
                double x = XAxis.Transform(originalPosition.X);
                double y = YAxis.Transform(originalPosition.Y);
                var occupied = new List<OxyRect>();
                var curves = CurveSegments();
                foreach (var note in PlotModel.Annotations.OfType<PlotBoundaryTextAnnotation>())
                {
                    if (note.XAxis == null || note.YAxis == null || string.IsNullOrEmpty(note.Text)) continue;
                    double baseFont = note.ActualFontSize, w = 0, h = 0, nx = 0, ny = 0, font = baseFont;
                    bool found = false;
                    foreach (double fraction in new[] { 1.0, 0.9, 0.8, 0.7, 0.6, 0.5 })
                    {
                        font = baseFont * fraction;
                        var noteSize = rc.MeasureText(note.Text, note.ActualFont, font, note.ActualFontWeight);
                        w = noteSize.Width + note.Padding.Left + note.Padding.Right;
                        h = noteSize.Height + note.Padding.Top + note.Padding.Bottom;
                        if (w > area.Width - 8 || h > area.Height - 8) continue;
                        var anchor = note.PreferCurveStart && note.CurveStart is DataPoint start ? start : note.TextPosition;
                        double originalX = note.XAxis.Transform(anchor.X), originalY = note.YAxis.Transform(anchor.Y);
                        nx = Math.Max(area.Left + 4 + w / 2, Math.Min(area.Right - 4 - w / 2, originalX));
                        ny = Math.Max(area.Top + 4 + h / 2, Math.Min(area.Bottom - 4 - h / 2, originalY));
                        var yCandidates = new List<double> { ny, area.Top + 4 + h / 2, area.Bottom - 4 - h / 2 };
                        double yStep = note.PreferCurveStart ? 2 : Math.Max(3, h / 3);
                        for (double d = yStep; d <= area.Height; d += yStep)
                        { yCandidates.Add(ny - d); yCandidates.Add(ny + d); }
                        var xCandidates = new List<double> { nx, area.Left + 4 + w / 2, area.Right - 4 - w / 2 };
                        for (double d = Math.Max(8, w / 4); d <= area.Width; d += Math.Max(8, w / 4))
                        { xCandidates.Add(nx - d); xCandidates.Add(nx + d); }
                        double preferredX = note.PreferCurveStart ? nx : originalX;
                        // Try a slightly smaller label before moving far from the curve start.
                        double nearest = note.PreferCurveStart && fraction > 0.8 ? 2 * h : double.PositiveInfinity;
                        double gap = note.PreferCurveStart ? 2 : 3;
                        var sortedY = yCandidates.OrderBy(v => Math.Abs(v - originalY)).ToArray();
                        foreach (double candidateX in xCandidates.OrderBy(v => Math.Abs(v - preferredX)))
                        {
                            if (candidateX - w / 2 < area.Left + 4 || candidateX + w / 2 > area.Right - 4) continue;
                            double xDistance = Math.Abs(candidateX - preferredX);
                            if (xDistance >= nearest) break;
                            foreach (double candidateY in sortedY)
                            {
                                if (candidateY - h / 2 < area.Top + 4 || candidateY + h / 2 > area.Bottom - 4) continue;
                                double distance = xDistance + Math.Abs(candidateY - originalY);
                                if (distance >= nearest) break;
                                var bounds = new OxyRect(candidateX - w / 2 - gap, candidateY - h / 2 - gap, w + 2 * gap, h + 2 * gap);
                                if (occupied.Any(other => bounds.Right > other.Left && bounds.Left < other.Right &&
                                    bounds.Bottom > other.Top && bounds.Top < other.Bottom)) continue;
                                if (curves.Any(line => Intersects(bounds, line))) continue;
                                nx = candidateX; ny = candidateY; nearest = distance; found = true; break;
                            }
                            if (found && !note.PreferCurveStart) break;
                        }
                        if (found) break;
                    }
                    occupied.Add(new OxyRect(nx - w / 2, ny - h / 2, w, h));
                    if (ReferenceEquals(note, this)) { x = nx; y = ny; width = w; height = h; selectedFontSize = font; break; }
                }
                LastRenderedBounds = new OxyRect(x - width / 2, y - height / 2, width, height);
                FontSize = selectedFontSize;
                TextPosition = new DataPoint(XAxis.InverseTransform(x), YAxis.InverseTransform(y));
                base.Render(rc);
            }
            finally
            {
                TextPosition = originalPosition;
                FontSize = originalFontSize;
                TextHorizontalAlignment = originalHorizontal;
                TextVerticalAlignment = originalVertical;
            }
        }
    }
}
