namespace ModernTubeDownloader.Tests;

// Report an absent lab prerequisite at discovery. Losing it after discovery
// must fail the run rather than turn a test with no assertions into a pass.
internal sealed class OptInFactAttribute : FactAttribute
{
    public OptInFactAttribute(params string[] names)
    {
        var missing = names.Where(name => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name))).ToArray();
        if (missing.Length > 0)
            Skip = $"Missing opt-in configuration: {string.Join(", ", missing)}.";
    }

    public static string Require(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException($"Missing opt-in configuration: {name}.")
            : value;
    }
}
