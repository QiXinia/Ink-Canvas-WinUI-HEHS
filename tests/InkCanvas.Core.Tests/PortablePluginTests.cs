using System.Text.Json;
using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed class PortablePluginTests
{
    private sealed record Example(string Name, ExtensionState ProviderState, string Version, string Provided,
        string Minimum, string Maximum, string Capability, bool Optional, string Expected);

    [Fact]
    public void ResolvesSharedMobileCases()
    {
        var cases = JsonSerializer.Deserialize<Example[]>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Shared", "dependency-cases.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
            { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter<ExtensionState>() } });
        Assert.NotEmpty(cases!);
        foreach (var item in cases!)
        {
            const string providerId = "inkcanvas.inkcast";
            var rule = new ExtensionRequirement
            {
                Id = providerId, MinimumVersion = NullIfEmpty(item.Minimum), MaximumVersionExclusive = NullIfEmpty(item.Maximum),
                Capability = NullIfEmpty(item.Capability), Optional = item.Optional
            };
            var provider = new ExtensionManifest
            {
                Id = providerId, Version = item.Version, Name = "InkCast", EntryType = "Example.Provider",
                Provides = item.Provided.Length > 0 ? [item.Provided] : []
            };
            ExtensionPackages.Validate(provider);
            ExtensionPackages.Validate(new ExtensionManifest
            {
                Id = "inkcanvas.example", Version = "1.0", Name = "Example", EntryType = "Example.Consumer",
                Dependencies = item.Optional ? [] : [providerId], Requirements = [rule]
            });
            var resolved = ExtensionDependencies.Resolve(rule, provider, item.ProviderState);
            Assert.Equal(item.Name + "/" + item.Expected, item.Name + "/" + resolved.State);
            Assert.Equal(item.Optional, resolved.Optional);
            Assert.Equal(item.ProviderState == ExtensionState.NotInstalled ? null : provider.Version, resolved.Version);
        }
        static string? NullIfEmpty(string input) => input.Length == 0 ? null : input;
    }
}
