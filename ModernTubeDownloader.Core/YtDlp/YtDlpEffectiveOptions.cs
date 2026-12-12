using System.Collections.Immutable;
using ModernTubeDownloader.Models;

namespace ModernTubeDownloader.Core.YtDlp;

public sealed record YtDlpRuntimeIdentity(string Version, string Variant, string Sha256);

public enum YtDlpArgumentKind { Text, Integer, Decimal }

public abstract record YtDlpArgument(YtDlpArgumentKind Kind)
{
    public sealed record Text(string Value) : YtDlpArgument(YtDlpArgumentKind.Text);
    public sealed record Integer(long Value) : YtDlpArgument(YtDlpArgumentKind.Integer);
    public sealed record Decimal(decimal Value) : YtDlpArgument(YtDlpArgumentKind.Decimal);

    public sealed override string ToString() => $"<{Kind}>";
}

public sealed record YtDlpOptionInput(string Spelling, ImmutableArray<YtDlpArgument> Arguments, bool Reset = false,
    bool RestoreDefaults = false);

public sealed record YtDlpOptionPolicy(ImmutableArray<YtDlpArgumentKind> Parameters,
    ImmutableHashSet<YtDlpOperation> Operations, bool Repeatable = false,
    ImmutableHashSet<string>? Conflicts = null, YtDlpToolRequirement RequiredTools = YtDlpToolRequirement.None,
    string? ChoiceGroup = null, ImmutableHashSet<string>? RequiresAny = null);

public sealed record YtDlpCapabilityProfile(ExecutionTarget Target, YtDlpCatalogIdentity Catalog, YtDlpRuntimeIdentity Runtime,
    YtDlpToolRequirement AvailableTools, ImmutableDictionary<string, YtDlpOptionPolicy> Options);

public enum YtDlpConfigurationLevel { Defaults, Preset, Job, Global }
public enum YtDlpOptionIssue { TargetMismatch, RuntimeMismatch, UnknownOption, UnavailableInContext, InvalidArguments, Conflict, ToolUnavailable, MissingDependency }

public sealed record YtDlpOptionRejection(YtDlpOptionIssue Issue, string? OptionName = null);

public sealed record YtDlpEffectiveOption(string Name, ImmutableArray<YtDlpArgument> Arguments,
    YtDlpConfigurationLevel Level);

public sealed class YtDlpEffectiveOptions
{
    internal YtDlpEffectiveOptions(ExecutionTarget target, YtDlpCatalogIdentity catalog, YtDlpRuntimeIdentity runtime,
        YtDlpOperationContract operation, ImmutableArray<YtDlpEffectiveOption> options)
    {
        Target = target;
        Catalog = catalog;
        Runtime = runtime;
        Operation = operation;
        Options = options;
    }

    public ExecutionTarget Target { get; }
    public YtDlpCatalogIdentity Catalog { get; }
    public YtDlpRuntimeIdentity Runtime { get; }
    public YtDlpOperationContract Operation { get; }
    public ImmutableArray<YtDlpEffectiveOption> Options { get; }

    public string RedactedPreview() => string.Join(' ', Options.SelectMany(option =>
        new[] { option.Name }.Concat(option.Arguments.Select(argument => argument.ToString()))));
}

public sealed record YtDlpOptionResolution(YtDlpEffectiveOptions? Snapshot, ImmutableArray<YtDlpOptionRejection> Issues);

public static class YtDlpOptionResolver
{
    public static YtDlpOptionResolution Resolve(YtDlpOptionCatalog catalog, YtDlpCapabilityProfile profile,
        YtDlpRuntimeIdentity leasedRuntime, ExecutionTarget target, YtDlpOperationContract operation,
        ImmutableArray<YtDlpOptionInput> defaults, ImmutableArray<YtDlpOptionInput> preset,
        ImmutableArray<YtDlpOptionInput> job) =>
        Resolve(catalog, profile, leasedRuntime, target, operation, defaults, [], preset, job);

    public static YtDlpOptionResolution Resolve(YtDlpOptionCatalog catalog, YtDlpCapabilityProfile profile,
        YtDlpRuntimeIdentity leasedRuntime, ExecutionTarget target, YtDlpOperationContract operation,
        ImmutableArray<YtDlpOptionInput> defaults, ImmutableArray<YtDlpOptionInput> global,
        ImmutableArray<YtDlpOptionInput> preset, ImmutableArray<YtDlpOptionInput> job)
    {
        if (profile.Target != target)
            return new(null, [new(YtDlpOptionIssue.TargetMismatch)]);
        if (profile.Catalog != catalog.Identity || profile.Runtime != leasedRuntime)
            return new(null, [new(YtDlpOptionIssue.RuntimeMismatch)]);

        var issues = ImmutableArray.CreateBuilder<YtDlpOptionRejection>();
        var effective = new List<YtDlpEffectiveOption>();
        YtDlpEffectiveOption[] defaultOptions = [];
        Apply(defaults, YtDlpConfigurationLevel.Defaults);
        defaultOptions = effective.ToArray();
        Apply(global, YtDlpConfigurationLevel.Global);
        Apply(preset, YtDlpConfigurationLevel.Preset);
        Apply(job, YtDlpConfigurationLevel.Job);

        var names = effective.Select(option => option.Name).ToHashSet(StringComparer.Ordinal);
        var requiredTools = operation.RequiredTools;
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            var policy = profile.Options[name];
            if (policy.Conflicts?.Overlaps(names) == true)
                issues.Add(new(YtDlpOptionIssue.Conflict, name));
            if (policy.RequiresAny is { } requires && !requires.Overlaps(names))
                issues.Add(new(YtDlpOptionIssue.MissingDependency, name));
            requiredTools |= policy.RequiredTools;
        }
        if ((profile.AvailableTools & requiredTools) != requiredTools)
            issues.Add(new(YtDlpOptionIssue.ToolUnavailable));

        return issues.Count == 0
            ? new(new(target, catalog.Identity, leasedRuntime, operation with { RequiredTools = requiredTools }, [.. effective]), [])
            : new(null, issues.ToImmutable());

        void Apply(ImmutableArray<YtDlpOptionInput> inputs, YtDlpConfigurationLevel level)
        {
            if (inputs.IsDefaultOrEmpty) return;
            var choices = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var input in inputs)
            {
                var definition = catalog.FindExact(input.Spelling);
                if (definition is null)
                {
                    issues.Add(new(YtDlpOptionIssue.UnknownOption));
                    continue;
                }

                var name = definition.Name;
                if (!profile.Options.TryGetValue(name, out var policy) || !policy.Operations.Contains(operation.Operation))
                {
                    issues.Add(new(YtDlpOptionIssue.UnavailableInContext, name));
                    continue;
                }
                var clears = input.Reset || input.RestoreDefaults;
                if (clears ? !input.Arguments.IsDefaultOrEmpty || input.Reset && input.RestoreDefaults :
                    input.Arguments.IsDefault || input.Arguments.Length != definition.Arity ||
                    !input.Arguments.Select(argument => argument?.Kind).SequenceEqual(policy.Parameters.Select(kind => (YtDlpArgumentKind?)kind)))
                {
                    issues.Add(new(YtDlpOptionIssue.InvalidArguments, name));
                    continue;
                }
                var group = policy.ChoiceGroup ?? name;
                if (!clears && choices.TryGetValue(group, out var previous) && previous != name)
                {
                    issues.Add(new(YtDlpOptionIssue.Conflict, name));
                    continue;
                }
                if (clears || !policy.Repeatable || policy.ChoiceGroup is not null)
                    effective.RemoveAll(option => (profile.Options[option.Name].ChoiceGroup ?? option.Name) == group);
                if (!clears)
                {
                    choices[group] = name;
                    effective.Add(new(name, input.Arguments, level));
                }
                else
                {
                    choices.Remove(group);
                    if (input.RestoreDefaults)
                        effective.AddRange(defaultOptions.Where(option => (profile.Options[option.Name].ChoiceGroup ?? option.Name) == group));
                }
            }
        }
    }
}
