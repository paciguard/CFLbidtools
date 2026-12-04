using System.Globalization;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PumpSelectionTools;
using ZTools.Offline;
using ZTools.Standalone;

internal static class PumpCurvePdf
{
    private const double Margin = 22;

    internal static byte[] Create(PlotModel[] plots, PumpHit pump, PumpRequest duty, PumpReportMetrics report,
        PumpProjectDetails? details, PumpCurvePdfLocale locale, bool clean, bool usFirst)
    {
        DrawingOutput.EnsurePdfFonts();
        bool risen = ReportBranding.IsRisen(details?.Company);
        using var pdf = new PdfDocument();
        pdf.Info.Title = locale.Title;
        pdf.Internals.Catalog.Elements.SetString("/Lang", locale.Code);
        var head = plots[0];
        head.Title = FormattableString.Invariant($"{pump.ModelSeries} {pump.Size}-{pump.Stages}-{pump.Rpm}rpm");
        foreach (var plot in plots)
        {
            plot.Subtitle = null;
            foreach (var axis in plot.Axes.Where(axis => axis.Position == AxisPosition.Top))
                axis.Title = null;
        }
        // Keep the top flow ticks clear of the header legend.
        head.TitlePadding += 22;
        foreach (var note in head.Annotations.OfType<PlotBoundaryTextAnnotation>())
        {
            note.PreferCurveStart = true;
            note.Padding = new OxyThickness(0);
        }
        head.Legends.Clear();
        head.Legends.Add(new HeaderLegend
        {
            LegendPosition = LegendPosition.TopRight,
            LegendPlacement = LegendPlacement.Inside,
            LegendOrientation = LegendOrientation.Horizontal,
            LegendFontSize = 8,
            LegendPadding = 3,
            LegendItemSpacing = 6,
            LegendSymbolLength = 14,
            LegendSymbolMargin = 3,
            LegendBackground = OxyColors.White,
            LegendBorder = OxyColors.Gray
        });
        locale.Apply(plots);
        var page = pdf.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            double width = page.Width.Point - 2 * Margin;
            double y = Margin;
            gfx.DrawRectangle(XBrushes.Black, Margin, y, width, 18);
            double brandInset = 4;
            if (risen)
            {
                using var source = ReportBranding.OpenRisenLogo();
                using var logo = XImage.FromStream(source);
                const double logoHeight = 15;
                double logoWidth = logoHeight * logo.PixelWidth / logo.PixelHeight;
                gfx.DrawImage(logo, Margin + 2, y + 1.5, logoWidth, logoHeight);
                brandInset = logoWidth + 5;
            }
            else if (!clean)
            {
                using var source = typeof(PumpCurvePdf).Assembly.GetManifestResourceStream("CflWorkbench.Brand.jpg")
                    ?? throw new InvalidOperationException("The bundled CFL logo is missing.");
                using var logo = XImage.FromStream(source);
                gfx.DrawImage(logo, Margin + 2, y + 1.5, 15, 15);
                brandInset = 20;
            }
            gfx.DrawString(locale.Brand(risen), new XFont("CFL", 8), XBrushes.White,
                new XRect(Margin + brandInset, y, 100, 18), XStringFormats.CenterLeft);
            gfx.DrawString(locale.Title, new XFont("CFL", 10), XBrushes.White,
                new XRect(Margin, y, width, 18), XStringFormats.Center);
            y += 23;
            using var watermark = clean || risen ? null : DrawingOutput.PdfWatermark();
            if (watermark != null)
            {
                const double logoSize = 415;
                gfx.DrawImage(watermark, Margin + (width-logoSize)/2, y + 21, logoSize, logoSize);
            }
            foreach (var (plot, height, logicalHeight) in new[] { (plots[0], 265d, 365), (plots[1], 112d, 156), (plots[2], 112d, 156) })
            {
                DrawPlot(gfx, plot, new XRect(Margin, y, width, height), logicalHeight);
                gfx.DrawRectangle(new XPen(XColors.Black, .45), Margin, y, width, height);
                y += height + 4;
            }
            DrawTable(gfx, y, width, pump, duty, report, details, locale, usFirst);
        }
        using var output = new MemoryStream();
        pdf.Save(output, false);
        return output.ToArray();
    }

    private sealed class HeaderLegend : Legend
    {
        // Constrain the width before measurement so the box includes every wrapped row.
        public override OxySize GetLegendSize(IRenderContext context, OxySize available) =>
            base.GetLegendSize(context, new OxySize(Math.Min(available.Width, 212), available.Height));

        // Use the panel's header space without reserving any width or height in the plot layout.
        public override OxyRect GetLegendRectangle(OxySize size) =>
            new(PlotModel.PlotBounds.Right - size.Width - 6, PlotModel.PlotBounds.Top + 4, size.Width, size.Height);
    }

    private static void DrawPlot(XGraphics gfx, PlotModel plot, XRect frame, int height)
    {
        // Render at the report's logical plot size to preserve equal duty markers and aligned axes.
        const int width = 735;
        using var stream = new MemoryStream();
        var context = new PlotTextContext(gfx, width, height);
        IPlotModel model = plot;
        model.Update(true);
        model.Render(context, new OxyRect(0, 0, width, height));
        context.Save(stream);
        using var vector = new MemoryStream(stream.ToArray(), writable: false);
        using var graphics = XPdfForm.FromStream(vector);
        gfx.DrawImage(graphics, frame);
        var state = gfx.Save();
        gfx.IntersectClip(frame);
        gfx.TranslateTransform(frame.X, frame.Y);
        gfx.ScaleTransform(frame.Width / width, frame.Height / height);
        context.DrawLabels();
        gfx.Restore(state);
    }

    // Keep OxyPlot's vector geometry; use the bundled Unicode font to measure and paint every label.
#pragma warning disable CS0618
    private sealed class PlotTextContext(XGraphics gfx, double width, double height)
        : PdfRenderContext(width, height, OxyColors.Transparent)
#pragma warning restore CS0618
    {
        private readonly List<Action> labels = [];
        private readonly Dictionary<double, XFont> fonts = new();

        private XFont Font(double size)
        {
            if (!fonts.TryGetValue(size, out var font))
                fonts[size] = font = new XFont("CFL", size);
            return font;
        }

        public override OxySize MeasureText(string text, string fontFamily, double fontSize, double fontWeight)
        {
            if (string.IsNullOrEmpty(text)) return new OxySize(0, 0);
            var font = Font(fontSize);
            var lines = text.Split('\n');
            return new OxySize(lines.Max(line => gfx.MeasureString(line, font).Width),
                gfx.MeasureString("Ag", font).Height * lines.Length);
        }

        public override void DrawText(ScreenPoint p, string text, OxyColor fill, string fontFamily, double fontSize,
            double fontWeight, double rotate, HorizontalAlignment halign, VerticalAlignment valign, OxySize? maxSize)
        {
            if (string.IsNullOrEmpty(text)) return;
            var font = Font(fontSize);
            var lines = text.Split('\n');
            var measured = MeasureText(text, fontFamily, fontSize, fontWeight);
            var actualWidth = Math.Min(measured.Width, maxSize?.Width ?? double.PositiveInfinity);
            var actualHeight = Math.Min(measured.Height, maxSize?.Height ?? double.PositiveInfinity);
            if (actualWidth <= 0 || actualHeight <= 0) return;
            var lineHeight = measured.Height / lines.Length;
            double x = halign == HorizontalAlignment.Center ? -actualWidth / 2 : halign == HorizontalAlignment.Right ? -actualWidth : 0;
            double y = valign == VerticalAlignment.Middle ? -actualHeight / 2 : valign == VerticalAlignment.Bottom ? -actualHeight : 0;
            var brush = new XSolidBrush(XColor.FromArgb(fill.A, fill.R, fill.G, fill.B));
            labels.Add(() =>
            {
                var state = gfx.Save();
                gfx.TranslateTransform(p.X, p.Y);
                if (rotate != 0) gfx.RotateTransform(rotate);
                if (maxSize.HasValue)
                    gfx.IntersectClip(new XRect(x - .5, y - .5, actualWidth + 1, actualHeight + 1));
                var alignment = halign == HorizontalAlignment.Center ? XStringFormats.Center :
                    halign == HorizontalAlignment.Right ? XStringFormats.CenterRight : XStringFormats.CenterLeft;
                for (int i = 0; i < lines.Length; i++)
                    gfx.DrawString(lines[i], font, brush, new XRect(x, y + i * lineHeight, actualWidth, lineHeight), alignment);
                gfx.Restore(state);
            });
        }

        internal void DrawLabels()
        {
            foreach (var label in labels) label();
        }
    }

    private static string? F(double? value, string unit = "") =>
        value.HasValue && double.IsFinite(value.Value)
            ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) + (unit == "" ? "" : " " + unit)
            : null;

    private static void DrawTable(XGraphics gfx, double y, double width, PumpHit p, PumpRequest d, PumpReportMetrics r,
        PumpProjectDetails? details, PumpCurvePdfLocale locale, bool usFirst)
    {
        double half = width / 2;
        double rowHeight = d.SecondaryFlow.HasValue ? 7.6 : 8;
        var font = new XFont("CFL", 6.6);
        var sectionFont = new XFont("CFL", 6.85);
        var line = new XPen(XColors.LightGray, .35);
        (string Label, string? Value, bool IsSection) Row(string en, string zh, string? value = null) =>
            (locale.T(en, zh), value, false);
        (string Label, string? Value, bool IsSection) Section(string en, string zh) =>
            (locale.T(en, zh), null, true);
        string? Dual(double? value, string metricUnit, string usUnit, double factor, double offset = 0)
        {
            var metric = F(value, metricUnit);
            var us = F(value * factor + offset, usUnit);
            return metric == null || us == null ? metric ?? us : usFirst ? $"{us} / {metric}" : $"{metric} / {us}";
        }
        string? Flow(double? value) => Dual(value, "m³/h", "US gpm", PumpUnits.GpmPerM3h);
        string? Head(double? value) => Dual(value, "m", "ft", PumpUnits.FeetPerMeter);
        string? Diameter(double? value) => Dual(value, "mm", "in", 1 / 25.4);
        string? Power(double? value) => Dual(value, "kW", "hp", PumpUnits.HpPerKw);
        var ns = r.Ns is null && r.Nss is null ? null :
            (r.Ns?.ToString("0", CultureInfo.InvariantCulture) ?? "-") + " / " +
            (r.Nss?.ToString("0", CultureInfo.InvariantCulture) ?? "-") + " US";
        var factors = r.ViscosityFactors is { } values
            ? string.Join(" / ", values.Select(value => value.ToString("0.000", CultureInfo.InvariantCulture))) : null;
        var viscosity = d.ViscosityCp is null ? null : F(d.ViscosityCp, "cP") + " / " + F(r.ViscosityCst, "cSt");
        (string Label, string? Value, bool IsSection)[] left =
        [
            Row("Item number", "设备位号", details?.Tag), Row("Service", "设备用途", details?.Service),
            Row("Quantity", "数量", F(details?.Quantity)), Row("Customer PO", "客户订单号", details?.CustomerOrder),
            Row("Project", "项目名称", details?.Project), Section("Operating Conditions", "运行工况"),
            Row("Flow, rated", "额定流量", Flow(d.Flow)), Row("Differential head, requested", "要求扬程", Head(d.Head)),
            .. (d.SecondaryFlow is double secondary ? new[]
            {
                Row("Flow, duty point 2", "第二工况流量", Flow(secondary)),
                Row("Head, duty point 2", "第二工况扬程", Head(r.SecondaryHead) ?? locale.T("Outside rated curve", "超出额定曲线范围"))
            } : []),
            Row("NPSH available", "有效汽蚀余量", Head(d.Npsha)), Row("Suction pressure, rated", "额定吸入压力"),
            Row("Suction pressure, maximum", "最大吸入压力"), Row("Site supply frequency", "现场电源频率", F(d.Hz, "Hz")),
            Section("Performance", "泵性能"),
            Row("Speed criteria", "转速条件", d.Rpm != null ? locale.T("Fixed speed", "指定转速") :
                d.Poles is int poles ? locale.Poles(poles) : null),
            Row("Speed, rated", "额定转速", F(p.Rpm, "rpm")), Row("Hydraulic group", "水力组", locale.Group(p.Group)),
            Row("Clearance", "间隙类型", locale.CatalogValue(p.Clearance)),
            Row("Impeller diameter, rated", "额定叶轮直径", Diameter(p.Diameter)),
            Row("Impeller diameter, maximum", "最大叶轮直径", Diameter(p.MaxDiameter)),
            Row("Impeller diameter, minimum", "最小叶轮直径", Diameter(p.MinDiameter)),
            .. (p.TrimHeadAllowancePercent is double allowance
                ? new[] { Row("Trim head allowance", "切割扬程下调", F(allowance, "%")) } : []),
            p.RatingOverride?.Efficiency != null ? Row("Efficiency (manual)", "效率（手动）", F(p.Efficiency, "%")) :
                p.TrimPerformanceEstimated ? Row("Efficiency (est.)", "效率（估算）", F(p.Efficiency, "%")) :
                    Row("Efficiency", "效率", F(p.Efficiency, "%")),
            p.RatingOverride?.Npshr != null ? Row("NPSH required (manual)", "必需汽蚀余量（手动）", Head(p.Npshr)) :
                p.NpshrSource == PdfTrimCurves.AffinityEstimatedNpshr
                    ? Row("NPSH required (affinity est.)", "必需汽蚀余量（相似定律估算）", Head(p.Npshr)) :
                p.NpshrSource == "pdf-shared" ? Row("NPSH required (shared PDF trace)", "必需汽蚀余量（共用原图曲线）", Head(p.Npshr)) :
                p.SourceRpm.HasValue || r.ViscosityCst is > 1 ? Row("NPSH required (est.)", "必需汽蚀余量（估算）", Head(p.Npshr)) :
                    Row("NPSH required", "必需汽蚀余量", Head(p.Npshr)),
            Row("NPSH margin required", "要求汽蚀余量裕度"), Row("Impeller suction", "叶轮吸入形式", locale.CatalogValue(p.Suction)),
            Row("Ns / Nss (rated BEP est.)", "比转速 / 吸入比转速（BEP 估算）", ns),
            Row("MCSF (curve estimate)", "最小连续稳定流量（估算）", Flow(r.McsfFlow)),
            Row("Shutoff head (rated)", "额定叶轮关死扬程", Head(r.ShutoffHead)),
            Row("Head rise to shutoff", "关死扬程升幅", p.Head > 0 ? F((r.ShutoffHead / p.Head - 1) * 100, "%") : null),
            Row("Flow, best efficiency point", "最佳效率点流量", Flow(r.BepFlow)),
            Row("Flow ratio, rated / BEP", "流量比（额定 / BEP）", r.BepFlow > 0 ? F(d.Flow / r.BepFlow * 100, "%") : null),
            Row("Diameter ratio, rated / max", "直径比（额定 / 最大）", F(p.Diameter / p.MaxDiameter * 100, "%")),
            Row("Head ratio, rated / max", "扬程比（额定 / 最大）", F(r.HeadRatio, "%")),
            r.MixedStages && factors != null ? Row("Cq / Ch / Ce (main) / Cn (inlet)", "Cq / Ch / Ce（后续级）/ Cn（首级）", factors) :
                Row("Cq / Ch / Ce / Cn", "Cq / Ch / Ce / Cn", factors),
            p.ImpellerArrangement == null ? Row("Orientation", "安装形式", locale.CatalogValue(p.Orientation)) :
                Row("Orientation / arrangement", "安装 / 叶轮布置",
                    locale.CatalogValue(p.Orientation) + " / " + locale.CatalogValue(p.ImpellerArrangement))
        ];
        var right = new[]
        {
            Row("Pump type / size", "泵型 / 规格", p.ModelSeries + " / " + p.Size), Row("Stages", "级数", F(p.Stages)),
            Row("Curve number", "曲线编号", locale.CurveNumber(p.Curve)), Row("Date last saved", "最后保存日期"),
            Row("Client", "客户名称", details?.Client), Section("Liquid", "输送介质"),
            Row("Liquid type", "介质名称", details?.Liquid), Row("Additional liquid description", "介质补充说明"),
            Row("Solids diameter, maximum", "最大固体颗粒直径"), Row("Solids concentration, volume", "固体体积浓度"),
            Row("Temperature, rated", "额定温度", Dual(d.Temperature, "°C", "°F", 1.8, 32)), Row("Temperature, maximum", "最高温度"),
            Row("Fluid density, rated", "额定介质密度", Dual(d.Density, "kg/m³", "lb/ft³", 0.3048 * 0.3048 * 0.3048 / 0.45359237)),
            Row("Fluid density, maximum", "最大介质密度"),
            Row("Viscosity, rated", "额定黏度", viscosity), Row("Vapor pressure, rated", "额定蒸气压"),
            Section("Material", "材质"), Row("Material selected", "选用材质", details?.Material),
            Section("Pressure Data", "压力数据"), Row("Outlet pressure", "排出压力"),
            Row("Maximum working pressure", "最大工作压力"), Row("Max. allowable working pressure", "最大允许工作压力"),
            Row("Max. allowable suction pressure", "最大允许吸入压力"), Row("Hydrostatic test pressure", "水压试验压力"),
            Section("Driver & Power Data", "驱动与功率数据"),
            Row("Driver sizing specification", "驱动机选型依据", p.MotorKw != null ? locale.T("Rated shaft power", "额定轴功率") : null),
            Row("Margin over specification", "功率裕量", p.MotorKw != null ? F(r.MotorMargin, "%") : null),
            Row("Service factor", "使用系数"), Row("Power, hydraulic", "水力功率", Power(r.HydraulicPower)),
            p.TrimPerformanceEstimated && p.RatingOverride?.Efficiency == null
                ? Row("Shaft power, rated (est.)", "额定轴功率（估算）", Power(p.Power))
                : Row("Shaft power, rated", "额定轴功率", Power(p.Power)),
            Row("Power, max, rated diameter", "额定叶轮最大功率", Power(r.PeakPower)),
            Row("Minimum recommended motor", "最小推荐电机功率", Power(p.MotorKw)), Row("Safety power", "安全功率")
        };
        gfx.DrawRectangle(XBrushes.LightGray, Margin, y, width, 5 * rowHeight);
        DrawColumn(left, Margin + 4);
        DrawColumn(right, Margin + half + 4);

        void DrawColumn((string Label, string? Value, bool IsSection)[] rows, double x)
        {
            for (int i = 0; i < rows.Length; i++)
            {
                var (label, value, isSection) = rows[i];
                double top = y + i * rowHeight;
                double valueX = x + half * locale.ValueColumn;
                if (isSection)
                {
                    gfx.DrawString(label, sectionFont, XBrushes.Black, new XRect(x, top, half - 8, rowHeight),
                        XStringFormats.CenterLeft);
                    gfx.DrawLine(line, x, top + rowHeight, x + half - 8, top + rowHeight);
                    continue;
                }
                DrawCell(label, x, top, valueX - x - 3);
                gfx.DrawString(":", font, XBrushes.Black, new XRect(valueX, top, 6, rowHeight), XStringFormats.CenterLeft);
                DrawCell(string.IsNullOrWhiteSpace(value) ? "-" : value.Trim(), valueX + 6, top, x + half - 8 - valueX - 6);
            }
        }

        void DrawCell(string text, double x, double top, double available)
        {
            var cellFont = font;
            if (gfx.MeasureString(text, cellFont).Width > available)
                cellFont = new XFont("CFL", 5.75);
            if (gfx.MeasureString(text, cellFont).Width > available)
            {
                var clipped = new System.Text.StringBuilder();
                foreach (var rune in text.EnumerateRunes())
                {
                    if (gfx.MeasureString(clipped.ToString() + rune + "…", cellFont).Width > available) break;
                    clipped.Append(rune.ToString());
                }
                text = clipped.ToString() + "…";
            }
            gfx.DrawString(text, cellFont, XBrushes.Black, new XRect(x, top, available, rowHeight), XStringFormats.CenterLeft);
        }
    }
}
