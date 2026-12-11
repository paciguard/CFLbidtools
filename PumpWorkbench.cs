using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using PumpSelectionTools;
using ZTools.Offline;

public sealed record PumpRequest(double Flow, double Head, double Density = 1000, int Hz = 50,
    int? Rpm = null, int? Poles = null, double? Npsha = null, double? Temperature = null,
    string? Family = null, string? ApiType = null, double? ViscosityCp = null, string? XSubtype = null,
    int? Stages = null, string? Clearance = null, string? FirstStageSuction = null, string? Size = null,
    double? SecondaryFlow = null)
{
    internal bool RequiresDoubleSuctionFirstStage() => FirstStageSuction?.Trim().ToUpperInvariant() switch
    {
        null or "" or "SINGLE" => false,
        "DOUBLE" => true,
        _ => throw new ArgumentException("首级吸入型式必须为单吸或双吸。")
    };

    internal HydcalcClearance? RequestedClearance()
    {
        if (Stages is <= 0) throw new ArgumentException("级数必须为正整数。");
        if (string.IsNullOrWhiteSpace(Clearance) || string.Equals(Clearance.Trim(), "All", StringComparison.OrdinalIgnoreCase))
            return null;
        var value = HydcalcClearances.Read(Clearance) ??
            throw new ArgumentException("间隙类型必须为 Standard、API 或 Hot。");
        if (value == HydcalcClearance.Hot && !PumpWorkbench.HasHotClearance)
            throw new ArgumentException("目录中没有 Hot（热态）间隙曲线，不能按热态条件选型。");
        return value;
    }

    internal double KinematicViscosity()
    {
        if (ViscosityCp is not double value) return 1;
        if (!double.IsFinite(Density) || Density <= 0)
            throw new ArgumentException("Density must be greater than zero to convert viscosity.");
        double cst = value * (1000 / Density);
        if (!double.IsFinite(cst) || cst <= 0)
            throw new ArgumentException("Viscosity must be a positive number in cP.");
        if (cst > 3000)
            throw new ArgumentException("Viscosity exceeds 3,000 cSt after conversion using density. Request manufacturer data.");
        return cst;
    }
}
public sealed record PumpRatingOverride(double? Efficiency = null, double? Npshr = null);
public sealed record CurveRequest(PumpRequest Duty, int Index, int Width = 960,
    double PreferredMin = HydcalcSizing.PreferredMinRatio, double PreferredMax = HydcalcSizing.PreferredMaxRatio,
    PumpRatingOverride? RatingOverride = null, string? Units = null, bool ShowPreferredRegion = true);
public sealed record CurvePdfRequest(PumpRequest Duty, int Index, PumpProjectDetails? Details,
    PumpRatingOverride? RatingOverride = null, string? Language = null, bool Clean = false, string? Units = null,
    bool ShowPreferredRegion = true);
public sealed record PumpTrimSample(double FlowM3h, double? HeadM, double? ShaftPowerKw, double? EfficiencyPercent,
    double? NpshrM, string? NpshrSource);
public sealed record PumpTrimPoint(double Diameter, double? Head, double? Efficiency, double? Npshr, string? NpshrSource,
    bool NpshrInterpolated, PumpTrimSample[] Samples);
public sealed record PumpTrimPreview(string Series, string Size, string Curve, int Rpm, int SourceRpm,
    string SourceFile, int SourcePage, double Flow, double RequestedHead, PumpTrimPoint[] Points, string[] Plots);
public sealed record PumpSearchReview(PumpHit[] Results, HydcalcFlowReview? Rejection);
public sealed record PumpHit(int Index, string Family, string Size, string ApiType, string Suction,
    string FlowType, string Group, string Curve, int Stages, int Rpm, double MinDiameter, double Diameter,
    double MaxDiameter, double Head, double Efficiency, double Npshr, double Power, double? MotorKw,
    string Orientation, string OriginalCurve, string Series, string? XSubtype = null,
    int? SourceRpm = null, bool InterpolatedTrim = false, string? NpshrSource = null, int? SourcePage = null,
    StageRange? StageLimits = null, string? Clearance = null, PumpRatingOverride? RatingOverride = null,
    string? SharedHydraulicApiType = null, string? FirstStageCurve = null, string? LaterStageCurve = null,
    double? FirstStageDiameterMm = null, HydcalcFlowReview? FlowReview = null, double? TrimHeadAllowancePercent = null,
    int? ReferenceSpeedFromRpm = null, bool VerificationOnly = false, string? ChartModels = null,
    int? ChartPage = null, double? CompanionDiameter = null)
{
    public string ModelSeries => XSubtype ?? Series;
    public bool TrimPerformanceEstimated => NpshrSource == PdfTrimCurves.LoTrimEstimatedNpshr;
    public string? ImpellerArrangement => ApiType == "BB5" && Family == "GSG" ? "In-line only" : null;
}

internal sealed record CurveLibraryEntry(string Id, string Family, string Series, bool AvailableForSelection,
    string Size, string Name, string CurveNumber, string OriginalCurveNumber, double? Rpm,
    double? MinDiameterMm, double? MaxDiameterMm, int Points, IReadOnlyList<string> Issues,
    AhlstarSourceRecord? Source = null, string? SourceFile = null, double[]? TracedDiametersMm = null,
    string? Clearance = null, int? SourcePage = null);

public sealed class PumpWorkbench
{
    private static readonly string[] XSubtypes = ["XA", "XE", "XF", "XZX", "XGP"];
    internal static bool HasHotClearance => HydcalcCatalog.Bundled.Curves.Any(curve =>
        curve.AvailableForSelection && curve.Clearance == HydcalcClearance.Hot);

    private static readonly Dictionary<int, double[]> MotorRatings50Hz = new()
    {
        [3000] = [.75, 1.1, 1.5, 2.2, 3, 4, 5.5, 7.5, 11, 15, 18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185, 200, 220, 250, 280, 315, 355, 375],
        [1500] = [.55, .75, 1.1, 1.5, 2.2, 3, 4, 5.5, 7.5, 11, 15, 18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185, 200, 220, 250, 280, 315, 355, 375],
        [1000] = [.37, .55, .75, 1.1, 1.5, 2.2, 3, 4, 5.5, 7.5, 11, 15, 18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185, 200, 220, 250, 280, 315],
        [750] = [.75, 1.1, 1.5, 2.2, 3, 4, 5.5, 7.5, 11, 15, 18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185, 200, 220, 250],
        [600] = [15, 18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185, 200],
        [500] = [18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160, 185],
        [429] = [18.5, 22, 30, 37, 45, 55, 75, 90, 110, 132, 160],
        [375] = [22, 30, 37, 45, 55, 75, 90, 110, 132]
    };

    public PumpWorkbench()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            PumpTableCache.Load();
            PumpCurveDataCache.Load();
            foreach (var size in PumpTableCache.Rows.Where(row => row.PumpType == "Z").Select(row => row.PumpSize).Distinct())
                HydcalcZSelection.MatchCurve(size);
        }
        finally { CultureInfo.CurrentCulture = culture; }
    }

    public object Options()
    {
        var catalog = HydcalcCatalog.Bundled;
        var sourceFamilies = catalog.Properties.Select(p => p.Field(0)).Append("Z").Distinct()
            .Where(family => SeriesEnabled(family, catalog.GetSeries(family))).ToArray();
        var verifiedPages = AhlstarCatalog.VerifiedTraces.Select(curve => curve.Page).ToHashSet();
        var ahlstar = AhlstarCatalog.Bundled.Records.Where(curve => verifiedPages.Contains(curve.Page));
        var bb2 = Bb2Catalog.Records.Where(curve => curve.AvailableForSelection);
        var sizes = catalog.Curves.Where(curve => curve.AvailableForSelection && !curve.IsFirstStageOnly &&
                SeriesEnabled(curve.Family, curve.Series))
            .Select(curve => (curve.Series, curve.Size))
            .Concat(PumpTableCache.Rows.Where(row => row.PumpType == "Z").Select(row => (Series: "X", Size: row.PumpSize)))
            .Concat(ahlstar.Select(curve => (Series: curve.Family, curve.Size)))
            .Concat(bb2.Select(curve => (Series: curve.Series, curve.Size)))
            .Concat(MsdCatalog.Records.Where(sheet => sheet.Available).Select(sheet => (Series: "XDA", sheet.Size)))
            .Concat(SmCatalog.Bundled.Records.Where(curve => curve.AvailableForSelection)
                .Select(curve => (Series: SmCatalog.Series, curve.Size)))
            .Concat(ZoCatalog.Records.Where(curve => curve.AvailableForSelection)
                .SelectMany(curve => ZoCatalog.Families.Select(series => (Series: series, curve.Size))))
            .Concat(RegisteredMultistageCatalog.Records.Where(curve => curve.AvailableForSelection)
                .SelectMany(curve => curve.ApplicableSeries.Select(series => (Series: series, curve.Size))))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Size))
            .GroupBy(entry => entry.Series, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.Size)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(size => size, StringComparer.OrdinalIgnoreCase).ToArray());
        var families = sizes.Keys.Order().ToArray();
        var apiTypes = sourceFamilies.Concat(bb2.Select(curve => curve.Family).Distinct()).Append(SmCatalog.Family)
            .Select(PumpFamilyPolicy.GetApiTypeLabel)
            .SelectMany(type => type.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .Where(type => type.Length > 0).Distinct().Order().ToList();
        apiTypes.RemoveAll(type => type is "ISO" or "ANSY" or "\u6d41\u7a0b\u6cf5");
        if (sourceFamilies.Contains("CZ")) apiTypes.Add(PumpFamilyPolicy.GetApiTypeLabel("CZ"));
        return new { families, sizes, apiTypes, xSubtypes = XSubtypes, hotClearanceAvailable = HasHotClearance };
    }

    public object Catalog(string? family, string? query, int page)
    {
        query = ZoCatalog.ResolveLegacyCurveNumber(query?.Trim());
        bool Contains(string value) => string.IsNullOrWhiteSpace(query) ||
            value.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
        var ahlstar = AhlstarCatalog.Bundled;
        var verified = AhlstarCatalog.VerifiedTraces.ToDictionary(curve => curve.Page);
        var aReference = PdfTrimCurves.For("K50551");
        var aSource = ahlstar.Records.Single(curve => curve.Page == aReference.Page);
        const string waterOnly = "Water selection only; viscosity correction is not validated for this curve.";
        CurveLibraryEntry Imported(AhlstarSourceRecord source)
        {
            verified.TryGetValue(source.Page, out var data);
            var diameters = source.TrimDiametersMm.Length != 0 ? source.TrimDiametersMm : source.PlottedDiametersMm ?? [];
            return new("AHLSTAR-" + source.Page, source.Family, source.Family, data != null, source.Size,
                source.CurveNumber, source.CurveNumber, source.CurveNumber, source.Rpm,
                diameters.Length == 0 ? null : diameters.Min(), diameters.Length == 0 ? null : diameters.Max(),
                data?.Impellers.Sum(impeller => impeller.Head.Length) ?? 0,
                data != null && !data.SupportsViscosity(source.Family) ? [waterOnly] : [],
                source, ahlstar.SourceFile, data?.Impellers.Select(i => i.DiameterMm).ToArray() ?? source.PlottedDiametersMm);
        }
        var all = HydcalcCatalog.Bundled.Curves.Select(curve =>
        {
            var source = PdfTrimCurves.For(curve.CurveNumber);
            if (source is { SourceCurveNumber: not null })
                return new CurveLibraryEntry(curve.Id, curve.Family, curve.Series, curve.AvailableForSelection,
                    curve.Size, curve.Name, curve.CurveNumber, curve.OriginalCurveNumber, source.Rpm,
                    source.MinDiameter, source.MaxDiameter, source.Impellers.Sum(impeller => impeller.Head.Length),
                    NativeCurveNotes(curve).Append($"Source PDF: {source.SourceCurveNumber}; head and power per stage; common NPSHr trace.").ToArray(),
                    SourceFile: source.SourceFile, TracedDiametersMm: source.Impellers.Select(impeller => impeller.DiameterMm).ToArray(),
                    Clearance: HydcalcClearances.Label(curve.Clearance), SourcePage: source.Page);
            return new CurveLibraryEntry(curve.Id, curve.Family,
                curve.AvailableForSelection ? curve.Series : curve.Family,
                curve.AvailableForSelection, curve.Size, curve.Name, curve.CurveNumber, curve.OriginalCurveNumber,
                curve.Rpm, curve.Name == "K50551" ? aReference.MinDiameter : curve.MinDiameterMm,
                curve.MaxDiameterMm, curve.Points.Count, NativeCurveNotes(curve),
                curve.Name == "K50551" ? aSource : null, curve.Name == "K50551" ? ahlstar.SourceFile : null,
                curve.Name == "K50551" ? aReference.Impellers.Select(i => i.DiameterMm).ToArray() : null,
                HydcalcClearances.Label(curve.Clearance));
        })
            .Concat(ahlstar.Records.Where(source => source.Page != aSource.Page).Select(Imported))
            .Concat(MsdCatalog.Records.Select(sheet => new CurveLibraryEntry(sheet.CurveNumber, sheet.Family, "XDA",
                sheet.Available, sheet.Size, sheet.Family + " " + sheet.Size, sheet.CurveNumber, sheet.OriginalNumber,
                sheet.Rpm, sheet.Impellers.Min(i => i.DiameterMm), sheet.Impellers.Max(i => i.DiameterMm),
                sheet.Impellers.Sum(i => i.Head.Length + i.Power.Length + i.Npshr.Length) + sheet.SharedNpshr.Length,
                sheet.Holds.Prepend("原型 " + sheet.Family)
                    .Append($"级数: {string.Join(", ", sheet.Stages)}; {sheet.StageFile}, pp. {string.Join(", ", sheet.StagePages)}.").ToArray(),
                SourceFile: sheet.SourceFile, TracedDiametersMm: sheet.Impellers.Select(i => i.DiameterMm).Order().ToArray(),
                SourcePage: sheet.Page)))
            .Concat(Bb2Catalog.Records.Select(source =>
            {
                var diameters = source.DiametersMm;
                return new CurveLibraryEntry(source.PreviousCurveNumber, source.Family, source.Series, source.AvailableForSelection,
                    source.Size, source.WorkbookLabel, source.CurveNumber, source.OriginalCurveNumber,
                    source.Rpm, diameters.Min(), diameters.Max(),
                    source.Traces.Sum(trace => trace.Segments.Sum(segment => segment.Length)),
                    source.SelectionBlockers.Concat(source.Notes).Concat(source.AvailableForSelection ? [waterOnly] : Array.Empty<string>()).ToArray(),
                    SourceFile: source.SourceFile, TracedDiametersMm: diameters, SourcePage: source.SourcePage);
            }))
            .Concat(SmCatalog.Bundled.Records.Select(source =>
            {
                var diameters = source.Impellers.Select(impeller => impeller.DiameterMm).ToArray();
                return new CurveLibraryEntry(source.CurveNumber, SmCatalog.Family, SmCatalog.Series,
                    source.AvailableForSelection, source.Size, SmCatalog.Family + source.Size, source.CurveNumber,
                    source.OriginalCurveNumber, source.Rpm, diameters.Length == 0 ? null : diameters[0],
                    diameters.Length == 0 ? null : diameters[^1], source.Impellers.Sum(impeller => impeller.Head.Length),
                    source.AvailableForSelection ? ["原型 SM · 扫描图估算", waterOnly] : ["原型 SM · 仅登记，性能曲线待核验"],
                    SourceFile: SmCatalog.Bundled.SourceFile, TracedDiametersMm: diameters, SourcePage: source.SourcePage);
            }))
            .Concat(ZoCatalog.Records.Select(source =>
            {
                var diameters = source.Impellers.Select(impeller => impeller.DiameterMm).Order().ToArray();
                var notes = source.Notes.Prepend($"{source.Frequency} Hz / {source.Poles} poles; XAO (ZAO) / XEO (ZEO).");
                if (source.SelectionHold is string hold) notes = notes.Prepend("Selection held: " + hold);
                if (source.DischargeMm is int discharge && source.SuctionMm is int suction)
                    notes = notes.Append($"Nozzles: discharge DN{discharge}, suction DN{suction}.");
                if (source.MaxSolidMm is double solid)
                    notes = notes.Append(FormattableString.Invariant($"Published maximum solid: {solid:0.##} mm."));
                if (source.Verification is { } comparison)
                {
                    notes = notes.Append(FormattableString.Invariant(
                        $"Paired with {comparison.PairedCurveNumber}; median speed-normalized head difference {comparison.HeadDeviationPercent:0.##}% ({comparison.HeadPoints} points)."));
                    if (comparison.NpshrDeviationPercent is double npshr)
                        notes = notes.Append(FormattableString.Invariant(
                            $"Median normalized NPSHr difference {npshr:0.##}% ({comparison.NpshrPoints} points); selection uses actual NPSHr of the chosen sheet."));
                }
                else if (source.CounterpartCurveNumber != null)
                    notes = notes.Append($"Matching size and pole count: {source.CounterpartCurveNumber}. Not used as a substitute curve.");
                return new CurveLibraryEntry(source.CurveNumber, ZoCatalog.Series, string.Join(" / ", ZoCatalog.Families),
                    source.AvailableForSelection, source.Size, $"XO {source.Size} / {source.Frequency} Hz",
                    source.CurveNumber, source.OriginalNumber, source.Rpm,
                    diameters.Length == 0 ? null : diameters[0], diameters.Length == 0 ? null : diameters[^1],
                    source.Impellers.Sum(impeller => impeller.Head.Length) + source.LabeledTrims.Sum(trim => trim.Head.Length), notes.ToArray(),
                    SourceFile: source.SourceFile, TracedDiametersMm: diameters, Clearance: source.Clearance, SourcePage: source.Page);
            }))
            .Concat(RegisteredMultistageCatalog.Records.Select(source =>
            {
                var diameters = source.DiametersMm;
                var series = string.Join(" / ", source.ApplicableSeries);
                var notes = source.SelectionBlockers.Concat(source.Notes);
                if (source.MaxTrimHeadDropPercent > 0)
                    notes = notes.Where(note => note != RegisteredMultistageCatalog.FullTrimSourceNote)
                        .Append($"User-confirmed stage range: {source.StageLimits[0]}-{source.StageLimits[1]}.")
                        .Append($"Trim head allowance varies with diameter from 0% to {source.MaxTrimHeadDropPercent:0.#}%. Power and NPSHr are preliminary estimates from the maximum impeller.")
                        .Append("Viscous duties use the water BEP head per stage and retain the measured flow limits. Verify estimates with the manufacturer.");
                else if (source.SupportsTrimEstimates)
                    notes = notes.Where(note => note != RegisteredMultistageCatalog.FullTrimSourceNote)
                        .Append("Identical stages at published RPM; reduced-impeller ratings are estimates.")
                        .Append("Mixed-stage use requires a confirmed native MC/MD/GSG first-stage pairing.")
                        .Append("XMR (BB5): in-line only.");
                if (source.AvailableForSelection && source.MaxTrimHeadDropPercent <= 0) notes = notes.Append(waterOnly);
                return new CurveLibraryEntry(source.CurveNumber, source.ApiType == "BB3" ? "SCSK" : series, series,
                    source.AvailableForSelection, source.Size, source.SourceModel, source.CurveNumber, source.OriginalCurveNumber,
                    source.Rpm, diameters.Length == 0 ? null : diameters[0], diameters.Length == 0 ? null : diameters[^1],
                    source.Traces.Sum(trace => trace.Segments.Sum(segment => segment.Length)),
                    notes.ToArray(), SourceFile: source.SourceFile, TracedDiametersMm: diameters);
            })).ToArray();
        var curves = all.Where(curve =>
            (curve.Series.Split(" / ", StringSplitOptions.None).Any(series => MatchesSeries(family, curve.Family, series)) ||
                (!curve.AvailableForSelection && string.Equals(family?.Trim(), HydcalcCatalog.UnavailableSeries, StringComparison.OrdinalIgnoreCase))) &&
            (Contains(curve.CurveNumber) || Contains(curve.OriginalCurveNumber) || Contains(curve.Name) || Contains(curve.Size) ||
                (curve.SourceFile is string filename && Contains(filename)) ||
                (curve.Source?.NominalSize is string nominal && Contains(nominal)))).ToArray();
        return new
        {
            total = curves.Length, page, pageSize = 30,
            families = all.SelectMany(curve => curve.Series.Split(" / ", StringSplitOptions.None)).Distinct().Order(),
            records = curves.Skip((page - 1) * 30).Take(30)
        };
    }

    private static IReadOnlyList<string> NativeCurveNotes(HydcalcCurve curve)
    {
        IEnumerable<string> notes = curve.Issues;
        if (curve.IsFirstStageOnly) notes = notes.Append("First stage only; use the catalog-linked later stages.");
        if (curve.Family == "GSG") notes = notes.Append("GSG (BB5): in-line only.");
        return notes.ToArray();
    }

    public PumpHit[] Search(PumpRequest duty) => SearchWithFlowReview(duty).Results;

    public PumpSearchReview SearchWithFlowReview(PumpRequest duty)
    {
        var matches = Find(duty, out var subtype, out var rejection);
        return new(matches.Select((item, index) => Summarize(item, duty.Density, duty.Hz, index, subtype)).ToArray(), rejection);
    }

    public PumpTrimPreview[] TrimPreview(PumpRequest duty) => BuildTrimPreviews(duty, includePlots: true);

    private static PumpTrimPreview[] BuildTrimPreviews(PumpRequest duty, bool includePlots)
    {
        var clearance = duty.RequestedClearance();
        double viscosity = duty.KinematicViscosity();
        if (string.IsNullOrWhiteSpace(duty.Family) || !double.IsFinite(duty.Flow) || duty.Flow <= 0 ||
            !double.IsFinite(duty.Head) || duty.Head <= 0)
            return [];

        var previews = new List<PumpTrimPreview>();
        foreach (var curve in HydcalcCatalog.Bundled.Curves)
        {
            if (!curve.AvailableForSelection || !MatchesSeries(duty.Family, curve.Family, curve.Series) ||
                !HydcalcDuty.MatchesSize(duty.Size, curve.Size) ||
                !PumpFamilyPolicy.MatchesApiType(curve.Family, duty.ApiType) ||
                !curve.Metadata.TryGetValue("ReferenceDiametersMm", out var diameters) ||
                curve.MaxDiameterMm is not > 0 || curve.Rpm is not > 0 || curve.Issues.Count != 0)
                continue;

            var reference = PdfTrimCurves.For(curve.CurveNumber);
            if (reference == null || (viscosity > 1 && !reference.SupportsViscosity(curve.Family)) ||
                (duty.Stages is int stages && stages != reference.Stages) ||
                (clearance != null && curve.Clearance != clearance)) continue;
            var rpm = duty.Rpm ?? (int)Math.Round(curve.Rpm.Value);
            if (rpm != reference.Rpm && Math.Abs(rpm - curve.Rpm.Value) > 1e-6) continue;
            if (!HydcalcSizing.Speeds.Keys.Any(motor =>
            {
                double synchronous = 120.0 * duty.Hz / motor.Item2;
                return motor.Item1 == duty.Hz && (duty.Poles == null || duty.Poles == motor.Item2) &&
                    rpm >= .90 * synchronous && rpm <= 1.02 * synchronous;
            })) continue;

            var listed = ParseDiameters(diameters);
            var points = reference.Impellers.Where(impeller => listed.Contains(impeller.DiameterMm))
                .Select(impeller => ReadTrimPoint(curve, reference, impeller, rpm, duty.Flow, viscosity)).ToArray();
            if (points.Length != 0)
                previews.Add(new(curve.Series, curve.Size, curve.CurveNumber, rpm, reference.Rpm, reference.SourceFile,
                    reference.Page, duty.Flow, duty.Head, points, includePlots ? TrimPlots(points, duty.Flow) : []));
        }
        return previews.ToArray();
    }

    private static double[] ParseDiameters(string? value) => (value ?? "").Split(';')
        .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var diameter) ? diameter : 0)
        .Where(diameter => double.IsFinite(diameter) && diameter > 0).Distinct().ToArray();

    private static PumpTrimPoint ReadTrimPoint(HydcalcCurve original, PdfTrimCurves reference,
        PdfImpeller impeller, int rpm, double ratedFlow, double viscosity)
    {
        var samples = reference.Samples(original, rpm, impeller.DiameterMm, ratedFlow, viscosity)
            .Select(p => new PumpTrimSample(p.Flow, p.Head, p.WaterPower, p.Efficiency, p.Npshr, p.NpshrSource)).ToArray();
        var duty = samples.First(point => point.FlowM3h == ratedFlow);
        return new(impeller.DiameterMm, duty.HeadM, duty.EfficiencyPercent, duty.NpshrM, duty.NpshrSource,
            impeller.Npshr.Length == 0, samples);
    }

    private static string[] TrimPlots(PumpTrimPoint[] points, double dutyFlow)
    {
        var plotSpecs = new (string Title, string Axis, Func<PumpTrimSample, double?> Value)[]
        {
            ("Head by impeller diameter", "Head (m)", row => row.HeadM),
            ("Efficiency (derived from chart H and power)", "Efficiency (%)", row => row.EfficiencyPercent),
            ("NPSHr (dashed = diameter interpolation)", "NPSHr (m)", row => row.NpshrM)
        };
        OxyColor[] colors = [OxyColors.Black, OxyColor.FromRgb(0, 102, 173), OxyColor.FromRgb(186, 59, 29),
            OxyColor.FromRgb(0, 123, 98), OxyColor.FromRgb(136, 96, 0)];
        double maxFlow = points.Max(point => point.Samples.Max(sample => sample.FlowM3h));
        double flowLimit = Math.Ceiling(maxFlow / 10) * 10;
        var rendered = new string[plotSpecs.Length];
        for (int index = 0; index < plotSpecs.Length; index++)
        {
            var spec = plotSpecs[index];
            var model = new PlotModel { Title = spec.Title, TitleFontSize = 14, PlotMargins = new OxyThickness(69, double.NaN, 19, 36) };
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Bottom, Title = "Flow (m3/h)", Minimum = 0, Maximum = flowLimit,
                MajorGridlineStyle = LineStyle.Dot });
            model.Axes.Add(new LinearAxis { Position = AxisPosition.Left, Title = spec.Axis, Minimum = 0,
                AxisTitleDistance = 12, MaximumPadding = .06, MajorGridlineStyle = LineStyle.Dot });
            if (index == 0)
                model.Legends.Add(new Legend { LegendPosition = LegendPosition.TopCenter, LegendPlacement = LegendPlacement.Outside,
                    LegendOrientation = LegendOrientation.Horizontal, LegendFontSize = 11, LegendItemSpacing = 8 });
            for (int i = 0; i < points.Length; i++)
            {
                var point = points[i];
                var line = new LineSeries { Title = "D" + point.Diameter.ToString("0.##", CultureInfo.InvariantCulture),
                    Color = colors[i % colors.Length], LineStyle = index == 2 && point.NpshrInterpolated ? LineStyle.Dash : LineStyle.Solid,
                    StrokeThickness = 1.8 };
                line.Points.AddRange(point.Samples.Select(sample => spec.Value(sample) is double value
                    ? new DataPoint(sample.FlowM3h, value) : DataPoint.Undefined));
                model.Series.Add(line);
            }
            PlotCurveFit.Apply(model, index == 2 ? dutyFlow : null);
            rendered[index] = ExportPlot(model, 620, index == 0 ? 275 : 205);
        }
        return rendered;
    }

    internal static WorkbenchDownload ExportTrimData(PumpRequest duty)
    {
        var previews = BuildTrimPreviews(duty, includePlots: false);
        if (previews.Length == 0) throw new ArgumentException("当前工况没有可导出的叶轮估算数据。");
        var data = new
        {
            purpose = "Preliminary estimates only. Do not use for final selection or NPSH verification.",
            model = "Head and shaft power digitized from the PDF. Water efficiency from hydraulic power / shaft power. " +
                "NPSHr for intermediate diameters interpolated at equal source flow. Earlier supplied D330 data fills gaps in its PDF trace. " +
                "Speed correction uses Q times n/n0, head and NPSHr times (n/n0)^2, and power times (n/n0)^3.",
            curves = previews.Select(curve => new
            {
                curve.Series, curve.Size, curve.Curve, curve.Rpm, curve.SourceRpm, curve.SourceFile, curve.SourcePage,
                impellers = curve.Points.Select(point => new { diameterMm = point.Diameter, point.NpshrInterpolated, point.Samples })
            })
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true });
        return new("Impeller_Trim_Curves.json", "application/json", new MemoryStream(bytes, writable: false));
    }

    public PumpHit GetSelection(PumpRequest duty, int index, PumpRatingOverride? ratingOverride = null)
    {
        var matches = Find(duty, out var subtype, out _);
        if (index < 0 || index >= matches.Count) throw new ArgumentException("Select a valid pump result.");
        var selection = matches[index];
        return ApplyRating(Summarize(selection, duty.Density, duty.Hz, index, subtype), duty, selection, ratingOverride);
    }

    public object Curves(CurveRequest request)
    {
        var (plots, summary, report) = BuildReport(request);
        var width = Math.Clamp(request.Width, 360, 1200);
        return new
        {
            pump = summary,
            report,
            plots = plots.Select((plot, index) => ExportPlot(plot, width, index == 0 ? 415 : 205)).ToArray(),
            printPlots = plots.Select(ExportPrintPlot).ToArray()
        };
    }

    internal static WorkbenchDownload ExportPdfBatch(CurvePdfRequest[] requests, CancellationToken cancellation = default)
    {
        if (requests is not { Length: >= 1 and <= 30 } || requests.Any(request => request?.Duty == null))
            throw new ArgumentException("批量导出须包含 1 至 30 项有效选型。");
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var exportedAt = DateTime.Now;
            foreach (var request in requests)
            {
                cancellation.ThrowIfCancellationRequested();
                using var document = CreateCurvePdf(request, exportedAt, used);
                using var entry = zip.CreateEntry("Curve/" + document.Name).Open();
                document.Content.CopyTo(entry);
            }
        }
        string name = ReportFileName.PdfVariant("Curves_V0", requests.All(request => request.Clean));
        return new(name + ".zip", "application/zip", new MemoryStream(output.ToArray(), writable: false));
    }

    internal static WorkbenchDownload CreateCurvePdf(CurvePdfRequest request) => CreateCurvePdf(request, DateTime.Now, null);

    private static WorkbenchDownload CreateCurvePdf(CurvePdfRequest request, DateTime exportedAt, HashSet<string>? used)
    {
        var locale = new PumpCurvePdfLocale(request.Language);
        var (plots, pump, report) = BuildReport(new(request.Duty, request.Index,
            RatingOverride: request.RatingOverride, Units: request.Units, ShowPreferredRegion: request.ShowPreferredRegion));
        string name = ReportFileName.Curve(request.Details?.Tag, request.Details?.Service, pump.ModelSeries + pump.Size, pump.Rpm);
        var stem = ReportFileName.PdfVariant(name, request.Clean);
        var ending = "_" + locale.T("EN", "CN") + "_" + exportedAt.ToString("yyyy-MM-dd-HH-mm-ss", CultureInfo.InvariantCulture) + ".pdf";
        var filename = stem + ending;
        for (int i = 2; used != null && !used.Add(filename); i++) filename = stem + $" ({i})" + ending;
        return new(filename, "application/pdf",
            new MemoryStream(PumpCurvePdf.Create(plots, pump, request.Duty, report, request.Details, locale,
                request.Clean, usFirst: request.Units == "us"), writable: false));
    }

    internal static (PlotModel[] Plots, PumpHit Pump, PumpReportMetrics Report) BuildReport(CurveRequest request)
    {
        var results = Find(request.Duty, out var subtype, out _);
        if (request.Index < 0 || request.Index >= results.Count) throw new ArgumentException("Select a valid pump result.");
        if (!double.IsFinite(request.PreferredMin) || !double.IsFinite(request.PreferredMax) ||
            request.PreferredMin < 0 || request.PreferredMax <= request.PreferredMin)
            throw new ArgumentException("Preferred flow limits are invalid.");
        var pump = results[request.Index];
        var density = request.Duty.Density;
        var baseline = Summarize(pump, density, request.Duty.Hz, request.Index, subtype);
        var summary = ApplyRating(baseline, request.Duty, pump, request.RatingOverride);
        var plots = HydcalcSelectionPlotter.Create(pump, density, Efficiency(pump),
            preferredMin: request.PreferredMin, preferredMax: request.PreferredMax, series: summary.ModelSeries);
        if (summary.RatingOverride != null) AdjustRatingPlots(plots, request.Duty, baseline, summary);
        bool xoFit = pump.PdfReference?.VerificationOnly == true && ZoCatalog.NormalizeFamily(summary.ModelSeries) != null;
        if (xoFit) FitXoPlots(plots, request.Duty, summary);
        var report = PumpReportMetrics.Read(plots, summary, request.Duty, pump, MotorSizingMargin(summary.Power));
        if (!xoFit)
            for (int index = 0; index < plots.Length; index++)
                PlotCurveFit.Apply(plots[index], index == 1 && pump.PdfReference != null ? pump.Flow : null);
        if (request.Duty.SecondaryFlow is double flow)
        {
            var rated = plots[0].Series.OfType<LineSeries>().Single(line => line.Title.StartsWith("Rated D=", StringComparison.Ordinal));
            if (PumpReportMetrics.Interpolate(rated.Points, flow) is > 0 and var head)
            {
                var point = new ScatterSeries { Title = "Duty point 2", MarkerType = MarkerType.Diamond, MarkerSize = 5,
                    MarkerFill = OxyColors.White, MarkerStroke = OxyColor.FromRgb(168, 78, 8), MarkerStrokeThickness = 2 };
                point.Points.Add(new ScatterPoint(flow, head));
                plots[0].Series.Add(point);
                report = report with { SecondaryHead = head };
            }
        }
        SetCurveAxes(plots, pump.ViscosityCst > 1, request.Units);
        if (!request.ShowPreferredRegion)
        {
            var region = plots[0].Series.FirstOrDefault(series => Equals(series.Tag, HydcalcSelectionPlotter.PreferredRegionTag));
            if (region != null) plots[0].Series.Remove(region);
        }
        return (plots, summary, report);
    }

    private static void SetCurveAxes(PlotModel[] plots, bool viscous, string? units)
    {
        bool us = units switch
        {
            "us" => true,
            "metric" or null => false,
            _ => throw new ArgumentException("曲线单位必须为 metric 或 us。")
        };
        var vertical = new[]
        {
            ("Head (m)", "Head (ft)", PumpUnits.FeetPerMeter),
            ("NPSHr (m)", "NPSHr (ft)", PumpUnits.FeetPerMeter),
            ("Power (kW)", "Power (hp)", PumpUnits.HpPerKw)
        };
        var longestFlow = (viscous ? plots : plots.Take(1)).SelectMany(plot => plot.Series.OfType<LineSeries>())
            .SelectMany(line => line.Points).Where(point => double.IsFinite(point.X)).Max(point => point.X);
        double flowFactor = us ? PumpUnits.GpmPerM3h : 1;
        double flowStep = CurveAxisStep(longestFlow * flowFactor, 5);
        double flowLimit = Math.Ceiling(longestFlow * flowFactor / flowStep) * flowStep / flowFactor;
        for (int i = 0; i < plots.Length; i++)
        {
            var plot = plots[i];
            var bottom = plot.Axes.Single(axis => axis.Position == AxisPosition.Bottom);
            var left = plot.Axes.Single(axis => axis.Position == AxisPosition.Left);
            var right = plot.Axes.Single(axis => axis.Position == AxisPosition.Right);
            var (metricTitle, usTitle, factor) = vertical[i];
            double yFactor = us ? factor : 1;
            double yLimit = left.Maximum;
            if (i == 0)
            {
                yLimit = plot.Series.OfType<LineSeries>().Where(line => line.YAxisKey != "Efficiency")
                    .SelectMany(line => line.Points).Where(point => double.IsFinite(point.Y))
                    .Select(point => point.Y).DefaultIfEmpty(1).Max();
                yLimit = Math.Max(yLimit, 1) * 1.02;
                double step = CurveAxisStep(yLimit * yFactor, 5);
                yLimit = Math.Ceiling(yLimit * yFactor / step) * step / yFactor;
                right.PositionTier = 1;
                right.MajorStep = 25;
                right.MinorStep = 5;
                right.AxislineStyle = LineStyle.Solid;
                right.AxislineThickness = .55;
                right = new LinearAxis { Position = AxisPosition.Right, Key = "AlternateHead" };
                plot.Axes.Add(right);
            }
            string metricFlow = "Flow (m³/h)", usFlow = "Flow (US gpm)";
            var top = new LinearAxis { Position = AxisPosition.Top, Key = "AlternateFlow" };
            plot.Axes.Add(top);
            SetAxis(bottom, us ? usFlow : metricFlow, flowLimit, flowFactor, 5, primary: true);
            SetAxis(top, us ? metricFlow : usFlow, flowLimit, us ? 1 : PumpUnits.GpmPerM3h, 5, primary: false);
            SetAxis(left, us ? usTitle : metricTitle, yLimit, yFactor, i == 0 ? 5 : 3, primary: true);
            SetAxis(right, us ? metricTitle : usTitle, yLimit, us ? 1 : factor, i == 0 ? 5 : 3, primary: false);
            plot.PlotMargins = new OxyThickness(64, double.NaN, 108, i == 0 ? 38 : 31);
            plot.AxisTierDistance = 5;
            plot.Background = OxyColors.Transparent;
            if (i != 0)
            {
                plot.Padding = new OxyThickness(8, 4, 8, 3);
                plot.TitlePadding = 2;
                left.MinorStep = left.MajorStep / 2;
                right.MinorStep = right.MajorStep / 2;
            }
            foreach (var axis in plot.Axes)
            {
                axis.FontSize = 10;
                axis.TitleFontSize = 10;
                axis.ClipTitle = false;
                if (i != 0)
                {
                    axis.MajorTickSize = 4;
                    axis.MinorTickSize = 2;
                    axis.AxisTickToLabelDistance = 2;
                    axis.AxisTitleDistance = axis.Position is AxisPosition.Left or AxisPosition.Right ? 10 : 2;
                }
            }
        }
    }

    private static void SetAxis(Axis axis, string title, double metricLimit, double factor, int divisions, bool primary)
    {
        // Series, overlays and markers keep metric coordinates on the primary axes.
        axis.Title = title;
        axis.Minimum = 0;
        axis.Maximum = primary ? metricLimit : metricLimit * factor;
        axis.MajorStep = CurveAxisStep(metricLimit * factor, divisions) / (primary ? factor : 1);
        axis.MinorStep = axis.MajorStep / 5;
        axis.LabelFormatter = value => (primary ? value * factor : value).ToString("0.########", CultureInfo.InvariantCulture);
        axis.IsZoomEnabled = axis.IsPanEnabled = false;
        if (!primary) axis.MajorGridlineStyle = axis.MinorGridlineStyle = LineStyle.None;
    }

    private static double CurveAxisStep(double limit, int divisions)
    {
        double estimate = Math.Max(double.Epsilon, limit / divisions);
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(estimate)));
        return new[] { 1.0, 2.0, 2.5, 5.0, 10.0 }
            .First(step => step * magnitude >= estimate * (1 - 1e-12)) * magnitude;
    }

    private static double ShaftPower(PumpRequest duty, double flow, double head, double efficiency) =>
        duty.Density * 9.81 * flow / 3600 * head / (efficiency / 100) / 1000;

    private static PumpHit ApplyRating(PumpHit baseline, PumpRequest duty, HydcalcSelection selection, PumpRatingOverride? rating)
    {
        if (rating is null or { Efficiency: null, Npshr: null }) return baseline;
        if (rating.Efficiency is double eta && (!double.IsFinite(eta) || eta <= 0 || eta > 100))
            throw new ArgumentException("效率须大于 0 且不超过 100%。");
        if (rating.Npshr is double npshr)
        {
            if (!double.IsFinite(npshr) || npshr <= 0 || baseline.Npshr <= 0 || !double.IsFinite(npshr / baseline.Npshr))
                throw new ArgumentException("NPSHr 须为有效的正数（m）。");
            if (duty.Npsha is double available && npshr * selection.Options.NpshMargin > available + 1e-9)
                throw new ArgumentException("修改后的 NPSHr 不满足当前工况的 NPSH 余量要求。");
        }
        double efficiency = rating.Efficiency ?? baseline.Efficiency;
        double power = rating.Efficiency.HasValue ? ShaftPower(duty, duty.Flow, baseline.Head, efficiency) : baseline.Power;
        if (!double.IsFinite(power) || !double.IsFinite(power * 1.5))
            throw new ArgumentException("效率过低，无法计算有效的轴功率。");
        return baseline with
        {
            Efficiency = efficiency, Npshr = rating.Npshr ?? baseline.Npshr, Power = power,
            MotorKw = rating.Efficiency.HasValue ? MotorRating(power, baseline.Rpm, duty.Hz) : baseline.MotorKw,
            RatingOverride = rating
        };
    }

    private static void FitXoPlots(PlotModel[] plots, PumpRequest duty, PumpHit pump)
    {
        var headLines = plots[0].Series.OfType<LineSeries>().ToArray();
        var rated = headLines.Single(line => line.Title.StartsWith("Rated D=", StringComparison.Ordinal));
        var efficiency = headLines.Single(line => line.YAxisKey == "Efficiency");
        var bep = plots[0].Series.OfType<ScatterSeries>().FirstOrDefault(series => series.Title == "BEP")?
            .Points.FirstOrDefault();
        double bepFlow = bep?.X ?? double.NaN;
        var estimated = efficiency.Points.Where(point => double.IsFinite(point.X)).ToArray();
        var ratedAnchors = estimated.Length == 0 ? new[] { duty.Flow, bepFlow } :
            new[] { duty.Flow, bepFlow, estimated[0].X, estimated[^1].X };
        foreach (var line in headLines.Where(line => line != efficiency && !HydcalcSelectionPlotter.IsFlowGuide(line.Title)))
            PlotCurveFit.FitDigitizedLine(line, false, line == rated ? ratedAnchors : new[] { duty.Flow });
        PlotCurveFit.FitDigitizedLine(efficiency, false, duty.Flow, bepFlow);
        var npsh = plots[1].Series.OfType<LineSeries>().Single(line => line.Title == "NPSHr");
        PlotCurveFit.FitDigitizedLine(npsh, false, duty.Flow, bepFlow);

        var power = plots[2].Series.OfType<LineSeries>().Single(line => line.Title == "Shaft power");
        power.Points.Clear();
        foreach (var point in efficiency.Points)
        {
            var head = double.IsFinite(point.X) ? PumpReportMetrics.Interpolate(rated.Points, point.X) : null;
            power.Points.Add(head is > 0 && point.X > 0 && point.Y > 0
                ? new DataPoint(point.X, point.X == duty.Flow ? pump.Power : ShaftPower(duty, point.X, head.Value, point.Y))
                : DataPoint.Undefined);
        }
    }

    private static void AdjustRatingPlots(PlotModel[] plots, PumpRequest duty, PumpHit baseline, PumpHit adjusted)
    {
        LineSeries Line(int panel, string title) => plots[panel].Series.OfType<LineSeries>().Single(line => line.Title == title);
        void AdjustLine(LineSeries line, double rated, Func<DataPoint, double> adjust)
        {
            for (int i = 0; i < line.Points.Count; i++)
            {
                var point = line.Points[i];
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)) continue;
                double value = Math.Abs(point.X - duty.Flow) < 1e-9 ? rated : adjust(point);
                if (!double.IsFinite(value) || !double.IsFinite(value * 1.5))
                    throw new ArgumentException("手动输入超出可绘制的曲线范围。");
                line.Points[i] = new DataPoint(point.X, value);
            }
        }
        void UpdateDutyMarkerAndAxes(int panel, LineSeries line, double value, double conversion)
        {
            var plot = plots[panel];
            foreach (var marker in plot.Annotations.Where(annotation => Equals(annotation.Tag, "RatedPointTriangle")).ToArray())
                plot.Annotations.Remove(marker);
            HydcalcSelectionPlotter.AddDutyMarker(plot, duty.Flow, value);
            double maximum = line.Points.Where(point => double.IsFinite(point.Y))
                .Select(point => point.Y).DefaultIfEmpty(value).Max();
            double scale = Math.Max(maximum, value) * 1.1;
            if (!double.IsFinite(scale * conversion)) throw new ArgumentException("手动输入超出可绘制的曲线范围。");
            plot.Axes.Single(axis => axis.Position == AxisPosition.Left).Maximum = scale;
            plot.Axes.Single(axis => axis.Position == AxisPosition.Right).Maximum = scale * conversion;
        }

        if (adjusted.RatingOverride!.Efficiency.HasValue)
        {
            double factor = adjusted.Efficiency / baseline.Efficiency;
            var efficiency = Line(0, "Efficiency (%)");
            var head = plots[0].Series.OfType<LineSeries>().Single(line => line.Title.StartsWith("Rated D=", StringComparison.Ordinal));
            var power = Line(2, "Shaft power");
            AdjustLine(efficiency, adjusted.Efficiency, point => Math.Min(100, point.Y * factor));
            efficiency.Title = "Efficiency (%) (manual)";
            // Recalculate each flowing point; retain the shutoff power shape where hydraulic power is zero.
            AdjustLine(power, adjusted.Power, point =>
                point.X > 0 && PumpReportMetrics.Interpolate(efficiency.Points, point.X) is > 0 and var eta &&
                PumpReportMetrics.Interpolate(head.Points, point.X) is > 0 and var h
                    ? ShaftPower(duty, point.X, h, eta)
                    : point.Y / factor);
            UpdateDutyMarkerAndAxes(2, power, adjusted.Power, 1.34102209);
        }
        if (adjusted.RatingOverride.Npshr.HasValue)
        {
            var npsh = Line(1, "NPSHr");
            double factor = adjusted.Npshr / baseline.Npshr;
            AdjustLine(npsh, adjusted.Npshr, point => point.Y * factor);
            plots[1].Subtitle = "Manually adjusted NPSHr; verify with manufacturer";
            UpdateDutyMarkerAndAxes(1, npsh, adjusted.Npshr, 3.280839895);
        }
    }

    private static string ExportPlot(PlotModel plot, int width, int height) =>
        new SvgExporter { Width = width, Height = height, IsDocument = false }.ExportToString(plot);

    private static string ExportPrintPlot(PlotModel plot, int index) =>
        ExportPlot(plot, 735, index == 0 ? 365 : 156);

    private static double Efficiency(HydcalcSelection item) =>
        item.Property.Field(0) == "Z" ? HydcalcZSelection.RatedEfficiency(item) : item.Efficiency;

    private static string SelectionSeries(HydcalcSelection item) =>
        item.PdfReference != null ? item.Curve.Series : HydcalcCatalog.Bundled.GetSeries(item.Property.Field(0));

    private static PumpHit Summarize(HydcalcSelection item, double density, int hz, int index, string? subtype)
    {
        var family = item.Property.Field(0);
        var series = SelectionSeries(item);
        var efficiency = Efficiency(item);
        var power = item.PdfReference?.UsesPlottedEfficiency == true ? item.PowerKw :
            density * 9.81 * item.Flow / 3600 * item.Head / (efficiency / 100) / 1000;
        var motor = MotorRating(power, item.Rpm, hz);
        var minimum = item.PdfReference?.MinDiameter ?? item.Curve.MinDiameterMm!.Value;
        var maximum = item.PdfReference?.MaxDiameter ?? item.Curve.MaxDiameterMm!.Value;
        if (item.SuctionCurve != null)
            minimum = HydcalcSizing.MinimumTrimRatio(item.Curve, item.SuctionCurve, item.FirstStageTrimRatio) * maximum;
        var suction = item.SuctionCurve is HydcalcCurve inlet ? (inlet.IsDoubleSuction ? "Double" : "Single") :
            series == "XDA" && item.Curve.IsDoubleSuction ? "Double" : PumpFamilyPolicy.GetSuctionLabel(family);
        return new PumpHit(index, family, item.Property.Field(1), PumpFamilyPolicy.GetApiTypeLabel(family),
            suction, item.FlowType, item.HydraulicGroup,
            item.HydraulicLabel, item.Stages, item.Rpm, minimum, item.DiameterRatio * maximum,
            maximum, item.Head, efficiency, item.Npshr, power, motor,
            item.Property.Field(9), item.ChartSheet != null && item.PdfReference != null ? item.ChartSheet.Curve : item.OriginalHydraulicLabel,
            series, subtype ?? (item.ChartSheet?.Models.Length == 1 ? item.ChartSheet.Models[0] : null),
            item.PdfReference?.Rpm, item.PdfReference?.IsPublishedDiameter(item.DiameterRatio * maximum) == false,
            item.NpshrSource, item.PdfReference is { Page: > 0 } reference ? reference.Page : null, item.StageLimits,
            HydcalcClearances.Label(item.Curve.Clearance), SharedHydraulicApiType: item.PdfReference?.SharedHydraulicApiType,
            FirstStageCurve: item.SuctionCurve?.CurveNumber, LaterStageCurve: item.SuctionCurve == null ? null : item.Curve.CurveNumber,
            FirstStageDiameterMm: item.FirstStageDiameterMm, FlowReview: item.FlowReview,
            TrimHeadAllowancePercent: item.PdfReference?.TrimHeadAllowancePercent(item.DiameterRatio * maximum),
            ReferenceSpeedFromRpm: item.ReferenceSpeedFromRpm, VerificationOnly: item.PdfReference?.VerificationOnly == true,
            ChartModels: item.ChartSheet == null ? null : string.Join(" / ", item.ChartSheet.Models), ChartPage: item.ChartSheet?.Page,
            CompanionDiameter: item.PdfReference?.CompanionDiameter(item.DiameterRatio * maximum));
    }

    private static double? MotorRating(double power, int rpm, int hz)
    {
        if (hz != 50) return null;
        var synchronous = MotorRatings50Hz.Keys.MinBy(speed => Math.Abs((double)rpm / speed - 1));
        if (rpm < synchronous * .90 || rpm > synchronous * 1.02) return null;
        var required = power * (1 + MotorSizingMargin(power) / 100);
        return MotorRatings50Hz[synchronous].Where(rating => rating >= required).Select(rating => (double?)rating).FirstOrDefault();
    }

    private static double MotorSizingMargin(double power) => power <= 22 ? 25 : power >= 55 ? 10 : 15;

    private static bool SeriesEnabled(string family, string series) => PumpFamilyPolicy.IsEnabled(family) &&
        !string.IsNullOrWhiteSpace(series) && !string.Equals(series, HydcalcCatalog.UnavailableSeries, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSeries(string? filter, string family, string series)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        var key = filter.Trim().ToUpperInvariant();
        if (ZoCatalog.NormalizeFamily(series) is string model && ZoCatalog.NormalizeFamily(key) is string requested)
            return requested == ZoCatalog.Series || requested == model;
        if (series == "XDA" && key == "MSDD")
            return family is "MSD-D" or "MSD-DD";
        return string.Equals(series, key, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(family, key, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveXSubtype(PumpRequest duty)
    {
        if (string.IsNullOrWhiteSpace(duty.XSubtype)) return null;
        if (string.IsNullOrWhiteSpace(duty.Family) || !MatchesSeries(duty.Family, "Z", "X"))
            throw new ArgumentException("X 子型号仅适用于 X 系列。");
        return XSubtypes.FirstOrDefault(type => string.Equals(type, duty.XSubtype.Trim(), StringComparison.OrdinalIgnoreCase)) ??
            throw new ArgumentException("X 子型号必须为 XA、XE、XF、XZX 或 XGP。");
    }

    private static List<HydcalcSelection> Find(PumpRequest duty, out string? subtype, out HydcalcFlowReview? rejection)
    {
        if (duty.SecondaryFlow is double secondary && (!double.IsFinite(secondary) || secondary <= 0))
            throw new ArgumentException("第二工况流量必须为正数。");
        subtype = ResolveXSubtype(duty);
        bool requireDoubleFirstStage = duty.RequiresDoubleSuctionFirstStage();
        if (duty.Poles is int poles && !HydcalcSizing.Speeds.ContainsKey(Tuple.Create(duty.Hz, poles)))
            throw new ArgumentException("Choose a supported pole count.");
        double viscosity = duty.KinematicViscosity();
        var clearance = duty.RequestedClearance();
        var input = new HydcalcDuty
        {
            Flow = duty.Flow, Head = duty.Head, Density = duty.Density, Hz = duty.Hz, FixedRpm = duty.Rpm,
            Poles = duty.Poles, Npsha = duty.Npsha, TemperatureC = duty.Temperature, ViscosityCst = viscosity,
            Stages = duty.Stages, Clearance = clearance, Size = duty.Size,
            ReviewModelFlow = !string.IsNullOrWhiteSpace(duty.Family) && !string.IsNullOrWhiteSpace(duty.Size)
        };
        var catalog = HydcalcCatalog.Bundled;
        var imported = HydcalcSizing.Search(catalog, input);
        var zPumps = HydcalcZSelection.Search(duty.Flow, duty.Head, duty.Npsha, duty.Hz, duty.Poles, duty.Rpm,
            viscosity, duty.Stages, clearance, duty.Size, input.ReviewModelFlow && MatchesSeries(duty.Family, "Z", "X"),
            subtype, duty.Temperature);
        var matches = zPumps.Concat(imported).Concat(AhlstarCatalog.Bundled.Search(input, duty.Family, duty.ApiType))
            .Concat(Bb2Catalog.Search(input, duty.Family, duty.ApiType))
            .Concat(MsdCatalog.Search(input, duty.Family, duty.ApiType))
            .Concat(SmCatalog.Search(input, duty.Family, duty.ApiType))
            .Concat(ZoCatalog.Search(input, duty.Family, duty.ApiType))
            .Concat(RegisteredMultistageCatalog.Search(input, duty.Family, duty.ApiType)).Where(item =>
        {
            var family = item.Property.Field(0);
            var series = SelectionSeries(item);
            bool bb4OrBb5 = PumpFamilyPolicy.GetApiTypeLabel(family) is "BB4" or "BB5";
            bool suctionMatches = bb4OrBb5
                ? !item.Curve.IsDoubleSuction && (item.SuctionCurve?.IsDoubleSuction == true) == requireDoubleFirstStage
                : !requireDoubleFirstStage;
            return suctionMatches && SeriesEnabled(family, series) && item.Curve.AvailableForSelection &&
                item.SuctionCurve?.AvailableForSelection != false && PumpFamilyPolicy.MatchesApiType(family, duty.ApiType) &&
                MatchesSeries(duty.Family, family, series) && HydcalcDuty.MatchesSize(duty.Size, item.Property.Field(1));
        }).ToList();
        var eligible = matches.Where(item => item.FlowReview?.Allowed != false)
            .OrderByDescending(Efficiency).ThenBy(item => item.Property.Field(0)).ThenBy(item => item.Property.Field(1)).ToList();
        rejection = eligible.Count > 0 ? null : matches.Select(item => item.FlowReview)
            .Where(item => item?.Allowed == false)
            .OrderBy(item => item!.MinimumStableFlow ?? double.MaxValue).FirstOrDefault();
        return eligible;
    }
}
