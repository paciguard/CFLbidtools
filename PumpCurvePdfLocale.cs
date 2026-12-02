using System.Globalization;
using System.Text.RegularExpressions;
using OxyPlot;
using OxyPlot.Annotations;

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
    internal string Brand => T("CFL Pumps", "凯乐泵业");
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
            plot.Subtitle = Subtitle(plot.Subtitle);
            foreach (var axis in plot.Axes)
                axis.Title = ChartText(axis.Title);
            foreach (var series in plot.Series)
                series.Title = ChartText(series.Title);
            foreach (var label in plot.Annotations.OfType<TextAnnotation>())
                label.Text = ChartText(label.Text);
        }
    }

    private string? ChartText(string? text)
    {
        if (!chinese) return text is "Flow (m3/h)" ? "Flow (m³/h)" : text;
        string? translated = text switch
        {
            "Head (m)" => "扬程 (m)",
            "Flow (m3/h)" => "流量 (m³/h)",
            "Efficiency (%)" => "效率 (%)",
            "Efficiency (%) (manual)" => "效率 (%)（手动）",
            "NPSHr" => "必需汽蚀余量（NPSHr）",
            "NPSHr (m)" => "必需汽蚀余量 (m)",
            "NPSHr (ft)" => "必需汽蚀余量 (ft)",
            "Shaft power" => "轴功率",
            "Power (kW)" => "轴功率 (kW)",
            "Power (hp)" => "轴功率 (hp)",
            "Preferred region" => "优选运行区",
            "Preferred region (est.)" => "优选运行区（估算）",
            "MCSF" => "最小连续稳定流量",
            "BEP" => "最佳效率点",
            _ => null
        };
        if (translated is not null || string.IsNullOrEmpty(text)) return translated ?? text;

        foreach (var (prefix, label) in new[] { ("Maximum", "最大"), ("Max", "最大"),
            ("Minimum", "最小"), ("Min", "最小"), ("Rated", "额定") })
            if (text.StartsWith(prefix + " D=", StringComparison.Ordinal))
                return label + text[prefix.Length..];
        return text;
    }

    private string? Subtitle(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        if (!chinese)
            return text.StartsWith("1 stages /", StringComparison.Ordinal) ? "1 stage" + text["1 stages".Length..] : text;
        if (text.StartsWith("First-stage impeller ", StringComparison.Ordinal))
            return "首级叶轮 " + text["First-stage impeller ".Length..];
        var translated = text switch
        {
            "Estimated for viscosity; verify with manufacturer" => "按黏度修正估算，请向制造商核实",
            "Trim estimate; verify with manufacturer" => "叶轮切割估算，请向制造商核实",
            "Affinity estimate; verify with manufacturer" => "按相似定律估算，请向制造商核实",
            "Shared PDF trace; verify for selected impeller" => "共用原图曲线，请核实所选叶轮",
            "Shared hydraulic trace; verify with manufacturer" => "共用水力曲线，请向制造商核实",
            "Published max-impeller trace; verify with manufacturer" => "最大叶轮原图曲线，请向制造商核实",
            "Estimated; verify with manufacturer" => "估算值，请向制造商核实",
            "Trim estimate" => "叶轮切割估算",
            "Manually adjusted NPSHr; verify with manufacturer" => "必需汽蚀余量经手动修正，请向制造商核实",
            _ => null
        };
        if (translated != null) return translated;

        text = Regex.Replace(text, @"^(\d+) stages", "$1 级", RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"digitized at (\d+) rpm", "原曲线转速 $1 rpm", RegexOptions.CultureInvariant);
        text = Regex.Replace(text, @"Shared (\S+) hydraulics; preliminary", "共用 $1 水力模型，初步选型", RegexOptions.CultureInvariant);
        return CurveNumber(Group(text)!)
            .Replace(" / Group ", " / 水力组 ", StringComparison.Ordinal)
            .Replace(" / In-line only", " / 仅同向布置", StringComparison.Ordinal)
            .Replace(" / estimated trim", " / 叶轮切割估算", StringComparison.Ordinal)
            .Replace(" / published max impeller", " / 原图最大叶轮", StringComparison.Ordinal)
            .Replace(" / max impeller only", " / 仅最大叶轮", StringComparison.Ordinal)
            .Replace(" / interpolated trim", " / 叶轮切割插值", StringComparison.Ordinal);
    }
}
