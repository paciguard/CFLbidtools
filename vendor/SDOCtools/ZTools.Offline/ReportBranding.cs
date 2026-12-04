using System.IO;

namespace ZTools.Offline;

public static class ReportBranding
{
    public const string CflCompany = "大连凯乐泵业有限公司";
    public const string RisenCompany = "大连瑞升泵业有限公司";

    public static bool IsRisen(string company) =>
        company?.Trim() is RisenCompany or "大连瑞升" or "大连瑞升泵业" or "瑞升";

    public static string CompanyName(string company) => IsRisen(company) ? RisenCompany : CflCompany;

    public static Stream OpenRisenLogo() =>
        typeof(ReportBranding).Assembly.GetManifestResourceStream("ZTools.Branding.RisenPump.jpg")
        ?? throw new InvalidOperationException("缺少瑞升 PDF 标志资源。");
}
