using System.Globalization;
using OxyPlot;
using ZTools.Offline;

internal sealed class PumpCurvePdfLocale
{
    private readonly bool chinese;

    internal PumpCurvePdfLocale(string? language)
    {
        chinese = language is "zh" or "zh-CN";
        if (!chinese && language is not (null or "en"))
            throw new ArgumentException("PDF 语言必须为 en 或 zh。");
    }

    internal string Code => chinese ? "zh-CN" : "en";
    internal double ValueColumn => chinese ? .53 : .60;
    internal string Title => T("Pump Performance Curve", "泵性能曲线");
    internal string Brand(bool risen) => risen ? T("RISEN Pump", ReportBranding.RisenCompany) :
        T("CFL Pumps", ReportBranding.CflCompany);
    internal string T(string english, string simplifiedChinese) => chinese ? simplifiedChinese : english;

    internal string? CatalogValue(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "HORIZONTAL" or "卧式" => T("Horizontal", "卧式"),
        "VERTICAL" or "立式" => T("Vertical", "立式"),
        "SINGLE" or "单吸" => T("Single suction", "单吸"),
        "DOUBLE" or "双吸" => T("Double suction", "双吸"),
        "STANDARD" or "标准" => T("Standard", "标准"),
        "API" => "API",
        "HOT" or "高温" => T("Hot", "高温"),
        "IN-LINE ONLY" => T("In-line only", "仅同向布置"),
        _ => value
    };

    internal string CurveNumber(string value) =>
        chinese ? value.Replace(" + suction ", " / 首级吸入：", StringComparison.Ordinal) : value;

    internal string? Group(string? value) =>
        chinese ? value?.Replace(" (suction)", "（首级吸入）", StringComparison.Ordinal) : value;

    internal string Poles(int value) =>
        value.ToString(CultureInfo.InvariantCulture) + T(" poles", " 极");

    // Localize after building the report: rating and metrics use the original series keys.
    internal void Apply(PlotModel[] plots)
    {
        foreach (var plot in plots)
        {
            plot.Culture = CultureInfo.InvariantCulture;
            plot.Title = ChartText(plot.Title);
            foreach (var axis in plot.Axes)
                axis.Title = ChartText(axis.Title);
            foreach (var series in plot.Series)
                series.Title = ChartText(series.Title switch
                {
                    "Efficiency (%) (manual)" => "Efficiency (%)",
                    "Preferred region (est.)" => "Preferred region",
                    _ => series.Title
                });
        }
    }

    private string? ChartText(string? text)
    {
        if (!chinese) return text is "Flow (m3/h)" ? "Flow (m³/h)" : text;
        string? translated = text switch
        {
            "Head (m)" => "扬程 (m)",
            "Head (ft)" => "扬程 (ft)",
            "Flow (m3/h)" or "Flow (m³/h)" => "流量 (m³/h)",
            "Flow (US gpm)" => "流量 (US gpm)",
            "Efficiency (%)" => "效率 (%)",
            "NPSHr" => "必需汽蚀余量（NPSHr）",
            "NPSHr (m)" => "必需汽蚀余量 (m)",
            "NPSHr (ft)" => "必需汽蚀余量 (ft)",
            "Shaft power" => "轴功率",
            "Power (kW)" => "轴功率 (kW)",
            "Power (hp)" => "轴功率 (hp)",
            "Preferred region" => "优选运行区",
            "MCSF" => "最小连续稳定流量",
            PumpSelectionTools.CurveFlowLimit.MsdWater => "最小连续稳定流量（水）",
            PumpSelectionTools.CurveFlowLimit.AhlstarWater => "最小连续流量（水）",
            PumpSelectionTools.HydcalcSelectionPlotter.NpshrStartGuide => "NPSHr 起点（参考）",
            "BEP" => "最佳效率点",
            "Duty point 2" => "工况点 2",
            _ => null
        };
        if (translated is not null || string.IsNullOrEmpty(text)) return translated ?? text;

        foreach (var (prefix, label) in new[] { ("Maximum", "最大"), ("Max", "最大"),
            ("Minimum", "最小"), ("Min", "最小"), ("Rated", "额定") })
            if (text.StartsWith(prefix + " D=", StringComparison.Ordinal))
                return label + text[prefix.Length..];
        return text;
    }
}
