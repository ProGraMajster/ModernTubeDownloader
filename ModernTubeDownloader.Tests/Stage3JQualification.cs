namespace ModernTubeDownloader.Tests;

internal static class Stage3JQualification
{
    private const string Evidence = "MTD_STAGE3J_EVIDENCE";
    internal static string? Missing(bool secondVolume = false)
    {
        if (Environment.GetEnvironmentVariable(Evidence) is not { Length: > 0 } evidence ||
            !Path.IsPathFullyQualified(evidence)) return $"Set {Evidence} to a fresh absolute evidence directory.";
        foreach (var tool in new[] { "YTDLP", "FFMPEG", "FFPROBE", "DENO" })
        {
            var name = "MTD_STAGE3A_" + tool;
            if (Environment.GetEnvironmentVariable(name) is not { Length: > 0 } path ||
                !Path.IsPathFullyQualified(path) || !File.Exists(path)) return $"Set {name} to the verified executable.";
        }
        if (secondVolume && (Environment.GetEnvironmentVariable("MTD_STAGE3J_SECOND_VOLUME") is not { Length: > 0 } volume ||
            !Path.IsPathFullyQualified(volume))) return "Set MTD_STAGE3J_SECOND_VOLUME to an isolated directory on a second volume.";
        return null;
    }

    internal static bool Required => Environment.GetEnvironmentVariable("MTD_STAGE3J_REQUIRE") == "1";
    internal static string RequireEvidence(bool secondVolume = false)
    {
        Assert.Null(Missing(secondVolume));
        return Environment.GetEnvironmentVariable(Evidence)!;
    }
}

public sealed class Stage3JMediaFactAttribute : FactAttribute
{
    public Stage3JMediaFactAttribute(bool secondVolume = false)
    {
        if (!Stage3JQualification.Required) Skip = Stage3JQualification.Missing(secondVolume);
    }
}

public sealed class Stage3JMediaTheoryAttribute : TheoryAttribute
{
    public Stage3JMediaTheoryAttribute()
    {
        if (!Stage3JQualification.Required) Skip = Stage3JQualification.Missing();
    }
}
