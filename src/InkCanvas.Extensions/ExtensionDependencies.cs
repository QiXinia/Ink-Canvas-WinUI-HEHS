using System.Text.RegularExpressions;
using InkCanvas.Extensibility;

namespace InkCanvas.Extensions;

/// <summary>Resolve only direct declarations. A reported capability does not grant a permission.</summary>
public static class ExtensionDependencies
{
    public const int MaxCount = 32;
    internal const int MaxDepth = 64;

    internal static void Validate(ExtensionManifest manifest, Regex identifier)
    {
        var dependencies = manifest.Dependencies.ToHashSet(StringComparer.Ordinal);
        if (manifest.Requirements is null || manifest.Provides is null ||
            dependencies.Count != manifest.Dependencies.Length || dependencies.Count > MaxCount ||
            dependencies.Contains(manifest.Id) || manifest.Requirements.Length > MaxCount ||
            manifest.Provides.Length > MaxCount || manifest.Provides.Any(id => id is null || !identifier.IsMatch(id)) ||
            manifest.Provides.Distinct(StringComparer.Ordinal).Count() != manifest.Provides.Length)
            throw new InvalidDataException("Invalid extension dependencies or provided capabilities.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in manifest.Requirements)
        {
            if (rule?.Id is null || !identifier.IsMatch(rule.Id) || rule.Id == manifest.Id ||
                !seen.Add(rule.Id) || rule.Optional == dependencies.Contains(rule.Id) ||
                rule.Capability is not null && !identifier.IsMatch(rule.Capability))
                throw new InvalidDataException("Invalid dependency rule. Every required ID must also appear in Dependencies.");
            var min = Bound(rule.MinimumVersion);
            var end = Bound(rule.MaximumVersionExclusive);
            if (min is not null && end is not null && min >= end)
                throw new InvalidDataException("Empty dependency version interval.");
        }
        if (dependencies.Count + manifest.Requirements.Count(r => r.Optional) > MaxCount)
            throw new InvalidDataException("Too many dependency declarations.");
    }

    // The lower bound is inclusive and the upper bound is exclusive on all platforms.
    // Existing v1 manifests may still contain 1.2 or 1.2.3.4.
    private static Version Bound(string text)
    {
        if (text is null) return null;
        if (text.Length > 43 || !Version.TryParse(text, out var version) || version.ToString() != text)
            throw new InvalidDataException("Invalid numeric dependency version.");
        return Normalized(version);
    }

    private static Version Normalized(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

    internal static IEnumerable<ExtensionRequirement> Rules(ExtensionManifest manifest)
    {
        foreach (var id in manifest.Dependencies)
            yield return manifest.Requirements.FirstOrDefault(x => x.Id == id) ?? new ExtensionRequirement { Id = id };
        foreach (var rule in manifest.Requirements)
            if (rule.Optional) yield return rule;
    }

    public static ExtensionDependency Resolve(ExtensionRequirement rule, ExtensionManifest provider, ExtensionState state)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (provider is not null && provider.Id != rule.Id) throw new ArgumentException("Provider identity mismatch.");
        ExtensionDependency Result(DependencyState status) =>
            new(rule.Id, state == ExtensionState.NotInstalled ? null : provider?.Version, rule.Capability, rule.Optional, status)
            { MinimumVersion = rule.MinimumVersion, MaximumVersionExclusive = rule.MaximumVersionExclusive };
        if (provider is null || state == ExtensionState.NotInstalled) return Result(DependencyState.Missing);
        if (state == ExtensionState.Disabled) return Result(DependencyState.Disabled);
        if (provider.Version is not { Length: <= 43 } || !Version.TryParse(provider.Version, out var version) ||
            version.ToString() != provider.Version) return Result(DependencyState.IncompatibleVersion);
        var actual = Normalized(version);
        if (Bound(rule.MinimumVersion) is { } min && actual < min ||
            Bound(rule.MaximumVersionExclusive) is { } end && actual >= end)
            return Result(DependencyState.IncompatibleVersion);
        if (rule.Capability is not null && !provider.Provides.Contains(rule.Capability, StringComparer.Ordinal))
            return Result(DependencyState.CapabilityMissing);
        return Result(state == ExtensionState.Running ? DependencyState.Ready : DependencyState.Unavailable);
    }

    internal static string Reason(ExtensionDependency dependency) => dependency.State switch
    {
        DependencyState.Cycle => $"Dependency cycle: {dependency.Id}",
        DependencyState.Disabled => $"Required extension disabled: {dependency.Id}",
        DependencyState.Missing => $"Required extension missing: {dependency.Id}",
        DependencyState.IncompatibleVersion => $"Incompatible extension version: {dependency.Id} ({dependency.Version})",
        DependencyState.CapabilityMissing => $"Required capability unavailable: {dependency.Id} / {dependency.Capability}",
        _ => $"Required extension unavailable: {dependency.Id}"
    };
}
