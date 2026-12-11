using System.IO.Compression;
using System.Text.Json;
using NPOI.XSSF.UserModel;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Series;
using PumpSelectionTools;
using ZTools.Offline;
using ZTools.Standalone;

if (args.Length == 0) throw new ArgumentException("Pass a test project directory.");
var directory = Path.Combine(args[0], Guid.NewGuid().ToString("N"));
var routes = new OfflineRoutes(directory);
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
if (args.Length == 2 && args[1] == "--ui-bridge")
{
    while (Console.ReadLine() is { } line)
    {
        using var request = JsonDocument.Parse(line);
        var input = request.RootElement;
        var id = input.GetProperty("id").GetInt32();
        try
        {
            var result = await routes.Dispatch(input.GetProperty("path").GetString()!, input.GetProperty("data"),
                input.GetProperty("save").GetBoolean());
            if (result is WorkbenchDownload file)
            {
                using (file) result = new { saved = true, file.Name, size = file.Content.Length };
            }
            Console.WriteLine(MobileBridge.Reply(id, result));
        }
        catch (Exception error) { Console.WriteLine(MobileBridge.Failure(id, error)); }
    }
    return;
}
Task<object> Call(string path, object? data = null, bool save = false) =>
    routes.Dispatch("/api/" + path, JsonSerializer.SerializeToElement(data, json), save);
Task<object> Submit(string command, object? data = null) => Call("submissions/command/" + command, data);

if (args.Contains("--pdf-names"))
{
    var item = new CurvePdfRequest(new PumpRequest(35,55,Family:"XC"), 0, null, Language:"zh-CN", Clean:true);
    using var package = PumpWorkbench.ExportPdfBatch([item, item, item with { Language="en", Clean=false }]);
    using var zip = new ZipArchive(package.Content);
    var hit = new PumpWorkbench().Search(item.Duty).Single(p => p.Index == item.Index);
    var stem = $"Curve/Curve_{hit.ModelSeries}{hit.Size}_{hit.Rpm}RPM_V0";
    Check(PdfNamed(zip.Entries[0].FullName, stem + "_Clean", "CN") &&
        PdfNamed(zip.Entries[1].FullName, stem + "_Clean (2)", "CN") &&
        PdfNamed(zip.Entries[2].FullName, stem, "EN"), "Incorrect batch curve PDF suffix.");
    Console.WriteLine(string.Join(Environment.NewLine, zip.Entries.Select(e => e.FullName)));
    return;
}
if (args.Length == 2 && args[1] == "--msd")
{
    CheckMsd();
    return;
}
if (args.Length == 2 && args[1] == "--flow-guides")
{
    CheckMsd();
    CheckFlowGuideReports(directory);
    return;
}
if (!args.Contains("--x450")) CheckGaSubmissionOptions(Path.Combine(directory, "ga-options"), json);
if (args.Length == 2 && args[1] == "--ga-options") return;

var x450 = new PumpRequest(186, 235, Density: 983, Hz: 50, Family: "X", Size: "100-450");
var x450Workbench = new PumpWorkbench();
var x450Rated = x450Workbench.Search(x450).Single();
Check(x450Rated is { Curve: "OH_676", ChartPage: 58, ModelSeries: "XE", OriginalCurve: "1700.64.01/2",
    Rpm: 2950, Stages: 1, MinDiameter: 350, MaxDiameter: 458, Diameter: > 410 and < 430 } &&
    Math.Abs(x450Rated.Head - 235) < 1e-5 && x450Rated.Efficiency > 0 && x450Rated.Npshr > 0 &&
    Math.Abs(x450Rated.Power - 983 * 9.81 * 186 * 235 / 3600 / (x450Rated.Efficiency / 100) / 1000) < 1e-6,
    "X 100-450 must meet the 186 m3/h, 235 m duty at a linked catalog speed.");
Check(x450Workbench.Search(x450 with { XSubtype = "XE" }).Single().ChartPage == 58, "Missing ZE chart result.");
foreach (var (head, diameter) in new[] { (153.26, 350d), (254.3 + .875 * (283.16 - 254.3), 454.5), (283.16, 458d) })
{
    var hit = x450Workbench.Search(x450 with { Rpm = 2950, Head = head }).Single();
    Check(Math.Abs(hit.Diameter - diameter) < 1e-5 && Math.Abs(hit.Head - head) < 1e-5,
        $"X 100-450: expected {diameter} mm at {head} m, got {hit.Diameter} mm.");
}
var (x450Plots, _, _) = PumpWorkbench.BuildReport(new(x450, x450Rated.Index));
Check(x450Plots[0].Series.Any(s => s.Title == "Maximum D=458 mm") &&
    x450Plots[0].Series.Any(s => s.Title == "Minimum D=350 mm"), "Wrong X 100-450 report limits.");
foreach (var excluded in new[] { x450 with { Poles = 4 }, x450 with { XSubtype = "XA" }, x450 with { XSubtype = "XF" }, x450 with { Npsha = .1 },
    x450 with { XSubtype = "XZX" }, x450 with { XSubtype = "XGP" },
    x450 with { Rpm = 2950, Head = 283.26 }, x450 with { Rpm = 2950, Head = 153.16 },
    x450 with { Head = 800 }, x450 with { Flow = 1 }, x450 with { Rpm = 3100 }, x450 with { Temperature = 500 } })
    Check(x450Workbench.Search(excluded).Length == 0, "X 100-450 bypassed catalog or duty limits.");
Console.WriteLine($"X 100-450: {x450Rated.Rpm} rpm, D={x450Rated.Diameter:F2} mm, H={x450Rated.Head:F2} m, " +
    $"eff={x450Rated.Efficiency:F2}%, NPSHr={x450Rated.Npshr:F2} m, P={x450Rated.Power:F2} kW.");
Check(Z2950Catalog.Sheets.Count == 36, "Missing a size from page 2 of the 50 Hz Z catalog.");
foreach (var sheet in Z2950Catalog.Sheets.Values)
{
    var curve = HydcalcZSelection.MatchCurve(sheet.Size) ?? throw new Exception("Missing Z reference curve: " + sheet.Size);
    double q = 0, h = 0;
    switch (sheet.Size)
    {
        case "100-450": q = 186; h = 235; break;
        case "150-450": q = 350; h = 211; break;
        case "200-450": q = 700; h = 200; break;
        case "250-400": q = 1000; h = 145; break;
        default:
            q = HydcalcSizing.Bep(curve).FlowM3h * 2950 / curve.Rpm!.Value * .9;
            Check(HydcalcSizing.TryHead(curve, null, 1, 2950, .94, q, out h), "Cannot evaluate " + sheet.Size);
            break;
    }
    var hits = x450Workbench.Search(x450 with { Size = sheet.Size, Flow = q, Head = h, Poles = 2 });
    var hit = hits.SingleOrDefault(p => p.Rpm == 2950 && p.ChartPage == sheet.Page);
    Check(hit != null && Math.Abs(hit.Head - h) < .01 && hit.Npshr > 0, "No in-range 2950 rpm result: " + sheet.Size);
    if (sheet.Size is "200-450" or "250-400")
        Check(hit!.CompanionDiameter < hit.Diameter && hit.CompanionDiameter > 300, "Missing paired diameter: " + sheet.Size);
}
Console.WriteLine("36/36 chart sizes returned an in-range duty at 2950 rpm, including paired trims.");
if (args.Length == 2 && args[1] == "--x450") return;
CheckMsd();
CheckFlowGuideReports();

static void CheckFlowGuideReports(string? pdfDirectory = null)
{
    var workbench = new PumpWorkbench();
    foreach (var (duty, code, published) in new (PumpRequest Duty, string? Curve, bool Published)[] {
        (new(35,55,Family:"XAO",Size:"50-200"), "XO-017", false),
        (new(35,55,Family:"XEO",Size:"50-200"), "XO-017", false),
        (new(10,25,Family:"XC"), null, false),
        (new(144,50,Rpm:1470,Family:"A"), null, false), (new(144,45,Rpm:1470,Family:"APP"), null, false),
        (new(200,75,Rpm:2950,Family:"XDC",ApiType:"BB1"), null, false),
        (new(275,135,Family:"XDB",ApiType:"BB2"), null, false),
        (new(70,280,Stages:4,Family:"XDA",Size:"3x6x9B"), "MSD-596", false),
        (new(150,610,Rpm:2950,Stages:7,Family:"XMR",ApiType:"BB5",FirstStageSuction:"Double"), "BB5_280", false),
        (new(430*0.22712470704,3003.2*0.3048,Rpm:2950,Stages:11,Family:"XDA",Size:"100-70"), "BB3_LO_SCSK_100-70_453", true),
        (new(186,235,Family:"X",Size:"100-450"), null, true),
        (new(22.674876,102.444,Rpm:2980,Family:"XMD",Stages:3), "BB4_LO_M15-35_GSG_415", true),
        (new(22.674876,102.444,Rpm:2980,Family:"XMR",Stages:3), "BB4_LO_M15-35_GSG_415", true)
    })
    {
        var hit = workbench.Search(duty).FirstOrDefault(p => code == null || p.Curve == code || p.FirstStageCurve == code)
            ?? throw new Exception($"Missing guide test duty: {duty.Family} {code}.");
        var (plots, _, report) = PumpWorkbench.BuildReport(new(duty, hit.Index, Units:"us"));
        var water = code == "MSD-596" || duty.Family == "APP";
        var expected = published ? CurveFlowLimit.Catalog : code == "MSD-596" ? CurveFlowLimit.MsdWater :
            water ? CurveFlowLimit.AhlstarWater : HydcalcSelectionPlotter.NpshrStartGuide;
        var guide = plots[0].Series.OfType<LineSeries>().Single(s => HydcalcSelectionPlotter.IsFlowGuide(s.Title));
        Check(guide.Title == expected && guide.Points.Distinct().Count() >= 2 &&
            (report.McsfFlow != null) == (published || code == "MSD-596") &&
            (report.ManualWaterMinimumFlow != null) == water &&
            (report.NpshrStartReferenceFlow != null) == (!published && !water), $"Wrong flow guide for {duty.Family} {hit.Curve}: {guide.Title}.");
        if (!published)
        {
            var start = plots[1].Series.OfType<LineSeries>().First().Points.First(p => double.IsFinite(p.Y)).X;
            Check((report.ManualWaterMinimumFlow ?? report.NpshrStartReferenceFlow) == start && guide.Points.All(p => p.X == start),
                $"Reference does not match rated NPSHr start: {hit.Curve}.");
        }
        if (code == "BB3_LO_SCSK_100-70_453") Check(report.McsfFlow == 25, "Published BB3 MCSF changed.");
        if (pdfDirectory != null && (code == "MSD-596" || code == "BB3_LO_SCSK_100-70_453"))
        {
            Directory.CreateDirectory(pdfDirectory);
            foreach (var language in new[] { "en", "zh" })
            {
                using var file = PumpWorkbench.CreateCurvePdf(new(duty, hit.Index, null, Language:language, Units:"us"));
                using var output = File.Create(Path.Combine(pdfDirectory, code + "-" + language + ".pdf"));
                file.Content.CopyTo(output);
            }
        }
    }
    Console.WriteLine("Published and NPSHr-reference guides checked across OH, BB1-BB5, A/APP and XAO/XEO.");
    if (pdfDirectory != null) Console.WriteLine(pdfDirectory);
}

static void CheckMsd()
{
    var rows = MsdCatalog.Records.ToArray();
    Check(rows.Length == 154 && rows.Count(r => r.Available) == 126 &&
        rows.Select(r => r.CurveNumber).SequenceEqual(Enumerable.Range(479,154).Select(n => $"MSD-{n}")),
        "Missing, duplicated or renumbered MSD sheets.");
    foreach (var row in rows.Where(r => r.Available))
    {
        var trim = row.Impellers[0];
        var q = trim.Head[^1][0] * .63;
        var h = PdfTrimCurves.AtFlow(trim.Head, q)!.Value;
        var p = PdfTrimCurves.AtFlow(trim.Power, q)!.Value;
        var n = PdfTrimCurves.AtFlow(row.SharedNpshr.Length > 0 ? row.SharedNpshr : trim.Npshr, q)!.Value;
        var count = row.Stages[^1];
        var duty = new HydcalcDuty { Flow=q, Head=h*count, Stages=count, Size=row.Size, ReviewModelFlow=true };
        var hit = MsdCatalog.Search(duty, row.Family, "BB3").SingleOrDefault(hit => hit.Curve.CurveNumber == row.CurveNumber);
        Check(hit != null && hit.Rpm == row.Rpm && Math.Abs(hit.Npshr-n) < .001 && Math.Abs(hit.PowerKw-p*count) < .01 &&
            Math.Abs(hit.Head-h*count) < .01 && hit.PdfReference.Page == row.Page,
            $"Per-stage power/head, first-stage NPSHr or source identity failed: {row.CurveNumber}.");
        var plots = HydcalcSelectionPlotter.Create(hit!, 1000);
        var inletStart = plots[1].Series.OfType<LineSeries>().First().Points.First(p => double.IsFinite(p.Y)).X;
        var guide = plots[0].Series.OfType<LineSeries>().Single(s => HydcalcSelectionPlotter.IsFlowGuide(s.Title));
        double sourceStart = (row.SharedNpshr.Length > 0 ? row.SharedNpshr : trim.Npshr)[0][0];
        Check(guide.Title == CurveFlowLimit.MsdWater && Math.Abs(sourceStart - inletStart) < 1e-7 &&
            hit!.FlowReview.MinimumStableFlow == sourceStart && guide.Points.All(p => p.X == sourceStart) &&
            guide.Points[1].Y > guide.Points[0].Y, $"Incorrect water-curve MCSF on {row.CurveNumber}.");
        duty.Head = h*(count+1);
        duty.Stages = count+1;
        Check(!MsdCatalog.Search(duty,row.Family,"BB3").Any(hit => hit.Curve.CurveNumber == row.CurveNumber),
            $"Accepted an unlisted stage count: {row.CurveNumber}.");
    }
    var sheet = rows.Single(r => r.CurveNumber == "MSD-596");
    var checked418 = PdfTrimCurves.For("BB3_418");
    Check(checked418.FlowLimitAt(2960, 280) is { Flow: 51.927, Label: CurveFlowLimit.MsdWater } &&
        checked418.FlowLimitAt(2950, 280) == null &&
        (checked418 with { SharedNpshr = [[0, 2], [20, 3]] }).FlowLimitAt(2960, 280) == null &&
        (checked418 with { MinimumFlowM3h = 45 }).FlowLimitAt(2960,280) is { Flow:45, Label:CurveFlowLimit.Catalog },
        "Published-speed or explicit minimum-flow precedence failed.");
    var original479 = rows.Single(r => r.CurveNumber == "MSD-479");
    var top = original479.Impellers[0];
    var lo = original479.Impellers[1];
    var limit479 = (checked418 with { Rpm = original479.Rpm, SharedNpshr = [], Impellers = [lo,top] });
    var midway = (lo.DiameterMm + top.DiameterMm) / 2;
    Check(limit479.FlowLimitAt(original479.Rpm, midway)?.Flow == Math.Max(lo.Npshr[0][0], top.Npshr[0][0]) &&
        (limit479 with { Impellers = [lo,top with {NpshrAffinitySourceDiameterMm=lo.DiameterMm}] }).FlowLimitAt(original479.Rpm,midway) == null,
        "A trimmed manual limit used extrapolated or affinity-only inlet data.");
    foreach (double q in new[] {sheet.SharedNpshr[0][0], sheet.SharedNpshr[0][0] - .1})
    {
        var trim = sheet.Impellers[0];
        var testDuty = new HydcalcDuty {Flow=q, Head=PdfTrimCurves.AtFlow(trim.Head,q)!.Value * 4, Stages=4,
            Size=sheet.Size, ReviewModelFlow=true};
        var testHit = MsdCatalog.Search(testDuty,sheet.Family,"BB3").Single(p => p.Curve.CurveNumber == sheet.CurveNumber);
        Check(testHit.FlowReview.Allowed == (q == sheet.SharedNpshr[0][0]) && testHit.FlowReview.MinimumBasis == CurveFlowLimit.MsdWater,
            "Exact-model selection did not respect the BB3 water limit boundary.");
        testDuty.ReviewModelFlow = false;
        if (q < sheet.SharedNpshr[0][0])
            Check(!MsdCatalog.Search(testDuty,sheet.Family,"BB3").Any(p=>p.Curve.CurveNumber==sheet.CurveNumber),
                "Automatic selection accepted a duty below the documented water limit.");
    }
    Check(sheet.Family == "MSD2" && sheet.Size == "3x6x9B" && sheet.Stages.SequenceEqual(Enumerable.Range(4,11)) &&
        sheet.StagePages.SequenceEqual(new[]{1,2}) && rows.Single(r => r.CurveNumber == "MSD-560").Stages.SequenceEqual(new[]{3,4,5}),
        "MSD2-specific or P/R-specific stage limits are wrong.");
    var workbench = new PumpWorkbench();
    var duty2 = new PumpRequest(70, 280, Stages:4, Family:"XDA", ApiType:"BB3", Size:sheet.Size);
    var selected = workbench.Search(duty2).Single(hit => hit.Curve == sheet.CurveNumber);
    Check(selected.Family == "MSD2" && selected.SourcePage == 1 && selected.Suction == "Single" &&
        selected.Diameter is > 225 and < 238 &&
        !workbench.Search(duty2 with {Hz=60}).Any(h => h.Curve == sheet.CurveNumber),
        "Published model, trim, frequency or source page was lost in XDA selection.");
    using var pdf = PumpWorkbench.CreateCurvePdf(new(duty2,selected.Index,null));
    Check(IsPdf(pdf), "MSD2 selection did not export a curve PDF.");
    Console.WriteLine("MSD/MSD2: all 126 enabled sheets selected, stage limits checked; XDA trim and PDF export passed.");
}

static void CheckGaSubmissionOptions(string storage, JsonSerializerOptions json)
{
    var project = new OfflineProject(storage);
    var job = ((OfflineState)project.Create()).Job;
    project.AddEquipment();
    project.AddEquipment();
    InputChange Value(string address, string code) => new("CFL-App", address, code);
    string[] Values(int row) => project.Parameters("ga", row).Fields.Select(f => f.Value).ToArray();
    Check(Values(0).SequenceEqual(new[] { "", "", "", "" }), "GA options must start unspecified.");
    project.SaveParameters("ga", 0, [Value("K21", "Z"), Value("L21", "J"), Value("M21", "F"), Value("N21", "OFF-L")]);
    project.SaveBatchParameters([new("ga", 1, [Value("M22", "NF"), Value("N22", "OFF-R")])]);
    try
    {
        project.SaveParameters("ga", 1, [Value("M22", "F"), Value("N22", "R")]);
        throw new InvalidOperationException("GA accepted a direction without its offset.");
    }
    catch (ArgumentException) { }
    project.Open(job);
    var rows = JsonSerializer.SerializeToElement(project.BatchParameters(), json);
    var options = rows[0].GetProperty("forms").GetProperty("ga").GetProperty("fields");
    Check(options.GetArrayLength() == 4 && options.EnumerateArray().All(f => f.GetProperty("strictChoices").GetBoolean()) &&
        options[3].GetProperty("choiceLabels").GetProperty("OFF-L").GetString()!.Contains("向左") &&
        Values(0).SequenceEqual(new[] { "Z", "J", "F", "OFF-L" }) &&
        Values(1).SequenceEqual(new[] { "", "", "NF", "OFF-R" }),
        "Single and batch GA options did not survive reopening or a rejected edit.");
    using (var exported = File.OpenRead(project.Workbook)) project.Import(exported);
    project.RemoveEquipment(0);
    Check(Values(0).SequenceEqual(new[] { "", "", "NF", "OFF-R" }), "GA options did not follow the equipment row.");
    project.AddEquipment();
    Check(Values(1).All(string.IsNullOrEmpty), "New equipment inherited deleted GA options.");
    project.SaveParameters("ga", 0, [Value("N21", "")]);
    Check(Values(0)[3] == "", "Could not clear a GA option.");
    Console.WriteLine("GA submission options: single and batch editing, validation, reopen, import and row removal passed.");
}

var appVersion = (WorkbenchVersion)await Call("version");
Check(Version.TryParse(appVersion.Version, out _) && int.TryParse(appVersion.BuildNumber, out var build) && build > 0 &&
    appVersion.Notes.Contains("## " + appVersion.Version, StringComparison.Ordinal) &&
    appVersion.ApplicationSourceLines is > 0 && appVersion.ProjectSourceLines > appVersion.ApplicationSourceLines,
    "The offline version log disagrees with the build or release notes.");

var xo = ZoCatalog.Records;
Check(xo.Count == 110 && xo.Count(row => row.Frequency == 50) == 63 &&
    xo.Count(row => row.Frequency == 60) == 47 && xo.Count(row => row.AvailableForSelection) == 108 &&
    xo.OrderBy(row => row.Frequency).ThenBy(row => row.Page)
        .Select((row, i) => row.CurveNumber == $"XO-{i + 1:D3}").All(valid => valid) &&
    xo.All(row => row.Clearance == "Standard" && row.PumpTypes.SequenceEqual(new[] { "ZAO", "ZEO" })) &&
    xo.Sum(row => row.Impellers.Length + row.LabeledTrims.Count(trim => trim.Head.Length > 0)) == 445 &&
    xo.Sum(row => row.EfficiencyContours.Length) == 802 &&
    xo.Sum(row => row.Impellers.Count(trim => trim.Npshr.Length > 0) + row.LabeledTrims.Count(trim => trim.Npshr.Length > 0) +
        (row.SharedNpshr.Length > 0 ? 1 : 0)) == 209,
    "The XO sheet numbering or trace counts do not agree with the source.");
var xoOptions = JsonSerializer.SerializeToElement(await Call("pumps/options"), json).GetProperty("sizes");
Check(ZoCatalog.Families.All(model => xoOptions.GetProperty(model).GetArrayLength() > 3) &&
    !xoOptions.TryGetProperty("ZO", out _), "The workbench must offer XO, XAO and XEO without a duplicate ZO entry.");
var xoCatalog = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=XAO&query=" +
    Uri.EscapeDataString(xo[0].OriginalNumber)), json);
Check(xoCatalog.GetProperty("total").GetInt32() == 1 &&
    xoCatalog.GetProperty("records")[0].GetProperty("curveNumber").GetString() == "XO-001",
    "The XAO library must find XO-001 by its original drawing number.");
var xoHeld = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=XO&query=1701.56.02%2F1"), json);
Check(xoHeld.GetProperty("total").GetInt32() == 1 &&
    !xoHeld.GetProperty("records")[0].GetProperty("availableForSelection").GetBoolean(),
    "The conflicting 300-560 sheet should be visible but held.");

var xoFound = new Dictionary<string, (PumpRequest Duty, double Diameter)>();
foreach (var chart in xo.Where(row => row.AvailableForSelection))
{
    var match = XoVerificationDuty(chart);
    if (match is { } item) xoFound.Add(chart.CurveNumber, item);
}
Console.WriteLine($"XO: {xoFound.Count} sheets returned a sampled duty; no sampled duty: " +
    string.Join(", ", xo.Where(row => row.AvailableForSelection && !xoFound.ContainsKey(row.CurveNumber))
        .Select(row => row.CurveNumber + " " + row.Size)));
Check(xoFound.Count >= 105, "The XO verification search lost catalog coverage.");
var xoWorkbench = new PumpWorkbench();
int sourceTrims = 0, contourSpans = 0;
foreach (var chart in xo)
foreach (var head in chart.Impellers.Select(t => t.Head).Concat(chart.LabeledTrims.Select(t => t.Head)).Where(h => h.Length > 0))
{
    sourceTrims++;
    var samples = head.Zip(head.Skip(1), (a, b) => Enumerable.Range(0, 8)
        .Select(k => new PdfTrimSample(a[0] + k / 8d * (b[0] - a[0]), a[1] + k / 8d * (b[1] - a[1]), null, null, null, null)))
        .SelectMany(segment => segment).Append(new(head[^1][0], head[^1][1], null, null, null, null)).ToArray();
    var fitted = HydcalcSelectionPlotter.XoPlotPerformance(samples, chart.EfficiencyContours);
    int start = Array.FindIndex(fitted, p => p.Efficiency.HasValue), end = Array.FindLastIndex(fitted, p => p.Efficiency.HasValue);
    if (start < 0 || end <= start) continue; // No pair of actual crossings on this particular source trim.
    contourSpans++;
    Check(fitted[start..(end + 1)].All(p => p.Efficiency is > 0 and <= 100 && (p.Flow == 0 || p.WaterPower is > 0)) &&
        fitted[start].Flow >= head[0][0] && fitted[end].Flow <= head[^1][0],
        $"{chart.CurveNumber}: discontinuity within source contour crossings or extrapolated flow.");
}
Console.WriteLine($"XO: inspected {sourceTrims} source trim traces across {xo.Count} sheets; " +
    $"{contourSpans} had two or more distinct contour crossings.");
var brokenHead = new double?[] { 60, 59, 58, null, 55, 54, 53 };
var bounded = HydcalcSelectionPlotter.XoPlotPerformance(brokenHead.Select((h, i) =>
    new PdfTrimSample(i, h, null, i is 1 or 5 ? 50 : null, null, null)).ToArray(), Array.Empty<PdfEfficiencyContour>());
Check(bounded.Count(p => p.Efficiency.HasValue) == 2 && bounded.Count(p => p.WaterPower.HasValue) == 2,
    "XO display interpolation crossed a missing head interval or extrapolated beyond an efficiency endpoint.");
int fittedXoReports = 0;
foreach (var (number, sample) in xoFound)
{
    var (xoDuty, _) = sample;
    var source = ZoCatalog.Search(new HydcalcDuty
    {
        Flow = xoDuty.Flow, Head = xoDuty.Head, Density = xoDuty.Density, ViscosityCst = 1, Hz = xoDuty.Hz,
        FixedRpm = xoDuty.Rpm, Poles = xoDuty.Poles, Size = xoDuty.Size, ReviewModelFlow = true
    }, "XO", null).Single(hit => hit.Curve.CurveNumber == number);
    var raw = HydcalcSelectionPlotter.Create(source, xoDuty.Density, source.Efficiency, series: "XO");
    foreach (var xoModel in ZoCatalog.Families)
    {
        var request = xoDuty with { Family = xoModel };
        var hit = xoWorkbench.Search(request).Single(result => result.Curve == number);
        var (fitted, reportHit, _) = PumpWorkbench.BuildReport(new(request, hit.Index,
            Units: xoDuty.Hz == 60 ? "us" : "metric", ShowPreferredRegion: false));
        Check(reportHit == hit, $"{xoModel} {number}: fitting changed the rated result.");
        foreach (var (panel, label, ratedValue) in new[]
        {
            (0, "Maximum D=", (double?)null), (0, "Minimum D=", (double?)null),
            (0, "Rated D=", (double?)hit.Head), (0, "Efficiency (%)", (double?)hit.Efficiency),
            (1, "NPSHr", (double?)hit.Npshr), (2, "Shaft power", (double?)hit.Power)
        })
        {
            LineSeries FindTrace(PlotModel[] models) => models[panel].Series.OfType<LineSeries>()
                .Single(line => line.Title.StartsWith(label, StringComparison.Ordinal));
            var original = FindTrace(raw).Points.Where(point => double.IsFinite(point.X)).ToArray();
            var line = FindTrace(fitted);
            var known = line.Points.Where(point => double.IsFinite(point.X)).ToArray();
            string trace = $"{xoModel} {number} ({xoDuty.Hz} Hz) {label}";
            int firstDrawn = line.Points.FindIndex(p => double.IsFinite(p.X) && double.IsFinite(p.Y));
            int lastDrawn = line.Points.FindLastIndex(p => double.IsFinite(p.X) && double.IsFinite(p.Y));
            Check(firstDrawn >= 0 && lastDrawn - firstDrawn + 1 == known.Length, $"{trace}: internal gap in the plotted line.");
            Check(known.Length >= 2 && known.All(point => double.IsFinite(point.Y) && point.Y >= 0) &&
                known.Zip(known.Skip(1), (a, b) => a.X < b.X).All(increasing => increasing),
                $"{trace}: missing, invalid, or out-of-order plotted points.");
            Check(Math.Abs(known[0].X - original[0].X) <= 1e-8 && Math.Abs(known[^1].X - original[^1].X) <= 1e-8,
                $"{trace}: fitted flow range differs from the supplied trace.");
            if (panel != 2)
                Check(Math.Abs(known[0].Y - original[0].Y) <= 1e-8 && Math.Abs(known[^1].Y - original[^1].Y) <= 1e-8,
                    $"{trace}: fitting changed a trace endpoint.");
            if (ratedValue is double target)
                Check(PumpReportMetrics.Interpolate(line.Points, xoDuty.Flow) is double marker &&
                    Math.Abs(marker - target) <= 1e-8 * Math.Max(1, target),
                    $"{trace}: fitted curve missed its rated value.");
        }
        fittedXoReports++;
    }
}
Console.WriteLine($"XO: checked all six fitted plot traces in {fittedXoReports} reports " +
    $"across {xoFound.Count} source sheets and {ZoCatalog.Families.Count} model names.");
Check(xo.Any(row => row.Frequency == 50 && row.Verification != null && xoFound.ContainsKey(row.CurveNumber) &&
    xoFound.ContainsKey(row.Verification.PairedCurveNumber)), "No matched XO 50/60 Hz pair returned test duties.");
var pairedChart = xo.First(row => row.Frequency == 50 && row.Verification != null &&
    xoFound.ContainsKey(row.CurveNumber) && xoFound.ContainsKey(row.Verification.PairedCurveNumber));
foreach (var chart in new[] { pairedChart, xo.Single(row => row.CurveNumber == pairedChart.Verification.PairedCurveNumber) })
{
    var (xoDuty, diameter) = xoFound[chart.CurveNumber];
    var hit = ((PumpHit[])await Call("pumps/search", xoDuty)).Single(pump => pump.Curve == chart.CurveNumber);
    Check(hit.OriginalCurve == chart.OriginalNumber && hit.Rpm == chart.Rpm && hit.SourcePage == chart.Page &&
        hit is { ModelSeries: "XO", Stages: 1, Npshr: > 0, Power: > 0, VerificationOnly: true } &&
        Math.Abs(hit.Diameter - diameter) < .05 && Math.Abs(hit.Head - xoDuty.Head) <= .0051 &&
        Math.Abs(hit.Power - xoDuty.Density * 9.81 * xoDuty.Flow * hit.Head / (36000 * hit.Efficiency)) < .001,
        "XO did not evaluate the published trace and derive shaft power.");
    foreach (var xoModel in new[] { "XAO", "XEO", "ZAO", "ZEO" })
    {
        var typed = ((PumpHit[])await Call("pumps/search", xoDuty with { Family = xoModel })).Single(pump => pump.Curve == hit.Curve);
        Check(typed.ModelSeries == ZoCatalog.NormalizeFamily(xoModel) && typed.Diameter == hit.Diameter && typed.Npshr == hit.Npshr,
            "XAO/XEO should keep the curve identity and hydraulics.");
    }
    foreach (var mismatch in new[]
        { xoDuty with { Hz = 110 - chart.Frequency }, xoDuty with { Rpm = chart.Rpm + 1 }, xoDuty with { Clearance = "API" },
          xoDuty with { ViscosityCp = 30 }, xoDuty with { Stages = 2 }, xoDuty with { Npsha = .01 }, xoDuty with { Family = null },
          xoDuty with { Flow = chart.Impellers.Max(trim => trim.Head[^1][0]) + 1 } })
        Check(!((PumpHit[])await Call("pumps/search", mismatch)).Any(pump => pump.Curve == hit.Curve),
            "An XO selection bypassed chart limits.");
    using var pdf = PumpWorkbench.CreateCurvePdf(new(xoDuty, hit.Index, null));
    Check(IsPdf(pdf), "The XO verification result did not export a curve PDF.");
}

Directory.CreateDirectory(directory);
foreach (var (size, number, gapFlow, lowEta, highEta, lowPower, highPower) in new[]
{
    ("80-250", "XO-028", 100d, 55d, 65d, 15d, 17d),
    ("50-200", "XO-017", 50d, 63d, 66d, 10d, 12d),
    ("40-200", "XO-009", 26d, 49d, 55d, 6d, 8d)
})
foreach (var (xoModel, language, units) in new[] { ("XAO", "zh", "metric"), ("XEO", "en", "us") })
{
    var example = new PumpRequest(size == "40-200" ? 13 : 35, size == "40-200" ? 60 : 55,
        Hz: 50, Rpm: 2950, Poles: 2, Family: xoModel, Size: size);
    var match = ((PumpHit[])await Call("pumps/search", example)).Single(hit => hit.Curve == number);
    var (plots, rated, report) = PumpWorkbench.BuildReport(new(example, match.Index, Units: units, ShowPreferredRegion: false));
    LineSeries Trace(int panel, string prefix) => plots[panel].Series.OfType<LineSeries>()
        .Single(series => series.Title.StartsWith(prefix, StringComparison.Ordinal));
    var eta = Trace(0, "Efficiency (%)");
    var power = Trace(2, "Shaft power");
    var head = Trace(0, "Rated D=");
    var npsh = Trace(1, "NPSHr");
    static DataPoint[] Known(LineSeries trace) => trace.Points.Where(point => double.IsFinite(point.X)).ToArray();
    var etaPoints = Known(eta);
    if (number == "XO-009")
        Check(report.BepFlow == null && Math.Abs(etaPoints[0].X - 7.1058) < .001 && Math.Abs(etaPoints[^1].X - 35.2759) < .001 &&
            Math.Abs(etaPoints[0].Y - 30) < .001 && Math.Abs(etaPoints[^1].Y - 54) < .001,
            "The 40-200 full trim plot must reach its outer contour crossings without claiming an unbounded peak as BEP.");
    Check(eta.Points.GetRange(eta.Points.IndexOf(etaPoints[0]), etaPoints.Length).All(point => double.IsFinite(point.X)) &&
        PumpReportMetrics.Interpolate(eta.Points, gapFlow) is double gapEta && gapEta >= lowEta && gapEta <= highEta &&
        PumpReportMetrics.Interpolate(power.Points, gapFlow) is double gapPower && gapPower >= lowPower && gapPower <= highPower,
        $"The {xoModel} {size} efficiency or shaft power plot still has an internal gap or a bad value at {gapFlow} m3/h.");
    Check(rated.Head == match.Head && rated.Efficiency == match.Efficiency && rated.Npshr == match.Npshr &&
        rated.Power == match.Power && new[] { head, eta, npsh, power }
            .Zip(new[] { match.Head, match.Efficiency, match.Npshr, match.Power })
            .All(pair => Math.Abs(PumpReportMetrics.Interpolate(pair.First.Points, example.Flow)!.Value - pair.Second) < 1e-9) &&
        report.PeakPower == Known(power).Max(point => point.Y),
        "Smoothing changed a rated value or produced a peak inconsistent with the power plot.");
    Check(Known(head).Length > 120 && Known(npsh).Length > 120 &&
        Known(power).All(point => Math.Abs(point.Y - example.Density * 9.81 * point.X *
            PumpReportMetrics.Interpolate(head.Points, point.X)!.Value /
            (36000 * PumpReportMetrics.Interpolate(eta.Points, point.X)!.Value)) < 1e-8),
        "The fitted power curve is inconsistent with the fitted head and efficiency.");
    using var examplePdf = PumpWorkbench.CreateCurvePdf(new(example, match.Index, null, Language: language,
        Units: units, ShowPreferredRegion: false));
    Check(IsPdf(examplePdf), "The smooth XO example did not produce a PDF.");
    examplePdf.Content.Position = 0;
    using var sampleFile = File.Create(Path.Combine(directory, examplePdf.Name));
    examplePdf.Content.CopyTo(sampleFile);
}

static (PumpRequest Duty, double Diameter)? XoVerificationDuty(ZoCurve chart)
{
    var trims = chart.Impellers;
    for (int i = trims.Length - 1; i >= 0; i--)
    {
        var upper = trims[i];
        var lower = trims[Math.Max(i - 1, 0)];
        foreach (var fraction in new[] { .5, .75, .25, 1d })
        {
            if (fraction < 1 && upper == lower) continue;
            var first = fraction == 1 ? upper.Head[0][0] : Math.Max(upper.Head[0][0], lower.Head[0][0]);
            var last = fraction == 1 ? upper.Head[^1][0] : Math.Min(upper.Head[^1][0], lower.Head[^1][0]);
            if (first >= last) continue;
            for (int j = 16; j >= 1; j--)
            {
                double flow = first + (last - first) * j / 20;
                double h = PdfTrimCurves.AtFlow(upper.Head, flow)!.Value;
                if (fraction < 1) h = h * fraction + PdfTrimCurves.AtFlow(lower.Head, flow)!.Value * (1 - fraction);
                var input = new HydcalcDuty
                {
                    Flow = flow, Head = h, Density = 1000, ViscosityCst = 1, Hz = chart.Frequency,
                    Poles = chart.Poles, FixedRpm = chart.Rpm, Size = chart.Size, ReviewModelFlow = true
                };
                if (ZoCatalog.Search(input, "XO", null).Any(hit => hit.Curve.CurveNumber == chart.CurveNumber && hit.FlowReview?.Allowed != false))
                    return (new PumpRequest(flow, h, Rpm: chart.Rpm, Hz: chart.Frequency, Poles: chart.Poles,
                        Family: "XO", Stages: 1, Clearance: "Standard", Size: chart.Size),
                        lower.DiameterMm + fraction * (upper.DiameterMm - lower.DiameterMm));
            }
        }
    }
    return null;
}

var bb2 = Bb2Catalog.Records;
const string kbbCurve = "BB2_LO_KBB_380-150x2_316";
const string heldHddCurve = "BB2_LO_HDD_180-440x3_315";
Check(bb2.Count == 51 && bb2.Count(r => r.AvailableForSelection) == 36 &&
    bb2.Count(r => r.Family == "HDD") == 49 && bb2.Count(r => r.Family == "KBB") == 2 &&
    bb2.All(r => r.Series == "XDB") &&
    bb2.Sum(r => r.Traces.Sum(t => t.Segments.Sum(s => s.Length))) == 14440 &&
    Enumerable.Range(1, 51).All(n => bb2.Count(r => r.PreviousCurveNumber == $"BB2_LO_{n}" &&
        r.CurveNumber == $"BB2_LO_{r.Family}_{r.Size}_{266 + n}") == 1),
    "The BB2 rows, trace points, review flags, or XDB curve numbers were lost.");
var bb2Workbench = new PumpWorkbench();
var lowFlowDuty = new PumpRequest(5, 50, Density: 1110, Hz: 50, Poles: 2, Family: "X", ViscosityCp: 1);
var lowFlowHit = bb2Workbench.Search(lowFlowDuty).Single(pump => pump.Curve == "OH_700");
Check(lowFlowHit is { Size: "25-200", Series: "X", Rpm: 2950, MinDiameter: 130, MaxDiameter: 209,
        Diameter: > 184 and < 186, Clearance: "API" } && Math.Abs(lowFlowHit.Head - 50) < 1e-6,
    "The X 25-200 did not match the screenshot's 5 m3/h and 50 m duty.");
var comparisonDuty = lowFlowDuty with { Rpm = 2975 };
var comparisonHit = bb2Workbench.Search(comparisonDuty).Single(pump => pump.Curve == "OH_700");
Check(comparisonHit is { Diameter: > 183 and < 183.5, Npshr: > .335 and < .337 } &&
    Math.Abs(comparisonHit.Head - 50) < 1e-6,
    "X 25-200 trim and NPSHr did not match the HydCalc speed comparison.");
var zReferenceDuty = new PumpRequest(210, 85, Density: 998.2, Hz: 50, Poles: 2,
    Family: "X", XSubtype: "XA", Size: "100-250", Clearance: "API");
var zReference = ((PumpHit[])await Call("pumps/search", zReferenceDuty)).Single();
Check(zReference is { Curve: "OH_673", ModelSeries: "XA", Rpm: 2975, ReferenceSpeedFromRpm: 2950,
        Diameter: > 258.8 and < 258.9, MaxDiameter: 259, Npshr: > 3.73 and < 3.74, MotorKw: 75 } &&
    Math.Abs(zReference.Head - 85) < 1e-6, "X/Z 100-250 did not return the verified 2975 rpm option.");
var explicitZReference = ((PumpHit[])await Call("pumps/search", zReferenceDuty with { Rpm = 2975 })).Single();
Check((zReference with { ReferenceSpeedFromRpm = null }) == explicitZReference,
    "Automatic and explicit 2975 rpm selection must use the same rating.");
Check(((PumpHit[])await Call("pumps/search", zReferenceDuty with { Head = 83 })).Single() is
    { Rpm: 2950, ReferenceSpeedFromRpm: null }, "The selector must keep 2950 rpm when it can meet the duty.");
foreach (var restrictedZDuty in new[] { zReferenceDuty with { Rpm = 2950 }, zReferenceDuty with { Head = 86 },
    zReferenceDuty with { Poles = 4 }, zReferenceDuty with { Npsha = 4 },
    zReferenceDuty with { Size = null }, zReferenceDuty with { Hz = 60 } })
{
    var hits = (PumpHit[])await Call("pumps/search", restrictedZDuty);
    Check(hits.All(hit => hit.ReferenceSpeedFromRpm == null) &&
        (restrictedZDuty.Hz == 60 || hits.All(hit => hit.Curve != "OH_673")),
        "The reference-speed option must not override user or hydraulic constraints.");
}
var zReferencePlot = PumpWorkbench.BuildReport(new(zReferenceDuty, zReference.Index));
Check(zReferencePlot.Pump == zReference && zReferencePlot.Plots[0].Subtitle.Contains("2975 rpm"),
    "The exported curve must use the same reference speed as the selected result.");
using (var zReferencePdf = PumpWorkbench.CreateCurvePdf(new(zReferenceDuty, zReference.Index, null)))
    Check(IsPdf(zReferencePdf) && PdfNamed(zReferencePdf.Name, "Curve_XA100-250_2975RPM_V0"),
        "The reference-speed curve did not export at its selected speed.");
var z80Duty = zReferenceDuty with { Flow = 95, Head = 90, Size = "80-250" };
var z80Hit = ((PumpHit[])await Call("pumps/search", z80Duty)).Single();
Check(z80Hit is { Curve: "OH_727", ModelSeries: "XA", Rpm: 2975, ReferenceSpeedFromRpm: 2950,
        Diameter: > 258.1 and < 258.2, MaxDiameter: 259, Efficiency: > 70 and < 70.3,
        Npshr: > 1.88 and < 1.89, Power: > 33 and < 33.3, MotorKw: 45 } &&
    Math.Abs(z80Hit.Head - 90) < 1e-6, "X/Z 80-250 did not match the HydCalc reference duty.");
Check(((PumpHit[])await Call("pumps/search", z80Duty with { Poles = null })).Single() == z80Hit &&
    ((PumpHit[])await Call("pumps/search", z80Duty with { Head = 88 })).Single() is
        { Rpm: 2950, ReferenceSpeedFromRpm: null }, "X/Z 80-250 should preserve the normal speed when it can make the head.");
foreach (var restrictedZ80 in new[] { z80Duty with { Rpm = 2950 }, z80Duty with { Head = 92 },
    z80Duty with { Npsha = 2 }, z80Duty with { Poles = 4 } })
    Check(((PumpHit[])await Call("pumps/search", restrictedZ80)).Length == 0,
        "The X/Z 80-250 reference speed must not bypass head, fixed speed, motor poles, or NPSH checks.");
using (var z80Pdf = PumpWorkbench.CreateCurvePdf(new(z80Duty, z80Hit.Index, null)))
    Check(IsPdf(z80Pdf) && PdfNamed(z80Pdf.Name, "Curve_XA80-250_2975RPM_V0"),
        "The X/Z 80-250 curve did not export at 2975 rpm.");
var lowFlowReport = JsonSerializer.SerializeToElement(bb2Workbench.Curves(new(lowFlowDuty, lowFlowHit.Index)), json);
Check(lowFlowReport.GetProperty("report").GetProperty("mcsfFlow").GetDouble() is > 4.35 and < 4.5 &&
    !bb2Workbench.Search(lowFlowDuty with { Flow = 4.7 }).Any(pump => pump.Curve == "OH_700") &&
    !bb2Workbench.Search(comparisonDuty with { Flow = 4.7 }).Any(pump => pump.Curve == "OH_700"),
    "X 25-200 selection must follow the plotted minimum flow and retain its safety margin.");
var exactFlowDuty = lowFlowDuty with { Size = "25-200", Flow = 4.7 };
var exactReview = (PumpSearchReview)await Call("pumps/search-review", exactFlowDuty);
var exactFlow = exactReview.Results.Single(pump => pump.Curve == "OH_700");
Check(exactReview.Rejection == null && exactFlow.FlowReview is
    { OutsidePreferred: true, BelowMinimum: false, Allowed: true, MinimumEstimated: false, MinimumStableFlow: > 4.35 and < 4.5 } &&
    exactFlow.FlowReview.PreferredMin > exactFlowDuty.Flow, "Exact X 25-200 did not warn above MCSF and below the preferred range.");
var belowStable = (PumpSearchReview)await Call("pumps/search-review", exactFlowDuty with { Flow = 4 });
Check(belowStable.Results.Length == 0 && belowStable.Rejection is { BelowMinimum: true, MinimumStableFlow: > 4 },
    "An exact model must not be selected below its workbook minimum stable flow.");
Check(((PumpSearchReview)await Call("pumps/search-review", exactFlowDuty with { Npsha = .1 })).Results.Length == 0 &&
    ((PumpSearchReview)await Call("pumps/search-review", exactFlowDuty with { Head = 200 })).Results.Length == 0,
    "Reviewing operating range must not bypass NPSH checks or the head envelope.");
using (var exactPdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = exactFlowDuty, index = exactFlow.Index }, save: true))
    Check(IsPdf(exactPdf), "The valid exact-model curve must still export outside the preferred range.");
const int checkSpeed = 2975;
double speedRatio = (double)checkSpeed / exactFlow.Rpm;
var scaledFlowDuty = exactFlowDuty with
{
    Rpm = checkSpeed, Flow = exactFlowDuty.Flow * speedRatio, Head = exactFlowDuty.Head * speedRatio * speedRatio
};
var speedReview = (PumpSearchReview)await Call("pumps/search-review", scaledFlowDuty);
var speedHit = speedReview.Results.Single(pump => pump.Curve == exactFlow.Curve);
Check(speedHit.Rpm == checkSpeed && speedHit.FlowReview is { OutsidePreferred: true, MinimumStableFlow: double scaledMcsf } &&
    Math.Abs(speedHit.Diameter - exactFlow.Diameter) < .001 &&
    Math.Abs(scaledMcsf - exactFlow.FlowReview!.MinimumStableFlow!.Value * speedRatio) < .001 &&
    Math.Abs(speedHit.Npshr - exactFlow.Npshr * speedRatio * speedRatio) < .001,
    "Exact-model flow limits and performance must use the selected rotation speed.");
var endCurve = HydcalcCatalog.Bundled.Curves.Single(curve => curve.CurveNumber == exactFlow.Curve);
var last = endCurve.Points.Last();
double curveSpeedRatio = checkSpeed / endCurve.Rpm!.Value;
var pastEnd = scaledFlowDuty with { Flow = last.FlowM3h * curveSpeedRatio + .05, Head = last.Head * curveSpeedRatio * curveSpeedRatio };
Check(((PumpSearchReview)await Call("pumps/search-review", pastEnd)).Results.Length == 0,
    "Exact-model selection must not extrapolate past the speed-adjusted curve endpoint.");
var highFlowDuty = new PumpRequest(82, 39, Rpm: 2950, Family: "XC", Size: "50-200");
var highFlowReview = (PumpSearchReview)await Call("pumps/search-review", highFlowDuty);
Check(highFlowReview.Results.Any(pump => pump.Curve == "OH_750" && pump.FlowReview is
        { OutsidePreferred: true, MinimumEstimated: true, PreferredMax: < 82, Allowed: true }) &&
    !((PumpHit[])await Call("pumps/search", highFlowDuty with { Size = null })).Any(pump => pump.Curve == "OH_750"),
    "An exact XC model should warn on high flow without broadening the general search.");
var ratingDuty = new PumpRequest(20, 110, Density: 790, Rpm: 2950, Family: "X", XSubtype: "XA", ViscosityCp: 1);
var originalRating = bb2Workbench.Search(ratingDuty).Single(pump => pump.Curve == "OH_716");
var manualRating = new PumpRatingOverride(Efficiency: 45, Npshr: 1.25);
var adjustedRating = PumpWorkbench.BuildReport(new(ratingDuty, originalRating.Index, RatingOverride: manualRating));
double ratedShaftPower = ratingDuty.Density * 9.81 * ratingDuty.Flow * originalRating.Head / (3600000 * .45);
Check(adjustedRating.Pump is { Efficiency: 45, Npshr: 1.25 } &&
    adjustedRating.Pump.Diameter == originalRating.Diameter && adjustedRating.Pump.Head == originalRating.Head &&
    Math.Abs(adjustedRating.Pump.Power - ratedShaftPower) < 1e-9 &&
    adjustedRating.Pump.MotorKw == 15 && adjustedRating.Pump.RatingOverride == manualRating,
    "Manual rating changed the hydraulic selection or did not recalculate shaft power and motor sizing.");
foreach (var (panel, title, expected) in new[] { (0, "Efficiency (%) (manual)", 45d), (1, "NPSHr", 1.25), (2, "Shaft power", ratedShaftPower) })
{
    var curve = adjustedRating.Plots[panel].Series.OfType<LineSeries>().Single(line => line.Title == title);
    Check(curve.Points.Any(point => Math.Abs(point.X - ratingDuty.Flow) < 1e-9 && Math.Abs(point.Y - expected) < 1e-9),
        "The edited curve missed the manual duty point: " + title);
}
var adjustedUsRating = PumpWorkbench.BuildReport(new(ratingDuty, originalRating.Index, RatingOverride: manualRating, Units: "us"));
Check(adjustedUsRating.Pump == adjustedRating.Pump &&
    adjustedUsRating.Report.HydraulicPower == adjustedRating.Report.HydraulicPower &&
    adjustedUsRating.Report.ShutoffHead == adjustedRating.Report.ShutoffHead,
    "Changing the plot units changed the computed performance.");
var axisTitles = new[] { ("Head (ft)", "Head (m)", 1 / 0.3048), ("NPSHr (ft)", "NPSHr (m)", 1 / 0.3048),
    ("Power (hp)", "Power (kW)", 1.34102209) };
for (int panel = 0; panel < adjustedUsRating.Plots.Length; panel++)
{
    var plot = adjustedUsRating.Plots[panel];
    var bottom = plot.Axes.Single(axis => axis.Position == AxisPosition.Bottom);
    var top = plot.Axes.Single(axis => axis.Position == AxisPosition.Top);
    var left = plot.Axes.Single(axis => axis.Position == AxisPosition.Left);
    var right = plot.Axes.Single(axis => axis.Position == AxisPosition.Right && axis.Key != "Efficiency");
    var (usTitle, metricTitle, factor) = axisTitles[panel];
    Check(bottom.Title == "Flow (US gpm)" && top.Title == "Flow (m³/h)" &&
        bottom.LabelFormatter(0.22712470704 * 100) == "100" && Math.Abs(bottom.Maximum - top.Maximum) < 1e-9 &&
        left.Title == usTitle && right.Title == metricTitle &&
        left.LabelFormatter(100 / factor) == "100" && Math.Abs(left.Maximum - right.Maximum) < 1e-9,
        "The US primary and metric alternate scales do not represent the same curve coordinates.");
    var metric = adjustedRating.Plots[panel];
    var metricBottom = metric.Axes.Single(axis => axis.Position == AxisPosition.Bottom);
    var metricTop = metric.Axes.Single(axis => axis.Position == AxisPosition.Top);
    var metricLeft = metric.Axes.Single(axis => axis.Position == AxisPosition.Left);
    var metricRight = metric.Axes.Single(axis => axis.Position == AxisPosition.Right && axis.Key != "Efficiency");
    Check(metricBottom.Title == "Flow (m³/h)" && metricTop.Title == "Flow (US gpm)" &&
        Math.Abs(metricTop.Maximum * 0.22712470704 - metricBottom.Maximum) < 1e-9 &&
        metricLeft.Title == metricTitle && metricRight.Title == usTitle &&
        Math.Abs(metricRight.Maximum / factor - metricLeft.Maximum) < 1e-9,
        "Reversing the unit display did not move the metric scales back to the left and bottom.");
}
Check(adjustedUsRating.Plots[0].Axes.Single(axis => axis.Key == "Efficiency") is
    { Minimum: 0, Maximum: 100, Position: AxisPosition.Right, PositionTier: 1 },
    "The head chart must keep an independent 0–100% efficiency axis.");
var secondaryDuty = ratingDuty with { SecondaryFlow = 24 };
var secondaryRating = PumpWorkbench.BuildReport(new(secondaryDuty, originalRating.Index, RatingOverride: manualRating, Units: "us"));
var secondMarker = secondaryRating.Plots[0].Series.OfType<ScatterSeries>().Single(series => series.Title == "Duty point 2").Points.Single();
var secondaryRatedLine = secondaryRating.Plots[0].Series.OfType<LineSeries>().Single(line => line.Title.StartsWith("Rated D="));
Check(bb2Workbench.Search(secondaryDuty).Single(pump => pump.Curve == "OH_716") == originalRating &&
    secondaryRating.Pump == adjustedRating.Pump && secondMarker.X == 24 && secondaryRating.Report.SecondaryHead > 0 &&
    secondMarker.Y == secondaryRating.Report.SecondaryHead &&
    secondMarker.Y == PumpReportMetrics.Interpolate(secondaryRatedLine.Points, 24),
    "The second flow must mark the rated curve without changing the selected pump or rating.");
var secondaryOutside = PumpWorkbench.BuildReport(new(secondaryDuty with { SecondaryFlow = 1e6 }, originalRating.Index));
Check(secondaryOutside.Report.SecondaryHead == null &&
    !secondaryOutside.Plots[0].Series.Any(series => series.Title == "Duty point 2"),
    "The secondary point must not be extrapolated beyond the rated curve.");
using (var secondaryPdf = PumpWorkbench.CreateCurvePdf(new(secondaryDuty, originalRating.Index, null, Language: "zh", Units: "us")))
    Check(IsPdf(secondaryPdf), "The secondary point did not export in a Chinese PDF.");
var npshOnly = bb2Workbench.GetSelection(ratingDuty, originalRating.Index, new(Npshr: 1.25));
Check(npshOnly.Power == originalRating.Power && npshOnly.Efficiency == originalRating.Efficiency &&
    bb2Workbench.GetSelection(ratingDuty, originalRating.Index) == originalRating,
    "An NPSHr-only adjustment changed power or the unmodified catalog result.");
var xcRatingDuty = new PumpRequest(10, 25, Family: "XC");
var xcBaseline = bb2Workbench.Search(xcRatingDuty).Single(pump => pump.Curve == "OH_735");
var xcOverride = new PumpRatingOverride(Efficiency: 23, Npshr: 2.5);
var xcMetric = PumpWorkbench.BuildReport(new(xcRatingDuty, xcBaseline.Index, RatingOverride: xcOverride, Units: "metric"));
var xcUs = PumpWorkbench.BuildReport(new(xcRatingDuty, xcBaseline.Index, RatingOverride: xcOverride, Units: "us"));
foreach (var headPlot in new[] { xcMetric.Plots[0], xcUs.Plots[0] })
{
    var bepMarker = headPlot.Series.OfType<ScatterSeries>().Single(s => s.Title == "BEP");
    var efficiencyLine = headPlot.Series.OfType<LineSeries>().Single(s => s.YAxisKey == "Efficiency");
    Check(bepMarker.MarkerFill == OxyColors.Green && bepMarker.MarkerFill == efficiencyLine.Color,
        "The BEP dot and efficiency curve should use the same green.");
}
Check(xcBaseline.MotorKw == 2.2 && xcMetric.Pump is { Efficiency: 23, Npshr: 2.5, MotorKw: 4 } &&
    Math.Abs(xcMetric.Pump.Power - 2.96195652173913) < 1e-8 && xcMetric.Pump == xcUs.Pump &&
    xcMetric.Report.MotorMargin == 25 &&
    xcUs.Plots[2].Axes.Single(axis => axis.Position == AxisPosition.Left).Title == "Power (hp)",
    "XC 32-160 must recalculate shaft and motor power without changing the rating when units switch.");
var npshLimitedDuty = ratingDuty with { Npsha = 2 };
var npshLimitedIndex = bb2Workbench.Search(npshLimitedDuty).Single(pump => pump.Curve == "OH_716").Index;
foreach (var invalid in new[] { new PumpRatingOverride(101), new PumpRatingOverride(0), new PumpRatingOverride(Npshr: -1),
    new PumpRatingOverride(Npshr: 3) })
{
    try
    {
        bb2Workbench.GetSelection(npshLimitedDuty, npshLimitedIndex, invalid);
        throw new InvalidOperationException("An invalid manual rating was accepted.");
    }
    catch (ArgumentException) { }
}
using (var ratedPdf = PumpWorkbench.CreateCurvePdf(new(ratingDuty, originalRating.Index, null, manualRating)))
    Check(ratedPdf.Content.Length > 5000 && ratedPdf.Name.Contains("XA40-315"), "The revised performance PDF did not export.");
var presentationSamples = Path.Combine(directory, "curve-pdf-labels");
Directory.CreateDirectory(presentationSamples);
foreach (var (language, pdfLanguage, title, efficiencyLabel, regionLabel) in new[]
    { ("en", "en", "Pump Performance Curve", "Efficiency (%)", "Preferred region"),
      ("zh", "zh-CN", "泵性能曲线", "效率 (%)", "优选运行区") })
{
    var legend = new PlotModel();
    legend.Series.Add(new LineSeries { Title = "Efficiency (%) (manual)" });
    legend.Series.Add(new AreaSeries { Title = "Preferred region (est.)" });
    new PumpCurvePdfLocale(language).Apply([legend]);
    Check(legend.Series[0].Title == efficiencyLabel && legend.Series[1].Title == regionLabel,
        "The PDF legend must not show the preview's adjustment or estimate notes.");
    using var output = PumpWorkbench.CreateCurvePdf(new(ratingDuty, originalRating.Index, null, manualRating, language));
    using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(output.Content, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
    Check(pdf.PageCount == 1 && pdf.Info.Title == title && pdf.Internals.Catalog.Elements.GetString("/Lang") == pdfLanguage,
        "The localized curve PDF did not preserve its title and language.");
    output.Content.Position = 0;
    using var sample = File.Create(Path.Combine(presentationSamples, $"Adjusted-{language}.pdf"));
    output.Content.CopyTo(sample);
}

var bb2Options = JsonSerializer.SerializeToElement(bb2Workbench.Options(), json);
Check(bb2Options.GetProperty("families").EnumerateArray().Any(f => f.GetString() == "XDB") &&
    bb2Options.GetProperty("families").EnumerateArray().All(f => f.GetString() is not ("HDD" or "KBB")),
    "HDD and KBB must share the XDB selection option.");
var held = JsonSerializer.SerializeToElement(bb2Workbench.Catalog("XDB", heldHddCurve, 1), json);
Check(held.GetProperty("total").GetInt32() == 1 &&
    held.GetProperty("records")[0].GetProperty("id").GetString() == "BB2_LO_49" &&
    !held.GetProperty("records")[0].GetProperty("availableForSelection").GetBoolean(),
    "The partial BB2 sheet is not visible as a review-only curve.");
PumpRequest? bb2Duty = null;
PumpHit? bb2Hit = null;
foreach (var source in bb2.Where(s => s.AvailableForSelection))
{
    double[][] Trace(string quantity, double? diameter = null) => source.Traces.Single(t => t.Quantity == quantity &&
        (diameter == null || t.DiametersMm.SequenceEqual(new[] { diameter.Value }))).Segments.Single();
    double d = source.DiametersMm[^1];
    var head = Trace("head", d);
    var npsh = Trace("npshr");
    var power = Trace("shaft_power", d);
    var efficiency = Trace("efficiency", d);
    var qmin = new[] { head[0][0], npsh[0][0], power[0][0], efficiency[0][0] }.Max();
    var qmax = new[] { head[^1][0], npsh[^1][0], power[^1][0], efficiency[^1][0] }.Min();
    PumpHit? hit = null;
    for (var i = 1; i < 16 && hit == null; i++)
    {
        var flow = qmin + (qmax - qmin) * i / 16;
        var h = PdfTrimCurves.AtFlow(head, flow)!.Value;
        var p = PdfTrimCurves.AtFlow(power, flow)!.Value;
        var e = PdfTrimCurves.AtFlow(efficiency, flow)!.Value;
        var testDuty = new PumpRequest(flow, h, Density: 1100, Rpm: source.Rpm, Family: source.Series, ApiType: "BB2");
        hit = bb2Workbench.Search(testDuty).SingleOrDefault(pump => pump.Curve == source.CurveNumber);
        if (hit == null) continue;
        Check(hit.Series == "XDB" && hit.Family == source.Family && hit.ApiType == "BB2" &&
            hit.OriginalCurve == source.OriginalCurveNumber && hit.Size == source.Size && hit.Stages == source.Stages &&
            hit.Rpm == source.Rpm && Math.Abs(hit.Diameter - d) < 1e-7 && Math.Abs(hit.Power - p * 1.1) < 1e-7 &&
            Math.Abs(hit.Efficiency - e) < 1e-7 && hit.NpshrSource == "pdf-shared" &&
            Math.Abs(hit.Npshr - PdfTrimCurves.AtFlow(npsh, flow)!.Value) < 1e-7,
            $"BB2 curve {source.CurveNumber} did not preserve the source duty point.");
        if (source.CurveNumber == kbbCurve) (bb2Duty, bb2Hit) = (testDuty, hit);
    }
    Check(hit != null, $"BB2 curve {source.CurveNumber} could not be selected at any in-range test duty.");
}
Check(bb2Duty != null && bb2Hit != null, "The published two-stage KBB curve could not be selected.");
var specificBb2Duty = bb2Duty!;
var specificBb2Hit = bb2Hit!;
var bb2Trim = bb2Workbench.Search(new PumpRequest(275, 135, Family: "XDB", ApiType: "BB2"))
    .Single(pump => pump.Curve == kbbCurve);
Check(bb2Trim is { Stages: 2, Rpm: 1475, InterpolatedTrim: true, Diameter: > 437 and < 439,
    Npshr: > 2.1 and < 2.2, Power: > 140 and < 145 } && Math.Abs(bb2Trim.Head - 135) < 1e-7,
    "The two-stage KBB trim did not hit the requested total head.");
bool SelectsKbbCurve(PumpRequest duty) => bb2Workbench.Search(duty).Any(p => p.Curve == kbbCurve);
Check(!SelectsKbbCurve(specificBb2Duty with { Npsha = .1 }) &&
    !SelectsKbbCurve(specificBb2Duty with { ApiType = "OH2" }) &&
    !SelectsKbbCurve(specificBb2Duty with { Rpm = 2950 }) &&
    !SelectsKbbCurve(specificBb2Duty with { ViscosityCp = 50 }),
    "BB2 selection did not enforce NPSH, API type, source speed, or viscosity constraints.");
Check(bb2Workbench.Search(specificBb2Duty with { Stages = 2 }).Any(p => p.Curve == kbbCurve &&
        p.StageLimits == new StageRange(2, 2)) &&
    !SelectsKbbCurve(specificBb2Duty with { Stages = 1 }) &&
    !SelectsKbbCurve(specificBb2Duty with { Clearance = "API" }),
    "A fixed-stage BB2 trace changed its stage count or was used as an API-clearance curve without evidence.");
var bb2Plots = JsonSerializer.SerializeToElement(bb2Workbench.Curves(
    new CurveRequest(specificBb2Duty, specificBb2Hit.Index)), json);
Check(bb2Plots.GetProperty("plots").GetArrayLength() == 3 &&
    bb2Plots.GetProperty("plots")[0].GetString()!.Contains(kbbCurve),
    "The selected BB2 pump did not produce the three performance plots.");
using (var pdf = PumpWorkbench.CreateCurvePdf(new CurvePdfRequest(specificBb2Duty, specificBb2Hit.Index, null)))
    Check(pdf.Content.Length > 5000 && pdf.Name.Contains("XDB380-150x2"), "The selected BB2 pump did not export an XDB PDF.");

var fitModel = new PlotModel();
var fitLine = new LineSeries();
DataPoint[] knots = [new(0, 0), new(4, 9), new(9, 7), DataPoint.Undefined, new(14, 8), new(16, 9), new(17, 12)];
fitLine.Points.AddRange(knots);
fitModel.Series.Add(fitLine);
PlotCurveFit.Apply(fitModel);
Check(fitLine.Points.Count > knots.Length && knots.Where(p => double.IsFinite(p.X)).All(fitLine.Points.Contains) &&
    fitLine.Points.Count(p => double.IsNaN(p.X)) == 1 &&
    !fitLine.Points.Any(p => p.X > 9 && p.X < 14 || p.X <= 9 && (p.Y < 0 || p.Y > 9)),
    "Plot fitting dropped a knot, bridged unavailable data, or introduced a false extremum.");

var digitizedModel = new PlotModel();
var digitized = new LineSeries();
digitized.Points.AddRange(Enumerable.Range(0, 65).Select(q => new DataPoint(q, 1 + q * .02 + (q == 32 ? .3 : 0))));
digitizedModel.Series.Add(digitized);
PlotCurveFit.Apply(digitizedModel, 20.25);
Check(digitized.Points[0] is { X: 0, Y: 1 } && digitized.Points[^1].X == 64 &&
    Math.Abs(digitized.Points[^1].Y - 2.28) < 1e-8 &&
    digitized.Points.Any(p => p.X == 20.25 && Math.Abs(p.Y - 1.405) < 1e-8) &&
    digitized.Points.Where(p => p.X >= 30 && p.X <= 34).Max(p => p.Y) < 1.72,
    "Digitized NPSHr fitting changed the duty or endpoints, or left a raster spike.");

var gapFit = new LineSeries();
var corner = new LineSeries();
corner.Points.AddRange(Enumerable.Range(0, 101).Select(q => new DataPoint(q,
    q <= 50 ? 100 - .1 * q : 95 - .7 * (q - 50))));
PlotCurveFit.FitDigitizedLine(corner, false, 20);
double CornerHead(double q) => PumpReportMetrics.Interpolate(corner.Points, q)!.Value;
Check(corner.Points[0] is { X: 0, Y: 100 } && corner.Points[^1] is { X: 100, Y: 60 } &&
    Math.Abs(CornerHead(20) - 98) < 1e-9 && corner.Points.Zip(corner.Points.Skip(1), (a, b) => a.Y >= b.Y).All(v => v) &&
    Math.Abs((CornerHead(60) - CornerHead(50)) - (CornerHead(50) - CornerHead(40))) < 4,
    "XO fit did not round the slope change, preserve the duty and endpoints, or maintain monotonic head.");
gapFit.Points.AddRange(Enumerable.Range(0, 101).Select(q => q is >= 20 and <= 23 or >= 60 and <= 80
    ? DataPoint.Undefined : new DataPoint(q, 50 + q / 10d)));
PlotCurveFit.FitDigitizedLine(gapFit, true, 35, 83);
Check(gapFit.Points[0] is { X: 0, Y: 50 } && gapFit.Points[^1] is { X: 100, Y: 60 } &&
    gapFit.Points.Contains(new DataPoint(35, 53.5)) && gapFit.Points.Contains(new DataPoint(83, 58.3)) &&
    PumpReportMetrics.Interpolate(gapFit.Points, 22) is > 52 and < 53 &&
    PumpReportMetrics.Interpolate(gapFit.Points, 70) == null,
    "Digitized performance fitting lost endpoints or anchors, or bridged a large unverified interval.");

var catalog = JsonSerializer.SerializeToElement(await Call("pumps/catalog"), json);
var ahlstar = AhlstarCatalog.Bundled;
Check(ahlstar.PageCount == 3991 && ahlstar.Records.Length == 3766 &&
    ahlstar.Records.Select(r => r.Page).Distinct().Count() == ahlstar.Records.Length &&
    catalog.GetProperty("total").GetInt32() == 801 + ahlstar.Records.Length - 1 + bb2.Count +
        SmCatalog.Bundled.Records.Length + RegisteredMultistageCatalog.Records.Count + xo.Count + MsdCatalog.Records.Count(),
    "The combined catalog is incomplete.");
var catalogCurves = HydcalcCatalog.Bundled.Curves;
var registered = RegisteredMultistageCatalog.Records;
Check(registered.Count == 71 && registered.Count(row => row.ApiType == "BB3" && row.AvailableForSelection) == 19 &&
    registered.Count(row => row.ApiType == "BB4" && row.AvailableForSelection) == 40,
    "The register or engineering review flags were lost.");
foreach (var (api, start, count) in new[] { ("BB3", 448, 31), ("BB4", 414, 40) })
{
    var codes = registered.Where(row => row.ApiType == api).Select(row => int.Parse(row.CurveNumber.Split('_')[^1]));
    Check(codes.SequenceEqual(Enumerable.Range(start, count)), api + " numbering did not continue in register order.");
}
var correctedRegisterRow = registered.Single(row => row.CurveNumber == "BB3_LO_SCSK_125-75_454");
Check(correctedRegisterRow.Size == "125-75" && correctedRegisterRow.RegisterCode == "BB3_LO_SCSK_125-7" &&
    correctedRegisterRow.StageLimits.SequenceEqual(new[] { 3, 12 }) &&
    correctedRegisterRow.ReferenceStages == null && !correctedRegisterRow.AvailableForSelection,
    "The confirmed correction lost provenance or bypassed the stage-basis blocker.");
Check(registered.Where(row => row.ApiType == "BB3").All(row => row.Size == row.SourceSize),
    "The confirmed BB3 size corrections still disagree with the drawings.");
var nativeBb3 = catalogCurves.Where(curve => PumpFamilyPolicy.GetApiTypeLabel(curve.Family) == "BB3").ToArray();
var loBb3 = registered.Where(row => row.ApiType == "BB3").ToArray();
Check(nativeBb3.Length == 34 && nativeBb3.All(curve => curve.Series == "XDA") &&
    loBb3.Length == 31 && loBb3.All(curve => curve.ApplicableSeries.SequenceEqual(new[] { "XDA" })),
    "All BB3 source records must publish under XDA.");
var msdSheets = MsdCatalog.Records.ToArray();
var totalXda = nativeBb3.Length + loBb3.Length + msdSheets.Length;
var xdaLibrary = Enumerable.Range(1, (totalXda + 29) / 30).SelectMany(page =>
    JsonSerializer.SerializeToElement(bb2Workbench.Catalog("XDA", null, page), json)
        .GetProperty("records").EnumerateArray()).ToDictionary(row => row.GetProperty("curveNumber").GetString()!);
Check(xdaLibrary.Count == totalXda &&
    msdSheets.All(sheet => xdaLibrary[sheet.CurveNumber].GetProperty("family").GetString() == sheet.Family &&
        xdaLibrary[sheet.CurveNumber].GetProperty("originalCurveNumber").GetString() == sheet.OriginalNumber &&
        xdaLibrary[sheet.CurveNumber].GetProperty("availableForSelection").GetBoolean() == sheet.Available) &&
    nativeBb3.All(curve => xdaLibrary[curve.CurveNumber].GetProperty("size").GetString() == curve.Size &&
        xdaLibrary[curve.CurveNumber].GetProperty("originalCurveNumber").GetString() == curve.OriginalCurveNumber) &&
    loBb3.All(curve => xdaLibrary[curve.CurveNumber].GetProperty("size").GetString() == curve.SourceSize &&
        xdaLibrary[curve.CurveNumber].GetProperty("originalCurveNumber").GetString() == curve.OriginalCurveNumber &&
        xdaLibrary[curve.CurveNumber].GetProperty("availableForSelection").GetBoolean() == curve.AvailableForSelection),
    "The XDA library lost a source size, original number, or selection hold.");
Check(loBb3.Where(curve => curve.AvailableForSelection && curve.MaxTrimHeadDropPercent == 0).All(curve =>
    xdaLibrary[curve.CurveNumber].GetProperty("issues").EnumerateArray()
        .Any(issue => issue.GetString()!.StartsWith("Water selection only", StringComparison.Ordinal))),
    "Water-only LO BB3 records must disclose their viscosity restriction in the library.");
foreach (var (code, size, selectable) in new[]
{
    ("BB3_LO_SCSK_520-120_472", "520-120", false), ("BB3_LO_SCSK_1000-220_477", "1000-220", false),
    ("BB3_LO_SCSK_1200-200_478", "1200-200", true)
})
{
    var correctedSizeRow = registered.Single(row => row.CurveNumber == code);
    Check(correctedSizeRow.Size == size && correctedSizeRow.AvailableForSelection == selectable,
        "The corrected BB3 row has an incorrect size or review status: " + code);
}
var correctedLibrary = JsonSerializer.SerializeToElement(bb2Workbench.Catalog("XDA", correctedRegisterRow.CurveNumber, 1), json);
Check(correctedLibrary.GetProperty("records")[0].GetProperty("issues").EnumerateArray()
        .Any(issue => issue.GetString()!.Contains("3-12", StringComparison.Ordinal)),
    "The confirmed operating stage limits are not visible in the curve library.");
foreach (var series in new[] { "XMC", "XMD", "XMR" })
{
    var list = JsonSerializer.SerializeToElement(bb2Workbench.Catalog(series, "BB4_LO_", 1), json);
    Check(list.GetProperty("total").GetInt32() == 40 &&
        list.GetProperty("records")[0].GetProperty("series").GetString() == "XMC / XMD / XMR",
        "The applicable series filters did not expose the same 40 drawings.");
}
var nativeXmr = JsonSerializer.SerializeToElement(bb2Workbench.Catalog("XMR", "BB5_", 1), json);
Check(nativeXmr.GetProperty("total").GetInt32() > 0, "The native BB5 XMR records were lost.");
foreach (var record in registered.Where(row => row.AvailableForSelection))
{
    var diameter = record.DiametersMm[^1];
    double[][] Trace(string quantity) => record.Traces.Single(t => t.Quantity == quantity &&
        t.DiametersMm.SequenceEqual(new[] { diameter })).Segments.Single();
    var head = Trace("head");
    var npsh = Trace("npshr");
    var power = Trace("shaft_power");
    double min = new[] { head[0][0], npsh[0][0], power[0][0], record.MinimumFlowM3h ?? 0 }.Max();
    double max = new[] { head[^1][0], npsh[^1][0], power[^1][0] }.Min();
    var stages = record.StageLimits[0];
    bool matched = false;
    for (int i = 1; i < 16 && !matched; i++)
    {
        var flow = min + (max - min) * i / 16;
        var dutyAtDrawing = new HydcalcDuty { Flow = flow, Head = PdfTrimCurves.AtFlow(head, flow)!.Value * stages,
            FixedRpm = record.Rpm, Density = 1100, Stages = stages };
        var hits = RegisteredMultistageCatalog.Search(dutyAtDrawing, null, record.ApiType)
            .Where(hit => hit.HydraulicLabel == record.CurveNumber).ToArray();
        if (hits.Length == 0) continue;
        matched = true;
        Check(hits.Select(hit => hit.Curve.Series).SequenceEqual(record.PumpTypes) && hits.All(hit =>
            hit.StageLimits == new StageRange(stages, record.StageLimits[1]) && hit.DiameterRatio == 1 &&
            Math.Abs(hit.Head - dutyAtDrawing.Head) < 1e-7 &&
            Math.Abs(hit.Npshr - PdfTrimCurves.AtFlow(npsh, flow)!.Value) < 1e-7 &&
            Math.Abs(hit.PowerKw - stages * 1.1 * PdfTrimCurves.AtFlow(power, flow)!.Value) < 1e-7),
            "Registered stage or hydraulic data did not reproduce " + record.CurveNumber);
        if (record.ApiType == "BB4")
        {
            var shared = RegisteredMultistageCatalog.Search(dutyAtDrawing, "XMR", "BB5")
                .Single(hit => hit.HydraulicLabel == record.CurveNumber);
            var baseline = hits[0];
            Check(shared.Curve.Series == "XMR" && shared.PdfReference.SharedHydraulicApiType == "BB4" &&
                shared.OriginalHydraulicLabel == record.OriginalCurveNumber && shared.StageLimits == baseline.StageLimits &&
                shared.DiameterRatio == baseline.DiameterRatio && shared.Head == baseline.Head &&
                shared.Npshr == baseline.Npshr && shared.Efficiency == baseline.Efficiency && shared.PowerKw == baseline.PowerKw,
                "The XMR calculation did not match the BB4 source for " + record.CurveNumber);
        }
        else if (record.Size == "1200-200")
        {
            var xdaDuty = new PumpRequest(flow, dutyAtDrawing.Head, Density: dutyAtDrawing.Density,
                Rpm: record.Rpm, Family: "XDA", ApiType: "BB3", Stages: stages, Size: record.SourceSize);
            var result = bb2Workbench.Search(xdaDuty).Single(hit => hit.Curve == record.CurveNumber);
            using var pdf = PumpWorkbench.CreateCurvePdf(new(xdaDuty, result.Index, null));
            Check(result.ModelSeries == "XDA" && result.Size == record.SourceSize &&
                result.OriginalCurve == record.OriginalCurveNumber &&
                pdf.Name.Contains("XDA" + record.SourceSize) && IsPdf(pdf),
                "The selectable BB3 LO curve did not use XDA and its source size in the PDF.");
        }
    }
    Check(matched, "No in-range test duty matched " + record.CurveNumber);
}
const string bb4Code = "BB4_LO_M15-35_GSG_415";
var registeredDuty = new PumpRequest(22.674876, 102.444, Rpm: 2980, Family: "XMD", ApiType: "BB4", Stages: 3);
var registeredHit = ((PumpHit[])await Call("pumps/search", registeredDuty)).Single(hit => hit.Curve == bb4Code);
Check(registeredHit is { Series: "XMD", Diameter: 175, Stages: 3, Rpm: 2980 } &&
    registeredHit.StageLimits == new StageRange(3, 15) &&
    bb2Workbench.Search(registeredDuty with { Family = "XMC" }).Any(hit => hit.Curve == bb4Code && hit.Series == "XMC"),
    "The shared BB4 trace is not available under both model series.");
foreach (var excluded in new[] { registeredDuty with { Stages = 2, Head = 68.2958 },
    registeredDuty with { Rpm = 2950 }, registeredDuty with { Head = 1 }, registeredDuty with { Npsha = 0.5 },
    registeredDuty with { Clearance = "API" } })
    Check(!bb2Workbench.Search(excluded).Any(hit => hit.Curve == bb4Code), "A BB4 search exceeded the published basis.");
var registeredPlots = JsonSerializer.SerializeToElement(await Call("pumps/curves",
    new { duty = registeredDuty, index = registeredHit.Index }), json);
Check(registeredPlots.GetProperty("plots")[0].GetString()!.Contains("published max impeller") &&
    registeredPlots.GetProperty("report").GetProperty("mcsfFlow").GetDouble() == 6.5,
    "The BB4 plot/report omitted the published minimum flow or trim restriction.");
using (var registeredPdf = (WorkbenchDownload)await Call("pumps/export-pdf",
    new { duty = registeredDuty, index = registeredHit.Index }, save: true))
    Check(registeredPdf.Name.Contains("XMDM15-35_GSG") && registeredPdf.Content.Length > 5000,
        "The registered BB4 curve did not export under its selected alias.");
var sharedDuty = registeredDuty with { Family = "XMR", ApiType = "BB5" };
var sharedHit = ((PumpHit[])await Call("pumps/search", sharedDuty)).Single(hit => hit.Curve == bb4Code);
Check(sharedHit is { Series: "XMR", ApiType: "BB5", SharedHydraulicApiType: "BB4", Suction: "Single" } &&
    sharedHit.Diameter == registeredHit.Diameter && sharedHit.OriginalCurve == registeredHit.OriginalCurve &&
    sharedHit.MotorKw == registeredHit.MotorKw,
    "The XMR workbench result did not preserve the source and classify it under BB5.");
foreach (var excluded in new[] { sharedDuty with { ApiType = "BB4" }, sharedDuty with { Stages = 2 },
    sharedDuty with { Rpm = 2950 }, sharedDuty with { Npsha = 0.5 }, sharedDuty with { Head = 1 },
    sharedDuty with { Clearance = "API" }, sharedDuty with { ViscosityCp = 8 } })
    Check(!bb2Workbench.Search(excluded).Any(hit => hit.Curve == bb4Code), "XMR accepted a duty outside the shared curve's basis.");
var sharedPlots = JsonSerializer.SerializeToElement(await Call("pumps/curves",
    new { duty = sharedDuty, index = sharedHit.Index }), json);
Check(sharedPlots.GetProperty("plots")[0].GetString()!.Contains("Shared BB4 hydraulics") &&
    sharedPlots.GetProperty("plots")[1].GetString()!.Contains("Shared hydraulic trace") &&
    sharedPlots.GetProperty("report").GetProperty("mcsfFlow").GetDouble() == 6.5,
    "The shared hydraulic basis or published MCSF was omitted from the report.");
using (var sharedPdf = (WorkbenchDownload)await Call("pumps/export-pdf",
    new { duty = sharedDuty, index = sharedHit.Index }, save: true))
    Check(sharedPdf.Name.Contains("XMRM15-35_GSG") && sharedPdf.Content.Length > 5000,
        "The shared LO curve did not export under the XMR model.");

const string loDutyCurve = "BB4_LO_M150-120_GSQ_430";
foreach (var (head, diameter) in new[] { (550d, 291.4758309788), (610d, 304.7607409304) })
{
    var loDuty = new PumpRequest(150, head, Stages: 5, ApiType: "BB4");
    var bb4Hits = bb2Workbench.Search(loDuty).Where(hit => hit.Curve == loDutyCurve).OrderBy(hit => hit.Series).ToArray();
    var bb5Duty = loDuty with { ApiType = "BB5" };
    var xmr = bb2Workbench.Search(bb5Duty).Single(hit => hit.Curve == loDutyCurve);
    Check(bb4Hits.Select(hit => hit.Series).SequenceEqual(new[] { "XMC", "XMD" }) &&
        bb4Hits.Append(xmr).All(hit => hit.TrimPerformanceEstimated && hit.Rpm == 2980 &&
            Math.Abs(hit.Diameter - diameter) < .001 && Math.Abs(hit.Head - head) < 1e-6 &&
            hit.Npshr >= 5.1034 && hit.Power == xmr.Power && hit.Efficiency == xmr.Efficiency &&
            hit.Suction == "Single" && hit.FirstStageCurve == null && hit.LaterStageCurve == null),
        "The screenshot duty did not produce the expected single-suction BB4/BB5 trim.");
    Check(new[] { loDuty, bb5Duty }.All(duty =>
            bb2Workbench.Search(duty with { FirstStageSuction = "Double" }).All(hit =>
                hit.Suction == "Double" && hit.FirstStageCurve != null && !hit.Curve.StartsWith("BB4_LO_", StringComparison.Ordinal))),
        "Requesting double suction returned a single-suction LO selection or an unverified pairing.");
    Check(!bb2Workbench.Search(bb5Duty with { Npsha = xmr.Npshr }).Any(hit => hit.Curve == loDutyCurve),
        "The LO trim bypassed its NPSH margin.");
    var rated = JsonSerializer.SerializeToElement(await Call("pumps/curves",
        new { duty = bb5Duty, index = xmr.Index }), json);
    Check(rated.GetProperty("plots")[0].GetString()!.Contains("estimated trim") &&
        rated.GetProperty("plots")[1].GetString()!.Contains("Trim estimate") &&
        rated.GetProperty("plots")[2].GetString()!.Contains("Trim estimate"), "Missing LO trim labels on plots.");
}

Check(catalogCurves.Count(curve => curve.IsFirstStageOnly && curve.Family is "MC" or "MD" or "GSG") == 19,
    "The source first-stage classifications changed.");
var firstStageLibrary = JsonSerializer.SerializeToElement(bb2Workbench.Catalog("XMR", "BB5_280", 1), json);
Check(firstStageLibrary.GetProperty("records")[0].GetProperty("issues").EnumerateArray()
    .Any(note => note.GetString()!.Contains("First stage only")), "The native intake curve is not identified in the library.");
foreach (var api in new[] { "BB4", "BB5" })
    Check(bb2Workbench.Search(new PumpRequest(150, 610, ApiType: api)).All(hit =>
        hit.Curve != "BB5_280" && hit.LaterStageCurve != "BB5_280" &&
        (hit.FirstStageCurve == null || !hit.Curve.StartsWith("BB4_LO_", StringComparison.Ordinal))),
        "A first-stage-only curve became a main hydraulic, or an unconfirmed LO pairing was selected.");

foreach (var (singleDuty, firstCode, laterCode) in new[]
{
    (new PumpRequest(150, 610, Rpm: 2950, Stages: 7, Family: "XMR", ApiType: "BB5"), "BB5_280", "BB5_276"),
    (new PumpRequest(200, 550, Rpm: 2950, Stages: 5, Family: "XMC", ApiType: "BB4"), "BB5_272", "BB4_388"),
    (new PumpRequest(200, 550, Rpm: 2950, Stages: 5, Family: "XMD", ApiType: "BB4"), "BB5_272", "BB4_388")
})
{
    var defaults = bb2Workbench.Search(singleDuty);
    Check(defaults.Length > 0 && defaults.All(hit => hit.Suction == "Single") &&
        defaults.SequenceEqual(bb2Workbench.Search(singleDuty with { FirstStageSuction = "Single" })),
        "A BB4/BB5 duty returned double suction without an explicit request.");
    var pairedDuty = singleDuty with { FirstStageSuction = "Double" };
    var optInResults = (PumpHit[])await Call("pumps/search", pairedDuty);
    Check(optInResults.All(hit => hit.Suction == "Double" && hit.FirstStageCurve != null),
        "Double-suction mode returned a selection without a distinct double-suction inlet.");
    var mixed = optInResults.Single(hit => hit.FirstStageCurve == firstCode && hit.LaterStageCurve == laterCode);
    Check(mixed.ImpellerArrangement == (pairedDuty.ApiType == "BB5" ? "In-line only" : null),
        "The GSG in-line restriction is not reflected in the selection.");
    var first = catalogCurves.Single(curve => curve.CurveNumber == firstCode);
    var later = catalogCurves.Single(curve => curve.CurveNumber == laterCode);
    var sizing = new HydcalcSizingOptions();
    double h1, e1, n1, h2, e2, n2;
    var firstOk = HydcalcSizing.TryEvaluate(first, null, 1, mixed.Rpm, 1, pairedDuty.Flow, sizing, out h1, out e1, out n1);
    var laterOk = HydcalcSizing.TryEvaluate(later, null, 1, mixed.Rpm, mixed.Diameter / mixed.MaxDiameter,
        pairedDuty.Flow, sizing, out h2, out e2, out n2);
    var head = h1 + (mixed.Stages - 1) * h2;
    var power = pairedDuty.Density * 9.81 * pairedDuty.Flow / 3600000 *
        (h1 / (e1 / 100) + (mixed.Stages - 1) * h2 / (e2 / 100));
    Check(firstOk && laterOk && mixed is { Suction: "Double", FirstStageDiameterMm: 250 } &&
        mixed.Diameter < mixed.MaxDiameter && Math.Abs(mixed.Head - head) < 1e-7 &&
        Math.Abs(mixed.Power - power) < 1e-7 && Math.Abs(mixed.Npshr - n1) < 1e-7 && Math.Abs(n1 - n2) > .01,
        "The mixed-stage result did not sum the stages at one duty or use first-stage NPSHr.");
    Check(!bb2Workbench.Search(pairedDuty with { Npsha = n1 }).Any(hit => hit.FirstStageCurve == firstCode && hit.LaterStageCurve == laterCode) &&
        bb2Workbench.Search(pairedDuty with { Npsha = n1 * 1.15 + .01 }).Any(hit => hit.FirstStageCurve == firstCode && hit.LaterStageCurve == laterCode),
        "Mixed-stage NPSH screening ignored the first-stage suction margin.");

    if (pairedDuty.ApiType == "BB5")
    {
        const double testFirstRatio = .96, testLaterRatio = .98;
        double testFirstHead, testLaterHead, solved;
        // Reuse a variable-trim trace as a numerical fixture, without registering it as a first stage.
        var validFirst = HydcalcSizing.TryHead(later, null, 1, mixed.Rpm, testFirstRatio, pairedDuty.Flow, out testFirstHead);
        var validLater = HydcalcSizing.TryHead(later, null, 1, mixed.Rpm, testLaterRatio, pairedDuty.Flow, out testLaterHead);
        var total = testFirstHead + (mixed.Stages - 1) * testLaterHead;
        var minimum = HydcalcSizing.MinimumTrimRatio(later, later, testFirstRatio);
        Check(validFirst && validLater && HydcalcSizing.TryDiameter(later, later, mixed.Stages, mixed.Rpm,
            pairedDuty.Flow, total, minimum, out solved, firstStageRatio: testFirstRatio) &&
            Math.Abs(solved - testLaterRatio) < 1e-7, "The two variable diameters were not solved independently at the same flow.");
    }
}

var sm = SmCatalog.Bundled;
Check(sm.Records.Length == 57 && sm.Records.Count(record => record.AvailableForSelection) == 9 &&
    sm.Records.Select(record => record.SourcePage).SequenceEqual(Enumerable.Range(2, 57)) &&
    sm.Records.All(record => record.CurveNumber == $"SM_{record.Size}_{record.SourcePage+617}"),
    "The SM page index, trace status or XDC numbering changed.");
var smRows = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=XDC&query=SM_"), json);
Check(smRows.GetProperty("total").GetInt32() == 57 &&
    smRows.GetProperty("records")[0].GetProperty("originalCurveNumber").GetString() == "D 1600.01.01/1",
    "The XDC library did not preserve the new and original SM numbers.");
var smPending = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=SM&query=SM_152-320_622"), json);
Check(smPending.GetProperty("total").GetInt32() == 1 &&
    !smPending.GetProperty("records")[0].GetProperty("availableForSelection").GetBoolean(),
    "A header-only SM record is not marked for review.");
foreach (var record in sm.Records.Where(record => record.AvailableForSelection))
{
    var impeller = record.Impellers[^1];
    PumpHit? hit = null;
    for (int i = 1; i <= 15 && hit == null; i++)
    {
        var flow = impeller.Npshr[0][0] + i / 16d * (impeller.Npshr[^1][0] - impeller.Npshr[0][0]);
        if (PdfTrimCurves.AtFlow(impeller.Head, flow) is not double head ||
            PdfTrimCurves.AtFlow(impeller.Power, flow) is not double power) continue;
        hit = bb2Workbench.Search(new PumpRequest(flow, head, Rpm: record.Rpm, Family: "XDC", ApiType: "BB1"))
            .SingleOrDefault(p => p.Curve == record.CurveNumber);
        if (hit != null)
            Check(hit is { Family: "SM", Series: "XDC", ApiType: "BB1", Stages: 1, Suction: "Double" } &&
                hit.StageLimits == new StageRange(1, 1) && hit.OriginalCurve == record.OriginalCurveNumber &&
                hit.Rpm == record.Rpm && Math.Abs(hit.Head - head) < 1e-7 && Math.Abs(hit.Power - power) < 1e-7 &&
                Math.Abs(hit.Npshr - PdfTrimCurves.AtFlow(impeller.Npshr, flow)!.Value) < 1e-7,
                $"SM {record.CurveNumber} did not reproduce the metric trace.");
    }
    Check(hit != null, $"No in-range test duty matched SM {record.CurveNumber}.");
}
var smDuty = new PumpRequest(200, 75, Rpm: 2950, Family: "XDC", ApiType: "BB1");
var smHit = ((PumpHit[])await Call("pumps/search", smDuty)).Single(p => p.Curve == "SM_126-250_619");
Check(smHit.Diameter is > 240 and < 250 && smHit.Npshr is > 3 and < 8 && smHit.NpshrSource == "interpolated" &&
    bb2Workbench.Search(smDuty with { Family = "SM", Rpm = 2980 }).Length == 0 &&
    bb2Workbench.Search(smDuty with { Family = "SM", Stages = 2 }).Length == 0 &&
    bb2Workbench.Search(smDuty with { Family = "SM", Clearance = "API" }).Length == 0 &&
    bb2Workbench.Search(smDuty with { Family = "SM", Npsha = 0.5 }).Length == 0,
    "SM trim, NPSH coverage, stage, speed or unknown-clearance filters are incorrect.");
var smPlots = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = smDuty, index = smHit.Index }), json);
Check(smPlots.GetProperty("plots").GetArrayLength() == 3 &&
    smPlots.GetProperty("plots")[0].GetString()!.Contains(smHit.Curve), "SM plots did not use the new curve number.");
using (var smPdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = smDuty, index = smHit.Index }, save: true))
    Check(smPdf.Content.Length > 5000 && smPdf.Name.Contains("XDC126-250"), "The SM curve did not export under XDC.");
Check(catalogCurves.All(curve => (curve.CurveNumber != curve.Name || curve.Name == "K50551") &&
        curve.OriginalCurveNumber != curve.Name) &&
    catalogCurves.Select(curve => curve.CurveNumber).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 801,
    "A curve is missing a unique new number or its original number.");
var options = JsonSerializer.SerializeToElement(await Call("pumps/options"), json);
Check(options.GetProperty("families").EnumerateArray().Select(value => value.GetString()).SequenceEqual(
    new[] { "A", "APP", "EPP", "NPP", "OHH", "WPP", "X", "XAO", "XC", "XDA", "XDB", "XDC", "XEO", "XMB", "XMC", "XMD", "XMR", "XO", "XTT" }),
    "Selection filters are not using the current pump series.");
var sizesByFamily = options.GetProperty("sizes");
var eligibleBb3Sizes = nativeBb3.Where(curve => curve.AvailableForSelection && !curve.IsFirstStageOnly).Select(curve => curve.Size)
    .Concat(loBb3.Where(curve => curve.AvailableForSelection).Select(curve => curve.SourceSize))
    .Concat(msdSheets.Where(sheet => sheet.Available).Select(sheet => sheet.Size)).ToHashSet(StringComparer.OrdinalIgnoreCase);
Check(eligibleBb3Sizes.SetEquals(sizesByFamily.GetProperty("XDA").EnumerateArray().Select(value => value.GetString()!)),
    "The XDA model dropdown must list the selectable original sizes from all sources.");
foreach (var (series, size) in new[] { ("A", "23-40"), ("APP", "33-100"), ("X", "25-200"), ("XC", "50-200") })
    Check(sizesByFamily.GetProperty(series).EnumerateArray().Any(value => value.GetString() == size),
        "Missing selectable size " + series + " " + size);
var ahlstarCurve = catalogCurves.Single(curve => curve.Name == "K50551");
var mbDuty = new PumpRequest(30, 50, Rpm: 1480, Family: "XMB", ApiType: "BB4");
var mbStandard = (PumpHit[])await Call("pumps/search", mbDuty with { Clearance = "Standard" });
var mbApi = (PumpHit[])await Call("pumps/search", mbDuty with { Clearance = "API" });
Check(mbStandard.Length > 0 && mbStandard.All(p => p.Clearance == "Standard") &&
    mbApi.Length > 0 && mbApi.All(p => p.Clearance == "API") &&
    mbStandard.Any(p => p.Size == "50-180" && p.OriginalCurve.Contains("4243.11.11/1") &&
        p.StageLimits == new StageRange(2, 15)) &&
    mbApi.Any(p => p.Size == "50-180" && p.OriginalCurve.Contains("4243.11.51/01")),
    "MB 50-180 did not use the linked source hydraulic for the requested clearance.");
var mbCurve = catalogCurves.Single(c => c.Name == "4243.11.11/1");
var mbBep = HydcalcSizing.Bep(mbCurve);
foreach (var (rpm, maximumStages) in new[] { (2950, 15), (3300, 10) })
{
    var flow = mbBep.FlowM3h * rpm / mbCurve.Rpm!.Value;
    var head = mbBep.Head * maximumStages * Math.Pow(rpm / mbCurve.Rpm.Value, 2);
    var stageDuty = new PumpRequest(flow, head, Rpm: rpm, Family: "XMB", Stages: maximumStages, Clearance: "Standard");
    Check(bb2Workbench.Search(stageDuty).Any(p => p.Size == "50-180" && p.StageLimits == new StageRange(2, maximumStages) &&
            p.Stages == maximumStages) &&
        !bb2Workbench.Search(stageDuty with { Stages = maximumStages + 1 }).Any(p => p.Size == "50-180") &&
        !bb2Workbench.Search(stageDuty with { Stages = 1 }).Any(p => p.Family == "MB"),
        $"MB 50-180 did not enforce the stage range at {rpm} rpm.");
}
foreach (var invalid in new[] { mbDuty with { Clearance = "Hot" }, mbDuty with { Clearance = "Other" }, mbDuty with { Stages = 0 } })
{
    try { await Call("pumps/search", invalid); throw new InvalidOperationException("An unavailable clearance or invalid stage count was accepted."); }
    catch (ArgumentException e) { Check(e.Message.Contains(invalid.Clearance == "Hot" ? "Hot" : invalid.Clearance == null ? "级数" : "间隙"), "Selection did not explain the invalid filter."); }
}
var msdLibrary = JsonSerializer.SerializeToElement(bb2Workbench.Catalog("MSDD", "MD-188.0", 1), json);
Check(msdLibrary.GetProperty("total").GetInt32() == 1 &&
    msdLibrary.GetProperty("records")[0].GetProperty("series").GetString() == "XDA",
    "The original MSD-DD curve was not retained under XDA.");
foreach (var (family, size, suction, stages) in new[] {
    ("MSD", "14x16x26A", "Single", 2), ("MSD-D", "10x10x14.5A", "Double", 3) })
{
    var source = catalogCurves.Single(c => c.Family == family && c.Size == size);
    var bep = HydcalcSizing.Bep(source);
    var selected = new PumpRequest(bep.FlowM3h, bep.Head * stages, Rpm: (int)Math.Round(source.Rpm!.Value),
        Family: "XDA", ApiType: "BB3", Stages: stages, Clearance: "API", Size: size);
    var hit = bb2Workbench.Search(selected).FirstOrDefault(p => p.Size == size && p.Curve == source.CurveNumber);
    Check(hit != null && hit.ModelSeries == "XDA" && hit.Suction == suction && hit.Family == family &&
        hit.OriginalCurve == source.OriginalCurveNumber, $"The {family} source curve lost its identity under XDA.");
    var chart = JsonSerializer.SerializeToElement(bb2Workbench.Curves(new(selected, hit!.Index)), json);
    Check(chart.GetProperty("printPlots")[0].GetString()!.Contains("XDA " + size),
        "The performance curve title did not preserve the original XDA size.");
    using var pdf = PumpWorkbench.CreateCurvePdf(new CurvePdfRequest(selected, hit.Index, null));
    Check(pdf.Name.Contains("XDA" + size) && IsPdf(pdf), "The native BB3 PDF did not use XDA and the source size.");
}
Check(ahlstarCurve.Family == "A" && ahlstarCurve.Size == "23-40" && ahlstarCurve.Points.Count == 40 &&
    ahlstarCurve.Issues.Count == 0 && HydcalcCatalog.Bundled.LinkedProperties(ahlstarCurve).Single().Field(0) == "A",
    "The A23-40 curve or hydraulic link is incomplete.");
const double bb3Flow = 430 * 0.22712470704;
const double bb3Head = 3003.2 * 0.3048;
var corrected418 = PdfTrimCurves.For("BB3_418");
Check(corrected418 is { Rpm: 2960, ReferenceStages: 1, SourceCurveNumber: "MSD2-818.435-51-11-00" } &&
    corrected418.Impellers.Select(impeller => impeller.DiameterMm).SequenceEqual(new double[] { 298, 285, 270, 255, 239 }) &&
    PdfTrimCurves.AtFlow(corrected418.Impellers[0].Head, bb3Flow) is > 121.05 and < 121.08 &&
    PdfTrimCurves.AtFlow(corrected418.Impellers[^1].Head, bb3Flow) is > 65.04 and < 65.08,
    "BB3_418 head traces did not match the five-diameter 2960 rpm source.");
var bb3418Duty = new PumpRequest(bb3Flow, bb3Head, Rpm: 2960, Family: "XDA",
    ApiType: "BB3", Stages: 11, Size: "3x6x11.75A");
var bb3418Hit = bb2Workbench.Search(bb3418Duty).Single(hit => hit.Curve == "BB3_418");
Check(bb3418Hit is { SourceRpm: 2960, StageLimits: { Minimum: 10, Maximum: 14 },
        MinDiameter: 239, MaxDiameter: 298, Diameter: > 259.8 and < 259.9,
        NpshrSource: "pdf-shared", Npshr: > 3.07 and < 3.09, Power: > 359 and < 363 } &&
    Math.Abs(bb3418Hit.Head - bb3Head) < 1e-7 &&
    !bb2Workbench.Search(bb3418Duty with { Stages = 9 }).Any(hit => hit.Curve == "BB3_418"),
    "BB3_418 did not scale head/power by stage while keeping the shared NPSHr.");
using (var correctedPdf = PumpWorkbench.CreateCurvePdf(new(bb3418Duty, bb3418Hit.Index, null, Units: "us")))
    Check(IsPdf(correctedPdf), "The corrected BB3_418 curve did not export.");
var lo453 = registered.Single(row => row.CurveNumber == "BB3_LO_SCSK_100-70_453");
var lo453Duty = bb3418Duty with { Rpm = lo453.Rpm, Size = lo453.SourceSize };
var lo453Max = lo453.Traces.Single(trace => trace.Quantity == "head" && trace.DiametersMm.SequenceEqual(new[] { 260d }));
var loHead = PdfTrimCurves.AtFlow(lo453Max.Segments.Single(), bb3Flow)!.Value * lo453Duty.Stages!.Value;
var lo453TrimDuty = lo453Duty with { Stages = 12 };
var lo453Trim = bb2Workbench.Search(lo453TrimDuty).Single(hit => hit.Curve == lo453.CurveNumber);
var nearFullTrim = bb2Workbench.Search(lo453Duty).Single(hit => hit.Curve == lo453.CurveNumber);
double HeadAt(double diameter) => PdfTrimCurves.AtFlow(lo453.Traces.Single(trace => trace.Quantity == "head" &&
    trace.DiametersMm.SequenceEqual(new[] { diameter })).Segments.Single(), bb3Flow)!.Value;
double RawHead(PumpHit hit)
{
    double lower = lo453.DiametersMm.Last(diameter => diameter <= hit.Diameter);
    double upper = lo453.DiametersMm.First(diameter => diameter >= hit.Diameter);
    return (lower == upper ? HeadAt(lower) :
        HeadAt(lower) + (HeadAt(upper) - HeadAt(lower)) * (hit.Diameter - lower) / (upper - lower)) * hit.Stages;
}
bool MeetsVariableAllowance(PumpHit hit) => hit.TrimHeadAllowancePercent is > 0 and <= 5 and var allowance &&
    Math.Abs(allowance - 5 * (260 - hit.Diameter) / (260 - 221)) < 1e-8 &&
    Math.Abs(hit.Head - RawHead(hit) * (1 - allowance / 100)) < 1e-7;
double[][] FullTrace(string quantity) => lo453.Traces.Single(trace => trace.Quantity == quantity &&
    trace.DiametersMm.SequenceEqual(new[] { 260d })).Segments.Single();
double equivalentLoFlow = bb3Flow * 260 / lo453Trim.Diameter;
double FullValue(string quantity) => Math.Max(PdfTrimCurves.AtFlow(FullTrace(quantity), bb3Flow)!.Value,
    PdfTrimCurves.AtFlow(FullTrace(quantity), equivalentLoFlow)!.Value);
Check(loHead is > 933.30 and < 933.32 && lo453Trim is
        { Stages: 12, Diameter: > 221 and < 260, Rpm: 2950, TrimPerformanceEstimated: true } &&
    nearFullTrim is { Stages: 11, Diameter: > 247 and < 260 } &&
    MeetsVariableAllowance(lo453Trim) && MeetsVariableAllowance(nearFullTrim) &&
    nearFullTrim.TrimHeadAllowancePercent < lo453Trim.TrimHeadAllowancePercent &&
    Math.Abs(nearFullTrim.Head - bb3Head) < 1e-7 &&
    Math.Abs(lo453Trim.Head - bb3Head) < 1e-7 &&
    Math.Abs(lo453Trim.Power - 12 * FullValue("shaft_power")) < 1e-7 &&
    Math.Abs(lo453Trim.Npshr - FullValue("npshr")) < 1e-7 &&
    !bb2Workbench.Search(lo453TrimDuty with { Npsha = 3.5 }).Any(hit => hit.Curve == lo453.CurveNumber) &&
    !bb2Workbench.Search(lo453TrimDuty with { Flow = 121 }).Any(hit => hit.Curve == lo453.CurveNumber) &&
    bb2Workbench.Search(lo453Duty with { Head = loHead }).Any(hit =>
        hit.Curve == lo453.CurveNumber && hit.Diameter == 260 && hit.TrimHeadAllowancePercent == null &&
        !hit.TrimPerformanceEstimated),
    "LO 100-70 did not solve the variable trim allowance or preserve the duty and full-impeller limits.");
Check(lo453.StageLimits.SequenceEqual(new[] { 3, 12 }), "LO 100-70 must advertise the approved range.");
const double deepTrimFlow = 70;
var minimumHeadTrace = lo453.Traces.Single(trace => trace.Quantity == "head" && trace.DiametersMm.SequenceEqual(new[] { 221d }));
var deepTrimDuty = lo453TrimDuty with
{
    Flow = deepTrimFlow,
    Head = PdfTrimCurves.AtFlow(minimumHeadTrace.Segments.Single(), deepTrimFlow)!.Value * 12 * .95
};
Check(bb2Workbench.Search(deepTrimDuty).Any(hit => hit.Curve == lo453.CurveNumber &&
    hit is { Diameter: 221, TrimHeadAllowancePercent: 5 } && Math.Abs(hit.Head - deepTrimDuty.Head) < 1e-7),
    "LO 100-70 must permit the bounded 5% allowance at the minimum diameter.");
foreach (int stages in new[] { 2, 3, 12, 13, 14 })
{
    var stagedDuty = lo453Duty with { Stages = stages, Head = stages * HeadAt(260) * .98 };
    var hits = bb2Workbench.Search(stagedDuty).Where(hit => hit.Curve == lo453.CurveNumber).ToArray();
    Check(stages is < 3 or > 12 ? hits.Length == 0 : hits.Length == 1 && hits[0] is
        { StageLimits: { Minimum: 3, Maximum: 12 } } && MeetsVariableAllowance(hits[0]) &&
        Math.Abs(hits[0].Head - stagedDuty.Head) < 1e-7, "Incorrect LO 100-70 result at stage count " + stages);
}
Check(registered.Where(row => row.ApiType == "BB3" && row.SupportsTrimEstimates)
    .Select(row => row.CurveNumber).SequenceEqual(new[] { lo453.CurveNumber }),
    "The 100-70 trim policy changed other LO BB3 curves.");
var loCharts = JsonSerializer.SerializeToElement(bb2Workbench.Curves(new(lo453TrimDuty, lo453Trim.Index, Units: "us")), json);
Check(loCharts.GetProperty("plots")[0].GetString()!.Contains(
        $"{lo453Trim.TrimHeadAllowancePercent:0.#}% trim head allowance"),
    "The LO 100-70 head plot did not identify the actual trim allowance.");
foreach (var language in new[] { "en", "zh" })
{
    using var loPdf = PumpWorkbench.CreateCurvePdf(new(lo453TrimDuty, lo453Trim.Index, null, Language: language, Units: "us"));
    Check(IsPdf(loPdf), $"The LO 100-70 trim did not export in {language}.");
    loPdf.Content.Position = 0;
    using var sample = File.Create(Path.Combine(presentationSamples, $"Trimmed-{language}.pdf"));
    loPdf.Content.CopyTo(sample);
}
var viscous10070Duty = lo453Duty with { Stages = 12, Density = 900, ViscosityCp = 36 };
var viscous10070 = bb2Workbench.Search(viscous10070Duty).Single(hit => hit.Curve == lo453.CurveNumber);
var water10070 = bb2Workbench.Search(viscous10070Duty with { ViscosityCp = null }).Single(hit => hit.Curve == lo453.CurveNumber);
var viscous10070Chart = PumpWorkbench.BuildReport(new(viscous10070Duty, viscous10070.Index, Units: "us"));
Check(viscous10070 is { Stages: 12, StageLimits: { Minimum: 3, Maximum: 12 }, TrimHeadAllowancePercent: > 0 and <= 5 } &&
    viscous10070.Diameter > water10070.Diameter && viscous10070.Efficiency < water10070.Efficiency &&
    viscous10070.Power > water10070.Power && viscous10070.Npshr > water10070.Npshr &&
    Math.Abs(viscous10070.Head - bb3Head) < 1e-6 && viscous10070Chart.Report.ViscosityCst == 40 &&
    viscous10070Chart.Report.ViscosityFactors is [< 1, < 1, < 1, > 1],
    "XDA 100-70 viscosity must affect the selection and all rated performance estimates.");
foreach (var (panel, title, value) in new[]
{
    (0, "Rated D=", viscous10070.Head), (1, "NPSHr", viscous10070.Npshr), (2, "Shaft power", viscous10070.Power)
})
{
    var line = viscous10070Chart.Plots[panel].Series.OfType<LineSeries>()
        .Single(series => series.Title.StartsWith(title, StringComparison.Ordinal));
    Check(Math.Abs(PumpReportMetrics.Interpolate(line.Points, bb3Flow)!.Value - value) < 1e-6,
        "The XDA plot does not pass through the viscosity-corrected duty point: " + title);
}
var threeStageDuty = viscous10070Duty with { Stages = 3, Head = viscous10070Duty.Head * 3 / 12 };
var threeStage = bb2Workbench.Search(threeStageDuty).Single(hit => hit.Curve == lo453.CurveNumber);
Check(Math.Abs(threeStage.Diameter - viscous10070.Diameter) < 1e-6 &&
    Math.Abs(threeStage.Npshr - viscous10070.Npshr) < 1e-7 &&
    Math.Abs(threeStage.Power * 12 / 3 - viscous10070.Power) < 1e-6,
    "The XDA viscosity factors must use head per stage, without scaling NPSHr by stages.");
foreach (var invalid in new[] { viscous10070Duty with { Stages = 11 }, viscous10070Duty with { Flow = 121 },
    viscous10070Duty with { Stages = 13 }, viscous10070Duty with { Npsha = viscous10070.Npshr - .1 } })
    Check(!bb2Workbench.Search(invalid).Any(hit => hit.Curve == lo453.CurveNumber),
        "Viscosity must not bypass the XDA head, flow, stage, or NPSHa limits.");
var viscous418Duty = bb3418Duty with { Density = 900, ViscosityCp = 36 };
var viscous418 = bb2Workbench.Search(viscous418Duty).Single(hit => hit.Curve == "BB3_418");
Check(Math.Abs(viscous418.Head - bb3Head) < 1e-6 && viscous418.Diameter > bb3418Hit.Diameter &&
    PumpWorkbench.BuildReport(new(viscous418Duty, viscous418.Index)).Report.ViscosityFactors is [< 1, < 1, < 1, > 1],
    "The documented BB3_418 per-stage curve did not apply its viscosity correction.");
var aDuty = new PumpRequest(30, 150, Family: "A");
foreach (var (family, curve, size, rpm, flow, head) in new[]
{
    ("APP", "K14130", "53-200", 985, 450d, 35d),
    ("A", "K18490", "33-100", 1470, 144d, 50d),
    ("APP", "K13847", "33-100", 1470, 144d, 45d),
    ("EPP", "K15296", "52-350", 1190, 1600d, 30d),
    ("NPP", "K15413", "31-100", 1770, 200d, 20d),
    ("WPP", "K15587", "32-80", 860, 60d, 10d),
    ("A", "K61117", "71-300", 740, 1729.7145204, 26.4343742),
    ("APP", "K14131", "53-250", 980, 653.3678402, 27.4266908),
    ("EPP", "K15299", "53-200", 1180, 518.8260708, 43.1931465),
    ("NPP", "K15414", "32-80", 1770, 161.0763753, 30.8543089),
    ("WPP", "K15588", "32-100", 860, 81.2031069, 7.2313368),
    ("A", "K18649", "10-32", 2905, 10.9044531, 15.8974026)
})
{
    var importDuty = new PumpRequest(flow, head, Rpm: rpm, Family: family);
    var hits = (PumpHit[])await Call("pumps/search", importDuty);
    var hit = hits.Single(p => p.Curve == curve);
    Check(hit is { InterpolatedTrim: true, Efficiency: > 0 and < 100, Npshr: > 0, Power: > 0 } &&
        hit.Curve == curve && hit.OriginalCurve == curve && hit.Series == family && hit.Size == size &&
        hit.Rpm == rpm && hit.SourcePage is > 0 && Math.Abs(hit.Head - head) < 1e-7,
        "The verified AHLSTAR path did not work for " + family);
    var chart = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = importDuty, index = hit.Index }), json);
    Check(chart.GetProperty("printPlots")[0].GetString()!.Contains(curve), "The original AHLSTAR curve number is missing from the plot.");
    using var pdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = importDuty, index = hit.Index }, save: true);
    Check(IsPdf(pdf) && PdfNamed(pdf.Name, $"Curve_{family}{size}_{rpm}RPM_V0"), "The AHLSTAR report did not preserve the pump size.");
    Check(((PumpHit[])await Call("pumps/search", importDuty with { Rpm = rpm + 10 })).All(p => p.Curve != curve),
        "A bulk import incorrectly allowed an unpublished speed.");
}
Check(AhlstarCatalog.VerifiedTraces.Count > 750 &&
    AhlstarCatalog.VerifiedTraces.Select(curve => curve.Page).Distinct().Count() == AhlstarCatalog.VerifiedTraces.Count &&
    AhlstarCatalog.VerifiedTraces.All(curve => curve.Impellers.Count(i => i.Npshr.Length > 0) >= 2),
    "The calibrated bulk AHLSTAR traces are missing or have invalid source-page links.");
var a33 = AhlstarCatalog.VerifiedTraces.Single(curve => curve.CurveNumber == "K18490");
var app33 = AhlstarCatalog.VerifiedTraces.Single(curve => curve.CurveNumber == "K13847");
Check(a33.Page == 56 && app33.Page == 1066 &&
    a33.Impellers.Select(i => i.DiameterMm).SequenceEqual(new double[] { 400, 380, 360, 340, 320 }) &&
    app33.Impellers.Select(i => i.DiameterMm).SequenceEqual(new double[] { 400, 370, 340, 330 }) &&
    a33.Impellers.Where(i => i.Npshr.Length > 0).Select(i => i.DiameterMm).SequenceEqual(new double[] { 400, 360, 320 }) &&
    app33.Impellers.Where(i => i.Npshr.Length > 0 && !i.NpshrAffinitySourceDiameterMm.HasValue)
        .Select(i => i.DiameterMm).SequenceEqual(new double[] { 400, 370, 340 }),
    "The reviewed A33-100 and APP33-100 traces lost their published diameter coverage.");
var a33Duty = new PumpRequest(144, 50, Rpm: 1470, Family: "A");
var app33Duty = new PumpRequest(144, 45, Rpm: 1470, Family: "APP");
var a33Hit = ((PumpHit[])await Call("pumps/search", a33Duty)).Single(pump => pump.Curve == "K18490");
var app33Hit = ((PumpHit[])await Call("pumps/search", app33Duty)).Single(pump => pump.Curve == "K13847");
foreach (var (baseDuty, size, curve) in new[]
{
    (new PumpRequest(42, 150, Rpm: 2980, Family: "A"), "23-40", "K50551"),
    (a33Duty, "33-100", "K18490"), (app33Duty, "33-100", "K13847")
})
{
    var filtered = baseDuty with { Size = size };
    var waterHit = ((PumpHit[])await Call("pumps/search", filtered)).Single(pump => pump.Curve == curve);
    var correctedDuty = filtered with { ViscosityCp = 20 };
    var hits = (PumpHit[])await Call("pumps/search", correctedDuty);
    var correctedHit = hits.Single(pump => pump.Curve == curve);
    Check(hits.All(pump => pump.Size == size && pump.Family == baseDuty.Family) &&
        Math.Abs(correctedHit.Head - baseDuty.Head) < .005 && correctedHit.Efficiency < waterHit.Efficiency &&
        correctedHit.Power > waterHit.Power && correctedHit.Npshr > 0, "Size filter or PDF viscosity selection failed for " + curve);
    var plots = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = correctedDuty, index = correctedHit.Index }), json);
    var factors = plots.GetProperty("report").GetProperty("viscosityFactors");
    Check(factors[0].GetDouble() < 1 && factors[1].GetDouble() < 1 && factors[2].GetDouble() < 1 &&
        factors[3].GetDouble() > 1 && plots.GetProperty("printPlots")[1].GetString()!.Contains("Estimated for viscosity"),
        "The chart and report did not use the viscosity correction for " + curve);
    using var pdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = correctedDuty, index = correctedHit.Index }, save: true);
    Check(IsPdf(pdf) && pdf.Name.Contains(baseDuty.Family + size), "Viscous PDF export lost the selected pump size.");
    Check(((PumpHit[])await Call("pumps/search", correctedDuty with { Size = "not-a-size" })).Length == 0,
        "The pump size selector silently widened the search.");
}
Check(a33Hit is { Diameter: > 369.8 and < 370.2, Npshr: > 1.47 and < 1.52, NpshrSource: "interpolated" } &&
    app33Hit is { Diameter: > 385.8 and < 386.4, Npshr: > 1.63 and < 1.67, NpshrSource: "interpolated" },
    "The 33-100 rated samples disagree with their source axes or impeller traces.");
var app330 = app33.Impellers.Single(i => i.DiameterMm == 330);
var app340 = app33.Impellers.Single(i => i.DiameterMm == 340);
const double ratio330 = 330d / 340;
var app330Duty = app33Duty with { Head = PdfTrimCurves.AtFlow(app330.Head, 144)!.Value };
var app330Hit = ((PumpHit[])await Call("pumps/search", app330Duty)).Single(pump => pump.Curve == "K13847");
double affinity = Math.Max(PdfTrimCurves.AtFlow(app340.Npshr, 144)!.Value,
    PdfTrimCurves.AtFlow(app340.Npshr, 144 / ratio330)!.Value * ratio330 * ratio330);
Check(app330.NpshrAffinitySourceDiameterMm == 340 && app330Hit.Diameter == 330 &&
    Math.Abs(app330Hit.Npshr - affinity) < .002 && app330Hit.NpshrSource == PdfTrimCurves.AffinityEstimatedNpshr &&
    Math.Abs(app330Hit.Power - PdfTrimCurves.AtFlow(app330.Power, 144)!.Value) < 1e-7,
    "APP33-100 330 mm must retain published power and identify its estimated NPSHr.");
var app330Chart = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = app330Duty, index = app330Hit.Index }), json);
Check(app330Chart.GetProperty("printPlots")[1].GetString()!.Contains("Affinity estimate"),
    "The report curve did not warn about estimated NPSHr.");
using (var app330Pdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = app330Duty, index = app330Hit.Index }, save: true))
    Check(IsPdf(app330Pdf) && PdfNamed(app330Pdf.Name, "Curve_APP33-100_1470RPM_V0"), "The estimated APP trim did not export.");

var sourceShape = new HydcalcCurve();
int available33100Trims = 0;
foreach (var (trimDuty33, curve33) in new[] { (a33Duty, a33), (app33Duty, app33) })
{
    var catalog33 = AhlstarCatalog.Bundled.Records.Single(row => row.Page == curve33.Page);
    foreach (double diameter in catalog33.TrimDiametersMm)
    {
        var sample = curve33.Sample(sourceShape, trimDuty33.Rpm!.Value, diameter, trimDuty33.Flow);
        var hits = (PumpHit[])await Call("pumps/search", trimDuty33 with { Head = sample.Head!.Value });
        string? expectedSource = curve33 == app33 && diameter < 340 ? PdfTrimCurves.AffinityEstimatedNpshr : sample.NpshrSource;
        Check(hits.Any(pump => pump.Curve == curve33.CurveNumber && Math.Abs(pump.Diameter - diameter) < 1e-6 &&
            pump.NpshrSource == expectedSource), $"{catalog33.Family} 33-100 {diameter} mm cannot be selected.");
        available33100Trims++;
    }
}
Check(available33100Trims == 48, "The 33-100 selection check must cover every listed trim.");
Check(!((PumpHit[])await Call("pumps/search", app330Duty with { Flow = 30, Head = PdfTrimCurves.AtFlow(app330.Head, 30)!.Value }))
        .Any(pump => pump.Curve == "K13847") &&
    !((PumpHit[])await Call("pumps/search", app330Duty with { Npsha = 2.4 })).Any(pump => pump.Curve == "K13847") &&
    !((PumpHit[])await Call("pumps/search", a33Duty with { Npsha = 1.1 })).Any(pump => pump.Curve == "K18490") &&
    !((PumpHit[])await Call("pumps/search", a33Duty with { Family = "APP" })).Any(pump => pump.Curve == "K18490") &&
    !((PumpHit[])await Call("pumps/search", app33Duty with { Family = "A" })).Any(pump => pump.Curve == "K13847"),
    "A 33-100 curve was used outside its verified NPSHr data or under the wrong family.");
var bulkRows = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=A&query=K61117"), json);
Check(bulkRows.GetProperty("records").EnumerateArray().Any(row =>
    row.GetProperty("availableForSelection").GetBoolean() &&
    row.GetProperty("source").GetProperty("page").GetInt32() == 321 &&
    row.GetProperty("tracedDiametersMm").GetArrayLength() == 5),
    "The three-panel A71-300 legacy curve was not linked to the original sheet.");
var scanned = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=A&query=K18649"), json);
Check(scanned.GetProperty("records").EnumerateArray().Any(row =>
    row.GetProperty("availableForSelection").GetBoolean() && row.GetProperty("points").GetInt32() > 200 &&
    row.GetProperty("source").GetProperty("page").GetInt32() == 5 &&
    row.GetProperty("tracedDiametersMm").GetArrayLength() == 5),
    "The OCR chart was not linked to its original sheet and five extracted impellers.");
var documentOnly = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=APP&query=K14401"), json);
var documented = documentOnly.GetProperty("records").EnumerateArray().First();
Check(!documented.GetProperty("availableForSelection").GetBoolean() &&
    documented.GetProperty("source").GetProperty("minRpm").GetInt32() == 600 &&
    documented.GetProperty("source").GetProperty("maxRpm").GetInt32() == 1500,
    "An unreviewed variable-speed chart lost its source range or was enabled for selection.");
var aSelection = ((PumpHit[])await Call("pumps/search", aDuty)).Single();
Check(aSelection is { Curve: "K50551", Rpm: 2980, SourceRpm: 2950, Diameter: > 308.78 and < 308.79,
    MinDiameter: 210, MaxDiameter: 330, Efficiency: > 33.98 and < 34, Power: > 36.07 and < 36.08, MotorKw: 45,
    Npshr: > 1.55 and < 1.60, InterpolatedTrim: true, NpshrSource: "interpolated-with-reference" } &&
    Math.Abs(aSelection.Head - 150) < 1e-8, "A23-40 did not solve the duty on the digitized PDF curves.");
foreach (var noMatch in new[] { aDuty with { Rpm = 2950 }, aDuty with { Head = 175 },
    aDuty with { Flow = 90 }, aDuty with { Poles = 4 }, aDuty with { Npsha = 1 },
    aDuty with { ViscosityCp = 20, Npsha = 1 }, aDuty with { ViscosityCp = 3000 } })
    Check(((PumpHit[])await Call("pumps/search", noMatch)).Length == 0,
        "A23-40 must respect the stored speed, trace limits, NPSH margin and applicable liquid conditions.");
var aPlots = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = aDuty, index = 0 }), json);
var aHeadPlot = aPlots.GetProperty("printPlots")[0].GetString()!;
Check(aHeadPlot.Contains("K50551") && aHeadPlot.Contains("Rated D=308.8 mm") &&
    aHeadPlot.Contains("Minimum D=210 mm") && aHeadPlot.Contains("Maximum D=330 mm") &&
    aHeadPlot.Contains("interpolated trim") &&
    aPlots.GetProperty("printPlots")[1].GetString()!.Contains("Estimated; verify with manufacturer") &&
    aPlots.GetProperty("report").GetProperty("mcsfFlow").ValueKind == JsonValueKind.Null &&
    aPlots.GetProperty("report").GetProperty("shutoffHead").ValueKind == JsonValueKind.Null,
    "A23-40 must identify the estimated data and omit unverified shutoff and MCSF values.");
using (var aPdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = aDuty, index = 0 }, save: true))
    Check(IsPdf(aPdf) && PdfNamed(aPdf.Name, "Curve_A23-40_2980RPM_V0"), "A23-40 curve PDF export failed.");
var screenshotDuty = new PumpRequest(42, 150, Rpm: 2980, Family: "A");
var screenshot = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = screenshotDuty, index = 0 }), json);
Check(Math.Abs(screenshot.GetProperty("pump").GetProperty("npshr").GetDouble() - 1.87303648) < 1e-7 &&
    Math.Abs(screenshot.GetProperty("report").GetProperty("nss").GetDouble() - 9991.823796) < 1e-5,
    "Smoothing changed hydraulic selection or report values at 42 m3/h and 150 m.");
var trimDuty = new PumpRequest(30, 150, Rpm: 2980, Family: "A");
var trim = ((PumpTrimPreview[])await Call("pumps/trim-preview", trimDuty)).Single();
Check(trim.Curve == "K50551" && trim.Rpm == 2980 && trim.SourceRpm == 2950 && trim.SourcePage == 21 &&
    trim.RequestedHead == 150 && trim.Plots.Length == 3 &&
    trim.Points.Select(point => point.Diameter).SequenceEqual(new[] { 330d, 315d, 280d, 245d, 210d }),
    "The A23-40 trim preview does not show the five listed diameters.");
Check(trim.Points[0] is { Head: > 174.42 and < 174.44, NpshrSource: "supplied-reference" } &&
    trim.Points[1] is { Head: > 156.66 and < 156.68, Efficiency: > 33.65 and < 33.68,
        Npshr: > 1.55 and < 1.60, NpshrSource: "interpolated-with-reference" } &&
    trim.Points[2] is { Head: > 119.10 and < 119.12, NpshrSource: "pdf" } &&
    trim.Points[3] is { Head: > 86.97 and < 87.00, NpshrSource: "interpolated" } &&
    trim.Points[4] is { Head: > 58.83 and < 58.86, NpshrSource: "pdf" },
    "PDF-based trim comparison data or source labels are wrong.");
Check(trim.Points.All(point => point.Samples.Count(sample => sample.HeadM.HasValue) >= 40 &&
    point.Samples.Any(sample => sample.EfficiencyPercent.HasValue) &&
    point.Samples.Any(sample => sample.NpshrM.HasValue)), "The comparison did not create complete trace datasets.");
var sourceSpeed = ((PumpTrimPreview[])await Call("pumps/trim-preview", trimDuty with { Rpm = 2950 })).Single();
Check(sourceSpeed.Points[1].Head is > 153.36 and < 153.39, "The 2950 rpm preview did not retain the PDF head.");
var reflow = ((PumpTrimPreview[])await Call("pumps/trim-preview", trimDuty with { Flow = 70 })).Single();
Check(reflow.Points.Take(2).All(point => point.Head > 0) && reflow.Points.Skip(2).All(point => point.Head == null),
    "The trim comparison extrapolated outside the scaled curve flow range.");
var exact = ((PumpHit[])await Call("pumps/search", trimDuty with { Head = trim.Points[1].Head!.Value })).Single();
Check(Math.Abs(exact.Diameter - 315) < 1e-8 && !exact.InterpolatedTrim,
    "An exact published diameter was not distinguished from a trim estimate.");
Check(((PumpTrimPreview[])await Call("pumps/trim-preview", trimDuty with { Rpm = 2900 })).Length == 0,
    "A head estimate was shown at an unsupported speed.");
var viscousTrim = ((PumpTrimPreview[])await Call("pumps/trim-preview", trimDuty with { ViscosityCp = 20 })).Single();
Check(viscousTrim.Points[0].Head < trim.Points[0].Head && viscousTrim.Points[0].Efficiency < trim.Points[0].Efficiency,
    "The A23-40 trim preview did not apply the viscosity correction.");
using (var file = (WorkbenchDownload)await Call("pumps/export-trim-data", trimDuty, save: true))
using (var data = await JsonDocument.ParseAsync(file.Content))
    Check(file.Name == "Impeller_Trim_Curves.json" && data.RootElement.GetProperty("curves")[0]
        .GetProperty("impellers")[4].GetProperty("samples").GetArrayLength() >= 40,
        "Download is missing the digitized impeller curves.");
var xSubtypes = new[] { "XA", "XE", "XF", "XZX", "XGP" };
Check(options.GetProperty("xSubtypes").EnumerateArray().Select(value => value.GetString()).SequenceEqual(xSubtypes),
    "The X subtype list is incomplete.");
var xDuty = new PumpRequest(35, 55, Family: "X");
var genericX = (PumpHit[])await Call("pumps/search", xDuty);
var xIndex = genericX.First(hit => hit.Size == "50-200").Index;
foreach (var subtype in xSubtypes)
{
    var variant = (PumpHit[])await Call("pumps/search", xDuty with { XSubtype = subtype });
    // The 2950 rpm chart lists XA/XE/XF, not the legacy XZX/XGP model labels.
    var expected = genericX.Select(hit => subtype is "XZX" or "XGP"
        ? hit with { XSubtype = subtype, ChartModels = null, ChartPage = null }
        : hit with { XSubtype = subtype });
    Check(variant.All(hit => hit.ModelSeries == subtype) && variant.SequenceEqual(expected),
        subtype + " changed the hydraulic results or attributed them to the wrong chart.");
}
foreach (var invalid in new[] { xDuty with { XSubtype = "unknown" },
    xDuty with { Family = "XC", XSubtype = "XA" }, xDuty with { Family = null, XSubtype = "XA" } })
{
    try
    {
        await Call("pumps/search", invalid);
        throw new InvalidOperationException("An invalid X subtype selection was accepted.");
    }
    catch (ArgumentException) { }
}
var variantDuty = xDuty with { XSubtype = " xgp " };
var variantCurves = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = variantDuty, index = xIndex }), json);
Check(variantCurves.GetProperty("printPlots")[0].GetString()!.Contains("XGP 50-200"),
    "The printable plot omitted the X subtype.");
using (var variantPdf = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = variantDuty, index = xIndex }, save: true))
    Check(IsPdf(variantPdf) && PdfNamed(variantPdf.Name, "Curve_XGP50-200_2950RPM_V0"), "The curve PDF filename omitted the X subtype.");
Check(((string[])await Submit("pump-models", new { duty = variantDuty, index = xIndex })).Contains("ZE50-2200"),
    "An X subtype must use the original ZTools hydraulic-model mapping.");
var unavailable = new Dictionary<string, int> { ["BKC"] = 42, ["CAP8"] = 71, ["HZZ"] = 14, ["MSE"] = 7 };
Check(catalogCurves.Count(curve => !curve.AvailableForSelection) == 134 &&
    catalogCurves.Sum(curve => curve.Points.Count) == 32040, "The retained catalog or its point count changed.");
foreach (var (family, count) in unavailable)
{
    var retained = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=" + family), json);
    Check(retained.GetProperty("total").GetInt32() == count &&
        retained.GetProperty("records").EnumerateArray().All(record =>
            record.GetProperty("series").GetString() == family && !record.GetProperty("availableForSelection").GetBoolean()),
        family + " must remain in the library under its original name only.");
    Check(((PumpHit[])await Call("pumps/search", new PumpRequest(35, 55, Family: family))).Length == 0,
        family + " must not be available for selection.");
}
var grouped = JsonSerializer.SerializeToElement(await Call("pumps/catalog?family=XDB"), json);
Check(grouped.GetProperty("total").GetInt32() == 204, "The XDB series must include the 51 HDD/KBB drawings.");
foreach (var query in new[] { "bb2_1", "BBT_2x4x13-1_B_BBT 01-1", "BBT 01-1" })
{
    var matches = JsonSerializer.SerializeToElement(await Call("pumps/catalog?query=" + Uri.EscapeDataString(query)), json);
    Check(matches.GetProperty("records").EnumerateArray().Any(record =>
        record.GetProperty("id").GetString() == "1" &&
        record.GetProperty("curveNumber").GetString() == "BB2_1" &&
        record.GetProperty("originalCurveNumber").GetString() == "BBT_2x4x13-1_B_BBT 01-1"),
        "Catalog did not find the original curve using " + query);
}

var duty = new PumpRequest(35, 55, Family: "XC");
var results = (PumpHit[])await Call("pumps/search", duty);
var pump = results.First(item => item.Size == "50-200");
Check(pump.Series == "XC" && pump.Family == "CZ" && pump.Curve == "OH_750" &&
    pump.OriginalCurve == "CZ_50-200_B_CZ50-200/2", "Selected pump lost its series or curve numbers.");
var legacy = (PumpHit[])await Call("pumps/search", duty with { Family = "CZ" });
Check(legacy.SequenceEqual(results), "The source family no longer resolves existing selections.");
var allPumps = (PumpHit[])await Call("pumps/search", duty with { Family = null });
Check(allPumps.All(pump => !unavailable.ContainsKey(pump.Family)), "An unavailable series appeared in unfiltered selection.");
var water = (PumpHit[])await Call("pumps/search", duty with { ViscosityCp = 1 });
Check(water.SequenceEqual(results), "Water-viscosity selections regressed.");
foreach (var invalid in new[] { 0.0, -1, 3001 })
{
    try
    {
        await Call("pumps/search", duty with { ViscosityCp = invalid });
        throw new InvalidOperationException("Invalid viscosity was accepted.");
    }
    catch (ArgumentException) { }
}

// Metric benchmark from ANSI/HI 9.6.7-2021, Section 9.6.7.4.5.
var reference = new HydcalcCurve { Header = ["", "", "", "", "volute", "", ".2", ".16", "49.166666666666664"] };
reference.Metadata["TrimInfo"] = "BIT;0;0;0;0;0;0;0;0";
reference.Points.AddRange(new[]
{
    new HydcalcPoint { FlowM3h = 66, Head = 87.3, Efficiency = 60.2, Npshr = 2.55 },
    new HydcalcPoint { FlowM3h = 88, Head = 83, Efficiency = 66, Npshr = 3.1 },
    new HydcalcPoint { FlowM3h = 110, Head = 77, Efficiency = 68, Npshr = 4.15 },
    new HydcalcPoint { FlowM3h = 132, Head = 69.7, Efficiency = 66, Npshr = 6.25 }
});
Check(HydcalcSizing.TryEvaluate(reference, null, 2, 2950, 1, 103.2, new HydcalcSizingOptions(),
    out var referenceHead, out var referenceEfficiency, out var referenceNpsh, 120), "HI reference point failed.");
Check(Math.Abs(referenceHead / 2 - 72.2) < .15 && Math.Abs(referenceEfficiency - 50.2) < .15 &&
    referenceNpsh > 3.8, "HI reference head per stage, efficiency or NPSH differs.");

var viscousDuty = duty with { Density = 900, ViscosityCp = 36 };
var viscous = (PumpHit[])await Call("pumps/search", viscousDuty);
var corrected = viscous.Single(item => item.Curve == pump.Curve && item.Rpm == pump.Rpm);
var waterAtDensity = ((PumpHit[])await Call("pumps/search", duty with { Density = 900 }))
    .Single(item => item.Curve == pump.Curve && item.Rpm == pump.Rpm);
Check(corrected.Diameter > pump.Diameter && corrected.Efficiency < pump.Efficiency &&
    corrected.Power > waterAtDensity.Power && corrected.Npshr > pump.Npshr &&
    Math.Abs(corrected.Head - viscousDuty.Head) < 1e-5, "Viscosity did not change the actual CZ selection as expected.");
var restricted = (PumpHit[])await Call("pumps/search", viscousDuty with { Npsha = 1.15 * (pump.Npshr + corrected.Npshr) / 2 });
Check(!restricted.Any(item => item.Curve == corrected.Curve && item.Rpm == corrected.Rpm),
    "NPSHa filter did not use the corrected NPSHr.");
var viscousReport = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty = viscousDuty, index = corrected.Index }), json);
Check(viscousReport.GetProperty("report").GetProperty("viscosityCst").GetDouble() == 40 &&
    viscousReport.GetProperty("report").GetProperty("viscosityFactors")[2].GetDouble() < 1, "Missing viscosity report values.");
using (var curve = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty = viscousDuty, index = corrected.Index }, save: true))
    Check(IsPdf(curve), "Missing viscous curve PDF.");
foreach (var otherDuty in new[] { new PumpRequest(30, 50, Family: "X"), new PumpRequest(30, 50, Family: "XMB") })
{
    var baseline = (PumpHit[])await Call("pumps/search", otherDuty);
    var oil = (PumpHit[])await Call("pumps/search", otherDuty with { ViscosityCp = 25 });
    Check(oil.Any(result => baseline.Any(wet => wet.Curve == result.Curve && wet.Rpm == result.Rpm &&
        wet.Stages == result.Stages && wet.Efficiency > result.Efficiency && result.Power > wet.Power)),
        "No matched viscosity correction for " + otherDuty.Family);
}

var index = pump.Index;
var curves = JsonSerializer.SerializeToElement(await Call("pumps/curves", new { duty, index }), json);
Check(curves.GetProperty("plots").GetArrayLength() == 3, "Expected all three curves.");
var headingPlot = curves.GetProperty("printPlots")[0].GetString()!;
Check(headingPlot.Contains("XC 50-200") && headingPlot.Contains(pump.Curve) && !headingPlot.Contains("CZ50-200/2"),
    "The printable plot must only label the new curve number.");
foreach (var (testDuty, testIndex, shown) in new[] { (duty, index, curves), (aDuty, 0, aPlots) })
{
    var hidden = JsonSerializer.SerializeToElement(await Call("pumps/curves",
        new { duty = testDuty, index = testIndex, showPreferredRegion = false }), json);
    foreach (string output in new[] { "plots", "printPlots" })
    {
        var before = shown.GetProperty(output)[0].GetString()!;
        var after = hidden.GetProperty(output)[0].GetString()!;
        Check(before.Contains("Preferred region") && !after.Contains("Preferred region") &&
            after.Contains("Rated D=") && after.Contains("Efficiency (%)") && after.Contains("BEP"),
            $"The {output} legend should only drop the preferred region entry.");
    }
    Check(shown.GetProperty("pump").GetRawText() == hidden.GetProperty("pump").GetRawText() &&
        shown.GetProperty("report").GetRawText() == hidden.GetProperty("report").GetRawText(),
        "Changing preferred region visibility must not affect the selected rating or report values.");
}
var axisSamples = Path.Combine(directory, "axis-pdfs");
Directory.CreateDirectory(axisSamples);
foreach (var (units, language) in new[] { ("us", "zh"), ("us", "en"), ("metric", "zh"), ("metric", "en") })
{
    using var sample = (WorkbenchDownload)await Call("pumps/export-pdf",
        new { duty, index, units, language }, save: true);
    Check(IsPdf(sample) && PdfNamed(sample.Name, "Curve_XC50-200_2950RPM_V0", language == "en" ? "EN" : "CN"), $"Missing {language}/{units} performance curve PDF.");
    sample.Content.Position = 0;
    using var destination = File.Create(Path.Combine(axisSamples, $"Curve-{units}-{language}.pdf"));
    sample.Content.CopyTo(destination);
}
foreach (var (units, language) in new[] { ("metric", "en"), ("us", "zh") })
{
    using var sample = (WorkbenchDownload)await Call("pumps/export-pdf",
        new { duty, index, units, language, showPreferredRegion = false }, save: true);
    Check(IsPdf(sample), $"Missing {language}/{units} curve PDF with the preferred region hidden.");
    sample.Content.Position = 0;
    using var destination = File.Create(Path.Combine(axisSamples, $"Curve-{units}-{language}-no-region.pdf"));
    sample.Content.CopyTo(destination);
}
using (var curve = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty, index }, save: true))
using (var cleanCurve = (WorkbenchDownload)await Call("pumps/export-pdf", new { duty, index, clean = true }, save: true))
{
    Check(IsPdf(curve) && PdfNamed(curve.Name, "Curve_XC50-200_2950RPM_V0"), "Missing named curve PDF.");
    CheckCleanPdf(curve, cleanCurve, directory, removedImages: 2);
}
foreach (bool clean in new[] { false, true })
{
    using var risen = (WorkbenchDownload)await Call("pumps/export-pdf",
        new { duty, index, details = new { company = "大连瑞升" }, language = "zh", clean }, save: true);
    Check(RisenPdfImages(risen).SequenceEqual(new[] { (1000, 618) }),
        "RISEN curve PDFs must keep only the supplied RISEN logo, regardless of the clean setting.");
    SaveRisenSample(risen, directory);
}
using (var package = (WorkbenchDownload)await Call("pumps/export-batch", new[] { new { duty, index }, new { duty, index } }, save: true))
using (var zip = new ZipArchive(package.Content, ZipArchiveMode.Read))
    Check(zip.Entries.Count == 2 && zip.Entries.All(entry => entry.FullName.StartsWith("Curve/")) &&
        PdfNamed(zip.Entries[0].Name, "Curve_XC50-200_2950RPM_V0") &&
        PdfNamed(zip.Entries[1].Name, "Curve_XC50-200_2950RPM_V0 (2)"), "Missing batch curves.");
using (var package = (WorkbenchDownload)await Call("pumps/export-batch",
    new[] { new { duty, index, clean = true } }, save: true))
using (var zip = new ZipArchive(package.Content, ZipArchiveMode.Read))
    Check(package.Name == "Curves_V0_Clean.zip" &&
        PdfNamed(zip.Entries.Single().FullName, "Curve/Curve_XC50-200_2950RPM_V0_Clean"), "Missing clean curve ZIP.");

var models = (string[])await Submit("pump-models", new { duty, index });
const string model = "CZ50-200";
Check(models.Contains(model), "The selection didn't match a ZTools model.");
await Submit("new-from-pump", new { duty, index, model,
    details = new { tag = "OFFLINE-01", service = "Test service", material = "S-5" } });
var project = ((ProjectEntry[])await Submit("projects")).Single();
routes = new OfflineRoutes(directory);
var opened = (OfflineState)await Submit("open", new { id = project.Id });
Check(opened.Rows.Single().Model == model, "Device-local project could not be reopened.");
const string companyName = ReportBranding.CflCompany;
await Change("project", ("I53", "HG20615"), ("K10", companyName));
var projectOptions = (ParameterForm)await Submit("parameters", new { group = "project", row = 0 });
var flangeField = projectOptions.Fields.Single(field => field.Address == "I53");
Check(flangeField.Value == "HG/T 20615" && flangeField.Choices.Contains("HG/T 20615"),
    "The legacy flange standard is not recognized in project settings.");
await Change("motor", ("S21", "YBX3-160M2-2"), ("U21", "160M"), ("V21", "380V"));
await Change("configuration", ("E21", "10\u7248"), ("AA21", "CZ\u8f7b\u8f74"), ("Y21", "11"), ("Z21", "\u65e0"));
var calculated = (OfflineState)await Submit("calculate");
Check(!calculated.NeedsCalculation, "Project calculation did not finish.");
var finished = (OfflineState)await Submit("generate", new { rows = new[] { 0 }, kinds = new[] { "GA", "SEC", "PID" } });
Check(finished.Files.Length == 3, "Expected GA, SEC and PID.");
foreach (var drawing in finished.Files)
{
    var path = Directory.GetFiles(directory, drawing.Name + ".dwg", SearchOption.AllDirectories).Single();
    var attrs = ACadSharp.IO.DwgReader.Read(path).Entities.OfType<ACadSharp.Entities.Insert>()
        .SelectMany(insert => insert.Attributes).ToArray();
    foreach (string tag in new[] { "DESIGN", "CHECK" })
        Check(attrs.Any(attr => attr.Tag == tag) &&
            attrs.Where(attr => attr.Tag == tag).All(attr => string.IsNullOrWhiteSpace(attr.Value)),
            $"Missing optional title-block text must be blank in the saved {drawing.Kind} DWG ({tag}).");
}
foreach (var kind in new[] { "GA", "PID" })
{
    string scenePath = Directory.GetFiles(directory, kind + "__*.scene.json", SearchOption.AllDirectories).Single();
    var scene = JsonSerializer.Deserialize<PlotScene>(File.ReadAllText(scenePath), json)!;
    var text = scene.Items.Where(item => item.Type == "text").ToArray();
    Check(text.Count(item => item.Text == "HG/T 20615 Class150 RF") >= 2 &&
        text.All(item => !item.Text.Contains("HG20615 PN")), kind + " used legacy flange ratings.");
    if (kind != "PID") continue;
    var footer = text.Single(item => item.Text == companyName);
    var title = text.Single(item => item.Text == model);
    Check(footer.Align == "center" && Math.Abs(footer.Height - 4) < .01 &&
        Math.Abs(footer.Points[0][0] - 368.47) < .01 && Math.Abs(footer.Points[0][1] - 14.65) < .01,
        "PID company name is not centered in the GA/SEC footer position.");
    Check(title.Points[0][0] > 365 && Math.Abs(title.Points[0][1] - 36.27) < .01,
        "PID model is not above the drawing title.");
}
foreach (var output in finished.Files)
{
    using var pdf = (WorkbenchDownload)await Call($"submissions/file/pdf?id={output.Id}", save: true);
    using var clean = (WorkbenchDownload)await Call($"submissions/file/pdf?id={output.Id}&clean=true", save: true);
    using var dwg = (WorkbenchDownload)await Call($"submissions/file/dwg?id={output.Id}", save: true);
    Check(IsPdf(pdf) && dwg.Content.Length > 100, $"Missing {output.Kind} export.");
    CheckCleanPdf(pdf, clean, directory);
}
using (var files = (WorkbenchDownload)await Call("submissions/pdf-batch?multiple=true", save: true))
using (var zip = new ZipArchive(files.Content, ZipArchiveMode.Read))
    Check(zip.Entries.Select(entry => entry.FullName.Split('/')[0]).Order()
        .SequenceEqual(new[] { "GA", "PID", "SEC" }), "Missing drawing ZIP folders.");
using (var files = (WorkbenchDownload)await Call("submissions/pdf-batch?multiple=true&clean=true", save: true))
using (var zip = new ZipArchive(files.Content, ZipArchiveMode.Read))
    Check(files.Name == "Drawings_V0_Clean.zip" && zip.Entries.Select(entry => entry.FullName).Order()
        .SequenceEqual(finished.Files.Select(file => file.Kind + "/" + file.Name + "_Clean.pdf").Order()),
        "The clean drawing ZIP lost a folder, revision, or filename.");
using (var xlsx = (WorkbenchDownload)await Call("submissions/file/xlsx", save: true))
    Check(xlsx.Content.Length > 200, "Missing project workbook export.");

var baselineImages = new Dictionary<string, int>();
foreach (var output in finished.Files)
{
    using var clean = (WorkbenchDownload)await Call($"submissions/file/pdf?id={output.Id}&clean=true", save: true);
    baselineImages[output.Kind] = RisenPdfImages(clean).Length;
}
await Change("project", ("K10", "大连瑞升"));
var companyField = ((ParameterForm)await Submit("parameters", new { group = "project", row = 0 }))
    .Fields.Single(field => field.Address == "K10");
Check(companyField.Value == ReportBranding.RisenCompany && companyField.StrictChoices &&
    companyField.Choices.SequenceEqual(new[] { companyName, ReportBranding.RisenCompany }),
    "The drawing company settings did not normalize the RISEN alias.");
await Submit("calculate");
var risenDrawings = (OfflineState)await Submit("generate", new { rows = new[] { 0 }, kinds = new[] { "GA", "SEC", "PID" } });
Check(risenDrawings.Files.Length == 3, "Expected all three RISEN drawings.");
foreach (var drawing in risenDrawings.Files)
{
    var sceneBody = (JsonElement)await Submit("scene", new { id = drawing.Id });
    var drawingScene = sceneBody.Deserialize<PlotScene>(json)!;
    Check(drawingScene.Risen && drawingScene.Items.Any(item => item.Text == ReportBranding.RisenCompany) &&
        drawingScene.Items.All(item => item.Text != companyName), $"Incorrect company in the RISEN {drawing.Kind} title block.");
    foreach (bool clean in new[] { false, true })
    {
        using var result = (WorkbenchDownload)await Call($"submissions/file/pdf?id={drawing.Id}&clean={clean}", save: true);
        var images = RisenPdfImages(result);
        Check(images.Length == baselineImages[drawing.Kind] + 1 && images.Count(image => image == (1000, 618)) == 1,
            $"RISEN {drawing.Kind} should contain the RISEN title-block logo and no CFL watermark.");
        SaveRisenSample(result, directory);
    }
}

string fixture;
using (var workbook = new XSSFWorkbook())
using (var stream = new MemoryStream())
{
    var sheet = workbook.CreateSheet("Datasheet");
    void Set(int r, int c, object value)
    {
        var cell = (sheet.GetRow(r - 1) ?? sheet.CreateRow(r - 1)).CreateCell(c);
        if (value is double number) cell.SetCellValue(number);
        else cell.SetCellValue((string)value);
    }
    foreach (var (r, c, header) in new[] { (7, 1, "位号"), (7, 2, "泵型号"), (7, 6, "数量"),
        (8, 7, "流量 m3/h"), (8, 8, "扬程 m"), (8, 9, "温度 ℃"), (8, 11, "Viscosity mPas"),
        (8, 12, "density kg/m³"), (8, 13, "pressure MPa A"), (8, 15, "NPSHa/NPSHr"),
        (10, 9, "正常"), (10, 10, "最高"), (10, 13, "入口压力"), (10, 14, "出口压力"),
        (10, 15, "a"), (10, 16, "r"), (9, 18, "冲洗方案"), (7, 30, "备注") })
        Set(r, c, header);
    Set(4, 0, "用户consumer：Test client");
    for (int row = 11; row <= 12; row++)
    {
        Set(row, 1, "EXCEL-" + row); Set(row, 3, "Process liquid"); Set(row, 4, "Water");
        Set(row, 6, 2d); Set(row, 7, 35d); Set(row, 8, 55d); Set(row, 9, 50d); Set(row, 10, 60d);
        Set(row, 11, 1d); Set(row, 12, 1000d); Set(row, 13, .1d); Set(row, 15, 15d);
        Set(row, 16, 99d); Set(row, 18, "Plan 11"); Set(row, 21, "S-5"); Set(row, 29, "380V; IP55");
    }
    Set(11, 22, .75d);
    var percent = workbook.CreateCellStyle();
    percent.DataFormat = workbook.CreateDataFormat().GetFormat("0%");
    sheet.GetRow(10).GetCell(22).CellStyle = percent;
    Set(13, 0, 3d);
    sheet.GetRow(12).CreateCell(26).SetCellFormula("1/0");
    Set(14, 1, "NEEDS-HEAD"); Set(14, 7, 35d);
    Set(15, 0, "配置说明"); Set(16, 7, 999d);
    workbook.Write(stream, leaveOpen: true);
    fixture = Convert.ToBase64String(stream.ToArray());
    File.WriteAllBytes(Path.Combine(directory, "pump-datasheet-fixture.xlsx"), stream.ToArray());
}
var importedRows = (ImportedPumpRow[])await Call("pumps/import-datasheet", new { content = fixture });
Check(importedRows.Length == 3 && importedRows[0] is { SourceRow: 11, Duty: { Flow: 35, Head: 55, Density: 1000,
    ViscosityCp: 1, Npsha: 15, Temperature: 50 }, Details: { Tag: "EXCEL-11", Client: "Test client", Quantity: 2 } } &&
    importedRows[0].Issues.Length == 0 && importedRows[^1].Issues.Any(issue => issue.Contains("扬程")) &&
    importedRows[0].Details.ProposalNotes.Any(note => note.Contains("380V; IP55")) &&
    importedRows[0].Details.ProposalNotes.Contains("原表效率（%）：75"), "Fixed datasheet mapping failed.");
if (Environment.GetEnvironmentVariable("CFL_DATASHEET_TEST_INPUT") is { Length: > 0 } samplePath)
{
    var sampleRows = (ImportedPumpRow[])await Call("pumps/import-datasheet",
        new { content = Convert.ToBase64String(File.ReadAllBytes(samplePath)) });
    Check(sampleRows.Length == 4 && sampleRows.Select(row => row.Duty.Head).SequenceEqual(new double?[] { 21, 26, 28, 31 }) &&
        sampleRows.All(row => row is { Duty: { Flow: 2800, Density: 1150, Temperature: 50, ViscosityCp: 2, Npsha: 15 },
            Details.Quantity: 2, Issues.Length: 0 }) && sampleRows[2].Details.ProposalNotes.Any(note => note.Contains("6000V")),
        "The filled example did not preserve its hydraulic inputs and motor notes.");
    foreach (var row in sampleRows)
    {
        var candidates = (PumpHit[])await Call("pumps/search", row.Duty);
        Console.WriteLine($"Example Excel row {row.SourceRow}: {candidates.Length} hydraulic matches; " +
            $"{candidates.Count(hit => hit.Family is "Z" or "CZ")} in ZTools-supported families.");
    }
}
var batchRows = new List<object>();
foreach (var row in importedRows.Take(2))
{
    var hit = ((PumpHit[])await Call("pumps/search", row.Duty)).First(p => p.Family == "CZ" && p.Size == "50-200");
    batchRows.Add(new { row.Duty, hit.Index, model, row.Details });
}
var importedProject = (OfflineState)await Submit("new-from-batch", new { items = batchRows });
await Change("project", ("I53", "HG20615"));
Check(importedProject.Rows.Length == 2 && importedProject.Rows.All(row => row.ReviewPending),
    "Each imported equipment row must begin unconfirmed.");
var forms = JsonSerializer.SerializeToElement(await Submit("batch-parameters"), json);
Check(forms[0].GetProperty("proposalNotes").EnumerateArray().Any(note => note.GetString()!.Contains("Plan 11")),
    "Proposal references did not reach the ZTools per-item adjustment form.");
var updates = new List<ParameterChanges>();
for (int i = 0; i < 2; i++)
{
    var r = 21 + i;
    void Edit(string group, params (string Col, string Value)[] pairs) => updates.Add(new(group, i,
        pairs.Select(pair => new InputChange("input", pair.Col + r, pair.Value)).ToArray()));
    Edit("motor", ("S", "YBX3-160M2-2"), ("U", "160M"), ("V", "380V"));
    Edit("configuration", ("E", "10版"), ("AA", "CZ轻轴"), ("Y", "11"), ("Z", "无"));
}
updates.Add(new("review", 0, [new InputChange("CFL-App", "I21", "confirmed")]));
var edited = (OfflineState)await Submit("save-batch", updates);
Check(!edited.Rows[0].ReviewPending && edited.Rows[1].ReviewPending, "Review must apply to just one item.");
try
{
    await Submit("calculate");
    throw new InvalidOperationException("Calculation allowed an unconfirmed equipment row.");
}
catch (SubmissionInputException error)
{
    Check(error.Issues.Any(issue => issue.Row == 1 && issue.Address == "CFL-App!I22"),
        "ZTools did not identify the unconfirmed equipment row.");
}
await Submit("save-batch", new[] { new ParameterChanges("review", 1, [new InputChange("CFL-App", "I22", "confirmed")]) });
var readyBatch = (OfflineState)await Submit("calculate");
Check(!readyBatch.NeedsCalculation && readyBatch.Rows.All(row => !row.ReviewPending), "Confirmed batch did not calculate.");
var batchDrawings = (OfflineState)await Submit("generate", new { rows = new[] { 0, 1 }, kinds = new[] { "GA", "SEC", "PID" } });
Check(batchDrawings.Files.Length == 6 && batchDrawings.Files.GroupBy(f => f.Kind).All(kind => kind.Count() == 2),
    "Two confirmed imported rows did not generate GA, SEC and PID independently.");
var changed = (OfflineState)await Submit("save", new { group = "configuration", row = 1,
    changes = new[] { new InputChange("input", "Z22", "") } });
Check(!changed.Rows[0].ReviewPending && changed.Rows[1].ReviewPending,
    "An equipment edit must reopen confirmation for that row.");

var legacyRating = typeof(OfflineProject).Assembly.GetType("ZTools.Engine.FlangeStandard", throwOnError: true)!
    .GetMethod("UpdateLegacyRating")!;
foreach (string sourceName in new[] { "Input.xlsx", "ZTools.xls" })
{
    using var source = typeof(OfflineProject).Assembly.GetManifestResourceStream("ZTools.Templates." + sourceName)!;
    using var template = NPOI.SS.UserModel.WorkbookFactory.Create(source);
    Check(template.GetSheet("input").GetRow(83).GetCell(36).StringCellValue == "HG/T 20615",
        sourceName + " still contains the legacy flange dropdown label.");
    if (sourceName == "ZTools.xls")
        Check(template.GetSheet("PID").GetRow(8).GetCell(8).StringCellValue.Contains("HG/T 20615 Class300 RF"),
            "The PID source workbook still uses the legacy pressure notation.");
}
foreach (var (oldLabel, label) in new[] {
    ("HG20615 PN2.0 RF", "HG/T 20615 Class150 RF"),
    ("hg/t 20615 PN 5.0 RF", "HG/T 20615 Class300 RF"),
    ("HG/T20615 PN11.0 RF", "HG/T 20615 Class600 RF"),
    ("ASME B16.5 150#  RF", "ASME B16.5 150#  RF"),
    ("SH3406 PN5.0 RF", "SH3406 PN5.0 RF"),
    ("HG/T 20615 PN2.5 RF", "HG/T 20615 PN2.5 RF") })
    Check(Equals(legacyRating.Invoke(null, new[] { oldLabel }), label), $"Wrong conversion for {oldLabel}.");

foreach (var (tag, drawingModel, subtype, edition, standard, label) in new[] {
    ("GA-HG150", "ZA100-2250", "XA", "7版", "HG20615", "HG/T 20615 Class150 RF"),
    ("GA-HG300", "ZE100-2250", "XE", "8版", "HG/T20615", "HG/T 20615 Class300 RF"),
    ("GA-ASME", "ZA100-2250", "XA", "7版", "ASME", "ASME B16.5 150# RF") })
{
    var hotWaterDuty = zReferenceDuty with { XSubtype = subtype, Rpm = 2975, Density = 966,
        ViscosityCp = .315, Temperature = 90, Npsha = 7 };
    await Submit("new-from-pump", new { duty = hotWaterDuty, index = 0, model = drawingModel,
        details = new { client = "CFL Test", tag, service = "热水泵", material = "S-5", drawingModel = subtype } });
    await Change("project", ("I53", standard));
    if (tag == "GA-HG300") await Change("project", ("L12", "CFL Designer"), ("L13", "CFL Reviewer"));
    await Change("motor", ("S21", "YBX4-280S-2"), ("U21", "280S"), ("V21", "380V"));
    await Change("configuration", ("E21", edition), ("AA21", "QWL"), ("Y21", "23"), ("Z21", "M"));
    await Submit("calculate");
    var draw = ((OfflineState)await Submit("generate", new { rows = new[] { 0 }, kinds = new[] { "GA" } })).Files.Single();
    var sceneFile = Directory.GetFiles(directory, draw.Name + ".scene.json", SearchOption.AllDirectories).Single();
    var texts = JsonSerializer.Deserialize<PlotScene>(File.ReadAllText(sceneFile), json)!.Items
        .Where(item => item.Type == "text").Select(item => string.Join(" ", item.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))).ToArray();
    Check(texts.Count(text => text == label) >= 2 && texts.All(text => !text.StartsWith("HG/T 20615 PN")),
        $"The generated {draw.Name} drawing has the wrong nozzle rating.");
    Check(tag != "GA-HG300" || texts.Contains("CFL Designer") && texts.Contains("CFL Reviewer"),
        "The drawing did not preserve entered designer and approver names.");
    using var pdf = (WorkbenchDownload)await Call($"submissions/file/pdf?id={draw.Id}", save: true);
    Check(IsPdf(pdf), $"Missing PDF for {tag}.");
}

foreach (var edition in new[] { "7版", "8版" })
{
    var xeDuty = zReferenceDuty with { XSubtype = "XE", Rpm = 2975 };
    await Submit("new-from-pump", new { duty = xeDuty, index = 0, model = "ZE100-2250",
        details = new { client = "CFL Test", tag = "GA-shared-ZE" + edition[0], service = "Hot water pump",
            material = "S-5", drawingModel = "XE" } });
    await Change("motor", ("S21", "YBX4-280S-2"), ("U21", "280S"), ("V21", "380V"));
    foreach (var (plan, cooling, required, excluded) in new[] {
        ("23", "M", new[] { "huanreqi8zuo", "lengqueshui8" }, new[] { "huanreqi8you", "hongxiguan8", "tuxingQ8" }),
        ("21", "M", new[] { "huanreqi8you" }, new[] { "huanreqi8zuo", "hongxiguan8" }),
        ("52", "无", new[] { "hongxiguan8" }, new[] { "huanreqi8zuo", "huanreqi8you", "lengqueshui8" }),
        ("62", "无", new[] { "tuxingQ8" }, new[] { "huanreqi8zuo", "huanreqi8you", "hongxiguan8" })
    })
    {
        await Change("configuration", ("E21", edition), ("AA21", "QWL"), ("Y21", plan), ("Z21", cooling));
        try { await Submit("calculate"); }
        catch (SubmissionInputException ex)
        {
            throw new InvalidOperationException($"GA ZE{edition[0]} Plan {plan}: " +
                string.Join("; ", ex.Issues.Select(issue => issue.Address + ": " + issue.Message)), ex);
        }
        var ga = ((OfflineState)await Submit("generate", new { rows = new[] { 0 }, kinds = new[] { "GA" } })).Files.Single();
        var path = Directory.GetFiles(directory, ga.Name + ".dwg", SearchOption.AllDirectories).Single();
        var blocks = ACadSharp.IO.DwgReader.Read(path).Entities.OfType<ACadSharp.Entities.Insert>()
            .Select(insert => insert.Block.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(blocks.Contains(edition == "7版" ? "ZE7" : "ZE") && blocks.Contains("jibenchicun8") &&
            required.All(blocks.Contains) && !excluded.Any(blocks.Contains),
            $"GA ZE{edition[0]} Plan {plan} uses unexpected blocks: " + string.Join(", ", blocks.Order()));
    }
}
Console.WriteLine("Offline pump search, plots, PDFs, project reopening, calculation and drawing exports passed.");
Console.WriteLine("Drawing verification samples: " + directory);

async Task Change(string group, params (string Address, string Value)[] fields) =>
    _ = await Submit("save", new { row = 0, group, changes = fields.Select(field => new InputChange("input", field.Address, field.Value)) });

static bool IsPdf(WorkbenchDownload file)
{
    Span<byte> prefix = stackalloc byte[5];
    return file.Content.Read(prefix) == prefix.Length && prefix.SequenceEqual("%PDF-"u8);
}

static (int Width, int Height)[] RisenPdfImages(WorkbenchDownload file)
{
    file.Content.Position = 0;
    using var pdf = PdfSharp.Pdf.IO.PdfReader.Open(file.Content, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import);
    var images = pdf.Pages[0].Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/XObject");
    if (images is null) return [];
    return images.Elements.Keys
        .Select(name => images.Elements.GetDictionary(name))
        .Where(image => image?.Elements.GetName("/Subtype") == "/Image")
        .Select(image => (image!.Elements.GetInteger("/Width"), image!.Elements.GetInteger("/Height")))
        .ToArray();
}

static void SaveRisenSample(WorkbenchDownload file, string directory)
{
    var samples = Path.Combine(directory, "risen-pdfs");
    Directory.CreateDirectory(samples);
    file.Content.Position = 0;
    using var sample = File.Create(Path.Combine(samples, file.Name));
    file.Content.CopyTo(sample);
}

static bool PdfNamed(string name, string stem, string language = "EN")
{
    string prefix = stem + "_" + language + "_";
    return name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".pdf", StringComparison.Ordinal) &&
        DateTime.TryParseExact(name[prefix.Length..^4], "yyyy-MM-dd-HH-mm-ss",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
}

static void CheckCleanPdf(WorkbenchDownload standard, WorkbenchDownload clean, string directory, int removedImages = 1)
{
    int CountResources(PdfSharp.Pdf.PdfPage page, string key) =>
        page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary(key)?.Elements.Count ?? 0;

    Check(IsPdf(clean) && (standard.Name.StartsWith("Curve_", StringComparison.Ordinal)
        ? PdfNamed(clean.Name, standard.Name[..standard.Name.LastIndexOf("_EN_", StringComparison.Ordinal)] + "_Clean")
        : clean.Name == Path.GetFileNameWithoutExtension(standard.Name) + "_Clean.pdf"),
        "The clean PDF filename did not preserve the original revision.");
    standard.Content.Position = clean.Content.Position = 0;
    using (var original = PdfSharp.Pdf.IO.PdfReader.Open(standard.Content, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
    using (var variant = PdfSharp.Pdf.IO.PdfReader.Open(clean.Content, PdfSharp.Pdf.IO.PdfDocumentOpenMode.Import))
    {
        Check(original.PageCount == variant.PageCount, $"{clean.Name} changed the number of sheets.");
        for (int i = 0; i < original.PageCount; i++)
        {
            var source = original.Pages[i];
            var result = variant.Pages[i];
            int images = CountResources(result, "/XObject");
            Check(CountResources(source, "/XObject") == images + removedImages &&
                CountResources(source, "/Font") == CountResources(result, "/Font") &&
                source.Width == result.Width && source.Height == result.Height,
                $"{clean.Name} did not remove exactly the expected branding images.");
        }
    }

    string samples = Path.Combine(directory, "pdf-variants");
    Directory.CreateDirectory(samples);
    foreach (var file in new[] { standard, clean })
    {
        file.Content.Position = 0;
        using var sample = File.Create(Path.Combine(samples, file.Name));
        file.Content.CopyTo(sample);
    }
}

static void Check(bool value, string message)
{
    if (!value) throw new InvalidOperationException(message);
}
