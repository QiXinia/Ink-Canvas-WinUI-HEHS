// @parity src/InkCanvas.Controls/Controls/FloatingBar.cs（主栏 19 按钮顺序与默认显隐）
import { WindowsGlyph } from './WindowsGlyphs';

export interface FloatingBarButton {
  Id: string;
  LabelKey: string;
  Glyph: string;
  FluentCodepoint: WindowsGlyph;
  TooltipKey: string;
  Shortcut: string;
  DefaultVisible: boolean;
  DefaultEnabled: boolean;
}

export function isInkEditingCommand(id: string): boolean {
  return id === 'pen' || id === 'inkWash' || id === 'highlighter' || id === 'laser' || id === 'clear' || id === 'clearAndMouse' ||
    id.startsWith('eraser') || id === 'select' || id === 'shapes' || id === 'undo' || id === 'redo' ||
    id === 'saveAnnotatedPdf' || id === 'smartScriptPage';
}

// Glyph 为系统符号回退使用的 Segoe ID。FluentCodepoint 与 Windows 工具栏共用。
export const FLOATING_BAR_BUTTONS: FloatingBarButton[] = [
  { Id: 'mouse', LabelKey: 'floatingBar.mouse.label', Glyph: '', FluentCodepoint: WindowsGlyph.Cursor, TooltipKey: 'floatingBar.mouse.tooltip', Shortcut: 'Alt+Q', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'pen', LabelKey: 'floatingBar.pen.label', Glyph: '', FluentCodepoint: WindowsGlyph.PenWpf, TooltipKey: 'floatingBar.pen.tooltip', Shortcut: 'Alt+D', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'highlighter', LabelKey: 'floatingBar.highlighter.label', Glyph: '', FluentCodepoint: WindowsGlyph.HighlightWpf, TooltipKey: 'floatingBar.highlighter.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'clear', LabelKey: 'floatingBar.clear.label', Glyph: '', FluentCodepoint: WindowsGlyph.Delete, TooltipKey: 'floatingBar.clear.tooltip', Shortcut: 'Ctrl+E', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'eraserCircle', LabelKey: 'floatingBar.eraserCircle.label', Glyph: '', FluentCodepoint: WindowsGlyph.Eraser, TooltipKey: 'floatingBar.eraserCircle.tooltip', Shortcut: 'Alt+E', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'eraserStroke', LabelKey: 'floatingBar.eraserStroke.label', Glyph: '', FluentCodepoint: WindowsGlyph.Eraser, TooltipKey: 'floatingBar.eraserStroke.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'select', LabelKey: 'floatingBar.select.label', Glyph: '', FluentCodepoint: WindowsGlyph.SelectWpf, TooltipKey: 'floatingBar.select.tooltip', Shortcut: 'Alt+S', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'shapes', LabelKey: 'floatingBar.shape.label', Glyph: '', FluentCodepoint: WindowsGlyph.ShapesWpf, TooltipKey: 'floatingBar.shape.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'insertImage', LabelKey: 'floatingBar.image.label', Glyph: '', FluentCodepoint: WindowsGlyph.InsertMedia, TooltipKey: 'floatingBar.image.unavailableTooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: false },
  { Id: 'insertVideo', LabelKey: 'floatingBar.video.label', Glyph: '', FluentCodepoint: WindowsGlyph.Video, TooltipKey: 'floatingBar.video.unavailableTooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: false },
  { Id: 'undo', LabelKey: 'floatingBar.undo.label', Glyph: '', FluentCodepoint: WindowsGlyph.Undo, TooltipKey: 'floatingBar.undo.label', Shortcut: 'Ctrl+Z', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'redo', LabelKey: 'floatingBar.redo.label', Glyph: '', FluentCodepoint: WindowsGlyph.Redo, TooltipKey: 'floatingBar.redo.label', Shortcut: 'Ctrl+Y', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'clearAndMouse', LabelKey: 'floatingBar.clearMouse.label', Glyph: '', FluentCodepoint: WindowsGlyph.Cursor, TooltipKey: 'floatingBar.clearMouse.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'hideControl', LabelKey: 'floatingBar.hideControl.label', Glyph: '', FluentCodepoint: WindowsGlyph.HideControl, TooltipKey: 'floatingBar.hideControl.tooltip', Shortcut: '', DefaultVisible: false, DefaultEnabled: true },
  { Id: 'lrSwitch', LabelKey: 'floatingBar.switchSide.label', Glyph: '', FluentCodepoint: WindowsGlyph.LRSwitch, TooltipKey: 'floatingBar.switchSide.tooltip', Shortcut: '', DefaultVisible: false, DefaultEnabled: false },
  { Id: 'board', LabelKey: 'floatingBar.board.label', Glyph: '', FluentCodepoint: WindowsGlyph.BoardWpf, TooltipKey: 'floatingBar.board.label', Shortcut: 'Alt+B', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'tools', LabelKey: 'floatingBar.tools.label', Glyph: '', FluentCodepoint: WindowsGlyph.Tools, TooltipKey: 'floatingBar.tools.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'fold', LabelKey: 'floatingBar.fold.label', Glyph: '', FluentCodepoint: WindowsGlyph.FoldWpf, TooltipKey: 'floatingBar.fold.collapseTooltip', Shortcut: 'Alt+V', DefaultVisible: true, DefaultEnabled: true },
  { Id: 'gesture', LabelKey: 'floatingBar.gesture.label', Glyph: '', FluentCodepoint: WindowsGlyph.Gesture, TooltipKey: 'floatingBar.gesture.tooltip', Shortcut: '', DefaultVisible: true, DefaultEnabled: true }
];

export interface FloatingBarCatalogSummary {
  Count: number;
  DefaultVisibleCount: number;
  Ids: string[];
}

export function catalogSummary(): FloatingBarCatalogSummary {
  const ids: string[] = [];
  let visible = 0;
  for (let i = 0; i < FLOATING_BAR_BUTTONS.length; i++) {
    const button = FLOATING_BAR_BUTTONS[i];
    ids.push(button.Id);
    if (button.DefaultVisible) {
      visible++;
    }
  }
  return { Count: FLOATING_BAR_BUTTONS.length, DefaultVisibleCount: visible, Ids: ids };
}
