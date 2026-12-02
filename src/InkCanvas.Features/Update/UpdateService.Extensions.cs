using System.Runtime.InteropServices;
using InkCanvas.Core.Update;

namespace InkCanvas.Features.Update;

public sealed partial class UpdateService
{
    public async Task<IReadOnlyList<ExtensionRelease>> GetExtensionsAsync(CancellationToken token = default)
    {
        string json = await GetReleaseFeedAsync(token).ConfigureAwait(false);
        return ExtensionFeed.Parse(json, Repository, PackageArchitecture, RuntimeInformation.OSArchitecture);
    }
}
