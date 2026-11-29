using System.Reflection;

internal sealed record WorkbenchVersion(string Version, string? BuildNumber, string Notes, string[] Revisions,
    int? ApplicationSourceLines, int? ProjectSourceLines)
{
    internal static WorkbenchVersion Current { get; } = Load();

    private static WorkbenchVersion Load()
    {
        var assembly = typeof(WorkbenchVersion).Assembly;
        using var stream = assembly.GetManifestResourceStream("CflWorkbench.Revisions");
        using var revisions = stream == null ? null : new StreamReader(stream);
        using var notes = new StreamReader(assembly.GetManifestResourceStream("CflWorkbench.Changelog")
            ?? throw new InvalidOperationException("The bundled version notes are missing."));

        var metadata = assembly.GetCustomAttributes<AssemblyMetadataAttribute>().ToArray();
        string? Read(string key) => metadata.FirstOrDefault(attribute => attribute.Key == key)?.Value;
        int? Count(string key) => int.TryParse(Read(key), out var lines) ? lines : null;
        return new(assembly.GetName().Version!.ToString(3), Read("CflBuildNumber"), notes.ReadToEnd(),
            revisions?.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [],
            Count("CflAppLines"), Count("CflProjectLines"));
    }
}
