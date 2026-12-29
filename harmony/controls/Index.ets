export const MODULE: string = 'controls';
export { themeTokens } from './src/main/ets/ThemeTokens';
export type { ThemeTokens } from './src/main/ets/ThemeTokens';
export { FLOATING_BAR_BUTTONS, catalogSummary, isInkEditingCommand } from './src/main/ets/FloatingBarCatalog';
export type { FloatingBarButton, FloatingBarCatalogSummary } from './src/main/ets/FloatingBarCatalog';
export { WindowsGlyph } from './src/main/ets/WindowsGlyphs';
export { FloatingBar } from './src/main/ets/FloatingBar';
export { BoardDock } from './src/main/ets/BoardDock';
export { PhoneWorkspace } from './src/main/ets/PhoneWorkspace';
export { SelectionBar } from './src/main/ets/SelectionBar';
export { SelectionModePanel } from './src/main/ets/SelectionModePanel';
export { mobileLayout, boardViewport, documentViewport, fitBoardViewport, selectionSpace,
  parentSelectionPage } from './src/main/ets/MobileLayout';
export { SelectionRegionIcon, selectionToolLabel } from './src/main/ets/SelectionRegionIcon';
export { supportsWritingBar, writingViewport, writingHeader, writingRailWidth } from './src/main/ets/TabletLayout';
export { TabletWritingBar } from './src/main/ets/TabletWritingBar';
export { WritingLayoutPicker } from './src/main/ets/WritingLayoutPicker';
export { WritingPages } from './src/main/ets/WritingPages';
export type { DocumentViewport } from './src/main/ets/MobileLayout';
export {
  PEN_COLORS_DARK,
  PEN_COLORS_LIGHT,
  HIGHLIGHTER_COLORS,
  PEN_WIDTH_MIN,
  PEN_WIDTH_MAX,
  PEN_WIDTH_STEP,
  HIGHLIGHTER_ALPHA_MIN,
  HIGHLIGHTER_ALPHA_MAX,
  HIGHLIGHTER_ALPHA_STEP,
  HIGHLIGHTER_ALPHA_DEFAULT,
  TAPER_LABEL_KEYS,
  toStoredPenWidth,
  toMenuPenWidth,
  snap,
  taperKindForIndex,
  packedSwatch,
  paletteSummary
} from './src/main/ets/PenPaletteCatalog';
export type { Swatch, PaletteSummary } from './src/main/ets/PenPaletteCatalog';
export { PenPalette, PenNibRow, InkBrushPicker, InkBrushSwatches } from './src/main/ets/PenPalette';
export { PenStyleGrid } from './src/main/ets/PenStyleGrid';
export { PenDynamicsPreview, WritingChoices } from './src/main/ets/WritingSettings';
export type { PenDynamicsPreviewOptions } from './src/main/ets/PenPreview';
export { SmartScriptPreviewCard } from './src/main/ets/SmartScriptPreviewCard';
export type { SmartScriptPreviewOptions } from './src/main/ets/SmartScriptPreview';
export { shortWritingSettingsLayout } from './src/main/ets/WritingSettingsLayout';
export type { ShortWritingSettingsLayout } from './src/main/ets/WritingSettingsLayout';
export { SHAPE_MENU_ROWS, shapeCatalogSummary } from './src/main/ets/ShapePickerCatalog';
export type { ShapeMenuEntry, ShapeCatalogSummary } from './src/main/ets/ShapePickerCatalog';
export { ShapePicker, ShapePreviewCell, ShapeSymbol } from './src/main/ets/ShapePicker';
export {
  MOTION_FAST,
  MOTION_STANDARD,
  MOTION_SLOW,
  motionDuration,
  springCurve,
  sharedId,
  overlayTransition,
  panelTransition,
  barCollapseTransition,
  animateMotion
} from './src/main/ets/Motion';
export { panelBackground, panelBlurStyle } from './src/main/ets/PanelStyle';
export {
  AiCaptureOverlay,
  AiGeneratingOverlay,
  AiResultCard,
  AiNotesPanel,
  ShapeSnapPanel
} from './src/main/ets/AiStudio';
export {
  GLYPH_SYMBOLS,
  SYMBOL_FLUENT,
  symbolForCodepoint,
  symbolForButton,
  symbolForTool,
  fluentCodepointForTool,
  fluentCpForSymbol,
  fluentCpForCodepoint,
  fluentCharFor,
  fluentGlyph,
  setIconStyleRegular,
  iconStyleIsRegular,
  INK_ICON_REGULAR,
  setInkIconReady,
  IconGlyph, ToolbarGlyph
} from './src/main/ets/IconGlyph';
export type { GlyphSymbolEntry, IconGlyphOptions, SymbolFluentEntry, FluentGlyphResult } from './src/main/ets/IconGlyph';
export { MagicLassoEntry, LASSO_ENTRY_WIDTH, LASSO_ENTRY_HEIGHT } from './src/main/ets/MagicLassoEntry';
export { AssistantCard, AI_CARD_WIDTH, AI_CARD_CORNER } from './src/main/ets/AssistantCard';
export { StreamMessage } from './src/main/ets/StreamMessage';
export { FormulaPlotPanel } from './src/main/ets/FormulaPlotPanel';
export { FormulaView } from './src/main/ets/FormulaView';
export { paintFormulaBox } from './src/main/ets/FormulaPainter';
export { FormulaEditorPanel } from './src/main/ets/FormulaEditorPanel';
export { DesktopMcpPanel } from './src/main/ets/DesktopMcpPanel';
export { BoardLibraryPanel } from './src/main/ets/BoardLibraryPanel';
export { BoardCloudPanel } from './src/main/ets/BoardCloudPanel';
export { PdfSearchBar } from './src/main/ets/PdfSearchBar';
export { PdfOrganizerPanel } from './src/main/ets/PdfOrganizerPanel';
export { SettingsNavigation, SettingsSearchResults, settingsPageTitle } from './src/main/ets/SettingsNavigation';
export { SettingsPage, findSettingsItems, mobileShortcutItems, settingItemId, settingControlId, settingsPrerequisite,
  settingsPrerequisiteKey, settingsRevealOffset, settingsWritingBrush } from './src/main/ets/SettingsSearch';
export type { SettingsSearchItem } from './src/main/ets/SettingsSearch';
export { SettingsChoice, SettingsSwitch } from './src/main/ets/SettingsRows';
export { AssistantLibraryPanel } from './src/main/ets/AssistantLibraryPanel';
export { BoardNavigator } from './src/main/ets/BoardNavigator';
export { boardPreview } from './src/main/ets/BoardPreview';
export type { BoardPreview, PreviewItem } from './src/main/ets/BoardPreview';
export type { BoardNavigatorModel } from './src/main/ets/BoardNavigator';
