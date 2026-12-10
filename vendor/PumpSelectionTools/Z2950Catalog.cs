using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PumpSelectionTools;

public sealed record Z2950Sheet(string Size, int Page, string Curve, string[] Models)
{
    public bool Supports(string model) => model == null || Models.Contains(model, StringComparer.OrdinalIgnoreCase);
}

public static class Z2950Catalog
{
    private static Stream Open(string name) => typeof(Z2950Catalog).Assembly
        .GetManifestResourceStream("PumpSelectionTools.Hydcalc." + name) ?? throw new FileNotFoundException(name);
    public static readonly IReadOnlyDictionary<string, Z2950Sheet> Sheets = ReadSheets();
    private static readonly Lazy<Dictionary<string, PdfTrimCurves>> Traces = new(() =>
    {
        using var stream = Open("Z2950Traces.json");
        return JsonSerializer.Deserialize<PdfTrimCurves[]>(stream).ToDictionary(s => s.CurveNumber);
    });
    private static Dictionary<string, Z2950Sheet> ReadSheets()
    {
        using var reader = new StreamReader(Open("Z2950Chart.txt"));
        var result = new Dictionary<string, Z2950Sheet>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is string line)
        {
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var v = line.Split('|');
            result.Add(v[0], new(v[0], int.Parse(v[1]), v[2], v[3].Split(',').Select(m => "X" + m.Substring(1)).ToArray()));
        }
        return result;
    }
    internal static PdfTrimCurves Trace(Z2950Sheet sheet) => Traces.Value.GetValueOrDefault(sheet.Curve);
}
