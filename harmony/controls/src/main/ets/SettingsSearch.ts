import { InkBrush } from '@inkcanvas/core';

export enum SettingsPage {
  General, Writing, Canvas, Touch, Appearance, Presentation, Lottery, Extensions, Backup, Storage, About, Shortcuts
}

export interface SettingsSearchItem {
  id: string;
  page: SettingsPage;
  titleKey: string;
  section: number;
  sectionKey?: string;
  capability?: string;
  chord?: string;
  prerequisite?: SettingsPrerequisite;
}

export interface SettingsPrerequisite {
  titleKey: string;
  enable: boolean;
}

const pageNames: string[] = ['general', 'writing', 'canvas', 'touch', 'appearance', 'presentation', 'lottery',
  'modules', 'archive', 'storage', 'about', 'shortcuts'];
const writingSections: string[] = ['settings.writing.section.pen', 'settings.writing.section.dynamics',
  'settings.writing.smartScript.title', 'settings.writing.section.eraser'];
const shortcutSections: string[] = ['settings.shortcuts.section.edit', 'settings.shortcuts.section.window',
  'settings.shortcuts.section.ppt'];

export function settingsPageTitleKey(page: SettingsPage): string { return 'settings.nav.' + pageNames[page]; }

export function settingsWritingBrush(titleKey: string): InkBrush {
  if (titleKey.startsWith('settings.writing.inkWash')) return InkBrush.InkWash;
  if (titleKey.startsWith('settings.writing.highlighter') || titleKey === 'controls.colorPalette.highlighterColors') {
    return InkBrush.Highlighter;
  }
  return InkBrush.Pen;
}

export function settingsResultScope(item: SettingsSearchItem, translate: (key: string) => string): string {
  const page = translate(settingsPageTitleKey(item.page));
  let section = item.sectionKey;
  if (section === undefined && item.page === SettingsPage.Writing) {
    const brush = settingsWritingBrush(item.titleKey);
    if (brush === InkBrush.InkWash) section = 'settings.writing.section.inkWash';
    else if (brush === InkBrush.Highlighter) section = 'settings.writing.section.highlighter';
    else if (item.titleKey !== 'settings.writing.smartScript.title') section = writingSections[item.section];
  }
  if (section === undefined && item.page === SettingsPage.Shortcuts) section = shortcutSections[item.section];
  return section === undefined ? page : page + ' › ' + translate(section);
}

const itemAliases: Map<string, string> = new Map<string, string>([
  ['settings.canvas.holdDelay.title', 'canvas.holdMilliseconds'],
  ['settings.canvas.roundShapes.title', 'canvas.recognizeRoundShapes'],
  ['settings.canvas.polygons.title', 'canvas.recognizePolygons'],
  ['settings.canvas.cube.title', 'canvas.recognizeCube'],
  ['settings.canvas.axes.title', 'canvas.recognizeAxes'],
  ['settings.canvas.alignAngle.title', 'canvas.alignmentAngle'],
  ['settings.touch.transformCenter.title', 'gesture.transformCenter'],
  ['settings.touch.twoFingerRotateSelection.title', 'gesture.twoFingerRotateSelection'],
  ['settings.touch.multiTouch.title', 'gesture.multiTouch'],
  ['settings.touch.twoFingerZoom.title', 'gesture.twoFingerZoom'],
  ['settings.touch.twoFingerTranslate.title', 'gesture.twoFingerTranslate'],
  ['settings.touch.twoFingerRotate.title', 'gesture.twoFingerRotate'],
  ['settings.touch.nibMode.title', 'startup.nibMode'],
  ['settings.touch.specialScreen.title', 'advanced.specialScreen'],
  ['settings.touch.touchMultiplier.title', 'advanced.touchMultiplier'],
  ['controls.boardPenPalette.penWidth', 'writing.penWidth'],
  ['board.more.oneFingerPan', 'gesture.singleFingerPan']
]);

export function settingItemId(titleKey: string): string {
  return itemAliases.get(titleKey) ?? titleKey.replace(/^settings\./, '').replace(/\.title$/, '');
}

export function settingControlId(id: string): string { return 'settings-item-' + id; }

function entries(page: SettingsPage, keys: string[], section: number = 0, capability?: string,
  sectionKey?: string): SettingsSearchItem[] {
  return keys.map((titleKey: string): SettingsSearchItem =>
    ({ id: settingItemId(titleKey), page: page, titleKey: titleKey, section: section,
      capability: capability, sectionKey: sectionKey }));
}

function group(page: SettingsPage, sectionKey: string, keys: string[]): SettingsSearchItem[] {
  return entries(page, keys, 0, undefined, sectionKey);
}

export function settingsPrerequisite(id: string, independentHighlighter: boolean, autoAlign: boolean): SettingsPrerequisite | undefined {
  if (id === 'writing.highlighterWidth' && !independentHighlighter) {
    return { titleKey: 'settings.writing.highlighterFollow.title', enable: false };
  }
  if (id === 'canvas.alignmentAngle' && !autoAlign) {
    return { titleKey: 'settings.canvas.autoAlign.title', enable: true };
  }
  return undefined;
}

export function settingsPrerequisiteKey(enable: boolean): string {
  return enable ? 'settings.search.prerequisiteEnable' : 'settings.search.prerequisiteDisable';
}

/** The item and viewport sizes use the same coordinate space as the scroll offset. */
export function settingsRevealOffset(offset: number, top: number, height: number, viewport: number): number | undefined {
  if (!Number.isFinite(offset) || !Number.isFinite(top) || !Number.isFinite(height) ||
    !Number.isFinite(viewport) || height <= 0 || viewport <= 0) return undefined;
  const padding = Math.min(12, Math.max(0, (viewport - height) / 2));
  if (top >= 0 && (top + height <= viewport || (height >= viewport && top <= padding))) return undefined;
  return Math.max(0, offset + top - padding);
}

function shortcut(id: string, title: string, chord: string, section: number): SettingsSearchItem {
  return { id: 'shortcuts.' + id, titleKey: title, page: SettingsPage.Shortcuts, section: section, chord: chord };
}

export const mobileShortcutItems: SettingsSearchItem[] = [
  shortcut('undo', 'board.toolbar.undo', 'Ctrl+Z', 0),
  shortcut('redo', 'board.toolbar.redo', 'Ctrl+Y', 0),
  shortcut('clear', 'board.toolbar.clear', 'Ctrl+E', 0),
  shortcut('pen', 'app.toolHint.pen', 'Alt+D', 0),
  shortcut('eraser', 'board.toolbar.eraser', 'Alt+E', 0),
  shortcut('select', 'board.toolbar.select', 'Alt+S', 0),
  shortcut('annotate', 'modules.infinite.command.pan', 'Alt+Q', 0),
  shortcut('whiteboard', 'board.canvas.whiteboard', 'Alt+B', 1),
  shortcut('foldToolbar', 'board.toolbar.collapse', 'Alt+V', 1),
  shortcut('resetBoardZoom', 'board.more.resetCanvas', 'Ctrl+0', 1),
  shortcut('back', 'dialogs.common.back', 'Esc', 1),
  shortcut('saveAnnotatedPdf', 'app.menu.saveAnnotatedPdf', 'Ctrl+S', 2),
  shortcut('searchPdf', 'modules.pdf.sidebar.tabSearch', 'Ctrl+F', 2),
  shortcut('nextResult', 'modules.pdf.search.nextResult', 'F3', 2),
  shortcut('prevSlide', 'app.courseware.previousPage', '← / Page Up', 2),
  shortcut('nextSlide', 'app.courseware.nextPage', '→ / Page Down / Space', 2)
];

export const mobileSettingsItems: SettingsSearchItem[] = [
  ...group(SettingsPage.General, 'settings.general.section.startup',
    ['settings.general.foldAtStartup.title', 'settings.general.confirmExit.title']),
  ...group(SettingsPage.General, 'settings.general.section.appManagement',
    ['settings.general.resetRecommended.title', 'settings.general.endSession.title']),
  ...entries(SettingsPage.Writing, ['settings.writing.inkStyle.title', 'settings.writing.penNib.title',
    'controls.boardPenPalette.penWidth', 'settings.writing.cursor.title', 'controls.colorPalette.penColors',
    'settings.writing.inkWashColor.title', 'settings.writing.inkWashWidth.title',
    'settings.writing.inkWashDryness.title', 'settings.writing.inkWashAngle.title', 'settings.writing.inkWashFlatness.title',
    'controls.colorPalette.highlighterColors', 'settings.writing.highlighterFollow.title', 'settings.writing.highlighterWidth.title',
    'settings.writing.highlighterOpacity.title']),
  ...entries(SettingsPage.Writing, ['settings.writing.pathMode.title', 'settings.writing.pressureCurve.title',
    'settings.writing.hardwarePressure.title', 'settings.writing.penTilt.title', 'settings.writing.pressureSensitivity.title',
    'settings.writing.pressureMin.title', 'settings.writing.pressureMax.title', 'settings.writing.repairLift.title'], 1),
  ...entries(SettingsPage.Writing, ['settings.writing.smartScript.title', 'settings.writing.smartScript.style',
    'settings.writing.smartScript.characterSpacing', 'settings.writing.smartScript.lineSpacing',
    'settings.writing.smartScript.straightenStrokes', 'settings.writing.smartScript.optimizeCjk',
    'settings.writing.smartScript.alignLines'], 2),
  ...entries(SettingsPage.Writing, ['settings.writing.speedEraser.title', 'settings.writing.eraserDiameter.title',
    'settings.writing.eraserSize.title', 'settings.writing.eraserMode.title'], 3),
  ...group(SettingsPage.Canvas, 'settings.canvas.section.board', ['settings.canvas.compress.title', 'settings.canvas.hideInk.title',
    'settings.canvas.smoothInk.title', 'settings.canvas.whiteboard.title', 'settings.canvas.autoClear.title']),
  ...group(SettingsPage.Canvas, 'settings.canvas.section.selection', ['settings.canvas.fullRegion.title']),
  ...group(SettingsPage.Canvas, 'settings.canvas.section.recognition', ['settings.canvas.inkToShape.title',
    'settings.canvas.holdDelay.title', 'settings.canvas.roundShapes.title', 'settings.canvas.polygons.title',
    'settings.canvas.cube.title', 'settings.canvas.axes.title']),
  ...group(SettingsPage.Canvas, 'settings.canvas.section.autoAlign', ['settings.canvas.autoAlign.title', 'settings.canvas.alignAngle.title']),
  ...group(SettingsPage.Touch, 'settings.touch.section.transform', ['settings.touch.penPriority.title', 'settings.touch.palm.title',
    'settings.touch.calibration.title', 'settings.touch.palm.mobileCalibratedErase',
    'settings.touch.reconnect.title', 'settings.touch.transformCenter.title', 'board.more.oneFingerPan',
    'settings.touch.autoTwoFinger.title', 'settings.touch.twoFingerRotateSelection.title', 'settings.touch.multiTouch.title']),
  ...group(SettingsPage.Touch, 'settings.touch.section.twoFinger', [
    'settings.touch.twoFingerZoom.title', 'settings.touch.twoFingerTranslate.title', 'settings.touch.twoFingerRotate.title',
    'settings.touch.stylusGesture.title']),
  ...group(SettingsPage.Touch, 'settings.touch.section.adaptation', ['settings.touch.nibMode.title',
    'settings.touch.specialScreen.title', 'settings.touch.touchMultiplier.title',
    'settings.touch.calibrationPanel.title', 'settings.touch.nibBounds.title', 'settings.touch.fingerBounds.title',
    'settings.touch.nibThreshold.title', 'settings.touch.fingerThreshold.title', 'settings.touch.nibEraserSize.title',
    'settings.touch.fingerEraserSize.title', 'settings.touch.quadIr.title']),
  ...entries(SettingsPage.Appearance, ['settings.appearance.language.title']),
  ...group(SettingsPage.Appearance, 'settings.appearance.section.theme', ['settings.appearance.colorTheme.title',
    'settings.appearance.floatBarText.title', 'settings.appearance.floatBarColor.title',
    'settings.appearance.bottomMargin.title', 'settings.appearance.floatBarScale.title', 'settings.appearance.boardScale.title',
    'settings.appearance.transparentBackground.title', 'settings.appearance.regularIcons.title',
    'settings.appearance.eraserButton.title', 'settings.appearance.hideButton.title',
    'settings.appearance.lrSwitch.title', 'settings.appearance.fingerModeButton.title', 'settings.appearance.nibModeToggler.title',
    'settings.appearance.reduceMotion.title']),
  ...group(SettingsPage.Appearance, 'settings.appearance.section.material',
    ['settings.appearance.glass.title', 'settings.appearance.glassIntensity.title']),
  ...entries(SettingsPage.Appearance, ['settings.appearance.toolbar.desktop'], 0, 'desktopToolbar', 'settings.appearance.section.theme'),
  ...entries(SettingsPage.Appearance, ['settings.appearance.exitButton.title'], 0, 'desktopExit', 'settings.appearance.section.theme'),
  ...group(SettingsPage.Appearance, 'settings.appearance.section.annotation', ['settings.appearance.transparentAnnotate.title']),
  ...group(SettingsPage.Presentation, 'settings.presentation.section.navigation', [
    'settings.presentation.bottomPanel.title', 'settings.presentation.bottomPage.title',
    'settings.presentation.sidePanel.title', 'settings.presentation.sidePage.title']),
  ...group(SettingsPage.Presentation, 'settings.presentation.section.presentation', ['settings.presentation.wpsSupport.title',
    'settings.presentation.fingerSlideNav.title', 'settings.presentation.saveInk.title',
    'settings.presentation.noClearOnSelect.title', 'settings.presentation.showInkOnSelect.title']),
  ...group(SettingsPage.Lottery, 'settings.lottery.section.sampling', ['settings.lottery.drawCount.title', 'settings.lottery.noRepeat.title']),
  ...group(SettingsPage.Lottery, 'settings.lottery.section.roster', ['settings.lottery.openPanel.title']),
  ...group(SettingsPage.Backup, 'settings.archive.section.inkScreenshots', ['settings.archive.clearSaveInk.title',
    'settings.archive.shotDateFolders.title', 'settings.archive.shotSaveInk.title', 'settings.archive.minStrokes.title']),
  ...group(SettingsPage.Backup, 'settings.archive.section.retention', ['settings.archive.autoDelete.title', 'settings.archive.retentionDays.title']),
  ...group(SettingsPage.Storage, 'settings.storage.section.application', ['settings.storage.library.title']),
  ...group(SettingsPage.Storage, 'settings.storage.section.backup', ['settings.storage.backup.save.title', 'settings.storage.backup.restore.title']),
  ...group(SettingsPage.About, 'settings.about.section.version', ['settings.about.marketUpdate.title', 'settings.about.viewChanges.title']),
  ...group(SettingsPage.About, 'settings.about.section.diagnosticsHelp', ['settings.about.log.title', 'settings.about.guide.shortcuts.title']),
  ...mobileShortcutItems
];

function searchText(value: string): string {
  return value.normalize('NFKC').toLowerCase().trim();
}

export function findSettingsItems(query: string, translate: (key: string) => string,
  available: (capability: string) => boolean, extraItems: SettingsSearchItem[] = []): SettingsSearchItem[] {
  const search = searchText(query);
  if (!search) return [];
  const terms = search.split(/\s+/);
  const exact: SettingsSearchItem[] = [];
  const prefixes: SettingsSearchItem[] = [];
  const titles: SettingsSearchItem[] = [];
  const contextual: SettingsSearchItem[] = [];
  const actions: SettingsSearchItem[] = [];
  const scopes: SettingsSearchItem[] = [];
  const keywords: SettingsSearchItem[] = [];
  const seen = new Set<string>();
  for (const item of mobileSettingsItems.concat(extraItems)) {
    if (item.capability !== undefined && !available(item.capability)) continue;
    const unique = `${item.page}:${item.section}:${item.id}`;
    if (seen.has(unique)) continue;
    seen.add(unique);
    const title = searchText(translate(item.titleKey));
    const chord = searchText(item.chord ?? '');
    const scope = searchText(settingsResultScope(item, translate));
    const action = chord + ' ' + searchText(item.id) + ' ' + searchText(item.id.replace(/([a-z0-9])([A-Z])/g, '$1 $2'));
    const category = searchText(translate(settingsPageTitleKey(item.page) + '.keywords'));
    const locators = title + ' ' + action + ' ' + scope;
    if (title === search || chord === search) exact.push(item);
    else if (title.startsWith(search)) prefixes.push(item);
    else if (terms.every((term: string): boolean => title.includes(term))) titles.push(item);
    else if (terms.every((term: string): boolean => action.includes(term))) actions.push(item);
    else if (terms.every((term: string): boolean => locators.includes(term))) {
      if (terms.some((term: string): boolean => title.includes(term))) contextual.push(item);
      else scopes.push(item);
    } else {
      const searchable = locators + ' ' + category;
      if (terms.every((term: string): boolean => searchable.includes(term))) keywords.push(item);
    }
  }
  return exact.concat(prefixes, titles, contextual, actions, scopes, keywords).slice(0, 30);
}
