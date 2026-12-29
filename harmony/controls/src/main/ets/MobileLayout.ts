import { MobileSizing } from './MobileSizing';

// Use the visible viewport after insets. Window resizing can change the mode on the same device.
export interface MobileLayout {
  windowMode: string;
  button: number;
  capacity: number;
  compact: boolean;
  side: boolean;
  margin: number;
  columns: number;
  tools: string[];
}

export function mobileLayout(width: number, height: number, mode: string, pdf: boolean, allowInk: boolean = true,
  showEraser: boolean = true): MobileLayout {
  const side = height < MobileSizing.TABLET_HEIGHT && width > height;
  const wide = width >= MobileSizing.WIDE_WIDTH && height >= MobileSizing.WIDE_HEIGHT;
  const tablet = width >= MobileSizing.TABLET_WIDTH && height >= MobileSizing.TABLET_HEIGHT;
  const compact = width > 0 && height > 0 && !tablet;
  const windowMode = side ? 'SIDE' : wide ? 'WIDE' : tablet ? 'TABLET' : 'PHONE';
  const margin = Math.min(width, height) < MobileSizing.NARROW_EDGE ? MobileSizing.NARROW_MARGIN : MobileSizing.MARGIN;
  const button = wide ? MobileSizing.WIDE_TOOL : MobileSizing.TOOL;
  const capacity = Math.max(1, Math.floor(((side ? height : width) - 2 * (margin + MobileSizing.RAIL_PADDING)) / button));
  // A floating window can briefly be shorter than four buttons while the IME opens.
  const tools: string[] = ['more'];
  if (capacity >= 2) tools.unshift('pen');
  if (capacity >= 3) tools.splice(1, 0, 'eraser');
  if (capacity >= 4) tools.splice(2, 0, 'undo');
  if (capacity >= 5) tools.splice(2, 0, 'select');
  if (capacity >= 6) tools.splice(tools.length - 1, 0,
    mode === 'courseware' ? (pdf ? 'search' : 'text') : mode === 'board' ? 'shapes' : 'paperScan');
  if (capacity >= 7) tools.splice(4, 0, mode === 'courseware' ? 'shapes' : 'redo');
  if (capacity >= 8) tools.splice(1, 0, 'highlighter');
  if (capacity >= 9) {
    if (mode === 'board') tools.splice(tools.length - 1, 0, 'paperScan');
    else tools.splice(4, 0, mode === 'courseware' ? 'redo' : 'shapes');
  }
  if (mode === 'courseware' && pdf && !allowInk) {
    tools.length = 0;
    if (capacity >= 2) tools.push('search');
    if (capacity >= 3) tools.unshift('mouse');
    if (capacity >= 4) tools.push('reading');
    if (capacity >= 6) tools.push('zoomOut', 'zoomIn');
    if (capacity === 5 || capacity >= 7) tools.push('fitPage');
    tools.push('more');
  }
  return { compact, windowMode, button, capacity, side, margin, columns: width >= 560 ? 3 : width < 300 ? 1 : 2,
    tools: showEraser ? tools : tools.filter((id: string): boolean => id !== 'eraser') };
}

/** The More panel groups only commands left after toolbar and document-permission filtering. */
export function mobileToolSection(id: string): string {
  if (['tools', 'settings', 'toggleCollapse'].includes(id)) return 'footer';
  if (['assistantSelection', 'aiLibrary', 'explain', 'geometryConstruction', 'inkCast',
    'pen', 'highlighter', 'laser', 'shapes', 'select', 'eraserOptions', 'undo', 'redo', 'boardCloud', 'toolPresets',
    'replay', 'formulaPlot', 'countdown', 'lottery', 'scoreboard', 'calculator', 'aiCapture', 'aiCaptureFormula',
    'aiNotes', 'aiSnap', 'screenshot', 'desmos', 'guide', 'update', 'changelog', 'renderHud', 'detachDesktopToolbar',
    'desktopScreenCapture', 'follow', 'desktopWebAnnotation', 'desktopMcp'].includes(id)) return 'extensions';
  if (['pages', 'layers', 'paper', 'boardSide', 'boardNavigator', 'mouse', 'board', 'exit', 'clear', 'slides', 'reading',
    'zoomOut', 'zoomIn', 'fitPage', 'cover', 'gutter', 'fullscreen', 'pptExit'].includes(id)) return 'view';
  return 'quick';
}

export function mobileBoardLaunchers(mode: string, unavailable: string[], physicsAvailable: boolean): string[] {
  if (mode !== 'board') return [];
  const candidates = physicsAvailable ? ['geometryConstruction', 'physicsLab'] : ['geometryConstruction'];
  return candidates.filter((id: string): boolean => !unavailable.includes(id));
}

/** Keep the first row for the common lesson inputs, even when optional plugins are disabled. */
export function mobileMorePriority(ids: string[]): string[] {
  return ['paperScan', 'visualizer', 'insertImage', 'insertPdf',
    'geometryConstruction', 'physicsLab', 'inkCast', 'watchCloudPresentation', 'publishCloudScreen',
    'insertVideo', 'boardFormula', 'files', 'detachDesktopToolbar'].filter((id: string): boolean => ids.includes(id));
}

export function mobileMoreColumns(width: number): number { return width < 300 ? 3 : 4; }

/** Reserve a common panel height so switching categories never moves the next touch target. */
export function mobileMoreRows(ids: string[], columns: number): number {
  let quick = 0;
  let view = 0;
  let extensions = 0;
  for (const id of ids) {
    const section = mobileToolSection(id);
    if (section === 'quick') quick++;
    if (section === 'view') view++;
    if (section === 'extensions') extensions++;
  }
  return Math.ceil(Math.max(quick, view, extensions) / Math.max(1, columns));
}

export interface DocumentViewport {
  width: number;
  height: number;
  top: number;
  centerX: number;
  centerY: number;
}

export interface BoardDockLayout {
  cell: number;
  labelWidth: number;
  capacity: number;
  settings: boolean;
  zoomButtons: boolean;
  swatches: number;
}

// Keep the page controls centered even when one of the side groups grows.
export function boardDockLayout(width: number, scale: number): BoardDockLayout {
  const cell = Math.max(48, Math.min(64, Math.round(48 * scale), Math.floor((width - 64) / 12)));
  const side = (width - (3 * cell + 72 + 12)) / 2 - 24;
  const swatches = Math.min(4, Math.floor((side - 34) / cell) - 3);
  const capacity = Math.max(1, Math.floor((width - 64) / cell));
  const labelWidth = Math.max(cell, Math.min(74, Math.floor((width - 64) / Math.min(capacity, 17))));
  return { cell, labelWidth, capacity, settings: side >= 3 * cell + 72,
    zoomButtons: side >= 5 * cell + 72, swatches: swatches >= 3 ? swatches : 0 };
}

// Center newly placed content in the unobscured canvas, including on a landscape phone.
export function boardViewport(width: number, height: number, folded: boolean, scale: number): DocumentViewport {
  const layout = mobileLayout(width, height, 'board', false);
  const cell = boardDockLayout(width, scale).cell;
  const inset = layout.margin + 2 * MobileSizing.RAIL_PADDING + layout.button + 6;
  const top = layout.compact ? (folded ? 0 : layout.margin + 58) : cell + 30;
  const bottom = layout.compact ? (layout.side || folded ? 0 : inset) : cell + 40;
  const w = Math.max(1, width - (layout.compact && layout.side && !folded ? inset : 0));
  const h = Math.max(1, height - top - bottom);
  return { width: w, height: h, top, centerX: w / 2, centerY: top + h / 2 };
}

export function fitBoardViewport(bounds: number[], viewport: DocumentViewport): number[] | undefined {
  if (bounds.length !== 4 || !bounds.every((edge: number): boolean => Number.isFinite(edge)) ||
    bounds[0] > bounds[2] || bounds[1] > bounds[3] || viewport.width <= 0 || viewport.height <= 0) return undefined;
  const contentWidth = Math.max(1, bounds[2] - bounds[0]);
  const contentHeight = Math.max(1, bounds[3] - bounds[1]);
  const padding = Math.min(20, viewport.width * 0.1, viewport.height * 0.1);
  const scale = Math.min(1, (viewport.width - 2 * padding) / contentWidth, (viewport.height - 2 * padding) / contentHeight);
  return [scale, 0, 0, scale, viewport.centerX - (bounds[0] + bounds[2]) * 0.5 * scale,
    viewport.centerY - (bounds[1] + bounds[3]) * 0.5 * scale];
}

// Reserve the same area for both the bitmap and its editable ink transform.
export function documentViewport(width: number, height: number, fullscreen: boolean, folded: boolean,
  searching: boolean): DocumentViewport {
  const layout = mobileLayout(width, height, 'courseware', searching);
  const rail = layout.compact && !fullscreen && !folded;
  const inset = layout.button + 3 * MobileSizing.RAIL_PADDING + layout.margin;
  const right = rail && layout.side ? inset : 0;
  const bottom = rail && !layout.side ? inset : !fullscreen && !layout.compact ? (folded ? 0 : 88) : 0;
  let top = searching ? (layout.compact ? 104 : 152) : layout.compact ? (folded ? 0 : 58 + layout.margin) : 104;
  top = fullscreen ? 0 : Math.min(top, height * (searching ? 0.45 : 1 / 3));
  const availableWidth = Math.max(1, width - right);
  const availableHeight = Math.max(1, height - top - bottom);
  return { width: availableWidth, height: availableHeight, top, centerX: availableWidth / 2,
    centerY: top + availableHeight / 2 };
}

export interface PhoneNavigation {
  share: boolean;
  open: boolean;
  previous: boolean;
  next: boolean;
  endAction: boolean;
  counter: number;
}

// Page overview is always available. Keep page turns before the extra add/close action.
export function phoneNavigation(width: number, height: number, mode: string): PhoneNavigation {
  const layout = mobileLayout(width, height, mode, false);
  const space = width - (layout.side ? 68 + layout.margin : 2 * layout.margin);
  const each = layout.button + 1;
  const pageMode = mode === 'board' || mode === 'courseware';
  // Reserve the leading Back action even in a narrow floating window.
  let remaining = space - 10 - (pageMode ? each : 0);
  const next = remaining >= layout.button + each;
  if (next) remaining -= each;
  const previous = remaining >= layout.button + each;
  if (previous) remaining -= each;
  const endAction = mode !== 'courseware' && remaining >= layout.button + each;
  if (endAction) remaining -= each;
  const share = remaining >= 62 + each;
  if (share) remaining -= each;
  const open = mode === 'board' && !layout.side && remaining >= 62 + each;
  if (open) remaining -= each;
  return { share, open, previous, next, endAction, counter: Math.max(layout.button, Math.min(92, remaining)) };
}

export interface SelectionActions {
  clone: boolean;
  remove: boolean;
  style: boolean;
  transform: boolean;
  layers: boolean;
  close: boolean;
  cell: number;
}

export function parentSelectionPage(page: string, primaryParent: string = ''): string {
  switch (page) {
    case 'scriptCharacters': case 'scriptLines': case 'scriptStyles': return 'smartScript';
    case 'colors': return 'style';
    case 'smartScript': return 'more';
    case 'style': case 'transform': case 'layers': return primaryParent;
    default: return '';
  }
}

// Multi-select and More are always available. Move other actions to More before reducing touch targets.
export function selectionActions(width: number): SelectionActions {
  const count = Math.floor((width - 8) / 44);
  const visible = Math.max(2, Math.min(8, count));
  const cell = Math.max(44, Math.min(MobileSizing.TOOL, Math.floor((width - 8) / visible)));
  return { close: count >= 3, transform: count >= 4, layers: count >= 5, style: count >= 6,
    clone: count >= 7, remove: count >= 8, cell: cell };
}

export interface SelectionSpace {
  work: number[];
  width: number;
  height: number;
}

export function selectionSpace(width: number, height: number, fullscreen: boolean, folded: boolean,
  searching: boolean, board?: DocumentViewport): SelectionSpace {
  const layout = mobileLayout(width, height, 'board', false);
  const view = board ?? documentViewport(width, height, fullscreen, folded, searching);
  const margin = layout.margin;
  const right = Math.max(margin + 1, view.width - margin);
  const bottom = Math.max(margin + 1, view.top + view.height - margin);
  const top = Math.max(0, Math.min(view.top + margin, bottom - 56));
  const limit = layout.compact ? 492 : 656;
  return { work: [margin, top, right, bottom], width: Math.min(limit, right - margin), height: 56 };
}

export function mobilePages(count: number): number[] {
  const pages: number[] = [];
  for (let i = 0; i < Math.min(count, 99); i++) pages.push(i);
  return pages;
}
