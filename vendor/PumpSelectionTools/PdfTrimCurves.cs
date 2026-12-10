using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PumpSelectionTools
{
    public sealed record CurveFlowLimit(double Flow, string Label)
    {
        public const string Catalog = "MCSF";
        public const string MsdWater = "MCSF (water)";
        public const string AhlstarWater = "Min. flow (water)";
    }

    public sealed record PdfTrimCurves(string SourceFile, int Page, string CurveNumber, int Rpm, PdfImpeller[] Impellers)
    {
        public const string AffinityEstimatedNpshr = "affinity-estimated";
        public const string LoTrimEstimatedNpshr = "lo-trim-estimated";
        public int Stages { get; init; } = 1;
        public int? ReferenceStages { get; init; }
        public double StageMultiplier => ReferenceStages is int basis ? (double)Stages / basis : 1;
        public bool MaximumImpellerOnly { get; init; }
        public bool EstimateTrimPerformance { get; init; }
        public double MaxTrimHeadDropPercent { get; init; }
        public bool AllowViscosityCorrection { get; init; }
        public string SharedHydraulicApiType { get; init; }
        public double? MinimumFlowM3h { get; init; }
        internal string WaterMinimumLabel { get; init; }
        public bool UsesPlottedEfficiency { get; init; }
        public bool VerificationOnly { get; init; }
        public string SourceCurveNumber { get; init; }
        public double[][] SharedNpshr { get; init; } = Array.Empty<double[]>();
        public PdfEfficiencyContour[] EfficiencyContours { get; init; } = Array.Empty<PdfEfficiencyContour>();
        public double[][] UnresolvedHeadDiameters { get; init; } = Array.Empty<double[]>();
        public double[][] UnresolvedNpshrDiameters { get; init; } = Array.Empty<double[]>();

        private static readonly Lazy<PdfTrimCurves> k50551 = new(() => Load("K50551-PDF21"));
        private static readonly Lazy<PdfTrimCurves> bb3_418 = new(() => Load("BB3_418-PDF") with
            { AllowViscosityCorrection = true, WaterMinimumLabel = CurveFlowLimit.MsdWater });

        private static PdfTrimCurves Load(string resource)
        {
            using var data = typeof(PdfTrimCurves).Assembly.GetManifestResourceStream("PumpSelectionTools.Hydcalc." + resource + ".json")
                ?? throw new FileNotFoundException("Missing PDF curve data: " + resource);
            return JsonSerializer.Deserialize<PdfTrimCurves>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("Invalid PDF curve data: " + resource);
        }

        public static PdfTrimCurves For(string curveNumber) => curveNumber switch
        {
            "K50551" => k50551.Value,
            "BB3_418" => bb3_418.Value,
            _ => null
        };

        public double MinDiameter => Impellers.Min(impeller => impeller.DiameterMm);
        public double MaxDiameter => Impellers.Max(impeller => impeller.DiameterMm);

        private static PdfImpeller[] Bracket(IEnumerable<PdfImpeller> traces, double diameter, double[][] unresolved = null)
        {
            var exact = traces.FirstOrDefault(candidate => Math.Abs(candidate.DiameterMm - diameter) < 1e-8);
            if (exact != null) return new[] { exact };
            var lower = traces.Where(candidate => candidate.DiameterMm <= diameter).MaxBy(candidate => candidate.DiameterMm);
            var upper = traces.Where(candidate => candidate.DiameterMm >= diameter).MinBy(candidate => candidate.DiameterMm);
            return lower == null || upper == null || CrossesUnresolved(lower.DiameterMm, upper.DiameterMm, unresolved)
                ? Array.Empty<PdfImpeller>() : new[] { lower, upper };
        }

        private static bool CrossesUnresolved(double lower, double upper, double[][] unresolved) =>
            unresolved?.Any(range => range[0] < upper && range[^1] > lower) == true;

        private PdfImpeller[] NpshrSources(double diameter) =>
            Bracket(Impellers.Where(candidate => candidate.Npshr.Length > 0), diameter, UnresolvedNpshrDiameters);

        private PdfImpeller[] HeadSources(double diameter) => Bracket(Impellers, diameter, UnresolvedHeadDiameters);

        public CurveFlowLimit FlowLimitAt(int rpm, double diameter)
        {
            if (MinimumFlowM3h is >= 0 and double stored && double.IsFinite(stored))
                return new(stored, CurveFlowLimit.Catalog);
            if (WaterMinimumLabel == null || rpm != Rpm || !double.IsFinite(diameter) ||
                diameter < MinDiameter - 1e-8 || diameter > MaxDiameter + 1e-8) return null;

            static bool Usable(double[][] trace) => trace.Length >= 2 &&
                trace[0] is [> 0 and var q, > 0 and var n, ..] && double.IsFinite(q) && double.IsFinite(n) &&
                trace[^1][0] > q;
            if (SharedNpshr.Length > 0)
                return Usable(SharedNpshr) ? new(SharedNpshr[0][0], WaterMinimumLabel) : null;
            var pair = NpshrSources(diameter);
            if (pair.Length == 0 || pair.Any(t => t.NpshrAffinitySourceDiameterMm.HasValue || !Usable(t.Npshr))) return null;
            // Interpolated trims need support from both published NPSHr traces.
            double start = pair.Max(t => t.Npshr[0][0]);
            return start <= pair.Min(t => t.Npshr[^1][0]) ? new(start, WaterMinimumLabel) : null;
        }

        public bool IsPublishedDiameter(double diameter) =>
            Impellers.Any(impeller => Math.Abs(impeller.DiameterMm - diameter) < 1e-8);

        public double? CompanionDiameter(double diameter)
        {
            var pair = Bracket(Impellers, diameter);
            if (pair.Length == 1) return pair[0].CompanionDiameterMm;
            if (pair.Length != 2) return null;
            return pair[0].CompanionDiameterMm + (pair[1].CompanionDiameterMm - pair[0].CompanionDiameterMm) *
                ((diameter - pair[0].DiameterMm) / (pair[1].DiameterMm - pair[0].DiameterMm));
        }

        public bool HasTrimEstimate(double diameter) => EstimateTrimPerformance && diameter < MaxDiameter - 1e-8;

        public double? TrimHeadAllowancePercent(double diameter)
        {
            if (MaxTrimHeadDropPercent <= 0 || !HasTrimEstimate(diameter)) return null;
            double max = MaxDiameter, min = MinDiameter;
            // Apply the allowance in proportion to trim depth; the measured full diameter stays at 0%.
            return max > min ? MaxTrimHeadDropPercent * Math.Clamp((max - diameter) / (max - min), 0, 1) : null;
        }

        private double HeadFactor(double diameter) => 1 - (TrimHeadAllowancePercent(diameter) ?? 0) / 100;

        public bool SupportsViscosity(string family) => AllowViscosityCorrection || family is "A" or "APP";

        internal double? ViscousDiameterAtDuty(HydcalcCurve curve, int rpm, double flow, double head, double viscosity)
        {
            var diameters = Impellers.Select(trace => trace.DiameterMm).Distinct().Order().ToArray();
            double? previous = null;
            for (int i = 0; i < diameters.Length; i++)
            {
                var current = Sample(curve, rpm, diameters[i], flow, viscosity).Head;
                if (current is double measured && Math.Abs(measured - head) <= .005) return diameters[i];
                if (previous is double lower && current is double upper && lower < head && head < upper)
                {
                    double lo = diameters[i - 1], hi = diameters[i];
                    for (int step = 0; step < 30; step++)
                    {
                        double mid = (lo + hi) / 2;
                        if (Sample(curve, rpm, mid, flow, viscosity).Head is not double estimate) break;
                        if (Math.Abs(estimate - head) < 1e-6) return mid;
                        if (estimate < head) lo = mid; else hi = mid;
                    }
                }
                previous = current;
            }
            return null;
        }

        public double? DiameterAtDuty(int rpm, double flow, double head)
        {
            double speed = (double)rpm / Rpm;
            if (MaximumImpellerOnly || EstimateTrimPerformance)
            {
                var maximum = Impellers.MaxBy(impeller => impeller.DiameterMm);
                var available = AtFlow(maximum.Head, flow / speed) * speed * speed * StageMultiplier;
                // Match a printed head rounded to the application's 0.01 m input resolution.
                if (available is double value && Math.Abs(value - head) <= .005 + 1e-9) return maximum.DiameterMm;
                if (MaximumImpellerOnly) return null;
            }
            var traces = Impellers.OrderBy(impeller => impeller.DiameterMm).ToArray();
            double? previous = null, previousRawHead = null;
            for (int i = 0; i < traces.Length; i++)
            {
                double upperDiameter = traces[i].DiameterMm;
                var rawHead = AtFlow(traces[i].Head, flow / speed) * speed * speed * StageMultiplier;
                var current = rawHead * HeadFactor(upperDiameter);
                if (current is double exact && Math.Abs(exact - head) <= (VerificationOnly ? .005 : 1e-8)) return upperDiameter;
                if (previous is double low && current is double high && low < head && head < high)
                {
                    double lowerDiameter = traces[i - 1].DiameterMm, span = upperDiameter - lowerDiameter;
                    if (CrossesUnresolved(lowerDiameter, upperDiameter, UnresolvedHeadDiameters)) return null;
                    if (MaxTrimHeadDropPercent <= 0) return lowerDiameter + span * (head - low) / (high - low);

                    // Solve using the same raw-trace interpolation and diameter-dependent factor as Sample.
                    double a = 0, b = 1;
                    for (int step = 0; step < 44; step++)
                    {
                        double t = (a + b) / 2;
                        double estimate = (previousRawHead.Value + (rawHead.Value - previousRawHead.Value) * t) *
                            HeadFactor(lowerDiameter + span * t);
                        if (estimate < head) a = t;
                        else b = t;
                    }
                    return lowerDiameter + span * (a + b) / 2;
                }
                previous = current;
                previousRawHead = rawHead;
            }
            return null;
        }

        public PdfTrimSample Sample(HydcalcCurve original, int rpm, double diameter, double flow, double viscosityCst = 1) =>
            Sampler(original, rpm, diameter, viscosityCst, out _)(flow);

        public PdfTrimSample[] Samples(HydcalcCurve original, int rpm, double diameter, double ratedFlow, double viscosityCst = 1)
        {
            var sampler = Sampler(original, rpm, diameter, viscosityCst, out var correction);
            double factor = correction?.Factors.Flow ?? 1;
            var flows = WaterFlows(original, rpm, diameter, HeadSources(diameter), NpshrSources(diameter));
            var corrected = factor == 1 ? flows : flows.Select(flow => flow * factor).Concat(flows);
            return corrected.Append(ratedFlow).Distinct().Order().Select(sampler).ToArray();
        }

        internal readonly record struct ViscousCorrection(HydcalcViscosity Factors, double? Npsh);

        internal Func<double, PdfTrimSample> Sampler(HydcalcCurve original, int rpm, double diameter,
            double viscosityCst, out ViscousCorrection? correction)
        {
            var hydraulics = HeadSources(diameter);
            var npsh = NpshrSources(diameter);
            PdfTrimSample Water(double flow) => Sample(original, rpm, flow, hydraulics, npsh, diameter);
            correction = null;
            if (viscosityCst <= 1) return Water;
            if (!SupportsViscosity(original.Family)) return flow => new PdfTrimSample(flow, null, null, null, null, null);
            // Determine the water BEP from the digitized trim itself, not the maximum-diameter catalog proxy.
            var bep = WaterFlows(original, rpm, diameter, hydraulics, npsh).Distinct()
                .Select(Water).Where(point => point.Head > 0 && point.Efficiency is > 0 and <= 100)
                .DefaultIfEmpty().MaxBy(point => point.Efficiency);
            if (bep.Head is not double head ||
                !HydcalcViscosity.TryCreate(viscosityCst, bep.Flow, ReferenceStages.HasValue ? head / Stages : head, rpm,
                    out var factors))
                return flow => new PdfTrimSample(flow, null, null, null, null, null);
            double? cn = factors.Flow == 1 ? 1 : bep.Npshr is > 0 and var waterNpsh
                ? factors.Npsh(waterNpsh, rpm) : null;
            if (cn is double multiplier && (!double.IsFinite(multiplier) || multiplier < 1)) cn = null;
            correction = new(factors, cn);
            return flow =>
            {
                var water = Water(flow / factors.Flow);
                var inlet = factors.Flow == 1 ? water : Water(flow);
                var ch = factors.Head(flow);
                return new PdfTrimSample(flow, water.Head * ch,
                    water.WaterPower * factors.Flow * ch / factors.Efficiency,
                    water.Efficiency * factors.Efficiency, inlet.Npshr * cn, inlet.NpshrSource);
            };
        }

        private IEnumerable<double> WaterFlows(HydcalcCurve original, int rpm, double diameter, PdfImpeller[] hydraulics, PdfImpeller[] npsh)
        {
            double speed = (double)rpm / Rpm;
            var flows = hydraulics.SelectMany(trace => trace.Head.Concat(trace.Power)).Concat(npsh.SelectMany(trace => trace.Npshr))
                .Concat(SharedNpshr)
                .Select(row => row[0] * speed);
            if (UsesPlottedEfficiency)
                flows = flows.Concat(Impellers.SelectMany(trace => trace.Power.Concat(trace.Efficiency))
                    .Select(row => row[0] * speed));
            if (EfficiencyContours.Length > 0)
            {
                // Include the interior of the hydraulic traces; sparse source vertices alone can miss contour crossings.
                var start = hydraulics.Select(trace => trace.Head[0][0]).DefaultIfEmpty().Max();
                var end = hydraulics.Select(trace => trace.Head[^1][0]).DefaultIfEmpty().Min();
                if (end > start)
                    flows = flows.Concat(Enumerable.Range(0, 81).Select(i => (start + (end - start) * i / 80) * speed));
            }
            if (HasTrimEstimate(diameter))
            {
                var full = Impellers.MaxBy(impeller => impeller.DiameterMm);
                var ratio = diameter / full.DiameterMm;
                flows = flows.Concat(full.Head.Concat(full.Efficiency).Concat(full.Power).Concat(full.Npshr)
                    .Select(row => row[0] * speed * ratio)).Concat(full.Npshr.Select(row => row[0] * speed));
            }
            if (npsh.Any(trace => trace.DiameterMm == original.MaxDiameterMm))
                flows = flows.Concat(original.Points.Select(point => point.FlowM3h * rpm / original.Rpm.Value));
            return flows;
        }

        private PdfTrimSample Sample(HydcalcCurve original, int rpm, double flow,
            PdfImpeller[] hydraulics, PdfImpeller[] npsh, double diameter)
        {
            double speed = (double)rpm / Rpm, speedSquared = speed * speed;
            double referenceFlow = flow / speed;
            double? Interpolate(PdfImpeller[] traces, Func<PdfImpeller, double?> value)
            {
                if (traces.Length == 0) return null;
                var lower = value(traces[0]);
                if (traces.Length == 1) return lower;
                return lower + (value(traces[1]) - lower) *
                    ((diameter - traces[0].DiameterMm) / (traces[1].DiameterMm - traces[0].DiameterMm));
            }
            var head = Interpolate(hydraulics, trace => AtFlow(trace.Head, referenceFlow)) * speedSquared * StageMultiplier;
            if (HasTrimEstimate(diameter))
                return EstimateLoTrim(diameter, flow, head * HeadFactor(diameter), referenceFlow, speed);
            var powerSources = UsesPlottedEfficiency ? Bracket(Impellers.Where(trace => trace.Power.Length > 0), diameter) : hydraulics;
            var power = Interpolate(powerSources, trace => AtFlow(trace.Power, referenceFlow)) * speedSquared * speed * StageMultiplier;
            var efficiency = UsesPlottedEfficiency
                ? Interpolate(Bracket(Impellers.Where(trace => trace.Efficiency.Length > 0), diameter),
                    trace => AtFlow(trace.Efficiency, referenceFlow))
                : power is > 0 && head is > 0 && flow > 0 ? 100 * 9.81 * flow * head / (3600 * power) : null;
            if (EfficiencyContours.Length > 0)
            {
                efficiency = head is > 0 ? ContourEfficiency(referenceFlow, head.Value / (speedSquared * StageMultiplier)) : null;
                power = efficiency is > 0 ? 100 * 9.81 * flow * head / (3600 * efficiency) : null;
            }
            // A sheet-level NPSHr trace is not assigned to a particular trim.
            if (SharedNpshr.Length > 0)
            {
                var shared = AtFlow(SharedNpshr, referenceFlow) * speedSquared;
                return new PdfTrimSample(flow, head, power, efficiency, shared, shared == null ? null : "pdf-shared");
            }
            bool usedReference = false;
            var npshr = Interpolate(npsh, trace =>
            {
                if (AtFlow(trace.Npshr, referenceFlow) is double value) return value;
                if (trace.DiameterMm != original.MaxDiameterMm || original.Rpm is not > 0) return null;
                double inputSpeed = Rpm / original.Rpm.Value;
                if (!HydcalcMath.TryInterpolate(original.Points, referenceFlow / inputSpeed, p => p.Npshr, out value) ||
                    value <= 0) return null;
                usedReference = true;
                return value * inputSpeed * inputSpeed;
            });
            string source = npshr == null ? null :
                npsh.Any(trace => trace.NpshrAffinitySourceDiameterMm.HasValue) ? AffinityEstimatedNpshr :
                npsh.Length == 1 ? (usedReference ? "supplied-reference" : "pdf") :
                (usedReference ? "interpolated-with-reference" : "interpolated");
            return new PdfTrimSample(flow, head, power, efficiency, npshr * speedSquared, source);
        }

        private double? ContourEfficiency(double flow, double head)
        {
            // Slice the polylines in either direction. A U shape can cross the slice more than once.
            // Only interpolate between actual crossings, never across an open end or outside the traced region.
            double? Slice(int axis, double at, double value)
            {
                double lo = double.NegativeInfinity, hi = double.PositiveInfinity, lowEta = 0, highEta = 0;
                void Crossing(double position, double eta)
                {
                    if (position <= value && position >= lo)
                    {
                        lowEta = position == lo ? Math.Min(lowEta, eta) : eta;
                        lo = position;
                    }
                    if (position >= value && position <= hi)
                    {
                        highEta = position == hi ? Math.Min(highEta, eta) : eta;
                        hi = position;
                    }
                }
                var other = 1 - axis;
                foreach (var contour in EfficiencyContours)
                {
                    for (int i = 1; i < contour.Points.Length; i++)
                    {
                        var a = contour.Points[i - 1];
                        var b = contour.Points[i];
                        if (at < Math.Min(a[axis], b[axis]) || at > Math.Max(a[axis], b[axis])) continue;
                        if (a[axis] == b[axis])
                        {
                            Crossing(a[other], contour.Percent);
                            Crossing(b[other], contour.Percent);
                            if (value >= Math.Min(a[other], b[other]) && value <= Math.Max(a[other], b[other]))
                                Crossing(value, contour.Percent);
                        }
                        else
                        {
                            double t = (at - a[axis]) / (b[axis] - a[axis]);
                            Crossing(a[other] + (b[other] - a[other]) * t, contour.Percent);
                        }
                    }
                }
                if (lo == value) return lowEta;
                if (hi == value) return highEta;
                if (!double.IsFinite(lo) || !double.IsFinite(hi)) return null;
                return lowEta + (highEta - lowEta) * (value - lo) / (hi - lo);
            }
            return Slice(0, flow, head) ?? Slice(1, head, flow);
        }

        private PdfTrimSample EstimateLoTrim(double diameter, double flow, double? head, double referenceFlow, double speed)
        {
            var full = Impellers.MaxBy(impeller => impeller.DiameterMm);
            var equivalentFlow = referenceFlow * full.DiameterMm / diameter;
            double? efficiency = null, power = null, npshr = null;
            if (head is > 0)
            {
                // Head is already interpolated between measured diameters. Use the full-impeller
                // efficiency at the similarity flow, reconciled against measured power at that point.
                if (MaxTrimHeadDropPercent > 0)
                {
                    // No trim-specific power test is published. Use the larger of the two in-range
                    // full-impeller readings as a preliminary sizing estimate, without a trim power credit.
                    if (AtFlow(full.Head, equivalentFlow) is > 0 &&
                        AtFlow(full.Power, referenceFlow) is > 0 and var atDutyPower &&
                        AtFlow(full.Power, equivalentFlow) is > 0 and var atEquivalentPower)
                    {
                        power = Math.Max(atDutyPower, atEquivalentPower) * speed * speed * speed * StageMultiplier;
                        efficiency = 100 * 9.81 * flow * head.Value / (3600 * power.Value);
                    }
                }
                else if (AtFlow(full.Head, equivalentFlow) is > 0 and var fullHead &&
                    AtFlow(full.Power, equivalentFlow) is > 0 and var fullPower &&
                    AtFlow(full.Efficiency, equivalentFlow) is > 0 and <= 100 and var plotted)
                {
                    var implied = 100 * 9.81 * equivalentFlow * fullHead / (3600 * fullPower);
                    if (implied > 0 && Math.Abs(plotted - implied) <= 6)
                    {
                        efficiency = Math.Min(plotted, implied);
                        power = 100 * 9.81 * flow * head.Value / (3600 * efficiency.Value);
                    }
                }
                // Do not credit a lower NPSHr for a smaller trim or extend the measured trace.
                if (AtFlow(full.Npshr, referenceFlow) is > 0 and var atDuty &&
                    AtFlow(full.Npshr, equivalentFlow) is > 0 and var atEquivalent)
                    npshr = Math.Max(atDuty, atEquivalent) * speed * speed;
            }
            return new PdfTrimSample(flow, head, power, efficiency, npshr, npshr.HasValue ? LoTrimEstimatedNpshr : null);
        }

        // Interpolate digitized traces without extending their domain.
        public static double? AtFlow(double[][] points, double flow)
        {
            if (points.Length == 0 || flow < points[0][0] - 1e-9 || flow > points[^1][0] + 1e-9) return null;
            flow = Math.Clamp(flow, points[0][0], points[^1][0]);
            int lo = 0, hi = points.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (flow < points[mid][0]) hi = mid;
                else lo = mid;
            }
            var a = points[lo];
            var b = points[hi];
            return hi == lo ? a[1] : a[1] + (b[1] - a[1]) * (flow - a[0]) / (b[0] - a[0]);
        }
    }

    public sealed record PdfImpeller(double DiameterMm, double[][] Head, double[][] Power, double[][] Npshr)
    {
        public double? CompanionDiameterMm { get; init; }
        public double[][] Efficiency { get; init; } = Array.Empty<double[]>();
        public double? NpshrAffinitySourceDiameterMm { get; init; }
    }
    public sealed record PdfEfficiencyContour(string Label, double Percent, double[][] Points);
    public readonly record struct PdfTrimSample(double Flow, double? Head, double? WaterPower,
        double? Efficiency, double? Npshr, string NpshrSource);
}
