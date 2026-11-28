namespace InkCanvas.Host.Contracts;

public interface IInfiniteBoardService
{
    bool ActivateExisting();
    void Open();
}

public interface IInfiniteBoardWorkspace : IDocumentWorkspace
{
    Task InsertImageAsync();
}
