// @parity src/InkCanvas.Ink/InkController.cs
import { InkDocument, InkStroke, Matrix3x2, matrixFromArray, matrixToArray, UndoStack } from '@inkcanvas/core';
import type { InkBrush, ShapeKind } from '@inkcanvas/core';
import { InkController, InkTool } from '@inkcanvas/ink';
import type { ISelectionElement } from '@inkcanvas/ink';

// BindDocument clears the controller's private ink history. Detach the workspace stack
// once, after the first document was accepted. Further Office/PDF switches must keep
// the same return point. No board contents or history actions are copied to storage.
export class CoursewareReturn {
  readonly selectedId: string;
  readonly penBrush: InkBrush | null;
  private readonly document: InkDocument;
  private readonly version: number;
  private readonly history: UndoStack;
  private readonly view: Matrix3x2;
  private readonly layer: number;
  private readonly tool: InkTool;
  private readonly shape: ShapeKind;
  private readonly sticky: boolean;
  private readonly clone: boolean;
  private readonly strokes: InkStroke[];
  private readonly elements: ISelectionElement[];

  constructor(controller: InkController, selectedId: string, penBrush: InkBrush | null = null) {
    this.document = controller.Document;
    this.version = this.document.Version;
    this.history = controller.History;
    this.view = matrixFromArray(matrixToArray(controller.ViewTransform));
    this.layer = controller.ActiveInkLayer;
    this.tool = controller.Tool;
    this.shape = controller.ShapeKind;
    this.sticky = controller.StickyShape;
    this.clone = controller.CloneMode;
    this.strokes = controller.Selection.slice();
    this.elements = controller.SelectedElements.slice();
    this.selectedId = selectedId;
    this.penBrush = penBrush;
    controller.History = new UndoStack(this.history.Capacity);
  }

  restore(controller: InkController): boolean {
    // Importing PDF pages can deliberately select a different board page. Never attach
    // undo actions or selections to another page, or replay them after external edits.
    if (controller.Document !== this.document) return false;
    if (this.document.Version !== this.version) {
      if (controller.History === this.history) controller.History.clear();
      return false;
    }
    controller.History = this.history;
    controller.ViewTransform = this.view;
    controller.SetActiveInkLayer(this.layer);
    if (this.tool === InkTool.Shape) controller.SelectShape(this.shape, this.sticky);
    else controller.Tool = this.tool;
    controller.CloneMode = this.clone;
    if (this.strokes.length > 0) {
      const live = new Set<InkStroke>(this.document.Strokes);
      controller.Selection = this.strokes.filter((stroke: InkStroke) => live.has(stroke));
    }
    controller.SelectedElements = this.elements.filter((element: ISelectionElement) => element.isPresent());
    if (controller.SelectionChanged !== null) controller.SelectionChanged();
    return true;
  }
}
