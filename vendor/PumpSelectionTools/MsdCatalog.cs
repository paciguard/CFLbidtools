using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace PumpSelectionTools
{
    public sealed record MsdSheet(string CurveNumber, string OriginalNumber, string Family, string Size, int Rpm,
        string SourceFile, int Page, string StageFile, int[] StagePages, int[] Stages, string[] Holds,
        PdfImpeller[] Impellers, double[][] SharedNpshr)
    {
        public bool Available => Holds.Length == 0 && Stages.Length > 0;
        internal PdfTrimCurves Reference => new(SourceFile, Page, CurveNumber, Rpm, Impellers)
        {
            SourceCurveNumber = OriginalNumber, ReferenceStages = 1, SharedNpshr = SharedNpshr,
            AllowViscosityCorrection = true, WaterMinimumLabel = CurveFlowLimit.MsdWater
        };
    }

    public static class MsdCatalog
    {
        private sealed record Book(MsdSheet[] Records);
        private static readonly Lazy<MsdSheet[]> Sheets = new(() =>
        {
            using var stream = typeof(MsdCatalog).Assembly.GetManifestResourceStream("PumpSelectionTools.Hydcalc.MsdSheets.json.gz")
                ?? throw new FileNotFoundException("Missing MSD performance sheets.");
            using var gzip = new GZipStream(stream, CompressionMode.Decompress);
            var rows = JsonSerializer.Deserialize<Book>(gzip, new JsonSerializerOptions(JsonSerializerDefaults.Web))?.Records
                ?? throw new InvalidDataException("Invalid MSD catalog.");
            if (rows.Select(r => r.CurveNumber).Distinct().Count() != rows.Length ||
                rows.Any(r => r.Stages.Length == 0 || r.StagePages.Length != 2 || r.Stages[0] < 1 ||
                    !r.Stages.SequenceEqual(r.Stages.Distinct().Order())))
                throw new InvalidDataException("Invalid MSD stage table or curve identity.");
            return rows;
        });

        // BB3_418 already has a published identity and its own verified PDF in the native catalog.
        public static IEnumerable<MsdSheet> Records => Sheets.Value.Where(r => r.CurveNumber != "BB3_418");
        private sealed record Source(MsdSheet Sheet, PdfTrimCurves Reference, HydcalcRecord Property, HydcalcCurve Curve);
        private static readonly Lazy<Source[]> Sources = new(() => Records.Where(r => r.Available).Select(r =>
        {
            string F(double number) => number.ToString("R", CultureInfo.InvariantCulture);
            var reference = r.Reference;
            var prop = new HydcalcRecord { Id = r.CurveNumber, Fields = new[] { r.Family, r.Size, "", "", "", "", "", "", "",
                "horizontal", F(r.Stages[^1]), F(r.Stages[0]) } };
            var curve = new HydcalcCurve { Id = r.CurveNumber, Name = r.OriginalNumber,
                Header = new[] { r.Family, r.Size, "", r.Family.Contains("-D") ? "double" : "single", "", "",
                    F(reference.MaxDiameter / 1000), F(reference.MinDiameter / 1000), F(r.Rpm / 60d) },
                NumberAssignment = new(r.CurveNumber, r.OriginalNumber, r.CurveNumber, "XDA") };
            return new Source(r, reference, prop, curve);
        }).ToArray());

        public static IEnumerable<HydcalcSelection> Search(HydcalcDuty duty, string family, string api)
        {
            if (duty.Hz != 50 || duty.Clearance != null || !PumpFamilyPolicy.MatchesApiType("MSD", api))
                yield break;
            var options = new HydcalcSizingOptions();
            foreach (var source in Sources.Value)
            {
                var row = source.Sheet;
                if (!string.IsNullOrWhiteSpace(family) && !family.Trim().Equals("XDA", StringComparison.OrdinalIgnoreCase) &&
                    !family.Trim().Equals(row.Family, StringComparison.OrdinalIgnoreCase)) continue;
                if (!HydcalcDuty.MatchesSize(duty.Size, row.Size) || duty.FixedRpm is int rpm && rpm != row.Rpm ||
                    !HydcalcSizing.MatchesPublishedSpeed(duty, row.Rpm)) continue;
                foreach (var stage in row.Stages)
                {
                    if (duty.Stages is int wanted && stage != wanted) continue;
                    var result = HydcalcSizing.FromPdf(source.Property, source.Curve, source.Reference with { Stages = stage },
                        duty, options, row.Rpm);
                    if (result != null) yield return result;
                }
            }
        }
    }
}
