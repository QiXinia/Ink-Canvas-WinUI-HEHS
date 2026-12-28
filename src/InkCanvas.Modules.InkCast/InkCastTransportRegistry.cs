using System.Net.NetworkInformation;
using InkCanvas.Host.Contracts;

namespace InkCanvas.Modules.InkCast;

internal sealed class InkCastTransportRegistry : IInkCastTransportRegistry
{
    private readonly List<Registration> _providers = [];
    internal IReadOnlyList<Registration> Providers => _providers;
    internal event Action Changed;

    public IDisposable Register(IInkCastTransportProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_providers.Any(registration => ReferenceEquals(registration.Provider, provider)))
            throw new InvalidOperationException("The InkCast transport is already registered.");
        var registration = new Registration(this, provider);
        _providers.Add(registration);
        Changed?.Invoke();
        return registration;
    }

    internal bool OwnsInterface(NetworkInterface adapter) => adapter.Description.StartsWith("EasyTier", StringComparison.OrdinalIgnoreCase)
        || adapter.Description.Contains("Wintun", StringComparison.OrdinalIgnoreCase)
            && (adapter.Name.StartsWith("EasyTier", StringComparison.OrdinalIgnoreCase) || adapter.Name.StartsWith("et_", StringComparison.OrdinalIgnoreCase))
        || _providers.Any(registration => registration.Provider.OwnsInterface(adapter));

    internal sealed class Registration(InkCastTransportRegistry owner, IInkCastTransportProvider provider) : IDisposable
    {
        private readonly CancellationTokenSource _lifetime = new();
        private bool _disposed;
        internal IInkCastTransportProvider Provider => provider;
        internal CancellationToken Lifetime => _lifetime.Token;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            owner._providers.Remove(this);
            try { _lifetime.Cancel(); }
            finally
            {
                _lifetime.Dispose();
                owner.Changed?.Invoke();
            }
        }
    }
}
