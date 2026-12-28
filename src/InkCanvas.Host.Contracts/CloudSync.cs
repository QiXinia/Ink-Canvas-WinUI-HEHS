using InkCanvas.Core.Presentation;

namespace InkCanvas.Host.Contracts;

public interface ICloudSyncHost
{
    string DataDirectory { get; }
    string DefaultDirectory { get; }
    event Action<string> BoardSaved;
    event Action PreferencesSaved;
    Task<string> SaveSnapshotAsync(CancellationToken token);
    string ExportPreferences();
    void ImportPreferences(string json);
}

public interface ICloudSyncService
{
    Task SyncAsync();
}

public sealed record CloudPresentation(string Id, string Kind, string Title, int Revision);
public sealed record CloudPresentationFrame(int Revision, byte[] Jpeg = null, ExperimentFrame Experiment = null);

public interface ICloudPresentationService
{
    ICloudPresentationConnection OpenPresentationConnection();
}

public interface ICloudPresentationConnection
{
    CancellationToken AccountLifetime { get; }
    Task<CloudPresentation[]> ListAsync(CancellationToken token);
    Task<CloudPresentation> StartAsync(string kind, string title, CancellationToken token);
    Task PublishAsync(CloudPresentation session, CloudPresentationFrame frame, CancellationToken token);
    Task<CloudPresentationFrame> ReceiveAsync(CloudPresentation session, int after, CancellationToken token);
    Task StopAsync(CloudPresentation session, CancellationToken token);
}
