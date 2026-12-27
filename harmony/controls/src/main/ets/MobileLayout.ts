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

export function mobileLayout(width: number, height: number, mode: string, pdf: boolean): MobileLayout {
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
  if (capacity >= 6) tools.splice(tools.length - 1, 0, mode === 'courseware' ? (pdf ? 'search' : 'text') : 'paperScan');
  if (capacity >= 7) tools.splice(4, 0, 'redo');
  if (capacity >= 8) tools.splice(1, 0, 'highlighter');
  if (capacity >= 9) tools.splice(4, 0, 'shapes');
  return { compact, windowMode, button, capacity, side, margin, columns: width >= 560 ? 3 : width < 300 ? 1 : 2, tools };
}

export interface DocumentViewport {
  width: number;
  height: number;
  top: number;
  centerX: number;
  centerY: number;
}

// Reserve the same area for both the bitmap and its editable ink transform.
export function documentViewport(width: number, height: number, fullscreen: boolean, folded: boolean,
  searching: boolean): DocumentViewport {
  const layout = mobileLayout(width, height, 'courseware', searching);
  const rail = layout.compact && !fullscreen && !folded;
  const inset = layout.button + 3 * MobileSizing.RAIL_PADDING + layout.margin;
  const right = rail && layout.side ? inset : 0;
  const bottom = rail && !layout.side ? inset : 0;
  let top = searching ? (layout.compact ? 104 : 136) : layout.compact ? (folded ? 0 : 58 + layout.margin) : 92;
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
  let remaining = space - 10;
  const next = remaining >= layout.button + each;
  if (next) remaining -= each;
  const previous = remaining >= layout.button + each;
  if (previous) remaining -= each;
  const endAction = remaining >= layout.button + each;
  if (endAction) remaining -= each;
  const share = remaining >= 62 + each;
  if (share) remaining -= each;
  const open = mode === 'board' && !layout.side && remaining >= 62 + each;
  if (open) remaining -= each;
  return { share, open, previous, next, endAction, counter: Math.max(layout.button, Math.min(92, remaining)) };
}

export interface SelectionActions {
  clone: boolean;
  colors: boolean;
  remove: boolean;
  widths: boolean;
}

// Two fixed actions (overflow and deselect) and four vp of padding on each side.
export function selectionActions(width: number): SelectionActions {
  const count = Math.floor((width - 8) / MobileSizing.TOOL);
  return { clone: count >= 3, colors: count >= 4, remove: count >= 5, widths: count >= 7 };
}

export interface SelectionSpace {
  work: number[];
  width: number;
  height: number;
}

export function selectionSpace(width: number, height: number, fullscreen: boolean, folded: boolean,
  searching: boolean): SelectionSpace {
  const layout = mobileLayout(width, height, 'board', false);
  const view = documentViewport(width, height, fullscreen, folded, searching);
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
