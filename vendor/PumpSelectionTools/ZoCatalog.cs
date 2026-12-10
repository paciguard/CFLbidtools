using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PumpSelectionTools
{
    public sealed record ZoVerification(string PairedCurveNumber, double HeadDeviationPercent, int HeadPoints,
        double? NpshrDeviationPercent, int NpshrPoints);

    public sealed record ZoLabeledTrim(string Label, double[][] Head, double[][] Npshr);

    public sealed record ZoCurve(string CurveNumber, string OriginalNumber, string Size, int Frequency, int Rpm,
        int Poles, string SourceFile, int Page, string Clearance, string[] PumpTypes, double? SpecificSpeed,
        double? MaxSolidMm, int? DischargeMm, int? SuctionMm, string CounterpartCurveNumber,
        PdfImpeller[] Impellers, double[][] SharedNpshr, ZoVerification Verification, string[] Notes,
        PdfEfficiencyContour[] EfficiencyContours, ZoLabeledTrim[] LabeledTrims, string SelectionHold,
        string LegacyCurveNumber)
    {
        public bool AvailableForSelection => SelectionHold == null && Impellers.Length >= 2 &&
            EfficiencyContours.Length > 0 && (SharedNpshr.Length > 0 || Impellers.Any(trace => trace.Npshr.Length > 0));
    }

    public static class ZoCatalog
    {
        public const string Series = "XO";
        public static IReadOnlyList<string> Families { get; } = Array.AsReadOnly(new[] { Series, "XAO", "XEO" });
        private static readonly Lazy<ZoCurve[]> Rows = new(Load);
        private static readonly Lazy<SelectionSource[]> Sources = new(() =>
            Records.Where(row => row.AvailableForSelection).SelectMany(row => Families.Select(family => Build(row, family))).ToArray());

        private sealed record SelectionSource(ZoCurve Row, PdfTrimCurves Reference, HydcalcCurve Curve, HydcalcRecord Property);

        public static IReadOnlyList<ZoCurve> Records => Rows.Value;

        public static string NormalizeFamily(string family) => family?.Trim().ToUpperInvariant() switch
        {
            "ZO" or Series => Series,
            "ZAO" or "XAO" => "XAO",
            "ZEO" or "XEO" => "XEO",
            _ => null
        };

        private static ZoCurve[] Load()
        {
            using var resource = typeof(ZoCatalog).Assembly.GetManifestResourceStream("PumpSelectionTools.Hydcalc.XoCurves.json")
                ?? throw new FileNotFoundException("Missing bundled XO catalog.");
            var rows = JsonSerializer.Deserialize<ZoCurve[]>(resource, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("Missing XO curve records.");
            var byNumber = rows.ToDictionary(row => row.CurveNumber, StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows.Where(row => row.Verification != null))
            {
                if (!byNumber.TryGetValue(row.Verification.PairedCurveNumber, out var peer) ||
                    peer.Verification?.PairedCurveNumber != row.CurveNumber ||
                    peer.Size != row.Size || peer.Poles != row.Poles || peer.Frequency == row.Frequency)
                    throw new InvalidDataException("Unmatched XO verification pair: " + row.CurveNumber);
            }
            return rows;
        }

        private static SelectionSource Build(ZoCurve row, string family)
        {
            var reference = new PdfTrimCurves(row.SourceFile, row.Page, row.CurveNumber, row.Rpm, row.Impellers)
            {
                SharedNpshr = row.SharedNpshr, EfficiencyContours = row.EfficiencyContours,
                VerificationOnly = true,
                UnresolvedHeadDiameters = UnresolvedDiameters(row.LabeledTrims.Where(trim => trim.Head.Length > 0)),
                UnresolvedNpshrDiameters = UnresolvedDiameters(row.LabeledTrims.Where(trim => trim.Npshr.Length > 0))
            };
            var property = new HydcalcRecord
            {
                Id = row.CurveNumber,
                Fields = new[] { family, row.Size, "", "", "", "", "", "", "", "horizontal", "1", "1" }
            };
            var curve = new HydcalcCurve
            {
                Id = row.CurveNumber, Name = row.OriginalNumber,
                Header = new[] { family, row.Size, "", "single", "volute", row.Clearance },
                NumberAssignment = new(row.CurveNumber, row.OriginalNumber, row.CurveNumber, family)
            };
            return new(row, reference, curve, property);
        }

        private static double[][] UnresolvedDiameters(IEnumerable<ZoLabeledTrim> trims) =>
            trims.Select(trim => trim.Label.Split('/').Select(label =>
                double.Parse(label, System.Globalization.CultureInfo.InvariantCulture)).Order().ToArray()).ToArray();

        public static string ResolveLegacyCurveNumber(string number) =>
            number?.StartsWith("ZO_", StringComparison.OrdinalIgnoreCase) == true
                ? Records.FirstOrDefault(row => string.Equals(row.LegacyCurveNumber, number, StringComparison.OrdinalIgnoreCase))?.CurveNumber ?? number
                : number;

        public static IEnumerable<HydcalcSelection> Search(HydcalcDuty duty, string family, string apiType)
        {
            var model = NormalizeFamily(family);
            if (model == null ||
                !PumpFamilyPolicy.MatchesApiType(Series, apiType) ||
                duty.Stages is not (null or 1) || duty.Clearance is not (null or HydcalcClearance.Standard) ||
                !double.IsFinite(duty.ViscosityCst) || duty.ViscosityCst is <= 0 or > 1 ||
                !double.IsFinite(duty.Flow) || duty.Flow <= 0 || !double.IsFinite(duty.Head) || duty.Head <= 0 ||
                !double.IsFinite(duty.Density) || duty.Density <= 0 ||
                (duty.Npsha is double available && (!double.IsFinite(available) || available < 0))) yield break;
            var options = new HydcalcSizingOptions();
            foreach (var source in Sources.Value)
            {
                var row = source.Row;
                if (source.Curve.Family != model || row.Frequency != duty.Hz || (duty.Poles is int poles && poles != row.Poles) ||
                    (duty.FixedRpm is int rpm && rpm != row.Rpm) || !HydcalcDuty.MatchesSize(duty.Size, row.Size))
                    continue;
                var selection = HydcalcSizing.FromPdf(source.Property, source.Curve, source.Reference, duty, options, row.Rpm);
                if (selection != null) yield return selection;
            }
        }
    }
}
