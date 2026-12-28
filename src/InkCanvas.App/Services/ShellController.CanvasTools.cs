using InkCanvas.Core.History;
using InkCanvas.Core.Ink;
using InkCanvas.Core.Localization;
using InkCanvas.Host.Contracts;
using InkCanvas.Ink;
using Microsoft.UI.Xaml;

namespace InkCanvas.App.Services;

public sealed partial class ShellController
{
    internal ICanvasToolsHost CanvasToolsTestHost => new CanvasToolsHost(this);
    private event Action CanvasToolTargetChanged;
    // Returning from annotation can restore the very same BoardWindow. Revoke
    // the old handle even when the window and all page instances are reused.
    private long _boardControlGeneration;
    private sealed partial class CanvasToolsHost(ShellController shell) : ICanvasToolsHost, IInteractionHintsHost,
        IBoardPageControlHost, IInkCastPresentationHost, IInkCastBoardChartHost
    {
        public IAiDocumentBridge DocumentAi => shell._documentAi;
        public ICloudPresentationService CloudPresentations => shell.Services.Modules.GetExport<ICloudPresentationService>();
        public string DataDirectory => shell.Services.Store.Directory;
        public string ArchiveDirectory => Core.Settings.ArchivePolicy.ResolveDirectory(shell.Services.Settings.Archive.DefaultDirectory);
        public CanvasToolTarget CaptureTarget() => new(shell.ActiveController, shell.DocumentActive ? "document" : shell._sideBoardTarget ? "sideboard" : shell._board is null ? "screen" : "board", !shell.DocumentActive || shell._documentWorkspace.CanEdit);
        public bool IsCurrent(CanvasToolTarget target) => !shell._disposed && !shell._exiting && ReferenceEquals(target.Controller, shell.ActiveController);
        public event Action TargetChanged { add => shell.CanvasToolTargetChanged += value; remove => shell.CanvasToolTargetChanged -= value; }
        public void ConfigureWindow(Window window, int width = 1180, int height = 880) => new DocumentHost(shell).ConfigureWindow(window, width, height);
        public void ConfigureNormalWindow(Window window, int width = 1180, int height = 880)
            => new DocumentHost(shell).ConfigureWindow(window, width, height, topmost: false);
        public void OpenSettingsPage(string category) => shell.OpenSettingsPage(category);
        public void EnsureVisible(CanvasToolTarget target)
        {
            if (!IsCurrent(target) || target.Kind != "screen") return;
            shell.Overlay.SetInteractionMode(clickThrough: false, inkVisible: true);
            shell.OnControllerToolChanged();
        }

        public Func<int, BoardPageStatus> CaptureBoardNavigation()
        {
            var window = shell._board;
            if (window is null || shell._sideBoardTarget || shell._boardSwitching || shell._disposed || shell._exiting)
                return null;
            var board = shell.Services.Board;
            long generation = shell._boardControlGeneration;
            long structure = board.PageStructureVersion;
            bool Current() => !shell._disposed && !shell._exiting && !shell._boardSwitching &&
                !shell._sideBoardTarget && shell._boardControlGeneration == generation &&
                ReferenceEquals(shell._board, window) && ReferenceEquals(shell.Services.Board, board) &&
                board.PageStructureVersion == structure && window.AvailableForPageControl;
            if (!Current()) return null;
            return step =>
            {
                if (step < -1 || step > 1 || !Current()) return null;
                bool busy = window.BusyForPageControl;
                if (step != 0 && !busy) window.NavigateExistingPage(board.CurrentIndex + step);
                return Current() ? new BoardPageStatus(board.CurrentIndex + 1, board.PageCount, busy) : null;
            };
        }

        public Func<FrameworkElement> CapturePresentationBoard()
        {
            if (shell._board is not { AvailableForPageControl: true } board || shell._sideBoardTarget) return null;
            long generation = shell._boardControlGeneration;
            return () => !shell._disposed && !shell._exiting && shell._boardControlGeneration == generation
                && ReferenceEquals(shell._board, board) && board.AvailableForPageControl && !shell._sideBoardTarget
                ? board.PresentationSurface : null;
        }

        public bool InsertPresentationImage(CanvasToolTarget target, string name, byte[] png, int width, int height)
        {
            if (target.Kind != "board" || !IsCurrent(target) || shell._board is not { } board ||
                !target.CanEdit || target.Controller.HasActiveInteraction || target.Controller.Playback is not null)
                return false;
            var viewport = target.Controller.ViewCenter * 2;
            var asset = ImageImport.Place(name, png, "image/png", new(width, height), viewport, target.Controller.ViewTransform);
            return board.InsertImage(asset);
        }

        public Task OpenPresentationPdfAsync(string path) => shell.OpenPdfAsync(path);

        public Task ImportPresentationPdfAsync(string path) =>
            shell.Services.Modules.GetExport<IPdfWorkspaceService>() is { } pdf
                ? pdf.ImportToBoardAsync(path)
                : shell.NotifyAsync(Loc.T("app.notice.pdfModuleMissing.title"), Loc.T("app.notice.pdfModuleMissing.message"));

        public bool SwitchToMouse(CanvasToolTarget target, IReadOnlyList<InkStroke> dots)
        {
            if (!IsCurrent(target) || target.Kind != "screen" || shell.Overlay.ClickThrough || target.Controller.HasActiveInteraction) return false;
            var controller = target.Controller;
            var candidates = dots.ToHashSet();
            var removed = controller.Document.Strokes.Select((stroke, index) => (Index: index, Stroke: stroke))
                .Where(item => candidates.Contains(item.Stroke)).ToArray();
            var strokes = removed.Select(item => item.Stroke).ToArray();
            if (strokes.Length > 0)
            {
                controller.Document.RemoveAll(strokes);
                controller.History.Push(new DelegateAction(Loc.T("app.shell.undo.clearMistap"), () => controller.Document.RemoveAll(strokes),
                    () => controller.Document.InsertRange(removed)));
            }
            shell.ToggleClickThrough();
            return true;
        }
        public bool CommitShape(CanvasToolTarget target, IReadOnlyList<InkStroke> strokes, IReadOnlyList<InkStroke> replaced = null)
        {
            if (!IsCurrent(target) || !target.CanEdit || strokes.Count == 0 || target.Controller.HasActiveInteraction || target.Controller.Playback is not null) return false;
            var controller = target.Controller;
            var old = (replaced ?? Array.Empty<InkStroke>()).ToArray();
            int inkLayer = controller.ActiveInkLayer;
            if (old.Any(stroke => stroke.InkLayerIndex != inkLayer || !controller.Document.Strokes.Contains(stroke))) return false;
            var oldSet = old.ToHashSet();
            var indices = controller.Document.Strokes.Select((stroke, index) => (Index: index, Stroke: stroke)).Where(item => oldSet.Contains(item.Stroke)).ToArray();
            long layer = old.Length > 0 ? old.Min(stroke => stroke.LayerOrder ?? 0) : controller.NextLayerOrder();
            foreach (var stroke in strokes) { stroke.InkLayerIndex = inkLayer; stroke.LayerOrder = layer; }
            Apply();
            controller.History.Push(new DelegateAction(old.Length > 0 ? Loc.T("app.shell.undo.modifyGeometry") : Loc.T("app.shell.undo.insertGeometry"), Apply, () =>
            {
                controller.ClearSelection(); controller.Document.RemoveAll(strokes); controller.Document.InsertRange(indices);
            }));
            return true;
            void Apply()
            {
                controller.ClearSelection(); controller.Document.RemoveAll(old); controller.Document.AddRange(strokes);
                controller.Tool = InkTool.Select;
                if (controller.ActiveInkLayer == inkLayer) controller.Selection.AddRange(strokes);
                controller.NotifyElementsChanged();
            }
        }
    }
}
