using InkCanvas.Extensibility;
using InkCanvas.Extensions;
using InkCanvas.Modules.InkCast;
using Xunit;

namespace InkCanvas.Core.Tests;

public sealed partial class ExtensionRuntimeTests
{
    [Fact]
    public void LiveModuleSwitchStopsRequiredConsumersAndRespectsSavedPreferences()
    {
        const string inkCast = "inkcanvas.inkcast";
        const string easyTier = "inkcanvas.easytier";
        using var runtime = new ModuleRuntime();
        var stopped = new List<string>();
        Action previousCallback = null;
        int invoked = 0;
        runtime.Register(Manifest(inkCast) with { Version = "1.1.0", Provides = [Transport.Capability] },
            () => new Module(scope =>
            {
                previousCallback ??= scope.Protect(() => invoked++);
                scope.RegisterCommand(new("open", "InkCast", null, "icon", CommandPlacement.Insert), () => Task.CompletedTask);
            }, () => stopped.Add(inkCast)));
        runtime.Register(Manifest(easyTier, inkCast) with { Requirements = [Transport] },
            () => new Module(_ => { }, () => stopped.Add(easyTier)));
        runtime.Register(Manifest("module.observer") with { Requirements = [Transport with { Optional = true }] },
            () => new Module(_ => { }, () => stopped.Add("module.observer")));
        var disabled = new HashSet<string>();
        runtime.Start(disabled);
        var open = Assert.Single(runtime.Commands);

        disabled.Add(inkCast);
        runtime.ApplyEnabledPreference(inkCast, disabled);
        Assert.Equal(new[] { easyTier, inkCast }, stopped);
        Assert.False(runtime.TryExecuteCommand(open, out _));
        Assert.Equal(DependencyState.Disabled, Assert.Single(runtime.Dependencies(easyTier)).State);
        Assert.Equal(ExtensionState.Running, runtime.Status.Single(item => item.Id == "module.observer").State);

        disabled.Add(easyTier);
        runtime.ApplyEnabledPreference(easyTier, disabled);
        disabled.Remove(inkCast);
        runtime.ApplyEnabledPreference(inkCast, disabled);
        Assert.Single(runtime.Commands);
        Assert.Equal(ExtensionState.Disabled, runtime.Status.Single(item => item.Id == easyTier).State);
        previousCallback();
        Assert.Equal(0, invoked);

        disabled.Remove(easyTier);
        runtime.ApplyEnabledPreference(easyTier, disabled);
        Assert.Equal(DependencyState.Ready, Assert.Single(runtime.Dependencies(easyTier)).State);
        Assert.Equal(ExtensionState.Running, runtime.Status.Single(item => item.Id == easyTier).State);
    }
}

public sealed class InkCastRemoteImageStateTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LateFramesCannotReplaceAClosedOrRevokedLiveImage(bool screen)
    {
        var kind = screen ? InkCastContent.ScreenJpeg : InkCastContent.LiveJpeg;
        var state = new InkCastRemoteImageState(kind);
        Assert.True(state.Accepts(kind));
        Assert.False(state.Accepts(InkCastContent.Pdf));
        Assert.True(state.End(discard: false));
        Assert.False(state.Accepts(kind));
        Assert.False(state.Discarded);
        Assert.True(state.End(discard: true));
        Assert.True(state.Discarded);
        Assert.False(state.IsLive);
        Assert.False(state.Accepts(kind));
        Assert.False(state.End(discard: false));
        Assert.True(state.Discarded);
    }

    [Fact]
    public void RevokedMediaRefusesEveryRemoteImageAndDocument()
    {
        var state = new InkCastRemoteImageState(liveKind: null);
        Assert.True(state.Accepts(InkCastContent.Jpeg));
        Assert.True(state.Accepts(InkCastContent.Pdf));
        Assert.True(state.End(discard: true));
        Assert.All(Enum.GetValues<InkCastContent>(), kind => Assert.False(state.Accepts(kind)));
    }
}
