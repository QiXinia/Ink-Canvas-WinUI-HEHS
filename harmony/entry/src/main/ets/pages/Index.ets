// @parity src/InkCanvas.App/Services/ShellController.cs
import {
  InkCanvasSurface,
  CanvasInkRenderer,
  pointerKind,
  penPressure,
  PdfOpenResult,
  coursewareFileName,
  importCoursewareFile,
  StorageService,
  CoursewareVault,
  allowsOfficeRecovery,
  AutoSaveService,
  captureComponentToPng,
  shareVisibleCanvas,
  openExternalUrl,
  supportsSystemMaterial,
  supportsSymbolGlyph,
  systemMotionReduced,
  setLogEnabled,
  playCountdownFinish,
  fitBoardMedia,
  readBoardPhoto,
  readBoardMovie,
  videoExtension,
  COMPRESS_MAX_DIM,
  CountdownPiPService,
  CountdownPiPParams,
  writeAnnotatedPdf,
  readPdfGeometries,
  containPlacement,
  openPresentation,
  previewPresentation,
  openInOfficeApp,
  openAppGalleryDetail,
  checkForUpdate,
  ownBundleName,
  WPS_PAD_BUNDLE,
  WPS_PHONE_BUNDLE,
  isTablet,
  is2in1,
  breakpointForWidth,
  isFullLayout,
  InkCastClient,
  StrokePredictor,
  TouchInkHistory,
  SmartScriptTask,
  CanvasAxisInput,
  StylusBinding,
  AiClient,
  storeAssistantKey,
  removeAssistantKey,
  AiConfig,
  readAiConfig,
  captureRegionBase64,
  buildPrompt,
  CAPTURE_MAX_EDGE,
  describeAiConfig,
  readBoardArchive,
  writeBoardArchive,
  readDocumentBuffer,
  writeDocumentBytes,
  copyDocumentFile,
  saveLibraryBoard
} from '@inkcanvas/platform';
import type { AssistantStream } from '@inkcanvas/platform';
import type { CanvasRasterLayer } from '@inkcanvas/platform';
import {
  FloatingBar,
  PenPalette,
  PenNibRow,
  InkBrushPicker,
  InkBrushSwatches,
  PenStyleGrid,
  PenDynamicsPreview,
  WritingChoices,
  SmartScriptPreviewCard,
  shortWritingSettingsLayout,
  TabletWritingBar,
  WritingLayoutPicker,
  WritingPages,
  supportsWritingBar,
  writingHeader,
  writingViewport,
  writingRailWidth,
  SHAPE_MENU_ROWS,
  ShapePicker,
  IconGlyph,
  ToolbarGlyph,
  WindowsGlyph,
  symbolForTool,
  fluentCodepointForTool,
  isInkEditingCommand,
  overlayTransition,
  panelTransition,
  animateMotion,
  MOTION_STANDARD,
  sharedId,
  panelBackground,
  panelBlurStyle,
  AssistantCard,
  AssistantLibraryPanel,
  PdfSearchBar,
  MagicLassoEntry,
  AiCaptureOverlay,
  AiGeneratingOverlay,
  AiResultCard,
  AiNotesPanel,
  ShapeSnapPanel,
  BoardDock,
  PhoneWorkspace,
  themeTokens,
  SelectionBar,
  SelectionModePanel,
  SelectionRegionIcon,
  selectionToolLabel,
  parentSelectionPage,
  selectionSpace,
  mobileLayout,
  boardViewport,
  fitBoardViewport,
  documentViewport,
  DocumentViewport,
  BoardNavigator,
  SettingsNavigation,
  SettingsSearchResults,
  SettingsChoice,
  SettingsSwitch,
  SettingsPage,
  settingsPageTitle,
  findSettingsItems,
  mobileShortcutItems,
  settingItemId,
  settingControlId,
  settingsPrerequisite,
  settingsPrerequisiteKey,
  settingsWritingBrush,
  settingsRevealOffset,
  setIconStyleRegular
} from '@inkcanvas/controls';
import type { SettingsSearchItem } from '@inkcanvas/controls';
import {
  InkController,
  PointerKind,
  PointerSample,
  InkTool,
  InkEraserMode,
  buildSceneFromCommands,
  CommittedStrokeCommands,
  LiveStrokeCommands,
  PalmTouchMode,
  sceneCommandForStroke,
  Invalidation,
  SmartScriptApplyResult,
  SmartScriptMorphEvent,
  AdvancedSelectionMode
} from '@inkcanvas/ink';
import type { DrawCommand, HandlePoint, SceneSelectionInput, ISelectionElement, SmartScriptJob, AdvancedSelectionState,
  AdvancedSelectionOverlay } from '@inkcanvas/ink';
import { AdvancedSelectionPanel } from './AdvancedSelectionPanel';
import type { AnnotatedPdfResult, PagePlacement } from '@inkcanvas/platform';
import { InkStroke, InkColor, InkDocument, parseSettings, stringifySettings, createDefaultSettings, matrixToArray, transformPointByMatrix, PenNib, calibrationMultiplier, normalizePenOffset, PEN_OFFSET_LIMIT, toTaperKind, toPenStyle, toEraserRadius, resetToRecommendation, TaperKind, placeToolbar, summarizeInk, recognizeFromText, buildLectureNotes, shapeSnapOptions, t, languageTags, languageNativeName } from '@inkcanvas/core';
import { SmartScriptMode, SmartScriptStyle, smartScriptOptions, refineReaderPen, StrokePathMode, PressureCurve,
  PressureCalibration, InkBrush, INK_WASH_PEN_STYLE, regularInkStyle, isRegularInkStyle, inkBrushColor, ERASER_DIAMETERS } from '@inkcanvas/core';
import type { ReaderInkOptions } from '@inkcanvas/core';
import type { PenDynamicsPreviewOptions, ShortWritingSettingsLayout, SmartScriptPreviewOptions } from '@inkcanvas/controls';
import {
  pdfSearchIndex,
  AssistantProtocol,
  AssistantState,
  AssistantMode,
  AssistantEventType,
  createSession,
  beginCapture,
  beginRecognize,
  applyEvent,
  beginFollowUp,
  assistantAnswerText,
  assistantTranscript,
  retryAssistantTurn,
  reviseAssistantTurn,
  AssistantRole,
  finish,
  fail,
  lassoProbe,
  lassoBounds,
  isClosedPath,
  closePath,
  usableSelection,
  strokeHitByLasso,
  placeCard,
  assistantCardSize,
  clampPlacement,
  assistantFormulaSource,
  assistantFormulaCandidates,
  formulaPreview,
  FORMULA_MAX_EDITABLE,
  layoutFormula,
  AI_CARD_CONTENT_TYPE
} from '@inkcanvas/core';
import type {
  PdfSearchHit,
  PdfHighlight,
  AssistantModelProfile,
  AssistantEvent,
  AssistantSession,
  AssistantRequest,
  AssistantAttachment,
  AssistantToolCall,
  AssistantToolDefinition,
  AssistantToolResult,
  AssistantViewport,
  SelectionRect,
  LassoPoint
} from '@inkcanvas/core';
import { ShapeKind, polygonSides } from '@inkcanvas/core';
import type { AppSettings, AdvancedTouchInput } from '@inkcanvas/core';
import type { AiRegion, AiInkSummary, AiRecognizeResult, LectureNotes, LectureNoteCard, ShapeSnapOption } from '@inkcanvas/core';
import { CoursewareSession, CountdownEngine, LotteryEngine, BoardDocument, BoardBackground, renderMatrix4Values, applyReplaceRules, lotteryDisplayName, lotteryFlicker, lotterySplitGroups, appendTransform, transformedBounds, snapshotGeometry, recordTransform, BoardSelectionElement, parseRoster } from '@inkcanvas/features';
import { CoursewareRecovery } from '@inkcanvas/features';
import { planBoardPaint } from '@inkcanvas/features';
import type { BoardAsset, BoardPage, BoardPageInput, BoardPaintOrder, ElementGeometry } from '@inkcanvas/features';
import { ReplayClock } from '@inkcanvas/core';
import { BoardArchive, VerifiedBoardPdf, MAX_BOARD_PDF_BYTES, identityMatrix, matrixFromArray, Matrix3x2, Rect,
  multiplyMatrix, invertMatrix, createRotationMatrix, createScaleMatrix } from '@inkcanvas/core';
import type { BoardPdfVerifier } from '@inkcanvas/core';
import { backgroundName, boardPaper, createDefaultPlotDefinition, plotInk, PLOT_WIDTH, PLOT_HEIGHT } from '@inkcanvas/features';
import {
  boardNativeText, insertBoardFormula, editBoardFormula, moveBoardFormula, deleteBoardFormula, hitBoardFormula
} from '@inkcanvas/features';
import type { BoardNativeText, BoardFormula } from '@inkcanvas/features';
import { boardDocumentBounds, hitBoardFrame, planBoardCapture, planBoardSelectionPng } from '@inkcanvas/features';
import type { BoardCapturePlan } from '@inkcanvas/features';
import { FormulaView, FormulaEditorPanel } from '@inkcanvas/controls';
import { FormulaPlotPanel, DesktopMcpPanel, BoardLibraryPanel, BoardCloudPanel, PdfOrganizerPanel } from '@inkcanvas/controls';
import { BoardCloud, decodeBoardArchive } from '@inkcanvas/platform';
import type { CloudBoardEntry } from '@inkcanvas/platform';
import { DesktopMcp } from '@inkcanvas/platform';
import { desktopToolbar, DESKTOP_TOOLBAR_MAIN_VISIBLE, DESKTOP_TOOLBAR_TOOL,
  supportsTabletToolbar } from '../entryability/DesktopToolbar';
import { applySavedLanguage } from '../entryability/AppLanguage';
import { FollowPresentation, listFollowWindows } from '../entryability/DesktopWindowFollow';
import { WebAnnotationPanel } from './WebAnnotationPanel';
import type { McpTool } from '@inkcanvas/platform';
import { boardPreview } from '@inkcanvas/controls';
import type { BoardNavigatorModel, BoardPreview, PreviewItem } from '@inkcanvas/controls';
import { picker, fileIo, fileUri } from '@kit.CoreFileKit';
import { KeyCode } from '@kit.InputKit';
import { promptAction, matrix4, componentSnapshot, window, screenshot, display } from '@kit.ArkUI';
import { PalmCalibrationSession, PalmCalibrationSample, PALM_CALIBRATION_SAMPLES, matchingPalmThreshold } from '@inkcanvas/core';
import { registerInkIconFonts } from './InkIconFonts';
import { OfficeMedia, OfficePage, OfficePageSource, OFFICE_RENDERER_URL, officeRendererResource } from './OfficePageSource';
import { MAX_BOARD_PDF_TRANSFER } from './OfficePdf';
import { encodeEnbFile, readEnbFile } from './EnbFiles';
import { enbHasUnsupportedContent } from './EnbModel';
import { CoursewarePdfSource, PDF_READER_URL, PdfWebBridge, pdfReaderResource } from './LocalPdfSource';
import type { ProtectedPdfStroke } from './LocalPdfSource';
import { BOARD_PDF_URL, BoardPdfRangeBridge } from './BoardPdfRangeBridge';
import type { SourceDocument } from '@inkcanvas/platform';
import { MAX_DOCUMENT, MAX_PDF_DOCUMENT, MAX_PDF_PAGES, OFFICE_TYPES } from './OfficeContract';
import { IncomingCourseware, incomingDialogSize, incomingFileLabel, pendingDocument } from './IncomingCourseware';
import { CoursewareReturn } from './CoursewareReturn';
import { organizePdf, writeOfficePdf } from './OfficeOutput';
import { renderBoardPagePng, renderBoardSelectionPng, writeBoardDocumentPdf } from './BoardVisualExport';
import { savePickedDocument } from './DocumentSavePicker';
import type { BoardVisualPage } from './BoardVisualExport';
import { coursewareDataFingerprint, documentDataSha256 } from '@inkcanvas/platform';
import { PdfInkWriteRecord, pdfInkTransform, restorePdfPages, transformPdfInk } from './PdfEditableInk';
import { encodePdfInk, MAX_BOARD_BYTES, StrokeAttributes } from '@inkcanvas/core';
import { pdfBoardPage, pdfBoardTransform } from './PdfBoardImport';
import { BOARD_PDF_ISOLATION_BATCH, BoardPdfTileCache, IsolatedBoardPdfPages, isolateBoardPdfPages } from './BoardPdfRuntime';
import { BOARD_PDF_TILE_URL, BoardPdfWebTiles } from './BoardPdfWebTiles';
import { boardPdfTile } from './BoardPdfViewport';
import { DesktopMcpServer, DESKTOP_MCP_ENDPOINT } from '@inkcanvas/platform';
import {
  GeometryConstruction, GEOMETRY_PROVIDER, constructionBoardStrokes, constructionPlacement, newConstruction, parseConstruction
} from './GeometryConstruction';
import { ConstructionPanel } from './ConstructionPanel';
import { ConstructionLabels } from './ConstructionLabels';
import { PhysicsLabNavigation, PhysicsLabPanel } from './PhysicsLabPanel';
import { decodeLabChartMetadata, encodeLabChartMetadata, isLabChartMetadata, labUtf8Length } from './LabBridgeProtocol';
import type { LabFrame } from './LabBridgeProtocol';
import type { LabPresentationGrant } from './LabPresentationGrant';
import { CloudLabPresentation } from './CloudLabPresentation';
import { CloudPresentationLogin } from './CloudPresentationLogin';
import { CloudPresentationViewer, CloudViewerNavigation } from './CloudPresentationViewer';
import { CloudScreenNavigation, CloudScreenPublisher } from './CloudScreenPublisher';
import { easyTierNetworks } from './EasyTierNetwork';
import { MobilePlugins } from '@inkcanvas/features';
import type { MobileDependency, MobilePlugin } from '@inkcanvas/features';
import { mobilePluginForCommand, readDisabledMobilePlugins, revokedMobilePlugins, writeDisabledMobilePlugins,
  PLUGIN_INKCAST, PLUGIN_EASYTIER, PLUGIN_CLOUD, PLUGIN_GEOMETRY, PLUGIN_VISUALIZER, PLUGIN_PHYSICS,
  PLUGIN_SHAPE_EXPANSION } from './MobilePluginPreferences';
import { ClassroomPanel } from './ClassroomPanel';
import { ClassroomScores } from './ClassroomMath';
import { LotteryPanel } from './LotteryPanel';
import { InkCastLabLink, InkCastPanel } from './InkCastPanel';
import { InkCastForeground } from './InkCastPages';
import { PdfReadingLayout, PdfStrokePart } from './PdfReadingLayout';
import { WordEditorPanel } from './WordEditorPanel';
import { OfficeTextPanel } from './OfficeTextPanel';
import type { OfficeMatch } from './OfficeSearch';
import { OfficeSlidePanel, OfficeSlideThumbnail } from './OfficeSlidePanel';
import { DocumentTools } from './DocumentTools';
import { DocumentFrame } from './DocumentFrame';
import { DocumentScroll } from './DocumentScroll';
import { ASSISTANT_SUFFIXES, readAssistantFile } from './AssistantFiles';
import { captureSelection } from './AssistantSelection';
import { OfficeTextBlock, readPresentationText, readWordText } from './OfficeTextReader';
import { UndoStack } from '@inkcanvas/core';
import { textRecognition } from '@kit.CoreVisionKit';
import { pasteboard, BusinessError, systemDateTime } from '@kit.BasicServicesKit';
import { common, ConfigurationConstant } from '@kit.AbilityKit';
import { DEBUG, VERSION_NAME } from 'BuildProfile';
import { hilog } from '@kit.PerformanceAnalysisKit';
import { SmartScriptFrameDiagnostics } from './SmartScriptFrameDiagnostics';
import { util } from '@kit.ArkTS';
import { url as arkUrl } from '@kit.ArkTS';
import { image } from '@kit.ImageKit';
import { media } from '@kit.MediaKit';
import { PaperScanPanel } from './PaperScanPanel';
import { VisualizerInstallPanel } from './VisualizerInstallPanel';
import { VisualizerPackageSource, VisualizerPackageStore } from './VisualizerPackageStore';
import type { InstalledVisualizerPackage } from './VisualizerPackageStore';
import { visualizerPackageIsNewer } from './VisualizerPackage';
import { VisualizerRelease } from './GeneratedVisualizerRelease';
import { InkWashPreview } from './InkWashPreview';
import { washOptions } from '@inkcanvas/core';
import { ScanPreview } from './PaperScanModel';

const SETTINGS_WIDE_MIN_WIDTH = 720;

interface AssistantArchive {
  time: number;
  session: AssistantSession;
  attachments: AssistantAttachment[];
}

interface AssistantPreferences {
  active: number;
  profiles: AssistantModelProfile[];
}

interface ToolPreset {
  name: string;
  settings: string;
}

interface AssistantBoardObject {
  Id: string;
  FontSize: number;
  Left: number;
  Top: number;
  Width: number;
  Height: number;
  Source: string;
  CreatedAt: number;
  Latex?: string;
  Type?: string;
  Content?: string;
}

interface PdfReadingImage {
  index: number;
  bitmap: image.PixelMap | null;
  x: number;
  y: number;
  width: number;
  height: number;
}

// 应用内 UI 偏好（减少动效开关）。独立于 Settings.json，避免分叉跨端设置格式。
interface BoardImageCacheEntry {
  data: string;
  pixelMap: image.PixelMap;
}

interface BoardPaintFrame {
  ink: DrawCommand[];
  raster: CanvasRasterLayer[];
  pdfAssets: Map<number, BoardAsset>;
  lastRaster: CanvasRasterLayer[] | null;
}

interface BoardPaintCache {
  document: InkDocument;
  version: number;
  layers: number;
  revision: number;
  order: BoardPaintOrder;
  frame: BoardPaintFrame | null;
  morphSlots: Map<InkStroke, number> | null;
  smooth: boolean;
}

interface UiPrefs {
  reduceMotion: boolean;
  glassEnabled: boolean;
  glassIntensity: number;
  // InkCast 局域网墨迹同步（默认关闭，地址可经 hdc rport 指向 127.0.0.1）
  inkCastEnabled: boolean;
  inkCastConsentVersion?: number;
  inkCastHost: string;
  inkCastPort: number;
  // 透明批注模式：窗口与画布透明，配合系统悬浮窗覆盖教材批注
  transparentAnnotate: boolean;
  inkSmoothEnabled: boolean;
  penOffsetX: number;
  penOffsetY: number;
  polygonCount?: number;
}

// 端侧 OCR 结果：Text 为空时仍需区分“设备没有 OCR”与“没识别到文字”。
interface OcrOutcome {
  Text: string;
  Available: boolean;
}

// 更新日志静态条目（摘要自 CHANGELOG.md；HarmonyOS 移植版随 HAP 分发，不读外部文件）。
interface ChangelogEntry {
  version: string;
  title: string;
  items: string[];
}

// AI 贴回卡片元数据（随画板图片资产保存，ContentType 标记）。
interface AiCardPayload {
  Kind: number;
  Text: string;
  Latex: string;
}

// PPT 内嵌音频播放状态（稳定标识符，仅渲染时翻译）。
const PPT_AUDIO_LOADING: string = 'loading';
const PPT_AUDIO_PLAYING: string = 'playing';
const PPT_AUDIO_PAUSED: string = 'paused';
const PPT_AUDIO_COMPLETED: string = 'completed';
const PPT_AUDIO_ERROR: string = 'error';

// 更新日志条目：原文保留在语言目录，构建 UI 时按当前语言取值。
function changelogEntries(): ChangelogEntry[] {
  return [
    {
      version: '3.4.0',
      title: t('app.changelog.v340.title'),
      items: [
        t('app.changelog.v340.item0'),
        t('app.changelog.v340.item1'),
        t('app.changelog.v340.item2'),
        t('app.changelog.v340.item3'),
        t('app.changelog.v340.item4'),
        t('app.changelog.v340.item5')
      ]
    },
    {
      version: '3.3.0',
      title: t('app.changelog.v330.title'),
      items: [
        t('app.changelog.v330.item0'),
        t('app.changelog.v330.item1'),
        t('app.changelog.v330.item2')
      ]
    },
    {
      version: '3.1.0',
      title: t('app.changelog.v310.title'),
      items: [
        t('app.changelog.v310.item0'),
        t('app.changelog.v310.item1'),
        t('app.changelog.v310.item2'),
        t('app.changelog.v310.item3')
      ]
    },
    {
      version: '3.0.0',
      title: t('app.changelog.v300.title'),
      items: [
        t('app.changelog.v300.item0'),
        t('app.changelog.v300.item1'),
        t('app.changelog.v300.item2')
      ]
    }
  ];
}

@Entry
@Component
struct Index {
  @State dark: boolean = false;
  @State paletteOpen: boolean = false;
  @State palettePinned: boolean = false;
  @State paletteLight: boolean | null = null;
  @State paletteBrush: InkBrush = InkBrush.Pen;
  @State shapeOpen: boolean = false;
  @State toolsOpen: boolean = false;
  @State toolGroup: string = 'files';
  private toolScroller: Scroller = new Scroller();
  @State selectedId: string = 'pen';
  @State private canUndo: boolean = false;
  @State private canRedo: boolean = false;
  @State private canClear: boolean = false;
  @State widthMenu: number = 5;
  @State alpha: number = 140;
  @State taperIndex: number = 0;
  @State currentPacked: number = 0xFF000000;
  @State selectedShape: number = -1;
  @State shapePolygons: boolean = false;
  @State shapeLibrary: boolean = false;
  @State polygonCount: number = 5;
  @State shapeSticky: boolean = false;
  @State collapsed: boolean = false;
  @State pptActive: boolean = false;
  @State mode: string = 'annotate';
  @State startDismissed: boolean = false;
  @State coursewarePage: image.PixelMap | null = null;
  @State coursewareIndex: number = 0;
  @State coursewareCount: number = 0;
  @State coursewareName: string = '';
  @State coursewareKind: string = '';
  @State private pdfCanAnnotate: boolean = true;
  @State private pdfCanCopy: boolean = true;
  @State private pdfCanOrganize: boolean = true;
  @State coursewareBusy: boolean = false;
  @State openingDocumentName: string = '';
  private openingDocumentCancelled: boolean = false;
  @State officeRendererMounted: boolean = false;
  @State private scanRendererMounted: boolean = false;
  private scanRendererUsers: number = 0;
  @State pdfRendererMounted: boolean = false;
  @State officeNotesOpen: boolean = false;
  @State officeNotes: string = '';
  @State pptStages: number = 0;
  @State pptStage: number = 0;
  @State pptMedia: OfficeMedia[] = [];
  @State pptMediaListOpen: boolean = false;
  @State pptMediaPath: string = '';
  @State pptMediaName: string = '';
  @State pptAudioState: string = '';
  @State presentationFullscreen: boolean = false;
  @State coursewareZoom: number = 1;
  @State coursewareImageRect: number[] = [0, 0, 0, 0];
  private coursewarePanX: number = 0;
  private coursewarePanY: number = 0;
  private coursewarePinchScale: number = 1;
  @State officeTextOpen: boolean = false;
  @State officeTextTitle: string = '';
  @State officeTextBlocks: OfficeTextBlock[] = [];
  @State officeSlidesOpen: boolean = false;
  @State officeFocusSearch: boolean = false;
  @State officeSlidesBusy: boolean = false;
  @State officeSlideStart: number = 0;
  @State officeSlideThumbnails: OfficeSlideThumbnail[] = [];
  private officeSlideGeneration: number = 0;
  private presentationWindow: window.Window | null = null;
  private presentationWasMaximized: boolean = false;
  @State presentationWindowChanging: boolean = false;
  @State pptTransitionOpacity: number = 1;
  @State pptTransitionX: number = 0;
  @State pptTransitionY: number = 0;
  @State wordEditorOpen: boolean = false;
  @State wordRows: string[] = [];
  @State wordParagraphCount: number = 0;
  @State wordOffset: number = 0;
  @State wordIndex: number = -1;
  @State wordText: string = '';
  @State wordDirty: boolean = false;
  private wordContentEdited: boolean = false;
  private pptTransitionEpoch: number = 0;
  private pptMediaRelative: string = '';
  private pptAudioPlayer: media.AVPlayer | null = null;
  private pptVideo: VideoController = new VideoController();
  private pptAudioFile: fileIo.File | null = null;
  @State coursewarePasswordOpen: boolean = false;
  @State coursewarePassword: string = '';
  @State coursewarePasswordError: boolean = false;
  @State windowFollowOpen: boolean = false;
  @State windowFollowTargets: window.MainWindowInfo[] = [];
  @State countdownOpen: boolean = false;
  @State countdownDisplay: number = 60;
  @State countdownRing: number = 1;
  @State countdownRunning: boolean = false;
  @State countdownCompact: boolean = false;
  @State countdownFullscreen: boolean = false;
  @State countdownFinished: boolean = false;
  @State countdownPiPActive: boolean = false;
  // G3 选区工具条：随选区放置（FloatingToolbarLayout 候选评分，差异化紧凑形态）。
  @State selectionToolbarOpen: boolean = false;
  @State private selectionModeOpen: boolean = false;
  @State private selectionDockX: number = -1;
  @State private lassoSelection: boolean = false;
  @State private selectFullyEnclosed: boolean = true;
  @State private regionSelectionActive: boolean = false;
  @State selectionToolbarWidth: number = 344;
  @State private selectionToolbarHistory: number = 0;
  @State private selectionCharacterSpacing: number = 1;
  @State private selectionLineSpacing: number = 1;
  @State cloneMode: boolean = false;
  @State selectionMultiMode: boolean = false;
  @State selectionBarPage: string = '';
  @State selectionBarParent: string = '';
  @State selectionTransformActive: boolean = false;
  @State advancedTransforms: boolean = false;
  @State advancedSelectionUi: AdvancedSelectionState | null = null;
  @State advancedSelectionReady: boolean = false;
  @State selectionOrderAvailable: boolean[] = [false, false, false, false];
  @State hasInkSelection: boolean = false;
  @State private hasHandwritingSelection: boolean = false;
  @State selectionToolbarX: number = 0;
  @State selectionToolbarY: number = 0;
  private classroomScores: ClassroomScores = new ClassroomScores();
  @State classroomPanel: string = '';
  @State lotteryOpen: boolean = false;
  @State lotteryNames: string = '';
  @State lotteryResult: string = '';
  @State lotteryNoRepeat: boolean = false;
  @State lotteryRolling: boolean = false;
  @State lotteryGroups: string[] = [];
  @State lotteryCount: number = 1;
  @State lotterySingle: boolean = false;
  @State lotteryReplace: string = '';
  @State lotteryRemaining: number = -1;
  @State replayOpen: boolean = false;
  @State replayPlaying: boolean = false;
  @State replaySpeed: number = 1;
  @State replayProgress: number = 0;
  @State guideOpen: boolean = false;
  @State settingsOpen: boolean = false;
  @State settingsPage: SettingsPage = SettingsPage.General;
  @State private writingSection: number = 0;
  @State private settingsBrush: InkBrush = InkBrush.Pen;
  @State private writingPreview: PenDynamicsPreviewOptions | null = null;
  @State private handwritingPreview: SmartScriptPreviewOptions | null = null;
  @State settingsQuery: string = '';
  @State private settingsSearching: boolean = false;
  @State settingsCategoryOpen: boolean = false;
  @State settingsFileBusy: boolean = false;
  @State storedBoardCount: number = 0;
  @State storedHistoryCount: number = 0;
  @State storedInkCount: number = 0;
  private settingsScroller: Scroller = new Scroller();
  @State private settingsFocusItem: string = '';
  private settingsRevealRequest: number = 0;
  private settingsViewportTop: number = 0;
  private settingsViewportHeight: number = 0;
  private settingsRows: Map<string, number[]> = new Map<string, number[]>();
  @State boardOpen: boolean = false;
  @State shareBusy: boolean = false;
  @State inkCastPanelOpen: boolean = false;
  private inkCastForeground: InkCastForeground = new InkCastForeground();
  @State mobileSheet: string = '';
  @State private mobileParents: string[] = [];
  private coursewareFromBoard: boolean = false;
  private coursewareFromSideBoard: boolean = false;
  private coursewareReturn: CoursewareReturn | null = null;
  @State boardIndex: number = 0;
  @State boardPageCount: number = 1;
  @State boardBackground: number = 0;
  @State boardImagesVersion: number = 0;
  @State yesNoOpen: boolean = false;
  @State private decisionTitle: string = '';
  @State private decisionButton: string = '';
  @State yesNoMessage: string = '';
  @State updateOpen: boolean = false;
  @State changelogOpen: boolean = false;
  @State reduceMotion: boolean = false;
  @State glassEnabled: boolean = true;
  @State glassIntensity: number = 55;
  @State inkCastEnabled: boolean = false;
  @State inkCastHost: string = '127.0.0.1';
  @State inkCastPort: number = 9091;
  @State transparentAnnotate: boolean = false;
  @State inkSmoothEnabled: boolean = false;
  @State penOffsetX: number = 0;
  @State penOffsetY: number = 0;
  private inkCast: InkCastClient | null = null;
  @State barDragX: number = 0;
  @State barDragY: number = 0;
  // 每次拖动的起始位移基准：PanGesture 的 offset 是本次手势的累计值，
  // 直接赋值会丢掉上一次拖动的位置，造成第二次拖动跳位。
  private barDragBaseX: number = 0;
  private barDragBaseY: number = 0;
  @State windowWidth: number = 0;
  @State windowHeight: number = 0;
  // 内置 Segoe 图标字体是否已注册完成（未完成时工具栏回退系统 SymbolGlyph）。
  @State iconFontReady: boolean = false;
  private systemReduceMotion: boolean = false;
  private blurEnabled: boolean = false;
  private symbolIcons: boolean = true;
  private renderer: CanvasInkRenderer | null = null;
  private readonly committedCommands: CommittedStrokeCommands = new CommittedStrokeCommands();
  private readonly liveCommands: LiveStrokeCommands = new LiveStrokeCommands();
  private readonly touchInkHistory: TouchInkHistory = new TouchInkHistory();
  private readonly axisInput: CanvasAxisInput = new CanvasAxisInput();
  private deferInkRefresh: boolean = false;
  private inkRefreshPending: boolean = false;
  private inkEffectsVisible: boolean = false;
  private strokePredictor: StrokePredictor = new StrokePredictor();
  private controller: InkController = new InkController();
  @State private showSmartScriptProgress: boolean = false;
  private readonly smartScriptTask: SmartScriptTask = new SmartScriptTask();
  private smartScriptJob: SmartScriptJob | null = null;
  private smartScriptProgressTimer: number = -1;
  private annotateDocument: InkDocument = new InkDocument();
  private pdfBridge: PdfWebBridge = new PdfWebBridge();
  private pdfSource: CoursewarePdfSource = new CoursewarePdfSource(this.pdfBridge);
  private officeSource: OfficePageSource = new OfficePageSource();
  private courseware: CoursewareSession = new CoursewareSession();
  private coursewareRecovery: CoursewareRecovery | null = null;
  private coursewareCheckpointTimer: number = -1;
  private coursewareRecoveryWarning: boolean = false;
  private checkpointNoticePending: boolean = false;
  private coursewarePrivate: boolean = false;
  private replacingSession: CoursewareSession | null = null;
  private replacingVersions: Map<number, number> = new Map<number, number>();
  private wordLayoutDigest: string = '';
  private lastCoursewarePointers: Map<number, PointerSample> = new Map<number, PointerSample>();
  private coursewareKey: string = '';
  private coursewareSize: number[] = [0, 0];
  private pendingPdfPath: string = '';
  private pendingPdfKey: string = '';
  private pendingPdfName: string = '';
  private pendingPdfOriginal: SourceDocument | null = null;
  private pendingPdfInsertTarget: BoardDocument | null = null;
  private openedPdfPassword: string = '';
  private annotateView: Matrix3x2 = identityMatrix();
  // D8：课件源 PDF 沙箱路径（保存批注 PDF 用）。
  private coursewareSourcePath: string = '';
  private originalDocument: SourceDocument | null = null;
  private storage: StorageService | null = null;
  private mediaCache: StorageService | null = null;
  private countdown: CountdownEngine = new CountdownEngine();
  private countdownPiP: CountdownPiPService = new CountdownPiPService();
  private lottery: LotteryEngine = new LotteryEngine();
  private countdownTimer: number = -1;
  private lotteryTimer: number = -1;
  private replayTimer: number = -1;
  private replayClock: ReplayClock | null = null;
  // G6 落点成形动画驱动（16ms 帧步进；动画清空后自停）。
  private dotTimer: number = -1;
  private smartScriptFrameTimer: number = -1;
  @StorageProp('inkcanvasSmartScriptFrames') @Watch('smartScriptFramesChanged') smartScriptFrames: boolean = false;
  private smartScriptFrameDiagnostics: SmartScriptFrameDiagnostics | null = null;
  private smartScriptPosePainted: boolean = false;
  private animatedSelectionToolbar: boolean = false;
  private smartScriptPaintDocument: InkDocument | null = null;
  private smartScriptPaintView: number[] = [];
  private smartScriptRepaintOnShow: boolean = false;
  @State private settings: AppSettings = createDefaultSettings();
  private autoSave: AutoSaveService | null = null;
  // 手写笔手势订阅句柄（双击/轻捏轮转工具）；页面销毁时成对释放。
  private stylusBinding: StylusBinding | null = null;
  private board: BoardDocument = new BoardDocument();
  private mainBoard: BoardDocument = this.board;
  private sideBoard: BoardDocument | null = null;
  @State sideBoardOpen: boolean = false;
  @State boardNavigatorOpen: boolean = false;
  @State toolPresetOpen: boolean = false;
  @State toolPresetName: string = '';
  @State toolPresets: ToolPreset[] = [];
  @State renderHudOpen: boolean = false;
  @State renderHudText: string = '';
  @State scanOpen: boolean = false;
  private scanCameraFirst: boolean = false;
  private visualizerStore: VisualizerPackageStore = new VisualizerPackageStore();
  private visualizerInstallGeneration: number = 0;
  private visualizerDownloading: boolean = false;
  @State private visualizerInstallerOpen: boolean = false;
  @State private visualizerPackageLoading: boolean = true;
  @State private visualizerInstalling: boolean = false;
  @State private visualizerPackageStatus: string = '';
  @State private installedVisualizer: InstalledVisualizerPackage | null = null;
  @State scanBack: number = 0;
  @State scanBackground: boolean = false;
  @StorageLink('incomingCourseware') @Watch('incomingChanged') incomingCourseware: string = '';
  @State scanGallery: ScanPreview[] = [];
  @State interactionHints: boolean = false;
  @State boardEdgeHint: boolean = false;
  private edgeHintDocument: InkDocument | null = null;
  private edgeHintX: number = 0;
  private edgeHintY: number = 0;
  private edgeHintTimer: number = -1;
  private lastEdgeHint: number = 0;
  private renderHudAt: number = 0;
  private renderHudFrames: number = 0;
  private renderHudTime: number = 0;
  @State boardNavigator: BoardNavigatorModel = {
    bounds: [0, 0, 1, 1], viewport: [], items: [], strokes: [], zoom: 1
  };
  private boardNavigatorTimer: number = -1;
  private boardNavigatorContentKey: string = '';
  private boardNavigatorContentBounds: number[] = [Infinity, Infinity, -Infinity, -Infinity];
  private boardNavigatorContentItems: number[][] = [];
  private boardNavigatorContentStrokes: number[][] = [];
  private boardArchive: BoardArchive | null = null;
  @State private boardPdfRendererMounted: boolean = false;
  @State private boardPdfRangeMounted: boolean = false;
  @State private boardPdfTileMounted: boolean = false;
  @StorageProp('inkcanvasBoardPdfTiles') private boardPdfDiagnostics: boolean = false;
  @StorageProp('inkcanvasBoardPdfWebTiles') @Watch('boardPdfBackendChanged') private forceBoardPdfWebTiles: boolean = false;
  private boardPdfReported = new WeakSet<image.PixelMap>();
  private boardPdfObservation: number = -1;
  private boardPdfWorkBusy: boolean = false;
  private boardPdfBridge: OfficePageSource = new OfficePageSource();
  private boardPdfRangeBridge: BoardPdfRangeBridge = new BoardPdfRangeBridge();
  private boardPdfTiles: BoardPdfTileCache = new BoardPdfTileCache();
  private boardPdfWebTiles: BoardPdfWebTiles = new BoardPdfWebTiles();
  private recognitionHoldTimer: number = -1;
  @State boardFileBusy: boolean = false;
  @State activeInkLayer: number = 0;
  @State private layerHasInk: boolean = false;
  @State inkLayerCount: number = 1;
  @State plotOpen: boolean = false;
  @State formulaOpen: boolean = false;
  @State formulaInitial: string = '';
  @State formulaIndex: number = -1;
  @State formulaDragIndex: number = -1;
  @State formulaDx: number = 0;
  @State formulaDy: number = 0;
  private formulaPointer: number = -1;
  private formulaStartX: number = 0;
  private formulaStartY: number = 0;
  @State plotError: string = '';
  @State constructionOpen: boolean = false;
  @State private physicsLabOpen: boolean = false;
  @State private physicsLabAvailable: boolean = false;
  @State private disabledMobilePlugins: string[] = MobilePlugins.all().filter((plugin: MobilePlugin) => !plugin.defaultEnabled)
    .map((plugin: MobilePlugin) => plugin.id);
  @State private labAssetsAvailable: boolean = false;
  @State private blockedPluginTools: string[] = [];
  @State private easyTierVpnAvailable: boolean = false;
  @State private easyTierVpnChecking: boolean = false;
  private physicsNavigation: PhysicsLabNavigation = new PhysicsLabNavigation();
  private physicsFrame: LabFrame | null = null;
  private physicsEditing: BoardAsset | null = null;
  private physicsLastTap: BoardAsset | null = null;
  private physicsLastTapTime: number = 0;
  @State private physicsPairing: boolean = false;
  @State private physicsPairingVisible: boolean = false;
  @State private physicsCloudOpen: boolean = false;
  @State private physicsCloudBusy: boolean = false;
  @State private physicsCloudStatus: string = '';
  @State private physicsGrant: LabPresentationGrant | null = null;
  private physicsCloud: CloudLabPresentation | null = null;
  private physicsPairFrame: LabFrame | null = null;
  private physicsDataset: LabFrame | null = null;
  private physicsPendingSelection: BoardAsset | null = null;
  private physicsPairResult: ((value: boolean) => void) | null = null;
  private physicsLabLink: InkCastLabLink = new InkCastLabLink();
  @State construction: GeometryConstruction = newConstruction();
  @State constructionError: string = '';
  @State constructionGroup: string = '';
  @State mcpOpen: boolean = false;
  @State mcpBusy: boolean = false;
  private readonly mcpServer: DesktopMcpServer = new DesktopMcpServer();
  @State mcpServerToken: string = '';
  @State mcpServerBusy: boolean = false;
  @State mcpConnected: boolean = false;
  @State mcpAssistantEnabled: boolean = false;
  @State mcpNames: string[] = [];
  @State mcpResult: string = '';
  @State mcpToolDetail: string = '';
  @State mcpSelectedKind: string = '';
  @State mcpTemplateUri: string = '';
  @State mcpSelection: number = -1;
  private mcpClient: DesktopMcp | null = null;
  private mcpTools: McpTool[] = [];
  @State screenPickBusy: boolean = false;
  @State libraryOpen: boolean = false;
  @State libraryNaming: boolean = false;
  @State libraryBusy: boolean = false;
  @State libraryFiles: string[] = [];
  @State librarySnapshots: string[] = [];
  @State cloudOpen: boolean = false;
  @State private cloudWatchOpen: boolean = false;
  private cloudViewerNavigation: CloudViewerNavigation = new CloudViewerNavigation();
  @State private cloudScreenOpen: boolean = false;
  @State private cloudScreenModal: boolean = false;
  private cloudScreenNavigation: CloudScreenNavigation = new CloudScreenNavigation();
  @State cloudBusy: boolean = false;
  @State cloudConnected: boolean = false;
  @State cloudStatus: string = '';
  @State cloudNames: string[] = [];
  @State pdfOrganizerOpen: boolean = false;
  @State pdfOrganizerBack: number = 0;
  @State pdfOrganizerEditing: boolean = false;
  @State private pdfOrganizerImportOnly: boolean = false;
  @State writingFocus: boolean = false;
  @State writingPages: boolean = false;
  @State writingActions: boolean = false;
  @State writingRevision: number = 0;
  private railRefreshTimer: number = -1;
  private railVersion: number = -1;
  @State pdfSearchOpen: boolean = false;
  @State pdfQuery: string = '';
  @State pdfSearchBusy: boolean = false;
  @State pdfSearchError: string = '';
  @State pdfHits: PdfSearchHit[] = [];
  @State pdfHitIndex: number = -1;
  @State pdfHighlights: PdfHighlight[] = [];
  private pdfSearchTimer: number = -1;
  private pdfSearchRun: number = 0;
  @State pdfReadingMode: number = 0;
  @State pdfSingleCover: boolean = true;
  @State pdfWideGutter: boolean = false;
  @State pdfReadingImages: PdfReadingImage[] = [];
  private readonly pdfPageCommands: Map<number, CommittedStrokeCommands> = new Map<number, CommittedStrokeCommands>();
  private pdfRendering: boolean = false;
  private pdfWanted: number[] = [];
  private pdfOnScreen: number[] = [];
  private pdfReading: PdfReadingLayout | null = null;
  private pdfPageSizes: number[][] = [];
  private pdfView: Matrix3x2 = identityMatrix();
  @State private pdfZoom: number = 1;
  private pdfPinchScale: number = 1;
  private pdfPanPoints: Map<number, PointerSample> = new Map<number, PointerSample>();
  private pdfHistory: UndoStack = new UndoStack();
  private pdfBitmaps: Map<number, image.PixelMap> = new Map<number, image.PixelMap>();
  private pdfRenderTimer: number = -1;
  private readonly scrollMotion: DocumentScroll = new DocumentScroll();
  private scrollTicket: number = 0;
  private pdfTowardEnd: boolean = true;
  private pdfWindowKey: string = '';
  private pdfRenderMisses: Set<number> = new Set<number>();
  private pdfBitmapBytes: Map<number, number> = new Map<number, number>();
  @State private pdfProgressTop: number = 0;
  @State private pdfProgressSize: number = 0;
  @State pdfExportBusy: boolean = false;
  @State pdfImportProgress: string = '';
  private pdfImportCancelled: boolean = false;
  @State desktopToolbarOpen: boolean = false;
  @StorageProp(DESKTOP_TOOLBAR_MAIN_VISIBLE) desktopMainVisible: boolean = true;
  @State webAnnotationOpen: boolean = false;
  @State desktopToolbarStarting: boolean = false;
  private pendingFollowTarget: window.MainWindowInfo | null = null;
  private windowFollowPresentation: FollowPresentation | null = null;
  private desktopToolbarTimer: number = -1;
  private cloud: BoardCloud | null = null;
  private cloudFiles: CloudBoardEntry[] = [];
  @State boardNativeObjects: BoardNativeText[] = [];
  @State private boardNativeVersion: number = 0;
  @State boardView: number[] = [1, 0, 0, 1, 0, 0];
  private boardGridSettings: RenderingContextSettings = new RenderingContextSettings(true);
  private boardGridContext: CanvasRenderingContext2D = new CanvasRenderingContext2D(this.boardGridSettings);
  // G1 套索擦覆盖层：闭合虚线多边形 + 35α 填充（视图 DIP）。
  private lassoSettings: RenderingContextSettings = new RenderingContextSettings(true);
  private lassoContext: CanvasRenderingContext2D = new CanvasRenderingContext2D(this.lassoSettings);
  private confirmAction: (() => void) | null = null;
  private mediaPaths: Map<string, string> = new Map<string, string>();
  private boardPixelMaps: Map<string, BoardImageCacheEntry> = new Map<string, BoardImageCacheEntry>();
  private boardPaintCache: BoardPaintCache | null = null;
  // 视频进度保持：切页/退出时记录 currentTime，回到该页 onPrepared 恢复。
  private videoControllers: Map<string, VideoController> = new Map<string, VideoController>();
  private videoPositions: Map<string, number> = new Map<string, number>();
  private videoPlaying: Map<string, boolean> = new Map<string, boolean>();
  // 画板图片拖拽（Select/Pan 工具下命中图片时接管触摸；单次拖拽记一个页内撤销单元）。
  private dragAsset: BoardAsset | null = null;
  private dragBefore: ElementGeometry | null = null;
  private dragStartX: number = 0;
  private dragStartY: number = 0;
  private dragPointerId: number = -1;
  private boardImageTouch: PointerSample | null = null;
  // 画笔光标（isShowCursor）：跟随指针的指示环。
  @State cursorX: number = 0;
  @State cursorY: number = 0;
  @State cursorVisible: boolean = false;
  // 指针最后有效坐标：Up/Cancel 的 changedTouches 偶发返回 (0,0)，
  // 直接落笔会让笔画末端连到画布原点（表现为“从画布中心拉出一根线”）。
  private touchXSeen: Map<number, number> = new Map<number, number>();
  private touchYSeen: Map<number, number> = new Map<number, number>();
  // 浮动工具栏命中区：在其上点按/拖动不应进入墨迹控制器（笔工具下会误写）。
  private barFrameX: number = 0;
  private barFrameY: number = 0;
  private barFrameW: number = 0;
  private barFrameH: number = 0;
  private barPointerId: number = -1;
  // 端侧 OCR 初始化状态（首次识别时 init，失败后不再重试以免反复阻塞）。
  private ocrReady: boolean = false;
  private ocrTried: boolean = false;
  // 触摸校准垫：采集接触宽度样本。
  @State calibrationOpen: boolean = false;
  @State calibrationSamples: number[] = [];
  @State private palmCalibrationOpen: boolean = false;
  @State private palmCalibrationFingers: number = 0;
  @State private palmCalibrationPalms: number = 0;
  @State private palmCalibrationThreshold: number = 0;
  @State private palmCalibrationStatus: number = PalmCalibrationSample.Waiting;
  @State private palmScreenKey: string = '';
  private palmCalibrationScreen: string = '';
  private palmCalibration: PalmCalibrationSession = new PalmCalibrationSession();
  // ---- AI 魔法套索 --------------------------------------------------------
  @State lassoArmed: boolean = false;
  @State lassoActive: boolean = false;
  @State assistantOpen: boolean = false;
  @State assistantAnswerReady: boolean = false;
  private latestAssistantAnswer: string = '';
  @State assistantLibraryOpen: boolean = false;
  @State assistantModelNames: string[] = [];
  @State assistantModelIndex: number = 0;
  @State assistantAttachmentNames: string[] = [];
  @State private assistantAttachmentImages: string[] = [];
  @State private assistantPicture: string = '';
  @State private assistantPictureIndex: number = -2;
  @State private assistantPreviewPending: boolean = false;
  @State private assistantPendingQuestion: string = '';
  @State assistantArchiveNames: string[] = [];
  @State assistantAttachBusy: boolean = false;
  @State assistantProfileBusy: boolean = false;
  @State assistantDemoMode: boolean = true;
  private assistantProfiles: AssistantModelProfile[] = [];
  private assistantAttachments: AssistantAttachment[] = [];
  private assistantArchives: AssistantArchive[] = [];
  @State assistantState: number = AssistantState.Idle;
  @State assistantMode: number = AssistantMode.Auto;
  @State assistantText: string = '';
  @State private assistantFormulaChoices: string[] = [];
  @State assistantFormula: string = '';
  @State assistantStatus: string = '';
  @State assistantError: string = '';
  @State assistantThumb: string = '';
  @State assistantCanPaste: boolean = false;
  @State assistantCardX: number = 24;
  @State assistantCardY: number = 96;
  @State assistantCardW: number = 360;
  @State assistantCardMaxH: number = 480;
  @State assistantPasteFlash: boolean = false;
  private lassoPoints: LassoPoint[] = [];
  private lassoPointerId: number = -1;
  private assistantSession: AssistantSession = createSession(AssistantMode.Auto, '');
  private assistantClient: AiClient | null = null;
  private assistantStream: AssistantStream | null = null;
  private assistantRun: number = 0;
  private assistantToolCalls: AssistantToolCall[] = [];
  private assistantToolResults: AssistantToolResult[] = [];
  private assistantAnchorWorld: SelectionRect | null = null;
  private assistantAnchorView: SelectionRect | null = null;
  private assistantLastMode: number = AssistantMode.Auto;
  private assistantCardDragX: number = 0;
  private assistantCardDragY: number = 0;
  private assistantTimeoutTimer: number = -1;
  private ctrlHeld: boolean = false;
  private shiftHeld: boolean = false;

  // ---- AI 教学助手（鸿蒙端增强；内容来自端侧确定性演示引擎） ----
  @State aiCaptureOpen: boolean = false;
  @State aiScanning: boolean = false;
  @State aiCaptureKind: number = 0;
  @State aiResultOpen: boolean = false;
  @State aiResult: AiRecognizeResult = {
    Kind: 0,
    Title: '',
    Badge: '',
    Question: '',
    Formula: '',
    Steps: [],
    Tags: [],
    Confidence: 0.9,
    Engine: ''
  };
  @State aiNotesGenerating: boolean = false;
  @State aiNotesProgress: number = 0;
  @State aiNotesOpen: boolean = false;
  @State aiNotes: LectureNotes = {
    Title: '',
    Subtitle: '',
    Cards: [],
    Markdown: '',
    Coverage: 0
  };
  @State aiSnapOpen: boolean = false;
  @State aiSnapOptions: ShapeSnapOption[] = [];

  aboutToDisappear(): void {
    this.stopBoardShapeHold();
    this.controller.ShapeHoldChanged = null;
    this.controller.CancelHeldRecognition(false);
    this.cancelVisualizerInstall();
    if (this.boardFileBusy && this.openingDocumentName) this.openingDocumentCancelled = true;
    this.controller.CancelSmartScriptWork();
    this.controller.SmartScriptMorphTime = null;
    this.stopSmartScriptPaint();
    this.controller.SmartScriptMorphEvent = null;
    this.smartScriptFrameDiagnostics = null;
    this.stopCloudScreen();
    if (this.railRefreshTimer >= 0) clearTimeout(this.railRefreshTimer);
    this.railRefreshTimer = -1;
    this.finishDecision(false);
    this.inkCastForeground.setVisible(false);
    this.inkCast?.close();
    this.inkCast = null;
    if (this.pdfImportProgress.length > 0) {
      this.cancelPdfImport();
      this.pdfExportBusy = false;
    }
    void this.restorePresentationWindow().catch(() => {});
    this.releaseOfficeSlideThumbnails();
    this.releaseBoardPixelMaps();
    this.dismissBoardEdgeHint();
    this.controller.FlushTouchLift();
    this.controller.ClearLaser(false);
    if (this.mode === 'courseware') {
      this.flushCoursewareCheckpoint();
      this.detachCoursewareRecovery(false);
      this.exitCourseware(false, true);
    }
    this.cancelCoursewarePassword();
    if (is2in1() || supportsTabletToolbar()) {
      desktopToolbar.releaseHost();
      if (this.desktopToolbarTimer >= 0) clearTimeout(this.desktopToolbarTimer);
    }
    this.mcpClient?.disconnect();
    void this.mcpServer.stop();
    if (this.boardNavigatorTimer >= 0) clearTimeout(this.boardNavigatorTimer);
    this.cloud?.close();
    this.stopCountdownTimer();
    this.stopLotteryTimer();
    this.stopReplayTimer();
    this.countdownPiP.stop();
    this.abortAssistantStream();
    this.releaseStylusGesture();
  }

  aboutToAppear(): void {
    if (is2in1() || supportsTabletToolbar()) {
      desktopToolbar.bind((action: string) => this.handleDesktopToolbar(action), (visible: boolean) => {
        if (!visible && this.desktopToolbarStarting) {
          promptAction.showToast({ message: t('dialogs.toast.toolbarDetachFailed') });
        }
        this.desktopToolbarOpen = visible;
        this.desktopToolbarStarting = false;
        if (this.desktopToolbarTimer >= 0) clearTimeout(this.desktopToolbarTimer);
        this.desktopToolbarTimer = -1;
        const followTarget = this.pendingFollowTarget;
        this.pendingFollowTarget = null;
        if (visible && followTarget !== null) void this.chooseFollowWindow(followTarget);
        else if (followTarget !== null) this.windowFollowPresentation = null;
        if (visible && is2in1() && this.transparentAnnotate && followTarget === null) {
          setTimeout(() => {
            if (this.desktopToolbarOpen && this.transparentAnnotate) {
              void desktopToolbar.activate('pen').catch(() => promptAction.showToast({
                message: t('dialogs.toast.desktopToolbarFailed')
              }));
            }
          }, 300);
        }
      });
    }
    this.iconFontReady = registerInkIconFonts(this.getUIContext());
    try { this.labAssetsAvailable = getContext(this).resourceManager.getRawFileContentSync('physics/index.html').length > 0; }
    catch { this.labAssetsAvailable = false; }
    this.storage = new StorageService(getContext(this).filesDir);
    void this.loadVisualizerPackage(this.storage);
    const bundledPlugins = MobilePlugins.all();
    this.disabledMobilePlugins = readDisabledMobilePlugins(this.storage.readText('MobilePlugins.json'),
      bundledPlugins.map((plugin: MobilePlugin) => plugin.id), this.disabledMobilePlugins);
    this.refreshMobilePluginTools();
    this.pdfBridge.sandboxDirectory = getContext(this).filesDir;
    this.mediaCache = new StorageService(getContext(this).cacheDir);
    this.boardPdfWebTiles.initialize((mounted: boolean): void => { this.boardPdfTileMounted = mounted; });
    this.boardPdfTiles.initialize(getContext(this).cacheDir, () => {
      if (this.boardOpen && !this.scanBackground) this.refreshScene();
    }, () => DEBUG && this.boardPdfDiagnostics, () => this.boardPdfNativeTilesAvailable(), this.boardPdfWebTiles);
    // 语言必须在其后任何 t() 之前装载：先读 Settings.json，再初始化助手库等文本。
    const settingsText = this.storage.readText('Settings.json');
    if (settingsText !== null) {
      this.settings = parseSettings(settingsText);
    }
    this.mainBoard.Background = this.settings.canvas.usingWhiteboard ? BoardBackground.White : BoardBackground.Black;
    applySavedLanguage(getContext(this) as common.Context, this.settings.appearance.language);
    this.loadAssistantLibrary();
    this.loadToolPresets();
    this.controller.Document = this.annotateDocument;
    this.controller.NewShapeGroupId = () => util.generateRandomUUID();
    this.controller.ReaderInkContext = (): ReaderInkOptions | null => this.readerInkContext();
    this.controller.Invalidated = () => {
      this.refreshScene();
    };
    this.controller.SmartScriptWorkCanceled = () => this.clearSmartScriptTask();
    this.controller.SmartScriptMorphTime = (): number | null => this.startSmartScriptPaint();
    this.controller.PointerStrokeCommitted = () => {
      this.castLastStroke();
      this.checkBoardEdge();
    };
    this.controller.ShapeHoldChanged = (): void => this.scheduleBoardShapeHold();
    this.controller.ToolChanged = () => {
      this.stopDocumentScroll();
      this.pdfPanPoints.clear();
      if (this.controller.Tool !== InkTool.Select) this.selectionModeOpen = false;
      this.shapeSticky = this.controller.Tool === InkTool.Shape && this.controller.StickyShape;
      if (this.controller.Tool === InkTool.Pen && this.selectedId === 'shapes') this.selectedId = 'pen';
      this.applyInkColor();
      if (this.interactionHints) this.showInkToolHint();
      this.refreshScene();
    };
    // G2 元素选区桥：画板模式注入当前页图片/视频为可选元素。
    this.controller.GetSelectableElements = (): ISelectionElement[] => {
      if (!this.boardOpen) {
        return [];
      }
      const result: ISelectionElement[] = [];
      const images = this.board.Current.Images;
      for (let i = 0; i < images.length; i++) {
        if (!images[i].IsPageBackground) result.push(new BoardSelectionElement(this.board, images[i], false));
      }
      const media = this.board.Current.Media;
      for (let i = 0; i < media.length; i++) {
        result.push(new BoardSelectionElement(this.board, media[i], true));
      }
      return result;
    };
    this.controller.SelectionElementTapped = (id: string): void => {
      if (!this.boardOpen) return;
      const asset = this.board.Current.Images.find((item: BoardAsset) => item.Id === id);
      this.handleBoardChartTap(asset ?? null);
    };
    // 选区变化：元素在场/离场需刷新画板 ForEach；选区工具条（G3）随动。
    this.controller.SelectionChanged = () => {
      // D1：元素在场/离场与选区变化都可能改变层序 → 置脏 + 画板重排。
      this.controller.MarkLayerOrderDirty();
      this.boardImagesVersion++;
      this.selectionToolbarOpen = this.controller.HasSelection;
      this.selectionMultiMode = this.controller.MultiSelect;
      if (!this.selectionToolbarOpen) {
        this.selectionBarPage = '';
        this.selectionBarParent = '';
      }
      this.refreshSelectionSpacing();
      if (this.selectionToolbarOpen) {
        this.cloneMode = this.controller.CloneMode;
        this.hasInkSelection = this.controller.Selection.length > 0;
        this.hasHandwritingSelection = this.controller.HasHandwritingSelection;
        this.selectionOrderAvailable = [0, 1, 2, 3].map((action: number): boolean =>
          this.controller.CanArrangeSelection(action));
      }
      if (this.selectionToolbarOpen || this.selectionMultiMode) this.updateSelectionToolbarPosition();
      this.refreshScene();
    };
    this.controller.CurrentAttributes.BaseWidth = 2.5;
    // 能力探测：系统材质 / Symbol 图标 / 系统减少动效（失败均回退保守值）。
    try {
      this.blurEnabled = supportsSystemMaterial();
    } catch (e) {
      this.blurEnabled = false;
    }
    try {
      this.symbolIcons = supportsSymbolGlyph();
    } catch (e) {
      this.symbolIcons = false;
    }
    this.refreshSystemMotionPreference();
    this.loadUiPrefs();
    this.smartScriptFramesChanged();
    this.syncInkCast();
    setTimeout(() => {
      this.applyWindowTransparency();
    }, 300);
    this.applySettings();
    if (this.settings.startup.isFoldAtStartup) {
      this.collapsed = true;
    }
    this.lottery.PeopleCount = this.settings.randSettings.peopleCount;
    this.lotteryNoRepeat = this.settings.randSettings.isNotRepeatName;
    const launchMode = AppStorage.get<string>('launchMode');
    if (launchMode === 'board') { this.openBoard(); }
    this.rebuildAutoSave();
    this.controller.SlideFlipRequested = (next: boolean) => {
      if (this.mode === 'courseware' && this.settings.behavior.isEnableFingerGestureSlideShowControl) {
        this.showCoursewarePage(this.coursewareIndex + (next ? 1 : -1));
      }
    };
    this.setupStylusGesture();
    this.incomingChanged();
    if (is2in1() && this.transparentAnnotate && launchMode === 'annotate') {
      setTimeout(() => {
        if (!this.desktopToolbarOpen && !this.desktopToolbarStarting && this.transparentAnnotate) {
          void this.openDesktopToolbar();
        }
      }, 600);
    }
  }

  private loadUiPrefs(): void {
    if (this.storage === null) {
      return;
    }
    const text = this.storage.readText('UiPrefs.json');
    if (text === null) {
      // 电脑端首次运行默认进入独立透明屏幕批注模式。用户可在设置中
      // 关闭该模式，选择会保存在 UiPrefs.json。
      this.transparentAnnotate = is2in1();
      return;
    }
    try {
      const prefs = JSON.parse(text) as UiPrefs;
      this.reduceMotion = prefs.reduceMotion === true;
      this.glassEnabled = prefs.glassEnabled !== false;
      const intensity = prefs.glassIntensity;
      this.glassIntensity = (typeof intensity === 'number' && intensity >= 0 && intensity <= 100) ? intensity : 55;
      // Old builds persisted true even when the user had never opened the sync setting.
      this.inkCastEnabled = prefs.inkCastConsentVersion === 1 && prefs.inkCastEnabled === true;
      const castHost = prefs.inkCastHost;
      this.inkCastHost = (typeof castHost === 'string' && castHost.length > 0) ? castHost : '127.0.0.1';
      const castPort = prefs.inkCastPort;
      this.inkCastPort = (typeof castPort === 'number' && castPort > 0 && castPort < 65536) ? castPort : 9091;
      // 兼容旧版 UiPrefs：缺少该字段时按电脑端透明批注处理；
      // 字段存在时严格尊重用户的开关状态。
      this.transparentAnnotate = typeof prefs.transparentAnnotate === 'boolean'
        ? prefs.transparentAnnotate : is2in1();
      this.inkSmoothEnabled = prefs.inkSmoothEnabled === true;
      this.penOffsetX = normalizePenOffset(prefs.penOffsetX);
      this.penOffsetY = normalizePenOffset(prefs.penOffsetY);
      this.polygonCount = polygonSides(prefs.polygonCount ?? 5);
      this.controller.PolygonVertexCount = this.polygonCount;
    } catch (e) {
      void e;
    }
  }

  private persistUiPrefs(): void {
    if (this.storage === null) {
      return;
    }
    const prefs: UiPrefs = {
      reduceMotion: this.reduceMotion,
      glassEnabled: this.glassEnabled,
      glassIntensity: this.glassIntensity,
      inkCastEnabled: this.inkCastEnabled,
      inkCastConsentVersion: 1,
      inkCastHost: this.inkCastHost,
      inkCastPort: this.inkCastPort,
      transparentAnnotate: this.transparentAnnotate,
      inkSmoothEnabled: this.inkSmoothEnabled,
      penOffsetX: this.penOffsetX,
      penOffsetY: this.penOffsetY,
      polygonCount: this.polygonCount
    };
    this.storage.writeTextAtomic('UiPrefs.json', JSON.stringify(prefs));
  }

  // 透明批注模式：窗口与画布透明，配合系统悬浮窗覆盖在教材/PPT 上批注。
  private applyWindowTransparency(): void {
    if (is2in1()) return;
    try {
      window.getLastWindow(getContext(this) as common.UIAbilityContext).then((win: window.Window) => {
        win.setWindowBackgroundColor(this.transparentAnnotate ? '#00000000' : '#FFFFFFFF');
      }).catch((err: BusinessError) => {
        void err;
      });
    } catch (error) {
      void error;
    }
  }

  // ---- InkCast 局域网同步：仅推送用户同意同步的笔画与清屏 ----
  private syncInkCast(): void {
    if (!this.inkCastEnabled || !this.mobilePluginReady(PLUGIN_INKCAST)) {
      this.inkCast?.close();
      this.inkCast = null;
      return;
    }
    if (this.inkCast === null) this.inkCast = new InkCastClient();
    this.inkCast.connect(this.inkCastHost, this.inkCastPort);
  }

  private castLastStroke(): void {
    if (!this.inkCastEnabled || this.inkCast === null) {
      return;
    }
    const strokes = this.controller.Document.Strokes;
    if (strokes.length === 0) {
      return;
    }
    const stroke = strokes[strokes.length - 1];
    const points: number[][] = [];
    for (let i = 0; i < stroke.Count; i++) {
      const p = stroke.Points[i];
      points.push([p.X, p.Y, p.Pressure, p.Width, p.TimeMs]);
    }
    this.inkCast.sendStroke(
      's-' + Date.now() + '-' + Math.floor(Math.random() * 1000),
      stroke.Attributes.Color.packedArgb(),
      stroke.Attributes.BaseWidth,
      stroke.Attributes.IsHighlighter,
      stroke.Attributes.HighlighterAlpha,
      stroke.Attributes.TaperKind,
      stroke.IsRecognizedShape,
      points);
  }

  private castClear(): void {
    if (this.inkCastEnabled && this.inkCast !== null) {
      this.inkCast.sendClear();
    }
  }

  private isMotionReduced(): boolean {
    return this.reduceMotion || this.systemReduceMotion;
  }

  private refreshSystemMotionPreference(): void {
    try { this.systemReduceMotion = systemMotionReduced(getContext(this) as common.UIAbilityContext); }
    catch { this.systemReduceMotion = false; }
  }

  private toolAvailable(id: string): boolean {
    if (this.blockedPluginTools?.includes(id)) return false;
    if (id === 'eraserLasso') return this.boardEraserContext();
    if (id === 'exportBoardPdf' || id === 'exportBoardPng' || id === 'insertPdf') return this.boardOpen && !this.boardFileBusy;
    if (this.mode !== 'courseware' || this.coursewareKind !== 'pdf') return true;
    if (isInkEditingCommand(id)) return this.pdfCanAnnotate;
    if (id === 'shareCanvas' || id === 'screenshot') return this.pdfCanCopy;
    return true;
  }

  private unavailableMobilePlugins(): string[] {
    const unavailable: string[] = [];
    if (!this.easyTierVpnAvailable) unavailable.push(PLUGIN_EASYTIER);
    if (!this.labAssetsAvailable) unavailable.push(PLUGIN_PHYSICS);
    return unavailable;
  }

  private async refreshEasyTierNetworks(): Promise<void> {
    if (this.easyTierVpnChecking) return;
    this.easyTierVpnChecking = true;
    try { this.easyTierVpnAvailable = (await easyTierNetworks()).length > 0; }
    finally { this.easyTierVpnChecking = false; }
  }

  private easyTierPairAllowed(): boolean {
    return !this.disabledMobilePlugins.includes(PLUGIN_EASYTIER) && this.mobilePluginReady(PLUGIN_INKCAST);
  }

  private mobilePluginLabel(plugin: MobilePlugin): string {
    const name = t(plugin.nameKey);
    return plugin.id === PLUGIN_INKCAST && !name.includes('InkCast') ? name + ' · InkCast' : name;
  }

  private mobilePluginReady(id: string): boolean {
    return MobilePlugins.ready(id, this.disabledMobilePlugins, this.unavailableMobilePlugins());
  }

  private refreshMobilePluginTools(): void {
    this.advancedTransforms = MobilePlugins.available(PLUGIN_SHAPE_EXPANSION, 'selection.transforms.v1',
      this.disabledMobilePlugins, this.unavailableMobilePlugins());
    this.controller.AdvancedSelectionEnabled = this.advancedTransforms;
    this.blockedPluginTools = ['visualizer', 'boardCloud', 'watchCloudPresentation', 'publishCloudScreen',
      'geometryConstruction', 'inkCast', 'physicsLab'].filter((id: string) => {
      if (id === 'watchCloudPresentation') return !this.cloudWatchAvailable();
      if (id === 'publishCloudScreen') return !this.cloudScreenAvailable();
      return !this.mobilePluginReady(mobilePluginForCommand(id));
    });
    this.physicsLabAvailable = !this.blockedPluginTools.includes('physicsLab');
    if (this.cloudWatchOpen && !this.cloudWatchAvailable()) {
      this.cloudViewerNavigation.suspend();
      this.cloudWatchOpen = false;
    }
    if (this.cloudScreenOpen && !this.cloudScreenAvailable()) this.stopCloudScreen();
    if ((this.physicsPairing && !this.labShareAvailable('lab')) ||
      ((this.physicsCloudOpen || this.physicsCloud !== null) && !this.labShareAvailable('cloud'))) {
      this.stopLabPairing(true);
    }
  }

  private labShareAvailable(target: string): boolean {
    if (target !== 'cloud' && target !== 'lab') return false;
    const provider = target === 'cloud' ? PLUGIN_CLOUD : PLUGIN_INKCAST;
    const capability = target === 'cloud' ? 'presentation.cloud.v1' : 'inkcast.transport.v1';
    return MobilePlugins.canUse(PLUGIN_PHYSICS, provider, capability, this.disabledMobilePlugins, this.unavailableMobilePlugins());
  }

  private cloudWatchAvailable(): boolean {
    return MobilePlugins.canUse(PLUGIN_INKCAST, PLUGIN_CLOUD, 'presentation.cloud.v1',
      this.disabledMobilePlugins, this.unavailableMobilePlugins());
  }

  private cloudScreenAvailable(): boolean {
    return this.cloudWatchAvailable() && canIUse('SystemCapability.Multimedia.Media.AVScreenCapture');
  }

  private stopCloudScreen(): void {
    if (!this.cloudScreenOpen) return;
    this.cloudScreenNavigation.suspend();
    this.cloudScreenOpen = false;
    this.cloudScreenModal = false;
  }

  private stopCloudPublications(): void {
    this.stopCloudScreen();
    if (this.physicsCloudOpen || this.physicsCloud !== null) this.stopLabPairing(true);
  }

  private canChangeMobilePlugin(plugin: MobilePlugin): boolean {
    if (!this.disabledMobilePlugins.includes(plugin.id)) return true;
    return !this.unavailableMobilePlugins().includes(plugin.id) &&
      !MobilePlugins.inspect(plugin.id, this.disabledMobilePlugins, this.unavailableMobilePlugins())
        .some((dependency: MobileDependency) => !dependency.optional && dependency.state !== 'Ready');
  }

  private setMobilePlugin(plugin: MobilePlugin, enabled: boolean): void {
    if (enabled && !this.canChangeMobilePlugin(plugin)) return;
    const disabled = this.disabledMobilePlugins.filter((id: string) => id !== plugin.id);
    if (!enabled) disabled.push(plugin.id);
    const catalog = MobilePlugins.all().map((entry: MobilePlugin) => entry.id);
    if (!this.storage?.writeTextAtomic('MobilePlugins.json', writeDisabledMobilePlugins(disabled, catalog))) {
      promptAction.showToast({ message: t('settings.extensions.pluginStateFailed', t(plugin.nameKey)), duration: 2200 });
      return;
    }
    const revoked = revokedMobilePlugins(catalog, this.disabledMobilePlugins, disabled, this.unavailableMobilePlugins(),
      (id: string, stopped: string[], missing: string[]) => MobilePlugins.ready(id, stopped, missing));
    this.disabledMobilePlugins = disabled;
    this.refreshMobilePluginTools();
    if (revoked.includes(PLUGIN_PHYSICS) && this.physicsLabOpen) this.closePhysicsLab();
    if (revoked.includes(PLUGIN_INKCAST)) {
      this.inkCastPanelOpen = false;
      this.inkCastForeground.stop();
    }
    if (plugin.id === PLUGIN_INKCAST) this.syncInkCast();
    if (revoked.includes(PLUGIN_CLOUD)) this.closeBoardCloud();
    if (revoked.includes(PLUGIN_GEOMETRY)) this.constructionOpen = false;
    if (revoked.includes(PLUGIN_VISUALIZER)) {
      if (this.scanCameraFirst) this.scanOpen = false;
      if (this.visualizerInstallerOpen) this.closeVisualizerInstaller();
    }
  }

  private nativeMobilePlugins(): MobilePlugin[] {
    const source = this.installedVisualizer?.source;
    return MobilePlugins.all().filter((plugin: MobilePlugin): boolean =>
      plugin.id !== PLUGIN_VISUALIZER || (source !== undefined && source !== VisualizerPackageSource.Local));
  }

  private async loadVisualizerPackage(storage: StorageService): Promise<void> {
    const installed = await this.visualizerStore.load(storage);
    if (this.storage !== storage) return;
    this.installedVisualizer = installed;
    this.visualizerPackageLoading = false;
  }

  private cancelVisualizerInstall(): void {
    this.visualizerInstallGeneration++;
    this.visualizerDownloading = false;
    this.visualizerInstalling = false;
    this.visualizerStore.cancelDownload();
  }

  private async installVisualizerPackage(source: VisualizerPackageSource): Promise<void> {
    const storage = this.storage;
    if (storage === null || this.visualizerInstalling || this.visualizerPackageLoading) return;
    const generation = ++this.visualizerInstallGeneration;
    const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
    this.visualizerInstalling = true;
    this.visualizerDownloading = source === VisualizerPackageSource.Repository;
    this.visualizerPackageStatus = '';
    try {
      const result = await this.visualizerStore.install(context, source);
      if (generation !== this.visualizerInstallGeneration || result.cancelled) return;
      const installed = result.installed;
      if (installed === null) {
        this.visualizerPackageStatus = t(source === VisualizerPackageSource.Repository ?
          'app.extensions.mobileDownloadFailed' : 'app.extensions.mobileInvalidPackage');
      } else if (this.visualizerStore.save(storage, installed)) {
        if (this.scanCameraFirst) this.scanOpen = false;
        this.installedVisualizer = installed;
        this.visualizerPackageStatus = t('app.extensions.mobilePackageInstalled', installed.manifest.version);
      } else {
        this.visualizerPackageStatus = t('settings.extensions.saveFailed', t('modules.other.visualizer.module.name'));
      }
    } finally {
      if (generation === this.visualizerInstallGeneration) {
        this.visualizerInstalling = false;
        this.visualizerDownloading = false;
      }
    }
  }

  private removeVisualizerPackage(): void {
    const storage = this.storage;
    if (storage === null || this.visualizerInstalling) return;
    if (!this.visualizerStore.remove(storage)) {
      this.visualizerPackageStatus = t('settings.extensions.saveFailed', t('modules.other.visualizer.module.name'));
      return;
    }
    if (this.scanCameraFirst) this.scanOpen = false;
    this.installedVisualizer = null;
    this.visualizerPackageStatus = '';
  }

  private checkVisualizerPackageUpdate(): void {
    const installed = this.installedVisualizer;
    this.visualizerPackageStatus = installed === null ? t('settings.extensions.notInstalled') + t('settings.extensions.repoVersion', VisualizerRelease.version) :
      visualizerPackageIsNewer(VisualizerRelease.version, installed.manifest.version) ?
        t('settings.extensions.update') + t('settings.extensions.repoVersion', VisualizerRelease.version) : t('settings.extensions.upToDate');
  }

  private prepareVisualizer(): boolean {
    if (!this.mobilePluginReady(PLUGIN_VISUALIZER)) return false;
    this.getUIContext().getFocusController().clearFocus();
    if (this.installedVisualizer !== null) return true;
    this.visualizerPackageStatus = '';
    this.visualizerInstallerOpen = true;
    return false;
  }

  private closeVisualizerInstaller(): void {
    this.cancelVisualizerInstall();
    this.visualizerInstallerOpen = false;
    this.visualizerPackageStatus = '';
  }

  private canGoBackInCourseware(): boolean {
    return !this.coursewareBusy && this.coursewareIndex > 0;
  }

  private canAdvanceCourseware(): boolean {
    return !this.coursewareBusy && (this.coursewareIndex + 1 < this.coursewareCount ||
      (this.isPresentation() && this.pptStage < this.pptStages));
  }

  @Builder
  private CoursewareCommand(label: () => string, symbol: string, glyph: number, enabled: () => boolean, selected: () => boolean,
    action: () => void) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        if (symbol !== '' || glyph !== 0) {
          IconGlyph({ symbol: symbol, fallback: '', size: 18,
            color: selected() ? themeTokens(this.dark || this.presentationFullscreen).accent :
              themeTokens(this.dark || this.presentationFullscreen).textPrimary,
            enabled: this.symbolIcons, fluentCodepoint: glyph, regular: this.settings.appearance.isIconRegularStyle,
            useIconFont: this.iconFontReady })
        }
        Text(label()).fontSize(14).maxLines(1)
          .fontColor(selected() ? themeTokens(this.dark || this.presentationFullscreen).accent :
            themeTokens(this.dark || this.presentationFullscreen).textPrimary)
      }
    }.height(themeTokens(this.dark).touchTarget).padding({ left: 10, right: 10 })
      .borderRadius(themeTokens(this.dark).controlCorner)
      .backgroundColor(selected() ? themeTokens(this.dark || this.presentationFullscreen).accentSoft : Color.Transparent)
      .opacity(enabled() ? 1 : 0.42).enabled(enabled()).accessibilityText(label())
      .hoverEffect(HoverEffect.Highlight).onClick(action)
  }

  @Builder
  private DocumentIcon(label: () => string, glyph: number, enabled: () => boolean, action: () => void) {
    Button({ type: ButtonType.Normal }) {
      ToolbarGlyph({ codepoint: glyph, iconSize: 20,
        color: themeTokens(this.dark || this.presentationFullscreen).textPrimary,
        regular: this.settings.appearance.isIconRegularStyle,
        useIconFont: this.iconFontReady })
    }.padding(0).width(44).height(44).borderRadius(6).backgroundColor(Color.Transparent)
      .enabled(enabled()).opacity(enabled() ? 1 : 0.36).accessibilityText(label()).bindTips(label())
      .hoverEffect(HoverEffect.Highlight).onClick(action)
  }

  @Builder
  private PresentationTool(id: string, label: string, glyph: number) {
    Button({ type: ButtonType.Normal }) {
      if (id === 'select' && this.selectedId === 'select' && this.lassoSelection) {
        SelectionRegionIcon({ color: themeTokens(true).accent })
      } else {
        ToolbarGlyph({ codepoint: glyph, iconSize: 21,
          regular: this.settings.appearance.isIconRegularStyle, useIconFont: this.iconFontReady,
          color: (id === 'eraser' ? this.selectedId.startsWith('eraser') : id === this.selectedId) ?
            themeTokens(true).accent : themeTokens(true).textPrimary })
      }
    }.width(44).height(44).padding(0).borderRadius(7)
      .backgroundColor((id === 'eraser' ? this.selectedId.startsWith('eraser') : id === this.selectedId) ?
        themeTokens(true).accentSoft : Color.Transparent)
      .enabled(!this.coursewareBusy)
      .accessibilityText(selectionToolLabel(id === 'select' && this.selectedId === 'select', this.lassoSelection, label))
      .bindTips(selectionToolLabel(id === 'select' && this.selectedId === 'select', this.lassoSelection, label))
      .hoverEffect(HoverEffect.Highlight)
      .onClick(() => this.handleMobileCommand(id))
  }

  @Builder
  private DocumentCount() {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 5 }) {
        Text((this.coursewareIndex + 1) + ' / ' + this.coursewareCount)
          .fontSize(14).fontWeight(FontWeight.Medium).maxLines(1).minFontSize(11).maxFontSize(14)
          .fontColor(themeTokens(this.dark || this.presentationFullscreen).textPrimary)
        ToolbarGlyph({ codepoint: WindowsGlyph.ChevronDown, iconSize: 13,
          color: themeTokens(this.dark || this.presentationFullscreen).textSecondary,
          regular: this.settings.appearance.isIconRegularStyle, useIconFont: this.iconFontReady })
      }
    }.height(44).width(this.coursewareCount > 999 ? 120 : 88).padding(0).borderRadius(6)
      .backgroundColor(Color.Transparent).enabled(!this.coursewareBusy && !this.pdfExportBusy)
      .bindTips(t('board.toolbar.pageOverview'))
      .accessibilityText(t('app.courseware.page') + ' ' + (this.coursewareIndex + 1) + ' / ' + this.coursewareCount)
      .onClick(() => this.handleMobileCommand('pages'))
  }

  @Builder
  private DocumentHeading() {
    Row({ space: 2 }) {
      Row({ space: 9 }) {
        this.DocumentIcon(() => t('dialogs.common.back'), WindowsGlyph.Back,
          () => !this.coursewareBusy && !this.pdfExportBusy, () => { this.onBackPress(); })
        IconGlyph({ symbol: 'doc_text', fallback: '', size: 21, color: this.coursewareKind === 'pdf' ?
          (this.dark ? '#FFFFAA99' : '#FFBE2B24') : this.isPresentation() ?
          (this.dark ? '#FFFFB597' : '#FFC34420') : themeTokens(this.dark).accent,
          enabled: this.symbolIcons, fluentCodepoint: this.coursewareKind === 'pdf' ? WindowsGlyph.Pdf :
            this.isPresentation() ? WindowsGlyph.SlideList : WindowsGlyph.Document,
          regular: this.settings.appearance.isIconRegularStyle, useIconFont: this.iconFontReady })
        Text(this.coursewareName).fontSize(15).fontWeight(FontWeight.Medium).maxLines(1)
          .textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(themeTokens(this.dark).textPrimary)
          .layoutWeight(1).bindTips(this.coursewareName)
        if (this.coursewareKind === 'pdf' && !this.pdfCanAnnotate) {
          Text(t('modules.pdf.status.readOnly')).fontSize(12).fontColor(themeTokens(this.dark).textSecondary)
            .backgroundColor(themeTokens(this.dark).surface).borderRadius(4).padding(4)
            .constraintSize({ maxWidth: 100 }).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
        }
        if (this.coursewareBusy || this.pdfExportBusy) {
          LoadingProgress().width(20).height(20).color(themeTokens(this.dark).accent)
        }
      }.layoutWeight(1).padding({ right: 6 })
      Row() {
        this.DocumentIcon(() => t('app.courseware.previousPage'), WindowsGlyph.PageLeft,
          () => this.canGoBackInCourseware() && !this.pdfExportBusy, () => { void this.showCoursewarePage(this.coursewareIndex - 1); })
        this.DocumentCount()
        this.DocumentIcon(() => this.pptStage < this.pptStages ? t('app.courseware.nextAnimation') : t('app.courseware.nextPage'),
          WindowsGlyph.PageRight, () => this.canAdvanceCourseware() && !this.pdfExportBusy, () => { void this.advancePresentation(); })
      }.height(44).borderRadius(8).backgroundColor(themeTokens(this.dark).surface)
        .border({ radius: 8, width: 0.5, color: themeTokens(this.dark).stroke })
      Row() {
        if (this.windowWidth >= 710) {
          this.DocumentIcon(() => t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut,
            () => !this.coursewareBusy && (this.pdfReadingMode > 0 ? this.pdfZoom > 0.07 : this.coursewareZoom > 0.5),
            () => this.zoomCourseware(0.8))
          Button({ type: ButtonType.Normal }) {
            Text(Math.round((this.pdfReadingMode > 0 ? this.pdfZoom : this.coursewareZoom) * 100) + '%')
              .fontSize(13).maxLines(1).fontColor(themeTokens(this.dark).textPrimary)
          }.width(54).height(44).padding(0).borderRadius(6).backgroundColor(Color.Transparent)
            .accessibilityText(t('app.courseware.fitPage')).bindTips(t('app.courseware.fitPage'))
            .enabled(!this.coursewareBusy).onClick(() => this.fitCourseware())
          this.DocumentIcon(() => t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn,
            () => !this.coursewareBusy && (this.pdfReadingMode > 0 ? this.pdfZoom < 2.5 : this.coursewareZoom < 3),
            () => this.zoomCourseware(1.25))
          Divider().vertical(true).height(20).color(themeTokens(this.dark).stroke).margin({ left: 5, right: 5 })
        }
        if (this.windowWidth >= 1220 && !this.pdfSearchOpen && (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate)) {
          this.CoursewareCommand(() => t(this.writingLayout() ? 'settings.appearance.toolbar.floating' :
            'settings.appearance.toolbar.topWriting'), '', this.writingLayout() ? WindowsGlyph.FoldWpf : WindowsGlyph.PenWpf,
            () => !this.coursewareBusy && !this.pdfExportBusy, () => false, () => this.switchWritingBar(!this.writingLayout()))
        } else if (this.windowWidth >= 810 && !this.pdfSearchOpen && (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate)) {
          this.DocumentIcon(() => t(this.writingLayout() ? 'settings.appearance.toolbar.floating' :
            'settings.appearance.toolbar.topWriting'), this.writingLayout() ? WindowsGlyph.FoldWpf : WindowsGlyph.PenWpf,
            () => !this.coursewareBusy && !this.pdfExportBusy, () => this.switchWritingBar(!this.writingLayout()))
        }
        if (this.windowWidth >= 980) {
          this.CoursewareCommand(() => t('app.courseware.assistant'), 'person_2', WindowsGlyph.Agent,
            () => !this.coursewareBusy, () => false, () => this.explainCoursewarePage())
        } else {
          this.DocumentIcon(() => t('app.courseware.assistant'), WindowsGlyph.Agent,
            () => !this.coursewareBusy, () => this.explainCoursewarePage())
        }
      }.layoutWeight(1).justifyContent(FlexAlign.End)
    }.height(50).padding({ left: 10, right: 8 }).width('100%')
      .backgroundColor(themeTokens(this.dark).surfaceAlt)
      .border({ width: { bottom: 0.5 }, color: themeTokens(this.dark).stroke })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  @Builder
  private DocumentSeparator() {
    Divider().vertical(true).height(22).color(themeTokens(this.dark || this.presentationFullscreen).stroke)
      .margin({ left: 6, right: 6 })
  }

  @Builder
  private PageOutline(mode: number, w: number, h: number) {
    Row().width(w).height(h).border({ radius: 1.4, width: 1.4, color: this.pdfReadingMode === mode ?
      themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary })
  }

  @Builder
  private ReadingChoice(mode: number, label: string) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 6 }) {
        Stack() {
          if (mode === 0) {
            this.PageOutline(mode, 13, 17)
          } else if (mode === 1) {
            Column({ space: 2 }) {
              this.PageOutline(mode, 13, 8)
              this.PageOutline(mode, 13, 8)
            }
          } else {
            Row({ space: 2 }) {
              this.PageOutline(mode, 9, 15)
              this.PageOutline(mode, 9, 15)
            }
          }
        }.width(21).height(21)
        Text(label).fontSize(14).maxLines(1).maxFontScale(1.2)
          .fontWeight(this.pdfReadingMode === mode ? FontWeight.Medium : FontWeight.Regular)
          .fontColor(this.pdfReadingMode === mode ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
      }.padding({ left: 11, right: 11 }).height(36).borderRadius(6)
        .backgroundColor(this.pdfReadingMode === mode ? themeTokens(this.dark).accentSoft : Color.Transparent)
    }.height(44).padding(0).borderRadius(6).backgroundColor(Color.Transparent)
      .enabled(!this.coursewareBusy && !this.pdfExportBusy).accessibilityText(label)
      .accessibilitySelected(this.pdfReadingMode === mode).hoverEffect(HoverEffect.Highlight)
      .onClick(() => { if (this.pdfReadingMode !== mode) void this.setPdfReadingMode(mode); })
  }

  @Builder
  private DocumentActions() {
    Row({ space: 4 }) {
      Scroll() {
        Row({ space: 2 }) {
          this.CoursewareCommand(() => this.coursewareKind === 'pdf' && this.pdfCanOrganize ?
            t('modules.pdf.organizer.title') : t('app.courseware.page'), 'stack', WindowsGlyph.SlideList,
            () => !this.coursewareBusy && !this.pdfExportBusy, () => this.pdfOrganizerOpen || this.officeSlidesOpen,
            () => this.handleMobileCommand('pages'))
          if (this.coursewareKind === 'pdf') {
            this.CoursewareCommand(() => t('modules.pdf.sidebar.tabSearch'), 'magnifyingglass', WindowsGlyph.Search,
              () => !this.coursewareBusy, () => false, () => this.openPdfSearch())
            this.DocumentSeparator()
            this.ReadingChoice(0, t('app.courseware.pdfMode.single'))
            this.ReadingChoice(1, t('app.courseware.pdfMode.singleContinuous'))
            this.ReadingChoice(2, t('app.courseware.pdfMode.spreadContinuous'))
            if (this.pdfReadingMode === 2) {
              this.CoursewareCommand(() => this.pdfSingleCover ? t('app.courseware.singleCover') : t('app.courseware.spreadCover'),
                '', 0, () => !this.coursewareBusy, () => this.pdfSingleCover, () => this.handleMobileCommand('cover'))
              this.CoursewareCommand(() => this.pdfWideGutter ? t('app.courseware.wideGutter') : t('app.courseware.narrowGutter'),
                '', 0, () => !this.coursewareBusy, () => this.pdfWideGutter, () => this.handleMobileCommand('gutter'))
            }
          } else {
            this.CoursewareCommand(() => this.isWord() ? t('app.courseware.textPreview') : t('app.courseware.text'),
              'doc_text', WindowsGlyph.Document, () => !this.coursewareBusy, () => this.officeTextOpen,
              () => { void this.openOfficeText(); })
            this.DocumentSeparator()
            this.CoursewareCommand(() => this.isWord() ? t('app.courseware.fullScreenReading') : t('app.courseware.present'),
              this.isWord() ? '' : 'play_circle', this.isWord() ? WindowsGlyph.FitPage : 0,
              () => !this.coursewareBusy, () => false, () => { void this.togglePresentationFullscreen(); })
          }
          if (this.windowWidth < 710) {
            this.DocumentIcon(() => t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut,
              () => !this.coursewareBusy, () => this.zoomCourseware(0.8))
            this.DocumentIcon(() => t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn,
              () => !this.coursewareBusy, () => this.zoomCourseware(1.25))
          }
          this.DocumentIcon(() => t('app.courseware.fitPage'), WindowsGlyph.FitPage,
            () => !this.coursewareBusy, () => this.fitCourseware())
          if (this.coursewareKind !== 'pdf') {
            this.DocumentSeparator()
            if (this.isWord()) {
              this.CoursewareCommand(() => t('app.courseware.editBody'), 'pencil_tip', WindowsGlyph.PenWpf, () => !this.coursewareBusy,
                () => this.wordEditorOpen, () => { void this.loadWordRows(0); })
              this.CoursewareCommand(() => t('app.courseware.saveAsDocx'), 'save', WindowsGlyph.SaveStrokes,
                () => !this.coursewareBusy, () => false, () => { void this.saveWordCopy(); })
              this.CoursewareCommand(() => t('app.courseware.systemPreview'), 'eye', 0, () => !this.coursewareBusy,
                () => false, () => { void this.openWordOriginal(); })
            } else {
              if (this.officeNotes.length > 0) {
                this.CoursewareCommand(() => t('app.courseware.notes'), 'note', 0, () => !this.coursewareBusy,
                  () => this.officeNotesOpen, () => { this.officeNotesOpen = true; })
              }
              if (this.pptStages > 0) {
                this.CoursewareCommand(() => t('app.courseware.animation', this.pptStage + '/' + this.pptStages), 'play', 0,
                  () => this.pptStage < this.pptStages && !this.coursewareBusy, () => false, () => { void this.advancePresentation(); })
              }
              if (this.pptMedia.length > 0) {
                this.CoursewareCommand(() => t('app.courseware.embeddedMedia'), 'video', WindowsGlyph.Video, () => !this.coursewareBusy,
                  () => this.pptMediaListOpen, () => { this.pptMediaListOpen = true; })
              }
              if (is2in1()) {
                this.CoursewareCommand(() => t('app.courseware.syncExternal'), 'arrow_sync', 0, () => !this.coursewareBusy,
                  () => false, () => { void this.prepareExternalPresentation(); })
              }
            }
          }
          if (this.windowWidth < 960) {
            this.DocumentOutputs()
          }
        }.padding({ left: 8, right: 8 })
      }.scrollable(ScrollDirection.Horizontal).height(50).layoutWeight(1).align(Alignment.Start)
        .scrollBar(BarState.Off)
      if (this.windowWidth >= 960) {
        this.DocumentOutputs()
      }
    }.height(50).width('100%').padding({ right: 10 })
      .backgroundColor(themeTokens(this.dark).surface).border({ width: { bottom: 0.5 }, color: themeTokens(this.dark).stroke })
      .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  @Builder
  private DocumentOutputs() {
    if (this.coursewareKind !== 'pdf' || this.pdfCanCopy || this.pdfCanAnnotate) {
      this.DocumentSeparator()
    }
    if (this.coursewareKind !== 'pdf' || this.pdfCanCopy) {
      this.CoursewareCommand(() => t('modules.pdf.toolbar.importToBoard'), 'import', WindowsGlyph.BoardWpf,
        () => !this.coursewareBusy && !this.pdfExportBusy, () => this.pdfOrganizerOpen, () => this.openPageOrganizer(true))
    }
    if (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate) {
      Button({ type: ButtonType.Normal }) {
        Row({ space: 7 }) {
          IconGlyph({ symbol: 'save', fallback: '', size: 18, enabled: this.symbolIcons, fluentCodepoint: WindowsGlyph.SaveStrokes,
            color: this.dark || this.presentationFullscreen ? Color.Black : Color.White,
            regular: this.settings.appearance.isIconRegularStyle, useIconFont: this.iconFontReady })
          Text(t('app.menu.saveAnnotatedPdf')).fontSize(14).maxFontScale(1.15).maxLines(1)
            .fontColor(this.dark || this.presentationFullscreen ? Color.Black : Color.White)
        }.padding({ left: 13, right: 13 }).height(36).borderRadius(7)
          .backgroundColor(themeTokens(this.dark || this.presentationFullscreen).accent)
      }.height(44).padding(0).borderRadius(7).backgroundColor(Color.Transparent)
        .accessibilityText(t('app.menu.saveAnnotatedPdf')).enabled(!this.coursewareBusy && !this.pdfExportBusy)
        .onClick(() => { void this.saveAnnotatedCoursewarePdf(); })
    }
  }

  private writingLayout(): boolean {
    return this.settings.appearance.useTabletWritingBar === true &&
      supportsWritingBar(this.windowWidth, this.windowHeight) && !this.presentationFullscreen && !this.desktopToolbarOpen &&
      (this.boardOpen || (this.mode === 'courseware' && !this.pdfSearchOpen &&
        (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate)));
  }

  private writingTop(): number {
    return writingHeader(this.boardOpen, this.writingFocus, this.writingActions);
  }

  private reflowWriting(previous: DocumentViewport): void {
    if (this.mode === 'courseware') {
      this.stopDocumentScroll();
      const layout = this.pdfReading;
      if (layout !== null) {
        const next = this.documentViewport();
        const oldZoom = this.pdfZoom;
        const fit = Math.min(1, Math.max(0.05, (previous.width - 12) / layout.width));
        if (Math.abs(fit - oldZoom) < 0.001) {
          this.pdfZoom = Math.min(1, Math.max(0.05, (next.width - 12) / layout.width));
        }
        // Keep the text at the top of the viewport anchored while changing the chrome.
        this.pdfView.M32 = next.top + (this.pdfView.M32 - previous.top) * this.pdfZoom / oldZoom;
        this.pdfView.M31 = next.centerX + (this.pdfView.M31 - previous.centerX) * this.pdfZoom / oldZoom;
      }
      this.updateCoursewareTransform();
    }
    this.refreshScene();
  }

  private switchWritingBar(top: boolean): void {
    const previous = this.documentViewport();
    this.writingPages = false;
    this.writingActions = false;
    this.writingFocus = false;
    this.collapsed = false;
    this.shapeOpen = false;
    this.paletteOpen = false;
    this.settings.appearance.useTabletWritingBar = top;
    this.touchSettings();
    this.reflowWriting(previous);
  }

  private writingCommand(id: string): void {
    if (id !== 'rail' && id !== 'focus' && id !== 'viewTools') {
      this.handleMobileCommand(id);
      return;
    }
    const previous = this.documentViewport();
    if (id === 'focus') {
      this.writingFocus = !this.writingFocus;
    } else if (id === 'rail') {
      this.writingPages = this.writingFocus || !this.writingPages;
      this.writingFocus = false;
      if (this.writingPages && this.boardOpen) this.rememberBoardPage();
    } else {
      this.writingActions = this.writingFocus || !this.writingActions;
      this.writingFocus = false;
    }
    if (!this.palettePinned) this.paletteOpen = false;
    this.shapeOpen = false;
    this.reflowWriting(previous);
  }

  private setWritingSize(value: number): void {
    if (this.selectedId === 'highlighter') {
      this.settings.canvas.highlighterWidth = value / 2;
    } else {
      if (this.selectedId !== 'pen' && this.selectedId !== 'shapes') this.handleAction('pen');
      if (this.currentInkBrush() === InkBrush.InkWash) this.settings.canvas.InkWashWidth = value;
      else this.widthMenu = value;
    }
    this.applyPenWidths();
    this.touchSettings();
  }

  @Builder
  private WritingWorkspace() {
    TabletWritingBar({
      dark: this.dark, useIconFont: this.iconFontReady, widthVp: this.windowWidth,
      lassoSelection: this.lassoSelection,
      board: this.boardOpen, paperDark: this.boardOpen &&
        (this.boardBackground === BoardBackground.Black || this.boardBackground === BoardBackground.Green),
      selected: this.shapeOpen ? 'shapes' : this.selectedId, currentColor: this.currentPacked,
      showLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
      lightPalette: this.paletteLight ?? !this.dark, wash: this.currentInkBrush() === InkBrush.InkWash,
      penSize: this.selectedId === 'highlighter' ? (this.settings.canvas.highlighterWidth ?? this.widthMenu / 2) * 2 :
        this.currentInkBrush() === InkBrush.InkWash ? this.settings.canvas.InkWashWidth : this.widthMenu,
      busy: this.coursewareBusy || this.pdfExportBusy || this.boardFileBusy || this.shareBusy,
      canUndo: this.canUndo, canRedo: this.canRedo, focus: this.writingFocus, pages: this.writingPages,
      viewTools: this.writingActions,
      canClear: this.canClear, fingerPan: this.settings.gesture.singleFingerPan === true,
      shapeKind: this.selectedShape, shapeSticky: this.shapeSticky, polygonCount: this.polygonCount,
      onOptions: (id: string) => this.toolOptions(id),
      onCommand: (id: string) => this.writingCommand(id),
      onColor: (packed: number) => this.chooseBoardColor(packed),
      onSize: (value: number) => this.setWritingSize(value)
    }).position({ x: 0, y: this.writingTop() })
    if (this.writingPages && !this.writingFocus) {
      WritingPages({
        dark: this.dark, useIconFont: this.iconFontReady, board: this.boardOpen, landscapePages: this.isPresentation(),
        railWidth: writingRailWidth(this.windowWidth), count: this.boardOpen ? this.boardPageCount : this.coursewareCount,
        current: this.boardOpen ? this.boardIndex : this.coursewareIndex, revision: this.writingRevision,
        busy: this.coursewareBusy || this.pdfExportBusy || this.boardFileBusy,
        preview: (index: number, width: number, height: number) => this.previewBoardPage(index, width, height),
        load: (index: number) => this.loadPdfThumbnail(index),
        onSelect: (index: number) => {
          if (this.boardOpen) this.boardNavigate(index - this.boardIndex);
          else void this.showCoursewarePage(index);
        },
        onOverview: () => this.handleMobileCommand('pages'),
        onClose: () => this.writingCommand('rail')
      }).height(this.windowHeight - this.writingTop() - 58)
        .position({ x: this.windowWidth - writingRailWidth(this.windowWidth), y: this.writingTop() + 58 })
    }
  }

  private mobileWorkspace(): boolean {
    return mobileLayout(this.windowWidth, this.windowHeight, this.mode, this.coursewareKind === 'pdf').compact;
  }

  private boardArea(): DocumentViewport {
    if (this.settings.appearance.useTabletWritingBar && supportsWritingBar(this.windowWidth, this.windowHeight)) {
      return writingViewport(this.windowWidth, this.windowHeight, true, this.boardOpen && this.writingFocus,
        false, this.boardOpen && this.writingPages);
    }
    return boardViewport(this.windowWidth, this.windowHeight, this.collapsed,
      this.settings.appearance.enableViewboxBlackBoardScaleTransform / 100);
  }

  private fullLayout(): boolean {
    return isFullLayout(breakpointForWidth(this.windowWidth));
  }

  private rebuildAutoSave(): void {
    if (this.storage === null) {
      return;
    }
    this.autoSave = new AutoSaveService(this.storage, 'Auto Saved - Strokes',
      this.settings.automation.isAutoSaveStrokesAtClear,
      this.settings.automation.autoDelSavedFilesDaysThreshold);
    if (this.settings.automation.autoDelSavedFiles) {
      this.autoSave.prune();
    }
  }

  private applySettings(): void {
    desktopToolbar.inkSettings = this.settings;
    this.dark = this.resolveDark();
    // 图标风格（Fluent Filled/Regular）注入 controls 渲染层。
    setIconStyleRegular(this.settings.appearance.isIconRegularStyle);
    this.widthMenu = this.settings.canvas.inkWidth * 2;
    this.alpha = this.settings.canvas.inkAlpha;
    this.taperIndex = this.settings.canvas.inkStyle;
    this.controller.CurrentAttributes.BaseWidth = this.settings.canvas.inkWidth;
    this.controller.CurrentAttributes.HighlighterAlpha = this.settings.canvas.inkAlpha;
    this.applyInkColor();
    // inkStyle 使用 Windows 菜单顺序，水墨与普通笔各自保留宽度。
    this.controller.CurrentAttributes.TaperKind = toTaperKind(this.settings.canvas.inkStyle);
    // 笔/荧光笔独立宽度（highlighterWidth 缺省 = 跟随笔宽），切工具互换 BaseWidth。
    this.applyPenWidths();
    this.applyGestures();
    this.lassoSelection = this.settings.canvas.selectionMode === 1;
    this.selectFullyEnclosed = this.settings.canvas.requireFullRegionSelection !== false;
    this.controller.UseLassoSelection = this.lassoSelection;
    this.controller.RequireFullRegionSelection = this.selectFullyEnclosed;
    this.controller.GesturesTargetSelection = this.settings.gesture.isEnableTwoFingerRotationOnSelection;
    this.controller.TransformCenterOption = this.settings.gesture.matrixTransformCenterPoint;
    const advanced: AdvancedTouchInput = {
      isSpecialScreen: this.settings.advanced.isSpecialScreen,
      isQuadIR: this.settings.advanced.isQuadIR,
      touchMultiplier: this.settings.advanced.touchMultiplier,
      nibModeBoundsWidth: this.settings.advanced.nibModeBoundsWidth,
      fingerModeBoundsWidth: this.settings.advanced.fingerModeBoundsWidth,
      nibModeBoundsWidthThresholdValue: this.settings.advanced.nibModeBoundsWidthThresholdValue,
      fingerModeBoundsWidthThresholdValue: this.settings.advanced.fingerModeBoundsWidthThresholdValue,
      nibModeBoundsWidthEraserSize: this.settings.advanced.nibModeBoundsWidthEraserSize,
      fingerModeBoundsWidthEraserSize: this.settings.advanced.fingerModeBoundsWidthEraserSize
    };
    this.controller.Palm.Advanced = advanced;
    this.controller.Palm.NibMode = this.settings.startup.isEnableNibMode;
    this.controller.Palm.PenHasPriority = this.settings.gesture.PenHasPriority;
    this.controller.PalmErases = this.settings.gesture.PalmErases;
    this.controller.PalmMode = this.settings.gesture.PalmTouchMode ?? null;
    this.controller.UseCalibratedPalmInput = true;
    this.refreshPalmScreen();
    this.controller.ReconnectTouchEnabled = this.settings.gesture.ReconnectTouch === true;
    this.controller.SpeedEraserEnabled = this.settings.canvas.SpeedEraser === true;
    this.controller.RepairLiftHook = this.settings.canvas.RepairLiftHook === true;
    this.applyPenDynamics();
    this.applySmartScriptSettings();
    this.controller.CurrentAttributes.Nib = this.settings.canvas.penNib;
    // 画布/识别/日志/抽奖接线（C# AppServices.ApplySettings 对应项）。
    this.controller.EraserRadius = this.activeEraserDiameter() / 2;
    const shape = this.settings.canvas.shapeKind ?? -1;
    this.selectedShape = SHAPE_MENU_ROWS.some(row => row.some(item => item.Kind === shape)) ? shape : -1;
    this.applyRecognitionSettings();
    setLogEnabled(this.settings.advanced.isLogEnabled);
    this.lottery.PeopleCount = this.settings.randSettings.peopleCount;
    this.lotteryNoRepeat = this.settings.randSettings.isNotRepeatName;
    if (this.controller.Tool === InkTool.Eraser) {
      this.applyEraserType();
    }
  }

  private applySmartScriptSettings(): void {
    this.controller.CancelSmartScriptWork();
    const canvas = this.settings.canvas;
    const saved = canvas.smartScript ?? 0;
    const mode = Number.isInteger(saved) && saved >= 0 && saved <= 3 ? saved as SmartScriptMode : SmartScriptMode.Off;
    const savedStyle = canvas.smartScriptStyle ?? SmartScriptStyle.Natural;
    const style = Number.isInteger(savedStyle) && savedStyle >= SmartScriptStyle.Natural && savedStyle <= SmartScriptStyle.Rounded ?
      savedStyle as SmartScriptStyle : SmartScriptStyle.Natural;
    const options = smartScriptOptions(mode, canvas.smartScriptCharacterSpacing ?? 1, canvas.smartScriptLineSpacing ?? 1,
      canvas.smartScriptStraightenStrokes !== false, canvas.smartScriptAlignLines !== false, canvas.smartScriptOptimizeCjk !== false);
    this.controller.SmartScriptMode = mode;
    this.controller.SmartScriptStyle = style;
    this.controller.SmartScriptCharacterSpacing = options.characterSpacing;
    this.controller.SmartScriptLineSpacing = options.lineSpacing;
    this.controller.SmartScriptStraightenStrokes = options.straightenStrokes;
    this.controller.SmartScriptAlignLines = canvas.smartScriptAlignLines !== false;
    this.controller.SmartScriptOptimizeCjk = options.optimizeCjk;
  }

  private saveSmartScriptSettings(): void {
    this.handwritingPreview = null;
    this.applySmartScriptSettings();
    this.refreshSelectionSpacing();
    this.touchSettings();
  }

  private applyPenDynamics(): void {
    const canvas = this.settings.canvas;
    const path = canvas.strokePathMode ?? 0;
    const curve = canvas.pressureCurve ?? 0;
    this.controller.CurrentAttributes.PathMode = Number.isInteger(path) && path >= 0 && path <= 2 ? path as StrokePathMode : StrokePathMode.Simple;
    this.controller.CurrentAttributes.PressureCurve = Number.isInteger(curve) && curve >= 0 && curve <= 5 ? curve as PressureCurve : PressureCurve.Linear;
    this.controller.CurrentAttributes.PressureCalibration = new PressureCalibration(canvas.pressureMinimum ?? 0,
      canvas.pressureMaximum ?? 1, canvas.pressureSensitivity ?? 1);
  }

  private savePenDynamics(): void {
    this.applyPenDynamics();
    this.touchSettings();
  }

  private applyInkColor(): void {
    const brush = this.currentInkBrush();
    this.currentPacked = inkBrushColor(this.settings.canvas, brush, this.darkShapePaper());
    this.controller.CurrentAttributes.Color = InkColor.fromPackedArgb(this.currentPacked);
    this.controller.CurrentAttributes.IsHighlighter = brush === InkBrush.Highlighter;
  }

  private savedPenBrush(): InkBrush {
    return this.taperIndex === INK_WASH_PEN_STYLE ? InkBrush.InkWash : InkBrush.Pen;
  }

  private currentInkBrush(): InkBrush {
    if (this.controller.Tool === InkTool.Highlighter) return InkBrush.Highlighter;
    return this.controller.Tool === InkTool.Pen ? this.savedPenBrush() : InkBrush.Pen;
  }

  private changeBrushColor(packed: number, brush: InkBrush): void {
    const color = packed >>> 0;
    if (brush === InkBrush.Highlighter) this.settings.canvas.highlighterColor = color;
    else if (brush === InkBrush.InkWash) this.settings.canvas.inkWashColor = color;
    else this.settings.canvas.penColor = color;
    this.applyInkColor();
    this.touchSettings();
  }

  private changeRegularInkStyle(style: number): void {
    if (!isRegularInkStyle(style)) return;
    this.settings.canvas.regularInkStyle = style;
    if (this.taperIndex !== INK_WASH_PEN_STYLE) {
      this.taperIndex = style;
      this.settings.canvas.inkStyle = style;
      this.controller.CurrentAttributes.TaperKind = toTaperKind(style);
    }
    this.touchSettings();
  }

  private activateInkBrush(brush: InkBrush, openPalette: boolean): void {
    const marker = brush === InkBrush.Highlighter;
    const id = marker ? 'highlighter' : brush === InkBrush.InkWash ? 'inkWash' : 'pen';
    if (!this.toolAvailable(id)) return;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return;
    const canvas = this.settings.canvas;
    const ordinary = regularInkStyle(canvas);
    const style = marker ? this.taperIndex : brush === InkBrush.InkWash ? INK_WASH_PEN_STYLE : ordinary;
    const changedStyle = this.taperIndex !== style;
    if (changedStyle) {
      canvas.regularInkStyle = ordinary;
      canvas.inkStyle = style;
      this.taperIndex = style;
      this.controller.CurrentAttributes.TaperKind = toTaperKind(style);
    }
    this.toolsOpen = false;
    this.shapeOpen = false;
    this.controller.Tool = marker ? InkTool.Highlighter : InkTool.Pen;
    this.selectedId = marker ? 'highlighter' : 'pen';
    this.paletteBrush = brush;
    this.paletteOpen = openPalette;
    this.applyInkColor();
    if (changedStyle) this.touchSettings();
  }

  private applyPenWidths(): void {
    const penWidth = this.widthMenu / 2;
    const highlighterWidth = this.settings.canvas.highlighterWidth;
    this.settings.canvas.InkWashWidth = Math.max(1, Math.min(120, this.settings.canvas.InkWashWidth));
    this.settings.canvas.InkWash = washOptions(this.settings.canvas.InkWash);
    this.controller.InkWashWidth = this.settings.canvas.InkWashWidth;
    this.controller.InkWash = this.settings.canvas.InkWash;
    this.controller.ConfigurePenWidths(penWidth, typeof highlighterWidth === 'number' ? highlighterWidth : penWidth);
  }

  private applyRecognitionSettings(): void {
    this.controller.ConfigureShapeRecognition(this.settings.inkToShape);
  }

  private stopBoardShapeHold(): void {
    if (this.recognitionHoldTimer >= 0) clearTimeout(this.recognitionHoldTimer);
    this.recognitionHoldTimer = -1;
  }

  private scheduleBoardShapeHold(): void {
    this.stopBoardShapeHold();
    if (this.controller.HasHeldShapePreview) this.renderer?.clearPrediction();
    if (this.mode !== 'board' || this.scanBackground) return;
    const fit = this.controller.PendingShapeHoldCallback();
    if (fit === null) return;
    this.recognitionHoldTimer = setTimeout(() => {
      this.recognitionHoldTimer = -1;
      if (this.mode !== 'board' || this.scanBackground || this.overlayBlocksInk()) {
        this.controller.CancelHeldRecognition();
        return;
      }
      fit();
    }, this.controller.RecognitionHoldMs);
  }

  // C# OriginalMenuCatalog.ToEraserRadius：45 * {0.5, 0.8, 1, 1.25, 1.8}[clamp(size,0,4)]。
  private eraserRadiusForSize(size: number): number {
    return toEraserRadius(size);
  }

  private activeEraserDiameter(): number {
    const diameter = this.settings.canvas.eraserDiameter;
    if (typeof diameter === 'number' && Number.isFinite(diameter)) return Math.max(10, Math.min(200, diameter));
    return this.eraserRadiusForSize(this.settings.canvas.eraserSize) * 2;
  }

  private changeEraserDiameter(value: number): void {
    if (!Number.isFinite(value)) return;
    this.settings.canvas.eraserDiameter = Math.max(10, Math.min(200, value));
    this.controller.EraserRadius = this.activeEraserDiameter() / 2;
    this.touchSettings();
  }

  private boardEraserContext(): boolean { return this.boardOpen && this.mode === 'board'; }

  private eraserSetting(board: boolean = this.boardEraserContext()): number {
    const canvas = this.settings.canvas;
    const value = board ? canvas.boardEraserType ?? canvas.eraserType : canvas.eraserType;
    return value === 1 || value === 2 || (value === 3 && board) ? value : 0;
  }

  private storeEraserSetting(value: number): void {
    const canvas = this.settings.canvas;
    if (this.boardEraserContext()) {
      canvas.boardEraserType = value;
    } else {
      // Preserve the board's inherited choice when a legacy file first changes the other workspace.
      if (canvas.boardEraserType === undefined || canvas.boardEraserType === null) canvas.boardEraserType = this.eraserSetting(true);
      canvas.eraserType = value;
    }
  }

  private applyEraserType(resetIcon: boolean = false): void {
    const value = this.eraserSetting();
    if (value === 0 && !resetIcon &&
      (this.boardEraserContext() || this.controller.EraserMode !== InkEraserMode.Lasso)) return;
    const id = value === 3 ? 'eraserLasso' : value === 2 ? 'eraserStroke' : 'eraserCircle';
    this.controller.EraserMode = value === 3 ? InkEraserMode.Lasso : value === 2 ? InkEraserMode.WholeStroke : InkEraserMode.Area;
    if (this.controller.Tool === InkTool.Eraser) this.selectedId = id;
  }

  private activateEraser(): void {
    this.controller.Tool = InkTool.Eraser;
    this.applyEraserType(true);
    this.paletteOpen = false;
    this.shapeOpen = false;
  }

  // theme：0=跟随系统，1=浅色，2=深色（与 C# WindowChrome.ApplyTheme 一致）。
  private resolveDark(): boolean {
    const theme = this.settings.appearance.theme;
    if (theme === 1) {
      return false;
    }
    if (theme === 2) {
      return true;
    }
    try {
      const context = getContext(this) as common.UIAbilityContext;
      const mode = context.config?.colorMode;
      return mode === ConfigurationConstant.ColorMode.COLOR_MODE_DARK;
    } catch (e) {
      return false;
    }
  }

  private touchSettings(): void {
    if (!this.persistSettings()) {
      promptAction.showToast({ message: t('dialogs.toast.couldNotSaveSettings'), duration: 2000 });
    }
  }

  private persistSettings(): boolean {
    this.settings.canvas.inkWidth = this.widthMenu / 2;
    this.settings.canvas.inkAlpha = this.alpha;
    this.settings.canvas.inkStyle = this.taperIndex;
    const settingsJson = stringifySettings(this.settings);
    // Replace the top-level reactive value after nested settings change.
    this.settings = parseSettings(settingsJson);
    desktopToolbar.inkSettings = this.settings;
    return this.storage?.writeTextAtomic('Settings.json', settingsJson) ?? false;
  }

  private async shareCanvas(): Promise<void> {
    if (this.shareBusy) return;
    if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && !this.pdfSource.canCopy) {
      promptAction.showToast({ message: t('modules.pdf.status.readOnly') });
      return;
    }
    this.shareBusy = true;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      if (!await shareVisibleCanvas(context, 'visibleCanvas')) {
        promptAction.showToast({ message: t('app.mobile.shareFailed') });
      }
    } finally {
      this.shareBusy = false;
    }
  }

  private async takeScreenshot(): Promise<void> {
    if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && !this.pdfSource.canCopy) {
      promptAction.showToast({ message: t('modules.pdf.status.readOnly') });
      return;
    }
    if (this.storage === null) {
      return;
    }
    const stamp = 'shot-' + Date.now() + '.png';
    let relative = 'screenshots/' + stamp;
    if (this.settings.automation.isSaveScreenshotsInDateFolders) {
      const now = new Date();
      const pad = (n: number): string => n < 10 ? '0' + n : '' + n;
      relative = 'screenshots/' + now.getFullYear() + '-' + pad(now.getMonth() + 1) + '-' + pad(now.getDate()) + '/' + stamp;
    }
    const path = this.storage.fullPathPublic(relative);
    const ok = await captureComponentToPng('inkRoot', path);
    if (ok && this.canSnapshotInk() && this.settings.automation.isAutoSaveStrokesAtScreenshot && this.autoSave !== null) {
      const strokes = this.controller.Document.Strokes;
      if (strokes.length >= this.settings.automation.minimumAutomationStrokeNumber) {
        this.autoSave.saveSnapshot(strokes, 'screenshot');
      }
    }
    promptAction.showToast({ message: ok ? t('dialogs.toast.screenshotSaved') : t('dialogs.toast.screenshotFailed'), duration: 2000 });
  }

  private showStart(): boolean {
    return this.mode === 'annotate' && !this.startDismissed && !this.transparentAnnotate &&
      !this.canClear && !this.canUndo && !this.canRedo && !this.collapsed && !this.desktopToolbarOpen &&
      !this.desktopToolbarStarting && !this.assistantOpen && !this.boardFileBusy &&
      !this.selectionToolbarOpen && this.windowWidth >= 300 && this.windowHeight >= 438 &&
      !this.overlayBlocksInk();
  }

  @Builder
  private StartAction(id: string, label: string, code: number, primary: boolean = false, detail: string = '') {
    Button({ type: ButtonType.Normal }) {
      Row({ space: this.windowWidth >= 540 ? 14 : 8 }) {
        if (this.iconFontReady) {
          IconGlyph({ symbol: '', fallback: '', enabled: false, size: this.windowWidth >= 540 ? 25 : 21,
            color: primary ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary,
            fluentCodepoint: code, useIconFont: true, regular: this.settings.appearance.isIconRegularStyle })
        }
        Column({ space: 3 }) {
          Text(label).fontSize(this.windowWidth >= 540 ? 16 : 14).fontWeight(FontWeight.Medium)
            .fontColor(primary ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
            .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
          if (detail !== '' && this.windowWidth >= 540) {
            Text(detail).fontSize(12).maxLines(1).fontColor(themeTokens(this.dark).textSecondary)
          }
        }.alignItems(HorizontalAlign.Start).layoutWeight(1)
      }.width('100%')
    }.layoutWeight(1).height(this.windowWidth >= 540 ? 74 : 60)
    .padding({ left: this.windowWidth >= 540 ? 18 : 12, right: 8 })
    .border({ width: 1, radius: 10, color: primary ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).stroke })
    .backgroundColor(primary ? themeTokens(this.dark).accentSoft : themeTokens(this.dark).surfaceAlt)
    .accessibilityText(id === 'courseware' ? t('app.menu.openCourseware') : label)
    .onClick(() => this.handleAction(id))
  }

  @Builder
  private StartToolTile(id: string, label: string, glyph: number) {
    Button({ type: ButtonType.Normal }) {
      Column({ space: 5 }) {
        if (this.iconFontReady) {
          IconGlyph({ symbol: '', fallback: '', enabled: false, size: this.windowWidth >= 580 ? 25 : 21,
            color: themeTokens(this.dark).textSecondary, fluentCodepoint: glyph, useIconFont: true,
            regular: this.settings.appearance.isIconRegularStyle })
        }
        Text(label).fontSize(this.windowWidth >= 580 ? 15 : 14).fontWeight(FontWeight.Medium)
          .fontColor(themeTokens(this.dark).textPrimary).textAlign(TextAlign.Center).width('100%')
          .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      }.width('100%').justifyContent(FlexAlign.Center)
    }.layoutWeight(1).height(this.windowWidth >= 580 ? 86 : 66).padding({ left: 8, right: 8 })
      .border({ width: 1, radius: 10, color: themeTokens(this.dark).stroke })
      .backgroundColor(themeTokens(this.dark).surfaceAlt).accessibilityText(label)
      .enabled(this.toolAvailable(id))
      .onClick(() => this.handleAction(id))
  }

  @Builder
  private StartActions() {
    Stack({ alignContent: Alignment.Center }) {
      Column({ space: 10 }) {
        Row({ space: 14 }) {
          Image($r('app.media.app_icon')).width(44).height(44).borderRadius(10).hitTestBehavior(HitTestMode.None)
          Text('Ink Canvas').fontSize(this.windowWidth >= 540 ? 26 : 22).fontWeight(FontWeight.Medium)
            .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1).hitTestBehavior(HitTestMode.None)
          Button({ type: ButtonType.Normal }) {
            ToolbarGlyph({ codepoint: WindowsGlyph.Close, iconSize: 18,
              color: themeTokens(this.dark).textSecondary,
              useIconFont: this.iconFontReady, regular: this.settings.appearance.isIconRegularStyle })
          }.width(46).height(46).borderRadius(7).backgroundColor(Color.Transparent)
            .accessibilityText(t('dialogs.common.close')).onClick(() => { this.startDismissed = true; })
        }.width('100%').margin({ bottom: 6 }).hitTestBehavior(HitTestMode.Transparent)
        Row({ space: 10 }) {
          this.StartAction('courseware', t('board.more.openTooltip'), WindowsGlyph.OpenStrokes, true, 'PDF · Word · PowerPoint')
          this.StartAction('board', t('board.canvas.whiteboard'), WindowsGlyph.BoardWpf)
        }.width('100%').hitTestBehavior(HitTestMode.Transparent)
        if (this.windowWidth >= 580) {
          Row({ space: 10 }) {
            this.StartToolTile('boardLibrary', t('app.module.library'), WindowsGlyph.Library)
            this.StartToolTile('visualizer', t('modules.other.visualizer.module.name'), WindowsGlyph.Camera)
            this.StartToolTile('paperScan', t('app.scan.title'), WindowsGlyph.Document)
            if (this.physicsLabAvailable) {
              this.StartToolTile('physicsLab', t('app.presentation.labTitle'), WindowsGlyph.TimerWpf)
            }
          }.width('100%').hitTestBehavior(HitTestMode.Transparent)
        } else {
          Row({ space: 10 }) {
            this.StartToolTile('boardLibrary', t('app.module.library'), WindowsGlyph.Library)
            this.StartToolTile('visualizer', t('modules.other.visualizer.module.name'), WindowsGlyph.Camera)
          }.width('100%').hitTestBehavior(HitTestMode.Transparent)
          Row({ space: 10 }) {
            this.StartToolTile('paperScan', t('app.scan.title'), WindowsGlyph.Document)
            if (this.physicsLabAvailable) {
              this.StartToolTile('physicsLab', t('app.presentation.labTitle'), WindowsGlyph.TimerWpf)
            } else {
              Blank().layoutWeight(1)
            }
          }.width('100%').hitTestBehavior(HitTestMode.Transparent)
        }
      }.width(Math.min(660, this.windowWidth - 36)).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
    }.width('100%').height('100%')
    .padding({ top: this.mobileWorkspace() ? 72 : 12, bottom: this.mobileWorkspace() ? 78 :
      Math.min(this.windowHeight * 0.38, this.floatingBarMargin() + Math.max(this.barFrameH, 64) + 10) })
    .hitTestBehavior(HitTestMode.Transparent)
  }

  build() {
    Stack({ alignContent: Alignment.TopStart }) {
      if (this.showSmartScriptProgress) {
        Stack({ alignContent: Alignment.Top }) {
          Row({ space: 8 }) {
            LoadingProgress().width(20).height(20).color('#3788DE')
            Text(t('controls.boardCloud.processing')).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
            Button(t('dialogs.common.cancel')).height(44).fontSize(14).onClick(() => this.controller.CancelSmartScriptWork())
          }.padding({ left: 12, right: 6, top: 4, bottom: 4 }).margin({ top: 8 })
            .borderRadius(12).backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(900)
      }
      if (this.officeRendererMounted || this.scanRendererMounted) {
        Web({ src: OFFICE_RENDERER_URL, controller: this.officeSource.controller })
          .width('100%').height('100%').opacity(0)
          .javaScriptAccess(true)
          .fileAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== OFFICE_RENDERER_URL)
          .onInterceptRequest(event => officeRendererResource(event.request.getRequestUrl()))
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.boardPdfRendererMounted) {
        Web({ src: OFFICE_RENDERER_URL, controller: this.boardPdfBridge.controller })
          .width('100%').height('100%').opacity(0)
          .javaScriptAccess(true).fileAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== OFFICE_RENDERER_URL)
          .onInterceptRequest(event => officeRendererResource(event.request.getRequestUrl()))
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.boardPdfRangeMounted) {
        Web({ src: BOARD_PDF_URL, controller: this.boardPdfRangeBridge.controller })
          .width('100%').height('100%').opacity(0)
          .javaScriptAccess(true).fileAccess(false).domStorageAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== BOARD_PDF_URL)
          .onInterceptRequest(event => this.boardPdfRangeBridge.resource(event.request.getRequestUrl(),
            event.request.getRequestMethod(), event.request.isMainFrame()))
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.boardPdfTileMounted) {
        Web({ src: BOARD_PDF_TILE_URL, controller: this.boardPdfWebTiles.controller })
          .width(1).height(1).opacity(0).accessibilityLevel('no')
          .javaScriptAccess(true).fileAccess(false).domStorageAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== BOARD_PDF_TILE_URL)
          .onInterceptRequest(event => this.boardPdfWebTiles.resource(event.request.getRequestUrl(),
            event.request.getRequestMethod(), event.request.isMainFrame()))
          .hitTestBehavior(HitTestMode.None)
      }
      if (this.pdfRendererMounted) {
        Web({ src: PDF_READER_URL, controller: this.pdfBridge.controller })
          .width('100%').height('100%').opacity(0)
          .javaScriptAccess(true)
          .fileAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== PDF_READER_URL)
          .onInterceptRequest(event => this.pdfBridge.ranges.resource(event.request.getRequestUrl(),
            event.request.getRequestMethod()) ?? pdfReaderResource(event.request.getRequestUrl()))
          .hitTestBehavior(HitTestMode.None)
      }

      if (this.incomingCourseware && this.incomingCourseware !== 'null' && this.canReceiveDocument()) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#55000000').hitTestBehavior(HitTestMode.Block)
          Column({ space: 8 }) {
            Text(t(incomingFileLabel(this.incomingCourseware).toLowerCase().endsWith('.enb') ?
              'app.board.openBoard.title' : 'app.menu.openCourseware')).fontSize(16).fontWeight(FontWeight.Medium)
              .fontColor(Color.White).maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
            Scroll() {
              Text(incomingFileLabel(this.incomingCourseware)).fontSize(14).fontColor('#FFB7DEFF')
                .width('100%').textAlign(TextAlign.Center).wordBreak(WordBreak.BREAK_ALL)
            }.width('100%').constraintSize({ maxHeight: incomingDialogSize(this.windowWidth, this.windowHeight).labelHeight })
            Row({ space: 8 }) {
              Button(t('dialogs.common.cancel')).layoutWeight(1).height(44).backgroundColor('#FF374F69')
                .onClick(() => { this.incomingCourseware = ''; })
              Button(t('dialogs.common.open')).layoutWeight(1).height(44)
                .onClick(() => this.receiveDocument(true))
            }.width('100%')
          }.width(incomingDialogSize(this.windowWidth, this.windowHeight).width).padding(14)
            .backgroundColor('#FF172B44').borderRadius(16).shadow(ShadowStyle.OUTER_DEFAULT_SM)
        }.width('100%').height('100%').zIndex(42)
      }

      // Keep the share/export surface free of toolbars, overlays and the off-screen Office WebView.
      Stack({ alignContent: Alignment.TopStart }) {
        Column()
          .width('100%')
          .height('100%')
          .backgroundColor(this.boardOpen ? this.boardBackgroundColor() : this.mode === 'courseware' ?
            (this.presentationFullscreen ? '#FF101114' : this.dark ? '#FF18191C' : '#FFE7EAF0') :
            (this.transparentAnnotate && !is2in1() ? Color.Transparent : (this.dark ? '#FF1B1B1B' : '#FFFAFAFA')))

        if (this.boardOpen && (this.hasBoardGrid() || this.board.Current.SlideSize !== undefined)) {
          Canvas(this.boardGridContext)
            .width('100%')
            .height('100%')
            .onReady(() => { this.drawBoardGrid(); })
        }

        if (this.boardOpen) {
          ForEach(this.orderedBoardAssets(this.boardImagesVersion), (asset: BoardAsset) => {
            if (this.board.Current.Media.indexOf(asset) >= 0) {
              this.BoardVideo(asset)
            } else {
              this.BoardImage(asset)
            }
          }, (asset: BoardAsset) => asset.Id + ':' + this.boardImagesVersion)
          ForEach(this.boardNativeObjects, (object: BoardNativeText) => {
            if (object.Latex.length > 0) {
              FormulaView({ latex: object.Latex, fontSize: object.FontSize, ink: this.nativeObjectColor(object),
                paper: this.board.Current.Images.length || this.board.Current.Media.length ? '' : this.boardBackgroundColor() })
                .width(object.Width).height(object.Height).position({ x: object.Left, y: object.Top })
                .transform(this.formulaMatrix(object)).hitTestBehavior(HitTestMode.None)
            } else {
              Text(object.Content).fontSize(object.FontSize)
                .fontColor(this.nativeObjectColor(object))
                .position({ x: object.Left, y: object.Top }).width(object.Width).height(object.Height)
                .align(Alignment.TopStart).clip(true)
                .transform(this.boardObjectMatrix(object.Left, object.Top, object.Width, object.Height, object.Transform))
                .hitTestBehavior(HitTestMode.None)
            }
          }, (object: BoardNativeText) => object.Key + ':' + this.boardNativeVersion)
        }

        Stack() {
          if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && this.pdfReadingMode > 0) {
            ForEach(this.pdfReadingImages, (page: PdfReadingImage, slot: number) => {
              Stack() {
                if (page.bitmap !== null) {
                  Image(page.bitmap).objectFit(ImageFit.Fill).width('100%').height('100%')
                } else {
                  Text(t('modules.pdf.view.pageLabel', page.index + 1)).fontSize(16).fontColor('#FF596779')
                }
              }.backgroundColor(Color.White).shadow({ radius: 7, color: '#230E2038', offsetY: 2 })
                .width(this.pdfReadingImages[slot]?.width ?? 0).height(this.pdfReadingImages[slot]?.height ?? 0)
                .position({ x: this.pdfReadingImages[slot]?.x ?? 0, y: this.pdfReadingImages[slot]?.y ?? 0 })
                .hitTestBehavior(HitTestMode.None)
            }, (page: PdfReadingImage, slot: number) => page.index + ':' + slot + ':' + (page.bitmap !== null))
            if (this.pdfProgressSize > 0) {
              Row().width(5).height(this.pdfProgressSize).borderRadius(3)
                .backgroundColor(this.dark ? '#99E1E5EF' : '#80546679')
                .position({ x: this.documentViewport().width - 9, y: this.pdfProgressTop })
                .hitTestBehavior(HitTestMode.None)
            }
          } else if (this.mode === 'courseware' && this.coursewarePage !== null) {
            Image(this.coursewarePage)
              .objectFit(ImageFit.Fill)
              .shadow({ radius: this.presentationFullscreen ? 0 : 8, color: '#240E2038', offsetY: 2 })
              .width(this.coursewareImageRect[2]).height(this.coursewareImageRect[3])
              .position({ x: this.coursewareImageRect[0], y: this.coursewareImageRect[1] })
              .opacity(this.pptTransitionOpacity).translate({ x: this.pptTransitionX, y: this.pptTransitionY })
              .hitTestBehavior(HitTestMode.None)
          }
          if (this.pdfSearchOpen) {
            ForEach(this.pdfHighlights, (box: PdfHighlight, index: number) => {
              Row().width(this.pdfHighlights[index]?.width ?? 0).height(this.pdfHighlights[index]?.height ?? 0)
                .position({ x: this.pdfHighlights[index]?.x ?? 0, y: this.pdfHighlights[index]?.y ?? 0 })
                .backgroundColor('#75FFAD19').hitTestBehavior(HitTestMode.None)
            }, (box: PdfHighlight, index: number) => index.toString())
          }
          Stack() {
            InkCanvasSurface({
              onRendererReady: (renderer: CanvasInkRenderer) => {
                this.renderer = renderer;
                if (this.windowWidth > 0 && this.windowHeight > 0) {
                  this.controller.ViewCenter.X = this.windowWidth / 2;
                  this.controller.ViewCenter.Y = this.windowHeight / 2;
                }
                this.renderer.resize(this.windowWidth, this.windowHeight);
                this.refreshScene();
              }
            })
          }
          .width('100%').height('100%')
          .onTouch((event: TouchEvent) => { this.handleTouch(event); })
          .onAxisEvent((event: AxisEvent) => {
            if (this.pdfReading !== null && !this.overlayBlocksInk() && !this.inFloatingBar(event.x, event.y)) {
              this.stopDocumentScroll();
              if (event.hasAxis(AxisType.PINCH_AXIS)) this.zoomPdf(event.action === AxisAction.UPDATE ?
                event.getPinchAxisScaleValue() / this.pdfPinchScale : 1, event.x, event.y);
              else if (this.ctrlHeld) this.zoomPdf(Math.exp(-event.getVerticalAxisValue() / 420), event.x, event.y);
              else this.movePdf(-event.getHorizontalAxisValue(), -event.getVerticalAxisValue());
              this.pdfPinchScale = event.hasAxis(AxisType.PINCH_AXIS) && event.action !== AxisAction.END ?
                Math.max(0.01, event.getPinchAxisScaleValue()) : 1;
              return;
            }
            if (this.mode !== 'courseware' && !this.overlayBlocksInk() && !this.inFloatingBar(event.x, event.y)) {
              this.axisInput.apply(event, this.controller);
            } else if (this.mode === 'courseware' &&
              !this.overlayBlocksInk() && !this.inFloatingBar(event.x, event.y)) {
              this.handlePageAxis(event);
            }
          })
          .id('inkCanvas')
        }
        .width('100%').height('100%')
        .id('coursewareInk')
      }.width('100%').height('100%')
        .clip(this.mode === 'courseware' && this.coursewareKind === 'pdf')
        .id('visibleCanvas')

      if (this.showStart()) {
        this.StartActions()
      }

      if (this.mode === 'courseware' && !this.presentationFullscreen && !this.mobileWorkspace() &&
        !(this.writingLayout() && this.writingFocus)) {
        Column() {
          this.DocumentHeading()
          if (!this.pdfSearchOpen && (!this.writingLayout() || this.writingActions)) {
            this.DocumentActions()
          }
        }.width('100%').position({ x: 0, y: 0 }).hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && this.pdfSearchOpen) {
        PdfSearchBar({
          useIconFont: this.iconFontReady,
          dark: this.dark, busy: this.pdfSearchBusy, query: this.pdfQuery, error: this.pdfSearchError,
          hits: this.pdfHits, selected: this.pdfHitIndex,
          onQuery: (query: string) => this.queuePdfSearch(query),
          onSubmit: () => this.submitPdfSearch(),
          onStep: (direction: number) => this.stepPdfSearch(direction),
          onSelect: (index: number) => this.selectPdfHit(index),
          onClose: () => this.closePdfSearch()
        }).width(Math.min(540, Math.max(0, this.windowWidth - (this.mobileWorkspace() && this.windowHeight < 480 ? 94 : 24))))
          .position({ x: 12, y: this.mobileWorkspace() ? 8 : 54 })
          .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
      }

      if (this.mode === 'courseware' && this.presentationFullscreen && !this.mobileSheet && !this.officeSlidesOpen &&
        !this.pdfOrganizerOpen && !this.officeTextOpen && !this.wordEditorOpen && !this.officeNotesOpen && !this.assistantOpen) {
        Stack({ alignContent: Alignment.TopStart }) {
          Row() {
            this.DocumentIcon(() => t('app.courseware.exitPresentation'), WindowsGlyph.Back,
              () => !this.presentationWindowChanging, () => { this.onBackPress(); })
          }.margin(10).padding(2).borderRadius(12).backgroundColor('#DC222429')
            .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(11)
        Stack({ alignContent: Alignment.Bottom }) {
          Scroll() {
            Row({ space: 2 }) {
              if (!this.isPresentation() || this.mobileWorkspace() || this.settings.behavior.isShowBottomPPTNavigationPanel ||
                !this.settings.behavior.isShowSidePPTNavigationPanel) {
                this.DocumentIcon(() => t('app.courseware.previousPage'), WindowsGlyph.PageLeft,
                  () => this.canGoBackInCourseware(), () => { void this.showCoursewarePage(this.coursewareIndex - 1); })
                if (!this.isPresentation() || this.settings.behavior.isShowPPTNavigationBottom) {
                  this.DocumentCount()
                }
                this.DocumentIcon(() => this.pptStage < this.pptStages ? t('app.courseware.nextAnimation') : t('app.courseware.nextPage'),
                  WindowsGlyph.PageRight, () => this.canAdvanceCourseware(), () => { void this.advancePresentation(); })
              }
              this.DocumentSeparator()
              this.PresentationTool('pen', t('board.dock.pen'), WindowsGlyph.PenWpf)
              if (this.windowWidth >= 510) {
                this.PresentationTool('highlighter', t('floatingBar.highlighter.label'), WindowsGlyph.HighlightWpf)
              }
              this.PresentationTool('eraser', t('board.toolbar.eraser'), WindowsGlyph.Eraser)
              if (this.windowWidth >= 600) {
                this.PresentationTool('mouse', t('modules.infinite.command.pan'), WindowsGlyph.Hand)
                this.DocumentSeparator()
                this.DocumentIcon(() => t('board.toolbar.undo'), WindowsGlyph.Undo, () => this.canUndo,
                  () => this.handleAction('undo'))
                this.DocumentIcon(() => t('board.toolbar.redo'), WindowsGlyph.Redo, () => this.canRedo,
                  () => this.handleAction('redo'))
              }
              if (this.windowWidth >= 780) {
                this.DocumentIcon(() => t('app.courseware.page'), WindowsGlyph.SlideList, () => !this.coursewareBusy,
                  () => this.handleMobileCommand('pages'))
                if (this.isPresentation() && this.officeNotes.length > 0) {
                  this.DocumentIcon(() => t('app.courseware.notes'), WindowsGlyph.GuideWpf,
                    () => !this.coursewareBusy, () => this.handleMobileCommand('notes'))
                }
                this.DocumentSeparator()
                this.DocumentIcon(() => t('app.courseware.zoomOut'), WindowsGlyph.ZoomOut,
                  () => this.coursewareZoom > 0.5, () => this.zoomCourseware(0.8))
                Button({ type: ButtonType.Normal }) {
                  Text(Math.round(this.coursewareZoom * 100) + '%').fontSize(13).fontColor(themeTokens(true).textPrimary)
                }.width(52).height(44).padding(0).backgroundColor(Color.Transparent).borderRadius(6)
                  .accessibilityText(t('app.courseware.fitPage')).bindTips(t('app.courseware.fitPage')).onClick(() => this.fitCourseware())
                this.DocumentIcon(() => t('app.courseware.zoomIn'), WindowsGlyph.ZoomIn,
                  () => this.coursewareZoom < 3, () => this.zoomCourseware(1.25))
              }
              this.DocumentIcon(() => t('board.toolbar.more'), WindowsGlyph.More, () => !this.coursewareBusy,
                () => this.handleMobileCommand('presentation'))
            }.padding(5).margin(10).borderRadius(13).backgroundColor('#F0222429')
              .border({ width: 1, radius: 13, color: themeTokens(true).stroke })
              .shadow({ radius: 14, color: '#28000000', offsetY: 3 })
          }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(11)
      }

      if (this.officeNotesOpen || this.pptMediaListOpen || this.pptMediaPath.length > 0) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
          Column({ space: 8 }) {
            Row() {
              Text(this.officeNotesOpen ? t('app.courseware.notes') : this.pptMediaListOpen ? t('app.courseware.embeddedMedia') : this.pptMediaName)
                .fontSize(18).maxLines(1).layoutWeight(1).fontColor(themeTokens(this.dark).textPrimary)
                .textOverflow({ overflow: TextOverflow.Ellipsis })
              Button(t('dialogs.common.close')).height(48).constraintSize({ maxWidth: '42%' })
                .enabled(!this.coursewareBusy).onClick(() => {
                this.officeNotesOpen = false;
                this.pptMediaListOpen = false;
                this.closePresentationMedia();
              })
            }.width('100%')
            if (this.officeNotesOpen) {
              Scroll() {
                Text(this.officeNotes || t('app.courseware.noNotes')).width('100%').fontSize(16).lineHeight(24)
                  .fontColor(themeTokens(this.dark).textPrimary)
                  .textSelectable(TextSelectableMode.SELECTABLE_FOCUSABLE).copyOption(CopyOptions.LocalDevice)
              }.width('100%').constraintSize({ maxHeight: this.mediaViewport() })
            } else if (this.pptMediaListOpen) {
              Scroll() {
                Column({ space: 6 }) {
                  ForEach(this.pptMedia, (item: OfficeMedia, index: number) => {
                    Button(item.audio ? t('app.courseware.audioMedia', item.label) : t('app.courseware.videoMedia', item.label))
                      .enabled(!this.coursewareBusy).width('100%').height(48)
                      .onClick(() => { void this.playPresentationMedia(index); })
                  }, (item: OfficeMedia, index: number) => item.label + index)
                }.width('100%')
              }.constraintSize({ maxHeight: this.mediaViewport() }).width('100%')
            } else if (this.pptAudioState.length > 0) {
              Row({ space: 10 }) {
                Text(this.pptAudioStateText()).layoutWeight(1).maxLines(2).fontColor(themeTokens(this.dark).textPrimary)
                Button(this.pptAudioState === PPT_AUDIO_PLAYING ? t('app.courseware.audioPause') : t('app.courseware.audioPlay'))
                  .height(48).constraintSize({ maxWidth: '50%' })
                  .enabled([PPT_AUDIO_PLAYING, PPT_AUDIO_PAUSED, PPT_AUDIO_COMPLETED].includes(this.pptAudioState))
                  .onClick(() => { void this.togglePresentationAudio(); })
              }.width('100%')
            } else {
              Video({ src: this.pptMediaPath, controller: this.pptVideo }).width('100%')
                .height(Math.min(this.mediaViewport(), Math.max(120, this.windowWidth * 0.50)))
                .objectFit(ImageFit.Contain).autoPlay(!this.scanBackground).controls(true)
                .onStart(() => { if (this.scanBackground) this.pptVideo.pause(); })
                .onError(() => { promptAction.showToast({ message: t('dialogs.toast.embeddedMediaUnplayable') }); })
            }
          }.padding(this.mobileWorkspace() ? 10 : 18).width('94%').constraintSize({ maxWidth: 780 }).borderRadius(12)
            .backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').zIndex(25)
      }

      if (this.officeTextOpen) {
        OfficeTextPanel({
          dark: this.dark, title: this.officeTextTitle, blocks: this.officeTextBlocks,
          useIconFont: this.iconFontReady, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          onClose: () => { this.officeTextOpen = false; },
          onInsert: (text: string) => { this.officeTextOpen = false; this.insertBoardText(text); }
        })
      }

      if (this.officeSlidesOpen) {
        OfficeSlidePanel({
          dark: this.dark, useIconFont: this.iconFontReady, current: this.coursewareIndex, count: this.coursewareCount,
          start: this.officeSlideStart, thumbnails: $officeSlideThumbnails, busy: this.officeSlidesBusy,
          wordPages: this.isWord(), focusSearch: this.officeFocusSearch, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          cancelThumbnails: () => { this.releaseOfficeSlideThumbnails(); },
          onFind: (query: string, start: number, size: number): Promise<OfficeMatch[]> =>
            this.officeSource.findText(query, start, size),
          onNavigate: (index: number) => {
            this.officeSlidesOpen = false;
            this.releaseOfficeSlideThumbnails();
            void this.showCoursewarePage(index);
          },
          onPage: (start: number) => { void this.loadOfficeSlideThumbnails(start); },
          onClose: () => {
            this.officeSlidesOpen = false;
            this.releaseOfficeSlideThumbnails();
          }
        })
      }

      if (this.wordEditorOpen) {
        WordEditorPanel({
          dark: this.dark, useIconFont: this.iconFontReady, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          rows: this.wordRows, total: this.wordParagraphCount, first: this.wordOffset, index: this.wordIndex,
          draft: $wordText, busy: this.coursewareBusy, dirty: this.wordDirty || this.wordDraftChanged(),
          hasAnswer: this.assistantAnswerReady,
          onEdit: (index: number) => {
            this.wordIndex = index;
            this.wordText = this.wordRows[index - this.wordOffset];
          },
          onLoad: (offset: number) => { void this.loadWordRows(offset); },
          onSave: () => { void this.saveWordCopy(); },
          onApply: () => { void this.applyWordParagraph(); },
          onUseAnswer: () => { this.wordText = this.latestAssistantAnswer.replace(/[\u0000-\u001f]+/g, ' ').slice(0, 24000); },
          onClose: (leave: boolean) => { void this.leaveWordEditor(leave); }
        })
      }

      // 常驻覆盖层画布（套索路径 / 落点动画预览；不参与命中测试）。
      Canvas(this.lassoContext)
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.None)
        .onReady(() => { this.drawLassoOverlay(); })
      if ((this.selectionToolbarOpen || this.selectionMultiMode) && this.advancedSelectionUi === null &&
        !this.selectionModeOpen && !this.regionSelectionActive &&
        !this.selectionTransformActive &&
        !this.mobileSheet && !this.presentationFullscreen && !this.assistantOpen) {
        SelectionBar({
          dark: this.dark, enableBlur: this.blurEnabled, useIconFont: this.iconFontReady,
          widthVp: this.selectionToolbarWidth, cloneMode: this.cloneMode, hasInk: this.hasInkSelection,
          multiSelect: this.selectionMultiMode, hasSelection: this.selectionToolbarOpen,
          group: $selectionBarPage, primaryParent: $selectionBarParent,
          hasHandwriting: this.hasHandwritingSelection,
          canExport: this.toolAvailable('shareCanvas') && !this.shareBusy && !this.pdfExportBusy && !this.boardFileBusy,
          historyRevision: this.selectionToolbarHistory,
          characterSpacing: $selectionCharacterSpacing, lineSpacing: $selectionLineSpacing,
          arrangeAvailable: this.selectionOrderAvailable,
          advancedTransforms: this.advancedTransforms,
          onCommand: (key: string) => this.handleSelectionCommand(key),
          onColor: (packed: number) => this.recolorSelection(packed),
          onArrange: (layer: number) => this.controller.ArrangeSelection(layer)
        }).position({ x: this.selectionToolbarX, y: this.selectionToolbarY })
          .transition(overlayTransition(this.isMotionReduced()))
      }

      if (this.advancedSelectionUi !== null && !this.settingsOpen && !this.mobileSheet && !this.selectionModeOpen) {
        AdvancedSelectionPanel({ state: this.advancedSelectionUi, canApply: this.advancedSelectionReady,
          dark: this.dark, widthVp: this.advancedPanelWidth(), shortWindow: this.windowHeight < 420,
          onMode: (mode: AdvancedSelectionMode) => { this.controller.BeginAdvancedSelection(mode); },
          onCenter: () => { this.controller.SetAdvancedRotationCenterToSelection(); },
          onAngle: (angle: number) => { this.controller.SetAdvancedRotationAngle(angle); },
          onBack: () => { this.controller.CancelAdvancedSelection(); },
          onApply: () => {
            if (this.controller.CommitAdvancedSelection()) this.selectionBarPage = '';
          }
        }).position({ x: 10, y: this.writingLayout() ? this.writingTop() + 60 : 69 }).zIndex(19)
      }

      if (this.selectionModeOpen) {
        Stack({ alignContent: this.writingLayout() ? Alignment.Top :
          this.selectionPanelAnchored() ? Alignment.BottomStart : Alignment.Bottom }) {
          Row().width('100%').height('100%').backgroundColor(Color.Transparent)
            .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).onClick(() => { this.selectionModeOpen = false; })
          SelectionModePanel({
            dark: this.dark, enableBlur: this.blurEnabled,
            useIconFont: this.iconFontReady,
            availableWidth: this.windowWidth,
            availableHeight: this.windowHeight - this.floatingBarMenuBottomInset() -
              (this.writingLayout() ? this.writingTop() + 68 : 0),
            lasso: this.lassoSelection, full: this.selectFullyEnclosed, multiSelect: this.selectionMultiMode,
            onCommand: (id: string) => this.chooseSelectionMode(id),
            onFull: (full: boolean) => {
              this.selectFullyEnclosed = full;
              this.controller.RequireFullRegionSelection = full;
              this.settings.canvas.requireFullRegionSelection = full;
              this.touchSettings();
            }
          }).margin({ left: this.selectionPanelAnchored() ? this.selectionPanelLeft() : 0,
            top: this.writingLayout() ? this.writingTop() + 62 : 0,
            bottom: this.floatingBarMenuBottomInset() })
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(20)
      }

      if (this.cursorVisible && (this.settings.canvas.isShowCursor || this.controller.Tool === InkTool.Eraser) &&
        (this.controller.Tool !== InkTool.Eraser || this.controller.EraserMode !== InkEraserMode.Lasso)) {
        Circle()
          .width(this.cursorDiameter())
          .height(this.cursorDiameter())
          .fill(Color.Transparent)
          .stroke(this.dark ? Color.White : Color.Black)
          .strokeWidth(1)
          .position({ x: this.cursorX - this.cursorDiameter() / 2, y: this.cursorY - this.cursorDiameter() / 2 })
          .hitTestBehavior(HitTestMode.None)
      }

      if (this.calibrationOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Scroll() {
            Column({ space: 12 }) {
              Text(t('app.calibration.title')).fontSize(18).fontColor(this.dark ? Color.White : Color.Black)
              Text(t('app.calibration.instruction')).fontSize(12).fontColor(this.dark ? '#A8FFFFFF' : '#9E000000')
              Stack()
                .width(240).height(150)
                .backgroundColor('#220067C0')
                .border({ width: 1, color: '#FF0067C0' })
                .borderRadius(8)
                .onTouch((event: TouchEvent) => {
                  if (event.type === TouchType.Down) {
                    const t = event.changedTouches[0];
                    const w = t.width === undefined ? 0 : t.width;
                    if (w > 0) {
                      this.calibrationSamples.push(w);
                    }
                  }
                })
              Text(t('app.calibration.collected', this.calibrationSamples.length)).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
              this.PenOffsetRow(t('app.calibration.horizontalOffset'), () => this.penOffsetX, (value: number) => {
                this.penOffsetX = normalizePenOffset(value);
                this.persistUiPrefs();
              })
              this.PenOffsetRow(t('app.calibration.verticalOffset'), () => this.penOffsetY, (value: number) => {
                this.penOffsetY = normalizePenOffset(value);
                this.persistUiPrefs();
              })
              Button(t('app.calibration.resetOffset'), { type: ButtonType.Normal })
                .height(40)
                .enabled(this.penOffsetX !== 0 || this.penOffsetY !== 0)
                .onClick(() => {
                  this.penOffsetX = 0;
                  this.penOffsetY = 0;
                  this.persistUiPrefs();
                })
              Row({ space: 10 }) {
                Text(t('app.calibration.apply')).fontSize(14).fontColor(Color.White).padding({ left: 16, right: 16, top: 8, bottom: 8 }).backgroundColor('#FF0067C0').borderRadius(6)
                  .onClick(() => { this.applyCalibration(); })
                Text(t('dialogs.common.reset')).fontSize(14).fontColor(Color.White).padding(8).backgroundColor('#FF888888').borderRadius(6)
                  .onClick(() => { this.calibrationSamples = []; })
                Text(t('dialogs.common.close')).fontSize(14).fontColor(Color.White).padding(8).backgroundColor('#FF666666').borderRadius(6)
                  .onClick(() => { this.calibrationOpen = false; this.calibrationSamples = []; })
              }
            }
            .padding(24)
          }
          .constraintSize({ maxHeight: this.windowHeight > 0 ? Math.max(1, this.windowHeight - 24) : 440 })
          .backgroundColor(panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
          .borderRadius(16)
          .transition(panelTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }
      if (this.palmCalibrationOpen) {
        this.MobilePalmCalibration()
      }


      if (this.coursewarePasswordOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
          Scroll() {
            Column({ space: 12 }) {
              Text(t('app.pdf.openEncrypted')).fontSize(20).fontWeight(FontWeight.Medium)
                .fontColor(themeTokens(this.dark).textPrimary)
              Text(this.pendingPdfName).width('100%').fontSize(14).maxLines(2)
                .textOverflow({ overflow: TextOverflow.Ellipsis }).fontColor(themeTokens(this.dark).textSecondary)
              TextInput({ placeholder: t('app.pdf.password'), text: this.coursewarePassword })
                .type(InputType.Password).enterKeyType(EnterKeyType.Go)
                .height(48).borderRadius(8).enabled(!this.coursewareBusy)
                .onChange((value: string) => {
                  this.coursewarePassword = value;
                  if (value.length > 0) this.coursewarePasswordError = false;
                })
                .onSubmit(() => { void this.unlockCoursewarePdf(); })
              if (this.coursewarePasswordError) {
                Text(t('modules.pdf.module.passwordIncorrect')).fontSize(14)
                  .fontColor(this.dark ? '#FFFFB4AB' : '#FFB42318')
              }
              Row({ space: 10 }) {
                Button(t('dialogs.common.cancel'), { type: ButtonType.Normal }).layoutWeight(1).height(48)
                  .borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
                  .fontColor(themeTokens(this.dark).textPrimary).enabled(!this.coursewareBusy)
                  .onClick(() => this.cancelCoursewarePassword())
                Button(t('dialogs.common.open'), { type: ButtonType.Normal }).layoutWeight(1).height(48)
                  .borderRadius(8).backgroundColor(themeTokens(this.dark).accent).fontColor(this.dark ? Color.Black : Color.White)
                  .enabled(this.coursewarePassword.length > 0 && !this.coursewareBusy)
                  .onClick(() => { void this.unlockCoursewarePdf(); })
              }.width('100%')
            }
            .width('100%').alignItems(HorizontalAlign.Start).padding(20)
          }.width('92%').constraintSize({ maxWidth: 420, maxHeight: '90%' })
          .backgroundColor(panelBackground(this.dark, false)).borderRadius(12)
        }.width('100%').height('100%').zIndex(24)
      }

      if (this.windowFollowOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
          Column({ space: 12 }) {
            Text(this.windowFollowPresentation === null ? t('app.menu.followWindow') : t('app.follow.selectPresentationWindow'))
              .fontSize(20).fontWeight(FontWeight.Medium)
            Text(this.windowFollowPresentation === null ? t('app.follow.windowHint') :
              t('app.follow.presentationHint')).fontSize(13)
            Scroll() {
              Column({ space: 6 }) {
                ForEach(this.windowFollowTargets, (target: window.MainWindowInfo) => {
                  Button(target.label).width('100%').onClick(() => { void this.chooseFollowWindow(target); })
                }, (target: window.MainWindowInfo) => target.windowId.toString())
              }.width('100%')
            }.constraintSize({ maxHeight: 320 }).width('100%')
            Button(t('dialogs.common.cancel')).onClick(() => { this.windowFollowOpen = false; this.windowFollowPresentation = null; })
          }.width('88%').constraintSize({ maxWidth: 420 }).padding(20)
            .backgroundColor(panelBackground(this.dark, false)).borderRadius(12)
        }.width('100%').height('100%').zIndex(26)
      }

      if (!this.mobileWorkspace() && this.mode === 'courseware' && this.isPresentation() &&
        this.presentationFullscreen && this.settings.behavior.isShowSidePPTNavigationPanel) {
        Stack({ alignContent: Alignment.Start }) {
          Column() {
            this.DocumentIcon(() => t('app.courseware.previousPage'), WindowsGlyph.PageLeft,
              () => this.canGoBackInCourseware(), () => { void this.showCoursewarePage(this.coursewareIndex - 1); })
            if (this.settings.behavior.isShowPPTNavigationSides) {
              Text((this.coursewareIndex + 1) + '/' + this.coursewareCount)
                .fontSize(12).fontColor(themeTokens(true).textSecondary).height(32).constraintSize({ maxWidth: 62 })
                .onClick(() => { void this.openOfficeSlides(); })
            }
            this.DocumentIcon(() => t('app.courseware.nextPage'), WindowsGlyph.PageRight,
              () => this.canAdvanceCourseware(), () => { void this.advancePresentation(); })
          }
          .margin({ left: 12 }).padding(3).borderRadius(10).backgroundColor('#DD242529')
          .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
        }
        .width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.paletteOpen) {
        Stack({ alignContent: this.writingLayout() ?
          (this.palettePinned && this.windowWidth >= 840 ? Alignment.TopEnd : Alignment.Top) :
          (this.palettePinned && this.windowWidth >= 840 ? Alignment.BottomEnd : Alignment.Bottom) }) {
          if (!this.palettePinned) {
            Row().width('100%').height('100%').backgroundColor(Color.Transparent)
              .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).onClick(() => { this.paletteOpen = false; })
          }
          PenPalette({
            brush: this.paletteBrush,
            dark: this.dark,
            useIconFont: this.iconFontReady, board: this.boardOpen,
            availableWidth: this.windowWidth - this.inkPaletteSideInset(),
            pinned: this.palettePinned, nibMode: this.settings.startup.isEnableNibMode,
            recognize: this.settings.inkToShape.isInkToShapeEnabled,
            showReaderSmartScript: this.mode === 'courseware' && (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate),
            readerSmartScript: this.settings.canvas.readerSmartScript === true,
            lightColorScheme: this.paletteLight ?? !this.dark,
            availableHeight: this.windowHeight - this.floatingBarMenuBottomInset() - this.inkPaletteTopInset(),
            widthMenu: this.paletteBrush === InkBrush.InkWash ? this.settings.canvas.InkWashWidth : this.widthMenu,
            markerWidth: typeof this.settings.canvas.highlighterWidth === 'number' ?
              this.settings.canvas.highlighterWidth * 2 : this.widthMenu,
            alpha: this.alpha,
            taperIndex: this.paletteBrush === InkBrush.InkWash ? INK_WASH_PEN_STYLE : regularInkStyle(this.settings.canvas),
            penColor: inkBrushColor(this.settings.canvas, InkBrush.Pen, this.darkShapePaper()),
            inkWashColor: inkBrushColor(this.settings.canvas, InkBrush.InkWash, this.darkShapePaper()),
            markerColor: inkBrushColor(this.settings.canvas, InkBrush.Highlighter, this.darkShapePaper()),
            uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
            showNibToggler: this.settings.appearance.isEnableDisPlayNibModeToggler,
            penNib: this.settings.canvas.penNib,
            paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => this.paintSample(ctx, stroke),
            onBrush: (brush: InkBrush) => this.activateInkBrush(brush, true),
            onPin: () => { this.palettePinned = !this.palettePinned; },
            onNibMode: (value: boolean) => {
              this.settings.startup.isEnableNibMode = value;
              this.controller.Palm.NibMode = value;
              this.touchSettings();
            },
            onRecognition: (value: boolean) => {
              this.settings.inkToShape.isInkToShapeEnabled = value;
              this.applyRecognitionSettings();
              this.touchSettings();
            },
            onReaderSmartScript: (enabled: boolean): void => {
              this.settings.canvas.readerSmartScript = enabled;
              this.touchSettings();
            },
            onColor: (packed: number) => {
              this.changeBrushColor(packed, this.paletteBrush);
              this.paletteOpen = this.palettePinned;
            },
            onWidth: (stored: number, marker: boolean) => {
              if (marker) {
                // 荧光笔独立宽度（canvas.highlighterWidth，null=跟随笔宽；菜单上限 120）。
                this.settings.canvas.highlighterWidth = Math.min(stored, 60);
              } else if (this.paletteBrush === InkBrush.InkWash) {
                this.settings.canvas.InkWashWidth = stored;
              } else {
                this.widthMenu = stored * 2;
              }
              this.applyPenWidths();
              this.touchSettings();
            },
            onAlpha: (value: number) => {
              this.alpha = value;
              this.controller.CurrentAttributes.HighlighterAlpha = value;
              this.persistSettings();
            },
            onTaper: (kind: number) => {
              this.changeRegularInkStyle(toPenStyle(kind as TaperKind));
            },
            onToggleScheme: () => {
              this.paletteLight = !(this.paletteLight ?? !this.dark);
            },
            onNib: (nib: number) => {
              this.settings.canvas.penNib = nib;
              this.controller.CurrentAttributes.Nib = nib === 1 ? PenNib.Ellipse45 : PenNib.Round;
              this.persistSettings();
            },
            onClose: () => {
              this.palettePinned = false;
              this.paletteOpen = false;
            }
          })
            .margin({ top: this.writingLayout() ? this.writingTop() + 66 : 0, bottom: this.floatingBarMenuBottomInset(),
              right: this.palettePinned && this.windowWidth >= 840 ? 16 +
                (this.writingLayout() && this.writingPages && !this.writingFocus ? writingRailWidth(this.windowWidth) : 0) :
                this.inkPaletteSideInset() })
            .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.shapeOpen) {
        Stack({ alignContent: this.shapeLibrary ? Alignment.Center : this.writingLayout() ? Alignment.Top : Alignment.Bottom }) {
          Row().width('100%').height('100%').backgroundColor(this.shapeLibrary ? '#52000000' : Color.Transparent)
            .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).onClick(() => { this.onBackPress(); })
          ShapePicker({
            dark: this.dark,
            availableWidth: this.windowWidth, useIconFont: this.iconFontReady,
            library: this.shapeLibrary, aboveToolbar: !this.writingLayout(),
            availableHeight: this.shapeLibrary ? this.windowHeight - 42 : this.windowHeight - this.floatingBarMenuBottomInset() - 12 -
              (this.writingLayout() ? this.writingTop() + 66 : 0),
            selectedKind: this.selectedShape, sides: this.polygonCount, polygons: this.shapePolygons,
            paperDark: this.darkShapePaper(), initialColor: this.shapeColor(), initialWidth: this.widthMenu,
            initialContinuous: this.shapeSticky,
            onContinuous: (active: boolean) => {
              if (this.controller.Tool === InkTool.Shape) {
                this.shapeSticky = active;
                this.controller.StickyShape = active;
              }
            },
            uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
            onLibrary: (polygons: boolean) => { this.shapeLibrary = true; this.shapePolygons = polygons; },
            onBack: () => { this.onBackPress(); },
            onClose: () => {
              this.shapeOpen = false;
              this.shapeLibrary = false;
              this.shapePolygons = false;
            },
            onSelect: (kind: number, hold: boolean, count: number, color: number, width: number) => {
              this.pickStyledShape(kind, hold, count, color, width);
            }
          })
            .margin({ bottom: this.shapeLibrary ? 0 : this.floatingBarMenuBottomInset(),
              top: !this.shapeLibrary && this.writingLayout() ? this.writingTop() + 66 : 0 })
            .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%')
        .height('100%')
        .zIndex(this.shapeLibrary ? 32 : 21)
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.countdownOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Column({ space: 16 }) {
            if (this.countdownCompact) {
              Text(this.formatCountdown(this.countdownDisplay))
                .fontSize(56)
                .fontWeight(FontWeight.Bold)
                .fontColor(this.countdownFinished ? '#FFE64545' : (this.countdownFullscreen ? Color.White : (this.dark ? Color.White : Color.Black)))
                .onClick(() => { this.countdownCompact = false; })
              Text(t('app.countdown.exitCompactHint')).fontSize(12).fontColor('#999999')
            } else {
              Stack({ alignContent: Alignment.Center }) {
                Progress({ value: this.countdownRing * 100, total: 100, type: ProgressType.Ring })
                  .width(this.countdownFullscreen ? 280 : 180)
                  .height(this.countdownFullscreen ? 280 : 180)
                  .color(this.countdownFinished ? '#FFE64545' : '#FF0067C0')
                  .backgroundColor('#FFEAEAEA')
                  .style({ strokeWidth: this.countdownFullscreen ? 18 : 12, enableSmoothEffect: true })
                Column({ space: 4 }) {
                  Text(this.formatCountdown(this.countdownDisplay))
                    .fontSize(this.countdownFullscreen ? 64 : 40)
                    .fontWeight(FontWeight.Bold)
                    .fontColor(this.countdownFinished ? '#FFE64545' : (this.countdownFullscreen ? Color.White : (this.dark ? Color.White : Color.Black)))
                  if (this.countdownFinished) {
                    Text(t('dialogs.countdown.state.finished')).fontSize(16).fontColor('#FFE64545')
                  }
                }
              }
            }
            if (!this.countdownCompact) {
              Row({ space: 10 }) {
                Text(this.countdownRunning ? t('dialogs.common.pause') : t('dialogs.countdown.action.start'))
                  .fontSize(16).fontColor(Color.White).padding({ left: 16, right: 16, top: 10, bottom: 10 })
                  .backgroundColor('#FF0067C0').borderRadius(8)
                  .onClick(() => { this.toggleCountdownPause(); })
                Text(t('dialogs.common.reset'))
                  .fontSize(16).fontColor(Color.White).padding({ left: 16, right: 16, top: 10, bottom: 10 })
                  .backgroundColor('#FF666666').borderRadius(8)
                  .onClick(() => {
                    this.countdown.reset(Date.now());
                    this.countdownDisplay = this.countdown.Display;
                    this.countdownRing = this.countdown.Ring;
                    this.countdownRunning = this.countdown.IsRunning && !this.countdown.IsPaused;
                    this.countdownFinished = false;
                  })
                Text(t('app.countdown.minusOneMinute')).fontSize(14).fontColor(this.countdownFullscreen ? Color.White : (this.dark ? Color.White : Color.Black))
                  .onClick(() => { this.countdown.configure(0, Math.max(0, Math.floor(this.countdown.ConfigSeconds / 60) - 1), this.countdown.ConfigSeconds % 60); this.countdownDisplay = this.countdown.ConfigSeconds; this.countdownFinished = false; })
                Text(t('app.countdown.plusOneMinute')).fontSize(14).fontColor(this.countdownFullscreen ? Color.White : (this.dark ? Color.White : Color.Black))
                  .onClick(() => { this.countdown.configure(0, Math.floor(this.countdown.ConfigSeconds / 60) + 1, this.countdown.ConfigSeconds % 60); this.countdownDisplay = this.countdown.ConfigSeconds; this.countdownFinished = false; })
              }
              Row({ space: 10 }) {
                Text(t('app.countdown.compact')).fontSize(13).fontColor(Color.White).padding(8).backgroundColor('#FF888888').borderRadius(6)
                  .onClick(() => { this.countdownCompact = true; })
                Text(this.countdownFullscreen ? t('dialogs.countdown.exitFullScreen') : t('app.countdown.fullScreen')).fontSize(13).fontColor(Color.White).padding(8).backgroundColor('#FF888888').borderRadius(6)
                  .onClick(() => { this.countdownFullscreen = !this.countdownFullscreen; })
                Text(this.countdownPiPActive ? t('app.countdown.exitFloating') : t('app.countdown.floatingWindow')).fontSize(13).fontColor(Color.White).padding(8).backgroundColor('#FF0067C0').borderRadius(6)
                  .onClick(() => { this.startCountdownPiP(); })
                Text(t('dialogs.common.close')).fontSize(13).fontColor(Color.White).padding(8).backgroundColor('#FF666666').borderRadius(6)
                  .onClick(() => { this.countdownOpen = false; this.countdownFullscreen = false; this.stopCountdownTimer(); })
              }
            }
          }
          .padding(28)
          .backgroundColor(this.countdownFullscreen ? Color.Transparent : panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(this.countdownFullscreen ? BlurStyle.NONE : panelBlurStyle(this.blurEnabled))
          .borderRadius(16)
          .geometryTransition(sharedId('countdown', this.isMotionReduced()))
          .transition(panelTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .backgroundColor(this.countdownFullscreen ? '#E6000000' : Color.Transparent)
        .hitTestBehavior(this.countdownFullscreen ? HitTestMode.Default : HitTestMode.Transparent)
      }

      if (this.classroomPanel.length > 0) {
        ClassroomPanel({
          dark: this.dark, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          scoring: this.classroomPanel === 'scoreboard', board: this.classroomScores,
          onInsert: (text: string) => { this.classroomPanel = ''; this.insertBoardText(text); },
          onClose: () => { this.classroomPanel = ''; }
        })
      }

      if (this.lotteryOpen) {
        LotteryPanel({
          dark: this.dark, blurEnabled: this.blurEnabled, reduced: this.isMotionReduced(),
          viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          names: $lotteryNames, replacements: $lotteryReplace, count: $lotteryCount, single: $lotterySingle,
          noRepeat: this.lotteryNoRepeat, busy: this.lotteryRolling, groups: this.lotteryGroups,
          result: this.lotteryResult, remaining: this.lotteryRemaining,
          onToggle: () => {
            this.lotteryNoRepeat = !this.lotteryNoRepeat;
            this.lottery.NoRepeat = this.lotteryNoRepeat;
            this.lotteryRemaining = -1;
            this.settings.randSettings.isNotRepeatName = this.lotteryNoRepeat;
            this.persistSettings();
          },
          onImport: () => { this.importRoster(); },
          onDraw: () => { this.rollLottery(); },
          onReset: () => {
            this.lottery.reset();
            this.lotteryRemaining = this.lottery.RemainingCount;
            this.editLottery();
          },
          onEdit: () => { this.editLottery(); },
          onRosterEdited: () => { this.lotteryRemaining = -1; this.lotteryResult = ''; },
          onClose: () => { this.closeLottery(); }
        })
      }

      if (this.replayOpen) {
        Stack({ alignContent: Alignment.Bottom }) {
          Row({ space: 10 }) {
            Text(this.replayPlaying ? t('dialogs.common.pause') : t('dialogs.common.play'))
              .fontSize(14).fontColor(Color.White).padding(8)
              .backgroundColor('#FF0067C0').borderRadius(6)
              .onClick(() => { this.toggleReplay(); })
            ForEach([0.5, 1, 2, 4], (speed: number) => {
              Text(speed + 'x')
                .fontSize(14)
                .fontColor(this.replaySpeed === speed ? Color.White : (this.dark ? Color.White : Color.Black))
                .backgroundColor(this.replaySpeed === speed ? '#FF0067C0' : Color.Transparent)
                .padding(6).borderRadius(4)
                .onClick(() => { this.replaySpeed = speed; if (this.replayClock !== null) { this.replayClock.Speed = speed; } })
            }, (speed: number) => speed.toString())
            Text(t('dialogs.common.close')).fontSize(14).fontColor(Color.White).padding(8)
              .backgroundColor('#666666').borderRadius(6)
              .onClick(() => { this.closeReplay(); })
          }
          .padding(10)
          .backgroundColor('#99000000')
          .borderRadius(8)
          .margin({ bottom: 170 })
          .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.guideOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Column({ space: 6 }) {
            Text(t('settings.about.guide.title')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.guide.shortcutAnnotate')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.guide.shortcutBoard')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.guide.shortcutEdit')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.guide.twoFinger')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.guide.courseware')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('dialogs.common.close')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
              .onClick(() => { this.guideOpen = false; })
          }
          .padding(24)
          .backgroundColor(panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
          .borderRadius(12)
          .transition(panelTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.settingsOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}
            .width('100%').height('100%')
            .backgroundColor('#55000000')
            .hitTestBehavior(HitTestMode.Block)
          this.SettingsWorkspace()
        }
        .width('100%').height('100%')
        .zIndex(10)
      }

      if (this.yesNoOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row().width('100%').height('100%').backgroundColor('#60000000')
            .onClick(() => this.finishDecision(false))
          Scroll() {
            Column({ space: 10 }) {
              Text(this.decisionTitle).width('100%').fontSize(20).fontWeight(FontWeight.Medium)
                .fontColor(themeTokens(this.dark).textPrimary)
              Text(this.yesNoMessage).width('100%').fontSize(15).fontColor(themeTokens(this.dark).textSecondary)
              Row({ space: 10 }) {
                Button(t('dialogs.common.cancel'), { type: ButtonType.Normal }).layoutWeight(1).height(48)
                  .borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
                  .fontColor(themeTokens(this.dark).textPrimary).defaultFocus(true)
                  .onClick(() => this.finishDecision(false))
                Button(this.decisionButton, { type: ButtonType.Normal }).layoutWeight(1).height(48)
                  .borderRadius(8).fontColor(Color.White).backgroundColor('#FFB42318')
                  .onClick(() => this.finishDecision(true))
              }.width('100%').margin({ top: 10 })
            }.width('100%').padding(20)
          }.width('92%').constraintSize({ maxWidth: 396, maxHeight: '90%' })
            .backgroundColor(themeTokens(this.dark).surface).borderRadius(12)
            .border({ width: 1, color: themeTokens(this.dark).stroke })
            .shadow(ShadowStyle.OUTER_DEFAULT_MD).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
        }.width('100%').height('100%').zIndex(38).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
      }

      if (this.updateOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Column({ space: 10 }) {
            Text(t('settings.common.checkUpdate')).fontSize(18).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.update.currentVersion')).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Text(t('app.update.marketNotice')).fontSize(12).fontColor(this.dark ? '#A8FFFFFF' : '#9E000000')
            Row({ space: 10 }) {
              Text(t('settings.common.checkUpdate')).fontSize(14).fontColor(Color.White).padding({ left: 16, right: 16, top: 8, bottom: 8 })
                .backgroundColor('#FF0067C0').borderRadius(6)
                .onClick(() => { this.doCheckUpdate(); })
              Text(t('app.update.openMarket')).fontSize(14).fontColor(Color.White).padding({ left: 16, right: 16, top: 8, bottom: 8 })
                .backgroundColor('#FF888888').borderRadius(6)
                .onClick(() => { this.openMarket(); })
            }
            Text(t('dialogs.common.close')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
              .onClick(() => { this.updateOpen = false; })
          }
          .padding(24)
          .backgroundColor(panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
          .borderRadius(12)
          .transition(panelTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.changelogOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Scroll() {
            Column({ space: 12 }) {
              Text(t('settings.about.changelog.title')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
              Text(t('app.changelog.subtitle'))
                .fontSize(12).fontColor(this.dark ? '#A8FFFFFF' : '#9E000000')
              ForEach(changelogEntries(), (entry: ChangelogEntry) => {
                Column({ space: 6 }) {
                  Text(entry.version + ' — ' + entry.title)
                    .fontSize(15)
                    .fontWeight(FontWeight.Bold)
                    .fontColor('#FF0067C0')
                  ForEach(entry.items, (item: string) => {
                    Text('• ' + item)
                      .fontSize(13)
                      .fontColor(this.dark ? Color.White : Color.Black)
                      .width('100%')
                  }, (item: string) => item)
                }
                .alignItems(HorizontalAlign.Start)
                .width('100%')
              }, (entry: ChangelogEntry) => entry.version)
              Text(t('dialogs.common.close')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
                .onClick(() => { this.changelogOpen = false; })
            }
            .padding(20)
            .alignItems(HorizontalAlign.Start)
          }
          .width('92%')
          .constraintSize({ maxWidth: this.fullLayout() ? 440 : 360 })
          .height('76%')
          .constraintSize({ maxHeight: 560 })
          .backgroundColor(panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
          .borderRadius(12)
          .transition(panelTransition(this.isMotionReduced()))
        }
        .width('100%').height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.toolsOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row().width('100%').height('100%').backgroundColor('#40000000')
            .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY).onClick(() => { this.toolsOpen = false; })
          Column() {
            Row({ space: 6 }) {
              this.DocumentIcon(() => t('dialogs.common.back'), WindowsGlyph.Back, () => true, () => { this.toolsOpen = false; })
              Text(t('board.more.title')).fontSize(19).fontWeight(FontWeight.Medium)
                .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1).maxLines(1)
            }.width('100%').padding({ left: 5, right: 10, top: 4, bottom: 4 })
            Divider().color(themeTokens(this.dark).stroke)
            if (this.windowWidth >= 610 && this.windowHeight >= 390) {
              Row() {
                Column({ space: 5 }) {
                  this.ToolCategories()
                }.width(186).height('100%').padding(10)
                .backgroundColor(themeTokens(this.dark).surface)
                Divider().vertical(true).height('100%').color(themeTokens(this.dark).stroke)
                this.ToolList()
              }.width('100%').layoutWeight(1).alignItems(VerticalAlign.Top)
            } else {
              Scroll() {
                Row({ space: 4 }) { this.ToolCategories() }.padding({ left: 8, right: 8 })
              }.scrollable(ScrollDirection.Horizontal).scrollBar(BarState.Off)
              .width('100%').height(52).backgroundColor(themeTokens(this.dark).surface)
              this.ToolList()
            }
          }
          .width(Math.max(200, Math.min(650, this.windowWidth - 24)))
          .height(Math.max(184, Math.min(500, this.windowHeight - 24)))
          .backgroundColor(themeTokens(this.dark).surfaceAlt)
          .border({ width: 1, color: themeTokens(this.dark).stroke }).borderRadius(14).clip(true)
          .shadow(ShadowStyle.OUTER_DEFAULT_MD)
          .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
          .transition(overlayTransition(this.isMotionReduced()))
        }.width('100%').height('100%').zIndex(19)
      }

      if (this.openingDocumentName && !this.coursewarePasswordOpen && !this.yesNoOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row({ space: 12 }) {
            LoadingProgress().width(24).height(24).color(themeTokens(this.dark).accent)
            Text(this.openingDocumentName).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
              .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
            Button(t('dialogs.common.cancel'), { type: ButtonType.Normal }).fontSize(14)
              .fontColor(themeTokens(this.dark).accent).backgroundColor(themeTokens(this.dark).accentSoft)
              .height(44).constraintSize({ maxWidth: '34%' }).padding({ left: 12, right: 12 }).borderRadius(9)
              .onClick(() => { this.onBackPress(); })
          }.padding({ left: 18, right: 10, top: 10, bottom: 10 }).width('92%').constraintSize({ maxWidth: 440 })
            .backgroundColor(themeTokens(this.dark).surface).borderRadius(14).shadow(ShadowStyle.OUTER_DEFAULT_SM)
        }.width('100%').height('100%').backgroundColor('#1A000000').zIndex(40)
          .hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
      }

      if (!this.pdfOrganizerOpen && this.pdfImportProgress.length > 0 && this.mode === 'courseware') {
        Stack({ alignContent: Alignment.Center }) {
          Row({ space: 8 }) {
            LoadingProgress().width(24).height(24)
            Text(this.pdfImportProgress).layoutWeight(1).fontColor(this.dark ? Color.White : Color.Black)
            Button(t('dialogs.common.cancel')).onClick(() => this.cancelPdfImport())
          }.padding(12).width('92%').constraintSize({ maxWidth: 420 }).borderRadius(12)
            .backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(40).onClick(() => {})
      }

      if (this.pdfOrganizerOpen && this.mode === 'courseware') {
        Stack({ alignContent: Alignment.Center }) {
          Row().width('100%').height('100%').hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
            .onClick(() => { this.pdfOrganizerBack++; })
          PdfOrganizerPanel({
            dark: this.dark, useIconFont: this.iconFontReady, backSignal: this.pdfOrganizerBack,
            viewWidth: this.windowWidth, viewHeight: this.windowHeight,
            count: this.coursewareCount, busy: this.pdfExportBusy,
            canOrganize: !this.pdfOrganizerImportOnly && (this.coursewareKind !== 'pdf' || this.pdfCanOrganize),
            canImport: this.coursewareKind !== 'pdf' || this.pdfCanCopy,
            office: this.coursewareKind !== 'pdf', startEditing: this.pdfOrganizerEditing,
            importOnly: this.pdfOrganizerImportOnly, shortWindow: this.windowHeight < 480,
            current: this.coursewareIndex, progress: this.pdfImportProgress,
            onImport: (pages: number[], rotations: number[]) => { void this.importPdfPages(pages, rotations); },
            onCancelImport: () => this.cancelPdfImport(),
            loadThumbnail: (index: number) => this.loadPdfThumbnail(index, 324),
            loadOutline: () => this.pdfSource.outline(),
            onNavigate: (index: number) => { this.pdfOrganizerOpen = false; void this.showCoursewarePage(index); },
            onExport: (order: number[], rotations: number[]) => this.saveAnnotatedCoursewarePdf(order, rotations),
            onClose: () => this.closePageOrganizer()
          })
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(20).onClick(() => {})
      }

      if (this.cloudOpen) {
        Stack({ alignContent: Alignment.Center }) {
          BoardCloudPanel({
            dark: this.dark, desktop: is2in1(), connected: this.cloudConnected, busy: this.cloudBusy,
            files: this.cloudNames, status: this.cloudStatus,
            onLogin: (url: string, email: string, password: string) => this.loginBoardCloud(url, email, password),
            onUpload: (name: string) => this.uploadBoardCloud(name),
            onDownload: (index: number) => this.downloadBoardCloud(index),
            onClose: () => this.closeBoardCloud()
          })
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(20).onClick(() => {})
      }

      if (this.libraryOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Column().width('100%').height('100%').backgroundColor('#40000000')
            .onClick(() => { if (!this.libraryBusy && !this.libraryNaming) this.libraryOpen = false; })
          BoardLibraryPanel({
            dark: this.dark, desktop: is2in1(), busy: this.libraryBusy, files: this.libraryFiles,
            widthVp: this.windowWidth, heightVp: this.windowHeight, useIconFont: this.iconFontReady,
            snapshots: this.librarySnapshots, canSave: this.boardOpen, naming: this.libraryNaming,
            onName: (naming: boolean) => { this.libraryNaming = naming; },
            onClose: () => { this.libraryOpen = false; },
            onOpen: (name: string) => this.openLibraryBoard(name),
            onRestore: (name: string) => this.restoreBoardSnapshot(name),
            onCheckpoint: () => this.checkpointBoard(),
            onSave: (name: string) => this.addLibraryBoard(name),
            onImport: () => { this.libraryOpen = false; this.loadBoard(); }
          })
        }.width('100%').height('100%').zIndex(20)
      }

      if (is2in1() && this.mcpOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Column({ space: 8 }) {
          DesktopMcpPanel({
            dark: this.dark, busy: this.mcpBusy, toolNames: this.mcpNames, output: this.mcpResult,
            connected: this.mcpConnected, assistantEnabled: this.mcpAssistantEnabled,
            toolDetail: this.mcpToolDetail, selectedKind: this.mcpSelectedKind,
            selectedIndex: this.mcpSelection, templateUri: this.mcpTemplateUri,
            onConnect: (url: string, token: string) => this.connectMcp(url, token),
            onSelect: (index: number) => this.selectMcpTool(index),
            onInvoke: (json: string) => this.invokeMcp(json),
            onClose: () => { this.mcpOpen = false; },
            onDisconnect: () => this.closeMcp(),
            onAssistantToggle: (enabled: boolean) => { this.mcpAssistantEnabled = enabled; }
          })
          Row({ space: 8 }) {
            Button(this.mcpServerToken ? t('app.mcp.stopServer') : t('app.mcp.startServer'))
              .enabled(!this.mcpServerBusy).onClick(() => { void this.toggleMcpServer(); })
            if (this.mcpServerToken) {
              Button(t('app.mcp.copyConfig')).onClick(() => { void this.copyMcpServerConfig(); })
            }
          }.padding(6).borderRadius(12).backgroundColor(panelBackground(this.dark, false))
          }
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(20).onClick(() => {})
      }

      if (this.formulaOpen) {
        Stack({ alignContent: Alignment.Center }) {
          FormulaEditorPanel({
            useIconFont: this.iconFontReady,
            dark: this.dark, editing: this.formulaIndex >= 0, initial: this.formulaInitial,
            availableHeight: this.windowHeight,
            onClose: () => this.closeFormulaEditor(),
            onSave: (value: string) => this.saveBoardFormula(value),
            onDelete: () => this.removeBoardFormula()
          })
        }.width('100%').height('100%').backgroundColor('#55000000').zIndex(24).onClick(() => {})
      }

      if (this.plotOpen) {
        Stack({ alignContent: Alignment.Center }) {
          FormulaPlotPanel({
            dark: this.dark, desktop: is2in1(), error: this.plotError,
            onClose: () => { this.plotOpen = false; },
            onInsert: (kind: number, formula: string, second: string) => this.insertFormulaPlot(kind, formula, second)
          })
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(20).onClick(() => {})
      }

      if (this.inkCastPanelOpen) {
        Stack({ alignContent: Alignment.Center }) {
          InkCastPanel({ dark: this.dark, controller: this.controller, viewWidth: this.windowWidth,
            viewHeight: this.windowHeight, foreground: this.inkCastForeground, allowEasyTier: this.easyTierPairAllowed(),
            onInsertStill: (page: ScanPreview) => this.insertPaperScans([page], false),
            onClose: () => { this.inkCastPanelOpen = false; } })
        }.width('100%').height('100%').backgroundColor('#55000000').zIndex(24).onClick(() => {})
      }

      if (this.constructionOpen) {
        Stack({ alignContent: Alignment.Center }) {
          ConstructionPanel({
            original: this.construction, editing: this.constructionGroup.length > 0,
            dark: this.dark, busy: this.coursewareBusy, error: this.constructionError,
            viewWidth: this.windowWidth, viewHeight: this.windowHeight,
            onImport: () => { void this.chooseConstruction(); },
            onExport: (model: GeometryConstruction) => { void this.exportConstruction(model); },
            onClose: () => { this.constructionOpen = false; },
            onApply: (model: GeometryConstruction) => this.applyConstruction(model)
          })
        }.width('100%').height('100%').zIndex(1000).onClick(() => {})
      }

      if (this.physicsLabOpen) {
        PhysicsLabPanel({ dark: this.dark, inBackground: this.scanBackground, initialFrame: this.physicsFrame,
          initialDataset: this.physicsDataset, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          cameraAllowed: !this.scanOpen && !this.cloudScreenOpen && !this.inkCastPanelOpen,
          navigation: this.physicsNavigation, onClose: () => this.closePhysicsLab(),
          lanShare: this.labShareAvailable('lab'), cloudShare: this.labShareAvailable('cloud'),
          onInsert: (png: string, frame: LabFrame, dataset?: LabFrame) => this.insertLabChart(png, frame, dataset),
          onShare: (grant: LabPresentationGrant, frame: LabFrame) => this.shareLabChart(grant, frame),
          onShareFrame: (grant: LabPresentationGrant, frame: LabFrame) => {
            if (this.physicsGrant !== grant || !grant.permits(frame) || this.scanBackground || !this.labShareAvailable(grant.target)) return;
            if (grant.target === 'lab' && this.physicsPairing) this.physicsLabLink.present(frame);
            if (grant.target === 'cloud') this.physicsCloud?.present(frame);
          },
          onStopShare: (grant: LabPresentationGrant) => this.stopLabPairing(false, grant) }).zIndex(1010)
      }

      ForEach(this.physicsPairing && this.physicsGrant !== null ? [this.physicsGrant] : [], (grant: LabPresentationGrant) => {
        Stack({ alignContent: Alignment.Center }) {
          InkCastPanel({ dark: this.dark, controller: this.controller, viewWidth: this.windowWidth,
            viewHeight: this.windowHeight, foreground: this.inkCastForeground, presentationOnly: 'lab',
            allowEasyTier: this.easyTierPairAllowed(),
            labFrame: this.physicsPairFrame, labLink: this.physicsLabLink,
            onLabReady: (link: InkCastLabLink) => this.labPairingReady(grant, link),
            onLabStopped: () => this.stopLabPairing(true, grant) })
        }.width('100%').height('100%').backgroundColor('#70091420').zIndex(1012).onClick(() => {})
          .visibility(this.physicsPairingVisible ? Visibility.Visible : Visibility.Hidden)
      }, (grant: LabPresentationGrant) => String(grant.id))

      ForEach(this.physicsCloudOpen && this.physicsGrant !== null ? [this.physicsGrant] : [], (grant: LabPresentationGrant) => {
        Stack({ alignContent: Alignment.Center }) {
          CloudPresentationLogin({ dark: this.dark, status: this.physicsCloudStatus, busy: this.physicsCloudBusy, liveLab: grant.allowsLive,
            onStart: (endpoint: string, email: string, password: string) => {
              void this.loginLabCloud(grant, endpoint, email, password);
            }, onClose: () => this.stopLabPairing(true, grant) })
        }.width('100%').height('100%').backgroundColor('#70091420').zIndex(1012).onClick(() => {})
      }, (grant: LabPresentationGrant) => String(grant.id))

      if (this.cloudWatchOpen) {
        CloudPresentationViewer({ dark: this.dark, viewWidth: this.windowWidth, viewHeight: this.windowHeight,
          allowed: this.cloudWatchAvailable(), inBackground: this.scanBackground, navigation: this.cloudViewerNavigation,
          onClose: () => { this.cloudWatchOpen = false; } })
          .width('100%').height('100%').zIndex(1013)
      }

      if (this.cloudScreenOpen) {
        CloudScreenPublisher({ dark: this.dark, viewWidth: this.windowWidth, allowed: this.cloudScreenAvailable(),
          inBackground: this.scanBackground, navigation: this.cloudScreenNavigation,
          onModal: (modal: boolean) => { this.cloudScreenModal = modal; },
          onClose: () => { this.cloudScreenOpen = false; this.cloudScreenModal = false; } })
          .width('100%').height('100%').zIndex(1014).hitTestBehavior(HitTestMode.Transparent)
      }

      if (is2in1() && this.webAnnotationOpen) {
        WebAnnotationPanel({ onClose: () => { this.webAnnotationOpen = false; } })
          .zIndex(30).hitTestBehavior(HitTestMode.Default)
      }

      if (this.selectedId === 'select' && !this.boardOpen) {
        MagicLassoEntry({
          useIconFont: this.iconFontReady,
          dark: this.dark,
          entryEnabled: this.controller.HasSelection || this.controller.Document.Count > 0,
          armed: this.lassoArmed,
          reduceMotion: this.isMotionReduced(),
          onTrigger: () => {
            this.triggerMagicLasso();
          },
          onArm: () => {
            this.armMagicLasso();
          }
        })
          .position({ x: this.lassoEntryX(), y: this.lassoEntryY() })
      }

      if (supportsTabletToolbar() && this.desktopToolbarOpen) {
        Stack({ alignContent: Alignment.BottomEnd }) {
          Button(t('app.desktopToolbar.fold'))
            .height(40)
            .margin({ right: 16, bottom: 16 })
            .onClick(() => desktopToolbar.close())
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.writingLayout()) {
        this.WritingWorkspace()
      } else if (this.showFloatingBar() && this.mode === 'courseware') {
        Stack({ alignContent: Alignment.Bottom }) {
          DocumentTools({
            dark: this.dark, useIconFont: this.iconFontReady, widthVp: this.windowWidth,
            lassoSelection: this.lassoSelection,
            showLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
            selected: this.toolsOpen ? 'tools' : this.shapeOpen ? 'shapes' : this.selectedId,
            canUndo: this.canUndo, canRedo: this.canRedo, canClear: this.canClear, currentColor: this.currentPacked,
            lightPalette: this.paletteLight ?? !this.dark,
            busy: this.coursewareBusy || this.pdfExportBusy, folded: this.collapsed,
            showFinger: this.settings.appearance.isShowModeFingerToggleSwitch,
            fingerPan: this.settings.gesture.singleFingerPan === true,
            shapeKind: this.selectedShape, shapeSticky: this.shapeSticky, polygonCount: this.polygonCount,
            onOptions: (id: string) => this.toolOptions(id),
            onCommand: (id: string) => {
              if (id === 'eraser') this.handleMobileCommand('eraser');
              else if (id === 'select') this.tapSelectionTool();
              else this.handleAction(id);
            },
            onColor: (packed: number) => this.chooseBoardColor(packed),
            onStart: () => { this.barDragBaseX = this.barDragX; this.barDragBaseY = this.barDragY; },
            onMove: (x: number, y: number) => {
              this.barDragX = this.barDragBaseX + x;
              this.barDragY = this.barDragBaseY + y;
            },
            onEnd: () => this.clampBarToWindow()
          })
            .margin({ bottom: this.floatingBarMargin() })
            .translate({ x: this.barDragX, y: this.barDragY })
            .onAreaChange((oldValue: Area, newValue: Area) => {
              this.barFrameX = Number(newValue.position.x);
              this.barFrameY = Number(newValue.position.y);
              this.barFrameW = Number(newValue.width);
              this.barFrameH = Number(newValue.height);
              if (oldValue.width !== newValue.width || oldValue.height !== newValue.height) this.clampBarToWindow();
            })
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent)
      } else if (this.showFloatingBar()) {
        Stack({ alignContent: Alignment.Bottom }) {
          FloatingBar({
          dark: this.dark,
          lassoSelection: this.lassoSelection,
          showLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
          uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
          selectedId: this.toolsOpen ? 'tools' : this.shapeOpen ? 'shapes' : this.selectedId,
          canUndo: this.canUndo, canRedo: this.canRedo, canClear: this.canClear,
          allowInkCommands: this.coursewareKind !== 'pdf' || this.mode !== 'courseware' || this.pdfCanAnnotate,
          folded: this.collapsed,
          materialBlur: this.blurEnabled && this.glassEnabled,
          glassIntensity: this.glassIntensity,
          availableWidth: this.windowWidth,
          symbolIcons: this.symbolIcons,
          useIconFont: this.iconFontReady,
          reduceMotion: this.isMotionReduced(),
          showEraserButton: this.settings.appearance.isShowEraserButton,
          showHideControlButton: this.settings.appearance.isShowHideControlButton,
          showLRSwitchButton: this.settings.appearance.isShowLRSwitchButton,
          showExitButton: is2in1() && !this.pptActive && this.settings.appearance.isShowExitButton,
          showFingerToggle: this.settings.appearance.isShowModeFingerToggleSwitch,
          colorfulBackground: this.settings.appearance.isColorfulViewboxFloatingBar,
          transparentButtons: this.settings.appearance.isTransparentButtonBackground,
          shapeKind: this.selectedShape, shapeSticky: this.shapeSticky, polygonCount: this.polygonCount,
          onOptions: (id: string) => this.toolOptions(id),
          onAction: (id: string) => {
            if (id === 'select') this.tapSelectionTool();
            else if (id.startsWith('eraser') && this.selectedId === id) this.toolOptions(id);
            else this.handleAction(id);
          },
          onBarDragStart: () => {
            this.barDragBaseX = this.barDragX;
            this.barDragBaseY = this.barDragY;
          },
          onDrag: (dx: number, dy: number) => {
            this.barDragX = this.barDragBaseX + dx;
            this.barDragY = this.barDragBaseY + dy;
          },
          onDragFinished: () => {
            this.clampBarToWindow();
          }
        })
          .margin({ bottom: this.floatingBarMargin() })
          .translate({ x: this.barDragX, y: this.barDragY })
          .onAreaChange((oldValue: Area, newValue: Area) => {
            this.barFrameX = Number(newValue.position.x);
            this.barFrameY = Number(newValue.position.y);
            this.barFrameW = Number(newValue.width);
            this.barFrameH = Number(newValue.height);
            if (oldValue.width !== newValue.width || oldValue.height !== newValue.height) this.clampBarToWindow();
          })
      }
      .width('100%')
      .height('100%')
      .hitTestBehavior(HitTestMode.Transparent)
      }


      if (this.assistantLibraryOpen) {
        Stack({ alignContent: Alignment.Center }) {
          AssistantLibraryPanel({
            dark: this.dark, busy: this.assistantAttachBusy || this.assistantProfileBusy ||
              this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Streaming,
            models: this.assistantModelNames, active: this.assistantModelIndex,
            attachments: this.assistantAttachmentNames, sessions: this.assistantArchiveNames,
            hasSelection: this.selectionToolbarOpen, attachmentImages: this.assistantAttachmentImages,
            onClose: () => { if (!this.assistantAttachBusy && !this.assistantProfileBusy) this.assistantLibraryOpen = false; },
            onNewChat: () => this.newAssistantChat(),
            onSelectModel: (index: number) => this.selectAssistantModel(index),
            getProfile: (index: number) => this.assistantProfiles[index - 1],
            onSaveModel: (profile: AssistantModelProfile, key: string, forget: boolean) =>
              this.addAssistantModel(profile, key, forget),
            onDeleteModel: (index: number) => this.removeAssistantModel(index),
            onAddAttachment: () => { void this.attachAssistantFile(); },
            onCaptureSelection: () => this.captureSelectedObjects(true),
            onPreviewAttachment: (index: number) => this.inspectAssistantPicture(index),
            onRemoveAttachment: (index: number) => this.removeAssistantAttachment(index),
            onRestore: (index: number) => this.restoreAssistantArchive(index),
            onDeleteSession: (index: number) => this.deleteAssistantArchive(index)
          })
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(35).onClick(() => {})
      }

      if (this.assistantPicture.length > 0) {
        Column({ space: 10 }) {
          Row({ space: 8 }) {
            Button(t('dialogs.common.close')).height(44).layoutWeight(1)
              .onClick(() => this.dismissAssistantPicture(false))
            Button(t('controls.panel.remove')).height(44).layoutWeight(1)
              .enabled(!this.assistantAttachBusy && this.assistantState !== AssistantState.Recognizing &&
                this.assistantState !== AssistantState.Streaming)
              .onClick(() => this.dismissAssistantPicture(true))
          }.width('100%')
          Image('data:image/jpeg;base64,' + this.assistantPicture)
            .width('100%').layoutWeight(1).objectFit(ImageFit.Contain)
            .accessibilityText(t('controls.assistantLibrary.attachments'))
            .onClick(() => this.dismissAssistantPicture(false))
        }.width('100%').height('100%').padding(12).backgroundColor('#F5101828').zIndex(48).onClick(() => {})
      }

      if (this.toolPresetOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Scroll() {
            Column({ space: 10 }) {
              Row() {
                Text(t('app.module.toolProfiles')).fontSize(20).fontColor(this.dark ? Color.White : Color.Black)
                Blank()
                Button(t('dialogs.common.close')).onClick(() => { this.toolPresetOpen = false; })
              }.width('100%')
              TextInput({ text: this.toolPresetName, placeholder: t('app.toolPreset.namePlaceholder') })
                .onChange((name: string) => { this.toolPresetName = name; })
              Button(t('app.toolPreset.saveCurrent')).onClick(() => this.addToolPreset())
              ForEach(this.toolPresets, (preset: ToolPreset, index: number) => {
                Row({ space: 8 }) {
                  Button(preset.name).layoutWeight(1).onClick(() => this.applyToolPreset(preset))
                  Button(t('dialogs.common.delete')).onClick(() => this.removeToolPreset(index))
                }.width('100%')
              }, (preset: ToolPreset) => preset.name)
            }.padding(18).width('100%')
          }.width('90%').constraintSize({ maxWidth: 430, maxHeight: '82%' })
            .backgroundColor(panelBackground(this.dark, false)).borderRadius(14)
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(35).onClick(() => {})
      }

      if (this.renderHudOpen) {
        Stack({ alignContent: Alignment.TopStart }) {
          Row({ space: 12 }) {
            Text(this.renderHudText).fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
            Button(t('dialogs.common.close')).fontSize(12).onClick(() => { this.renderHudOpen = false; })
          }.padding(8).margin(10).borderRadius(8).backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(18)
      }

      if (this.boardEdgeHint && this.boardOpen && this.edgeHintDocument === this.controller.Document) {
        Stack({ alignContent: Alignment.TopEnd }) {
          Column({ space: 6 }) {
            Text(t('app.board.edgeHint.title')).fontSize(14).fontColor(this.dark ? Color.White : Color.Black)
            Row({ space: 6 }) {
              Button(t('app.board.edgeHint.makeSpace')).fontSize(13).onClick(() => this.makeBoardSpace())
              Button(t('dialogs.shell.resume.ignore')).fontSize(13).onClick(() => this.dismissBoardEdgeHint())
            }
          }.padding(10).margin(12).borderRadius(8).backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(19)
      }

      if (this.scanOpen) {
        PaperScanPanel({
          dark: this.dark, viewportWidth: this.windowWidth, viewportHeight: this.windowHeight,
          cameraFirst: this.scanCameraFirst,
          allowLiveShare: this.mobilePluginReady(PLUGIN_INKCAST),
          visualizerPackage: this.scanCameraFirst ? this.installedVisualizer?.manifest ?? null : null,
          renderer: this.officeSource, gallery: $scanGallery, back: this.scanBack, inBackground: this.scanBackground,
          mountRenderer: () => this.mountPaperRenderer(),
          allowAutomatic: !this.desktopToolbarOpen && !this.desktopToolbarStarting && !this.countdownPiPActive,
          onClose: () => { this.scanOpen = false; },
          onShare: () => { if (this.mobilePluginReady(PLUGIN_INKCAST)) this.inkCastPanelOpen = true; },
          onInsert: (pages: ScanPreview[], asPages: boolean) => this.insertPaperScans(pages, asPages)
        }).zIndex(1000)
      }

      if (this.visualizerInstallerOpen) {
        VisualizerInstallPanel({ dark: this.dark, shortWindow: this.windowHeight < 480,
          busy: this.visualizerInstalling || this.visualizerPackageLoading, installed: this.installedVisualizer !== null,
          status: this.visualizerPackageStatus,
          onInstall: (source: VisualizerPackageSource) => { void this.installVisualizerPackage(source); },
          onOpen: () => {
            this.closeVisualizerInstaller();
            this.handleAction('visualizer');
          }, onClose: () => this.closeVisualizerInstaller() }).zIndex(1001)
      }

      if (this.assistantOpen) {
        AssistantCard({
          useIconFont: this.iconFontReady,
          sessionId: this.assistantSession.SessionId,
          demoMode: this.assistantDemoMode,
          modelName: this.assistantModelNames[this.assistantModelIndex] ?? '',
          attachmentCount: this.assistantAttachmentNames.length,
          onLibrary: () => { this.assistantLibraryOpen = true; },
          dark: this.dark,
          state: this.assistantState,
          mode: this.assistantMode,
          content: this.assistantText,
          formula: this.assistantFormula,
          choices: this.assistantFormulaChoices,
          statusText: this.assistantStatus,
          errorText: this.assistantError,
          reduceMotion: this.isMotionReduced(),
          materialBlur: this.blurEnabled,
          thumbnailBase64: this.assistantThumb,
          attachmentImages: this.assistantAttachmentImages,
          pendingImage: this.assistantPreviewPending, pendingQuestion: this.assistantPendingQuestion,
          onPreviewImage: (index: number) => this.inspectAssistantPicture(index),
          onRemoveImage: (index: number) => this.removeAssistantAttachment(index),
          cardWidth: this.assistantCardW,
          cardMaxHeight: this.assistantCardMaxH,
          canPaste: this.assistantCanPaste,
          canExportSlides: this.assistantCanPaste && !this.coursewareBusy,
          onExportSlides: () => { void this.exportAssistantSlides(); },
          modeEnabled: !this.assistantAttachBusy && !this.assistantProfileBusy &&
            (this.assistantState === AssistantState.Idle || this.assistantState === AssistantState.Done ||
              this.assistantState === AssistantState.Error),
          onClose: () => {
            this.closeAssistant();
          },
          onStop: () => {
            this.stopAssistant();
          },
          onRetry: () => {
            this.retryAssistant();
          },
          onRephrase: () => this.rephraseAssistant(),
          onMode: (mode: number) => {
            this.switchAssistantMode(mode);
          },
          onFollowUp: (text: string) => {
            this.followUpAssistant(text);
          },
          onPaste: () => {
            void this.pasteAssistant();
          },
          onPasteFormula: (value: string) => { void this.pasteAssistant(value); },
          onCopy: () => {
            this.copyAssistant();
          },
          onDrag: (dx: number, dy: number) => {
            this.dragAssistantCard(dx, dy);
          }
        })
          .position({ x: this.assistantCardX, y: this.assistantCardY })
      }

      if (((this.mobileWorkspace() && !this.presentationFullscreen) || this.mobileSheet.length > 0) && !this.desktopToolbarOpen &&
        !this.assistantOpen && !this.assistantLibraryOpen && !this.assistantPicture.length) {
        PhoneWorkspace({
          physicsLabAvailable: this.physicsLabAvailable,
          lassoSelection: this.lassoSelection,
          unavailableTools: this.blockedPluginTools,
          dark: this.dark, useIconFont: this.iconFontReady, widthVp: this.windowWidth, heightVp: this.windowHeight,
          showToolbarLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
          showEraserButton: this.settings.appearance.isShowEraserButton,
          colorfulToolbar: this.settings.appearance.isColorfulViewboxFloatingBar,
          uiScale: this.settings.appearance.enableViewboxBlackBoardScaleTransform / 100,
          folded: this.collapsed, selected: this.shapeOpen ? 'shapes' : this.selectedId, mode: this.mode, kind: this.coursewareKind,
          startScreen: this.showStart(),
          canUndo: this.canUndo, canRedo: this.canRedo, canClear: this.canClear,
          allowShare: this.toolAvailable('shareCanvas'),
          allowInkCommands: this.coursewareKind !== 'pdf' || this.mode !== 'courseware' || this.pdfCanAnnotate,
          singleCover: this.pdfSingleCover, wideGutter: this.pdfWideGutter,
          sheet: this.mobileSheet, canGoUp: this.mobileParents.length > 0, fullscreen: this.presentationFullscreen,
          writingBar: this.writingLayout(), writingTop: this.writingTop(),
          fingerPan: this.settings.gesture.singleFingerPan === true, eraserDiameter: this.activeEraserDiameter(),
          inkWashSelected: this.currentInkBrush() === InkBrush.InkWash,
          speedEraser: this.settings.canvas.SpeedEraser === true,
          shapeKind: this.selectedShape, shapeSticky: this.shapeSticky, polygonCount: this.polygonCount,
          onOptions: (id: string) => this.toolOptions(id),
          onDiameter: (value: number) => this.changeEraserDiameter(value),
          onSpeed: (value: boolean) => {
            this.settings.canvas.SpeedEraser = value;
            this.controller.SpeedEraserEnabled = value;
            this.touchSettings();
          },
          searchOpen: this.pdfSearchOpen, reading: this.pdfReadingMode,
          busy: this.coursewareBusy || this.pdfExportBusy || this.shareBusy, sideBoard: this.sideBoardOpen,
          boardZoom: Math.sqrt(Math.abs(this.boardView[0] * this.boardView[3] - this.boardView[1] * this.boardView[2])),
          paperName: backgroundName(this.boardBackground),
          paperSpacing: this.board.Current.GridSpacing ?? this.board.GridSpacing,
          paperColor: (name: string) => this.boardBackgroundColor(boardPaper(name, BoardBackground.White)),
          page: this.boardOpen ? this.boardIndex : this.coursewareIndex,
          count: this.boardOpen ? this.boardPageCount : this.coursewareCount,
          preview: (index: number, width: number, height: number) => this.previewBoardPage(index, width, height),
          layer: this.activeInkLayer, layerCount: this.inkLayerCount, layerHasInk: this.layerHasInk,
          nextAnimation: this.pptStage < this.pptStages, hasNotes: this.officeNotes.length > 0,
          hasMedia: this.pptMedia.length > 0, selectedInk: '#' + (this.currentPacked >>> 0).toString(16).padStart(8, '0'),
          hasSelection: this.selectionToolbarOpen,
          desktopTools: is2in1() || supportsTabletToolbar(), extendedDesktopTools: is2in1(),
          diagnosticsOpen: this.renderHudOpen,
          onCommand: (id: string) => this.handleMobileCommand(id)
        }).zIndex(this.mobileSheet ? 19 : 0)
          .accessibilityLevel(this.yesNoOpen ? 'no-hide-descendants' : 'auto')
          .hitTestBehavior(this.mobileSheet ? HitTestMode.Default : HitTestMode.None)
      }
      if (this.boardOpen && !this.mobileWorkspace() && !this.desktopToolbarOpen && !(this.writingLayout() && this.writingFocus)) {
          BoardDock({
            dark: this.dark,
            lassoSelection: this.lassoSelection,
            writingBar: this.writingLayout(),
            showLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
            shapeKind: this.selectedShape, shapeSticky: this.shapeSticky, polygonCount: this.polygonCount,
            onOptions: (id: string) => this.toolOptions(id),
            useIconFont: this.iconFontReady,
            availableWidth: this.windowWidth,
            layer: this.activeInkLayer, layerCount: this.inkLayerCount,
            canUndo: this.canUndo, canRedo: this.canRedo, canClear: this.canClear,
            sideBoard: this.sideBoardOpen, busy: this.boardFileBusy || this.shareBusy,
            uiScale: this.settings.appearance.enableViewboxBlackBoardScaleTransform / 100,
            zoom: Math.sqrt(Math.abs(this.boardView[0] * this.boardView[3] - this.boardView[1] * this.boardView[2])),
            pageIndex: this.boardIndex,
            pageCount: this.boardPageCount,
            boardBackground: this.boardBackground,
            selectedId: this.shapeOpen ? 'shapes' : this.selectedId,
            currentPacked: this.currentPacked,
            materialBlur: this.blurEnabled && this.glassEnabled,
            glassIntensity: this.glassIntensity,
            onSelectionAnchor: (x: number) => {
              if (Number.isFinite(x) && x !== this.selectionDockX) this.selectionDockX = x;
            },
            onColor: (packed: number) => this.chooseBoardColor(packed),
            onCommand: (id: string) => {
              if (id === 'navigateBack') this.onBackPress();
              else if (id === 'writingBar') this.switchWritingBar(!this.writingLayout());
              else this.handleBoardCommand(id);
            }
          })
      }

      if (this.boardOpen && this.boardNavigatorOpen) {
        Stack({ alignContent: Alignment.TopEnd }) {
          BoardNavigator({
            useIconFont: this.iconFontReady,
            dark: this.dark,
            mapWidth: Math.min(isTablet() ? 292 : 268, Math.max(220, this.windowWidth - 24)),
            mapHeight: Math.min(isTablet() ? 170 : 156, Math.max(120, this.windowHeight * 0.3)),
            model: this.boardNavigator,
            onNavigate: (x: number, y: number) => this.navigateBoardTo(x, y),
            onZoom: (factor: number) => this.zoomBoard(factor),
            onFitContent: () => this.fitBoardContent(),
            onResetView: () => this.resetBoardView(),
            onClose: () => { this.boardNavigatorOpen = false; }
          }).margin({ top: this.boardArea().top + 6, right: this.windowWidth - this.boardArea().width + 12 })
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(18)
      }

      // ---- AI 教学助手（鸿蒙端增强层） ----
      if (this.aiCaptureOpen) {
        AiCaptureOverlay({
          dark: this.dark,
          reduceMotion: this.isMotionReduced(),
          scanning: this.aiScanning,
          hint: this.aiCaptureKind === 1 ? t('app.ai.captureHint.formula') : t('app.ai.captureHint.question'),
          scanLabel: this.aiCaptureKind === 1 ? t('app.ai.scanning.formula') : t('app.ai.scanning.question'),
          onCapture: (region: AiRegion) => {
            this.handleAiCapture(region);
          },
          onCancel: () => {
            this.aiCaptureOpen = false;
            this.aiScanning = false;
          }
        })

      }

      if (this.aiNotesGenerating) {
        AiGeneratingOverlay({
          dark: this.dark,
          reduceMotion: this.isMotionReduced(),
          progress: this.aiNotesProgress,
          title: t('app.ai.notes.title'),
          subtitle: t('app.ai.notes.subtitle')
        })
      }

      if (this.aiResultOpen) {
        Stack({ alignContent: Alignment.Center }) {
          AiResultCard({
            useIconFont: this.iconFontReady,
            dark: this.dark,
            reduceMotion: this.isMotionReduced(),
            result: this.aiResult,
            onPasteFormula: (latex: string) => { void this.pasteRecognizedFormula(latex); },
            onClose: () => {
              this.aiResultOpen = false;
            },
            onCopy: () => {
              this.copyAiResult();
            },
            onRecapture: () => {
              this.aiResultOpen = false;
              this.openAiCapture(0);
            },
            onInsertNotes: () => {
              this.aiResultOpen = false;
              this.openAiNotes();
            }
          })
        }
        .width('100%')
        .height('100%')
        .backgroundColor('#40000000')

      }

      if (this.aiNotesOpen) {
        Stack({ alignContent: Alignment.Top }) {
          AiNotesPanel({
            useIconFont: this.iconFontReady,
            dark: this.dark,
            reduceMotion: this.isMotionReduced(),
            notes: this.aiNotes,
            onClose: () => {
              this.aiNotesOpen = false;
            },
            onCopy: () => {
              this.copyAiNotes();
            },
            onSave: () => {
              this.copyAiNotes();
            },
            onReplayCard: (card: LectureNoteCard) => {
              this.aiNotesOpen = false;
              promptAction.showToast({
                message: t('app.ai.located', card.Title),
                duration: 1800
              });
            }
          })
            .margin({ top: 24 })
        }
        .width('100%')
        .height('100%')
        .backgroundColor('#55000000')

      }

      if (this.aiSnapOpen) {
        Stack({ alignContent: Alignment.Center }) {
          ShapeSnapPanel({
            useIconFont: this.iconFontReady,
            dark: this.dark,
            reduceMotion: this.isMotionReduced(),
            options: this.aiSnapOptions,
            onApply: (kind: number) => {
              this.applyAiSnap(kind);
            },
            onClose: () => {
              this.aiSnapOpen = false;
            }
          })
        }
        .width('100%')
        .height('100%')
        .backgroundColor('#33000000')

      }
    }
    .id('inkRoot')
    .focusable(true)
    .defaultFocus(true)
    .width('100%')
    .height('100%')
    .onKeyEvent((event: KeyEvent) => {
      this.handleKey(event);
    })
    .onAreaChange((oldValue: Area, newValue: Area) => {
      const nextWidth = Number(newValue.width);
      const nextHeight = Number(newValue.height);
      const sizeChanged = nextWidth !== this.windowWidth || nextHeight !== this.windowHeight;
      if (sizeChanged) this.controller.ResetCalibratedPalm();
      if (sizeChanged && this.mode === 'courseware') this.controller.FinishStrokesBeforeViewportChange();
      this.windowWidth = nextWidth;
      this.windowHeight = nextHeight;
      this.updateCoursewareTransform();
      if (sizeChanged && this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
      // F3：对齐 C# InkSurface.OnDraw 的 ViewCenter 语义，在视口尺寸变化（onAreaChange）时按半尺寸刷新
      // （vp，与触摸手势同单位）；C# 为每帧刷新，此处事件驱动在默认 1920×1080vp 视口下与旧值逐位相等。
      // 布局尚未给出有效尺寸时保留控制器默认 960×540。
      if (this.windowWidth > 0 && this.windowHeight > 0) {
        this.controller.ViewCenter.X = this.windowWidth / 2;
        this.controller.ViewCenter.Y = this.windowHeight / 2;
      }
      const fitted = sizeChanged && this.applyInitialBoardFit();
      // 同尺寸回调跳过 resize+refresh，避免无谓的全量重绘。
      if (this.renderer !== null && sizeChanged) {
        this.renderer.resize(this.windowWidth, this.windowHeight);
        this.refreshScene();
      } else if (fitted) {
        this.refreshScene();
      }
      if (this.boardOpen && this.hasBoardGrid()) {
        this.drawBoardGrid();
      }
      // 旋转 / 折叠屏 / 自由多窗改变尺寸后，让拖动过的工具栏回到默认位置，
      // 避免旧位移在新窗口形态下越界（比按旧坐标钳制更可预测）。
      if (sizeChanged) {
        this.barDragX = 0;
        this.barDragY = 0;
        this.barDragBaseX = 0;
        this.barDragBaseY = 0;
      }
    })

  }

  @Builder
  BoardVideo(asset: BoardAsset) {
    if (this.boardMediaPath(asset) !== '') {
      Video({ src: this.boardMediaPath(asset), controller: this.videoControllerFor(asset) })
        .controls(true)
        .objectFit(ImageFit.Fill)
        .position({ x: asset.Left, y: asset.Top })
        .width(asset.Width)
        .height(asset.Height)
        .transform(this.boardAssetMatrix(asset))
        .onPrepared(() => {
          this.restoreVideoPosition(asset);
        })
        .onUpdate((info: PlaybackInfo) => {
          this.videoPositions.set(asset.Id, info.time);
        })
        .onStart(() => {
          this.videoPlaying.set(asset.Id, !this.scanBackground);
          if (this.scanBackground) this.videoControllers.get(asset.Id)?.pause();
        })
        .onPause(() => {
          this.videoPlaying.set(asset.Id, false);
        })
        .onFinish(() => {
          this.videoPlaying.set(asset.Id, false);
        })
    }
  }

  @Builder
  BoardImage(asset: BoardAsset) {
    if (asset.ContentType === AI_CARD_CONTENT_TYPE) {
      this.BoardAiCard(asset, this.aiCardBody(asset))
    } else if (this.decodeBoardAsset(asset) !== null) {
      Image(this.decodeBoardAsset(asset))
        .objectFit(ImageFit.Fill)
        .position({ x: asset.Left, y: asset.Top })
        .width(asset.Width)
        .height(asset.Height)
        .opacity(asset.Opacity === undefined ? 1 : asset.Opacity)
        .transform(this.boardAssetMatrix(asset))
        .hitTestBehavior(asset.IsPageBackground ? HitTestMode.None : HitTestMode.Default)
    }
  }

  @Builder
  BoardAiCard(asset: BoardAsset, payload: AiCardPayload) {
    Column({ space: 4 }) {
      Row() {
        Text(t('app.board.aiCard'))
          .fontSize(11)
          .fontColor('#FF0067C0')
        Blank()
        ToolbarGlyph({ codepoint: WindowsGlyph.Assistant, iconSize: 14, color: '#FF0067C0',
          regular: this.settings.appearance.isIconRegularStyle, useIconFont: this.iconFontReady })
      }
      .width('100%')
      if (payload.Latex) {
        FormulaView({ latex: payload.Latex, fontSize: 20, ink: this.dark ? '#FFF8FAFF' : '#FF14263F' })
          .width('100%').layoutWeight(1)
      } else {
        Text(payload.Text)
          .fontSize(13)
          .fontColor(this.dark ? '#F2FFFFFF' : '#E4000000')
          .maxLines(6)
          .textOverflow({ overflow: TextOverflow.Ellipsis })
          .width('100%')
      }
    }
    .position({ x: asset.Left, y: asset.Top })
    .width(asset.Width)
    .height(asset.Height)
    .padding(10)
    .alignItems(HorizontalAlign.Start)
    .backgroundColor(this.dark ? '#E6202124' : '#F2FFFFFF')
    .borderRadius(8)
    .border({
      width: 1,
      color: this.dark ? '#33FFFFFF' : '#33000000'
    })
    .shadow({ radius: 12, color: '#26000000', offsetY: 4 })
    .animation({ duration: 300, curve: Curve.EaseInOut })
    .transform(this.boardAssetMatrix(asset))
  }

  private aiCardBody(asset: BoardAsset): AiCardPayload {
    try {
      const payload = JSON.parse(asset.Data) as AiCardPayload;
      return {
        Kind: payload.Kind,
        Latex: typeof payload.Latex === 'string' ? payload.Latex : '',
        Text: typeof payload.Text === 'string' ? payload.Text : ''
      };
    } catch (e) {
      return { Kind: 0, Latex: '', Text: '' };
    }
  }

  private showFloatingBar(): boolean {
    return !this.mobileWorkspace() && !this.writingLayout() && !this.boardOpen && !this.presentationFullscreen &&
      (!this.desktopToolbarOpen || (is2in1() && this.desktopMainVisible)) &&
      !(this.mode === 'courseware' && this.coursewareKind === 'pdf' && !this.pdfCanAnnotate);
  }

  private floatingBarMargin(): number {
    return this.mode === 'courseware' ? 12 : this.settings.appearance.floatingBarBottomMargin;
  }

  private floatingBarMenuBottomInset(): number {
    if (this.presentationFullscreen) return 76;
    if (this.writingLayout()) return 12;
    if (this.mobileWorkspace()) return this.windowHeight < 480 && this.windowWidth > this.windowHeight ? 8 : 80;
    if (this.boardOpen) return this.windowHeight - this.boardArea().height - this.boardArea().top;
    const barInset = this.floatingBarMargin() + this.barFrameH - this.barDragY + 8;
    return Math.max(8, Math.min(barInset, this.windowHeight * 0.5));
  }

  private inkPaletteTopInset(): number {
    if (this.writingLayout()) return this.writingTop() + 66;
    return this.mobileWorkspace() && !this.presentationFullscreen ? 70 : 12;
  }

  private inkPaletteSideInset(): number {
    return this.mobileWorkspace() && this.windowHeight < 480 && this.windowWidth > this.windowHeight && !this.presentationFullscreen ? 74 : 0;
  }

  @Builder
  private ToolCategory(group: string, label: string, glyph: number) {
    Button({ type: ButtonType.Normal }) {
      Row({ space: 10 }) {
        if (this.iconFontReady && this.windowWidth >= 610 && this.windowHeight >= 390) {
          IconGlyph({ symbol: '', fallback: '', size: 19,
            color: this.toolGroup === group ? themeTokens(this.dark).accent : themeTokens(this.dark).textSecondary,
            enabled: false, fluentCodepoint: glyph, regular: this.settings.appearance.isIconRegularStyle,
            useIconFont: this.iconFontReady })
        }
        Text(label).fontSize(14).fontWeight(this.toolGroup === group ? FontWeight.Medium : FontWeight.Regular)
          .fontColor(this.toolGroup === group ? themeTokens(this.dark).accent : themeTokens(this.dark).textPrimary)
          .maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      }.width('100%')
    }.height(46).width(this.windowWidth >= 610 && this.windowHeight >= 390 ? 166 : Math.min(164, Math.max(56, label.length * 14 + 26)))
    .padding({ left: 12, right: 8 }).borderRadius(7)
    .backgroundColor(this.toolGroup === group ? themeTokens(this.dark).accentSoft : Color.Transparent)
    .accessibilityText(label).accessibilitySelected(this.toolGroup === group)
    .onClick(() => {
      this.toolGroup = group;
      this.toolScroller.scrollEdge(Edge.Top);
    })
  }

  @Builder
  private ToolCategories() {
    this.ToolCategory('files', t('app.menu.section.courseware'), WindowsGlyph.Document)
    this.ToolCategory('board', t('app.menu.section.board'), WindowsGlyph.BoardWpf)
    this.ToolCategory('class', t('app.menu.section.ai'), WindowsGlyph.Agent)
    this.ToolCategory('tools', t('app.menu.section.tools'), WindowsGlyph.Tools)
    this.ToolCategory('app', t('app.menu.section.app'), WindowsGlyph.Settings)
  }

  @Builder
  private ToolList() {
    Scroll(this.toolScroller) {
      Column({ space: 2 }) {
        if (this.toolGroup === 'files') {
          this.ToolEntry(t('app.menu.openCourseware'), 'courseware')
          this.ToolEntry(t('app.menu.openInOffice'), 'pptWps')
          this.ToolEntry(t('app.module.library'), 'boardLibrary')
          this.ToolEntry(t('app.module.cloudSync'), 'boardCloud')
          this.ToolEntry(t('app.presentation.cloudWatch'), 'watchCloudPresentation')
          this.ToolEntry(t('app.presentation.cloudPublish'), 'publishCloudScreen')
          this.ToolEntry(t('modules.other.visualizer.module.name'), 'visualizer')
          this.ToolEntry(t('app.scan.title'), 'paperScan')
          if (this.physicsLabAvailable && !this.boardOpen) { this.ToolEntry(t('app.presentation.labTitle'), 'physicsLab') }
          if (this.boardOpen) {
            this.ToolSection(t('app.menu.section.boardFiles'))
            this.ToolEntry(t('app.menu.openPage'), 'openBoardPage')
            this.ToolEntry(t('app.board.openBoard.title'), 'openBoard')
            this.ToolEntry(t('app.menu.savePage'), 'saveBoardPage')
            this.ToolEntry(t('app.menu.saveBoard'), 'saveBoard')
            this.ToolEntry(t('dialogs.common.export') + ' ENB…', 'saveEnb')
            this.ToolEntry(t('dialogs.common.export') + ' PDF…', 'exportBoardPdf')
            this.ToolEntry(t('modules.infinite.command.exportContentPng'), 'exportBoardPng')
            this.ToolEntry(t('app.menu.saveUink'), 'saveUink')
            this.ToolEntry(t('board.more.insertImage'), 'insertImage')
            this.ToolEntry(t('board.file.insertPdf'), 'insertPdf')
            this.ToolEntry(t('board.file.insertVideo'), 'insertVideo')
          }
          if (this.mode === 'courseware') {
            if (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate) {
              this.ToolEntry(t('app.menu.saveAnnotatedPdf'), 'saveAnnotatedPdf')
            }
            this.ToolEntry(this.coursewareKind !== 'pdf' ? t('modules.pdf.toolbar.importToBoard') :
              this.pdfCanOrganize ? t('app.menu.pdfOrganizer') : t('app.courseware.page'), 'pdfOrganizer')
          }
        } else if (this.toolGroup === 'board') {
          if (this.boardOpen) {
            this.ToolEntry(t('app.construction.title'), 'geometryConstruction')
            if (this.physicsLabAvailable) { this.ToolEntry(t('app.presentation.labTitle'), 'physicsLab') }
          }
          this.ToolEntry(t('app.menu.laser'), 'laser')
          this.ToolEntry(t('app.smartScript.refinePage'), 'smartScriptPage')
          this.ToolEntry(t('settings.writing.smartScript.title'), 'smartScriptSettings')
          this.ToolEntry(t('app.module.toolProfiles'), 'toolPresets')
          this.ToolEntry(t('app.menu.replay'), 'replay')
          this.ToolEntry(t('app.menu.formulaPlot'), 'formulaPlot')
          if (this.boardOpen) {
            this.ToolEntry(this.sideBoardOpen ? t('app.menu.backToMainBoard') : t('app.menu.editSideBoard'), 'boardSide')
            this.ToolEntry(t('app.menu.boardNavigator'), 'boardNavigator')
            this.ToolEntry(t('modules.infinite.command.fitContent'), 'fitContent')
            this.ToolEntry(t('board.aiCard.latexLabel'), 'boardFormula')
            this.ToolEntry(t('app.inkCast.title'), 'inkCast')
          }
        } else if (this.toolGroup === 'class') {
          this.ToolEntry(t('app.menu.countdown'), 'countdown')
          this.ToolEntry(t('app.lottery.title'), 'lottery')
          this.ToolEntry(t('app.classroom.scoreboard'), 'scoreboard')
          this.ToolEntry(t('app.classroom.calculator'), 'calculator')
          this.ToolSection('AI')
          this.ToolEntry(t('app.menu.aiCapture'), 'aiCapture')
          this.ToolEntry(t('app.menu.aiCaptureFormula'), 'aiCaptureFormula')
          this.ToolEntry(t('app.menu.aiNotes'), 'aiNotes')
          this.ToolEntry(t('app.menu.aiLibrary'), 'aiLibrary')
          this.ToolEntry(t('app.menu.aiSnap'), 'aiSnap')
        } else if (this.toolGroup === 'tools') {
          this.ToolEntry(t('app.mobile.shareImage'), 'shareCanvas')
          this.ToolEntry(t('app.menu.screenshot'), 'screenshot')
          this.ToolEntry('Desmos', 'desmos')
          if (is2in1() || supportsTabletToolbar()) {
            this.ToolSection(t('app.menu.section.desktop'))
            if (is2in1()) {
              this.ToolEntry(t('app.menu.detachDesktopToolbar'), 'detachDesktopToolbar')
              this.ToolEntry(t('app.menu.desktopScreenCapture'), 'desktopScreenCapture')
              this.ToolEntry(t('app.menu.followWindow'), 'follow')
              this.ToolEntry(t('settings.classroom.webAnnotation.title'), 'desktopWebAnnotation')
              this.ToolEntry(t('app.module.mcp'), 'desktopMcp')
            } else {
              this.ToolEntry(t('app.menu.detachFloatingToolbar'), 'detachDesktopToolbar')
            }
          }
        } else {
          this.ToolEntry(t('settings.extensions.settings'), 'settings')
          this.ToolEntry(t('app.menu.guide'), 'guide')
          this.ToolEntry(t('settings.common.checkUpdate'), 'update')
          this.ToolEntry(t('settings.about.changelog.title'), 'changelog')
          this.ToolEntry(this.renderHudOpen ? t('app.menu.closeRenderDiagnostics') : t('app.menu.renderDiagnostics'), 'renderHud')
        }
      }.width('100%').padding(10)
    }.layoutWeight(1).width('100%').height('100%').align(Alignment.TopStart).scrollBar(BarState.Auto)
  }

  @Builder
  ToolEntry(label: string, id: string) {
    Row({ space: 8 }) {
      ToolbarGlyph({
        symbol: symbolForTool(id),
        iconSize: 20,
        color: themeTokens(this.dark).textSecondary,
        codepoint: fluentCodepointForTool(id),
        regular: this.settings.appearance.isIconRegularStyle,
        useIconFont: this.iconFontReady
      })
      Text(label)
        .fontSize(14)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
        .textAlign(TextAlign.Start)
    }
    .width('100%')
    .constraintSize({ minHeight: 48 })
    .padding({ left: 10, right: 10, top: 8, bottom: 8 })
    .borderRadius(8)
    .focusable(true).accessibilityGroup(true)
    .enabled(this.toolAvailable(id)).opacity(this.toolAvailable(id) ? 1 : 0.4)
    .accessibilityText(label)
    .hoverEffect(HoverEffect.Highlight)
    .onClick(() => {
      this.toolsOpen = false;
      this.handleAction(id);
    })
  }

  @Builder
  ToolSection(title: string) {
    Row() {
      Text(title)
        .fontSize(12)
        .fontWeight(FontWeight.Medium)
        .fontColor(this.dark ? '#B8FFFFFF' : '#99000000')
        .layoutWeight(1)
      Divider()
        .layoutWeight(1)
        .strokeWidth(1)
        .color(this.dark ? '#24FFFFFF' : '#18000000')
    }
    .width('100%')
    .padding({ left: 8, right: 8, top: 8, bottom: 1 })
  }

  private selectSettingsPage(page: SettingsPage): void {
    this.settingsRevealRequest++;
    this.settingsFocusItem = '';
    if (this.settingsCategoryOpen || this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH) {
      this.settingsScroller.scrollEdge(Edge.Top);
    }
    if (page === SettingsPage.Storage) this.refreshStorageCounts();
    if (page === SettingsPage.Extensions) void this.refreshEasyTierNetworks();
    if (page === SettingsPage.Writing) {
      this.writingSection = 0;
      this.settingsBrush = InkBrush.Pen;
      this.writingPreview = null;
      this.handwritingPreview = null;
    }
    this.settingsPage = page;
    this.settingsCategoryOpen = true;
    this.settingsSearching = false;
    this.settingsQuery = '';
  }

  private closeSettingsPage(): void {
    this.settingsRevealRequest++;
    this.settingsFocusItem = '';
    if (this.settingsSearching) {
      this.settingsSearching = false;
      this.settingsQuery = '';
    } else if (this.windowWidth < SETTINGS_WIDE_MIN_WIDTH && this.settingsCategoryOpen) {
      this.settingsCategoryOpen = false;
    } else {
      this.settingsOpen = false;
    }
  }

  private settingsItemTitle(key: string): string {
    if (key === 'settings.archive.retentionDays.title') {
      return t(key, this.settings.automation.autoDelSavedFilesDaysThreshold);
    }
    if (key === 'settings.storage.library.title') return t(key, this.storedBoardCount, this.storedHistoryCount);
    if (key === 'settings.appearance.toolbar.desktop' && !is2in1()) return t('settings.appearance.toolbar.floating');
    return t(key);
  }

  private matchingSettings(): SettingsSearchItem[] {
    return findSettingsItems(this.settingsQuery, (key: string) => this.settingsItemTitle(key),
      (capability: string): boolean => {
        if (capability === 'desktopToolbar') return is2in1() || supportsTabletToolbar();
        if (capability === 'desktopExit') return is2in1();
        return true;
      }, this.extensionSearchItems()).map((item: SettingsSearchItem): SettingsSearchItem => {
        const prerequisite = settingsPrerequisite(item.id, typeof this.settings.canvas.highlighterWidth === 'number',
          this.settings.inkToShape.AutoAlign);
        return prerequisite === undefined ? item : { id: item.id, page: item.page, titleKey: item.titleKey,
          section: item.section, sectionKey: item.sectionKey, capability: item.capability, chord: item.chord,
          prerequisite: prerequisite };
      });
  }

  private extensionSearchItems(): SettingsSearchItem[] {
    const keys = MobilePlugins.all().map((plugin: MobilePlugin): string => plugin.nameKey);
    keys.push('app.module.interactionHints', 'app.menu.formulaPlot', 'settings.classroom.cloudBoard.title',
      'app.presentation.cloudWatch', 'app.presentation.cloudPublish', 'settings.classroom.inkCast.enabled.title');
    if (is2in1()) keys.push('settings.classroom.webAnnotation.title', 'app.module.mcp');
    if (this.installedVisualizer === null) {
      keys.push('app.extensions.mobileInstallBundled', 'app.extensions.mobileInstallLocal');
    } else {
      keys.push('app.extensions.mobileRemovePackage');
    }
    keys.push('settings.extensions.check');
    if (this.installedVisualizer === null || visualizerPackageIsNewer(VisualizerRelease.version, this.installedVisualizer.manifest.version)) {
      keys.push('app.extensions.mobileInstallOnline');
    }
    return keys.map((titleKey: string): SettingsSearchItem => {
      let sectionKey = 'settings.extensions.section.native';
      if (titleKey === 'app.extensions.mobileInstallOnline' || titleKey === 'settings.extensions.check') {
        sectionKey = 'settings.extensions.section.repository';
      } else if (titleKey === 'app.extensions.mobileInstallBundled' || titleKey === 'app.extensions.mobileInstallLocal') {
        sectionKey = 'settings.extensions.section.available';
      } else if (titleKey === 'modules.other.visualizer.module.name' || titleKey === 'app.extensions.mobileRemovePackage') {
        if (this.installedVisualizer === null) sectionKey = 'settings.extensions.section.available';
        else if (this.installedVisualizer.source === VisualizerPackageSource.Local) sectionKey = 'settings.extensions.section.external';
      }
      return { id: settingItemId(titleKey), page: SettingsPage.Extensions, titleKey, section: 0, sectionKey };
    });
  }

  private focusSetting(item: SettingsSearchItem): void {
    this.getUIContext().getFocusController().clearFocus();
    this.selectSettingsPage(item.page);
    if (item.page === SettingsPage.Writing) {
      this.writingSection = item.section;
      this.settingsBrush = settingsWritingBrush(item.titleKey);
    }
    const prerequisite = item.prerequisite;
    this.settingsFocusItem = prerequisite === undefined ? item.id : settingItemId(prerequisite.titleKey);
    const request = ++this.settingsRevealRequest;
    setTimeout(() => this.scrollToSetting(request, 0), 32);
    if (prerequisite !== undefined) promptAction.showToast({
      message: t(settingsPrerequisiteKey(prerequisite.enable), this.settingsItemTitle(prerequisite.titleKey))
    });
  }

  private scrollToSetting(request: number, attempt: number): void {
    if (!this.settingsOpen || this.settingsRevealRequest !== request || !this.settingsFocusItem) return;
    if (attempt > 0) {
      try {
        const current = this.settingsScroller.currentOffset().yOffset;
        const row = this.settingsRows.get(this.settingsFocusItem);
        if (row !== undefined && this.settingsViewportHeight > 0) {
          const top = row[0] - current - this.settingsViewportTop;
          const offset = settingsRevealOffset(current, top, row[1], this.settingsViewportHeight);
          if (offset === undefined || Math.abs(offset - current) < 0.5) return;
          this.settingsScroller.scrollTo({ xOffset: 0, yOffset: offset, animation: false });
        }
      } catch {}
    }
    if (attempt < 7) setTimeout(() => this.scrollToSetting(request, attempt + 1), 25);
  }

  private recordSettingsViewport(area: Area): void {
    const y = Number.parseFloat(area.globalPosition.y?.toString() ?? '');
    const height = Number.parseFloat(area.height.toString());
    if (!Number.isFinite(y) || !Number.isFinite(height) || height <= 0) return;
    this.settingsViewportTop = y;
    this.settingsViewportHeight = height;
  }

  private recordSettingsRow(id: string, area: Area): void {
    const y = Number.parseFloat(area.globalPosition.y?.toString() ?? '');
    const height = Number.parseFloat(area.height.toString());
    if (!Number.isFinite(y) || !Number.isFinite(height) || height <= 0) return;
    try {
      this.settingsRows.set(id, [y + this.settingsScroller.currentOffset().yOffset, height]);
    } catch {}
  }

  private settingBorder(key: string): number {
    return this.settingsFocusItem === settingItemId(key) ? 2 : 0;
  }

  onPageHide(): void {
    this.controller.CancelAdvancedSelection(false);
    this.stopBoardShapeHold();
    this.controller.CancelHeldRecognition();
    this.closeMobilePalmCalibration();
    this.controller.ResetCalibratedPalm();
    this.pdfPanPoints.clear();
    this.controller.ResetBoardViewportPinch();
    this.ctrlHeld = false;
    this.shiftHeld = false;
    if (this.visualizerDownloading) this.cancelVisualizerInstall();
    if (this.boardFileBusy && this.openingDocumentName) this.openingDocumentCancelled = true;
    this.controller.CancelSmartScriptWork();
    this.controller.CancelRegionSelection();
    this.selectionModeOpen = false;
    this.boardPdfTiles.reset();
    if (this.boardPdfWorkBusy && this.mode === 'courseware' && this.pdfImportProgress) this.cancelPdfImport();
    this.smartScriptRepaintOnShow = this.smartScriptFrameTimer >= 0 || this.controller.SmartScriptMorphs.active;
    this.stopSmartScriptPaint();
    this.stopDocumentScroll();
    this.finishDecision(false);
    this.inkCastForeground.setVisible(false);
    if (this.cloudWatchOpen) this.cloudViewerNavigation.suspend();
    if (this.cloudScreenOpen) this.stopCloudScreen();
    this.scanBackground = true;
    this.flushCoursewareCheckpoint();
    const player = this.pptAudioPlayer;
    if (player !== null && this.pptAudioState === PPT_AUDIO_PLAYING) void player.pause().catch(() => {});
    if (this.pptMediaPath && !this.pptAudioState) {
      try { this.pptVideo.pause(); } catch {}
    }
    this.videoControllers.forEach((controller: VideoController, key: string) => {
      if (this.videoPlaying.get(key) === true) {
        this.videoPlaying.set(key, false);
        try { controller.pause(); } catch {}
      }
    });
  }

  onPageShow(): void {
    this.refreshSystemMotionPreference();
    this.inkCastForeground.setVisible(true);
    if (this.settingsOpen && this.settingsPage === SettingsPage.Extensions) void this.refreshEasyTierNetworks();
    this.scanBackground = false;
    if (this.boardOpen) this.refreshScene();
    if (this.smartScriptRepaintOnShow) {
      this.smartScriptRepaintOnShow = false;
      this.refreshScene();
    }
    if (this.checkpointNoticePending) {
      this.checkpointNoticePending = false;
      this.coursewareRecoveryWarning = false;
      this.notifyRecoveryFailure();
    }
    this.scheduleCoursewareCheckpoint();
    this.incomingChanged();
  }

  private canReceiveDocument(): boolean {
    return this.storage !== null && !this.scanBackground && !this.coursewareBusy && !this.presentationWindowChanging &&
      !this.coursewarePasswordOpen && !this.pdfExportBusy && !this.pdfOrganizerOpen && !this.shareBusy &&
      !this.scanOpen && !this.assistantOpen && !this.assistantAttachBusy && !this.libraryOpen && !this.cloudOpen &&
      !this.boardFileBusy && !this.desktopToolbarStarting && !this.presentationFullscreen && !this.boardNavigatorOpen &&
      !this.pdfSearchOpen && !this.overlayBlocksInk();
  }

  private workspaceHasContent(): boolean {
    if (this.mode === 'courseware' || this.desktopToolbarOpen || this.controller.HasSelection ||
      this.controller.History.CanUndo || this.controller.History.CanRedo || this.annotateDocument.Count > 0 ||
      this.controller.Document.Count > 0 || (this.sideBoard === null && this.boardArchive?.SideJson)) return true;
    const boards: BoardDocument[] = [this.mainBoard];
    if (this.sideBoard !== null) boards.push(this.sideBoard);
    for (const board of boards) {
      if (board.PageCount > 1 || board.Current.HasContent || board.Current.History.CanUndo ||
        board.Current.History.CanRedo) return true;
    }
    return false;
  }

  private writingInProgress(): boolean {
    return this.controller.ActiveStroke !== null || this.controller.IsViewManipulating || this.controller.IsLassoErasing ||
      this.controller.PreviewStrokes !== null || this.controller.RegionSelectionActive ||
      this.lassoActive || this.dragAsset !== null || this.formulaPointer >= 0 || this.barPointerId >= 0;
  }

  private incomingChanged(): void {
    // AppStorage may have been populated before the UI and WebView were attached.
    if (this.incomingCourseware) setTimeout(() => this.receiveDocument(false), 0);
  }

  private receiveDocument(explicit: boolean): void {
    if (!this.incomingCourseware || this.scanBackground || this.storage === null) return;
    const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
    if (!context) return;
    const incoming = pendingDocument(this.incomingCourseware, context.abilityInfo.bundleName);
    if (incoming === null) {
      this.incomingCourseware = '';
      promptAction.showToast({ message: t('dialogs.toast.chooseCoursewareType') });
      return;
    }
    if (!this.canReceiveDocument() || this.writingInProgress()) return;
    if (incoming.format === 'enb') {
      this.incomingCourseware = '';
      void this.openIncomingEnb(incoming);
      return;
    }
    if (!explicit && this.workspaceHasContent()) return;
    this.incomingCourseware = '';
    if (this.desktopToolbarOpen) desktopToolbar.close();
    this.mobileSheet = '';
    this.mobileParents = [];
    this.boardNavigatorOpen = false;
    void this.openCourseware(false, incoming);
  }

  onBackPress(): boolean {
    if (this.cloudScreenOpen) { this.stopCloudScreen(); return true; }
    if (this.yesNoOpen) { this.finishDecision(false); return true; }
    if (this.openingDocumentName) {
      this.openingDocumentCancelled = true;
      this.openingDocumentName = '';
      return true;
    }
    if (this.incomingCourseware && this.canReceiveDocument()) { this.incomingCourseware = ''; return true; }
    if (this.assistantPicture) { this.dismissAssistantPicture(false); return true; }
    if (this.assistantAttachBusy) { this.abortAssistantStream(); return true; }
    if (this.pdfImportProgress.length > 0) {
      this.cancelPdfImport();
      return true;
    }
    if (this.aiSnapOpen) { this.aiSnapOpen = false; return true; }
    if (this.aiNotesOpen) { this.aiNotesOpen = false; return true; }
    if (this.aiNotesGenerating) return true;
    if (this.aiResultOpen) { this.aiResultOpen = false; return true; }
    if (this.aiCaptureOpen) { if (!this.aiScanning) this.aiCaptureOpen = false; return true; }
    if (this.webAnnotationOpen) { this.webAnnotationOpen = false; return true; }
    if (this.visualizerInstallerOpen) { this.closeVisualizerInstaller(); return true; }
    if (this.scanOpen) { this.scanBack++; return true; }
    if (this.cloudWatchOpen) {
      if (!this.cloudViewerNavigation.back()) this.cloudWatchOpen = false;
      return true;
    }
    if (this.physicsPairingVisible || this.physicsCloudOpen) { this.stopLabPairing(true); return true; }
    if (this.physicsLabOpen) { this.physicsNavigation.back(); return true; }
    if (this.constructionOpen) { if (!this.coursewareBusy) this.constructionOpen = false; return true; }
    if (this.changelogOpen) { this.changelogOpen = false; return true; }
    if (this.updateOpen) { this.updateOpen = false; return true; }
    if (this.palmCalibrationOpen) { this.closeMobilePalmCalibration(); return true; }
    if (this.calibrationOpen) { this.calibrationOpen = false; this.calibrationSamples = []; return true; }
    if (this.guideOpen) { this.guideOpen = false; return true; }
    if (this.replayOpen) { this.closeReplay(); return true; }
    if (this.windowFollowOpen) { this.windowFollowOpen = false; this.windowFollowPresentation = null; return true; }
    if (this.countdownOpen) {
      if (this.countdownFullscreen) this.countdownFullscreen = false;
      else { this.countdownOpen = false; this.stopCountdownTimer(); }
      return true;
    }
    if (this.mcpOpen) { this.mcpOpen = false; return true; }
    if (this.mobileSheet) { this.leaveMobileSheet(); return true; }
    if (this.cloudOpen) {
      if (!this.cloudBusy) this.closeBoardCloud();
      return true;
    }
    if (this.toolPresetOpen) { this.toolPresetOpen = false; return true; }
    if (this.libraryOpen) {
      if (this.libraryBusy) return true;
      if (this.libraryNaming) this.libraryNaming = false;
      else this.libraryOpen = false;
      return true;
    }
    if (this.inkCastPanelOpen) {
      this.inkCastForeground.stop();
      this.inkCastPanelOpen = false;
      return true;
    }
    if (this.classroomPanel.length > 0) { this.classroomPanel = ''; return true; }
    if (this.lotteryOpen) { this.closeLottery(); return true; }
    if (this.formulaOpen) { this.closeFormulaEditor(); return true; }
    if (this.plotOpen) { this.plotOpen = false; return true; }
    if (this.pptMediaListOpen) { this.pptMediaListOpen = false; return true; }
    if (this.pptMediaPath.length) { this.closePresentationMedia(); return true; }
    if (this.officeNotesOpen) { this.officeNotesOpen = false; return true; }
    if (this.coursewarePasswordOpen) {
      if (!this.coursewareBusy) this.cancelCoursewarePassword();
      return true;
    }
    if (this.assistantLibraryOpen) {
      if (!this.assistantAttachBusy && !this.assistantProfileBusy) this.assistantLibraryOpen = false;
      return true;
    }
    if (this.settingsOpen) {
      this.closeSettingsPage();
      return true;
    }
    if (this.assistantOpen) {
      this.closeAssistant();
      return true;
    }
    if (this.wordEditorOpen) {
      void this.leaveWordEditor(this.wordIndex < 0);
      return true;
    }
    if (this.pdfOrganizerOpen) {
      if (this.pdfImportProgress) this.cancelPdfImport();
      else if (!this.pdfExportBusy) this.pdfOrganizerBack++;
      return true;
    }
    if (this.pdfSearchOpen) {
      this.closePdfSearch();
      return true;
    }
    if (this.officeTextOpen || this.officeSlidesOpen) {
      this.officeTextOpen = false;
      this.officeSlidesOpen = false;
      this.releaseOfficeSlideThumbnails();
      return true;
    }
    if (this.toolsOpen) { this.toolsOpen = false; return true; }
    if (this.shapeOpen) {
      if (this.shapePolygons) this.shapePolygons = false;
      else if (this.shapeLibrary) this.shapeLibrary = false;
      else this.shapeOpen = false;
      return true;
    }
    if (this.paletteOpen) { this.paletteOpen = false; return true; }
    if (this.selectionModeOpen) { this.selectionModeOpen = false; return true; }
    if (this.boardNavigatorOpen) { this.boardNavigatorOpen = false; return true; }
    if (this.controller.CancelAdvancedSelection()) return true;
    if (this.selectionBarPage !== '') {
      this.selectionBarPage = parentSelectionPage(this.selectionBarPage, this.selectionBarParent);
      return true;
    }
    if (this.controller.SetMultiSelect(false)) return true;
    if (this.controller.CancelSelectionInteraction()) return true;
    if (this.selectionToolbarOpen) { this.controller.ClearSelection(); return true; }
    if (this.controller.Tool === InkTool.Shape && this.selectedId === 'shapes') {
      if (!this.writingInProgress()) {
        this.controller.CancelShapePreview();
        this.handleAction('pen');
      }
      return true;
    }
    if (this.presentationFullscreen) {
      void this.togglePresentationFullscreen();
      return true;
    }
    if (this.writingFocus || this.writingActions || this.writingPages) {
      if (this.writingLayout()) {
        this.writingCommand(this.writingFocus ? 'focus' : this.writingActions ? 'viewTools' : 'rail');
        return true;
      }
    }
    if (this.boardOpen) {
      if (this.boardFileBusy || this.shareBusy || this.writingInProgress()) return true;
      if (this.sideBoardOpen) this.toggleSideBoard();
      else this.exitBoard();
      return true;
    }
    if (this.showStart()) { this.startDismissed = true; return true; }
    if (this.mode !== 'courseware') return false;
    this.exitCourseware();
    return true;
  }

  @Builder
  SettingsSidebar() {
    Column({ space: 6 }) {
      if (this.settingsSearching) {
        Row({ space: 4 }) {
          TextInput({ placeholder: t('settings.search.placeholder'), text: this.settingsQuery })
            .id('settingsQuery').layoutWeight(1).height(46).fontSize(14).defaultFocus(true)
            .caretStyle({ width: 2, color: themeTokens(this.dark).accent })
            .fontColor(themeTokens(this.dark).textPrimary).placeholderColor(themeTokens(this.dark).textSecondary)
            .backgroundColor(themeTokens(this.dark).surfaceAlt)
            .border({ width: 1, radius: 7, color: themeTokens(this.dark).accent })
            .cancelButton({ style: CancelButtonStyle.INPUT })
            .accessibilityText(t('settings.search.placeholder'))
            .onAppear(() => { this.getUIContext().getFocusController().requestFocus('settingsQuery'); })
            .onChange((value: string) => { this.settingsQuery = value; })
            .onSubmit(() => {
              const first = this.matchingSettings()[0];
              if (first !== undefined) this.focusSetting(first);
            })
        }.width('100%').height(48)
      } else {
        Button({ type: ButtonType.Normal }) {
          Row({ space: 10 }) {
            IconGlyph({ symbol: '', fallback: '', size: 19, color: themeTokens(this.dark).textSecondary,
              enabled: false, fluentCodepoint: WindowsGlyph.Search, regular: this.settings.appearance.isIconRegularStyle,
              useIconFont: this.iconFontReady })
            Text(t('settings.search.placeholder')).fontSize(14).layoutWeight(1)
              .fontColor(themeTokens(this.dark).textSecondary).maxLines(2)
          }.width('100%')
        }.width('100%').height(48).padding({ left: 14, right: 8 }).backgroundColor(themeTokens(this.dark).surfaceAlt)
          .border({ width: 1, radius: 8, color: themeTokens(this.dark).stroke })
          .accessibilityText(t('settings.search.placeholder')).onClick(() => { this.settingsSearching = true; })
      }
      Column() {
        if (this.settingsSearching && this.matchingSettings().length > 0) {
          SettingsSearchResults({ dark: this.dark, items: this.matchingSettings(),
            label: (key: string) => this.settingsItemTitle(key), onSelect: (item: SettingsSearchItem) => this.focusSetting(item) })
        } else {
          SettingsNavigation({ page: this.settingsPage, query: this.settingsQuery, dark: this.dark,
            compact: this.windowWidth < SETTINGS_WIDE_MIN_WIDTH,
            useIconFont: this.iconFontReady, regular: this.settings.appearance.isIconRegularStyle,
            onSelect: (page: SettingsPage) => this.selectSettingsPage(page) })
        }
      }
      .layoutWeight(1)
    }
    .height('100%')
    .padding({ left: 12, right: 12, top: 12 })
  }

  @Builder
  SettingsContent() {
    Column() {
      if (this.settingsPage === SettingsPage.Writing) {
        Column({ space: 6 }) {
          if (this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH && !this.shortWritingSettings().compact) {
            Text(settingsPageTitle(this.settingsPage)).fontSize(23).fontWeight(FontWeight.Medium)
              .fontColor(themeTokens(this.dark).textPrimary).width('100%')
          }
          this.WritingSectionPicker()
          if (this.writingSection === 1 && !this.shortWritingSettings().compact) {
            this.PenDynamicsHeader()
          }
        }.width('100%').constraintSize({ maxWidth: 780 }).padding({ left: 18, right: 18,
          top: this.shortWritingSettings().compact ? 4 : 12, bottom: this.shortWritingSettings().compact ? 4 : 6 })
      }
      if (this.settingsPage === SettingsPage.Writing && this.writingSection === 2 && this.shortWritingSettings().previewWidth > 0) {
        this.SettingsSmartScriptSplit()
      } else {
        this.SettingsScrollContent()
      }
    }.width('100%').height('100%')
  }

  @Builder
  private SettingsScrollContent() {
    Scroll(this.settingsScroller) {
      Column({ space: 5 }) {
        if (this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH && this.settingsPage !== SettingsPage.Writing) {
          Text(settingsPageTitle(this.settingsPage)).fontSize(23).fontWeight(FontWeight.Medium)
            .fontColor(themeTokens(this.dark).textPrimary).margin({ bottom: 6 })
        }
        if (this.settingsPage === SettingsPage.General) {
          this.SettingsStartup()
        } else if (this.settingsPage === SettingsPage.Writing) {
          this.SettingsWriting()
        } else if (this.settingsPage === SettingsPage.Canvas) {
          this.SettingsCanvas()
          this.SettingsInkToShape()
        } else if (this.settingsPage === SettingsPage.Touch) {
          this.SettingsGesture()
          this.SettingsAdvanced()
        } else if (this.settingsPage === SettingsPage.Appearance) {
          this.SettingsAppearance()
        } else if (this.settingsPage === SettingsPage.Shortcuts) {
          this.SettingsShortcuts()
        } else if (this.settingsPage === SettingsPage.Presentation) {
          this.SettingsBehavior()
        } else if (this.settingsPage === SettingsPage.Lottery) {
          this.SettingsRand()
        } else if (this.settingsPage === SettingsPage.Extensions) {
          this.SettingsExtensions()
        } else if (this.settingsPage === SettingsPage.Backup) {
          this.SettingsAutomation()
        } else if (this.settingsPage === SettingsPage.Storage) {
          this.SettingsStorage()
        } else {
          this.SettingsAbout()
        }
      }.width('100%').constraintSize({ maxWidth: 780 })
        .padding({ left: 18, right: 18, top: this.settingsPage === SettingsPage.Writing ? 0 : 16, bottom: 20 })
        .alignItems(HorizontalAlign.Start)
    }.width('100%').layoutWeight(1).align(Alignment.Top).scrollBar(BarState.Auto).id('settings-content-scroll')
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsViewport(area))
  }

  @Builder
  SettingsWorkspace() {
    Column() {
      Row({ space: 8 }) {
        this.DocumentIcon(() => this.windowWidth < SETTINGS_WIDE_MIN_WIDTH && this.settingsCategoryOpen ?
          t('app.settings.backToCategories') : t('dialogs.common.back'), WindowsGlyph.Back,
          () => true, () => { this.onBackPress(); })
        Text(this.windowWidth < SETTINGS_WIDE_MIN_WIDTH && this.settingsCategoryOpen ?
          settingsPageTitle(this.settingsPage) : t('settings.window.title'))
          .fontSize(19).fontWeight(FontWeight.Medium).fontColor(themeTokens(this.dark).textPrimary)
          .layoutWeight(1).maxLines(2).textOverflow({ overflow: TextOverflow.Ellipsis })
      }
      .width('100%')
      .backgroundColor(themeTokens(this.dark).surfaceAlt)
      .padding({ left: 6,
        right: 8, top: 6, bottom: 6 })
      Divider().color(themeTokens(this.dark).stroke)
      Row() {
        if (this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH) {
          Column() { this.SettingsSidebar() }
            .width(this.windowWidth >= 1000 ? 260 : 226)
            .height('100%')
            .backgroundColor(themeTokens(this.dark).surfaceAlt)
          Divider().vertical(true).width(1).height('100%').color(themeTokens(this.dark).stroke)
          Column() { this.SettingsContent() }.layoutWeight(1).height('100%')
        } else if (this.settingsCategoryOpen && !this.settingsSearching) {
          this.SettingsContent()
        } else {
          this.SettingsSidebar()
        }
      }
      .width('100%')
      .layoutWeight(1)
    }
    .width(this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH ? '94%' : '100%')
    .height(this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH ? '88%' : '100%')
    .constraintSize({ maxWidth: 1080, maxHeight: this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH ? 780 : '100%' })
    .backgroundColor(themeTokens(this.dark).surface)
    .borderRadius(this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH ? 14 : 0)
    .clip(true)
    .transition(panelTransition(this.isMotionReduced()))
  }

  // ---- Settings rows ---------------------------------------------------

  @Builder
  SettingSection(title: string) {
    Text(title)
      .fontSize(14)
      .fontWeight(FontWeight.Medium)
      .fontColor(this.dark ? '#FFDCE8FA' : '#FF25344B')
      .margin({ top: 12, bottom: 3 })
  }

  @Builder
  SettingToggle(key: string, isOn: () => boolean, onChanged: (value: boolean) => void) {
    Column() {
      SettingsSwitch({ dark: this.dark, label: this.settingsItemTitle(key), checked: isOn(), onChanged: onChanged })
    }.width('100%').id(settingControlId(settingItemId(key))).border({ width: this.settingBorder(key), radius: 8,
      color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId(key), area))
  }

  @Builder
  PenOffsetRow(label: string, value: () => number, onChanged: (value: number) => void) {
    Row({ space: 6 }) {
      Text(label)
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
      Button({ type: ButtonType.Normal }) {
        ToolbarGlyph({ codepoint: WindowsGlyph.Subtract, symbol: 'minus', iconSize: 20,
          color: themeTokens(this.dark).textPrimary, useIconFont: this.iconFontReady })
      }.width(44).height(44).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
        .accessibilityText(t('app.settings.decrease', label))
        .enabled(value() > -PEN_OFFSET_LIMIT)
        .onClick(() => { onChanged(value() - 0.5); })
      Text(value().toFixed(1))
        .width(38)
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
        .textAlign(TextAlign.Center)
      Button({ type: ButtonType.Normal }) {
        ToolbarGlyph({ codepoint: WindowsGlyph.Add, symbol: 'plus', iconSize: 20,
          color: themeTokens(this.dark).textPrimary, useIconFont: this.iconFontReady })
      }.width(44).height(44).padding(0).backgroundColor(themeTokens(this.dark).surfaceAlt)
        .accessibilityText(t('app.settings.increase', label))
        .enabled(value() < PEN_OFFSET_LIMIT)
        .onClick(() => { onChanged(value() + 0.5); })
    }
    .width(240)
  }

  @Builder
  SettingSlider(key: string, value: () => number, min: number, max: number, step: number,
    onChanged: (value: number) => void, unit: string = '', onPreview?: (value: number) => void) {
    Column() {
      Row({ space: 12 }) {
        Text(this.settingsItemTitle(key)).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
        Text((step < 1 ? value().toFixed(2) : Math.round(value()).toString()) + unit)
          .fontSize(14).fontColor(themeTokens(this.dark).accent).fontWeight(FontWeight.Medium)
      }.width('100%')
      Slider({ value: value(), min: min, max: max, step: step })
        .width('100%').height(44).trackThickness(4)
        .trackColor(this.dark ? '#40FFFFFF' : '#28000000').selectedColor(themeTokens(this.dark).accent)
        .blockColor(themeTokens(this.dark).accent).blockSize({ width: 16, height: 16 })
        .accessibilityText(this.settingsItemTitle(key))
        .onChange((v: number, mode: SliderChangeMode) => {
          if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) onChanged(v);
          else onPreview?.(v);
        })
    }.width('100%').padding({ left: 14, right: 14, top: 12 })
      .borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .id(settingControlId(settingItemId(key))).border({ width: this.settingBorder(key), radius: 8,
        color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId(key), area))
  }

  @Builder
  SettingOptions(key: string, options: string[], selected: () => number, onPick: (index: number) => void) {
    Column() {
      SettingsChoice({ dark: this.dark, label: this.settingsItemTitle(key), options: options, selected: selected(),
        onPick: onPick, useIconFont: this.iconFontReady })
    }.width('100%').id(settingControlId(settingItemId(key))).border({ width: this.settingBorder(key), radius: 8,
      color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId(key), area))
  }

  @Builder
  SettingButton(key: string, buttonLabel: string, onTap: () => void, enabled: () => boolean = () => true) {
    Row({ space: 12 }) {
      Text(this.settingsItemTitle(key)).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
      Button({ type: ButtonType.Normal }) {
        Text(buttonLabel).fontSize(14).textAlign(TextAlign.Center).fontColor(themeTokens(this.dark).accent)
      }.padding({ left: 12, right: 12, top: 6, bottom: 6 }).backgroundColor(themeTokens(this.dark).accentSoft)
        .borderRadius(7).enabled(enabled()).constraintSize({ minWidth: 68, minHeight: 44, maxWidth: '53%' })
        .accessibilityText(buttonLabel).onClick(onTap)
    }.width('100%').constraintSize({ minHeight: 54 })
      .padding({ left: 14, right: 8, top: 5, bottom: 5 })
      .borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .id(settingControlId(settingItemId(key))).border({ width: this.settingBorder(key), radius: 8,
        color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId(key), area))
  }

  @Builder
  private SettingsShortcuts() {
    ForEach([0, 1, 2], (section: number) => {
      this.SettingSection(t(section === 0 ? 'settings.shortcuts.section.edit' :
        section === 1 ? 'settings.shortcuts.section.window' : 'settings.nav.presentation'))
      ForEach(mobileShortcutItems.filter((item: SettingsSearchItem) => item.section === section),
        (item: SettingsSearchItem) => {
          Row({ space: 12 }) {
            Text(t(item.titleKey)).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
            Text(item.chord ?? '').textAlign(TextAlign.End).fontSize(13).fontFamily('monospace')
              .fontColor(themeTokens(this.dark).accent).constraintSize({ maxWidth: '48%' })
          }.width('100%').constraintSize({ minHeight: 48 }).padding(12).borderRadius(8)
            .backgroundColor(themeTokens(this.dark).surfaceAlt).id(settingControlId(item.id))
            .border({ width: this.settingsFocusItem === item.id ? 2 : 0, radius: 8, color: themeTokens(this.dark).accent })
            .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(item.id, area))
        }, (item: SettingsSearchItem) => item.id)
    }, (section: number) => section.toString())
  }

  @Builder
  SettingInfo(note: () => string) {
    Text(note())
      .fontSize(12)
      .fontColor(this.dark ? '#A8FFFFFF' : '#9E000000')
      .width('100%')
  }

  @Builder
  SettingsStartup() {
    this.SettingSection(t('settings.general.section.startup'))
    this.SettingToggle('settings.general.foldAtStartup.title', () => this.settings.startup.isFoldAtStartup, (v: boolean) => {
      this.settings.startup.isFoldAtStartup = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.general.confirmExit.title', () => this.settings.advanced.isSecondConfimeWhenShutdownApp, (v: boolean) => {
      this.settings.advanced.isSecondConfimeWhenShutdownApp = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.general.section.appManagement'))
    this.SettingButton('settings.general.resetRecommended.title', t('dialogs.common.reset'), () => { void this.resetSettingsFromPanel(); })
    this.SettingButton('settings.general.endSession.title', t('settings.general.exitSession.action'), () => {
      this.settingsOpen = false;
      this.requestExit();
    })
  }

  @Builder
  SettingsCanvas() {
    this.SettingSection(t('settings.canvas.section.board'))
    this.SettingToggle('settings.canvas.compress.title', () => this.settings.canvas.isCompressPicturesUploaded, (v: boolean) => {
      this.settings.canvas.isCompressPicturesUploaded = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.hideInk.title', () => this.settings.canvas.hideStrokeWhenSelecting, (v: boolean) => {
      this.settings.canvas.hideStrokeWhenSelecting = v;
      this.touchSettings();
      this.refreshScene();
    })
    this.SettingToggle('settings.canvas.smoothInk.title', () => this.inkSmoothEnabled, (value: boolean) => {
      this.inkSmoothEnabled = value;
      this.persistUiPrefs();
      this.refreshScene();
    })
    this.SettingToggle('settings.canvas.whiteboard.title', () => this.settings.canvas.usingWhiteboard, (v: boolean) => {
      this.settings.canvas.usingWhiteboard = v;
      this.board.Background = v ? BoardBackground.White : BoardBackground.Black;
      if (this.boardOpen) this.setBoardPaper(this.board.Background);
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.autoClear.title', () => this.settings.automation.isAutoClearWhenExitingWritingMode, (v: boolean) => {
      this.settings.automation.isAutoClearWhenExitingWritingMode = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.canvas.section.selection'))
    this.SettingToggle('settings.canvas.fullRegion.title', () => this.selectFullyEnclosed, (value: boolean) => {
      this.selectFullyEnclosed = value;
      this.controller.RequireFullRegionSelection = value;
      this.settings.canvas.requireFullRegionSelection = value;
      this.touchSettings();
    })
  }

  private paintSample(ctx: CanvasRenderingContext2D, stroke: InkStroke): void {
    stroke.InkWash = this.settings.canvas.InkWash;
    CanvasInkRenderer.drawCommands(ctx, [sceneCommandForStroke(stroke)]);
  }

  private writingSectionLabels(): string[] {
    return [t('settings.writing.section.pen'), t('settings.writing.section.dynamics'),
      t('settings.writing.smartScript.title'), t('settings.writing.section.eraser')];
  }

  private shortWritingSettings(): ShortWritingSettingsLayout {
    return shortWritingSettingsLayout(this.windowWidth, this.windowHeight, this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH);
  }

  private smartScriptStrengthLabels(): string[] {
    return [t('settings.writing.smartScript.off'), t('settings.writing.smartScript.subtle'),
      t('settings.writing.smartScript.balanced'), t('settings.writing.smartScript.strong')];
  }

  private setSmartScriptMode(mode: number): void {
    this.settings.canvas.smartScript = mode;
    this.saveSmartScriptSettings();
  }

  private smartScriptSample(): SmartScriptPreviewOptions {
    const canvas = this.settings.canvas;
    return {
      mode: this.controller.SmartScriptMode, characterSpacing: canvas.smartScriptCharacterSpacing ?? 1,
      lineSpacing: canvas.smartScriptLineSpacing ?? 1, straighten: canvas.smartScriptStraightenStrokes !== false,
      align: canvas.smartScriptAlignLines !== false, optimizeCjk: canvas.smartScriptOptimizeCjk !== false,
      style: this.controller.SmartScriptStyle
    };
  }

  private previewHandwritingSpacing(value: number, characters: boolean): void {
    const options = this.smartScriptSample();
    if (characters) options.characterSpacing = value / 100;
    else options.lineSpacing = value / 100;
    this.handwritingPreview = options;
  }

  private penDynamicsSample(): PenDynamicsPreviewOptions {
    const canvas = this.settings.canvas;
    return {
      style: this.taperIndex, width: Math.max(5, this.widthMenu * 0.85), nib: canvas.penNib,
      path: this.controller.CurrentAttributes.PathMode, curve: this.controller.CurrentAttributes.PressureCurve,
      minimum: canvas.pressureMinimum ?? 0, maximum: canvas.pressureMaximum ?? 1,
      sensitivity: canvas.pressureSensitivity ?? 1, hardware: canvas.UseHardwarePressure, tilt: canvas.UsePenTilt
    };
  }

  private previewPressure(profile: string, value: number): void {
    const options = this.penDynamicsSample();
    if (profile === 'minimum') options.minimum = value / 100;
    else if (profile === 'maximum') options.maximum = value / 100;
    else options.sensitivity = value / 100;
    this.writingPreview = options;
  }

  private resetPenDynamics(): void {
    const defaults = createDefaultSettings().canvas;
    const canvas = this.settings.canvas;
    canvas.UseHardwarePressure = defaults.UseHardwarePressure;
    canvas.UsePenTilt = defaults.UsePenTilt;
    canvas.strokePathMode = defaults.strokePathMode;
    canvas.pressureCurve = defaults.pressureCurve;
    canvas.pressureSensitivity = defaults.pressureSensitivity ?? null;
    canvas.pressureMinimum = defaults.pressureMinimum ?? null;
    canvas.pressureMaximum = defaults.pressureMaximum ?? null;
    canvas.RepairLiftHook = defaults.RepairLiftHook === true;
    this.controller.RepairLiftHook = canvas.RepairLiftHook;
    this.writingPreview = null;
    this.savePenDynamics();
  }

  @Builder
  private WritingSectionPicker() {
    WritingChoices({ dark: this.dark, active: this.writingSection, labels: this.writingSectionLabels(),
      columns: this.windowWidth >= 820 ? 4 : 2, compactHorizontal: this.shortWritingSettings().compact, onPick: (index: number) => {
        this.settingsScroller.scrollEdge(Edge.Top);
        this.writingPreview = null;
        this.handwritingPreview = null;
        this.writingSection = index;
      } })
  }

  @Builder
  SettingsWriting() {
    if (this.writingSection === 0) {
      InkBrushPicker({ dark: this.dark, useIconFont: this.iconFontReady, brush: this.settingsBrush,
        onPick: (brush: InkBrush) => {
          if (this.settingsBrush === brush) return;
          this.settingsRevealRequest++;
          this.settingsFocusItem = '';
          this.settingsBrush = brush;
          this.settingsScroller.scrollEdge(Edge.Top);
        } }).margin({ bottom: 5 })
      if (this.settingsBrush === InkBrush.InkWash) this.SettingsInkWash()
      else if (this.settingsBrush === InkBrush.Highlighter) this.SettingsHighlighter()
      else this.SettingsPenStyle()
    } else if (this.writingSection === 1) {
      if (this.shortWritingSettings().compact) { this.PenDynamicsHeader() }
      this.SettingsPenDynamics()
    } else if (this.writingSection === 2) {
      this.SettingsSmartScript()
    } else {
      this.SettingsEraser()
    }
  }

  @Builder
  private SettingsPenStyle() {
    Column({ space: 8 }) {
      Text(t('settings.writing.inkStyle.title')).fontSize(14).width('100%').fontColor(themeTokens(this.dark).textPrimary)
      PenStyleGrid({ current: regularInkStyle(this.settings.canvas), dark: this.dark, ordinaryOnly: true,
        paint: (ctx: CanvasRenderingContext2D, stroke: InkStroke) => this.paintSample(ctx, stroke),
        choose: (index: number) => this.changeRegularInkStyle(index)
      }).id(settingControlId('writing.inkStyle')).border({ width: this.settingBorder('settings.writing.inkStyle.title'),
          radius: 8, color: themeTokens(this.dark).accent })
          .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.inkStyle', area))
      PenNibRow({ dark: this.dark, penNib: this.settings.canvas.penNib, onNib: (i: number) => {
        this.settings.canvas.penNib = i;
        this.controller.CurrentAttributes.Nib = i;
        this.touchSettings();
      } }).id(settingControlId('writing.penNib')).border({ width: this.settingBorder('settings.writing.penNib.title'),
        radius: 8, color: themeTokens(this.dark).accent })
        .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.penNib', area))
    }.width('100%').padding(12).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
    this.SettingSlider('controls.boardPenPalette.penWidth', () => this.widthMenu, 1, 30, 1, (v: number) => {
      this.widthMenu = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingToggle('settings.writing.cursor.title', () => this.settings.canvas.isShowCursor, (value: boolean) => {
      this.settings.canvas.isShowCursor = value;
      if (!value) this.cursorVisible = false;
      this.touchSettings();
    })
    this.SettingsBrushColors(InkBrush.Pen, 'controls.colorPalette.penColors')
  }

  @Builder
  private PenDynamicsHeader() {
    Column({ space: 7 }) {
      Row({ space: 8 }) {
        Text(t('settings.writing.preview.title')).fontSize(14).layoutWeight(1)
          .fontColor(themeTokens(this.dark).textPrimary)
        Button(t('settings.shortcuts.dialog.restoreDefault'), { type: ButtonType.Normal }).fontSize(13)
          .fontColor(themeTokens(this.dark).accent).backgroundColor(themeTokens(this.dark).accentSoft)
          .constraintSize({ minHeight: 44, maxWidth: '58%' }).borderRadius(8).onClick(() => this.resetPenDynamics())
      }.width('100%')
      PenDynamicsPreview({ dark: this.dark, options: this.writingPreview ?? this.penDynamicsSample(),
        paint: (context: CanvasRenderingContext2D, stroke: InkStroke) => this.paintSample(context, stroke) })
    }.width('100%').padding(10).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
  }

  @Builder
  private SettingsPenDynamics() {
    WritingChoices({ dark: this.dark, label: t('settings.writing.pathMode.title'), columns: 3,
      labels: [t('settings.writing.pathMode.simple'), t('settings.writing.pathMode.curved'), t('settings.writing.pathMode.modeled')],
      active: this.settings.canvas.strokePathMode ?? 0, onPick: (mode: number) => {
        this.settings.canvas.strokePathMode = mode;
        this.savePenDynamics();
      } }).id(settingControlId('writing.pathMode')).border({ width: this.settingBorder('settings.writing.pathMode.title'),
        radius: 8, color: themeTokens(this.dark).accent })
        .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.pathMode', area))
    WritingChoices({ dark: this.dark, label: t('settings.writing.pressureCurve.title'), columns: this.windowWidth >= 350 ? 3 : 2,
      labels: [t('settings.writing.pressureCurve.linear'), t('settings.writing.pressureCurve.const'),
        t('settings.writing.pressureCurve.sqrt'), t('settings.writing.pressureCurve.cbrt'),
        t('settings.writing.pressureCurve.pow2'), t('settings.writing.pressureCurve.pow3')],
      active: this.settings.canvas.pressureCurve ?? 0, onPick: (curve: number) => {
        this.settings.canvas.pressureCurve = curve;
        this.savePenDynamics();
      } }).id(settingControlId('writing.pressureCurve')).border({
        width: this.settingBorder('settings.writing.pressureCurve.title'), radius: 8, color: themeTokens(this.dark).accent
      })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.pressureCurve', area))
    this.SettingToggle('settings.writing.hardwarePressure.title', () => this.settings.canvas.UseHardwarePressure, (v: boolean) => {
      this.settings.canvas.UseHardwarePressure = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.writing.penTilt.title', () => this.settings.canvas.UsePenTilt, (v: boolean) => {
      this.settings.canvas.UsePenTilt = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.writing.pressureSensitivity.title', () => (this.settings.canvas.pressureSensitivity ?? 1) * 100,
      50, 180, 5, (value: number) => {
        this.settings.canvas.pressureSensitivity = Math.abs(value - 100) < 0.5 ? null : value / 100;
        this.writingPreview = null;
        this.savePenDynamics();
      }, '%', (value: number) => this.previewPressure('sensitivity', value))
    this.SettingSlider('settings.writing.pressureMin.title', () => (this.settings.canvas.pressureMinimum ?? 0) * 100,
      0, 35, 5, (value: number) => {
        this.settings.canvas.pressureMinimum = value <= 0.5 ? null : value / 100;
        this.writingPreview = null;
        this.savePenDynamics();
      }, '%', (value: number) => this.previewPressure('minimum', value))
    this.SettingSlider('settings.writing.pressureMax.title', () => (this.settings.canvas.pressureMaximum ?? 1) * 100,
      60, 100, 5, (value: number) => {
        this.settings.canvas.pressureMaximum = value >= 99.5 ? null : value / 100;
        this.writingPreview = null;
        this.savePenDynamics();
      }, '%', (value: number) => this.previewPressure('maximum', value))
    this.SettingToggle('settings.writing.repairLift.title', () => this.settings.canvas.RepairLiftHook === true, (v: boolean) => {
      this.settings.canvas.RepairLiftHook = v;
      this.controller.RepairLiftHook = v;
      this.touchSettings();
    })
  }

  @Builder
  private SettingsSmartScript() {
    this.SmartScriptStrength(this.windowWidth >= 820 ? 4 : 2)
    this.SmartScriptPreviewPanel(142)
    this.SmartScriptStyles(this.windowWidth >= 820 ? 5 : 3)
    this.SettingInfo(() => t('settings.writing.smartScript.note'))
    this.SmartScriptAdjustments()
  }

  @Builder
  private SettingsSmartScriptSplit() {
    Row({ space: 8 }) {
      Column() {
        this.SmartScriptPreviewPanel(this.shortWritingSettings().previewHeight)
      }.width(this.shortWritingSettings().previewWidth)
      Scroll(this.settingsScroller) {
        Column({ space: 5 }) {
          this.SmartScriptStrength(2)
          this.SmartScriptStyles(2)
          this.SmartScriptAdjustments()
          this.SettingInfo(() => t('settings.writing.smartScript.note'))
        }.width('100%').padding({ bottom: 12, right: 3 })
      }.layoutWeight(1).height('100%').align(Alignment.Top).scrollBar(BarState.Auto).id('smart-script-content-scroll')
        .onAreaChange((_previous: Area, area: Area) => this.recordSettingsViewport(area))
    }.width('100%').constraintSize({ maxWidth: 780 }).layoutWeight(1).alignItems(VerticalAlign.Top)
      .padding({ left: 12, right: 12, bottom: 8 })
  }

  @Builder
  private SmartScriptStyles(columns: number) {
    WritingChoices({ dark: this.dark, active: this.settings.canvas.smartScriptStyle ?? SmartScriptStyle.Natural, columns,
      label: t('settings.writing.smartScript.style'), labels: [t('settings.writing.smartScript.styleNatural'),
        t('settings.writing.smartScript.stylePrint'), t('settings.writing.smartScript.styleRunning'),
        t('settings.writing.smartScript.styleSoftBrush'), t('settings.writing.smartScript.styleRounded')],
      onPick: (style: number) => {
        this.settings.canvas.smartScriptStyle = style;
        this.saveSmartScriptSettings();
      } }).id(settingControlId('writing.smartScript.style')).border({
      width: this.settingBorder('settings.writing.smartScript.style'), radius: 8, color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.smartScript.style', area))
  }

  @Builder
  private SmartScriptStrength(columns: number) {
    WritingChoices({ dark: this.dark, active: this.settings.canvas.smartScript ?? 0, columns,
      labels: this.smartScriptStrengthLabels(), onPick: (mode: number) => this.setSmartScriptMode(mode) })
      .id(settingControlId('writing.smartScript')).border({ width: this.settingBorder('settings.writing.smartScript.title'),
        radius: 8, color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow('writing.smartScript', area))
  }

  @Builder
  private SmartScriptPreviewPanel(height: number) {
    SmartScriptPreviewCard({ dark: this.dark, options: this.handwritingPreview ?? this.smartScriptSample(),
      previewHeight: height,
      paint: (context: CanvasRenderingContext2D, stroke: InkStroke) =>
        CanvasInkRenderer.drawCommands(context, [sceneCommandForStroke(stroke)]) })
  }

  @Builder
  private SmartScriptAdjustments() {
    this.SettingSlider('settings.writing.smartScript.characterSpacing', () => (this.settings.canvas.smartScriptCharacterSpacing ?? 1) * 100,
      60, 180, 5, (value: number) => {
        this.settings.canvas.smartScriptCharacterSpacing = value / 100;
        this.saveSmartScriptSettings();
      }, '%', (value: number) => this.previewHandwritingSpacing(value, true))
    this.SettingSlider('settings.writing.smartScript.lineSpacing', () => (this.settings.canvas.smartScriptLineSpacing ?? 1) * 100,
      80, 200, 5, (value: number) => {
        this.settings.canvas.smartScriptLineSpacing = value / 100;
        this.saveSmartScriptSettings();
      }, '%', (value: number) => this.previewHandwritingSpacing(value, false))
    this.SettingToggle('settings.writing.smartScript.straightenStrokes', () => this.settings.canvas.smartScriptStraightenStrokes !== false,
      (value: boolean) => {
        this.settings.canvas.smartScriptStraightenStrokes = value;
        this.saveSmartScriptSettings();
      })
    this.SettingToggle('settings.writing.smartScript.optimizeCjk', () => this.settings.canvas.smartScriptOptimizeCjk !== false,
      (value: boolean) => {
        this.settings.canvas.smartScriptOptimizeCjk = value;
        this.saveSmartScriptSettings();
      })
    this.SettingToggle('settings.writing.smartScript.alignLines', () => this.settings.canvas.smartScriptAlignLines !== false,
      (value: boolean) => {
        this.settings.canvas.smartScriptAlignLines = value;
        this.saveSmartScriptSettings();
      })
  }

  @Builder
  private SettingsInkWash() {
    InkWashPreview({ brushWidth: this.settings.canvas.InkWashWidth, dryness: this.settings.canvas.InkWash.Dryness,
      angle: this.settings.canvas.InkWash.Angle, flatness: this.settings.canvas.InkWash.Flatness, dark: this.dark,
      packedColor: inkBrushColor(this.settings.canvas, InkBrush.InkWash, this.darkShapePaper()) })
    this.SettingsBrushColors(InkBrush.InkWash, 'settings.writing.inkWashColor.title')
    this.SettingSlider('settings.writing.inkWashWidth.title', () => this.settings.canvas.InkWashWidth, 1, 120, 1, (v: number) => {
      this.settings.canvas.InkWashWidth = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider('settings.writing.inkWashDryness.title', () => this.settings.canvas.InkWash.Dryness * 100, 0, 100, 1, (v: number) => {
      this.settings.canvas.InkWash.Dryness = v / 100;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider('settings.writing.inkWashAngle.title', () => this.settings.canvas.InkWash.Angle, -180, 180, 1, (v: number) => {
      this.settings.canvas.InkWash.Angle = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider('settings.writing.inkWashFlatness.title', () => this.settings.canvas.InkWash.Flatness * 100, 0, 90, 1, (v: number) => {
      this.settings.canvas.InkWash.Flatness = v / 100;
      this.applyPenWidths();
      this.touchSettings();
    })
  }

  @Builder
  private SettingsHighlighter() {
    this.SettingsBrushColors(InkBrush.Highlighter, 'controls.colorPalette.highlighterColors')
    this.SettingToggle('settings.writing.highlighterFollow.title', () => typeof this.settings.canvas.highlighterWidth !== 'number', (v: boolean) => {
      this.settings.canvas.highlighterWidth = v ? null : this.widthMenu / 2;
      this.applyPenWidths();
      this.touchSettings();
    })
    if (typeof this.settings.canvas.highlighterWidth === 'number') {
      this.SettingSlider('settings.writing.highlighterWidth.title', () => (this.settings.canvas.highlighterWidth ?? this.widthMenu / 2) * 2, 1, 120, 1, (v: number) => {
        this.settings.canvas.highlighterWidth = v / 2;
        this.applyPenWidths();
        this.touchSettings();
      })
    }
    this.SettingSlider('settings.writing.highlighterOpacity.title', () => this.alpha, 20, 240, 20, (v: number) => {
      this.alpha = v;
      this.controller.CurrentAttributes.HighlighterAlpha = v;
      this.touchSettings();
    })
  }

  @Builder
  private SettingsBrushColors(brush: InkBrush, key: string) {
    Column({ space: 4 }) {
      Text(t(key)).width('100%').fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
      InkBrushSwatches({ dark: this.dark, useIconFont: this.iconFontReady, marker: brush === InkBrush.Highlighter,
        lightColorScheme: this.paletteLight ?? !this.dark, selected: inkBrushColor(this.settings.canvas, brush, this.darkShapePaper()),
        onToggleScheme: () => { this.paletteLight = !(this.paletteLight ?? !this.dark); },
        onColor: (packed: number) => this.changeBrushColor(packed, brush) })
    }.width('100%').padding(10).borderRadius(8).backgroundColor(themeTokens(this.dark).surfaceAlt)
      .id(settingControlId(settingItemId(key))).border({ width: this.settingBorder(key), radius: 8,
        color: themeTokens(this.dark).accent })
      .onAreaChange((_oldArea: Area, area: Area) => this.recordSettingsRow(settingItemId(key), area))
  }

  @Builder
  private SettingsEraser() {
    this.SettingToggle('settings.writing.speedEraser.title', () => this.settings.canvas.SpeedEraser === true, (v: boolean) => {
      this.settings.canvas.SpeedEraser = v;
      this.controller.SpeedEraserEnabled = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.writing.eraserDiameter.title', () => this.activeEraserDiameter(),
      10, 200, 1, (value: number) => this.changeEraserDiameter(value))
    this.SettingOptions('settings.writing.eraserSize.title', [t('settings.inkOptions.eraserSize.small'), t('settings.inkOptions.eraserSize.smaller'), t('settings.inkOptions.eraserSize.medium'), t('settings.inkOptions.eraserSize.larger'), t('settings.inkOptions.eraserSize.large')],
      () => ERASER_DIAMETERS.indexOf(this.activeEraserDiameter()), (i: number) => {
        this.settings.canvas.eraserSize = i;
        this.settings.canvas.eraserDiameter = null;
        this.controller.EraserRadius = this.eraserRadiusForSize(i);
        this.touchSettings();
      })
    this.SettingOptions('settings.writing.eraserMode.title', this.boardEraserContext() ?
      [t('settings.inkOptions.eraserMode.icon'), t('settings.inkOptions.eraserMode.area'),
        t('settings.inkOptions.eraserMode.stroke'), t('settings.inkOptions.eraserMode.lasso')] :
      [t('settings.inkOptions.eraserMode.icon'), t('settings.inkOptions.eraserMode.area'), t('settings.inkOptions.eraserMode.stroke')],
      () => this.eraserSetting(), (i: number) => {
        this.storeEraserSetting(i);
        if (this.controller.Tool === InkTool.Eraser) {
          this.applyEraserType();
        }
        this.touchSettings();
      })
  }

  @Builder
  SettingsGesture() {
    this.SettingSection(t('settings.touch.section.transform'))
    this.SettingToggle('settings.touch.penPriority.title', () => this.settings.gesture.PenHasPriority, (v: boolean) => {
      this.settings.gesture.PenHasPriority = v;
      this.controller.Palm.PenHasPriority = v;
      this.touchSettings();
    })
    this.SettingOptions('settings.touch.palm.title', [t('settings.touch.palm.rejectOnly'), t('settings.touch.palm.off')],
      () => this.settings.gesture.PalmTouchMode === PalmTouchMode.Off ? 1 : 0,
      (i: number) => {
        this.settings.gesture.PalmTouchMode = i === 1 ? PalmTouchMode.Off : PalmTouchMode.Reject;
        this.settings.gesture.PalmErases = false;
        this.controller.PalmMode = this.settings.gesture.PalmTouchMode;
        this.controller.PalmErases = false;
        this.refreshPalmScreen();
        this.touchSettings();
      })
    this.SettingButton('settings.touch.calibration.title', t('settings.touch.calibration.start'), () => this.openMobilePalmCalibration())
    this.SettingToggle('settings.touch.palm.mobileCalibratedErase', () => this.mobilePalmEnabled(),
      (value: boolean) => this.setMobilePalmEnabled(value))
    this.SettingInfo(() => t(this.palmScreenKey === '' || this.palmCalibrationStatus === PalmCalibrationSample.MissingAxes
      ? 'settings.touch.palm.mobileUnavailable' : 'settings.touch.palm.mobileHint'))
    this.SettingToggle('settings.touch.reconnect.title', () => this.settings.gesture.ReconnectTouch === true, (v: boolean) => {
      this.controller.FlushTouchLift();
      this.settings.gesture.ReconnectTouch = v;
      this.controller.ReconnectTouchEnabled = v;
      this.touchSettings();
    })
    this.SettingOptions('settings.touch.transformCenter.title', [t('settings.touch.transformCenter.canvas'), t('settings.touch.transformCenter.content'), t('settings.touch.transformCenter.gesture')],
      () => this.settings.gesture.matrixTransformCenterPoint, (i: number) => {
        this.settings.gesture.matrixTransformCenterPoint = i;
        this.controller.TransformCenterOption = i;
        this.controller.ResetBoardViewportPinch();
        this.touchSettings();
      })
    this.SettingToggle('board.more.oneFingerPan', () => this.settings.gesture.singleFingerPan === true,
      (v: boolean) => this.changeFingerPan(v))
    this.SettingToggle('settings.touch.autoTwoFinger.title', () => this.settings.gesture.AutoSwitchTwoFingerGesture, (v: boolean) => {
      this.settings.gesture.AutoSwitchTwoFingerGesture = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.twoFingerRotateSelection.title', () => this.settings.gesture.isEnableTwoFingerRotationOnSelection, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerRotationOnSelection = v;
      this.controller.GesturesTargetSelection = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.multiTouch.title', () => this.settings.gesture.isEnableMultiTouchMode, (v: boolean) => {
      this.settings.gesture.isEnableMultiTouchMode = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingInfo(() => t('settings.touch.multiTouch.note'))
    this.SettingSection(t('settings.touch.section.twoFinger'))
    this.SettingToggle('settings.touch.twoFingerZoom.title', () => this.settings.gesture.isEnableTwoFingerZoom, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerZoom = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.twoFingerTranslate.title', () => this.settings.gesture.isEnableTwoFingerTranslate, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerTranslate = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.twoFingerRotate.title', () => this.settings.gesture.isEnableTwoFingerRotation, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerRotation = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.stylusGesture.title', () => this.settings.gesture.isEnableStylusGesture, (v: boolean) => {
      this.settings.gesture.isEnableStylusGesture = v;
      if (v) {
        this.setupStylusGesture();
      } else {
        this.releaseStylusGesture();
      }
      this.touchSettings();
    })
  }

  @Builder
  SettingsInkToShape() {
    this.SettingSection(t('settings.canvas.section.recognition'))
    this.SettingToggle('settings.canvas.inkToShape.title', () => this.settings.inkToShape.isInkToShapeEnabled, (v: boolean) => {
      this.settings.inkToShape.isInkToShapeEnabled = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.canvas.holdDelay.title', () => this.settings.inkToShape.HoldMilliseconds, 300, 1500, 50, (v: number) => {
      this.settings.inkToShape.HoldMilliseconds = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.roundShapes.title', () => this.settings.inkToShape.RecognizeRoundShapes, (v: boolean) => {
      this.settings.inkToShape.RecognizeRoundShapes = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.polygons.title', () => this.settings.inkToShape.RecognizePolygons, (v: boolean) => {
      this.settings.inkToShape.RecognizePolygons = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.cube.title', () => this.settings.inkToShape.RecognizeCube, (v: boolean) => {
      this.settings.inkToShape.RecognizeCube = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle('settings.canvas.axes.title', () => this.settings.inkToShape.RecognizeAxes, (v: boolean) => {
      this.settings.inkToShape.RecognizeAxes = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingSection(t('settings.canvas.section.autoAlign'))
    this.SettingToggle('settings.canvas.autoAlign.title', () => this.settings.inkToShape.AutoAlign, (v: boolean) => {
      this.settings.inkToShape.AutoAlign = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    if (this.settings.inkToShape.AutoAlign) {
      this.SettingSlider('settings.canvas.alignAngle.title', () => this.settings.inkToShape.AlignmentAngle, 1, 12, 1, (v: number) => {
        this.settings.inkToShape.AlignmentAngle = v;
        this.applyRecognitionSettings();
        this.touchSettings();
      })
    }
  }

  private languageTags(): string[] {
    return ['auto'].concat(languageTags());
  }

  private languageOptionLabels(): string[] {
    return [t('settings.appearance.language.auto')].concat(languageTags().map((tag: string) => languageNativeName(tag)));
  }

  private languageOptionIndex(): number {
    const index = this.languageTags().indexOf(this.settings.appearance.language);
    return index < 0 ? 0 : index;
  }

  private pickLanguage(index: number): void {
    const tags = this.languageTags();
    const previous = this.settings.appearance.language;
    this.settings.appearance.language = index >= 0 && index < tags.length ? tags[index] : 'auto';
    if (!this.persistSettings()) {
      this.settings.appearance.language = previous;
      promptAction.showToast({ message: t('dialogs.toast.couldNotSaveSettings'), duration: 2000 });
      return;
    }
    promptAction.showToast({ message: t('settings.appearance.language.restartMessage'), duration: 2400 });
  }

  @Builder
  SettingsAppearance() {
    if (supportsWritingBar(this.windowWidth, this.windowHeight)) {
      WritingLayoutPicker({ topBar: this.settings.appearance.useTabletWritingBar === true, dark: this.dark,
        useIconFont: this.iconFontReady, choose: (top: boolean) => this.switchWritingBar(top) })
    }
    this.SettingOptions('settings.appearance.language.title', this.languageOptionLabels(),
      () => this.languageOptionIndex(), (i: number) => { this.pickLanguage(i); })
    this.SettingInfo(() => t('settings.appearance.language.note'))
    this.SettingSection(t('settings.appearance.section.theme'))
    if (is2in1() || supportsTabletToolbar()) {
      this.SettingButton('settings.appearance.toolbar.desktop', this.desktopToolbarOpen ?
        t('settings.appearance.toolbar.fold') : t('settings.appearance.toolbar.detach'), () => {
        this.settingsOpen = false;
        if (this.desktopToolbarOpen) desktopToolbar.close();
        else this.openDesktopToolbar();
      })
    }
    this.SettingOptions('settings.appearance.colorTheme.title', [t('settings.inkOptions.theme.light'), t('settings.inkOptions.theme.dark'), t('settings.inkOptions.theme.system')],
      () => this.settings.appearance.theme === 1 ? 0 : (this.settings.appearance.theme === 2 ? 1 : 2),
      (i: number) => {
        const values: number[] = [1, 2, 0];
        this.settings.appearance.theme = values[i];
        this.dark = this.resolveDark();
        this.touchSettings();
      })
    this.SettingToggle('settings.appearance.floatBarText.title', () => this.settings.appearance.isEnableDisPlayFloatBarText, (v: boolean) => {
      this.settings.appearance.isEnableDisPlayFloatBarText = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.floatBarColor.title', () => this.settings.appearance.isColorfulViewboxFloatingBar, (v: boolean) => {
      this.settings.appearance.isColorfulViewboxFloatingBar = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.appearance.bottomMargin.title', () => this.settings.appearance.floatingBarBottomMargin, 0, 200, 1, (v: number) => {
      this.settings.appearance.floatingBarBottomMargin = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.appearance.floatBarScale.title', () => this.settings.appearance.enableViewboxFloatingBarScaleTransform, 50, 150, 1, (v: number) => {
      this.settings.appearance.enableViewboxFloatingBarScaleTransform = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.appearance.boardScale.title', () => this.settings.appearance.enableViewboxBlackBoardScaleTransform, 50, 200, 5, (v: number) => {
      this.settings.appearance.enableViewboxBlackBoardScaleTransform = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.transparentBackground.title', () => this.settings.appearance.isTransparentButtonBackground, (v: boolean) => {
      this.settings.appearance.isTransparentButtonBackground = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.regularIcons.title', () => this.settings.appearance.isIconRegularStyle, (v: boolean) => {
      this.settings.appearance.isIconRegularStyle = v;
      setIconStyleRegular(v);
      this.touchSettings();
      this.refreshScene();
    })
    if (is2in1()) {
      this.SettingToggle('settings.appearance.exitButton.title', () => this.settings.appearance.isShowExitButton, (v: boolean) => {
        this.settings.appearance.isShowExitButton = v;
        this.touchSettings();
      })
    }
    this.SettingToggle('settings.appearance.eraserButton.title', () => this.settings.appearance.isShowEraserButton, (v: boolean) => {
      this.settings.appearance.isShowEraserButton = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.hideButton.title', () => this.settings.appearance.isShowHideControlButton, (v: boolean) => {
      this.settings.appearance.isShowHideControlButton = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.lrSwitch.title', () => this.settings.appearance.isShowLRSwitchButton, (v: boolean) => {
      this.settings.appearance.isShowLRSwitchButton = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.fingerModeButton.title', () => this.settings.appearance.isShowModeFingerToggleSwitch, (v: boolean) => {
      this.settings.appearance.isShowModeFingerToggleSwitch = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.nibModeToggler.title', () => this.settings.appearance.isEnableDisPlayNibModeToggler, (v: boolean) => {
      this.settings.appearance.isEnableDisPlayNibModeToggler = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.appearance.reduceMotion.title', () => this.reduceMotion, (v: boolean) => {
      this.reduceMotion = v;
      this.persistUiPrefs();
    })
    this.SettingSection(t('settings.appearance.section.material'))
    this.SettingToggle('settings.appearance.glass.title', () => this.glassEnabled, (v: boolean) => {
      this.glassEnabled = v;
      this.persistUiPrefs();
    })
    this.SettingSlider('settings.appearance.glassIntensity.title', () => this.glassIntensity, 0, 100, 1, (v: number) => {
      this.glassIntensity = v;
      this.persistUiPrefs();
    })
    this.SettingInfo(() => this.blurEnabled
      ? t('settings.appearance.glass.info.system')
      : t('settings.appearance.glass.info.fallback'))
    this.SettingInfo(() => this.systemReduceMotion
      ? t('settings.appearance.motion.info.reduced')
      : t('settings.appearance.motion.info.manual'))
    this.SettingSection(t('settings.appearance.section.annotation'))
    this.SettingToggle('settings.appearance.transparentAnnotate.title', () => this.transparentAnnotate, (v: boolean) => {
      this.transparentAnnotate = v;
      this.persistUiPrefs();
      this.applyWindowTransparency();
      if (is2in1()) {
        if (v) {
          if (this.desktopToolbarOpen) {
            void desktopToolbar.activate('pen').catch(() => promptAction.showToast({
              message: t('dialogs.toast.desktopToolbarFailed')
            }));
          } else {
            void this.openDesktopToolbar();
          }
        } else if (this.desktopToolbarOpen) {
          void desktopToolbar.rejoin().catch(() => promptAction.showToast({
            message: t('dialogs.toast.desktopToolbarFailed')
          }));
        }
      }
    })
    this.SettingInfo(() => t('settings.appearance.transparentAnnotate.info'))
  }

  @Builder
  SettingsBehavior() {
    this.SettingSection(t('settings.presentation.section.navigation'))
    this.SettingToggle('settings.presentation.bottomPanel.title', () => this.settings.behavior.isShowBottomPPTNavigationPanel, (v: boolean) => {
      this.settings.behavior.isShowBottomPPTNavigationPanel = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.bottomPage.title', () => this.settings.behavior.isShowPPTNavigationBottom, (v: boolean) => {
      this.settings.behavior.isShowPPTNavigationBottom = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.sidePanel.title', () => this.settings.behavior.isShowSidePPTNavigationPanel, (v: boolean) => {
      this.settings.behavior.isShowSidePPTNavigationPanel = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.sidePage.title', () => this.settings.behavior.isShowPPTNavigationSides, (v: boolean) => {
      this.settings.behavior.isShowPPTNavigationSides = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.presentation.section.presentation'))
    this.SettingToggle('settings.presentation.wpsSupport.title', () => this.settings.behavior.isSupportWPS, (v: boolean) => {
      this.settings.behavior.isSupportWPS = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.fingerSlideNav.title', () => this.settings.behavior.isEnableFingerGestureSlideShowControl, (v: boolean) => {
      this.settings.behavior.isEnableFingerGestureSlideShowControl = v;
      this.controller.Palm.PptGestureEligible = this.mode === 'courseware' && v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.saveInk.title', () => this.settings.behavior.isAutoSaveStrokesInPowerPoint, (v: boolean) => {
      this.settings.behavior.isAutoSaveStrokesInPowerPoint = v;
      if (v) this.scheduleCoursewareCheckpoint();
      else {
        this.cancelCheckpointTimer();
        this.coursewareRecovery?.cancelCheckpoint();
      }
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.noClearOnSelect.title', () => this.settings.behavior.isNoClearStrokeOnSelectWhenInPowerPoint, (v: boolean) => {
      this.settings.behavior.isNoClearStrokeOnSelectWhenInPowerPoint = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.presentation.showInkOnSelect.title', () => this.settings.behavior.isShowStrokeOnSelectInPowerPoint, (v: boolean) => {
      this.settings.behavior.isShowStrokeOnSelectInPowerPoint = v;
      this.touchSettings();
      this.refreshScene();
    })
  }

  @Builder
  SettingsAdvanced() {
    this.SettingSection(t('settings.touch.section.adaptation'))
    this.SettingToggle('settings.touch.nibMode.title', () => this.settings.startup.isEnableNibMode, (v: boolean) => {
      this.settings.startup.isEnableNibMode = v;
      this.controller.Palm.NibMode = v;
      this.touchSettings();
    })
    this.SettingInfo(() => t('settings.touch.specialScreen.note'))
    this.SettingToggle('settings.touch.specialScreen.title', () => this.settings.advanced.isSpecialScreen, (v: boolean) => {
      this.settings.advanced.isSpecialScreen = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.touchMultiplier.title', () => this.settings.advanced.touchMultiplier, 0, 5, 0.01, (v: number) => {
      this.settings.advanced.touchMultiplier = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingButton('settings.touch.calibrationPanel.title', t('settings.touch.calibrationPanel.open'), () => {
      this.settingsOpen = false;
      this.calibrationSamples = [];
      this.calibrationOpen = true;
    })
    this.SettingSlider('settings.touch.nibBounds.title', () => this.settings.advanced.nibModeBoundsWidth, 1, 50, 1, (v: number) => {
      this.settings.advanced.nibModeBoundsWidth = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.fingerBounds.title', () => this.settings.advanced.fingerModeBoundsWidth, 1, 50, 1, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidth = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.nibThreshold.title', () => this.settings.advanced.nibModeBoundsWidthThresholdValue, 0, 10, 0.01, (v: number) => {
      this.settings.advanced.nibModeBoundsWidthThresholdValue = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.fingerThreshold.title', () => this.settings.advanced.fingerModeBoundsWidthThresholdValue, 0, 10, 0.01, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidthThresholdValue = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.nibEraserSize.title', () => this.settings.advanced.nibModeBoundsWidthEraserSize, 0.01, 10, 0.01, (v: number) => {
      this.settings.advanced.nibModeBoundsWidthEraserSize = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider('settings.touch.fingerEraserSize.title', () => this.settings.advanced.fingerModeBoundsWidthEraserSize, 0.01, 10, 0.01, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidthEraserSize = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingToggle('settings.touch.quadIr.title', () => this.settings.advanced.isQuadIR, (v: boolean) => {
      this.settings.advanced.isQuadIR = v;
      this.applySettings();
      this.touchSettings();
    })
  }

  @Builder
  SettingsAutomation() {
    this.SettingSection(t('settings.archive.section.inkScreenshots'))
    this.SettingToggle('settings.archive.clearSaveInk.title', () => this.settings.automation.isAutoSaveStrokesAtClear, (v: boolean) => {
      this.settings.automation.isAutoSaveStrokesAtClear = v;
      this.touchSettings();
      this.rebuildAutoSave();
    })
    this.SettingToggle('settings.archive.shotDateFolders.title', () => this.settings.automation.isSaveScreenshotsInDateFolders, (v: boolean) => {
      this.settings.automation.isSaveScreenshotsInDateFolders = v;
      this.touchSettings();
    })
    this.SettingToggle('settings.archive.shotSaveInk.title', () => this.settings.automation.isAutoSaveStrokesAtScreenshot, (v: boolean) => {
      this.settings.automation.isAutoSaveStrokesAtScreenshot = v;
      this.touchSettings();
    })
    this.SettingSlider('settings.archive.minStrokes.title', () => this.settings.automation.minimumAutomationStrokeNumber, 0, 10, 1, (v: number) => {
      this.settings.automation.minimumAutomationStrokeNumber = Math.round(v);
      this.touchSettings();
    })
    this.SettingInfo(() => t('settings.archive.strokesLocation.info'))
    this.SettingSection(t('settings.archive.section.retention'))
    this.SettingToggle('settings.archive.autoDelete.title', () => this.settings.automation.autoDelSavedFiles, (v: boolean) => {
      this.settings.automation.autoDelSavedFiles = v;
      this.touchSettings();
      this.rebuildAutoSave();
    })
    this.SettingOptions('settings.archive.retentionDays.title',
      ['1', '3', '5', '7', '15', '30', '60', '100', '365'],
      () => [1, 3, 5, 7, 15, 30, 60, 100, 365].indexOf(this.settings.automation.autoDelSavedFilesDaysThreshold),
      (i: number) => {
        const days: number[] = [1, 3, 5, 7, 15, 30, 60, 100, 365];
        this.settings.automation.autoDelSavedFilesDaysThreshold = days[i];
        this.touchSettings();
        this.rebuildAutoSave();
      })
  }

  @Builder
  SettingsRand() {
    this.SettingSection(t('settings.lottery.section.sampling'))
    this.SettingSlider('settings.lottery.drawCount.title', () => this.settings.randSettings.peopleCount, 1, 200, 1, (v: number) => {
      this.settings.randSettings.peopleCount = Math.round(v);
      this.lottery.PeopleCount = Math.round(v);
      this.lotteryRemaining = -1;
      this.touchSettings();
    })
    this.SettingToggle('settings.lottery.noRepeat.title', () => this.settings.randSettings.isNotRepeatName, (v: boolean) => {
      this.settings.randSettings.isNotRepeatName = v;
      this.lotteryNoRepeat = v;
      this.lottery.NoRepeat = v;
      this.lotteryRemaining = -1;
      this.touchSettings();
    })
    this.SettingSection(t('settings.lottery.section.roster'))
    this.SettingButton('settings.lottery.openPanel.title', t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('lottery');
    })
  }

  @Builder
  SettingsExtensions() {
    this.SettingSection(t('settings.extensions.section.native'))
    ForEach(this.nativeMobilePlugins(), (plugin: MobilePlugin) => {
      this.MobilePluginSetting(plugin)
    }, (plugin: MobilePlugin) => plugin.id)
    this.NativeExtensionSettings()
    if (this.installedVisualizer?.source === VisualizerPackageSource.Local) {
      this.SettingSection(t('settings.extensions.section.external'))
      ForEach(MobilePlugins.all().filter((plugin: MobilePlugin): boolean => plugin.id === PLUGIN_VISUALIZER),
        (plugin: MobilePlugin) => { this.MobilePluginSetting(plugin) }, (plugin: MobilePlugin) => plugin.id)
    }
    if (this.installedVisualizer === null) {
      this.SettingSection(t('settings.extensions.section.available'))
      Column() {
        Text(t('modules.other.visualizer.module.name')).fontSize(15).fontWeight(FontWeight.Medium)
          .fontColor(themeTokens(this.dark).textPrimary).width('100%')
        this.SettingInfo(() => t('app.extensions.mobilePackageHint'))
      }.width('100%').id(settingControlId(settingItemId('modules.other.visualizer.module.name')))
        .border({ radius: 8, width: this.settingBorder('modules.other.visualizer.module.name'), color: themeTokens(this.dark).accent })
        .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId('modules.other.visualizer.module.name'), area))
      this.SettingButton('app.extensions.mobileInstallBundled', t('settings.extensions.install'), () => {
        void this.installVisualizerPackage(VisualizerPackageSource.Bundled);
      }, () => !this.visualizerInstalling && !this.visualizerPackageLoading)
      this.SettingButton('app.extensions.mobileInstallLocal', t('dialogs.common.open'), () => {
        void this.installVisualizerPackage(VisualizerPackageSource.Local);
      }, () => !this.visualizerInstalling && !this.visualizerPackageLoading)
    }
    this.SettingSection(t('settings.extensions.section.repository'))
    this.SettingInfo(() => t('app.extensions.mobileRepositoryHint'))
    this.SettingButton('settings.extensions.check', t('settings.extensions.checkUpdate'), () => {
      this.checkVisualizerPackageUpdate();
    }, () => !this.visualizerInstalling && !this.visualizerPackageLoading)
    if (this.installedVisualizer === null || visualizerPackageIsNewer(VisualizerRelease.version, this.installedVisualizer.manifest.version)) {
      this.SettingButton('app.extensions.mobileInstallOnline',
        t(this.installedVisualizer === null ? 'settings.extensions.install' : 'settings.extensions.update'), () => {
          void this.installVisualizerPackage(VisualizerPackageSource.Repository);
        }, () => !this.visualizerInstalling && !this.visualizerPackageLoading)
    }
    if (this.visualizerInstalling) this.SettingInfo(() => t('settings.extensions.preparing'))
    if (this.visualizerPackageStatus.length > 0) this.SettingInfo(() => this.visualizerPackageStatus)
  }

  @Builder
  private NativeExtensionSettings() {
    this.SettingToggle('app.module.interactionHints', () => this.interactionHints, (enabled: boolean) => {
      if (this.storage?.writeTextAtomic('interaction-hints.json', JSON.stringify(enabled))) {
        this.interactionHints = enabled;
        desktopToolbar.interactionHints = enabled;
        if (!enabled) this.dismissBoardEdgeHint();
      }
    })
    this.SettingButton('app.menu.formulaPlot', t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('formulaPlot');
    })
    this.SettingButton('settings.classroom.cloudBoard.title', t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('boardCloud');
    }, () => this.mobilePluginReady(PLUGIN_CLOUD))
    this.SettingButton('app.presentation.cloudWatch', t('dialogs.common.open'), () => {
      this.handleAction('watchCloudPresentation');
    }, () => this.cloudWatchAvailable())
    this.SettingButton('app.presentation.cloudPublish', t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('publishCloudScreen');
    }, () => this.cloudScreenAvailable())
    if (is2in1()) {
      this.SettingButton('settings.classroom.webAnnotation.title', t('dialogs.common.open'), () => {
        this.settingsOpen = false;
        this.handleAction('desktopWebAnnotation');
      })
      this.SettingButton('app.module.mcp', t('dialogs.common.open'), () => {
        this.settingsOpen = false;
        this.handleAction('desktopMcp');
      })
    }
    SettingsSwitch({ dark: this.dark, label: t('settings.classroom.inkCast.enabled.title'), checked: this.inkCastEnabled,
      isEnabled: this.mobilePluginReady(PLUGIN_INKCAST), onChanged: (v: boolean) => {
      this.inkCastEnabled = v;
      this.persistUiPrefs();
      this.syncInkCast();
    } }).id(settingControlId(settingItemId('settings.classroom.inkCast.enabled.title')))
      .border({ radius: 8, width: this.settingBorder('settings.classroom.inkCast.enabled.title'), color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId('settings.classroom.inkCast.enabled.title'), area))
    if (this.inkCastEnabled && this.mobilePluginReady(PLUGIN_INKCAST)) {
      this.SettingInfo(() => t('settings.classroom.inkCast.target.info', this.inkCastHost, this.inkCastPort))
    }
  }

  @Builder
  private MobilePluginSetting(plugin: MobilePlugin) {
    SettingsSwitch({ dark: this.dark, label: this.mobilePluginLabel(plugin), checked: !this.disabledMobilePlugins.includes(plugin.id),
      commandIcon: plugin.id === PLUGIN_SHAPE_EXPANSION ? WindowsGlyph.ShapesWpf : 0,
      isEnabled: this.canChangeMobilePlugin(plugin), onChanged: (value: boolean) => this.setMobilePlugin(plugin, value) })
      .id(settingControlId(settingItemId(plugin.nameKey)))
      .border({ radius: 8, width: this.settingBorder(plugin.nameKey), color: themeTokens(this.dark).accent })
      .onAreaChange((_previous: Area, area: Area) => this.recordSettingsRow(settingItemId(plugin.nameKey), area))
    if (plugin.id === PLUGIN_VISUALIZER && this.installedVisualizer !== null) {
      this.SettingInfo(() => t('app.extensions.mobilePackageInstalled', this.installedVisualizer?.manifest.version ?? ''))
      this.SettingButton('app.extensions.mobileRemovePackage', t('controls.panel.remove'), () => this.removeVisualizerPackage(),
        () => !this.visualizerInstalling && !this.visualizerPackageLoading)
    }
    if (plugin.id === PLUGIN_EASYTIER && !this.easyTierVpnAvailable) {
      this.SettingButton('app.easyTier.mobileNoTunnel', t('modules.library.window.refresh'), () => {
        void this.refreshEasyTierNetworks();
      }, () => !this.easyTierVpnChecking)
    } else if (this.unavailableMobilePlugins().includes(plugin.id)) {
      this.SettingInfo(() => t('settings.extensions.dependency.unavailable'))
    }
    ForEach(MobilePlugins.inspect(plugin.id, this.disabledMobilePlugins, this.unavailableMobilePlugins())
      .filter((dependency: MobileDependency) => dependency.state !== 'Ready'), (dependency: MobileDependency) => {
      this.SettingInfo(() => t(MobilePlugins.get(dependency.id)?.nameKey ?? dependency.id) + ' · ' +
        t(dependency.optional ? 'settings.extensions.dependency.optional' : 'settings.extensions.dependency.required') + ' · ' +
        t(this.pluginDependencyLabel(dependency.state)))
    }, (dependency: MobileDependency) => dependency.id)
  }

  private pluginDependencyLabel(state: string): string {
    if (state === 'Disabled') return 'settings.extensions.dependency.disabled';
    if (state === 'Missing') return 'settings.extensions.dependency.missing';
    if (state === 'IncompatibleVersion') return 'settings.extensions.dependency.versionMismatch';
    if (state === 'CapabilityMissing') return 'settings.extensions.dependency.capabilityMissing';
    if (state === 'Cycle') return 'settings.extensions.dependency.cycle';
    return 'settings.extensions.dependency.unavailable';
  }

  @Builder
  SettingsStorage() {
    this.SettingSection(t('settings.storage.section.application'))
    this.SettingButton('settings.storage.library.title', t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.openLibrary();
    })
    this.SettingInfo(() => t('settings.storage.autoSaved.title', this.storedInkCount))
    this.SettingSection(t('settings.storage.section.backup'))
    this.SettingInfo(() => t('settings.storage.backup.info'))
    this.SettingButton('settings.storage.backup.save.title', t('dialogs.common.export'), () => { void this.exportSettingsFile(); }, () => !this.settingsFileBusy)
    this.SettingButton('settings.storage.backup.restore.title', t('dialogs.common.import'), () => { void this.importSettingsFile(); }, () => !this.settingsFileBusy)
  }

  @Builder
  SettingsAbout() {
    this.SettingSection(t('settings.about.section.version'))
    this.SettingInfo(() => 'Ink Canvas ' + VERSION_NAME + ' · HarmonyOS · GPL-3.0')
    this.SettingButton('settings.about.marketUpdate.title', t('settings.common.checkUpdate'), () => { void this.doCheckUpdate(); })
    this.SettingButton('settings.about.viewChanges.title', t('settings.about.changelog.title'), () => { this.settingsOpen = false; this.changelogOpen = true; })
    this.SettingSection(t('settings.about.section.diagnosticsHelp'))
    this.SettingToggle('settings.about.log.title', () => this.settings.advanced.isLogEnabled, (v: boolean) => {
      this.settings.advanced.isLogEnabled = v;
      setLogEnabled(v);
      this.touchSettings();
    })
    this.SettingButton('settings.about.guide.shortcuts.title', t('settings.about.guide.title'), () => {
      this.selectSettingsPage(SettingsPage.Shortcuts);
    })
  }

  private refreshStorageCounts(): void {
    this.storedBoardCount = this.storage?.list('board-library').filter((name: string) => name.endsWith('.icink')).length ?? 0;
    this.storedHistoryCount = this.storage?.list('board-history').filter((name: string) => name.endsWith('.icink')).length ?? 0;
    this.storedInkCount = this.storage?.list('Auto Saved - Strokes').filter((name: string) => name.endsWith('.icink')).length ?? 0;
  }

  private async resetSettingsFromPanel(): Promise<void> {
    try {
      const result = await this.getUIContext().getPromptAction().showDialog({ title: t('settings.general.resetRecommended.title'),
        message: t('settings.about.resetRecommended.message'), buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' }, { text: t('dialogs.common.reset'), color: '#0067C0' }] });
      if (result.index !== 1) return;
      const next = parseSettings(stringifySettings(this.settings));
      resetToRecommendation(next);
      this.replaceSettings(next, t('settings.notice.resetRecommended'));
    } catch {
      promptAction.showToast({ message: t('settings.notice.resetFailed'), duration: 2000 });
    }
  }

  private replaceSettings(next: AppSettings, successMessage: string): void {
    if (!this.storage?.writeTextAtomic('Settings.json', stringifySettings(next))) {
      promptAction.showToast({ message: t('dialogs.toast.couldNotSaveSettings'), duration: 2000 });
      return;
    }
    this.settings = next;
    this.applySettings();
    this.rebuildAutoSave();
    this.releaseStylusGesture();
    this.setupStylusGesture();
    this.refreshScene();
    promptAction.showToast({ message: successMessage, duration: 2000 });
  }

  private async exportSettingsFile(): Promise<void> {
    if (this.settingsFileBusy) return;
    this.settingsFileBusy = true;
    try {
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: ['InkCanvas-Settings.json'] });
      if (paths.length === 0) return;
      const bytes = util.TextEncoder.create('utf-8').encodeInto(stringifySettings(this.settings));
      await writeDocumentBytes(paths[0], bytes);
      promptAction.showToast({ message: t('settings.notice.exported'), duration: 2000 });
    } catch {
      promptAction.showToast({ message: t('settings.notice.exportFailed'), duration: 2000 });
    } finally {
      this.settingsFileBusy = false;
    }
  }

  private async importSettingsFile(): Promise<void> {
    if (this.settingsFileBusy) return;
    this.settingsFileBusy = true;
    try {
      const paths = await new picker.DocumentViewPicker().select({ maxSelectNumber: 1, fileSuffixFilters: ['.json'] });
      if (paths.length === 0) return;
      const file = await fileIo.open(paths[0], fileIo.OpenMode.READ_ONLY);
      let text = '';
      try {
        const size = (await fileIo.stat(file.fd)).size;
        if (size < 2 || size > 1024 * 1024) throw new Error('文件大小无效');
        const buffer = await readDocumentBuffer(file.fd, size, '读取不完整');
        text = new util.TextDecoder('utf-8').decodeToString(new Uint8Array(buffer)).replace(/^\uFEFF/, '');
      } finally {
        await fileIo.close(file);
      }
      const root = JSON.parse(text) as Record<string, Object>;
      if (root === null || typeof root !== 'object' || Array.isArray(root) ||
        !['advanced', 'appearance', 'canvas', 'gesture'].every((key: string) =>
          root[key] && typeof root[key] === 'object' && !Array.isArray(root[key]))) {
        throw new Error('设置文件格式无效');
      }
      const result = await this.getUIContext().getPromptAction().showDialog({ title: t('settings.backup.import.title'),
        message: t('settings.backup.import.message'),
        buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' }, { text: t('dialogs.common.import'), color: '#0067C0' }] });
      if (result.index === 1) this.replaceSettings(parseSettings(text), t('settings.notice.imported'));
    } catch {
      promptAction.showToast({ message: t('settings.notice.importFailed'), duration: 2000 });
    } finally {
      this.settingsFileBusy = false;
    }
  }

  private async renderBoardPdfImage(index: number): Promise<ArrayBuffer> {
    const bitmap = await this.pdfSource.renderPage(index);
    if (bitmap === null) throw new Error(t('app.pdf.renderPageFailed'));
    try {
      const size = (await bitmap.getImageInfo()).size;
      const ratio = Math.min(1, 2400 / Math.max(size.width, size.height));
      if (ratio < 1) await bitmap.scale(ratio, ratio);
      const packer = image.createImagePacker();
      try {
        return await packer.packToData(bitmap, { format: 'image/jpeg', quality: 94 });
      } finally { await packer.release(); }
    } finally { await bitmap.release(); }
  }

  private async prepareVectorBoardPages(input: string, pages: number[], active: () => boolean): Promise<number> {
    if (!input || this.openedPdfPassword.length > 0 || !this.pdfSource.canCopy || !this.pdfSource.allowsRecovery(input)) {
      this.traceBoardPdfImport('restricted');
      return 0;
    }
    const size = (await fileIo.stat(input)).size;
    if (!active() || size <= 0 || size > MAX_PDF_DOCUMENT) {
      this.traceBoardPdfImport('size-limit');
      return 0;
    }
    if (size > MAX_DOCUMENT) {
      if (!this.pdfSource.canAnnotate) {
        this.traceBoardPdfImport('restricted');
        return 0;
      }
      this.boardPdfRangeBridge = new BoardPdfRangeBridge();
      this.boardPdfRangeMounted = true;
      const ready = await this.boardPdfRangeBridge.open(input, getContext(this).filesDir,
        pages, this.coursewareCount, size, active);
      if (!ready || !active()) {
        this.boardPdfRangeMounted = false;
        this.traceBoardPdfImport('range-open-rejected');
        return 0;
      }
      this.traceBoardPdfImport('range-open', pages.length);
      return size;
    }
    this.boardPdfRendererMounted = true;
    this.traceBoardPdfImport('prepare-web', pages.length);
    if (await this.boardPdfBridge.prepareBoardPdfPages(input, pages) && active()) return size;
    this.traceBoardPdfImport('prepare-rejected');
    return 0;
  }

  private async verifyVectorBoardPdf(bytes: Uint8Array, known: Map<string, VerifiedBoardPdf>,
    active: () => boolean, validatedByRange: boolean): Promise<VerifiedBoardPdf | undefined> {
    if (!active()) return undefined;
    const sha256 = await documentDataSha256(bytes);
    if (!active()) return undefined;
    const saved = known.get(sha256);
    if (saved !== undefined && saved.Bytes.length === bytes.length) return saved;
    // The range shell returns bytes only after extracting and validating a passive single page.
    const source = await VerifiedBoardPdf.verify(bytes, sha256, async (data: Uint8Array): Promise<boolean> =>
      validatedByRange || await this.boardPdfBridge.validateBoardPdfPage(data));
    if (!active()) return undefined;
    this.traceBoardPdfImport(source === null ? 'validate-rejected' : 'validated');
    return source ?? undefined;
  }

  private async vectorBoardPage(length: number, page: number, budget: number,
    known: Map<string, VerifiedBoardPdf>, active: () => boolean, isolated?: string): Promise<VerifiedBoardPdf | undefined> {
    if (length <= 0 || budget <= 0 || !active()) return undefined;
    const limit = Math.floor(Math.min(budget, MAX_BOARD_PDF_TRANSFER));
    try {
      if (length <= MAX_DOCUMENT) {
        const bytes = await this.boardPdfBridge.takeBoardPdfPage(page, limit);
        if (bytes === null) this.traceBoardPdfImport('extract-rejected');
        return bytes === null ? undefined : await this.verifyVectorBoardPdf(bytes, known, active, false);
      }
      // Apply organizer turns through the asset transform, shared by the preview, vector tiles, and editable ink.
      const allowed = await this.boardPdfRangeBridge.page(page, 0, limit);
      if (allowed === null) {
        this.traceBoardPdfImport('range-page-rejected');
        return undefined;
      }
      try {
        // Inspect the original page first. PDFKit can discard forbidden structures while making a standalone PDF.
        if (isolated !== undefined && active()) {
          this.boardPdfRendererMounted = true;
          try {
            if (await this.boardPdfBridge.prepareBoardPdfPages(isolated, [0]) && active()) {
              const bytes = await this.boardPdfBridge.takeBoardPdfPage(0, limit);
              const source = bytes === null ? undefined : await this.verifyVectorBoardPdf(bytes, known, active, false);
              if (source !== undefined) {
                this.traceBoardPdfImport('range-native-page');
                return source;
              }
            }
          } catch { this.traceBoardPdfImport('range-native-failed'); }
        }
        if (!active()) return undefined;
        const bytes = await this.boardPdfRangeBridge.take(allowed);
        if (bytes === null) this.traceBoardPdfImport('range-transfer-failed');
        const source = bytes === null ? undefined : await this.verifyVectorBoardPdf(bytes, known, active, true);
        if (source !== undefined) this.traceBoardPdfImport('range-web-page');
        return source;
      } finally {
        this.boardPdfRangeBridge.release(allowed);
      }
    } catch {
      this.traceBoardPdfImport('extract-failed');
      return undefined;
    }
  }

  private traceBoardPdfImport(stage: string, count: number = 0): void {
    if (DEBUG && this.boardPdfDiagnostics) hilog.info(0, 'InkCanvasBoardPdf',
      'stage=import-%{public}s count=%{public}d', stage, count);
  }

  private cancelPdfImport(): void {
    this.pdfImportCancelled = true;
    if (this.boardPdfRangeMounted) {
      this.boardPdfRangeBridge.close();
      this.boardPdfRangeMounted = false;
    }
  }

  private async releaseBoardPdfBridge(): Promise<void> {
    this.boardPdfRangeBridge.close();
    this.boardPdfRangeMounted = false;
    try {
      if (this.boardPdfRendererMounted) await this.boardPdfBridge.discard();
    } finally {
      this.boardPdfRendererMounted = false;
      this.boardPdfWorkBusy = false;
    }
  }

  private async importPdfPages(selected: number[], rotations: number[]): Promise<void> {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.pdfExportBusy ||
      this.presentationWindowChanging || this.controller.ActiveStroke !== null) return;
    const office = this.isWord() || this.isPresentation();
    if (!office && this.coursewareKind !== 'pdf') return;
    if (!office && !this.pdfSource.canCopy) {
      promptAction.showToast({ message: t('modules.pdf.status.readOnly') });
      return;
    }
    const insertOnly = this.pdfOrganizerImportOnly;
    const destination = insertOnly && this.coursewareFromSideBoard && this.sideBoard !== null ? this.sideBoard : this.board;
    const remaining = BoardDocument.MAX_PAGES - destination.PageCount;
    if (remaining <= 0 || selected.length > remaining) {
      promptAction.showToast({ message: t(remaining <= 0 ? 'modules.pdf.module.boardFull' : 'modules.pdf.pageRange.exceedsCapacity') });
      return;
    }
    if (!selected.length || new Set<number>(selected).size !== selected.length ||
      selected.some((page: number) => !Number.isInteger(page) || page < 0 || page >= this.coursewareCount)) {
      promptAction.showToast({ message: t('modules.pdf.pageRange.invalid') });
      return;
    }
    this.controller.FlushTouchLift();
    const autoSave = this.autoSaveCourseware();
    if (!insertOnly && (this.wordDirty || (!autoSave && this.courseware.changedOutside(selected)))) {
      this.coursewareBusy = true;
      try { if (!await this.confirmLeavingCourseware()) return; }
      finally { this.coursewareBusy = false; }
    }
    this.pdfExportBusy = true;
    this.pdfImportCancelled = false;
    this.pdfImportProgress = t('modules.pdf.module.preparingPages');
    let inserted = false;
    let fallbackPages = 0;
    let isolated: IsolatedBoardPdfPages | null = null;
    const input = this.coursewareSourcePath;
    const source = this.pdfSource;
    const active = (): boolean => !this.pdfImportCancelled && !this.scanBackground && this.mode === 'courseware' &&
      this.pdfSource === source && this.coursewareSourcePath === input;
    const extractVectors = !office && !this.boardPdfWorkBusy;
    if (extractVectors) this.boardPdfWorkBusy = true;
    try {
      this.controller.FlushTouchLift();
      const area = this.boardArea();
      const prepared: BoardPageInput[] = [];
      let budget = this.remainingBoardBytes();
      const vectors = this.collectBoardPdfSources();
      let vectorBudget = MAX_BOARD_PDF_BYTES;
      for (const source of vectors.values()) vectorBudget -= source.Bytes.length;
      const importedVectors = new Set<string>();
      let importedVectorBytes = 0;
      let vectorInput = 0;
      if (extractVectors && vectorBudget > 0) {
        try { vectorInput = await this.prepareVectorBoardPages(input, selected, active); }
        catch { this.traceBoardPdfImport('prepare-failed'); }
      } else if (extractVectors) {
        this.traceBoardPdfImport('budget-limit');
      }
      const nativeIsolation = vectorInput > MAX_DOCUMENT && canIUse('SystemCapability.OfficeService.PDFService.Core');
      const encoder = new util.Base64Helper();
      for (let index = 0; index < selected.length; index++) {
        if (!active()) return;
        const page = selected[index];
        if (nativeIsolation && index % BOARD_PDF_ISOLATION_BATCH === 0) {
          await isolated?.close();
          const limit = Math.min(MAX_BOARD_PDF_TRANSFER, vectorBudget, budget - importedVectorBytes);
          isolated = await isolateBoardPdfPages(input, selected.slice(index, index + BOARD_PDF_ISOLATION_BATCH),
            getContext(this).cacheDir, limit, active);
          if (!active()) return;
        }
        const frame = office ? await this.officeSource.jpeg(page) : null;
        const size = frame === null ? this.pdfPageSizes[page] : [1000, 1000 * frame.height / frame.width];
        const transform = pdfBoardTransform(size[0], size[1], rotations[page] ?? 0, area.width, area.height, area.top);
        const vector = await this.vectorBoardPage(vectorInput, page,
          Math.min(vectorBudget, budget - importedVectorBytes), vectors, active, isolated?.file(page));
        if (vector !== undefined && !vectors.has(vector.Sha256)) {
          importedVectorBytes += vector.Bytes.length;
          vectorBudget -= vector.Bytes.length;
          vectors.set(vector.Sha256, vector);
          importedVectors.add(vector.Sha256);
        }
        if (!active()) return;
        // The reader already displays this authorized page with editable ink removed from its raster.
        // It supplies the compatibility preview even if the system cannot render the sanitized copy.
        const bytes = frame === null ? new Uint8Array(await this.renderBoardPdfImage(page)) : frame.data;
        if (!active()) return;
        budget -= bytes.byteLength;
        if (budget < 0) throw new Error(t('modules.pdf.module.importTooLarge'));
        if (bytes.byteLength === 0) throw new Error(t('app.pdf.renderPageFailed'));
        const title = t('modules.pdf.module.pageTitle', this.coursewareName, page + 1);
        prepared.push(pdfBoardPage(this.courseware.pageDocument(page), size, transform,
          encoder.encodeToStringSync(bytes), title, () => util.generateRandomUUID(), vector));
        this.pdfImportProgress = t('modules.pdf.module.preparedProgress', prepared.length, selected.length);
        await new Promise<void>(resolve => setTimeout(resolve, 0));
      }
      // Required previews take precedence when the complete selection nearly fills the board.
      if (importedVectorBytes > budget) {
        const retained = new Set<string>();
        for (const page of prepared) {
          const asset = page.Images[0];
          const source = asset.PdfSource;
          if (source === undefined || !importedVectors.has(source.Sha256) || retained.has(source.Sha256)) continue;
          if (source.Bytes.length > budget) {
            asset.PdfSource = undefined;
            asset.Metadata = undefined;
          } else {
            budget -= source.Bytes.length;
            retained.add(source.Sha256);
          }
        }
      }
      if (!active() || (autoSave && !this.saveCoursewareBundle())) return;
      inserted = destination.insertPagesAfterCurrent(prepared);
      if (!inserted) throw new Error(t('modules.pdf.module.importFailed'));
      if (!office) {
        fallbackPages = prepared.filter((page: BoardPageInput): boolean => page.Images[0].PdfSource === undefined).length;
        this.traceBoardPdfImport('attached', prepared.length - fallbackPages);
      }
    } catch (error) {
      if (active()) promptAction.showToast({ message: (error as Error).message || t('modules.pdf.module.importFailed') });
    } finally {
      await isolated?.close();
      if (extractVectors) await this.releaseBoardPdfBridge();
      this.pdfImportProgress = '';
      this.pdfExportBusy = false;
    }
    if (inserted) {
      this.exitCourseware(false, true, insertOnly);
      if (!insertOnly) this.openBoard();
      if (fallbackPages > 0) promptAction.showToast({ message: t('board.file.pdfImageFallback', fallbackPages), duration: 4000 });
    }
  }

  // The Word edit prompt also calls this while it owns coursewareBusy. A cancelled
  // export never gives that caller permission to discard ink or repaginate text.
  private async saveOfficePdf(order: number[] | null = null, rotations: number[] = []): Promise<boolean> {
    const storage = this.storage;
    if (storage === null || this.mode !== 'courseware' || this.pdfExportBusy ||
      (!this.isWord() && !this.isPresentation()) || this.presentationWindowChanging) return false;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return false;
    const pages: number[] = order === null ? [] : order.slice();
    if (order === null) {
      for (let page = 0; page < this.coursewareCount; page++) pages.push(page);
    }
    const versions = this.courseware.captureVersions();
    const relative = 'office-export-' + util.generateRandomUUID() + '.pdf';
    const target = storage.fullPathPublic(relative);
    this.pdfExportBusy = true;
    this.pdfImportCancelled = false;
    this.pdfImportProgress = t('modules.pdf.module.preparingPages');
    try {
      const complete = await writeOfficePdf(target, this.officeSource, this.courseware, pages, rotations,
        this.inkSmoothEnabled, (done: number): boolean => {
          if (this.pdfImportCancelled) return false;
          this.pdfImportProgress = t('modules.pdf.module.preparedProgress', done, pages.length);
          return true;
        });
      if (!complete || this.pdfImportCancelled) return false;
      this.pdfImportProgress = '';
      const context = getContext(this) as common.UIAbilityContext;
      const base = this.coursewareName.replace(/\.(docx?|pptx?|ppsx?)$/i, '').slice(0, 100) || 'InkCanvas';
      const targets = await new picker.DocumentViewPicker(context).save({
        newFileNames: [base + '-InkCanvas.pdf']
      });
      if (targets.length === 0) return false;
      await copyDocumentFile(target, targets[0], this.originalDocument);
      this.pdfOrganizerOpen = false;
      this.finishPageExport(versions, pages, t('modules.other.visualizer.export.pdfExported', pages.length));
      return true;
    } catch (err) {
      const same = t('app.office.chooseDifferentTarget');
      if (!this.pdfImportCancelled) promptAction.showToast({ message:
        (err as Error).message === same ? same : t('modules.pdf.save.failedTitle') });
      return false;
    } finally {
      this.pdfImportProgress = '';
      this.pdfExportBusy = false;
      storage.delete(relative);
    }
  }

  // D8：保存批注 PDF——当前会话各页墨迹写为标准 INK 批注的 PDF 副本（沙箱）+ sidecar .icink（权威层）。
  private async saveAnnotatedCoursewarePdf(order: number[] | null = null, rotations: number[] = []): Promise<void> {
    if (this.pdfExportBusy || this.coursewareBusy) return;
    if (this.isWord() || this.isPresentation()) {
      await this.saveOfficePdf(order, rotations);
      return;
    }
    await this.writeDocumentPdf(order, rotations);
  }

  private async writeOrganizedPdf(target: string, order: number[], rotations: number[],
    ink: Map<number, InkStroke[]>): Promise<AnnotatedPdfResult> {
    this.officeRendererMounted = true;
    try {
      const copy = await organizePdf(this.officeSource, this.coursewareSourcePath, target + '.json',
        this.courseware.PageCount, order, rotations, ink, this.inkSmoothEnabled);
      this.writePdfBytes(target, copy.bytes);
      if (this.pdfSource.local) {
        const check = new CoursewarePdfSource(this.pdfBridge, true);
        try {
          if (await check.open(target) !== PdfOpenResult.Opened || check.PageCount !== order.length) {
            throw new Error('Invalid output');
          }
        } finally {
          check.close();
        }
      } else if (readPdfGeometries(target)?.length !== order.length) {
        throw new Error('Invalid output');
      }
      return { Ok: true, Limited: false, Annotations: copy.result.strokes, MarginLimited: copy.result.limited };
    } catch {
      throw new Error(t('app.pdf.organizerUnsafe'));
    }
  }

  private async writeDocumentPdf(order: number[] | null = null, rotations: number[] = []): Promise<boolean> {
    if (this.pdfExportBusy || this.coursewareKind !== 'pdf') return false;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return false;
    const versions = this.courseware.captureVersions();
    const storage = this.storage;
    if (storage === null || this.coursewareSourcePath.length === 0) {
      promptAction.showToast({ message: t('dialogs.toast.openPdfFirst'), duration: 2000 });
      return false;
    }
    const local = this.pdfSource.local;
    const encrypted = local && this.pdfSource.encrypted;
    const incremental = this.pdfSource.usesIncrementalSave;
    const editable = this.openedPdfPassword.length === 0 && !this.coursewarePrivate;
    if (local && (!this.pdfSource.canAnnotate || (!encrypted && !editable))) {
      promptAction.showToast({ message: t('modules.pdf.status.readOnly'), duration: 2500 });
      return false;
    }
    if (incremental && order !== null && (order.length !== this.courseware.PageCount ||
      order.some((page: number, index: number) => page !== index) || rotations.some((rotation: number) => rotation !== 0))) {
      promptAction.showToast({ message: t('app.pdf.organizerUnsafe'), duration: 2500 });
      return false;
    }
    const geometries = local ? [] : readPdfGeometries(this.coursewareSourcePath, this.openedPdfPassword);
    if (geometries === null) {
      promptAction.showToast({ message: t('dialogs.toast.pdfKitUnavailable'), duration: 2500 });
      return false;
    }
    const outputIndices = new Map<number, number>();
    if (order !== null) order.forEach((page: number, i: number) => { outputIndices.set(page, i); });
    const pages = new Map<number, InkStroke[]>();
    const placements = new Map<number, PagePlacement>();
    for (let i = 0; i < this.courseware.PageCount; i++) {
      if (order !== null && !outputIndices.has(i)) continue;
      const doc = this.courseware.pageDocument(i);
      if (doc.Strokes.length > 0) {
        pages.set(i, doc.Strokes.filter((stroke: InkStroke): boolean => stroke.Count > 0));
        const geometry = geometries[i];
        if (geometry !== undefined && geometry.DipWidth > 0 && geometry.DipHeight > 0) {
          const scale = 1000 / geometry.DipWidth;
          placements.set(i, containPlacement(1000, geometry.DipHeight * scale, geometry.DipWidth, geometry.DipHeight));
        }
      }
    }
    const relative = 'annotated-' + util.generateRandomUUID() + '.pdf';
    const target = storage.fullPathPublic(relative);
    const annotationPrefix = editable ? util.generateRandomUUID() : '';
    this.pdfExportBusy = true;
    try {
      const planned = !incremental &&
        (local || (order !== null && editable && fileIo.statSync(this.coursewareSourcePath).size <= MAX_DOCUMENT));
      const pageOrder: number[] = order ?? [];
      if (local && order === null) {
        for (let i = 0; i < this.courseware.PageCount; i++) pageOrder.push(i);
      }
      const result: AnnotatedPdfResult = incremental ?
        { Ok: true, Limited: false, Annotations: await this.writeIncrementalPdfInk(target, pages) } : planned ?
        await this.writeOrganizedPdf(target, pageOrder, rotations, pages) :
        await writeAnnotatedPdf(this.coursewareSourcePath, target, pages, geometries, placements,
          order, this.openedPdfPassword, rotations, annotationPrefix);
      if (!result.Ok || result.Limited) throw new Error(t('dialogs.toast.pdfExportFailed'));
      if (!incremental && !planned && editable && result.Annotations > 0) {
        const output = readPdfGeometries(target);
        if (output === null) throw new Error(t('app.pdf.outputGeometryUnreadable'));
        const metadata: PdfInkWriteRecord[] = [];
        const base64 = new util.Base64Helper();
        const keys = result.AnnotationKeys;
        pages.forEach((strokes: InkStroke[], index: number): void => {
          const outputIndex = order === null ? index : (outputIndices.get(index) ?? -1);
          if (outputIndex < 0 || strokes.length === 0) return;
          const sourceGeometry = geometries[index];
          const transform = pdfInkTransform(sourceGeometry, output[outputIndex], sourceGeometry.DipWidth / 1000);
          const pageKeys = keys?.get(index) ?? [];
          for (let i = 0; i < strokes.length; i++) {
            const stroke = transformPdfInk(strokes[i], transform);
            metadata.push({
              key: pageKeys[i], data: base64.encodeToStringSync(encodePdfInk([stroke])), layer: stroke.InkLayerIndex,
              contours: stroke.ShapeSource?.FilledContourLengths
            });
          }
        });
        this.officeRendererMounted = true;
        const bytes = await this.officeSource.writePdfInk(target, JSON.stringify(metadata));
        this.writePdfBytes(target, bytes);
      }
      const context = getContext(this) as common.UIAbilityContext;
      const base = this.coursewareName.replace(/\.pdf$/i, '').slice(0, 100);
      const name = base + (order === null ? t('modules.pdf.document.annotationSuffix') : '-InkCanvas') + '.pdf';
      if (!await savePickedDocument(context, { name, extension: '.pdf', type: t('modules.other.visualizer.export.pdfType'),
        output: target, original: this.originalDocument }, (destination: string) => this.confirmFileReplacement(destination),
        (destination: string) => this.offerFileRecovery(destination))) return false;
      this.pdfOrganizerOpen = false;
      this.finishPageExport(versions, order, !editable && !encrypted && result.Annotations > 0 ? t('dialogs.toast.pdfExportedEditable') :
        (result.MarginLimited ? t('dialogs.toast.pdfExportedMargin') :
          t('dialogs.toast.pdfExportedCount', result.Annotations)));
      return true;
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.pdfExportFailed') });
      return false;
    } finally {
      this.pdfExportBusy = false;
      storage.delete(relative);
      if (order !== null || local) storage.delete(relative + '.json');
    }
  }

  private async writeIncrementalPdfInk(target: string, pages: Map<number, InkStroke[]>): Promise<number> {
    const records: ProtectedPdfStroke[] = [];
    pages.forEach((strokes: InkStroke[], page: number) => {
      for (const stroke of strokes) {
        const color = stroke.Attributes.effectiveColor().packedArgb();
        if (color < 0x01000000) continue;
        const points: number[] = [];
        for (const point of stroke.Points) points.push(point.X, point.Y);
        if (points.length) records.push({ page, color, width: stroke.Attributes.BaseWidth, points });
      }
    });
    return await this.pdfSource.saveIncrementalInk(records, target);
  }

  private finishPageExport(versions: Map<number, number>, pages: number[] | null, message: string): void {
    const local = this.autoSaveCourseware();
    if (!local || !this.saveCoursewareBundle()) {
      // The external copy was written successfully even if local persistence failed.
      this.courseware.markExported(versions, pages);
      if (pages !== null && this.courseware.changedOutside(pages)) {
        promptAction.showToast({ message: t('app.pdf.organizerOmittedInk') });
        return;
      }
      if (!this.courseware.InkChanged) this.coursewareRecovery?.discard();
      if (local) return;
    }
    promptAction.showToast({ message: message });
  }

  private writePdfBytes(path: string, bytes: Uint8Array): void {
    const file = fileIo.openSync(path, fileIo.OpenMode.CREATE | fileIo.OpenMode.WRITE_ONLY | fileIo.OpenMode.TRUNC);
    try {
      const buffer = bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
      if (fileIo.writeSync(file.fd, buffer) !== bytes.byteLength) throw new Error(t('app.pdf.writeIncomplete'));
    } finally {
      fileIo.closeSync(file);
    }
  }

  private autoSaveCourseware(): boolean {
    return this.mode === 'courseware' && !this.pdfOrganizerImportOnly && this.settings.behavior.isAutoSaveStrokesInPowerPoint &&
      this.coursewareRecovery?.writable === true && !this.wordDirty && !this.coursewarePrivate;
  }

  private canSnapshotInk(): boolean {
    return this.mode !== 'courseware' || (!this.coursewarePrivate && this.coursewareRecovery?.writable === true);
  }

  private notifyRecoveryFailure(): void {
    if (this.coursewareRecoveryWarning) return;
    this.coursewareRecoveryWarning = true;
    if (this.scanBackground) this.checkpointNoticePending = true;
    else promptAction.showToast({ message: t('app.office.inkRecoveryUnavailable'), duration: 3200 });
  }

  private cancelCheckpointTimer(): void {
    if (this.coursewareCheckpointTimer >= 0) clearTimeout(this.coursewareCheckpointTimer);
    this.coursewareCheckpointTimer = -1;
  }

  private scheduleCoursewareCheckpoint(): void {
    if (this.scanBackground || this.coursewareCheckpointTimer >= 0 || !this.autoSaveCourseware()) return;
    const archive = this.coursewareRecovery;
    if (archive === null) return;
    this.coursewareCheckpointTimer = setTimeout((): void => {
      this.coursewareCheckpointTimer = -1;
      if (!this.autoSaveCourseware() || archive !== this.coursewareRecovery || this.scanBackground) return;
      void archive.checkpoint().then((saved: boolean): void => {
        if (archive !== this.coursewareRecovery) return;
        if (!saved) this.notifyRecoveryFailure();
        else if (archive.needsCheckpoint) this.scheduleCoursewareCheckpoint();
      });
    }, 400);
  }

  private flushCoursewareCheckpoint(): void {
    if (this.mode !== 'courseware') return;
    this.cancelCheckpointTimer();
    // A background transition may be the last event before the OS reclaims the window.
    // Finish only active ink at its last physical sample. Never commit a prediction or
    // synthesize a tap on an erase, selection, camera or navigation control.
    this.lastCoursewarePointers.forEach((sample: PointerSample, id: number) => {
      if (this.controller.liveStrokeFor(id) !== null) {
        this.touchInkHistory.end(id);
        this.controller.onPointerUp(sample);
      }
    });
    this.lastCoursewarePointers.clear();
    this.renderer?.clearPrediction();
    this.controller.FlushTouchLift();
    if (this.autoSaveCourseware() && this.coursewareRecovery?.flush() === false) this.notifyRecoveryFailure();
  }

  private detachCoursewareRecovery(discard: boolean): void {
    this.cancelCheckpointTimer();
    this.lastCoursewarePointers.clear();
    if (discard && this.coursewareRecovery?.discard() === false) this.notifyRecoveryFailure();
    this.coursewareRecovery?.stop();
    this.coursewareRecovery = null;
    this.wordLayoutDigest = '';
  }

  private saveCoursewareBundle(): boolean {
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null || !this.coursewareRecovery?.writable || this.wordDirty) return false;
    this.cancelCheckpointTimer();
    if (!this.coursewareRecovery.save()) {
      promptAction.showToast({ message: t('dialogs.toast.coursewareSaveFailed') });
      return false;
    }
    this.coursewareRecoveryWarning = false;
    return true;
  }

  private async restoreCoursewareBundle(fingerprint: string, kind: string, allow: boolean): Promise<CoursewareRecovery | null> {
    if (this.storage === null) return null;
    const archive = new CoursewareRecovery(fingerprint, kind, new CoursewareVault(this.storage), allow);
    archive.read();
    let recover = false;
    let acceptLegacy = false;
    try {
      if (archive.pendingPages > 0) {
        const choice = await this.getUIContext().getPromptAction().showDialog({
          title: t('app.office.inkRecoveryTitle'),
          message: t('app.office.inkRecoveryMessage', archive.pendingPages),
          buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' },
            { text: t('app.office.restoreInk'), color: '#0067C0' },
            { text: t('dialogs.common.discardChanges'), color: '#AC2C21' }]
        });
        if (choice.index !== 1 && choice.index !== 2) return null;
        recover = choice.index === 1;
      }
      if (!recover && (archive.legacyWord || archive.privateLegacy)) {
        const choice = await this.getUIContext().getPromptAction().showDialog({
          title: t('app.office.restoreInk'),
          message: t(archive.privateLegacy ? 'app.office.legacyPrivateInk' : 'app.office.legacyInkLayout'),
          buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' },
            { text: t('app.office.restoreInk'), color: '#0067C0' },
            { text: t('dialogs.common.open'), color: '#0067C0' }]
        });
        if (choice.index !== 1 && choice.index !== 2) return null;
        acceptLegacy = choice.index === 1;
      }
    } catch { return null; }
    archive.select(recover, acceptLegacy);
    return archive;
  }

  private async verifyWordLayout(archive: CoursewareRecovery, index: number, digest: string): Promise<void> {
    await archive.verifyWord(index, digest, async (page: number): Promise<string> => {
      const frame = await this.officeSource.jpeg(page);
      return await coursewareDataFingerprint(frame.data);
    });
  }

  private handleKey(event: KeyEvent): void {
    let alt = false;
    let ctrl = false;
    let shift = false;
    try {
      if (event.getModifierKeyState !== undefined) {
        alt = event.getModifierKeyState(['Alt']);
        ctrl = event.getModifierKeyState(['Ctrl']);
        shift = event.getModifierKeyState(['Shift']);
      }
    } catch (e) {
      return;
    }
    this.ctrlHeld = ctrl;
    this.shiftHeld = shift;
    if (event.type !== KeyType.Down) {
      return;
    }
    const code = event.keyCode;
    if (code === KeyCode.KEYCODE_ESCAPE) {
      this.onBackPress();
      return;
    }
    if (this.settingsOpen && ctrl && code === KeyCode.KEYCODE_F) {
      this.settingsSearching = true;
      return;
    }
    if (this.openingDocumentName || this.yesNoOpen || (this.incomingCourseware && this.canReceiveDocument()) || this.assistantLibraryOpen ||
      this.scanOpen || this.assistantOpen || this.pdfImportProgress.length > 0 || this.settingsOpen ||
      this.coursewarePasswordOpen || this.mobileSheet || this.libraryOpen || this.cloudOpen || this.cloudWatchOpen || this.cloudScreenModal ||
      (this.mode === 'courseware' && (this.coursewareBusy || this.pdfExportBusy))) return;
    if (this.wordEditorOpen) {
      if (ctrl && code === KeyCode.KEYCODE_S) void this.saveWordCopy();
      return;
    }
    if (this.officeTextOpen || this.officeSlidesOpen || this.officeNotesOpen ||
      this.pptMediaListOpen || this.pptMediaPath.length > 0 || this.pdfOrganizerOpen) return;
    if (this.mode === 'courseware' && (this.isWord() || this.isPresentation()) && !this.overlayBlocksInk() &&
      ctrl && (code === KeyCode.KEYCODE_F || code === KeyCode.KEYCODE_G)) {
      void this.openOfficeSlides(code === KeyCode.KEYCODE_F);
      return;
    }
    if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && !this.overlayBlocksInk()) {
      if (ctrl && code === KeyCode.KEYCODE_F) {
        this.openPdfSearch();
        return;
      }
      if (this.pdfSearchOpen && !(ctrl && code === KeyCode.KEYCODE_S)) {
        if (code === KeyCode.KEYCODE_F3) this.stepPdfSearch(shift ? -1 : 1);
        return;
      }
    }
    if (this.presentationFullscreen) {
      if (code === KeyCode.KEYCODE_DPAD_LEFT || code === KeyCode.KEYCODE_PAGE_UP) {
        void this.showCoursewarePage(this.coursewareIndex - 1);
      } else if (code === KeyCode.KEYCODE_DPAD_RIGHT || code === KeyCode.KEYCODE_PAGE_DOWN ||
        code === KeyCode.KEYCODE_SPACE) {
        void this.advancePresentation();
      }
      return;
    }
    if (this.mode === 'courseware' && ctrl && code === KeyCode.KEYCODE_S) {
      if (this.isWord() && (shift || this.wordEditorOpen || this.courseware.manifest().Slides.length === 0)) {
        void this.saveWordCopy();
      } else void this.saveAnnotatedCoursewarePdf();
      return;
    }
    if (this.mode === 'courseware' && !alt && !ctrl && !this.overlayBlocksInk()) {
      switch (code) {
        case KeyCode.KEYCODE_DPAD_LEFT:
        case KeyCode.KEYCODE_DPAD_UP:
        case KeyCode.KEYCODE_PAGE_UP: void this.showCoursewarePage(this.coursewareIndex - 1); return;
        case KeyCode.KEYCODE_DPAD_RIGHT:
        case KeyCode.KEYCODE_DPAD_DOWN:
        case KeyCode.KEYCODE_PAGE_DOWN:
        case KeyCode.KEYCODE_SPACE: void this.advancePresentation(); return;
        case KeyCode.KEYCODE_MOVE_HOME: void this.showCoursewarePage(0); return;
        case KeyCode.KEYCODE_MOVE_END: void this.showCoursewarePage(this.coursewareCount - 1); return;
      }
    }
    if (this.boardOpen && ctrl && code === KeyCode.KEYCODE_0) {
      this.resetBoardView();
    } else if (ctrl && code === KeyCode.KEYCODE_Z) {
      this.undoAction();
    } else if (ctrl && code === KeyCode.KEYCODE_Y) {
      this.redoAction();
    } else if (ctrl && code === KeyCode.KEYCODE_E) {
      this.handleAction('clear');
    } else if (alt && code === KeyCode.KEYCODE_D) {
      this.handleAction('pen');
    } else if (alt && code === KeyCode.KEYCODE_E) {
      this.handleAction('eraserCircle');
    } else if (alt && code === KeyCode.KEYCODE_S) {
      this.handleAction('select');
    } else if (alt && code === KeyCode.KEYCODE_B) {
      this.handleAction('board');
    } else if (alt && code === KeyCode.KEYCODE_V) {
      this.handleAction('fold');
    } else if (alt && code === KeyCode.KEYCODE_Q) {
      this.handleAction('mouse');
    } else if (!alt && !ctrl && code === KeyCode.KEYCODE_Q) {
      if (this.selectedId === 'select' && !this.boardOpen) {
        this.triggerMagicLasso();
      }
    } else if (alt && code === KeyCode.KEYCODE_A) {
      this.openAiCapture(0);
    }
  }

  private boardMediaPath(asset: BoardAsset): string {
    const cached = this.mediaPaths.get(asset.Id);
    if (cached !== undefined) {
      return this.mediaCache?.fullPathPublic(cached) ?? '';
    }
    if (this.mediaCache === null) {
      return '';
    }
    try {
      const helper = new util.Base64Helper();
      const bytes = helper.decodeSync(asset.Data);
      const relative = 'board-media-' + util.generateRandomUUID() + '.' + (videoExtension(asset.ContentType) || 'mp4');
      const buffer = bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
      if (this.mediaCache.writeBytes(relative, buffer)) {
        this.mediaPaths.set(asset.Id, relative);
        return this.mediaCache.fullPathPublic(relative);
      }
    } catch (e) {
      return '';
    }
    return '';
  }

  private decodeBoardAsset(asset: BoardAsset): image.PixelMap | null {
    const cached = this.boardPixelMaps.get(asset.Id);
    if (cached?.data === asset.Data) return cached.pixelMap;
    try {
      const helper = new util.Base64Helper();
      const bytes = helper.decodeSync(asset.Data);
      const source = image.createImageSource(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer);
      try {
        const pixelMap = source.createPixelMapSync();
        this.cacheBoardImage(asset, pixelMap);
        return pixelMap;
      } finally { void source.release(); }
    } catch (e) {
      return null;
    }
  }

  private cacheBoardImage(asset: BoardAsset, imageValue: image.PixelMap): void {
    const previous = this.boardPixelMaps.get(asset.Id);
    this.boardPixelMaps.set(asset.Id, { data: asset.Data, pixelMap: imageValue });
    if (previous !== undefined && previous.pixelMap !== imageValue) {
      setTimeout(() => { void previous.pixelMap.release().catch(() => {}); }, 0);
    }
  }

  private releaseBoardPixelMaps(): void {
    this.boardPaintCache = null;
    this.boardPdfTiles.reset();
    this.boardPixelMaps.forEach((entry: BoardImageCacheEntry) => {
      void entry.pixelMap.release().catch(() => {});
    });
    this.boardPixelMaps.clear();
    this.videoControllers.clear();
    this.mediaPaths.forEach((relative: string) => { this.mediaCache?.delete(relative); });
    this.mediaPaths.clear();
  }

  // BoardAsset.Transform（行向量 3x2）→ Matrix4：经 renderMatrix4Values 共轭到
  // ArkUI .transform() 的组件中心锚点，精确复刻 C# RenderTransformOrigin(0,0)。
  private boardAssetMatrix(asset: BoardAsset): matrix4.Matrix4Transit {
    return this.boardObjectMatrix(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform);
  }

  private boardObjectMatrix(left: number, top: number, width: number, height: number,
    transform: number[] | null): matrix4.Matrix4Transit {
    // Component layout and ink are in vp. A raw ArkUI Matrix4 translates in
    // physical pixels. Convert the translation only, after pivot adjustment.
    const v = renderMatrix4Values(left, top, width, height, appendTransform(transform, this.boardView),
      this.getUIContext().vp2px(1));
    return matrix4.init([
      v[0], v[1], v[2], v[3],
      v[4], v[5], v[6], v[7],
      v[8], v[9], v[10], v[11],
      v[12], v[13], v[14], v[15]
    ]);
  }

  private videoControllerFor(asset: BoardAsset): VideoController {
    const cached = this.videoControllers.get(asset.Id);
    if (cached !== undefined) {
      return cached;
    }
    const controller = new VideoController();
    this.videoControllers.set(asset.Id, controller);
    return controller;
  }

  // 回到该页时恢复播放位置；离开前正在播放则继续播放（需真机核对首帧/seek 行为）。
  private restoreVideoPosition(asset: BoardAsset): void {
    const controller = this.videoControllers.get(asset.Id);
    if (controller === undefined) {
      return;
    }
    try {
      const position = this.videoPositions.get(asset.Id);
      if (position !== undefined && position > 0) {
        controller.setCurrentTime(position);
      }
      if (!this.scanBackground && this.videoPlaying.get(asset.Id) === true) {
        controller.start();
      }
    } catch (e) {
      void e;
    }
  }

  private remainingBoardBytes(): number {
    let budget = MAX_BOARD_BYTES;
    for (const source of this.collectBoardPdfSources().values()) budget -= source.Bytes.length;
    const documents: BoardDocument[] = [this.mainBoard];
    if (this.sideBoard !== null) documents.push(this.sideBoard);
    for (const document of documents) {
      for (const page of document.Pages) {
        for (const asset of page.Images.concat(page.Media)) {
          budget -= Math.floor(asset.Data.length * 0.75) + Math.floor((asset.PosterData ?? '').length * 0.75);
          if (asset.Metadata !== undefined && isLabChartMetadata(asset.Metadata)) {
            budget -= labUtf8Length(JSON.stringify(asset.Metadata));
          }
        }
      }
    }
    return budget;
  }

  private collectBoardPdfSources(): Map<string, VerifiedBoardPdf> {
    const sources = new Map<string, VerifiedBoardPdf>();
    this.mainBoard.collectPdfSources(this.mainBoard.Pages.map((_, i: number) => i), sources);
    const side = this.sideBoard;
    if (side !== null) side.collectPdfSources(side.Pages.map((_, i: number) => i), sources);
    else this.boardArchive?.collectRetainedSidePdfSources(sources);
    return sources;
  }

  // Respect the same Word save prompt when moving from a document to the board
  // via scan/assistant actions as when closing that document explicitly.
  private async prepareBoardInsertion(): Promise<boolean> {
    if (this.mode === 'courseware') {
      if (this.coursewareBusy || this.presentationWindowChanging || this.pdfExportBusy) return false;
      this.coursewareBusy = true;
      try {
        if (!await this.confirmLeavingCourseware()) return false;
      } finally { this.coursewareBusy = false; }
      this.exitCourseware(false, true, true);
      if (this.mode === 'courseware') return false;
    }
    if (!this.boardOpen) this.openBoard();
    return this.mode === 'board';
  }

  private async insertPaperScans(pages: ScanPreview[], asPages: boolean): Promise<boolean> {
    if (!pages.length || this.boardFileBusy || this.controller.ActiveStroke !== null) {
      throw new Error(t('modules.other.visualizer.export.boardBusy'));
    }
    if (asPages && this.board.PageCount + pages.length > BoardDocument.MAX_PAGES) {
      throw new Error(t('modules.pdf.pageRange.exceedsCapacity'));
    }
    let bytes = 0;
    for (const page of pages) bytes += Math.floor(page.encoded.length * 0.75);
    if (bytes > this.remainingBoardBytes()) throw new Error(t('modules.pdf.module.importTooLarge'));
    if (!await this.prepareBoardInsertion()) return false;
    if (!asPages) {
      const page = pages[0];
      this.addBoardMedia('scan-' + util.generateRandomUUID(), 'jpg', page.encoded, 'image/jpeg',
        page.width, page.height, false);
      this.closeVisualizerParentAfterInsert();
      return true;
    }
    const prepared: BoardPageInput[] = [];
    const area = this.boardArea();
    for (const page of pages) {
      const scale = Math.min(area.width * 0.94 / page.width, area.height * 0.94 / page.height);
      const width = page.width * scale;
      const height = page.height * scale;
      const id = 'scan-' + util.generateRandomUUID();
      const asset: BoardAsset = {
        Id: id, Name: id + '.jpg', Data: page.encoded, ContentType: 'image/jpeg',
        Left: area.centerX - width / 2, Top: area.centerY - height / 2,
        Width: width, Height: height, LayerOrder: null, Opacity: 1, Transform: null
      };
      prepared.push({ Name: t('modules.other.visualizer.window.photoName', prepared.length + 1),
        Strokes: [], Images: [asset] });
    }
    this.rememberBoardPage();
    if (!this.board.insertPagesAfterCurrent(prepared)) throw new Error(t('modules.other.visualizer.export.boardRejected'));
    this.syncBoard();
    this.closeVisualizerParentAfterInsert();
    return true;
  }

  private closeVisualizerParentAfterInsert(): void {
    if (!this.scanOpen || !this.scanCameraFirst) return;
    this.toolsOpen = false;
    this.mobileSheet = '';
    this.mobileParents = [];
  }

  private mountPaperRenderer(): () => void {
    this.scanRendererUsers++;
    this.scanRendererMounted = true;
    let released = false;
    return () => {
      if (released) return;
      released = true;
      this.scanRendererUsers--;
      this.scanRendererMounted = this.scanRendererUsers !== 0;
    };
  }

  private async insertBoardImage(): Promise<void> {
    await this.chooseBoardMedia(false);
  }

  private async insertBoardVideo(): Promise<void> {
    await this.chooseBoardMedia(true);
  }

  private async chooseBoardMedia(video: boolean): Promise<void> {
    if (this.boardFileBusy || this.storage === null) return;
    this.boardFileBusy = true;
    const page = this.board.Current;
    try {
      let picked: picker.PhotoSelectResult;
      try {
        picked = await new picker.PhotoViewPicker().select({
          MIMEType: video ? picker.PhotoViewMIMETypes.VIDEO_TYPE : picker.PhotoViewMIMETypes.IMAGE_TYPE,
          maxSelectNumber: 1
        });
      } catch { return; }
      if (!picked.photoUris.length || page !== this.board.Current) return;
      const uri = picked.photoUris[0];
      const budget = this.remainingBoardBytes();
      const selected = video ? await readBoardMovie(uri, budget) :
        await readBoardPhoto(uri, this.settings.canvas.isCompressPicturesUploaded ? COMPRESS_MAX_DIM : 0, budget);
      if (page !== this.board.Current || !await this.prepareBoardInsertion()) return;
      if (selected.bytes > this.remainingBoardBytes()) throw new Error(t('modules.pdf.module.importTooLarge'));
      this.addBoardMedia((video ? 'vid-' : 'img-') + util.generateRandomUUID(), selected.extension,
        selected.data, selected.type, selected.width, selected.height, video);
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message ||
        t(video ? 'dialogs.toast.videoImportFailed' : 'modules.infinite.window.insertImageFailed'), duration: 2200 });
    } finally { this.boardFileBusy = false; }
  }

  private addBoardMedia(id: string, extension: string, data: string, type: string, width: number, height: number,
    video: boolean, metadata?: string, preparedImage?: image.PixelMap, aboveInk: boolean = false): BoardAsset {
    const page = this.board.Current;
    const area = this.boardArea();
    const center = transformPointByMatrix(invertMatrix(this.controller.ViewTransform), area.centerX, area.centerY);
    const box = fitBoardMedia(width, height, center.X, center.Y, area.width, area.height, this.viewScale());
    const inserted: BoardAsset = {
      Id: id, Name: id + '.' + extension, Data: data, ContentType: type, Metadata: metadata,
      Left: box.left, Top: box.top, Width: box.width, Height: box.height,
      LayerOrder: aboveInk ? this.controller.NextLayerOrder() : null,
      NaturalWidth: width, NaturalHeight: height, Opacity: 1, Transform: null
    };
    const assets = (): BoardAsset[] => video ? page.Media : page.Images;
    if (preparedImage !== undefined) this.cacheBoardImage(inserted, preparedImage);
    assets().push(inserted);
    page.History.push({
      name: video ? 'insert video' : 'insert image',
      redo: (): void => {
        if (assets().indexOf(inserted) < 0) assets().push(inserted);
      },
      undo: (): void => {
        const index = assets().indexOf(inserted);
        if (index >= 0) assets().splice(index, 1);
      }
    });
    this.controller.MarkLayerOrderDirty();
    this.boardImagesVersion++;
    this.refreshScene();
    return inserted;
  }

  private openPhysicsLab(asset: BoardAsset | null = null): void {
    if (!this.physicsLabAvailable) return;
    this.physicsFrame = null;
    this.physicsDataset = null;
    this.physicsPendingSelection = null;
    this.physicsEditing = null;
    if (asset !== null) {
      const chart = decodeLabChartMetadata(asset.Metadata ?? '');
      if (chart === null) return;
      this.physicsFrame = chart.frame;
      this.physicsDataset = chart.dataset ?? null;
      this.physicsEditing = asset;
    }
    this.physicsLabOpen = true;
  }

  private closePhysicsLab(): void {
    this.stopLabPairing();
    this.physicsLabOpen = false;
    this.physicsFrame = null;
    this.physicsDataset = null;
    this.physicsEditing = null;
    const inserted = this.physicsPendingSelection;
    this.physicsPendingSelection = null;
    if (inserted !== null) {
      setTimeout(() => {
        if (!this.physicsLabOpen && this.boardOpen && this.board.Current.Images.includes(inserted) &&
          this.controller.ActiveStroke === null) {
          this.handleAction('select');
          this.controller.SelectElement(inserted.Id);
        }
      }, 0);
    }
  }

  private shareLabChart(grant: LabPresentationGrant, frame: LabFrame): Promise<boolean> {
    const target = grant.target;
    if (!this.physicsLabOpen || (target !== 'lab' && target !== 'cloud') || this.scanBackground ||
      !grant.permits(frame) || !this.labShareAvailable(target)) return Promise.resolve(false);
    if (target === 'cloud') this.stopCloudScreen();
    this.stopLabPairing();
    this.physicsGrant = grant;
    this.physicsPairFrame = frame;
    return new Promise<boolean>((resolve) => {
      this.physicsPairResult = resolve;
      if (target === 'lab') {
        this.physicsLabLink = new InkCastLabLink(grant);
        this.physicsPairing = true;
        this.physicsPairingVisible = true;
      } else {
        this.physicsCloudOpen = true;
        this.physicsCloudStatus = '';
      }
    });
  }

  private async loginLabCloud(grant: LabPresentationGrant, endpoint: string, email: string, password: string): Promise<void> {
    const frame = this.physicsPairFrame;
    if (this.physicsGrant !== grant || !this.physicsCloudOpen || this.physicsCloudBusy || frame === null ||
      !grant.permits(frame) || !this.labShareAvailable('cloud')) return;
    const session = new CloudLabPresentation();
    this.physicsCloud = session;
    this.physicsCloudBusy = true;
    this.physicsCloudStatus = '';
    session.onClosed = () => { if (this.physicsCloud === session) this.stopLabPairing(true, grant); };
    const ready = await session.start(endpoint, email, password, frame, grant);
    if (this.physicsGrant !== grant || this.physicsCloud !== session) return;
    if (!grant.valid || !this.labShareAvailable('cloud')) {
      this.stopLabPairing(true, grant);
      return;
    }
    this.physicsCloudBusy = false;
    if (!ready) {
      this.physicsCloud = null;
      this.physicsCloudStatus = t('app.presentation.invalid');
      return;
    }
    this.physicsCloudOpen = false;
    const resolve = this.physicsPairResult;
    this.physicsPairResult = null;
    if (resolve !== null) resolve(true);
  }

  private labPairingReady(grant: LabPresentationGrant, link: InkCastLabLink): void {
    if (this.physicsGrant !== grant || this.physicsLabLink !== link || !this.physicsPairing || !this.physicsLabOpen) return;
    if (!grant.valid || !this.labShareAvailable('lab')) {
      this.stopLabPairing(true, grant);
      return;
    }
    this.physicsPairingVisible = false;
    const resolve = this.physicsPairResult;
    this.physicsPairResult = null;
    if (resolve !== null) resolve(true);
  }

  private stopLabPairing(notify: boolean = false, expected: LabPresentationGrant | null = null): void {
    const grant = this.physicsGrant;
    if (expected !== null && grant !== expected) return;
    this.physicsGrant = null;
    grant?.revoke();
    this.physicsPairing = false;
    this.physicsPairingVisible = false;
    this.physicsPairFrame = null;
    this.physicsCloudOpen = false;
    this.physicsCloudBusy = false;
    const cloud = this.physicsCloud;
    this.physicsCloud = null;
    if (cloud !== null) void cloud.stop();
    this.physicsLabLink.bind(null);
    const resolve = this.physicsPairResult;
    this.physicsPairResult = null;
    if (resolve !== null) resolve(false);
    if (notify && grant !== null && this.physicsLabOpen) this.physicsNavigation.sharingEnded(grant);
  }

  private async insertLabChart(encoded: string, frame: LabFrame, dataset?: LabFrame): Promise<boolean> {
    if (!this.physicsLabOpen || this.boardFileBusy || this.controller.ActiveStroke !== null) return false;
    const metadata = encodeLabChartMetadata(frame, dataset);
    if (!metadata.length) return false;
    const bytes = new util.Base64Helper().decodeSync(encoded);
    const editing = this.physicsEditing;
    const reclaimed = editing === null ? 0 :
      Math.floor(editing.Data.length * 0.75) + labUtf8Length(JSON.stringify(editing.Metadata ?? ''));
    if (bytes.length > 2 * 1024 * 1024 ||
      bytes.length + labUtf8Length(JSON.stringify(metadata)) > this.remainingBoardBytes() + reclaimed) {
      promptAction.showToast({ message: t('modules.pdf.module.importTooLarge'), duration: 2000 });
      return false;
    }
    const source = image.createImageSource(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer);
    let prepared: image.PixelMap | null = null;
    try {
      const properties = await source.getImageInfo();
      const size = properties.size;
      if (properties.mimeType !== 'image/png' || Math.min(size.width, size.height) < 1 ||
        Math.max(size.width, size.height) > 4096 || size.width * size.height > 8388608 ||
        !this.physicsLabOpen || !await this.prepareBoardInsertion()) return false;
      prepared = await source.createPixelMap();
      if (!this.physicsLabOpen || !this.boardOpen || this.physicsEditing !== editing) return false;
      if (editing === null) {
        this.physicsPendingSelection = this.addBoardMedia('lab-' + util.generateRandomUUID(), 'png', encoded, 'image/png', size.width, size.height,
          false, metadata, prepared, true);
        prepared = null;
      } else {
        const page = this.board.Current;
        if (!page.Images.includes(editing)) return false;
        const previousData = editing.Data;
        const previousMetadata = editing.Metadata;
        const previousWidth = editing.NaturalWidth;
        const previousHeight = editing.NaturalHeight;
        const redo = (): void => {
          editing.Data = encoded;
          editing.Metadata = metadata;
          editing.NaturalWidth = size.width;
          editing.NaturalHeight = size.height;
        };
        redo();
        this.cacheBoardImage(editing, prepared);
        prepared = null;
        page.History.push({ name: t('app.presentation.labTitle'), redo, undo: () => {
          editing.Data = previousData;
          editing.Metadata = previousMetadata;
          editing.NaturalWidth = previousWidth;
          editing.NaturalHeight = previousHeight;
        } });
        this.boardImagesVersion++;
        this.refreshScene();
      }
      return true;
    } catch {
      promptAction.showToast({ message: t('modules.infinite.window.insertImageFailed'), duration: 2000 });
      return false;
    } finally {
      if (prepared !== null) await prepared.release().catch(() => {});
      await source.release();
    }
  }

  private applyGestures(): void {
    this.pdfPanPoints.clear();
    const useBoardGestures = this.boardOpen && this.settings.gesture.AutoSwitchTwoFingerGesture;
    this.controller.MultiTouchEnabled = this.mode !== 'courseware' && !useBoardGestures && this.settings.gesture.isEnableMultiTouchMode;
    this.controller.ConfigureGestures(
      this.mode !== 'courseware' && this.settings.gesture.isEnableTwoFingerZoom,
      this.mode !== 'courseware' && this.settings.gesture.isEnableTwoFingerTranslate,
      this.mode !== 'courseware' && this.settings.gesture.isEnableTwoFingerRotation
    );
    // 缩放阻尼：吸收 88% 的对数缩放增量，死区 2 vp。
    this.controller.ZoomDamping = 0.88;
    this.controller.ZoomDeadZone = 2;
  }

  // 手写笔手势（双击 doubleTap / 轻捏 squeeze）工具轮转：画笔类（铅笔/荧光笔/形状/漫游）
  // → 区域橡皮 → 选择 → 回到铅笔。荧光笔/整笔擦/套索擦等不在环内，经 else 分支先进入区域橡皮，
  // 随后沿环回到铅笔，不存在死循环或不可达状态。
  // 轮转直接复用现有 handleAction(id)，完整沿用其工具状态、面板与 UI 逻辑，不另写一套切换；
  // 当前工具状态取自 controller.Tool（与工具栏选中态同源）。
  private rotateToolByStylusGesture(): void {
    // 切工具瞬间活体笔画即将提交/已不存在，先清预测段，避免旧颜色旧宽度的临时段残留到新工具帧。
    if (this.renderer !== null) {
      this.renderer.clearPrediction();
    }
    const tool = this.controller.Tool;
    let nextId: string;
    if (tool === InkTool.Select) {
      nextId = 'pen';
    } else if (tool === InkTool.Eraser) {
      nextId = 'select';
    } else {
      nextId = 'eraser';
    }
    this.handleAction(nextId);
  }

  // 订阅手写笔手势；设置关闭或设备不支持时由 StylusBinding 内部静默降级。
  private setupStylusGesture(): void {
    if (!this.settings.gesture.isEnableStylusGesture) {
      return;
    }
    // 重复进入先释放旧订阅，避免同一手势注册多份回调导致轮转触发多次。
    this.releaseStylusGesture();
    this.stylusBinding = new StylusBinding();
    // 现有设置结构未提供区分双击/轻捏的独立开关位，故两种手势当前触发同一轮转；
    // 回调入口已按手势分开预留，未来可分别绑定不同行为。
    this.stylusBinding.on('doubleTap', () => {
      this.rotateToolByStylusGesture();
    });
    this.stylusBinding.on('squeeze', () => {
      this.rotateToolByStylusGesture();
    });
  }

  // 释放手写笔手势订阅，与 setupStylusGesture 成对，避免监听泄漏。
  private releaseStylusGesture(): void {
    if (this.stylusBinding !== null) {
      this.stylusBinding.release();
      this.stylusBinding = null;
    }
  }

  private boardBackgroundColor(paper: number = this.boardBackground): string {
    if (paper === BoardBackground.Black) return '#FF1F1F1F';
    if (paper === BoardBackground.Green) return '#FF1E3B2F';
    if (paper === BoardBackground.Cream) return '#FFF5EFDC';
    return '#FFF2F2F2';
  }

  private previewBoardPage(index: number, width: number, height: number): BoardPreview {
    const page = this.board.Pages[index] ?? this.board.Current;
    const kind = boardPaper(page.Paper, this.board.Background);
    const paper = this.boardBackgroundColor(kind);
    const name = page.Name ? (index + 1) + ' · ' + page.Name : t('app.board.pageLabel', index + 1);
    const items: PreviewItem[] = [];
    let budget = 2 * 1024 * 1024;
    for (const asset of page.Images.concat(page.Media).slice(0, 32)) {
      const box = transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform);
      const picture = asset.ContentType.startsWith('image/') ? asset.Data : asset.PosterData ?? '';
      let source = '';
      if (picture.length > 0 && picture.length <= budget) {
        budget -= picture.length;
        source = 'data:' + (asset.ContentType.startsWith('image/') ? asset.ContentType : 'image/jpeg') + ';base64,' + picture;
      }
      items.push({ box: box, label: asset.Name, source: source });
    }
    const objects = boardNativeText(page.TextObjects, false).concat(boardNativeText(page.FormulaObjects, true));
    for (const object of objects.slice(0, 40 - items.length)) {
      const box = transformedBounds(object.Left, object.Top, object.Width, object.Height, object.Transform);
      items.push({ box: box, label: object.Content || object.Latex, source: '' });
    }
    return boardPreview(name, paper, page.Document.Strokes, items, width, height,
      page.SlideSize ?? page.Viewport ?? [this.windowWidth, this.windowHeight], backgroundName(kind),
      page.SlideSize === undefined ? undefined : boardDocumentBounds(page));
  }

  private hasBoardGrid(): boolean {
    return this.boardBackground === BoardBackground.Grid || this.boardBackground === BoardBackground.Dotted ||
      this.boardBackground === BoardBackground.Lined ||
      this.boardBackground === BoardBackground.Coordinate;
  }

  private setBoardPaper(background: BoardBackground): void {
    this.board.Current.Paper = backgroundName(background);
    this.boardBackground = background;
    this.applyInkColor();
    if (this.hasBoardGrid()) this.drawBoardGrid();
  }

  // G1 套索擦覆盖层：闭合路径 + 虚线描边 + 35α 填充（视图 DIP，与控制器 LassoPath 同坐标）。
  private drawLassoOverlay(): void {
    const lasso = this.controller.IsLassoErasing && this.controller.LassoPath.length >= 2;
    const selection = this.controller.MarqueePath;
    const effectsVisible = lasso || selection !== null || this.controller.DotAnimations.length > 0;
    if (!this.inkEffectsVisible && !effectsVisible) return;
    this.inkEffectsVisible = effectsVisible;
    const context = this.lassoContext;
    context.clearRect(0, 0, this.windowWidth, this.windowHeight);
    if (!lasso && selection === null) return;
    context.beginPath();
    if (selection !== null) {
      context.moveTo(selection[0], selection[1]);
      for (let i = 2; i < selection.length; i += 2) context.lineTo(selection[i], selection[i + 1]);
    } else {
      const path = this.controller.LassoPath;
      context.moveTo(path[0].X, path[0].Y);
      for (let i = 1; i < path.length; i++) context.lineTo(path[i].X, path[i].Y);
    }
    context.closePath();
    context.fillStyle = '#230067C0';
    context.fill(selection !== null ? 'evenodd' : 'nonzero');
    context.strokeStyle = '#FF0067C0';
    context.setLineDash([8, 6]);
    context.lineWidth = 1.5;
    context.stroke();
    context.setLineDash([]);
  }

  // G6 落点成形动画：覆盖层画 Preview 首点（世界→视图，半径随过渡宽度）。
  private drawDotAnimations(): void {
    const animations = this.controller.DotAnimations;
    if (animations.length === 0) {
      return;
    }
    const context = this.lassoContext;
    const view = this.controller.ViewTransform;
    for (let i = 0; i < animations.length; i++) {
      const preview = animations[i].Preview;
      if (preview.Count === 0) {
        continue;
      }
      const p = preview.Points[0];
      const screen = transformPointByMatrix(view, p.X, p.Y);
      const scale = Math.sqrt(Math.abs(view.M11 * view.M22 - view.M12 * view.M21));
      const radius = Math.max(0.5, p.Width / 2) * Math.max(0.1, scale);
      context.beginPath();
      context.arc(screen.X, screen.Y, radius, 0, Math.PI * 2);
      const packed = preview.Attributes.Color.packedArgb();
      context.fillStyle = '#' + (packed >>> 0).toString(16).padStart(8, '0');
      context.fill();
    }
  }

  private ensureDotTimer(): void {
    if (this.dotTimer >= 0 || this.controller.DotAnimations.length === 0) {
      return;
    }
    this.dotTimer = setInterval(() => {
      this.controller.AdvanceDotAnimations(16);
      if (this.controller.DotAnimations.length === 0 && this.dotTimer >= 0) {
        clearInterval(this.dotTimer);
        this.dotTimer = -1;
      }
      this.refreshScene();
    }, 16);
  }

  private drawBoardGrid(): void {
    const width = this.windowWidth;
    const height = this.windowHeight;
    if (width <= 0 || height <= 0) return;
    const spacing = Math.max(12, this.board.Current.GridSpacing ?? this.board.GridSpacing);
    const view = this.controller.ViewTransform;
    this.boardGridContext.clearRect(0, 0, width, height);
    const slide = this.board.Current.SlideSize;
    if (slide !== undefined) {
      this.boardGridContext.strokeStyle = this.darkShapePaper() ? '#88F0F5F8' : '#88506576';
      this.boardGridContext.lineWidth = 1;
      this.strokeBoardGridLine(view, 0, 0, slide[0], 0);
      this.strokeBoardGridLine(view, slide[0], 0, slide[0], slide[1]);
      this.strokeBoardGridLine(view, slide[0], slide[1], 0, slide[1]);
      this.strokeBoardGridLine(view, 0, slide[1], 0, 0);
    }
    if (!this.hasBoardGrid()) return;
    const inverse = invertMatrix(view);
    const corners = [
      transformPointByMatrix(inverse, 0, 0),
      transformPointByMatrix(inverse, width, 0),
      transformPointByMatrix(inverse, width, height),
      transformPointByMatrix(inverse, 0, height)
    ];
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const point of corners) {
      minX = Math.min(minX, point.X);
      minY = Math.min(minY, point.Y);
      maxX = Math.max(maxX, point.X);
      maxY = Math.max(maxY, point.Y);
    }
    this.boardGridContext.strokeStyle = 'rgba(92, 113, 121, 0.22)';
    this.boardGridContext.lineWidth = 1;
    const xScale = Math.hypot(view.M11, view.M12);
    const yScale = Math.hypot(view.M21, view.M22);
    const xStep = spacing * Math.max(
      1,
      Math.ceil(8 / Math.max(0.001, spacing * xScale)),
      Math.ceil((maxX - minX) / (spacing * 180))
    );
    const yStep = spacing * Math.max(
      1,
      Math.ceil(8 / Math.max(0.001, spacing * yScale)),
      Math.ceil((maxY - minY) / (spacing * 180))
    );
    if (this.boardBackground === BoardBackground.Dotted) {
      // Keep the cost bounded on a zoomed-out or rotated board and batch all points in one path.
      const dx = xStep * Math.max(1, Math.ceil((maxX - minX) / (96 * xStep)));
      const dy = yStep * Math.max(1, Math.ceil((maxY - minY) / (96 * yStep)));
      const startX = Math.ceil(minX / dx) * dx;
      const startY = Math.ceil(minY / dy) * dy;
      this.boardGridContext.fillStyle = '#FFA9BFD6';
      this.boardGridContext.beginPath();
      for (let row = 0; row < 97 && startY + row * dy <= maxY; row++) {
        for (let col = 0; col < 97 && startX + col * dx <= maxX; col++) {
          const dot = transformPointByMatrix(view, startX + col * dx, startY + row * dy);
          this.boardGridContext.rect(dot.X - 1.25, dot.Y - 1.25, 2.5, 2.5);
        }
      }
      this.boardGridContext.fill();
      return;
    }
    if (this.boardBackground !== BoardBackground.Lined) {
      let count = 0;
      for (let x = Math.ceil(minX / xStep) * xStep; x <= maxX && count < 180; x += xStep) {
        this.strokeBoardGridLine(view, x, minY, x, maxY);
        count++;
      }
    }
    let horizontalCount = 0;
    for (let y = Math.ceil(minY / yStep) * yStep; y <= maxY && horizontalCount < 180; y += yStep) {
      this.strokeBoardGridLine(view, minX, y, maxX, y);
      horizontalCount++;
    }
    if (this.boardBackground === BoardBackground.Coordinate) {
      this.boardGridContext.strokeStyle = 'rgba(60, 80, 90, 0.75)';
      this.boardGridContext.lineWidth = 1.5;
      if (minX <= 0 && maxX >= 0) this.strokeBoardGridLine(view, 0, minY, 0, maxY);
      if (minY <= 0 && maxY >= 0) this.strokeBoardGridLine(view, minX, 0, maxX, 0);
    }
  }

  private strokeBoardGridLine(view: Matrix3x2, x1: number, y1: number, x2: number, y2: number): void {
    const start = transformPointByMatrix(view, x1, y1);
    const end = transformPointByMatrix(view, x2, y2);
    this.boardGridContext.beginPath();
    this.boardGridContext.moveTo(start.X, start.Y);
    this.boardGridContext.lineTo(end.X, end.Y);
    this.boardGridContext.stroke();
  }

  private openBoard(): void {
    this.annotateDocument = this.controller.Document;
    this.boardOpen = true;
    this.mode = 'board';
    this.controller.GetBoardViewportBounds = (): Rect => this.boardViewportBounds();
    this.controller.BoardHoldRecognition = true;
    switch (this.controller.Tool) {
      case InkTool.Pen: this.selectedId = 'pen'; break;
      case InkTool.Pan: this.selectedId = 'mouse'; break;
      case InkTool.Select: this.selectedId = 'select'; break;
      case InkTool.Eraser:
        this.applyEraserType(true);
        break;
    }
    this.applyGestures();
    this.syncBoard();
    this.refreshScene();
  }

  private exitBoard(): void {
    this.writingFocus = false;
    this.writingPages = false;
    this.writingActions = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.boardNavigatorOpen = false;
    this.closeFormulaEditor();
    this.finishFormulaDrag();
    this.finishImageDrag(false);
    this.rememberBoardPage();
    this.board = this.mainBoard;
    this.sideBoardOpen = false;
    this.releaseBoardPixelMaps();
    this.boardOpen = false;
    this.mode = 'annotate';
    this.controller.BoardHoldRecognition = false;
    this.controller.GetBoardViewportBounds = null;
    this.controller.ResetBoardViewportPinch();
    if (this.controller.Tool === InkTool.Eraser) this.applyEraserType(true);
    this.applyInkColor();
    this.controller.BindDocument(this.annotateDocument);
    this.controller.ViewTransform = identityMatrix();
    this.applyGestures();
    this.refreshScene();
  }

  // 切换到鼠标模式：若启用「退出书写模式自动清屏」且当前在书写且有墨迹，则清空。
  private enterMouseMode(): void {
    const wasWriting = this.controller.Tool === InkTool.Pen || this.controller.Tool === InkTool.Highlighter;
    const clearCourseware = this.isPresentation() && !this.settings.behavior.isNoClearStrokeOnSelectWhenInPowerPoint;
    if ((this.mode !== 'courseware' || clearCourseware) && this.settings.automation.isAutoClearWhenExitingWritingMode &&
      wasWriting && this.controller.Document.Count > 0) {
      if (this.canSnapshotInk() && this.autoSave !== null &&
        this.controller.Document.Strokes.length >= this.settings.automation.minimumAutomationStrokeNumber) {
        this.autoSave.saveSnapshot(this.controller.Document.Strokes, 'clear');
      }
      this.controller.ClearSelection();
      this.controller.Clear();
    }
    this.controller.Tool = InkTool.Pan;
    this.selectedId = 'mouse';
    this.paletteOpen = false;
    this.shapeOpen = false;
  }

  // 手指/笔尖模式快速切换（浮条按钮，等价设置「启用笔尖模式」）。
  private toggleFingerMode(): void {
    const next = !this.settings.startup.isEnableNibMode;
    this.settings.startup.isEnableNibMode = next;
    this.controller.Palm.NibMode = next;
    this.persistSettings();
    promptAction.showToast({ message: next ? t('app.shell.nibMode') : t('app.shell.fingerMode'), duration: 1200 });
  }

  private changeFingerPan(enabled: boolean): void {
    this.stopDocumentScroll();
    this.pdfPanPoints.clear();
    this.settings.gesture.singleFingerPan = enabled;
    this.touchSettings();
  }

  private askDecision(title: string, message: string, button: string, action: () => void): void {
    if (this.yesNoOpen) return;
    this.decisionTitle = title;
    this.yesNoMessage = message;
    this.decisionButton = button;
    this.confirmAction = action;
    this.yesNoOpen = true;
  }

  private finishDecision(confirmed: boolean): void {
    if (!this.yesNoOpen) return;
    const action = this.confirmAction;
    this.confirmAction = null;
    this.yesNoOpen = false;
    if (confirmed && action) action();
  }

  private requestExit(confirmed: boolean = false): void {
    if (this.settings.advanced.isSecondConfimeWhenShutdownApp && !confirmed) {
      this.askDecision(t('dialogs.shell.exit.exitTitle'), t('app.shell.exitConfirm'),
        t('board.more.exit'), () => this.requestExit(true));
      return;
    }
    if (this.mode === 'courseware') {
      if (this.coursewareBusy || this.presentationWindowChanging || this.pdfExportBusy || this.coursewarePasswordOpen) return;
      this.coursewareBusy = true;
      void this.confirmLeavingCourseware().then((confirmed: boolean) => {
        this.coursewareBusy = false;
        if (!confirmed) return;
        this.exitCourseware(false, true);
        if (this.mode !== 'courseware') this.terminateApp();
      }).catch(() => { this.coursewareBusy = false; });
      return;
    }
    this.terminateApp();
  }

  private terminateApp(): void {
    const context = getContext(this) as common.UIAbilityContext;
    context.terminateSelf().catch((e: Object) => {
      void e;
    });
  }

  // 画笔光标直径：橡皮按擦除半径，书写按笔宽。
  private cursorDiameter(): number {
    if (this.controller.Tool === InkTool.Eraser) {
      return Math.max(8, this.controller.effectiveEraserRadius * 2 * this.viewScale());
    }
    return Math.max(8, this.controller.CurrentAttributes.BaseWidth * 2);
  }

  private updateSelectionToolbarPosition(handles: HandlePoint[] = this.controller.selectionScreenHandles(this.boardOpen)): void {
    const space = selectionSpace(this.windowWidth, this.windowHeight, this.presentationFullscreen,
      this.collapsed, this.coursewareKind === 'pdf' && this.pdfSearchOpen, this.boardOpen ? this.boardArea() : undefined);
    if (handles.length < 4) {
      this.selectionToolbarOpen = false;
      if (this.selectionMultiMode) {
        this.selectionToolbarWidth = Math.min(142, space.width);
        this.selectionToolbarX = space.work[0];
        this.selectionToolbarY = Math.max(space.work[1], space.work[3] - space.height);
      }
      return;
    }
    let left = Number.MAX_VALUE;
    let top = Number.MAX_VALUE;
    let right = -Number.MAX_VALUE;
    let bottom = -Number.MAX_VALUE;
    for (let i = 0; i < 4; i++) {
      const p = handles[i];
      left = Math.min(left, p.X);
      top = Math.min(top, p.Y);
      right = Math.max(right, p.X);
      bottom = Math.max(bottom, p.Y);
    }
    const handleTargets = handles.length === 4 ? [] : handles.map((p: HandlePoint): number[] =>
      [p.X - 22, p.Y - 22, p.X + 22, p.Y + 22]);
    const placed = placeToolbar(space.work, [left, top, right, bottom], [0, 0, 0, 0], space.width, space.height, 10, handleTargets);
    this.selectionToolbarWidth = space.width;
    this.selectionToolbarX = placed[0];
    this.selectionToolbarY = placed[1];
  }

  private advancedPanelWidth(): number {
    const viewport = selectionSpace(this.windowWidth, this.windowHeight, this.presentationFullscreen,
      this.collapsed, this.pdfSearchOpen, this.boardOpen ? this.boardArea() : undefined);
    return Math.max(1, Math.min(400, viewport.work[2] - viewport.work[0]));
  }

  // 选区工具条动作（G3：Recolor/ScaleWidth/RestoreWidth/Delete/克隆开关/取消）。
  private handleSelectionCommand(key: string): void {
    if (key.startsWith('selectionRotate:')) {
      const degrees = Number(key.slice('selectionRotate:'.length));
      if ([15, 45, 90].includes(Math.abs(degrees))) {
        this.transformSelected(createRotationMatrix(degrees * Math.PI / 180), 'rotate selection');
      }
      return;
    }
    switch (key) {
      case 'advancedRotate': this.controller.BeginAdvancedSelection(AdvancedSelectionMode.Rotate); break;
      case 'advancedSymmetry': this.controller.BeginAdvancedSelection(AdvancedSelectionMode.PointReflection); break;
      case 'selectionShrink': this.transformSelected(createScaleMatrix(0.8, 0.8), 'shrink selection'); break;
      case 'selectionEnlarge': this.transformSelected(createScaleMatrix(1.25, 1.25), 'enlarge selection'); break;
      case 'selectionFlipX': this.transformSelected(createScaleMatrix(-1, 1), 'flip horizontal'); break;
      case 'selectionFlipY': this.transformSelected(createScaleMatrix(1, -1), 'flip vertical'); break;
      case 'selectionPng': void this.saveSelectionPng(); break;
      case 'smartScriptApply': this.refineHandwriting(true); break;
      case 'scriptStyleNatural': this.refineHandwriting(true, SmartScriptStyle.Natural); break;
      case 'scriptStylePrint': this.refineHandwriting(true, SmartScriptStyle.Print); break;
      case 'scriptStyleRunning': this.refineHandwriting(true, SmartScriptStyle.Running); break;
      case 'scriptStyleSoftBrush': this.refineHandwriting(true, SmartScriptStyle.SoftBrush); break;
      case 'scriptStyleRounded': this.refineHandwriting(true, SmartScriptStyle.Rounded); break;
      case 'scriptCharTighter': this.adjustHandwritingSpacing(0.85); break;
      case 'scriptCharStandard': this.adjustHandwritingSpacing(1); break;
      case 'scriptCharWider': this.adjustHandwritingSpacing(1.20); break;
      case 'scriptLineTighter': this.adjustHandwritingSpacing(undefined, 0.88); break;
      case 'scriptLineStandard': this.adjustHandwritingSpacing(undefined, 1); break;
      case 'scriptLineWider': this.adjustHandwritingSpacing(undefined, 1.18); break;
      case 'assistantSelection': this.triggerMagicLasso(); break;
      case 'multiSelect': this.controller.SetMultiSelect(!this.controller.MultiSelect); break;
      case 'clone': this.controller.CloneMode = !this.controller.CloneMode; break;
      case 'thicker': this.controller.ScaleSelectionWidth(1.25); break;
      case 'thinner': this.controller.ScaleSelectionWidth(0.8); break;
      case 'restore': this.controller.RestoreSelectionWidth(); break;
      case 'delete': this.controller.DeleteSelection(); break;
      case 'clear': this.controller.ClearSelection(); break;
      case 'recognize':
        this.selectionToolbarOpen = false;
        this.openAiCapture(0);
        break;
    }
  }

  private transformSelected(matrix: Matrix3x2, history: string): void {
    if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && !this.pdfCanAnnotate) return;
    this.controller.TransformSelectionAroundCenter(matrix, history);
  }

  private async saveSelectionPng(): Promise<void> {
    if (this.shareBusy || this.pdfExportBusy || this.boardFileBusy || !this.controller.HasSelection ||
      this.controller.Selection.some((stroke: InkStroke): boolean => stroke.InkLayerIndex !== this.controller.ActiveInkLayer) ||
      !this.toolAvailable('shareCanvas')) return;
    const doc = this.controller.Document;
    const version = doc.Version;
    const revision = this.controller.SelectionChangedCount;
    const mode = this.mode;
    const page = this.boardOpen ? this.board.Current : null;
    const coursewarePage = this.coursewareIndex;
    const isCurrent = (): boolean => this.mode === mode && this.controller.Document === doc &&
      doc.Version === version && this.controller.SelectionChangedCount === revision && this.toolAvailable('shareCanvas') &&
      (page === null ? this.coursewareIndex === coursewarePage : this.boardOpen && this.board.Current === page);
    const active = (): boolean => !this.scanBackground && isCurrent();
    this.shareBusy = true;
    try {
      const picked: BoardAsset[] = [];
      for (const element of this.controller.SelectedElements) {
        const asset = element instanceof BoardSelectionElement ? element.selectedAsset() : null;
        if (asset === null) throw new Error('selection element is unavailable');
        picked.push(asset);
      }
      const plan = planBoardSelectionPng(doc.Strokes, this.controller.Selection, page?.Images ?? [], page?.Media ?? [],
        picked, CAPTURE_MAX_EDGE, active());
      if (plan === null) throw new Error('selection has no exportable contents');
      const png = await renderBoardSelectionPng(plan, this.inkSmoothEnabled, active);
      if (png === null || !active()) return;
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const saved = await savePickedDocument(context, { name: 'selection.png', extension: '.png',
        type: t('board.image.pngFileType'), output: png, original: null, isCurrent },
        (destination: string) => this.confirmFileReplacement(destination),
        (destination: string) => this.offerFileRecovery(destination));
      if (saved) promptAction.showToast({ message: t('app.board.saved'), duration: 2000 });
    } catch {
      if (active()) promptAction.showToast({ message: t('dialogs.toast.saveFailed'), duration: 2000 });
    } finally { this.shareBusy = false; }
  }

  private adjustHandwritingSpacing(characters?: number, lines?: number): void {
    this.runHandwritingCommand(true, characters, lines);
  }

  private refreshSelectionSpacing(): void {
    this.selectionCharacterSpacing = this.controller.SelectionCharacterSpacing;
    this.selectionLineSpacing = this.controller.SelectionLineSpacing;
  }

  private refineHandwriting(selection: boolean, style?: SmartScriptStyle): void {
    this.toolsOpen = false;
    this.mobileParents = [];
    this.mobileSheet = '';
    this.runHandwritingCommand(selection, undefined, undefined, style);
  }

  private clearSmartScriptTask(): void {
    this.smartScriptJob = null;
    clearTimeout(this.smartScriptProgressTimer);
    this.showSmartScriptProgress = false;
    this.smartScriptTask.cancel();
  }

  private runHandwritingCommand(selection: boolean, characters?: number, lines?: number, style?: SmartScriptStyle): void {
    const spacing = characters !== undefined || lines !== undefined;
    const unchangedPreset = spacing &&
      (characters === undefined || characters === this.controller.SelectionCharacterSpacing) &&
      (lines === undefined || lines === this.controller.SelectionLineSpacing);
    if (unchangedPreset && this.smartScriptJob === null) return;
    const job = this.controller.PrepareSmartScriptJob(selection, characters, lines, style);
    if (job === undefined) {
      const result = spacing ? this.controller.AdjustSelectionSpacingResult(characters, lines) :
        this.controller.RefineHandwritingResult(selection, style);
      if (!unchangedPreset) this.showSmartScriptResult(result);
      if (spacing) this.refreshSelectionSpacing();
      return;
    }
    if (job === null) {
      if (!unchangedPreset) this.showSmartScriptResult(SmartScriptApplyResult.Unchanged);
      return;
    }
    if (typeof job === 'number') {
      this.showSmartScriptResult(job);
      return;
    }
    this.smartScriptJob = job;
    const page = this.board.Current;
    const boardOpen = this.boardOpen;
    const mode = this.mode;
    const documentPage = this.coursewareIndex;
    const currentScene = (): boolean => !this.scanBackground && this.boardOpen === boardOpen && this.mode === mode &&
      (!boardOpen || this.board.Current === page) && (mode !== 'courseware' || this.coursewareIndex === documentPage);
    this.smartScriptProgressTimer = setTimeout(() => {
      if (this.smartScriptJob === job && currentScene()) this.showSmartScriptProgress = true;
    }, 140);
    void this.smartScriptTask.run(job.request).then((result: ArrayBuffer | null): void => {
      if (this.smartScriptJob !== job) return;
      this.clearSmartScriptTask();
      if (!currentScene()) {
        this.controller.CancelSmartScriptWork();
        return;
      }
      const applied = this.controller.FinishSmartScriptJob(job, result);
      this.showSmartScriptResult(applied);
      if (spacing) this.refreshSelectionSpacing();
    }).catch(() => {
      if (this.smartScriptJob !== job) return;
      this.controller.CancelSmartScriptWork();
      if (currentScene()) promptAction.showToast({ message: t('app.smartScript.workFailed'), duration: 2300 });
    });
  }

  private showSmartScriptResult(result: SmartScriptApplyResult): void {
    if (result === SmartScriptApplyResult.Refused) {
      promptAction.showToast({ message: t('app.smartScript.workLimit'), duration: 2600 });
    } else if (result === SmartScriptApplyResult.Unchanged) {
      promptAction.showToast({ message: t('app.smartScript.noChange'), duration: 1800 });
    }
  }

  private recolorSelection(packed: number): void {
    this.controller.RecolorSelection(InkColor.fromPackedArgb(packed));
  }

  private orderedBoardAssets(revision: number): BoardAsset[] {
    return this.boardPaintOrder(revision).order.native;
  }

  private boardPaintOrder(revision: number = this.boardImagesVersion): BoardPaintCache {
    const page = this.board.Current;
    const document = page.Document;
    const existing = this.boardPaintCache;
    if (existing !== null && existing.document === document && existing.version === document.Version &&
      existing.layers === this.controller.LayerVersion && existing.revision === revision) return existing;
    const next: BoardPaintCache = {
      document: document, version: document.Version, layers: this.controller.LayerVersion, revision: revision,
      order: planBoardPaint(this.controller.DrawingObjects, page.Images, page.Media), frame: null, morphSlots: null, smooth: false
    };
    this.boardPaintCache = next;
    return next;
  }

  private boardPaintFrame(visible: InkStroke[] | null, preview: boolean): BoardPaintFrame {
    const cache = this.boardPaintOrder();
    const animate = this.controller.DotAnimations.length > 0;
    const held = visible === null && this.controller.HasHeldShapePreview;
    const reusable = visible === null && !preview && !animate && !held;
    if (reusable && cache.frame !== null && cache.smooth === this.inkSmoothEnabled) return cache.frame;
    const frame: BoardPaintFrame = { ink: [], raster: [], pdfAssets: new Map<number, BoardAsset>(), lastRaster: null };
    this.committedCommands.updateDocument(cache.document);
    const playback = new Map<string, InkStroke>();
    for (const stroke of visible ?? []) playback.set(stroke.Id, stroke);
    const before: number[] = [];
    for (const original of cache.order.strokes) {
      before.push(frame.ink.length);
      const stroke = visible === null ? original : playback.get(original.Id);
      if (stroke === undefined || held && this.controller.IsHeldRecognitionSource(stroke) ||
        (animate && visible === null && this.controller.IsAnimatingDot(stroke))) continue;
      const transform = preview && this.controller.IsPreviewStroke(stroke) ? this.controller.SelectionPreviewTransform : null;
      frame.ink.push(visible === null ? this.committedCommands.get(stroke, this.inkSmoothEnabled, transform) :
        sceneCommandForStroke(stroke, this.inkSmoothEnabled, transform));
    }
    before.push(frame.ink.length);
    for (const item of cache.order.raster) {
      const asset = item.asset;
      const bitmap = this.decodeBoardAsset(asset);
      if (bitmap === null) continue;
      if (asset.PdfSource !== undefined) frame.pdfAssets.set(frame.raster.length, asset);
      frame.raster.push({ Before: before[item.before], Pixels: bitmap, Left: asset.Left, Top: asset.Top,
        Width: asset.Width, Height: asset.Height, Alpha: Math.max(0, Math.min(1, asset.Opacity ?? 1)),
        Transform: asset.Transform?.slice() ?? null });
    }
    if (reusable) {
      cache.frame = frame;
      cache.smooth = this.inkSmoothEnabled;
    }
    return frame;
  }

  private boardPdfRaster(frame: BoardPaintFrame): CanvasRasterLayer[] {
    this.boardPdfTiles.begin();
    if (this.scanBackground || frame.pdfAssets.size === 0) {
      this.boardPdfTiles.end();
      this.boardPdfWebTiles.reset();
      this.reportBoardPdfPlan(this.scanBackground ? 0 : 1, frame.pdfAssets.size);
      return frame.raster;
    }
    const view = this.controller.ViewTransform;
    const density = this.getUIContext().vp2px(1);
    let layers: CanvasRasterLayer[] = frame.raster;
    let requestedCount = 0;
    frame.pdfAssets.forEach((asset: BoardAsset, index: number): void => {
      const source = asset.PdfSource;
      if (source === undefined || source.Metadata !== asset.Metadata) return;
      const layer = frame.raster[index];
      const preview = layer.Pixels.getImageInfoSync().size;
      const transform = layer.Transform === null ? identityMatrix() : matrixFromArray(layer.Transform);
      const requested = boardPdfTile(layer.Left, layer.Top, layer.Width, layer.Height, transform,
        view, this.windowWidth, this.windowHeight, density, preview.width, preview.height);
      if (requested === null) return;
      requestedCount++;
      const refined = this.boardPdfTiles.tile(asset.Id, source, requested);
      if (refined === null) return;
      const crop = refined.tile;
      if (DEBUG && this.boardPdfDiagnostics && !this.boardPdfReported.has(refined.pixels)) {
        this.boardPdfReported.add(refined.pixels);
        hilog.info(0, 'InkCanvasBoardPdf',
          'stage=tile-selected previewWidth=%{public}d previewHeight=%{public}d tileWidth=%{public}d tileHeight=%{public}d',
          preview.width, preview.height, crop.width, crop.height);
      }
      if (layers === frame.raster) layers = frame.raster.slice();
      const previous = frame.lastRaster?.[index];
      layers[index] = previous?.Pixels === refined.pixels ? previous :
        { Before: layer.Before, Pixels: refined.pixels,
          Left: layer.Left + crop.left * layer.Width, Top: layer.Top + crop.top * layer.Height,
          Width: (crop.right - crop.left) * layer.Width, Height: (crop.bottom - crop.top) * layer.Height,
          Alpha: layer.Alpha, Transform: layer.Transform };
    });
    this.boardPdfTiles.end();
    this.reportBoardPdfPlan(requestedCount === 0 ? 2 : layers === frame.raster ? 3 : 4, frame.pdfAssets.size);
    const previous = frame.lastRaster;
    if (previous !== null && layers.every((layer: CanvasRasterLayer, index: number) => layer === previous[index])) {
      return previous;
    }
    frame.lastRaster = layers;
    return layers;
  }

  private reportBoardPdfPlan(status: number, count: number): void {
    if (!DEBUG || !this.boardPdfDiagnostics || status === this.boardPdfObservation) return;
    this.boardPdfObservation = status;
    hilog.info(0, 'InkCanvasBoardPdf', 'stage=plan status=%{public}d layers=%{public}d zoom=%{public}d',
      status, count, Math.round(this.viewScale() * 100));
  }

  private boardPdfNativeTilesAvailable(): boolean {
    return (!DEBUG || !this.forceBoardPdfWebTiles) && canIUse('SystemCapability.OfficeService.PDFService.Core');
  }

  private boardPdfBackendChanged(): void {
    if (!DEBUG) return;
    this.boardPdfTiles.reset();
    if (this.boardOpen && !this.scanBackground) this.refreshScene();
  }

  private boardMorphPoses(frame: BoardPaintFrame, raster: CanvasRasterLayer[], view: number[]): Map<number, DrawCommand> | null {
    const morph = this.controller.SmartScriptMorphs;
    if (!morph.active || this.renderer === null) return null;
    const cache = this.boardPaintOrder();
    if (cache.frame !== frame) {
      this.stopSmartScriptPaint(false);
      return null;
    }
    let slots = cache.morphSlots;
    if (slots === null) {
      slots = new Map<InkStroke, number>();
      for (let i = 0; i < cache.order.strokes.length; i++) slots.set(cache.order.strokes[i], i);
      cache.morphSlots = slots;
    }
    const indexes = slots;
    const poses = new Map<number, DrawCommand>();
    morph.forEachPose((target: InkStroke, pose: InkStroke): void => {
      const index = indexes.get(target);
      if (index !== undefined) poses.set(index, sceneCommandForStroke(pose, this.inkSmoothEnabled));
    });
    if (!this.renderer.prepareLocalMorph(frame.ink, raster, view, poses)) {
      this.noteSmartScriptFrame(SmartScriptMorphEvent.Budget);
      this.stopSmartScriptPaint(false);
      return null;
    }
    this.smartScriptPosePainted = true;
    return poses;
  }

  private smartScriptPaintTime(): number {
    return systemDateTime.getUptime(systemDateTime.TimeType.STARTUP, true) / 1e6;
  }

  private smartScriptFramesChanged(): void {
    if (!DEBUG) return;
    const diagnostics = this.smartScriptFrameDiagnostics;
    if (!this.smartScriptFrames) {
      diagnostics?.end(SmartScriptMorphEvent.Disabled, this.smartScriptPaintTime());
      this.smartScriptFrameDiagnostics = null;
      this.controller.SmartScriptMorphEvent = null;
      return;
    }
    if (diagnostics !== null) return;
    this.smartScriptFrameDiagnostics = new SmartScriptFrameDiagnostics(
      (stage: SmartScriptMorphEvent, frames: number, elapsedMs: number, distinct: boolean): void => {
        hilog.info(0, 'InkCanvasMorph', 'stage=%{public}s frames=%{public}d elapsedMs=%{public}d distinct=%{public}d',
          stage, frames, elapsedMs, distinct ? 1 : 0);
      });
    this.controller.SmartScriptMorphEvent = (stage: SmartScriptMorphEvent): void => this.noteSmartScriptFrame(stage);
    this.noteSmartScriptFrame(SmartScriptMorphEvent.Armed);
  }

  private noteSmartScriptFrame(stage: SmartScriptMorphEvent): void {
    if (this.smartScriptFrameDiagnostics !== null) this.smartScriptFrameDiagnostics.event(stage, this.smartScriptPaintTime());
  }

  private smartScriptPaintAllowed(): boolean {
    return this.renderer !== null && this.boardOpen && !this.scanBackground && !this.isMotionReduced() && !this.replayOpen &&
      !this.controller.IsViewManipulating && this.controller.Playback === null && this.controller.PreviewStrokes === null &&
      this.controller.DotAnimations.length === 0 && this.pdfReading === null &&
      this.controller.Document === this.board.Current.Document;
  }

  private smartScriptViewport(): number[] {
    return matrixToArray(this.controller.ViewTransform).concat([this.windowWidth, this.windowHeight]);
  }

  private startSmartScriptPaint(): number | null {
    if (!this.smartScriptPaintAllowed()) {
      if (this.smartScriptFrameDiagnostics !== null) {
        if (!this.boardOpen) this.noteSmartScriptFrame(SmartScriptMorphEvent.OutsideBoard);
        else if (this.systemReduceMotion) this.noteSmartScriptFrame(SmartScriptMorphEvent.SystemMotion);
        else if (this.reduceMotion) this.noteSmartScriptFrame(SmartScriptMorphEvent.AppMotion);
        else this.noteSmartScriptFrame(SmartScriptMorphEvent.Unavailable);
      }
      return null;
    }
    const view = this.smartScriptViewport();
    if (this.smartScriptPaintDocument !== this.controller.Document ||
      view.some((value: number, i: number): boolean => value !== this.smartScriptPaintView[i])) {
      this.controller.SmartScriptMorphs.clear();
    }
    this.smartScriptPaintDocument = this.controller.Document;
    this.smartScriptPaintView = view;
    return this.smartScriptPaintTime();
  }

  private stopSmartScriptPaint(report: boolean = true): void {
    if (this.smartScriptFrameTimer >= 0) clearTimeout(this.smartScriptFrameTimer);
    this.smartScriptFrameTimer = -1;
    this.smartScriptPaintDocument = null;
    this.controller.SmartScriptMorphs.clear();
    if (report && this.smartScriptFrameDiagnostics !== null) {
      this.smartScriptFrameDiagnostics.end(SmartScriptMorphEvent.Interrupted, this.smartScriptPaintTime());
    }
  }

  private advanceSmartScriptPaint(): boolean {
    if (!this.controller.SmartScriptMorphs.active) return false;
    if (!this.smartScriptPaintAllowed() || this.smartScriptPaintDocument !== this.controller.Document ||
      this.smartScriptViewport().some((value: number, i: number): boolean => value !== this.smartScriptPaintView[i])) {
      this.stopSmartScriptPaint(false);
      return false;
    }
    return this.controller.SmartScriptMorphs.advance(this.smartScriptPaintTime());
  }

  private scheduleSmartScriptPaint(): void {
    if (this.smartScriptFrameTimer >= 0 || !this.controller.SmartScriptMorphs.active) return;
    this.smartScriptFrameTimer = setTimeout(() => {
      this.smartScriptFrameTimer = -1;
      if (this.scanBackground) return;
      if (this.deferInkRefresh) {
        this.scheduleSmartScriptPaint();
        return;
      }
      this.paintInkScene(true);
    }, 16);
  }

  // 应用触摸校准：乘数 = 目标参考宽度 / 平均接触宽度，写入 advanced.touchMultiplier。
  @Builder
  MobilePalmCalibration() {
    Stack({ alignContent: Alignment.Center }) {
      Scroll() {
        Column({ space: 10 }) {
          Row({ space: 10 }) {
            Button({ type: ButtonType.Normal }) {
              Text(t('dialogs.calibration.cancel')).fontColor(themeTokens(this.dark).textPrimary).fontSize(14)
            }.height(44).padding({ left: 12, right: 12 }).borderRadius(8)
              .backgroundColor(themeTokens(this.dark).accentSoft).onClick(() => this.closeMobilePalmCalibration())
            Text(t('dialogs.calibration.title')).fontSize(18).fontWeight(FontWeight.Medium)
              .fontColor(themeTokens(this.dark).textPrimary).layoutWeight(1)
          }.width('100%')
          Text(this.mobilePalmCalibrationMessage()).fontSize(14).fontColor(themeTokens(this.dark).textPrimary).width('100%')
          Stack()
            .width('100%').height(this.windowHeight < 400 ? 88 : 136).borderRadius(10)
            .border({ width: 1, color: themeTokens(this.dark).accent }).backgroundColor(themeTokens(this.dark).accentSoft)
            .accessibilityText(t('dialogs.calibration.area')).enabled(this.palmCalibrationScreen !== '' &&
              this.palmCalibrationPalms < PALM_CALIBRATION_SAMPLES)
            .onTouch((event: TouchEvent) => this.sampleMobilePalmCalibration(event))
          Row({ space: 8 }) {
            Button({ type: ButtonType.Normal }) {
              Text(t('dialogs.common.reset')).fontSize(14).fontColor(themeTokens(this.dark).textPrimary)
            }.height(44).layoutWeight(1).borderRadius(8).backgroundColor(themeTokens(this.dark).accentSoft)
              .onClick(() => this.openMobilePalmCalibration())
            Button(t('dialogs.calibration.apply'), { type: ButtonType.Normal }).height(44).layoutWeight(1).borderRadius(8)
              .enabled(this.palmCalibrationThreshold > 0 && this.palmCalibrationScreen !== '')
              .onClick(() => this.saveMobilePalmCalibration())
          }.width('100%')
        }.width('100%').padding(16)
      }.width('92%').constraintSize({ maxWidth: 440, maxHeight: '90%' }).borderRadius(14)
        .backgroundColor(this.dark ? '#20242C' : '#FFFFFF')
    }.width('100%').height('100%').backgroundColor('#66000000').zIndex(37).hitTestBehavior(HitTestMode.BLOCK_HIERARCHY)
  }

  private currentPalmScreen(): string {
    try {
      const name = this.getUIContext().getWindowName();
      if (name === undefined || name === '') return '';
      const id = window.findWindow(name).getWindowProperties().displayId;
      const screen = display.getDisplayByIdSync(id);
      if (!Number.isInteger(id) || !Number.isFinite(screen.densityDPI) || screen.densityDPI <= 0 ||
        screen.width < 1 || screen.height < 1) return '';
      return JSON.stringify([id, screen.name, Math.min(screen.width, screen.height),
        Math.max(screen.width, screen.height), screen.densityDPI]);
    } catch { return ''; }
  }

  private savedMobilePalmThreshold(): number {
    const gesture = this.settings.gesture;
    return matchingPalmThreshold(gesture.mobilePalmCalibrationDisplay ?? '', this.palmScreenKey,
      gesture.mobilePalmCalibrationThreshold ?? 0);
  }

  private mobilePalmEnabled(): boolean {
    return this.settings.gesture.mobilePalmCalibratedErase === true && this.controller.PalmMode !== PalmTouchMode.Off &&
      this.savedMobilePalmThreshold() > 0;
  }

  private refreshPalmScreen(): void {
    const screen = this.currentPalmScreen();
    if (screen !== this.palmScreenKey) this.palmScreenKey = screen;
    this.controller.ConfigureCalibratedPalm(this.mobilePalmEnabled() ? this.savedMobilePalmThreshold() : 0);
  }

  private setMobilePalmEnabled(value: boolean): void {
    this.refreshPalmScreen();
    if (value && this.savedMobilePalmThreshold() === 0) {
      this.openMobilePalmCalibration();
      return;
    }
    if (value && this.controller.PalmMode === PalmTouchMode.Off) {
      this.settings.gesture.PalmTouchMode = PalmTouchMode.Reject;
      this.controller.PalmMode = PalmTouchMode.Reject;
    }
    this.settings.gesture.mobilePalmCalibratedErase = value;
    this.refreshPalmScreen();
    this.touchSettings();
  }

  private openMobilePalmCalibration(): void {
    this.refreshPalmScreen();
    this.palmCalibrationScreen = this.palmScreenKey;
    this.palmCalibration.reset();
    this.palmCalibrationFingers = 0;
    this.palmCalibrationPalms = 0;
    this.palmCalibrationThreshold = 0;
    this.palmCalibrationStatus = PalmCalibrationSample.Waiting;
    this.palmCalibrationOpen = true;
  }

  private closeMobilePalmCalibration(): void {
    if (!this.palmCalibrationOpen) return;
    this.palmCalibrationOpen = false;
    this.palmCalibration.reset();
    this.palmCalibrationScreen = '';
  }

  private mobilePalmCalibrationMessage(): string {
    if (this.palmCalibrationScreen === '' || this.palmCalibrationStatus === PalmCalibrationSample.MissingAxes) {
      return t('settings.touch.palm.mobileUnavailable');
    }
    if (this.palmCalibrationStatus === PalmCalibrationSample.Invalid) return t('dialogs.calibration.invalid');
    if (this.palmCalibrationThreshold > 0) return t('dialogs.calibration.complete', this.palmCalibrationThreshold.toFixed(1));
    const finger = t('dialogs.calibration.fingerInstruction', PALM_CALIBRATION_SAMPLES);
    if (this.palmCalibrationPalms >= PALM_CALIBRATION_SAMPLES) return t('dialogs.calibration.tooClose', finger);
    return this.palmCalibrationFingers < PALM_CALIBRATION_SAMPLES
      ? t('dialogs.calibration.writingProgress', this.palmCalibrationFingers, PALM_CALIBRATION_SAMPLES, finger)
      : t('dialogs.calibration.palmProgress', this.palmCalibrationPalms, PALM_CALIBRATION_SAMPLES);
  }

  private sampleMobilePalmCalibration(event: TouchEvent): void {
    event.stopPropagation();
    if (pointerKind(event.source, event.sourceTool) !== PointerKind.Touch) return;
    if (event.type === TouchType.Cancel) {
      this.palmCalibration.cancel();
      return;
    }
    if (event.type === TouchType.Down && this.currentPalmScreen() !== this.palmCalibrationScreen) {
      this.openMobilePalmCalibration();
      return;
    }
    for (const touch of event.changedTouches) {
      const isolated = event.changedTouches.length === 1 && event.touches.every((item: TouchObject): boolean => item.id === touch.id);
      if (event.type === TouchType.Down) {
        this.palmCalibrationStatus = PalmCalibrationSample.Waiting;
        this.palmCalibration.begin(touch.id, isolated);
      }
      this.palmCalibration.sample(touch.id, touch.width ?? 0, touch.height ?? 0, isolated);
      if (event.type !== TouchType.Up) continue;
      const result = this.palmCalibration.finish(touch.id, isolated);
      if (result === PalmCalibrationSample.Waiting) continue;
      this.palmCalibrationStatus = result;
      this.palmCalibrationFingers = this.palmCalibration.fingerCount;
      this.palmCalibrationPalms = this.palmCalibration.palmCount;
      this.palmCalibrationThreshold = matchingPalmThreshold(this.palmCalibrationScreen, this.palmCalibrationScreen,
        this.palmCalibration.threshold);
    }
  }

  private saveMobilePalmCalibration(): void {
    if (matchingPalmThreshold(this.palmCalibrationScreen, this.currentPalmScreen(), this.palmCalibrationThreshold) === 0) {
      this.openMobilePalmCalibration();
      return;
    }
    this.settings.gesture.mobilePalmCalibrationDisplay = this.palmCalibrationScreen;
    this.settings.gesture.mobilePalmCalibrationThreshold = this.palmCalibrationThreshold;
    this.setMobilePalmEnabled(true);
    this.closeMobilePalmCalibration();
  }

  private applyCalibration(): void {
    const m = calibrationMultiplier(this.calibrationSamples, this.settings.advanced.nibModeBoundsWidthThresholdValue);
    this.settings.advanced.touchMultiplier = m;
    if (this.controller.Palm.Advanced !== null) {
      this.controller.Palm.Advanced.touchMultiplier = m;
    }
    this.persistSettings();
    this.calibrationOpen = false;
    this.calibrationSamples = [];
    promptAction.showToast({ message: t('app.calibration.multiplier', m.toFixed(2)), duration: 2000 });
  }

  private syncBoard(): void {
    this.closeFormulaEditor();
    this.finishFormulaDrag();
    this.finishImageDrag(false);
    this.releaseBoardPixelMaps();
    this.boardImagesVersion++;
    this.boardIndex = this.board.CurrentIndex;
    this.boardPageCount = this.board.PageCount;
    this.boardBackground = boardPaper(this.board.Current.Paper, this.board.Background);
    this.applyInkColor();
    this.controller.BindDocument(this.board.Current.Document, this.board.Current.History.actions);
    this.controller.ViewTransform = this.board.Current.ViewTransform === undefined ?
      identityMatrix() : matrixFromArray(this.board.Current.ViewTransform);
    this.controller.SetActiveInkLayer(this.board.Current.ActiveInkLayer);
    this.refreshNativeBoardObjects();
    if (this.board.Current.FitContentOnOpen) this.applyInitialBoardFit();
    this.activeInkLayer = this.controller.ActiveInkLayer;
    this.inkLayerCount = this.controller.Document.InkLayerCount;
    this.refreshScene();
  }

  private refreshNativeBoardObjects(refreshMedia: boolean = false): void {
    this.boardNativeObjects = boardNativeText(this.board.Current.TextObjects, false)
      .concat(boardNativeText(this.board.Current.FormulaObjects, true));
    // Moving a formula must not recreate the video player or decode board images.
    this.boardNativeVersion++;
    if (refreshMedia) this.boardImagesVersion++;
  }

  private nativeObjectColor(object: BoardNativeText): string {
    return object.Color || this.defaultObjectColor();
  }

  private defaultObjectColor(): string {
    return this.boardBackground === BoardBackground.Black || this.boardBackground === BoardBackground.Green ?
      '#FFF3F4F6' : '#FF202024';
  }

  private formulaMatrix(item: BoardNativeText): matrix4.Matrix4Transit {
    const transform = this.formulaDragIndex === item.Index ?
      appendTransform(item.Transform, [1, 0, 0, 1, this.formulaDx, this.formulaDy]) : item.Transform;
    return this.boardObjectMatrix(item.Left, item.Top, item.Width, item.Height, transform);
  }

  private openFormulaEditor(item: BoardNativeText | null): void {
    if (!this.boardOpen || this.boardFileBusy || this.controller.ActiveStroke !== null) return;
    this.toolsOpen = false;
    this.selectionToolbarOpen = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.formulaIndex = item?.Index ?? -1;
    this.formulaInitial = item?.Latex ?? '';
    this.formulaOpen = true;
  }

  private closeFormulaEditor(): void {
    this.formulaOpen = false;
    this.formulaInitial = '';
    this.formulaIndex = -1;
  }

  private formulaSize(latex: string, font: number): number[] {
    const box = layoutFormula(latex);
    const scale = this.viewScale();
    const area = this.boardArea();
    const width = Math.min(Math.max(80, area.width - 40) / scale,
      Math.max(64 / scale, box.Width * font + 18 / scale));
    const lines = box.Mode === 'layout' ? box.Height : Math.min(5, Math.ceil(box.Width * font / width)) * 1.25;
    const height = Math.min(Math.max(44, area.height * 0.65) / scale,
      Math.max(44 / scale, lines * font + 14 / scale));
    return [width, height];
  }

  private placeBoardFormula(latex: string, origin: string, x: number = -1, y: number = -1): boolean {
    if (!this.boardOpen || this.boardFileBusy) return false;
    const scale = this.viewScale();
    const font = Math.min(400, Math.max(8, 24 / scale));
    const size = this.formulaSize(latex, font);
    const area = this.boardArea();
    const freeX = Math.max(0, area.width - size[0] * scale);
    const freeY = Math.max(0, area.height - size[1] * scale);
    const left = x < 0 ? freeX / 2 : Math.max(0, Math.min(freeX - 12, x));
    const top = y < 0 ? area.top + freeY / 2 : Math.max(area.top, Math.min(area.top + freeY - 12, y));
    const world = this.controller.toWorld(left, top);
    const item: BoardFormula = {
      Id: util.generateRandomUUID(), Latex: latex, FontSize: font, Left: world.X, Top: world.Y,
      Width: size[0], Height: size[1], Source: origin, Color: this.defaultObjectColor(), CreatedAt: Date.now()
    };
    if (!insertBoardFormula(this.board.Current, item, t('app.assistant.undoInsert'))) return false;
    this.refreshNativeBoardObjects();
    this.refreshScene();
    return true;
  }

  private saveBoardFormula(latex: string): void {
    if (!this.boardOpen || this.boardFileBusy || latex.length > FORMULA_MAX_EDITABLE || !latex.trim()) return;
    if (this.formulaIndex < 0) {
      if (!this.placeBoardFormula(latex, 'manual')) return;
      this.handleAction('select');
    } else {
      const index = this.formulaIndex;
      const item = this.boardNativeObjects.find((entry: BoardNativeText): boolean =>
        entry.Latex.length > 0 && entry.Index === index);
      if (item === undefined || item.Latex !== this.formulaInitial) return;
      const size = this.formulaSize(latex, item.FontSize);
      if (editBoardFormula(this.board.Current, index, latex, t('board.object.editFormula'), size[0], size[1])) {
        this.refreshNativeBoardObjects();
        this.refreshScene();
      }
    }
    this.closeFormulaEditor();
  }

  private removeBoardFormula(): void {
    if (!this.boardOpen || this.boardFileBusy || this.formulaIndex < 0) return;
    const item = this.boardNativeObjects.find((entry: BoardNativeText): boolean =>
      entry.Latex.length > 0 && entry.Index === this.formulaIndex);
    if (item === undefined || item.Latex !== this.formulaInitial) return;
    if (deleteBoardFormula(this.board.Current, this.formulaIndex, t('dialogs.common.delete'))) {
      this.refreshNativeBoardObjects();
      this.refreshScene();
    }
    this.closeFormulaEditor();
  }

  private async pasteRecognizedFormula(latex: string): Promise<void> {
    if (!latex.trim() || this.boardFileBusy) return;
    if (latex.length > FORMULA_MAX_EDITABLE) {
      this.assistantNotice(t('modules.ai.archive.responseTooLong'));
      return;
    }
    if (!await this.prepareBoardInsertion()) return;
    if (this.placeBoardFormula(latex, 'ai')) {
      this.aiResultOpen = false;
      this.assistantNotice(t('app.assistant.insertedFormula'));
    }
  }

  private finishFormulaDrag(): void {
    this.formulaPointer = -1;
    this.formulaDragIndex = -1;
    this.formulaDx = 0;
    this.formulaDy = 0;
  }

  private routeFormulaDrag(type: TouchType, id: number, x: number, y: number): boolean {
    if (type === TouchType.Down) {
      if (!this.boardOpen || this.controller.Tool !== InkTool.Select || this.lassoSelection || this.boardFileBusy ||
        this.dragAsset !== null || this.formulaPointer >= 0 ||
        (this.assistantOpen && this.pointInAssistantCard(x, y))) return false;
      const hit = hitBoardFormula(this.boardNativeObjects, this.boardView, x, y);
      if (hit === null) return false;
      this.formulaPointer = id;
      this.formulaDragIndex = hit.Index;
      this.formulaStartX = x;
      this.formulaStartY = y;
      return true;
    }
    if (this.formulaPointer !== id || this.formulaDragIndex < 0) return false;
    const drag = Math.hypot(this.formulaStartX - x, this.formulaStartY - y) >= 5;
    const start = this.controller.toWorld(this.formulaStartX, this.formulaStartY);
    const end = this.controller.toWorld(x, y);
    this.formulaDx = drag ? end.X - start.X : 0;
    this.formulaDy = drag ? end.Y - start.Y : 0;
    if (type === TouchType.Up || type === TouchType.Cancel) {
      const index = this.formulaDragIndex;
      const item = this.boardNativeObjects.find((entry: BoardNativeText): boolean =>
        entry.Latex.length > 0 && entry.Index === index);
      if (type === TouchType.Up && item !== undefined && !this.boardFileBusy) {
        if (!drag) this.openFormulaEditor(item);
        else if (moveBoardFormula(this.board.Current, item, this.formulaDx, this.formulaDy, t('board.object.editFormula'))) {
          this.refreshNativeBoardObjects();
          this.refreshScene();
        }
      }
      this.finishFormulaDrag();
    }
    return true;
  }

  private rememberBoardPage(): void {
    const page = this.board.Current;
    if (this.controller.Document !== page.Document) return;
    page.ViewTransform = matrixToArray(this.controller.ViewTransform);
    page.Viewport = [this.windowWidth, this.windowHeight];
    page.ActiveInkLayer = this.controller.ActiveInkLayer;
  }

  private chooseBoardColor(packed: number): void {
    if (this.selectedId !== 'highlighter' && this.selectedId !== 'pen' && this.selectedId !== 'shapes') this.handleAction('pen');
    this.changeBrushColor(packed, this.currentInkBrush());
    this.paletteOpen = this.paletteOpen && this.palettePinned;
    this.shapeOpen = false;
    this.toolsOpen = false;
  }

  private switchBoardLayer(layer: number): void {
    if (this.controller.SetActiveInkLayer(layer)) {
      this.activeInkLayer = layer;
      this.board.Current.ActiveInkLayer = layer;
    }
  }

  private addBoardLayer(): void {
    if (!this.boardOpen || !this.controller.SetActiveInkLayer(this.board.Current.ActiveInkLayer)) return;
    if (this.board.Current.addInkLayer()) {
      this.syncBoardLayers();
      this.refreshScene();
    }
  }

  private syncBoardLayers(): void {
    const page = this.board.Current;
    this.controller.SetActiveInkLayer(page.ActiveInkLayer);
    this.activeInkLayer = this.controller.ActiveInkLayer;
    this.inkLayerCount = page.Document.InkLayerCount;
    if (this.mobileSheet === 'layers') this.layerHasInk = page.HasActiveInk;
  }

  private confirmLayerRemoval(removeLayer: boolean): void {
    if (!this.boardOpen || this.mobileSheet !== 'layers') return;
    const page = this.board.Current;
    const active = page.ActiveInkLayer;
    const count = page.Document.InkLayerCount;
    const revision = page.Document.Version;
    if (removeLayer ? count <= 1 : !page.HasActiveInk) return;
    const label = removeLayer ? t('dialogs.common.delete') : t('floatingBar.clear.label');
    this.askDecision(t('app.module.inkLayers'), label + ' · ' + t('app.board.layerLabel', active + 1, count), label, () => {
      if (!this.boardOpen || this.mobileSheet !== 'layers' || this.board.Current !== page ||
        page.ActiveInkLayer !== active || page.Document.Version !== revision || page.Document.InkLayerCount !== count ||
        !this.controller.SetActiveInkLayer(active)) return;
      this.controller.ClearSelection();
      if (page.removeActiveInk(removeLayer)) {
        this.controller.MarkLayerOrderDirty();
        this.syncBoardLayers();
        this.refreshScene();
      }
    });
  }

  private openConstruction(): void {
    if (!this.boardOpen) return;
    this.constructionGroup = '';
    this.construction = newConstruction();
    this.constructionError = '';
    const source = this.controller.Selection[0]?.ShapeSource;
    if (source?.Provider === GEOMETRY_PROVIDER) {
      try {
        this.construction = parseConstruction(source.Definition, this.controller.Selection[0].exportObjectFrame());
        this.constructionGroup = source.GroupId;
      } catch {
        this.constructionError = t('app.construction.importFailed');
      }
    }
    this.constructionOpen = true;
  }

  private async chooseConstruction(): Promise<void> {
    if (this.coursewareBusy) return;
    this.coursewareBusy = true;
    const mounted = this.officeRendererMounted;
    try {
      const selected = await new picker.DocumentViewPicker().select({ maxSelectNumber: 1, fileSuffixFilters: ['.ggb'] });
      if (selected.length === 0) return;
      this.officeRendererMounted = true;
      const model = parseConstruction(await this.officeSource.readGgb(selected[0]));
      this.construction = model;
      this.constructionGroup = '';
      this.constructionError = '';
    } catch (error) {
      this.constructionError = (error as Error).message || t('app.construction.importFailed');
    } finally {
      this.officeRendererMounted = mounted;
      this.coursewareBusy = false;
    }
  }

  private async exportConstruction(model: GeometryConstruction): Promise<void> {
    if (this.coursewareBusy) return;
    this.coursewareBusy = true;
    const mounted = this.officeRendererMounted;
    try {
      this.constructionError = '';
      this.officeRendererMounted = true;
      const bytes = await this.officeSource.writeGgb(JSON.stringify(model));
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: ['InkCanvas.ggb'] });
      if (paths.length === 0) return;
      await writeDocumentBytes(paths[0], bytes);
      promptAction.showToast({ message: t('modules.pdf.status.saved') });
    } catch {
      this.constructionError = t('dialogs.toast.saveFailed');
    } finally {
      this.officeRendererMounted = mounted;
      this.coursewareBusy = false;
    }
  }

  private applyConstruction(model: GeometryConstruction): void {
    try {
      const frame = model.placement;
      const view = this.controller.ViewTransform;
      const placement = frame?.length === 6 ? new Matrix3x2(frame[0], frame[1], frame[2], frame[3], frame[4], frame[5]) :
        multiplyMatrix(constructionPlacement(model, this.windowWidth, this.windowHeight), invertMatrix(view));
      const group = this.constructionGroup || util.generateRandomUUID();
      const labels = new ConstructionLabels();
      const strokes = constructionBoardStrokes(model, placement, group, this.boardBackgroundColor(),
        1 / (Math.hypot(view.M11, view.M12) || 1), (label: string, left: number, top: number, scale: number) =>
          labels.contours(label, left, top, scale));
      const applied = this.constructionGroup ? this.controller.ReplaceShapeGroup(group, strokes, t('app.construction.undoEdit')) :
        this.controller.InsertStrokes(strokes, t('app.construction.undoInsert'));
      if (!applied) throw new Error(t('app.construction.nothingToInsert'));
      this.constructionOpen = false;
    } catch (error) {
      this.constructionError = (error as Error).message;
    }
  }

  private insertFormulaPlot(kind: number, formula: string, second: string): void {
    try {
      const definition = createDefaultPlotDefinition();
      definition.Kind = kind;
      definition.Formula = formula;
      definition.SecondFormula = second;
      const scale = Math.min(this.windowWidth * 0.65 / PLOT_WIDTH, this.windowHeight * 0.65 / PLOT_HEIGHT);
      const view = new Matrix3x2(scale, 0, 0, scale, (this.windowWidth - PLOT_WIDTH * scale) / 2,
        (this.windowHeight - PLOT_HEIGHT * scale) / 2);
      const placement = multiplyMatrix(view, invertMatrix(this.controller.ViewTransform));
      const strokes = plotInk(definition, this.controller.CurrentAttributes, placement);
      if (this.controller.InsertStrokes(strokes, t('app.menu.formulaPlot'))) this.plotOpen = false;
    } catch (error) {
      this.plotError = (error as Error).message;
    }
  }

  private closeMcp(): void {
    this.mcpClient?.disconnect();
    this.mcpClient = null;
    this.mcpOpen = false;
    this.mcpBusy = false;
    this.mcpConnected = false;
    this.mcpAssistantEnabled = false;
    this.mcpNames = [];
    this.mcpTools = [];
    this.mcpResult = '';
    this.mcpToolDetail = '';
    this.mcpSelectedKind = '';
    this.mcpTemplateUri = '';
    this.mcpSelection = -1;
  }

  private async toggleMcpServer(): Promise<void> {
    this.mcpServerBusy = true;
    try {
      if (this.mcpServerToken) {
        await this.mcpServer.stop();
        this.mcpServerToken = '';
      } else {
        this.mcpServerToken = await this.mcpServer.start({
          status: (): string => JSON.stringify({
            surface: this.mode, whiteboard: this.boardOpen,
            page: this.boardOpen ? this.boardIndex + 1 : this.coursewareIndex + 1,
            strokes: this.controller.Document.Count
          }),
          addText: (value: string): boolean => {
            if (!this.boardOpen || this.boardFileBusy) return false;
            const point = transformPointByMatrix(invertMatrix(this.controller.ViewTransform), this.windowWidth * 0.22,
              this.windowHeight * 0.23);
            this.addNativeBoardObject(value.trim(), '', point.X, point.Y);
            return true;
          }
        });
      }
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.mcpServerStartFailed') });
    } finally {
      this.mcpServerBusy = false;
    }
  }

  private async copyMcpServerConfig(): Promise<void> {
    try {
      const text = '{\n  "type": "streamable-http",\n  "url": "' + DESKTOP_MCP_ENDPOINT +
        '",\n  "headers": { "Authorization": "Bearer ' + this.mcpServerToken + '" }\n}';
      await pasteboard.getSystemPasteboard().setData(pasteboard.createData(pasteboard.MIMETYPE_TEXT_PLAIN, text));
      promptAction.showToast({ message: t('dialogs.toast.mcpConfigCopied') });
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.mcpConfigCopyFailed') });
    }
  }

  private async connectMcp(url: string, token: string): Promise<void> {
    if (!is2in1() || this.mcpBusy) return;
    this.mcpClient?.disconnect();
    const client = new DesktopMcp();
    this.mcpClient = client;
    this.mcpConnected = false;
    this.mcpAssistantEnabled = false;
    this.mcpBusy = true;
    this.mcpNames = [];
    this.mcpTools = [];
    this.mcpResult = '';
    this.mcpToolDetail = '';
    this.mcpSelectedKind = '';
    this.mcpTemplateUri = '';
    this.mcpSelection = -1;
    try {
      const tools = await client.connect(url, token, (updated: McpTool[]) => {
        if (this.mcpClient === client) this.applyMcpCatalog(updated);
      });
      if (this.mcpClient !== client) return;
      this.applyMcpCatalog(tools);
      this.mcpConnected = true;
      this.mcpResult = tools.length === 0 ? t('app.mcp.connectedEmpty') : t('app.mcp.loaded', tools.length);
    } catch (error) {
      if (this.mcpClient === client) this.mcpResult = (error as Error).message;
    } finally {
      if (this.mcpClient === client) this.mcpBusy = false;
    }
  }

  private applyMcpCatalog(tools: McpTool[]): void {
    const previous = this.mcpTools[this.mcpSelection];
    this.mcpTools = tools;
    this.mcpNames = tools.map((tool: McpTool): string => {
      if (tool.kind === 'resources') return t('app.mcp.resourceName', tool.name);
      if (tool.kind === 'resourceTemplates') return t('app.mcp.resourceTemplateName', tool.name);
      if (tool.kind === 'prompts') return t('app.mcp.promptName', tool.name);
      return t('app.mcp.toolName', tool.name);
    });
    this.mcpSelection = previous === undefined ? -1 : tools.findIndex((item: McpTool): boolean =>
      item.kind === previous.kind && item.name === previous.name && item.uri === previous.uri &&
      item.uriTemplate === previous.uriTemplate);
    this.describeMcpSelection();
  }

  private selectMcpTool(index: number): void {
    if (!is2in1() || index < 0 || index >= this.mcpTools.length) return;
    this.mcpSelection = index;
    this.describeMcpSelection();
    this.mcpResult = '';
  }

  private describeMcpSelection(): void {
    const tool = this.mcpTools[this.mcpSelection];
    if (tool === undefined) {
      this.mcpSelectedKind = '';
      this.mcpToolDetail = '';
      this.mcpTemplateUri = '';
      return;
    }
    this.mcpSelectedKind = tool.kind;
    this.mcpTemplateUri = tool.uriTemplate ?? '';
    this.mcpToolDetail = tool.name + '\n' + (tool.description ?? '') + '\n' +
      (tool.uri ?? tool.uriTemplate ?? (tool.inputSchema === undefined ? '' : JSON.stringify(tool.inputSchema, null, 2)));
  }

  private async invokeMcp(json: string): Promise<void> {
    const client = this.mcpClient;
    const tool = this.mcpTools[this.mcpSelection];
    if (!is2in1() || this.mcpBusy || client === null || tool === undefined) return;
    this.mcpBusy = true;
    try {
      const response = await client.invoke(tool, json);
      if (this.mcpClient === client) this.mcpResult = response.slice(0, 16000);
    } catch (error) {
      if (this.mcpClient === client) this.mcpResult = (error as Error).message;
    } finally {
      if (this.mcpClient === client) this.mcpBusy = false;
    }
  }

  private async captureDesktopRegion(revealCanvas: boolean = false): Promise<void> {
    if (!is2in1() || this.screenPickBusy) return;
    this.screenPickBusy = true;
    try {
      const capture = await screenshot.pick();
      const pixel = capture.pixelMap;
      try {
        const packer = image.createImagePacker();
        try {
          const data = await packer.packing(pixel, { format: 'image/jpeg', quality: 88 });
          const rect = capture.pickRect;
          if (rect.width <= 0 || rect.height <= 0) return;
          if (revealCanvas) await desktopToolbar.showMain();
          if (!await this.prepareBoardInsertion()) return;
          this.rememberBoardPage();
          if (!this.board.addPage()) throw new Error(t('app.board.pageLimit'));
          const area = this.boardArea();
          const scale = Math.min(area.width * 0.94 / rect.width, area.height * 0.94 / rect.height);
          const width = rect.width * scale;
          const height = rect.height * scale;
          this.board.Current.Images.push({
            Id: util.generateRandomUUID(), Name: '屏幕取景.jpg',
            Data: new util.Base64Helper().encodeToStringSync(new Uint8Array(data)), ContentType: 'image/jpeg',
            Left: area.centerX - width / 2, Top: area.centerY - height / 2,
            Width: width, Height: height, LayerOrder: null, Transform: null
          });
          this.syncBoard();
        } finally {
          await packer.release();
        }
      } finally {
        await pixel.release();
      }
    } catch (error) {
      promptAction.showToast({ message: t('app.board.captureIncomplete', (error as Error).message) });
    } finally {
      this.screenPickBusy = false;
    }
  }

  private boardNavigate(delta: number): void {
    this.rememberBoardPage();
    this.board.navigate(delta);
    this.syncBoard();
  }

  private updateBoardNavigator(): void {
    this.refreshBoardNavigatorContent();
    const inverse = invertMatrix(this.controller.ViewTransform);
    const corners: number[] = [];
    const bounds = this.boardNavigatorContentBounds.slice();
    const paths: number[][] = [];
    for (const coordinate of [[0, 0], [this.windowWidth, 0],
      [this.windowWidth, this.windowHeight], [0, this.windowHeight]]) {
      const point = transformPointByMatrix(inverse, coordinate[0], coordinate[1]);
      corners.push(point.X, point.Y);
      this.expandNavigatorBounds(bounds, [point.X, point.Y, point.X, point.Y]);
    }
    for (const path of this.boardNavigatorContentStrokes) paths.push(path);
    const activeStroke = this.controller.ActiveStroke;
    if (activeStroke !== null && this.board.Current.Document.Strokes.indexOf(activeStroke) < 0) {
      const box = activeStroke.bounds();
      if (!box.isEmpty()) {
        this.expandNavigatorBounds(bounds, [box.Left, box.Top, box.Right, box.Bottom]);
        paths.push(this.navigatorStrokePath(activeStroke));
      }
    }
    this.boardNavigator = {
      bounds: bounds,
      viewport: corners,
      items: this.boardNavigatorContentItems,
      strokes: paths.filter((path: number[]) => path.length >= 2),
      zoom: this.boardZoom()
    };
  }

  private refreshBoardNavigatorContent(): void {
    const page = this.board.Current;
    const key = [this.boardIndex, this.boardImagesVersion, this.boardNativeVersion,
      this.controller.LayerVersion, page.Document.Count].join(':');
    if (key === this.boardNavigatorContentKey) return;
    this.boardNavigatorContentKey = key;
    const bounds = [Infinity, Infinity, -Infinity, -Infinity];
    const items: number[][] = [];
    const paths: number[][] = [];
    const strokes = page.Document.Strokes;
    const stride = Math.max(1, Math.ceil(strokes.length / 180));
    for (let i = 0; i < strokes.length; i++) {
      const box = strokes[i].bounds();
      if (box.isEmpty()) continue;
      this.expandNavigatorBounds(bounds, [box.Left, box.Top, box.Right, box.Bottom]);
      if (i % stride === 0) paths.push(this.navigatorStrokePath(strokes[i]));
    }
    for (const asset of page.Images.concat(page.Media)) {
      const box = transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform);
      this.expandNavigatorBounds(bounds, box);
      items.push(box);
    }
    for (const object of this.boardNativeObjects) {
      const box = transformedBounds(object.Left, object.Top, object.Width, object.Height, object.Transform);
      this.expandNavigatorBounds(bounds, box);
      items.push(box);
    }
    this.boardNavigatorContentBounds = bounds;
    this.boardNavigatorContentItems = items;
    this.boardNavigatorContentStrokes = paths.filter((path: number[]) => path.length >= 2);
  }

  private navigatorStrokePath(stroke: InkStroke): number[] {
    const path: number[] = [];
    const count = stroke.Count;
    if (count === 0) return path;
    const stride = Math.max(1, Math.ceil(count / 36));
    for (let i = 0; i < count; i += stride) {
      path.push(stroke.Points[i].X, stroke.Points[i].Y);
    }
    const last = stroke.Points[count - 1];
    if (path.length < 2 || path[path.length - 2] !== last.X || path[path.length - 1] !== last.Y) {
      path.push(last.X, last.Y);
    }
    return path;
  }

  private expandNavigatorBounds(bounds: number[], box: number[]): void {
    bounds[0] = Math.min(bounds[0], box[0]);
    bounds[1] = Math.min(bounds[1], box[1]);
    bounds[2] = Math.max(bounds[2], box[2]);
    bounds[3] = Math.max(bounds[3], box[3]);
  }

  private navigateBoardTo(x: number, y: number): void {
    if (!this.boardOpen) return;
    const view = this.controller.ViewTransform;
    const point = transformPointByMatrix(view, x, y);
    this.controller.adjustViewport(this.windowWidth / 2, this.windowHeight / 2,
      this.windowWidth / 2 - point.X, this.windowHeight / 2 - point.Y, 1);
    this.rememberBoardPage();
    this.refreshScene();
  }

  private boardZoom(): number {
    const view = this.controller.ViewTransform;
    const scale = Math.sqrt(Math.abs(view.M11 * view.M22 - view.M12 * view.M21));
    return Number.isFinite(scale) && scale > 0 ? scale : 1;
  }

  private zoomBoard(factor: number): void {
    if (!this.boardOpen || !Number.isFinite(factor) || factor <= 0) return;
    this.controller.FlushTouchLift();
    this.controller.adjustViewport(this.windowWidth / 2, this.windowHeight / 2, 0, 0, factor);
    this.rememberBoardPage();
    this.refreshScene();
  }

  private resetBoardView(): void {
    if (!this.boardOpen) return;
    this.controller.FlushTouchLift();
    this.controller.ViewTransform = identityMatrix();
    this.rememberBoardPage();
    this.refreshScene();
  }

  private fitBoardContent(): void {
    if (!this.boardOpen || this.windowWidth <= 0 || this.windowHeight <= 0) return;
    this.controller.FlushTouchLift();
    this.board.Current.FitContentOnOpen = false;
    const view = this.boardFitTransform();
    this.controller.ViewTransform = view === undefined ? identityMatrix() : matrixFromArray(view);
    this.rememberBoardPage();
    this.refreshScene();
  }

  private applyInitialBoardFit(): boolean {
    const page = this.board.Current;
    if (!this.boardOpen || !page.FitContentOnOpen || this.windowWidth <= 0 || this.windowHeight <= 0) return false;
    page.FitContentOnOpen = false;
    if (page.ViewTransform !== undefined) return false;
    const view = this.boardFitTransform();
    if (view === undefined) return false;
    this.controller.ViewTransform = matrixFromArray(view);
    this.rememberBoardPage();
    return true;
  }

  private boardFitTransform(): number[] | undefined {
    if (this.board.Current.SlideSize !== undefined) return fitBoardViewport(boardDocumentBounds(this.board.Current), this.boardArea());
    const bounds = [Infinity, Infinity, -Infinity, -Infinity];
    for (const stroke of this.board.Current.Document.Strokes) {
      const box = stroke.bounds();
      if (!box.isEmpty()) this.expandNavigatorBounds(bounds, [box.Left, box.Top, box.Right, box.Bottom]);
    }
    for (const asset of this.board.Current.Images.concat(this.board.Current.Media)) {
      this.expandNavigatorBounds(bounds,
        transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform));
    }
    for (const object of this.boardNativeObjects) {
      this.expandNavigatorBounds(bounds,
        transformedBounds(object.Left, object.Top, object.Width, object.Height, object.Transform));
    }
    return fitBoardViewport(bounds, this.boardArea());
  }

  private boardViewportBounds(): Rect {
    const page = this.board.Current;
    const bounds = [Infinity, Infinity, -Infinity, -Infinity];
    for (const stroke of page.Document.Strokes) {
      if (stroke.Attributes.effectiveColor().A === 0) continue;
      const box = stroke.bounds();
      if (!box.isEmpty()) this.expandNavigatorBounds(bounds, [box.Left, box.Top, box.Right, box.Bottom]);
    }
    for (const asset of page.Images.concat(page.Media)) {
      if ((asset.Opacity ?? 1) > 0) this.expandNavigatorBounds(bounds,
        transformedBounds(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform));
    }
    for (const object of this.boardNativeObjects) {
      this.expandNavigatorBounds(bounds,
        transformedBounds(object.Left, object.Top, object.Width, object.Height, object.Transform));
    }
    return bounds.every((value: number): boolean => Number.isFinite(value))
      ? new Rect(bounds[0], bounds[1], bounds[2], bounds[3]) : Rect.empty();
  }

  // 原子清空当前画板页，单次撤销恢复墨迹、媒体、文本和公式。
  private clearBoardPage(): void {
    this.controller.FlushTouchLift();
    this.controller.ClearSelection();
    if (this.board.clearCurrentPage()) {
      this.releaseBoardPixelMaps();
      this.refreshNativeBoardObjects(true);
      this.refreshScene();
    }
  }

  // 衍至新页：选中墨迹克隆到新页（单撤销单元在新页）。元素选区桥（G2）未建，图片/视频暂不随行。
  private cloneSelectionToNewPage(): void {
    if (this.controller.Selection.length === 0) {
      promptAction.showToast({ message: t('app.board.selectInkFirst'), duration: 1500 });
      return;
    }
    if (this.board.cloneSelectionToNewPage(this.controller.Selection.slice(), [], [], 'c' + Date.now())) {
      this.syncBoard();
    }
  }

  private async confirmFileReplacement(name: string): Promise<boolean> {
    const result = await this.getUIContext().getPromptAction().showDialog({
      title: t('modules.library.window.replaceTitle'), message: name,
      buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' },
        { text: t('dialogs.common.replace'), color: '#0067C0' }]
    });
    return result.index === 1;
  }

  private async offerFileRecovery(name: string): Promise<boolean> {
    const result = await this.getUIContext().getPromptAction().showDialog({
      title: t('dialogs.toast.saveFailed'), message: t('app.files.recoveryCopyMessage') + '\n' + name,
      buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' },
        { text: t('app.files.recoveryCopyAction'), color: '#0067C0' }]
    });
    return result.index === 1;
  }

  private async saveBoard(entireBoard: boolean = true): Promise<void> {
    if (this.boardFileBusy) {
      return;
    }
    this.boardFileBusy = true;
    try {
      this.controller.FlushTouchLift();
      this.rememberBoardPage();
      const bytes = entireBoard ? this.captureBoardArchive() : this.captureCurrentBoardPage();
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      if (!await savePickedDocument(context, { name: entireBoard ? 'board.icink' : 'page.icink', extension: '.icink',
        type: 'ICINK', output: bytes, original: null }, (destination: string) => this.confirmFileReplacement(destination),
        (destination: string) => this.offerFileRecovery(destination))) return;
      promptAction.showToast({ message: entireBoard ? t('app.board.saved') : t('app.board.pageSaved'), duration: 2000 });
    } catch (e) {
      promptAction.showToast({ message: t('dialogs.toast.saveFailed'), duration: 2000 });
    } finally {
      this.boardFileBusy = false;
    }
  }

  private async saveEnb(): Promise<void> {
    if (this.boardFileBusy) return;
    this.boardFileBusy = true;
    try {
      this.controller.FlushTouchLift();
      this.rememberBoardPage();
      const pack = this.mainBoard.toPack(this.mainBoard.Pages.map((_, index: number): number => index));
      const sideContent = this.sideBoard?.Pages.some((page) => page.HasContent) ?? this.boardArchive?.SideJson != null;
      if (sideContent || enbHasUnsupportedContent(pack)) {
        const choice = await this.getUIContext().getPromptAction().showDialog({
          title: t('dialogs.common.export') + ' ENB', message: t('app.board.enbExportLimitations'),
          buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' },
            { text: t('dialogs.common.export'), color: '#0067C0' }]
        });
        if (choice.index !== 1) return;
      }
      const bytes = encodeEnbFile(pack);
      const uris = await new picker.DocumentViewPicker().save({ newFileNames: ['board.enb'],
        fileSuffixChoices: ['EasiNote ENB|.enb'] });
      if (uris.length === 0) return;
      await writeBoardArchive(uris[0], bytes);
      promptAction.showToast({ message: t('app.board.saved'), duration: 2000 });
    } catch (error) {
      promptAction.showToast({ message: t('dialogs.toast.saveFailed'), duration: 2000 });
    } finally {
      this.boardFileBusy = false;
    }
  }

  private boardVisualPage(page: BoardPage, board: BoardDocument): BoardVisualPage {
    const kind = boardPaper(page.Paper, board.Background);
    return { page: page, paper: this.boardBackgroundColor(kind), pattern: kind, spacing: page.GridSpacing ?? board.GridSpacing };
  }

  private boardVisualPages(): BoardVisualPage[] {
    const pages = this.mainBoard.Pages.map((page: BoardPage): BoardVisualPage => this.boardVisualPage(page, this.mainBoard));
    let side = this.sideBoard;
    const saved = this.boardArchive?.SideJson;
    if (side === null && saved) {
      side = new BoardDocument();
      side.loadJson(saved);
    }
    if (side !== null && side.Pages.some((page: BoardPage): boolean => page.HasContent || page.SlideSize !== undefined)) {
      for (const page of side.Pages) pages.push(this.boardVisualPage(page, side));
    }
    return pages;
  }

  private async exportBoardVisual(pdf: boolean): Promise<void> {
    const storage = this.storage;
    if (!this.boardOpen || this.boardFileBusy || storage === null || this.scanBackground || this.writingInProgress()) return;
    this.boardFileBusy = true;
    this.controller.FlushTouchLift();
    this.openingDocumentCancelled = false;
    const name = pdf ? 'board.pdf' : 'board-page-' + (this.board.CurrentIndex + 1) + '.png';
    let relative = '';
    const active = (): boolean => !this.openingDocumentCancelled && !this.scanBackground && this.boardOpen;
    this.openingDocumentName = name;
    try {
      await new Promise<void>((resolve) => setTimeout(resolve, 0));
      if (!active()) return;
      let png: Uint8Array | null = null;
      let target = '';
      let flattened = false;
      if (pdf) {
        relative = 'board-export-' + util.generateRandomUUID() + '.tmp';
        target = storage.fullPathPublic(relative);
        if (!await writeBoardDocumentPdf(target, this.boardVisualPages(), this.inkSmoothEnabled, active,
          (): void => { flattened = true; })) return;
      } else {
        png = await renderBoardPagePng(this.boardVisualPage(this.board.Current, this.board), this.inkSmoothEnabled, active);
        if (png === null) return;
      }
      if (!active()) return;
      this.openingDocumentName = '';
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: [name],
        fileSuffixChoices: [pdf ? t('modules.other.visualizer.export.pdfType').replace(/\|/g, ' ') + '|.pdf' :
          t('board.image.pngFileType').replace(/\|/g, ' ') + '|.png'] });
      if (paths.length === 0 || this.openingDocumentCancelled) return;
      if (pdf) await copyDocumentFile(target, paths[0]);
      else if (png !== null) await writeDocumentBytes(paths[0], png);
      promptAction.showToast({ message: t(flattened ? 'app.board.pdfPartialInk' : 'app.board.saved'), duration: flattened ? 4000 : 2000 });
    } catch {
      if (active()) promptAction.showToast({ message: t('dialogs.toast.saveFailed'), duration: 2000 });
    } finally {
      if (relative) storage.delete(relative);
      this.openingDocumentName = '';
      this.openingDocumentCancelled = false;
      this.boardFileBusy = false;
      this.incomingChanged();
    }
  }

  private async loadBoard(entireBoard: boolean = true): Promise<void> {
    if (this.boardFileBusy) {
      return;
    }
    this.boardFileBusy = true;
    try {
      const docPicker = new picker.DocumentViewPicker();
      const uris = await docPicker.select({ maxSelectNumber: 1,
        fileSuffixFilters: [t('board.canvas.whiteboard').replace(/\|/g, ' ') + '|.icink,.icboard,.uink,.enb'] });
      if (uris.length === 0) {
        return;
      }
      if (coursewareFileName(uris[0]).toLowerCase().endsWith('.uink')) {
        await this.openUink(uris[0]);
      } else if (entireBoard) {
        if (await this.confirmBoardReplacement()) await this.applyBoardFile(uris[0]);
      } else {
        const incoming = new BoardDocument();
        if (coursewareFileName(uris[0]).toLowerCase().endsWith('.enb')) incoming.loadPack(await readEnbFile(uris[0]));
        else {
          const archive = await this.loadBoardWithPdfSources((verify: BoardPdfVerifier) => readBoardArchive(uris[0], verify));
          incoming.loadJson(archive.Json);
          incoming.attachPdfSources(archive);
        }
        const current = this.board.Current;
        if (current.HasContent) {
          const confirm = await this.getUIContext().getPromptAction().showDialog({
            title: t('app.board.openPage.title'),
            message: t('app.board.openPage.message'),
            buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' }, { text: t('dialogs.common.replace'), color: '#0067C0' }]
          });
          if (confirm.index !== 1) return;
        }
        if (!await this.prepareBoardInsertion()) return;
        this.board.Pages[this.board.CurrentIndex] = incoming.Current;
        this.releaseBoardPixelMaps();
        this.syncBoard();
      }
    } catch (e) {
      promptAction.showToast({ message: (e as Error).message || t('dialogs.toast.boardOpenFailed'), duration: 2000 });
    } finally {
      this.boardFileBusy = false;
    }
  }

  private captureBoardArchive(): Uint8Array {
    this.controller.FlushTouchLift();
    this.rememberBoardPage();
    const indices = this.mainBoard.Pages.map((_, index: number) => index);
    const side = this.sideBoard;
    const sources = new Map<string, VerifiedBoardPdf>();
    this.mainBoard.collectPdfSources(indices, sources);
    const sideIndices = side?.Pages.map((_, index: number) => index) ?? [];
    side?.collectPdfSources(sideIndices, sources);
    const sidePack = side?.toPack(sideIndices);
    return BoardArchive.save(this.mainBoard.toPack(indices), this.boardArchive, sidePack, side?.CurrentIndex ?? 0, sources);
  }

  private captureCurrentBoardPage(): Uint8Array {
    const indices = [this.boardIndex];
    const sources = new Map<string, VerifiedBoardPdf>();
    this.board.collectPdfSources(indices, sources);
    if (sources.size > 0) return BoardArchive.save(this.board.toPack(indices), null, undefined, 0, sources);
    return util.TextEncoder.create('utf-8').encodeInto(this.board.savePageJson(this.boardIndex));
  }

  private async loadBoardWithPdfSources(load: (verify: BoardPdfVerifier) => Promise<BoardArchive>): Promise<BoardArchive> {
    if (this.boardPdfWorkBusy) return await load(async (): Promise<boolean> => false);
    this.boardPdfWorkBusy = true;
    try {
      return await load(async (bytes: Uint8Array, sha256: string): Promise<boolean> => {
        if (bytes.length > MAX_BOARD_PDF_TRANSFER || this.scanBackground) return false;
        if (await documentDataSha256(bytes) !== sha256 || this.scanBackground) return false;
        this.boardPdfRendererMounted = true;
        return await this.boardPdfBridge.validateBoardPdfPage(bytes) && !this.scanBackground;
      });
    } finally {
      await this.releaseBoardPdfBridge();
    }
  }

  private async openUink(path: string): Promise<void> {
    if (this.coursewareBusy) return;
    const mounted = this.officeRendererMounted;
    this.coursewareBusy = true;
    let archive: BoardArchive | null = null;
    try {
      this.officeRendererMounted = true;
      let text = '';
      try {
        text = await this.officeSource.readUink(path);
      } catch (error) {
        if ((error as Error).message !== '此 UInk 文稿需要 .extra 图片资源') throw new Error((error as Error).message);
        promptAction.showToast({ message: t('app.board.chooseExtraResource') });
        const document = new fileUri.FileUri(path);
        const resources = await new picker.DocumentViewPicker().select({
          maxSelectNumber: 1, fileSuffixFilters: ['.extra'], defaultFilePathUri: document.getFullDirectoryUri()
        });
        if (resources.length === 0) return;
        const resource = new fileUri.FileUri(resources[0]);
        if (resource.name.toLowerCase() !== (document.name + '.extra').toLowerCase()) {
          throw new Error(t('app.board.extraResourceMismatch'));
        }
        text = await this.officeSource.readUink(path, resources[0]);
      }
      archive = await decodeBoardArchive(util.TextEncoder.create('utf-8').encodeInto(text));
    } finally {
      this.officeRendererMounted = mounted && this.mode === 'courseware';
      this.coursewareBusy = false;
    }
    if (archive !== null) await this.applyBoardArchive(archive);
  }

  private async saveUink(): Promise<void> {
    if (this.boardFileBusy || this.coursewareBusy || !this.boardOpen) return;
    this.boardFileBusy = true;
    this.coursewareBusy = true;
    const mounted = this.officeRendererMounted;
    try {
      if (this.sideBoard !== null || this.boardArchive?.SideJson) throw new Error(t('app.board.sideBoardSaveUnsupported'));
      this.controller.FlushTouchLift();
      this.rememberBoardPage();
      const indices = this.board.Pages.map((_, index: number) => index);
      this.officeRendererMounted = true;
      const files = await this.officeSource.writeUink(JSON.stringify(this.board.toPack(indices)));
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: ['InkCanvas.uink'] });
      if (paths.length === 0) return;
      if (files.length > 1) {
        const document = new fileUri.FileUri(paths[0]);
        const name = document.name + '.extra';
        const directory = document.getFullDirectoryUri();
        const resources = await new picker.DocumentViewPicker().save({ newFileNames: [name], defaultFilePathUri: directory });
        if (resources.length === 0) return;
        const resource = new fileUri.FileUri(resources[0]);
        if (resource.name !== name || resource.getFullDirectoryUri() !== directory) {
          throw new Error(t('app.board.imageResourceNameFormat', name));
        }
        await writeBoardArchive(resources[0], files[1]);
      }
      await writeBoardArchive(paths[0], files[0]);
      promptAction.showToast({ message: t('app.board.uinkSaved') });
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('app.board.uinkSaveFailed') });
    } finally {
      this.officeRendererMounted = mounted;
      this.coursewareBusy = false;
      this.boardFileBusy = false;
    }
  }

  private async applyBoardFile(uri: string): Promise<boolean> {
    if (coursewareFileName(uri).toLowerCase().endsWith('.enb')) {
      return await this.applyBoardDocument(await this.readEnbBoard(uri), null);
    }
    return await this.applyBoardArchive(await this.loadBoardWithPdfSources((verify: BoardPdfVerifier) =>
      readBoardArchive(uri, verify)));
  }

  private async readEnbBoard(uri: string): Promise<BoardDocument> {
    const board = new BoardDocument();
    board.loadPack(await readEnbFile(uri));
    return board;
  }

  private async confirmBoardReplacement(): Promise<boolean> {
    const hasContent = this.mainBoard.PageCount > 1 || this.mainBoard.Pages.some((page) => page.HasContent) ||
      (this.sideBoard !== null && (this.sideBoard.PageCount > 1 || this.sideBoard.Pages.some((page) => page.HasContent))) ||
      (this.sideBoard === null && this.boardArchive?.SideJson != null);
    if (!hasContent) return true;
    const result = await this.getUIContext().getPromptAction().showDialog({
      title: t('app.board.openBoard.title'),
      message: t('app.board.openBoard.message'),
      buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' }, { text: t('dialogs.common.replace'), color: '#0067C0' }]
    });
    return result.index === 1;
  }

  private async openIncomingEnb(incoming: IncomingCourseware): Promise<void> {
    this.boardFileBusy = true;
    this.openingDocumentCancelled = false;
    this.openingDocumentName = incomingFileLabel(JSON.stringify(incoming)) || 'ENB';
    const current = (): boolean => !this.openingDocumentCancelled && !this.scanBackground &&
      (!this.incomingCourseware || this.incomingCourseware === 'null');
    try {
      const board = await this.readEnbBoard(incoming.uri);
      if (!current()) return;
      this.openingDocumentName = '';
      if (!await this.confirmBoardReplacement() || !current()) return;
      if (await this.applyBoardDocument(board, null) && this.desktopToolbarOpen) desktopToolbar.close();
    } catch {
      if (current()) promptAction.showToast({ message: t('dialogs.toast.boardOpenFailed'), duration: 2000 });
    } finally {
      this.openingDocumentName = '';
      this.openingDocumentCancelled = false;
      this.boardFileBusy = false;
      this.incomingChanged();
    }
  }

  private async applyBoardArchive(archive: BoardArchive): Promise<boolean> {
    const main = new BoardDocument();
    main.loadJson(archive.Json);
    main.attachPdfSources(archive);
    return await this.applyBoardDocument(main, archive);
  }

  private async applyBoardDocument(main: BoardDocument, archive: BoardArchive | null): Promise<boolean> {
    // Parse the incoming archive first. Cancelling an export leaves both current documents untouched.
    if (!await this.prepareBoardInsertion()) return false;
    this.releaseBoardPixelMaps();
    this.mainBoard = main;
    this.board = main;
    this.sideBoard = null;
    this.sideBoardOpen = false;
    this.boardArchive = archive;
    this.syncBoard();
    return true;
  }

  private toggleSideBoard(): void {
    if (!this.boardOpen) return;
    this.controller.FlushTouchLift();
    this.rememberBoardPage();
    const open = !this.sideBoardOpen;
    if (open && this.sideBoard === null) {
      const side = new BoardDocument();
      side.Background = this.mainBoard.Background;
      const json = this.boardArchive?.SideJson;
      try {
        if (json) {
          side.loadJson(json);
          if (this.boardArchive !== null) side.attachPdfSources(this.boardArchive);
          side.navigate(this.boardArchive?.SidePage ?? 0);
        }
      } catch (error) {
        promptAction.showToast({ message: t('app.board.sideBoardOpenFailed', (error as Error).message) });
        return;
      }
      this.sideBoard = side;
    }
    this.releaseBoardPixelMaps();
    this.board = open ? this.sideBoard ?? this.mainBoard : this.mainBoard;
    this.sideBoardOpen = open;
    this.syncBoard();
  }

  private openLibrary(): void {
    this.libraryNaming = false;
    this.libraryFiles = (this.storage?.list('board-library') ?? [])
      .filter((name: string) => name.endsWith('.icink')).sort();
    this.librarySnapshots = (this.storage?.list('board-history') ?? [])
      .filter((name: string) => /^\d+-[a-f\d]{8}\.icink$/.test(name)).sort().reverse();
    this.libraryOpen = true;
  }

  private async addLibraryBoard(title: string): Promise<void> {
    if (this.libraryBusy || this.storage === null) return;
    const name = title.trim() + '.icink';
    if (/[/\\\x00-\x1f]/.test(name) || title.trim().length === 0 || title.trim().startsWith('.')) {
      promptAction.showToast({ message: t('app.board.enterValidName') });
      return;
    }
    this.libraryBusy = true;
    try {
      await saveLibraryBoard(this.storage.fullPathPublic('board-library'), name, this.captureBoardArchive());
      if (this.libraryOpen) this.openLibrary();
    } catch (error) {
      promptAction.showToast({ message: t('app.board.saveNameExists') });
    } finally {
      this.libraryBusy = false;
    }
  }

  private async openLibraryBoard(name: string): Promise<void> {
    if (this.libraryBusy || this.storage === null || this.libraryFiles.indexOf(name) < 0) return;
    this.libraryBusy = true;
    try {
      if (await this.applyBoardFile(this.storage.fullPathPublic('board-library/' + name))) this.libraryOpen = false;
    } catch (error) {
      promptAction.showToast({ message: t('app.board.openFailed') });
    } finally {
      this.libraryBusy = false;
    }
  }

  private async checkpointBoard(): Promise<void> {
    if (this.libraryBusy || this.storage === null) return;
    this.libraryBusy = true;
    try {
      const name = Date.now().toString() + '-' + util.generateRandomUUID().slice(0, 8) + '.icink';
      const path = this.storage.fullPathPublic('board-history');
      await saveLibraryBoard(path, name, this.captureBoardArchive());
      if (this.libraryOpen) this.openLibrary();
    } catch (error) {
      promptAction.showToast({ message: t('app.board.snapshotFailed') });
    } finally {
      this.libraryBusy = false;
    }
  }

  private async restoreBoardSnapshot(name: string): Promise<void> {
    if (this.libraryBusy || this.storage === null || this.librarySnapshots.indexOf(name) < 0) return;
    this.libraryBusy = true;
    try {
      const path = this.storage.fullPathPublic('board-history/' + name);
      const archive = await this.loadBoardWithPdfSources((verify: BoardPdfVerifier) => readBoardArchive(path, verify));
      // Restore into the editor while keeping an independent copy of the state being replaced.
      const backupName = Date.now().toString() + '-' + util.generateRandomUUID().slice(0, 8) + '.icink';
      await saveLibraryBoard(this.storage.fullPathPublic('board-history'), backupName, this.captureBoardArchive());
      if (await this.applyBoardArchive(archive)) this.libraryOpen = false;
    } catch (error) {
      promptAction.showToast({ message: t('app.board.restoreSnapshotFailed') });
    } finally {
      this.libraryBusy = false;
    }
  }

  private closeBoardCloud(): void {
    this.cloud?.close();
    this.cloud = null;
    this.cloudOpen = false;
    this.cloudBusy = false;
    this.cloudConnected = false;
    this.cloudStatus = '';
    this.cloudNames = [];
    this.cloudFiles = [];
  }

  private async loginBoardCloud(url: string, email: string, password: string): Promise<void> {
    if (this.cloudBusy) return;
    this.cloud?.close();
    const client = new BoardCloud();
    this.cloud = client;
    await this.performBoardCloud(client, async (): Promise<void> => {
      const files = await client.login(url, email, password);
      if (this.cloud !== client) return;
      this.setCloudFiles(files);
      this.cloudConnected = true;
    });
  }

  private async uploadBoardCloud(title: string): Promise<void> {
    const client = this.cloud;
    const name = title.trim();
    if (client === null || this.cloudBusy || name.length === 0 || /[/\\\x00-\x1f]/.test(name)) return;
    await this.performBoardCloud(client, async (): Promise<void> => {
      const files = await client.upload(name + '.icink', this.captureBoardArchive());
      if (this.cloud !== client) return;
      this.setCloudFiles(files);
      this.cloudStatus = t('app.board.cloudBackedUp');
    });
  }

  private async downloadBoardCloud(index: number): Promise<void> {
    const client = this.cloud;
    const file = this.cloudFiles[index];
    if (client === null || file === undefined || this.cloudBusy || this.storage === null) return;
    const directory = this.storage.fullPathPublic('board-library');
    await this.performBoardCloud(client, async (): Promise<void> => {
      const bytes = await client.download(file);
      const archive = await this.loadBoardWithPdfSources((verify: BoardPdfVerifier) => decodeBoardArchive(bytes, verify));
      if (this.cloud !== client) return;
      const filename = file.name.slice(0, -6).replace(/[/\\\x00-\x1f]/g, '_').slice(0, 48);
      await saveLibraryBoard(directory, '云端-' + filename + '-' + util.generateRandomUUID().slice(0, 8) + '.icink', bytes);
      if (this.cloud !== client) return;
      if (await this.applyBoardArchive(archive)) this.closeBoardCloud();
    });
  }

  private setCloudFiles(files: CloudBoardEntry[]): void {
    this.cloudFiles = files;
    this.cloudNames = files.map((file: CloudBoardEntry) => file.name);
    this.cloudStatus = files.length === 0 ? t('app.board.cloudEmpty') : '';
  }

  private async performBoardCloud(client: BoardCloud, work: () => Promise<void>): Promise<void> {
    this.cloudBusy = true;
    this.cloudStatus = '';
    try {
      await work();
    } catch (error) {
      if (this.cloud === client) this.cloudStatus = (error as Error).message;
    } finally {
      if (this.cloud === client) this.cloudBusy = false;
    }
  }

  private formatCountdown(totalSeconds: number): string {
    const h = Math.floor(totalSeconds / 3600);
    const m = Math.floor((totalSeconds % 3600) / 60);
    const sec = totalSeconds % 60;
    const pad = (n: number): string => n < 10 ? '0' + n : '' + n;
    return pad(h) + ':' + pad(m) + ':' + pad(sec);
  }

  private startCountdownTimer(): void {
    this.stopCountdownTimer();
    this.countdownTimer = setInterval(() => {
      this.countdown.tick(Date.now());
      this.countdownDisplay = this.countdown.Display;
      this.countdownRing = this.countdown.Ring;
      this.pushCountdownPiP();
      if (!this.countdown.IsRunning) {
        this.countdownRunning = false;
        this.countdownFinished = true;
        this.stopCountdownTimer();
        this.pushCountdownPiP();
        playCountdownFinish(getContext(this) as common.UIAbilityContext);
      }
    }, this.countdown.tickIntervalMs());
  }

  private stopCountdownTimer(): void {
    if (this.countdownTimer >= 0) {
      clearInterval(this.countdownTimer);
      this.countdownTimer = -1;
    }
  }

  // 开始/暂停（应用内按钮与 PiP 系统控制面板共用）。
  private toggleCountdownPause(): void {
    this.countdownFinished = false;
    this.countdown.startPause(Date.now());
    this.countdownRunning = this.countdown.IsRunning && !this.countdown.IsPaused;
    if (this.countdown.IsRunning) {
      this.startCountdownTimer();
    } else {
      this.stopCountdownTimer();
    }
    this.pushCountdownPiP();
  }

  private countdownPiPParams(): CountdownPiPParams {
    const params = new CountdownPiPParams();
    params.display = this.formatCountdown(this.countdownDisplay);
    params.ring = this.countdownRing;
    params.finished = this.countdownFinished;
    return params;
  }

  private pushCountdownPiP(): void {
    if (this.countdownPiP.IsActive) {
      this.countdownPiP.update(this.countdownPiPParams());
    }
  }

  // 顶层置顶 → 画中画悬浮窗（前台启动；退桌面自动拉起）。空 surface/触摸/后台保活需真机核对。
  private async startCountdownPiP(): Promise<void> {
    if (this.countdownPiP.IsActive) {
      await this.countdownPiP.stop();
      this.countdownPiPActive = false;
      return;
    }
    if (!CountdownPiPService.isSupported()) {
      promptAction.showToast({ message: t('app.countdown.pipUnsupported'), duration: 2000 });
      return;
    }
    const ok = await this.countdownPiP.start(
      this.getUIContext(),
      this.countdownPiPParams(),
      () => { this.toggleCountdownPause(); },
      () => { this.countdownPiPActive = false; }
    );
    this.countdownPiPActive = ok;
    if (!ok) {
      promptAction.showToast({ message: t('app.countdown.pipFailed'), duration: 2000 });
    }
  }

  private editLottery(): void {
    this.stopLotteryTimer();
    this.lotteryRolling = false;
    this.lotteryGroups = [];
    this.lotteryResult = '';
  }

  private closeLottery(): void {
    this.editLottery();
    this.lotteryOpen = false;
  }

  private stopLotteryTimer(): void {
    if (this.lotteryTimer >= 0) {
      clearTimeout(this.lotteryTimer);
      this.lotteryTimer = -1;
    }
  }

  // 抽奖滚动：5 次闪烁（150ms）→ 最终抽选 → 分组输出；单次模式 1.5s 后自动关闭。
  // 镜像 LotteryWindow.RollAsync（flicker 唯一/清空、NoRepeat 持久池 vs 本次唯一、 thirds 分组）。
  private rollLottery(): void {
    if (this.lotteryRolling) {
      return;
    }
    this.stopLotteryTimer();
    const names = applyReplaceRules(this.lotteryNames, this.lotteryReplace);
    this.lottery.loadNames(names.join('\n'));
    this.lottery.PeopleCount = this.settings.randSettings.peopleCount;
    this.lottery.NoRepeat = this.lotteryNoRepeat;
    const pool = this.lottery.PoolSize;
    if (this.lottery.RemainingCount === 0) {
      this.lotteryRemaining = 0;
      this.lotteryResult = t('dialogs.lottery.roundExhausted');
      return;
    }
    const count = Math.min(Math.max(1, this.lotteryCount), pool);
    this.lotteryRolling = true;
    this.lotteryGroups = [];
    this.lotteryResult = '';

    if (this.isMotionReduced()) {
      this.finishLotteryDraw(count);
      return;
    }
    const flickerRandoms: number[] = [];
    for (let i = 0; i < 64; i++) {
      flickerRandoms.push(Math.random());
    }
    const flicker = lotteryFlicker(pool, flickerRandoms);
    let step = 0;
    const flickerStep = (): void => {
      if (step < flicker.length) {
        this.lotteryResult = lotteryDisplayName(names, flicker[step]);
        step++;
        this.lotteryTimer = setTimeout(flickerStep, 150);
        return;
      }
      this.finishLotteryDraw(count);
    };
    flickerStep();
  }

  private finishLotteryDraw(count: number): void {
    // D5：多次抽取走引擎 draw（部分 Fisher-Yates：抽取内唯一 + 不重复池 + 历史封顶 20）。
    const outputs = this.lottery.draw(count);
    this.lotteryRemaining = this.lottery.RemainingCount;
    this.lotteryGroups = lotterySplitGroups(outputs);
    this.lotteryResult = outputs.length === 0 ? t('dialogs.lottery.done') : this.lotteryGroups[0];
    this.lotteryRolling = false;
    if (this.lotterySingle) {
      this.lotteryTimer = setTimeout(() => { this.closeLottery(); }, 1500);
    }
  }

  // D5：从 CSV/TSV/每行一名文件导入名单（UTF-8 优先，失败回退 GBK 解码）。
  private async importRoster(): Promise<void> {
    let uris: string[] = [];
    try {
      const docPicker = new picker.DocumentViewPicker();
      uris = await docPicker.select({ maxSelectNumber: 1,
        fileSuffixFilters: [t('dialogs.common.import').replace(/\|/g, ' ') + '|.csv,.txt,.tsv'] });
    } catch (e) {
      return;
    }
    if (uris.length === 0) {
      return;
    }
    let text = '';
    try {
      const file = await fileIo.open(uris[0], fileIo.OpenMode.READ_ONLY);
      let bytes: Uint8Array;
      try {
        const size = (await fileIo.stat(file.fd)).size;
        if (size > 8 * 1024 * 1024) throw new Error(t('app.lottery.readFailed'));
        bytes = new Uint8Array(await readDocumentBuffer(file.fd, size, t('app.lottery.readFailed')));
      } finally { await fileIo.close(file); }
      try {
        text = util.TextDecoder.create('utf-8', { fatal: true }).decodeToString(bytes);
      } catch (e) {
        text = new util.TextDecoder('gbk').decodeToString(bytes);
      }
    } catch (e) {
      promptAction.showToast({ message: t('app.lottery.readFailed'), duration: 2000 });
      return;
    }
    const names = parseRoster(text);
    if (names.length === 0) {
      promptAction.showToast({ message: t('app.lottery.noNamesParsed'), duration: 2500 });
      return;
    }
    if (!this.lotteryOpen || this.lotteryRolling) return;
    this.lotteryRemaining = -1;
    this.lotteryNames = names.join('\n');
    this.lotteryGroups = [];
    this.lotteryResult = '';
    promptAction.showToast({ message: t('app.lottery.imported', names.length), duration: 2000 });
  }

  private openReplay(): void {
    // G9：回放融合到控制器（display-only Playback；源笔画与历史不动）。
    if (!this.controller.BeginPlayback()) {
      return;
    }
    const playback = this.controller.Playback;
    if (playback === null) {
      return;
    }
    this.replayClock = new ReplayClock(playback.DurationMs);
    this.replayClock.Speed = this.replaySpeed;
    this.replayOpen = true;
    this.replayPlaying = false;
    this.replayProgress = 0;
    this.refreshScene();
  }

  private toggleReplay(): void {
    if (this.replayClock === null) {
      return;
    }
    this.replayClock.toggle();
    this.replayPlaying = this.replayClock.IsPlaying;
    if (this.replayPlaying) {
      this.startReplayTimer();
    } else {
      this.stopReplayTimer();
    }
  }

  private startReplayTimer(): void {
    this.stopReplayTimer();
    this.replayTimer = setInterval(() => {
      if (this.replayClock === null) {
        return;
      }
      this.replayClock.advance(33);
      this.controller.SeekPlayback(this.replayClock.ElapsedMs);
      this.replayProgress = this.replayClock.Progress;
      this.replayPlaying = this.replayClock.IsPlaying;
      this.refreshScene();
      if (!this.replayClock.IsPlaying) {
        this.stopReplayTimer();
      }
    }, 33);
  }

  private stopReplayTimer(): void {
    if (this.replayTimer >= 0) {
      clearInterval(this.replayTimer);
      this.replayTimer = -1;
    }
  }

  private closeReplay(): void {
    this.stopReplayTimer();
    this.controller.EndPlayback();
    this.replayOpen = false;
    this.replayClock = null;
    this.refreshScene();
  }

  // 浮动工具栏命中：容器是 Transparent 命中，事件会同时到达画布层，
  // 因此这里显式拦截 Down 并锁定该指针的 Move/Up，避免拖动工具栏时留下笔迹。
  // 拖动结束或窗口尺寸变化后，把浮动栏钳制回可视区域，
  // 覆盖横竖屏切换、折叠屏展开/折叠、自由多窗缩放等场景。
  private clampBarToWindow(): void {
    if (this.barFrameW <= 0 || this.barFrameH <= 0 || this.windowWidth <= 0 || this.windowHeight <= 0) {
      return;
    }
    const left = this.barFrameX + this.barDragX;
    const top = this.barFrameY + this.barDragY;
    const maxLeft = Math.max(0, this.windowWidth - this.barFrameW);
    const maxTop = Math.max(0, this.windowHeight - this.barFrameH);
    const targetLeft = Math.min(Math.max(0, left), maxLeft);
    const targetTop = Math.min(Math.max(0, top), maxTop);
    if (targetLeft !== left) {
      this.barDragX += targetLeft - left;
    }
    if (targetTop !== top) {
      this.barDragY += targetTop - top;
    }
  }

  // 当前是否有会遮挡画布的模态弹窗/面板；为 true 时画布不接收任何触摸。
  // 画板模式（boardOpen）、PPT 模式、浮条折叠等非模态状态不在此列，画布照常可写。
  private overlayBlocksInk(): boolean {
    return this.toolsOpen || this.selectionModeOpen || this.libraryOpen || this.mobileSheet.length > 0 ||
      this.inkCastPanelOpen || this.constructionOpen
      || this.scanOpen || this.visualizerInstallerOpen || this.physicsLabOpen || this.plotOpen || this.formulaOpen ||
      this.assistantLibraryOpen || this.assistantPicture.length > 0
      || this.assistantAttachBusy || this.cloudOpen || this.cloudWatchOpen || this.cloudScreenModal || this.toolPresetOpen
      || this.pdfOrganizerOpen || this.pdfExportBusy
      || this.windowFollowOpen || this.mcpOpen
      || this.coursewarePasswordOpen
      || this.coursewareBusy || this.wordEditorOpen || this.officeTextOpen || this.officeSlidesOpen ||
      this.officeNotesOpen || this.pptMediaListOpen || this.pptMediaPath.length > 0
      || (this.paletteOpen && !this.palettePinned)
      || this.shapeOpen
      || this.countdownOpen
      || this.lotteryOpen || this.classroomPanel.length > 0
      || this.replayOpen
      || this.guideOpen
      || this.settingsOpen
      || this.webAnnotationOpen
      || this.yesNoOpen
      || this.updateOpen
      || this.changelogOpen
      || this.calibrationOpen || this.palmCalibrationOpen
      || this.aiCaptureOpen
      || this.aiResultOpen
      || this.aiNotesGenerating
      || this.aiNotesOpen
      || this.aiSnapOpen;
  }

  private inFloatingBar(x: number, y: number): boolean {
    if (!this.showFloatingBar()) return false;
    if (this.barFrameW <= 0 || this.barFrameH <= 0) {
      return false;
    }
    const pad = 6;
    const left = this.barFrameX + this.barDragX;
    const top = this.barFrameY + this.barDragY;
    return x >= left - pad && x <= left + this.barFrameW + pad
      && y >= top - pad && y <= top + this.barFrameH + pad;
  }

  private handleTouch(event: TouchEvent): void {
    this.deferInkRefresh = true;
    try {
      this.processTouch(event);
    } finally {
      this.deferInkRefresh = false;
      if (this.inkRefreshPending) this.refreshScene();
    }
  }

  private processTouch(event: TouchEvent): void {
    // 任何模态弹窗/面板打开时，画布一律拒绝书写：这些面板的外层多为 Transparent 命中，
    // 触摸会同时到达画布层，导致在弹窗上点按或拖动时落墨。
    if (this.overlayBlocksInk()) {
      if (this.formulaPointer >= 0) this.finishFormulaDrag();
      this.finishImageDrag(false);
      return;
    }
    if (event.type === TouchType.Down) {
      if (this.settings.gesture.mobilePalmCalibratedErase === true &&
        pointerKind(event.source, event.sourceTool) === PointerKind.Touch) this.refreshPalmScreen();
      if (event.touches.length > 1) this.controller.CancelCalibratedPalm();
    }
    if (event.type === TouchType.Down && this.mode === 'annotate' && !this.startDismissed) this.startDismissed = true;
    if (this.mode === 'courseware' && this.coursewareKind === 'pdf' &&
      !this.pdfSource.canAnnotate && this.controller.Tool !== InkTool.Pan) return;
    const timeMs = event.timestamp / 1000000;
    const touches = event.changedTouches;
    let shift = this.shiftHeld;
    let control = this.ctrlHeld;
    try {
      shift = event.getModifierKeyState?.(['Shift']) ?? shift;
      control = event.getModifierKeyState?.(['Ctrl']) ?? control;
    } catch {}
    // ArkUI SourceTool.Pen=2；pressure/tiltX/tiltY 定义在 BaseEvent 上（API9，已归一化 [0,1]），
    // TouchObject 自身不携带倾角；同一次 TouchEvent 内各触点共享该笔状态。
    // 压感：优先触点级采样（TouchObject.pressure 为 [0,65535)，与 event.pressure [0,1] 量纲不同），
    // 回退事件级，均无则 0.5；hasPressure 仅手写笔通道为真（笔宽调制/报点预测按笔门控，融合两线语义）。
    const isStylus = event.sourceTool === 2;
    const usePressure = isStylus && this.settings.canvas.UseHardwarePressure;
    const useTilt = isStylus && this.settings.canvas.UsePenTilt;
    const tiltX = useTilt ? event.tiltX : 0;
    const tiltY = useTilt ? event.tiltY : 0;
    for (let i = 0; i < touches.length; i++) {
      const touch = touches[i];
      if (event.type === TouchType.Up || event.type === TouchType.Cancel) this.touchInkHistory.end(touch.id);
      const pressure = penPressure(usePressure, event.type === TouchType.Down || event.type === TouchType.Move,
        touch.pressure, event.pressure);
      const width = touch.width === undefined ? 0 : touch.width;
      const height = touch.height === undefined ? 0 : touch.height;
      let px = touch.x;
      let py = touch.y;
      // 坐标合法性：鼠标拖出窗口/屏幕边缘时 ArkUI 会回传负坐标或超界坐标，
      // 直接落盘会在笔迹末端拉出“指向画布中心 / 中心对称位置”的假线段。
      const maxX = this.windowWidth > 0 ? this.windowWidth + 1 : 100000;
      const maxY = this.windowHeight > 0 ? this.windowHeight + 1 : 100000;
      const inRange = Number.isFinite(px) && Number.isFinite(py)
        && px >= -1 && px <= maxX && py >= -1 && py <= maxY;
      if (event.type === TouchType.Down) {
        if (!inRange) {
          continue;
        }
        this.touchXSeen.set(touch.id, px);
        this.touchYSeen.set(touch.id, py);
      } else {
        const lastX = this.touchXSeen.get(touch.id);
        const lastY = this.touchYSeen.get(touch.id);
        const usable = inRange && !(px === 0 && py === 0);
        if (lastX !== undefined && lastY !== undefined && !usable && (lastX !== 0 || lastY !== 0)) {
          px = lastX;
          py = lastY;
        } else if (lastX === undefined || lastY === undefined) {
          continue;
        } else if (inRange) {
          this.touchXSeen.set(touch.id, px);
          this.touchYSeen.set(touch.id, py);
        }
      }
      if (event.type === TouchType.Down) {
        if (this.inFloatingBar(px, py)) {
          this.barPointerId = touch.id;
          continue;
        }
      } else if (touch.id === this.barPointerId) {
        if (event.type === TouchType.Up || event.type === TouchType.Cancel) {
          this.barPointerId = -1;
        }
        continue;
      }
      // The toolbar, selection and other UI routes use the reported physical position.
      const penInk = isStylus && (this.controller.Tool === InkTool.Pen || this.controller.Tool === InkTool.Highlighter);
      const inkX = penInk ? this.penTipX(px) : px;
      const inkY = penInk ? this.penTipY(py) : py;
      const sample = new PointerSample(
        touch.id,
        inkX,
        inkY,
        pressure.Pressure,
        width,
        height,
        pointerKind(event.source, event.sourceTool),
        timeMs,
        shift,
        control,
        tiltX,
        tiltY,
        pressure.HasPressure
      );
      if (this.controller.AdvancedSelection !== null) {
        if (event.type === TouchType.Down) this.controller.onPointerDown(sample);
        else if (event.type === TouchType.Move) this.controller.onPointerMove(sample);
        else this.controller.onPointerUp(sample, event.type === TouchType.Cancel);
        continue;
      }
      if ((this.boardOpen || this.mode === 'courseware') && this.settings.gesture.singleFingerPan &&
        sample.Kind === PointerKind.Touch && this.controller.Tool !== InkTool.Select &&
        this.controller.Tool !== InkTool.Shape &&
        this.controller.Tool !== InkTool.Pan && !this.lassoArmed && !this.ctrlHeld && !this.controller.IsCalibratedPalmContact(sample)) {
        this.cursorVisible = false;
        this.routeDocumentTouch(event.type, sample);
        continue;
      }
      if (this.settings.canvas.isShowCursor || this.controller.Tool === InkTool.Eraser) {
        this.cursorX = inkX;
        this.cursorY = inkY;
        this.cursorVisible = event.type === TouchType.Down || event.type === TouchType.Move;
      }
      if (this.lassoArmed && !this.assistantOpen && this.handleLassoTouch(event.type, touch.id, px, py)) continue;
      if (this.routeBoardHandTouch(event.type, sample)) continue;
      if ((!shift && !control && !this.controller.MultiSelect || this.formulaPointer === touch.id) &&
        this.routeFormulaDrag(event.type, touch.id, px, py)) continue;
      if (this.routeBoardImageDrag(event.type, touch.id, px, py)) {
        if (sample.Kind === PointerKind.Touch && this.dragPointerId === sample.Id) this.boardImageTouch = sample;
        continue;
      }
      if (this.assistantOpen && this.pointInAssistantCard(touch.x, touch.y)) {
        continue;
      }
      if (this.handleLassoTouch(event.type, touch.id, touch.x, touch.y)) {
        continue;
      }
      if (this.routeDocumentTouch(event.type, sample)) continue;
      // Down/Up/Cancel 在派发给控制器之前清空预测段：Invalidated 是同步回调，
      // 若先派发，提交帧会把上一帧残留的预测段又画回活动层且之后无帧清除。
      if (event.type === TouchType.Down) {
        if (this.renderer !== null) {
          this.renderer.clearPrediction();
        }
        this.controller.onPointerDown(sample);
        if (this.controller.liveStrokeFor(sample.Id) !== null) this.touchInkHistory.begin(sample);
      } else if (event.type === TouchType.Move) {
        this.touchInkHistory.move(event, sample, this.controller, inkX - px, inkY - py,
          maxX - 1, maxY - 1, usePressure);
        if (!penInk) {
          this.renderer?.clearPrediction();
        } else if (this.controller.ActiveStroke === this.controller.liveStrokeFor(sample.Id)) {
          this.updateStrokePrediction(event);
        }
      } else if (event.type === TouchType.Up) {
        if (this.renderer !== null) {
          this.renderer.clearPrediction();
        }
        this.controller.onPointerUp(sample);
      } else if (event.type === TouchType.Cancel) {
        if (this.renderer !== null) {
          this.renderer.clearPrediction();
        }
        this.controller.onPointerCanceled(sample);
      }
      if (this.mode === 'courseware') {
        if ((event.type === TouchType.Down || event.type === TouchType.Move) && this.controller.liveStrokeFor(sample.Id) !== null) {
          this.lastCoursewarePointers.set(sample.Id, sample);
        } else {
          this.lastCoursewarePointers.delete(sample.Id);
        }
      }
    }
  }

  private penTipX(x: number): number {
    return this.penOffsetX === 0 ? x : x + this.penOffsetX;
  }

  private penTipY(y: number): number {
    return this.penOffsetY === 0 ? y : y + this.penOffsetY;
  }

  // 手写笔预测段只用于活动层。系统预测缺失时使用近期真实采样计算短尾。
  private updateStrokePrediction(event: TouchEvent): void {
    if (this.renderer === null) return;
    const active = this.controller.ActiveStroke;
    if (active === null || active.Count === 0 || this.controller.HasHeldShapePreview) {
      this.renderer.clearPrediction();
      return;
    }
    const world = this.strokePredictor.tail(event, active, this.viewScale(),
      (x: number, y: number) => this.controller.toWorld(this.penTipX(x), this.penTipY(y)));
    if (world === null) {
      this.renderer.clearPrediction();
      return;
    }
    const last = active.Points[active.Count - 1];
    const width = last.Width > 0 ? last.Width : active.Attributes.BaseWidth;
    this.renderer.setPrediction(
      [last.X, last.Y, world.X, world.Y],
      active.Attributes.effectiveColor().packedArgb(),
      width
    );
  }

  // 图片及旧版助教卡与原生公式共用屏幕到世界坐标的转换。取消拖动时恢复原几何。
  private routeBoardImageDrag(type: TouchType, id: number, x: number, y: number): boolean {
    if (!this.boardOpen || this.controller.Tool !== InkTool.Pan || this.controller.ActiveInkLayer !== 0) {
      this.finishImageDrag(false);
      return false;
    }
    if (type === TouchType.Down) {
      if (this.dragAsset !== null || this.formulaPointer >= 0 || this.boardFileBusy ||
        (this.assistantOpen && this.pointInAssistantCard(x, y))) {
        return false;
      }
      const hit = this.hitBoardImage(x, y);
      if (hit === null) {
        return false;
      }
      this.dragAsset = hit;
      this.dragBefore = snapshotGeometry(hit);
      this.dragStartX = x;
      this.dragStartY = y;
      this.dragPointerId = id;
      return true;
    }
    if (this.dragAsset === null || id !== this.dragPointerId || this.dragBefore === null) {
      return false;
    }
    if (type === TouchType.Move || type === TouchType.Up) {
      const start = this.controller.toWorld(this.dragStartX, this.dragStartY);
      const end = this.controller.toWorld(x, y);
      const dx = end.X - start.X;
      const dy = end.Y - start.Y;
      this.dragAsset.Transform = dx === 0 && dy === 0 ? this.dragBefore.Transform :
        appendTransform(this.dragBefore.Transform, [1, 0, 0, 1, dx, dy]);
      if (type === TouchType.Move) {
        this.boardImagesVersion++;
        this.refreshScene();
        return true;
      }
    }
    if (type === TouchType.Up || type === TouchType.Cancel) {
      const chart = this.dragAsset;
      const tapped = type === TouchType.Up && Math.hypot(x - this.dragStartX, y - this.dragStartY) < 8 &&
        isLabChartMetadata(chart.Metadata ?? '');
      this.finishImageDrag(type === TouchType.Up);
      this.refreshScene();
      this.handleBoardChartTap(tapped ? chart : null);
      return true;
    }
    return false;
  }

  private routeBoardHandTouch(type: TouchType, sample: PointerSample): boolean {
    if (!this.boardOpen || this.controller.Tool !== InkTool.Pan || sample.Kind !== PointerKind.Touch) return false;
    if (type === TouchType.Down && this.boardImageTouch !== null && this.dragPointerId !== sample.Id) {
      const first = this.boardImageTouch;
      this.finishImageDrag(false);
      this.routeDocumentTouch(TouchType.Down, first);
      this.routeDocumentTouch(type, sample);
      this.refreshScene();
      return true;
    }
    if (this.pdfPanPoints.has(sample.Id) || type === TouchType.Down && this.pdfPanPoints.size > 0) {
      return this.routeDocumentTouch(type, sample);
    }
    return false;
  }

  private handleBoardChartTap(chart: BoardAsset | null): void {
    if (chart === null || !isLabChartMetadata(chart.Metadata ?? '')) {
      this.physicsLastTap = null;
      return;
    }
    const now = Date.now();
    if (chart === this.physicsLastTap && now - this.physicsLastTapTime < 440) {
      this.physicsLastTap = null;
      this.openPhysicsLab(chart);
    } else {
      this.physicsLastTap = chart;
      this.physicsLastTapTime = now;
    }
  }

  private finishImageDrag(commit: boolean): void {
    if (this.dragAsset === null || this.dragBefore === null) return;
    if (commit) {
      recordTransform(this.board.Current.History, this.dragAsset, this.dragBefore, snapshotGeometry(this.dragAsset), 'move image');
      this.syncHistoryButtons();
    } else this.dragAsset.Transform = this.dragBefore.Transform;
    this.boardImagesVersion++;
    this.dragAsset = null;
    this.dragBefore = null;
    this.dragPointerId = -1;
    this.boardImageTouch = null;
  }

  private hitBoardImage(x: number, y: number): BoardAsset | null {
    const order = this.boardPaintOrder().order;
    const images = order.native.filter((asset: BoardAsset): boolean => this.board.Current.Images.includes(asset))
      .concat(order.raster.map(item => item.asset));
    for (let i = images.length - 1; i >= 0; i--) {
      const asset = images[i];
      if (asset.IsPageBackground) continue;
      if (hitBoardFrame(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform, this.boardView, x, y)) {
        return asset;
      }
    }
    return null;
  }

  private syncHistoryButtons(): void {
    const history = this.controller.History;
    const content = this.boardOpen ? this.board.Current.HasClearableContent : this.controller.Document.Count > 0;
    if (this.canClear !== content) this.canClear = content;
    const pending = this.controller.HasPendingShape;
    if (this.canUndo !== (pending || history.CanUndo)) this.canUndo = pending || history.CanUndo;
    if (this.canRedo !== (!pending && history.CanRedo)) this.canRedo = !pending && history.CanRedo;
  }

  private undoAction(): void {
    this.controller.Undo();
    this.selectionCharacterSpacing = 1;
    this.selectionLineSpacing = 1;
    this.selectionToolbarHistory++;
    if (this.boardOpen) {
      this.syncBoardLayers();
      this.refreshNativeBoardObjects(true);
      this.refreshScene();
    }
  }

  private redoAction(): void {
    this.controller.Redo();
    this.selectionCharacterSpacing = 1;
    this.selectionLineSpacing = 1;
    this.selectionToolbarHistory++;
    if (this.boardOpen) {
      this.syncBoardLayers();
      this.refreshNativeBoardObjects(true);
      this.refreshScene();
    }
  }

  private refreshScene(): void {
    if (this.deferInkRefresh) {
      this.inkRefreshPending = true;
      return;
    }
    this.inkRefreshPending = false;
    this.syncHistoryButtons();
    const regionActive = this.controller.RegionSelectionActive;
    if (regionActive !== this.regionSelectionActive) this.regionSelectionActive = regionActive;
    const transformActive = this.controller.SelectionTransformActive;
    if (transformActive !== this.selectionTransformActive) this.selectionTransformActive = transformActive;
    const advanced = this.controller.AdvancedSelection;
    if (this.advancedSelectionUi !== advanced) this.advancedSelectionUi = advanced;
    const advancedReady = this.controller.CanApplyAdvancedSelection;
    if (this.advancedSelectionReady !== advancedReady) this.advancedSelectionReady = advancedReady;
    if (this.writingPages && this.boardOpen && !this.writingFocus && this.controller.ActiveStroke === null &&
      this.railVersion !== this.controller.Document.Version) {
      this.railVersion = this.controller.Document.Version;
      if (this.railRefreshTimer < 0) {
        this.railRefreshTimer = setTimeout(() => {
          this.railRefreshTimer = -1;
          this.writingRevision++;
        }, 230);
      }
    }
    if (this.mode === 'courseware') this.scheduleCoursewareCheckpoint();
    if (this.boardNavigatorOpen && this.boardOpen && this.boardNavigatorTimer < 0) {
      this.boardNavigatorTimer = setTimeout(() => {
        this.boardNavigatorTimer = -1;
        if (this.boardNavigatorOpen && this.boardOpen) this.updateBoardNavigator();
      }, 120);
    }
    if (this.boardOpen) {
      const view = matrixToArray(this.controller.ViewTransform);
      if (view.some((value: number, index: number) => value !== this.boardView[index])) {
        this.boardView = view;
        if (this.hasBoardGrid() || this.board.Current.SlideSize !== undefined) this.drawBoardGrid();
      }
    }
    this.paintInkScene();
    if (this.renderer !== null) this.updateAssistantCardPosition();
  }

  private selectionScreenCorners(bounds: Rect, pose: Matrix3x2, view: Matrix3x2): HandlePoint[] {
    const matrix = multiplyMatrix(pose, view);
    return [[bounds.Left, bounds.Top], [bounds.Right, bounds.Top], [bounds.Right, bounds.Bottom],
      [bounds.Left, bounds.Bottom]].map((xy: number[]): HandlePoint => {
      const p = transformPointByMatrix(matrix, xy[0], xy[1]);
      return { X: p.X, Y: p.Y };
    });
  }

  private advancedSelectionPaint(state: AdvancedSelectionState): AdvancedSelectionOverlay | null {
    if (state.First === null) return null;
    const view = this.controller.ViewTransform;
    const first = transformPointByMatrix(view, state.First.X, state.First.Y);
    const guides: HandlePoint[] = [{ X: first.X, Y: first.Y }];
    const reference = state.Mode === AdvancedSelectionMode.Rotate ? this.controller.AdvancedRotationHandle : state.Second;
    if (reference !== null) {
      const second = transformPointByMatrix(view, reference.X, reference.Y);
      guides.push({ X: second.X, Y: second.Y });
    }
    const ghostInk: DrawCommand[] = [];
    const ghostFrames: HandlePoint[][] = [];
    const matrix = state.Matrix;
    if (state.CanApply) {
      const bounds = this.controller.AdvancedSelectionBounds;
      if (bounds !== null) ghostFrames.push(this.selectionScreenCorners(bounds, matrix, view));
      const strokes = this.controller.Selection;
      if (strokes.length <= 64 && strokes.reduce((count: number, stroke: InkStroke): number => count + stroke.Count, 0) <= 2048) {
        let vertices = 8192;
        for (const stroke of strokes) {
          const command = sceneCommandForStroke(stroke, this.inkSmoothEnabled, matrix);
          for (const contour of command.Contours) vertices -= contour.length;
          if (vertices < 0) {
            ghostInk.length = 0;
            break;
          }
          command.Color = 0x9955B6FF;
          ghostInk.push(command);
        }
      }
      const elements = this.controller.SelectedElements;
      if (elements.length > 1 && elements.length <= 32) {
        for (const element of elements) {
          if (!element.isPresent()) continue;
          const frame = element.getFrame();
          ghostFrames.push(this.selectionScreenCorners(frame.Bounds, multiplyMatrix(frame.Transform, matrix), view));
        }
      }
    }
    let left = first.X, right = first.X, top = first.Y, bottom = first.Y;
    for (const group of [guides, ...ghostFrames]) {
      for (const p of group) {
        left = Math.min(left, p.X);
        top = Math.min(top, p.Y);
        right = Math.max(right, p.X);
        bottom = Math.max(bottom, p.Y);
      }
    }
    return { Bounds: [left - 12, top - 12, right + 12, bottom + 12], Guides: guides,
      GhostInk: ghostInk, GhostFrames: ghostFrames };
  }

  private paintInkScene(morphFrame: boolean = false): void {
    if (this.renderer === null) return;
    const hadMorph = this.controller.SmartScriptMorphs.active;
    this.smartScriptPosePainted = false;
    const differentMorph = this.advanceSmartScriptPaint();
    const document = this.controller.Document;
    const hiddenInk = !this.boardOpen && this.controller.Tool === InkTool.Pan && !this.replayOpen &&
      (this.mode === 'courseware' ? this.coursewareKind !== 'pdf' && !this.settings.behavior.isShowStrokeOnSelectInPowerPoint :
        this.settings.canvas.hideStrokeWhenSelecting);
    const playback = this.replayOpen ? this.controller.Playback : null;
    const previewActive = this.controller.PreviewStrokes !== null;
    const view = matrixToArray(this.controller.ViewTransform);
    let committed: DrawCommand[] = [];
    let raster: CanvasRasterLayer[] = [];
    let poses: Map<number, DrawCommand> | null = null;
    if (this.boardOpen) {
      const frame = this.boardPaintFrame(playback?.VisibleStrokes ?? null, previewActive);
      committed = frame.ink;
      raster = this.boardPdfRaster(frame);
      poses = this.boardMorphPoses(frame, raster, view);
    } else if (!hiddenInk) {
      if (playback === null && !previewActive && this.controller.DotAnimations.length === 0) {
        committed = this.committedCommands.forDocument(document, this.inkSmoothEnabled, this.controller.LayerVersion);
      } else {
        this.committedCommands.updateDocument(document);
        let strokes = playback !== null ? playback.VisibleStrokes :
          document.Strokes.filter((stroke: InkStroke) => !this.controller.IsAnimatingDot(stroke));
        if (document.InkLayerCount > 1) {
          strokes = strokes.slice().sort((a: InkStroke, b: InkStroke) =>
            a.InkLayerIndex - b.InkLayerIndex || (a.LayerOrder ?? Number.MAX_SAFE_INTEGER) -
            (b.LayerOrder ?? Number.MAX_SAFE_INTEGER));
        }
        const previewMatrix = this.controller.SelectionPreviewTransform;
        committed = strokes.map((stroke: InkStroke) => {
          const transform = previewActive && this.controller.IsPreviewStroke(stroke) ? previewMatrix : null;
          return playback !== null ? sceneCommandForStroke(stroke, this.inkSmoothEnabled, transform) :
            this.committedCommands.get(stroke, this.inkSmoothEnabled, transform);
        });
      }
    }
    // F3：形状拖动预览（控制器每 move 已算好，此处只做场景透传，不改识别/生成算法）。
    const previews = this.controller.ShapePreview;
    const previewCommands = previews.map((stroke: InkStroke) => sceneCommandForStroke(stroke));
    // F3：框选橡皮筋（视图 DIP 矩形；命中与选择结果仍由控制器负责）。
    const marquee = this.controller.MarqueeBounds;
    const animatedSelection = this.boardOpen && this.controller.HasAnimatedSelection;
    if (this.selectionToolbarOpen && (animatedSelection || this.animatedSelectionToolbar)) this.updateSelectionToolbarPosition();
    this.animatedSelectionToolbar = animatedSelection;
    let selection: SceneSelectionInput | null = null;
    if (this.controller.HasSelection && !this.regionSelectionActive && this.advancedSelectionUi === null) {
      const frame = this.controller.selectionFrameSummary(animatedSelection);
      const b = frame.Bounds;
      const m = frame.Transform;
      selection = {
        Left: b[0], Top: b[1], Right: b[2], Bottom: b[3],
        RotationRadians: Math.atan2(m[1], m[0]), ScreenHandles: this.controller.selectionScreenHandles(animatedSelection)
      };
    }
    if (!hiddenInk && this.pdfReading !== null) {
      const nearby: DrawCommand[] = [];
      const active = this.pdfReading.pages[this.coursewareIndex];
      for (const page of this.pdfReadingImages) {
        if (page.index === this.coursewareIndex) continue;
        const bounds = this.pdfReading.pages[page.index];
        const offset = new Matrix3x2(1, 0, 0, 1, bounds.Left - active.Left, bounds.Top - active.Top);
        let cache = this.pdfPageCommands.get(page.index);
        if (cache === undefined) {
          cache = new CommittedStrokeCommands();
          this.pdfPageCommands.set(page.index, cache);
        }
        for (const command of cache.forDocument(this.courseware.pageDocument(page.index), this.inkSmoothEnabled, 0, offset)) {
          nearby.push(command);
        }
      }
      // The active page stays last so ordinary pen-up can append to the existing composited layer.
      if (nearby.length > 0) committed = nearby.concat(committed);
    }
    const scene = buildSceneFromCommands(
      committed, null, selection, view,
      previewCommands, marquee
    );
    if (this.advancedSelectionUi !== null) scene.AdvancedSelection = this.advancedSelectionPaint(this.advancedSelectionUi);
    if (selection !== null && this.controller.MultiSelect) {
      const strokes = this.controller.Selection;
      let outlineBudget = 16384;
      let pointBudget = 8192;
      if (strokes.length <= 128) {
        for (const stroke of strokes) {
          pointBudget -= stroke.Count;
          if (pointBudget < 0) {
            scene.SelectedInkOutline = [];
            break;
          }
          const command = this.committedCommands.get(stroke, this.inkSmoothEnabled);
          const contours = command.Contours;
          for (const contour of contours) outlineBudget -= contour.length;
          if (outlineBudget < 0) {
            scene.SelectedInkOutline = [];
            break;
          }
          for (const contour of contours) scene.SelectedInkOutline.push(contour);
        }
      }
      const elements = this.controller.SelectedElements;
      if (elements.length <= 64) {
        for (const element of elements) {
          if (!element.isPresent()) continue;
          const frame = element.getFrame();
          scene.SelectedElementFrames.push(this.selectionScreenCorners(frame.Bounds, frame.Transform, this.controller.ViewTransform));
        }
      }
    }
    scene.LiveInk = this.controller.HasHeldShapePreview ? null : this.liveCommands.get(this.controller.ActiveStroke, this.inkSmoothEnabled);
    scene.Laser = this.controller.LaserTrail;
    const renderStart = this.renderHudOpen ? Date.now() : 0;
    this.renderer.render(scene, Invalidation.full(), raster, poses);
    if (this.smartScriptFrameDiagnostics !== null) {
      const end = this.controller.SmartScriptMorphs.active ? null :
        hadMorph && this.smartScriptPaintDocument !== null ? SmartScriptMorphEvent.Finished : SmartScriptMorphEvent.Interrupted;
      this.smartScriptFrameDiagnostics.paint(this.smartScriptPaintTime(), this.smartScriptPosePainted, differentMorph, end);
    }
    if (this.renderHudOpen) this.sampleRenderHud(renderStart, document.Count, committed.length);
    if (!morphFrame || poses === null) {
      this.drawLassoOverlay();
      this.drawDotAnimations();
      this.ensureDotTimer();
    }
    this.scheduleSmartScriptPaint();
  }

  private canReplaceCourseware(): boolean {
    if (this.openingDocumentCancelled) return false;
    if (this.mode !== 'courseware') {
      if (!this.writingInProgress() && !this.boardFileBusy) return true;
      promptAction.showToast({ message: t('modules.other.visualizer.export.boardBusy') });
      return false;
    }
    const unchanged = this.replacingSession === this.courseware && this.courseware.matchesVersions(this.replacingVersions)
      && this.controller.ActiveStroke === null && !this.wordDraftChanged();
    if (!unchanged) promptAction.showToast({ message: t('app.office.unsavedInk') });
    return unchanged;
  }

  private async openCourseware(external: boolean = false, incoming: IncomingCourseware | null = null,
    insertTarget: BoardDocument | null = null): Promise<void> {
    this.controller.FlushTouchLift();
    const storage = this.storage;
    if (storage === null || this.coursewareBusy || this.presentationWindowChanging ||
      this.coursewarePasswordOpen || this.pdfExportBusy) return;
    if (insertTarget !== null) {
      if (!this.boardOpen || this.board !== insertTarget || this.mode !== 'board') return;
      if (insertTarget.PageCount >= BoardDocument.MAX_PAGES) {
        promptAction.showToast({ message: t('modules.pdf.module.boardFull') });
        return;
      }
    }
    if (!external && (this.writingInProgress() || this.boardFileBusy)) {
      promptAction.showToast({ message: t('modules.other.visualizer.export.boardBusy') });
      return;
    }
    this.coursewareBusy = true;
    this.toolsOpen = false;
    let relative = '';
    let keepFile = false;
    try {
      await this.officeSource.waitForSlideRender();
      if (!external && this.mode === 'courseware') {
        if (!await this.confirmLeavingCourseware()) return;
        this.replacingSession = this.courseware;
        this.replacingVersions = this.courseware.captureVersions();
      }
      const context = getContext(this) as common.UIAbilityContext;
      const uris = incoming !== null ? [incoming.uri] : await new picker.DocumentViewPicker(context).select({
        maxSelectNumber: 1,
        fileSuffixFilters: insertTarget !== null ? ['.pdf'] : [t('dialogs.picker.coursewareFilter')]
      });
      if (uris.length === 0) return;
      let name = incoming === null ? coursewareFileName(uris[0]) : incomingFileLabel(JSON.stringify(incoming));
      const ext = incoming?.format ?? name.split('.').pop()?.toLowerCase() ?? '';
      if (incoming !== null && !name.toLowerCase().endsWith('.' + ext)) name += '.' + ext;
      if (insertTarget !== null && !name.toLowerCase().endsWith('.pdf')) throw new Error(t('app.pdf.openInvalid'));
      if (ext !== 'pdf' && !OFFICE_TYPES.includes(ext)) {
        throw new Error(t('dialogs.toast.chooseCoursewareType'));
      }
      if (external) {
        await this.openExternalCourseware(uris[0], name, ext);
        return;
      }

      // The picker is gone. Keep the current workspace intact until the new first page is ready.
      this.openingDocumentCancelled = false;
      this.openingDocumentName = name;
      relative = 'courseware-' + util.generateRandomUUID() + '.' + ext;
      const path = storage.fullPathPublic(relative);
      const original: SourceDocument = { uri: uris[0], fileId: '' };
      const fingerprint = await importCoursewareFile(uris[0], path, true, ext === 'pdf' ? MAX_PDF_DOCUMENT : MAX_DOCUMENT, original);
      if (this.openingDocumentCancelled || (this.mode === 'courseware' && fingerprint === this.coursewareKey)) return;
      if (ext === 'pdf') {
        keepFile = await this.openPdfCourseware(path, fingerprint, name, '', original, insertTarget);
      } else {
        this.officeRendererMounted = true;
        const allow = await allowsOfficeRecovery(path, ext);
        if (this.openingDocumentCancelled) return;
        const archive = await this.restoreCoursewareBundle(fingerprint, ext, allow);
        if (archive === null || this.openingDocumentCancelled) return;
        let candidate: image.PixelMap | null = null;
        try {
          const first = await this.officeSource.open(path, ext, archive.session.CurrentIndex);
          candidate = first.page.bitmap;
          archive.requireCount(first.count);
          if (!this.canReplaceCourseware()) {
            await this.officeSource.discard();
            return;
          }
          // Office switches renderer sessions here. After this point cancellation cannot restore the old renderer.
          this.openingDocumentName = '';
          await this.officeSource.commit();
          await this.verifyWordLayout(archive, first.index, first.page.layoutDigest ?? '');
          this.startCourseware(archive, first.count, first.index, name, ext, !allow, first.page.bitmap);
          candidate = null;
          this.coursewareSourcePath = path;
          this.originalDocument = original;
          keepFile = true;
          this.applyOfficePage(first.page, 0, false);
        } catch (e) {
          await this.officeSource.discard();
          throw new Error(t('app.courseware.renderFailedFormat', name, (e as Error).message ?? ''));
        } finally {
          if (candidate !== null) await candidate.release();
        }
      }
    } catch (e) {
      if (this.openingDocumentCancelled) return;
      const message = e instanceof RangeError ? t('app.office.fileTooLarge') :
        ((e as Error).message || t('dialogs.toast.coursewareOpenFailed'));
      promptAction.showToast({ message: message, duration: 2800 });
    } finally {
      this.openingDocumentName = '';
      this.openingDocumentCancelled = false;
      if (!keepFile && relative) storage.delete(relative);
      if (!this.coursewarePasswordOpen) this.replacingSession = null;
      this.coursewareBusy = false;
    }
  }

  private async openExternalCourseware(uri: string, name: string, ext: string): Promise<void> {
    const storage = this.storage;
    if (storage === null) return;
    const context = getContext(this) as common.UIAbilityContext;
    const presentation = ext === 'ppt' || ext === 'pptx' || ext === 'pps' || ext === 'ppsx';
    const fileName = 'office-handoff-' + ext + '.' + ext;
    const path = storage.fullPathPublic(fileName);
    await importCoursewareFile(uri, path, false);
    if (presentation && this.settings.behavior.isSupportWPS) {
      const result = await openPresentation(context, path, ext);
      if (result === 'wps' || result === 'chooser') return;
    } else if (!presentation) {
      if (await openInOfficeApp(context, path, undefined, null) === 0) return;
    }
    if (await previewPresentation(context, path, name)) return;
    if (presentation && this.settings.behavior.isSupportWPS) {
      const bundle = (isTablet() || is2in1()) ? WPS_PAD_BUNDLE : WPS_PHONE_BUNDLE;
      const action = await this.getUIContext().getPromptAction().showDialog({
        title: t('app.courseware.needOfficeApp.title'),
        message: t('app.courseware.needOfficeApp.message'),
        buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' }, { text: t('app.courseware.needOfficeApp.viewWps'), color: '#0067C0' }]
      });
      if (action.index === 1) await openAppGalleryDetail(context, bundle);
    } else {
      promptAction.showToast({ message: t('dialogs.toast.previewUnavailable'), duration: 2600 });
    }
  }

  private async openPdfCourseware(path: string, fingerprint: string, name: string, password: string,
    original: SourceDocument | null, insertTarget: BoardDocument | null = null): Promise<boolean> {
    let local = password.length > 0 || fileIo.statSync(path).size > MAX_DOCUMENT ||
      !canIUse('SystemCapability.OfficeService.PDFService.Core');
    while (true) {
      this.pdfRendererMounted = this.pdfRendererMounted || local;
      const source = new CoursewarePdfSource(this.pdfBridge, local);
      try {
        const status = await source.open(path, password);
        if (this.openingDocumentCancelled) return false;
        const retryInLocal = !local && (status === PdfOpenResult.Unavailable || status === PdfOpenResult.Invalid ||
          (status === PdfOpenResult.Opened && !source.allowsRecovery(path)));
        if (!retryInLocal) {
          const accepted = await this.loadPdfCourseware(source, status, path, fingerprint, name, password, original, insertTarget);
          if (accepted !== null) return accepted;
        }
      } finally {
        if (this.pdfSource !== source) source.close();
      }
      local = true;
    }
  }

  private async loadPdfCourseware(source: CoursewarePdfSource, status: PdfOpenResult, path: string, fingerprint: string, name: string,
    password: string, original: SourceDocument | null, insertTarget: BoardDocument | null = null): Promise<boolean | null> {
    if (status === PdfOpenResult.PasswordRequired) {
      this.pendingPdfPath = path;
      this.pendingPdfKey = fingerprint;
      this.pendingPdfName = name;
      this.pendingPdfOriginal = original;
      this.pendingPdfInsertTarget = insertTarget;
      this.coursewarePasswordError = this.coursewarePasswordOpen;
      this.coursewarePasswordOpen = true;
      return true;
    }
    if (status !== PdfOpenResult.Opened) {
      throw new Error(status === PdfOpenResult.Unavailable ? t('app.pdf.renderServiceUnavailable') : t('app.pdf.openInvalid'));
    }
    this.coursewarePasswordError = false;
    if (insertTarget !== null && !source.canCopy) throw new Error(t('modules.pdf.status.readOnly'));
    let sourcePath = path;
    let imageMap: image.PixelMap | null = null;
    let accepted = false;
    try {
      const count = source.PageCount;
      if (!Number.isInteger(count) || count <= 0 || count > MAX_PDF_PAGES) {
        throw new Error(t('app.pdf.openInvalid'));
      }
      const allow = password.length === 0 && source.allowsRecovery(path);
      const archive = await this.restoreCoursewareBundle(fingerprint, 'pdf', allow);
      if (archive === null) return false;
      archive.requireCount(count);
      if (source.usesIncrementalSave) {
        const restored = await source.readIncrementalInk();
        if (this.openingDocumentCancelled) return false;
        if (allow) archive.requirePdfInk(restored.map((row: ProtectedPdfStroke, index: number) => row.page + '/ink-' + index));
        if (archive.session.PageCount === 0) {
          archive.session.open(count);
          for (const row of restored) {
            const attributes = new StrokeAttributes();
            attributes.Color = InkColor.fromPackedArgb(row.color);
            attributes.BaseWidth = row.width;
            attributes.TaperKind = TaperKind.None;
            const stroke = new InkStroke(attributes);
            for (let i = 0; i < row.points.length; i += 2) stroke.addPoint(row.points[i], row.points[i + 1]);
            stroke.complete();
            archive.session.pageDocument(row.page).add(stroke);
          }
        }
      } else if (allow) sourcePath = await this.loadEditablePdfInk(path, source, archive);
      if (this.openingDocumentCancelled) return false;
      if (source.PageCount !== count) throw new Error(t('app.pdf.openInvalid'));

      // PDF Kit can load a damaged document and still fail getPage() on a later page.
      // Stage all metadata before replacing the previous reader or its editable ink.
      const sizes: number[][] = [];
      for (let page = 0; page < count; page++) {
        const size = source.pageSize(page);
        sizes.push([1000, size[0] > 0 ? 1000 * size[1] / size[0] : 1414]);
      }
      const session = archive.session;
      const index = Math.min(session.CurrentIndex, count - 1);
      imageMap = await source.renderPage(index);
      if (imageMap === null) {
        if (!source.local) return null;
        throw new Error(t('app.pdf.renderPageFailed'));
      }
      if (!this.canReplaceCourseware()) return false;
      if (insertTarget !== null && (!this.boardOpen || this.mode !== 'board' || this.board !== insertTarget)) return false;

      this.openingDocumentName = '';
      this.startCourseware(archive, count, index, name, 'pdf', !allow, imageMap, source.canAnnotate, insertTarget === null);
      accepted = true;
      this.pdfSource = source;
      this.pdfCanAnnotate = source.canAnnotate;
      this.pdfCanCopy = source.canCopy;
      this.pdfCanOrganize = source.canAnnotate && !source.usesIncrementalSave;
      this.coursewareSourcePath = sourcePath;
      this.originalDocument = original;
      if (sourcePath !== path) this.deleteImportedPdf(path);
      this.openedPdfPassword = password;
      this.pdfHistory = new UndoStack();
      this.controller.BindDocument(session.Current, this.pdfHistory);
      if (!source.canAnnotate) {
        this.controller.Tool = InkTool.Pan;
        this.selectedId = 'mouse';
      }
      this.pdfPageSizes = sizes;
      if (insertTarget !== null) {
        this.pdfOrganizerImportOnly = true;
        this.pdfOrganizerOpen = true;
      }
      if (this.officeRendererMounted) await this.officeSource.close();
      return true;
    } finally {
      if (!accepted) {
        if (sourcePath !== path) this.deleteImportedPdf(sourcePath);
        if (imageMap !== null) await imageMap.release();
      }
    }
  }

  private async loadEditablePdfInk(path: string, source: CoursewarePdfSource, archive: CoursewareRecovery): Promise<string> {
    let cleanPath = '';
    try {
      if (fileIo.statSync(path).size > MAX_DOCUMENT) {
        archive.requirePdfInk(['pdf-kit']);
        return path;
      }
      this.officeRendererMounted = true;
      const records = await this.officeSource.readPdfInk(path);
      if (records.length === 0) {
        archive.requirePdfInk([]);
        return path;
      }
      const base64 = new util.Base64Helper();
      const restored = restorePdfPages(records, source.PageCount, (text: string): Uint8Array =>
        text.length ? base64.decodeSync(text) : new Uint8Array(0));
      const indices = restored.indices;
      archive.requirePdfInk(indices.length === records.length ? restored.sourceIdentities : null);
      if (indices.length === 0) return path;
      cleanPath = path + '.editable.pdf';
      this.writePdfBytes(cleanPath, await this.officeSource.stripPdfInk(indices));
      const count = source.PageCount;
      if (await source.open(cleanPath) !== PdfOpenResult.Opened || source.PageCount !== count) {
        throw new Error('无法加载去除墨迹外观后的 PDF');
      }
      const session = archive.session;
      if (session.PageCount === 0) {
        session.open(count);
        restored.pages.forEach((strokes: InkStroke[], index: number): void => {
          session.pageDocument(index).addRange(strokes);
        });
      }
      return cleanPath;
    } catch {
      archive.requirePdfInk(null);
      if (cleanPath.length > 0) {
        try { await source.open(path); } catch {}
        this.deleteImportedPdf(cleanPath);
      }
      return path;
    }
  }

  private async unlockCoursewarePdf(): Promise<void> {
    if (!this.coursewarePasswordOpen || this.coursewareBusy || !this.coursewarePassword) return;
    this.coursewareBusy = true;
    try {
      const accepted = await this.openPdfCourseware(this.pendingPdfPath, this.pendingPdfKey, this.pendingPdfName,
        this.coursewarePassword, this.pendingPdfOriginal, this.pendingPdfInsertTarget);
      if (!this.coursewarePasswordError) {
        if (accepted) this.pendingPdfPath = '';
        this.cancelCoursewarePassword();
      }
    } catch (e) {
      this.cancelCoursewarePassword();
      promptAction.showToast({ message: (e as Error).message || t('dialogs.toast.pdfOpenFailed') });
    } finally {
      this.coursewarePassword = '';
      this.coursewareBusy = false;
    }
  }

  private cancelCoursewarePassword(): void {
    this.replacingSession = null;
    this.deleteImportedPdf(this.pendingPdfPath);
    this.pendingPdfPath = '';
    this.pendingPdfKey = '';
    this.pendingPdfName = '';
    this.pendingPdfOriginal = null;
    this.pendingPdfInsertTarget = null;
    this.coursewarePassword = '';
    this.coursewarePasswordOpen = false;
    this.coursewarePasswordError = false;
  }

  private deleteImportedPdf(path: string): void {
    if (path) this.storage?.delete(path.substring(path.lastIndexOf('/') + 1));
  }

  private startCourseware(archive: CoursewareRecovery, count: number, index: number,
    name: string, kind: string, protectedSource: boolean, bitmap: image.PixelMap, canAnnotate: boolean = true,
    activateRecovery: boolean = true): void {
    this.resetOfficePage();
    this.closePdfSearch();
    this.pdfOrganizerOpen = false;
    this.clearPdfReading();
    if (this.mode === 'courseware') {
      this.detachCoursewareRecovery(!this.pdfOrganizerImportOnly);
      this.pdfSource.close();
      this.deleteImportedPdf(this.coursewareSourcePath);
      this.coursewareSourcePath = '';
      this.openedPdfPassword = '';
      this.closeAssistant();
    } else {
      this.coursewareFromBoard = this.boardOpen;
      this.coursewareFromSideBoard = this.boardOpen && this.sideBoardOpen;
      this.coursewareReturn = new CoursewareReturn(this.controller, this.selectedId,
        this.controller.Tool === InkTool.Pen ? this.savedPenBrush() : null);
      if (this.boardOpen) this.exitBoard();
      this.annotateDocument = this.controller.Document;
      this.annotateView = this.controller.ViewTransform;
    }
    const session = archive.session;
    if (session.PageCount === 0) session.open(count);
    session.goto(index);
    this.pdfOrganizerImportOnly = false;
    if (activateRecovery) archive.activate();
    this.coursewareRecovery = archive;
    this.coursewareRecoveryWarning = false;
    this.checkpointNoticePending = false;
    this.coursewarePrivate = protectedSource;
    this.courseware = session;
    this.coursewareIndex = index;
    this.coursewareCount = count;
    this.coursewareKind = kind;
    this.coursewareKey = archive.key;
    this.coursewareName = name;
    this.mode = 'courseware';
    if (this.controller.Tool === InkTool.Eraser) this.applyEraserType(true);
    this.applyInkColor();
    this.pptActive = true;
    if (activateRecovery && canAnnotate && (archive.unavailable || !archive.writable)) this.notifyRecoveryFailure();
    this.controller.BindDocument(session.Current, kind === 'pdf' ? null : session.CurrentOfficeHistory);
    this.controller.Palm.PptGestureEligible = this.settings.behavior.isEnableFingerGestureSlideShowControl;
    this.applyGestures();
    this.replaceCoursewareBitmap(bitmap);
  }

  // 自更新 → 市场更新：前台 checkAppUpdate + showUpdateDialog（需已上架/真机/中国境内）。
  private async doCheckUpdate(): Promise<void> {
    const outcome = await checkForUpdate(getContext(this) as common.UIAbilityContext);
    promptAction.showToast({ message: outcome.message, duration: 2500 });
  }

  private async openMarket(): Promise<void> {
    const context = getContext(this) as common.UIAbilityContext;
    const ok = await openAppGalleryDetail(context, ownBundleName(context));
    if (!ok) {
      promptAction.showToast({ message: t('dialogs.toast.marketOpenFailed'), duration: 2000 });
    }
  }

  private async showCoursewarePage(index: number): Promise<void> {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.pdfExportBusy ||
      (index === this.coursewareIndex && this.pdfReading === null) || index < 0 || index >= this.coursewareCount) return;
    this.controller.FlushTouchLift();
    if (this.pdfReading !== null) {
      this.jumpPdfPage(index);
      return;
    }
    this.coursewareBusy = true;
    try {
      const page = this.coursewareKind === 'pdf' ? null : await this.officeSource.render(index);
      const bitmap = page?.bitmap ?? await this.pdfSource.renderPage(index);
      if (bitmap === null) throw new Error('无法渲染课件页面');
      this.closeAssistant();
      this.courseware.goto(index);
      this.coursewareIndex = index;
      this.resetCoursewareViewport();
      this.controller.BindDocument(this.courseware.Current,
        this.coursewareKind === 'pdf' ? this.pdfHistory : this.courseware.CurrentOfficeHistory);
      if (page === null) this.replaceCoursewareBitmap(bitmap);
      else this.applyOfficePage(page, 0, true);
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.pageSwitchFailed') });
    } finally {
      this.coursewareBusy = false;
    }
  }

  private replaceCoursewareBitmap(bitmap: image.PixelMap | null): void {
    const previous = this.coursewarePage;
    if (bitmap === previous) return;
    this.coursewarePage = bitmap;
    if (previous !== null) setTimeout(() => { void previous.release(); }, 100);
    if (bitmap === null) return;
    try {
      const info = bitmap.getImageInfoSync();
      if (info.size.width <= 0 || info.size.height <= 0) return;
      this.coursewareSize = [1000, 1000 * info.size.height / info.size.width];
      this.updateCoursewareTransform();
      this.refreshScene();
    } catch {
      // Keep the current image visible if the device could not report its dimensions.
    }
  }

  private updateCoursewareTransform(): void {
    if (this.pdfReading !== null) {
      this.updatePdfReading(false);
      return;
    }
    if (this.mode !== 'courseware' || this.coursewareSize[0] <= 0 || this.windowWidth <= 0 || this.windowHeight <= 0) return;
    const viewport = this.documentViewport();
    const place = containPlacement(viewport.width, viewport.height, this.coursewareSize[0], this.coursewareSize[1]);
    const zoom = Math.max(0.5, Math.min(3, this.coursewareZoom));
    const centerX = viewport.centerX;
    const centerY = viewport.centerY;
    const scale = place.Scale * zoom;
    const width = this.coursewareSize[0] * scale;
    const height = this.coursewareSize[1] * scale;
    const maxX = Math.max(0, (width - viewport.width) / 2);
    const maxY = Math.max(0, (height - viewport.height) / 2);
    this.coursewarePanX = Math.max(-maxX, Math.min(maxX, this.coursewarePanX));
    this.coursewarePanY = Math.max(-maxY, Math.min(maxY, this.coursewarePanY));
    const x = centerX - width / 2 + this.coursewarePanX;
    const y = centerY - height / 2 + this.coursewarePanY;
    this.coursewareImageRect = [x, y, width, height];
    this.updatePdfHighlights();
    this.controller.ViewTransform = matrixFromArray([scale, 0, 0, scale, x, y]);
  }

  private documentViewport(): DocumentViewport {
    if (this.settings.appearance.useTabletWritingBar && this.writingLayout()) {
      return writingViewport(this.windowWidth, this.windowHeight, false, this.writingFocus, this.writingActions, this.writingPages);
    }
    const readOnly = this.coursewareKind === 'pdf' && this.pdfCanAnnotate === false && this.windowWidth >= 650 &&
      this.windowHeight >= 480;
    return documentViewport(this.windowWidth, this.windowHeight, this.presentationFullscreen, this.collapsed || readOnly,
      this.coursewareKind === 'pdf' && this.pdfSearchOpen);
  }

  private zoomCourseware(factor: number, x: number = this.documentViewport().centerX,
    y: number = this.documentViewport().centerY): void {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.controller.ActiveStroke !== null ||
      !Number.isFinite(factor) || factor <= 0) return;
    if (this.pdfReading !== null) {
      this.zoomPdf(factor, x, y);
      return;
    }
    const next = Math.max(0.5, Math.min(3, this.coursewareZoom * factor));
    if (next === this.coursewareZoom) return;
    this.controller.FlushTouchLift();
    const ratio = next / this.coursewareZoom;
    const viewport = this.documentViewport();
    this.coursewarePanX = this.coursewarePanX * ratio + (x - viewport.centerX) * (1 - ratio);
    this.coursewarePanY = this.coursewarePanY * ratio + (y - viewport.centerY) * (1 - ratio);
    this.coursewareZoom = next;
    this.updateCoursewareTransform();
    this.refreshScene();
  }

  private handlePageAxis(event: AxisEvent): void {
    if (event.action === AxisAction.BEGIN || event.action === AxisAction.END || event.action === AxisAction.CANCEL) {
      this.coursewarePinchScale = 1;
    }
    if (event.action === AxisAction.END || event.action === AxisAction.CANCEL) return;
    if (event.hasAxis(AxisType.PINCH_AXIS)) {
      const scale = event.getPinchAxisScaleValue();
      if (Number.isFinite(scale) && scale > 0) {
        this.zoomCourseware(scale / this.coursewarePinchScale, event.x, event.y);
        this.coursewarePinchScale = scale;
      }
    } else if (this.ctrlHeld) {
      this.zoomCourseware(Math.exp(Math.max(-0.3, Math.min(0.3, -event.getVerticalAxisValue() / 420))), event.x, event.y);
    } else if (this.coursewareZoom > 1) {
      this.controller.FlushTouchLift();
      this.coursewarePanX -= event.getHorizontalAxisValue();
      this.coursewarePanY -= event.getVerticalAxisValue();
      this.updateCoursewareTransform();
      this.refreshScene();
    }
  }

  private resetCoursewareViewport(): void {
    this.pdfPanPoints.clear();
    this.coursewareZoom = 1;
    this.coursewarePanX = 0;
    this.coursewarePanY = 0;
    this.coursewarePinchScale = 1;
  }

  private fitCourseware(): void {
    this.controller.FlushTouchLift();
    if (this.pdfReading !== null) {
      this.pdfZoom = Math.max(0.05, Math.min(2.5, (this.documentViewport().width - 12) / this.pdfReading.width));
      this.jumpPdfPage(this.coursewareIndex);
      return;
    }
    this.resetCoursewareViewport();
    this.updateCoursewareTransform();
    this.refreshScene();
  }

  private async togglePresentationFullscreen(): Promise<void> {
    if (this.mode !== 'courseware' || this.presentationWindowChanging || this.coursewareBusy ||
      (!this.isPresentation() && !this.isWord())) return;
    this.presentationWindowChanging = true;
    try {
      if (this.presentationFullscreen) {
        await this.restorePresentationWindow();
        this.presentationFullscreen = false;
        this.fitCourseware();
        return;
      }
      if (is2in1() || isTablet()) {
        const ability = getContext(this) as common.UIAbilityContext;
        const main = ability.windowStage.getMainWindowSync();
        const status = main.getWindowStatus();
        if (status !== window.WindowStatusType.FULL_SCREEN && main.isInFreeWindowMode()) {
          await main.maximize(window.MaximizePresentation.ENTER_IMMERSIVE_DISABLE_TITLE_AND_DOCK_HOVER);
          this.presentationWindow = main;
          this.presentationWasMaximized = status === window.WindowStatusType.MAXIMIZE;
        }
      }
      this.presentationFullscreen = true;
      this.fitCourseware();
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.presentationFullscreenFailed') });
    } finally {
      this.presentationWindowChanging = false;
    }
  }

  private async restorePresentationWindow(): Promise<void> {
    const main = this.presentationWindow;
    if (main === null) return;
    if (this.presentationWasMaximized) await main.maximize(window.MaximizePresentation.EXIT_IMMERSIVE);
    else await main.recover();
    this.presentationWindow = null;
  }

  private async openOfficeText(): Promise<void> {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.coursewareSourcePath.length === 0) return;
    this.coursewareBusy = true;
    const blocks: OfficeTextBlock[] = [];
    try {
      await this.officeSource.waitForSlideRender();
      if (this.isPresentation()) {
        let extracted: OfficeTextBlock[] = [];
        try { extracted = await this.officeSource.presentationText(this.coursewareIndex); } catch {}
        if (extracted.length === 0 && (this.coursewareKind === 'pptx' || this.coursewareKind === 'ppsx')) {
          extracted = await readPresentationText(this.coursewareSourcePath, this.coursewareIndex);
        }
        for (const block of extracted) blocks.push(block);
      } else {
        let extracted: OfficeTextBlock[] = [];
        try { extracted = await this.officeSource.wordText(); } catch {}
        if (extracted.length === 0 && this.coursewareKind === 'docx' && !this.wordContentEdited) {
          extracted = await readWordText(this.coursewareSourcePath);
        }
        for (const block of extracted) blocks.push(block);
      }
      if (blocks.length === 0) throw new Error(t('app.office.noSelectableText'));
      this.officeTextTitle = this.isWord() ? t('app.office.wordBody') : t('app.office.pageText', this.coursewareIndex + 1);
      this.officeTextBlocks = blocks;
      this.officeTextOpen = true;
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.officeTextReadFailed') });
    } finally {
      this.coursewareBusy = false;
    }
  }

  private async openWordOriginal(): Promise<void> {
    if (!this.isWord() || this.coursewareBusy || this.coursewareSourcePath.length === 0) return;
    this.coursewareBusy = true;
    try {
      const context = getContext(this) as common.UIAbilityContext;
      if (!await previewPresentation(context, this.coursewareSourcePath, this.coursewareName)) {
        promptAction.showToast({ message: t('dialogs.toast.systemPreviewUnavailable') });
      }
    } finally {
      this.coursewareBusy = false;
    }
  }

  private async insertBoardText(text: string): Promise<void> {
    const content = text.trim().slice(0, 20000);
    if (content.length === 0 || !await this.prepareBoardInsertion()) return;
    const location = transformPointByMatrix(invertMatrix(this.controller.ViewTransform),
      this.windowWidth * 0.22, this.windowHeight * 0.22);
    this.addNativeBoardObject(content, '', location.X, location.Y);
  }

  private releaseOfficeSlideThumbnails(): void {
    this.officeSlideGeneration++;
    this.officeSlidesBusy = false;
    const thumbnails = this.officeSlideThumbnails;
    this.officeSlideThumbnails = [];
    thumbnails.forEach((item: OfficeSlideThumbnail) => { void item.bitmap.release(); });
  }

  private async openOfficeSlides(focusSearch: boolean = false): Promise<void> {
    if ((!this.isWord() && !this.isPresentation()) || this.coursewareBusy) return;
    this.officeFocusSearch = focusSearch;
    this.officeSlidesOpen = true;
    await this.loadOfficeSlideThumbnails(Math.floor(this.coursewareIndex / 16) * 16);
  }

  private async loadOfficeSlideThumbnails(start: number): Promise<void> {
    if (!this.officeSlidesOpen || this.officeSlidesBusy || start < 0 || start >= this.coursewareCount) return;
    this.releaseOfficeSlideThumbnails();
    this.officeSlidesBusy = true;
    const generation = this.officeSlideGeneration;
    this.officeSlideStart = start;
    const thumbnails: OfficeSlideThumbnail[] = [];
    try {
      const end = Math.min(this.coursewareCount, start + 16);
      for (let index = start; index < end; index++) {
        if (this.coursewareBusy || generation !== this.officeSlideGeneration) return;
        const page = await this.officeSource.thumbnail(index);
        let published = false;
        try {
          if (generation !== this.officeSlideGeneration || !this.officeSlidesOpen) return;
          const size = page.bitmap.getImageInfoSync().size;
          const scale = Math.min(1, 240 / size.width, 180 / size.height);
          if (scale < 1) await page.bitmap.scale(scale, scale, image.AntiAliasingLevel.MEDIUM);
          if (generation !== this.officeSlideGeneration || !this.officeSlidesOpen) return;
          thumbnails.push({ index: index, bitmap: page.bitmap });
          this.officeSlideThumbnails = thumbnails.slice();
          published = true;
        } finally {
          if (!published) void page.bitmap.release();
        }
      }
    } catch (error) {
      if (generation !== this.officeSlideGeneration) return;
      thumbnails.forEach((item: OfficeSlideThumbnail) => { void item.bitmap.release(); });
      this.officeSlideThumbnails = [];
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.thumbnailFailed') });
    } finally {
      if (generation === this.officeSlideGeneration) this.officeSlidesBusy = false;
    }
  }

  private explainCoursewarePage(): void {
    if (this.coursewareBusy || this.coursewarePage === null || this.coursewareSize[0] <= 0) return;
    const page = this.pdfReading?.pages[this.coursewareIndex];
    const view = this.controller.ViewTransform;
    const place: PagePlacement = { DipWidth: page?.width() ?? this.coursewareSize[0],
      DipHeight: page?.height() ?? this.coursewareSize[1], Scale: view.M11, OffsetX: view.M31, OffsetY: view.M32 };
    const area: SelectionRect = {
      Left: Math.max(0, place.OffsetX),
      Top: Math.max(0, place.OffsetY),
      Right: Math.min(this.windowWidth, place.OffsetX + place.DipWidth * place.Scale),
      Bottom: Math.min(this.windowHeight, place.OffsetY + place.DipHeight * place.Scale)
    };
    this.toolsOpen = false;
    void this.prepareAssistantCapture(area, null, false);
  }

  private exitCourseware(confirmEdits: boolean = true, sessionSaved: boolean = false, resumeBoard: boolean = confirmEdits): void {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.presentationWindowChanging || this.pdfExportBusy) return;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return;
    if (confirmEdits) {
      this.coursewareBusy = true;
      void this.confirmLeavingCourseware().then((confirmed: boolean) => {
        this.coursewareBusy = false;
        if (confirmed) this.exitCourseware(false, true, resumeBoard);
      }).catch(() => { this.coursewareBusy = false; });
      return;
    }
    if (!sessionSaved && this.autoSaveCourseware() && !this.saveCoursewareBundle()) return;
    this.writingFocus = false;
    this.writingPages = false;
    this.writingActions = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.detachCoursewareRecovery(!this.pdfOrganizerImportOnly);
    this.pdfOrganizerImportOnly = false;
    this.replacingSession = null;
    this.coursewareKey = '';
    this.coursewarePrivate = false;
    this.closePdfSearch();
    this.pdfOrganizerOpen = false;
    this.clearPdfReading();
    this.resetOfficePage();
    this.mode = 'annotate';
    this.pptActive = false;
    this.closeAssistant();
    this.replaceCoursewareBitmap(null);
    this.pdfSource.close();
    this.deleteImportedPdf(this.coursewareSourcePath);
    this.coursewareSourcePath = '';
    this.originalDocument = null;
    this.openedPdfPassword = '';
    this.coursewareName = '';
    this.coursewareKind = '';
    this.coursewareSize = [0, 0];
    if (this.officeRendererMounted) void this.officeSource.close();
    this.controller.Palm.PptGestureEligible = false;
    this.controller.BindDocument(this.annotateDocument);
    this.controller.ViewTransform = this.annotateView;
    this.courseware = new CoursewareSession();
    this.applyGestures();
    if (resumeBoard && this.coursewareFromBoard) {
      this.openBoard();
      if (this.coursewareFromSideBoard && this.sideBoard !== null) this.toggleSideBoard();
    }
    const previous = this.coursewareReturn;
    this.coursewareReturn = null;
    if (previous !== null && previous.restore(this.controller)) {
      this.selectedId = previous.selectedId;
      if (this.controller.Tool === InkTool.Eraser) this.applyEraserType(true);
      if (previous.penBrush !== null && this.currentInkBrush() !== previous.penBrush) {
        this.activateInkBrush(previous.penBrush, false);
      }
    }
    this.applyInkColor();
    this.refreshScene();
    this.coursewareFromBoard = false;
    this.coursewareFromSideBoard = false;
  }

  private resetOfficePage(): void {
    void this.restorePresentationWindow().catch(() => {});
    this.presentationFullscreen = false;
    this.resetCoursewareViewport();
    this.officeTextOpen = false;
    this.officeTextBlocks = [];
    this.officeSlidesOpen = false;
    this.releaseOfficeSlideThumbnails();
    this.officeNotesOpen = false;
    this.officeNotes = '';
    this.pptStages = 0;
    this.pptStage = 0;
    this.pptMedia = [];
    this.pptMediaListOpen = false;
    this.pptTransitionEpoch++;
    this.pptTransitionOpacity = 1;
    this.pptTransitionX = 0;
    this.pptTransitionY = 0;
    this.closePresentationMedia();
    this.wordEditorOpen = false;
    this.wordIndex = -1;
    this.wordRows = [];
    this.wordDirty = false;
    this.wordContentEdited = false;
  }

  private isPresentation(): boolean {
    return ['ppt', 'pptx', 'pps', 'ppsx'].includes(this.coursewareKind);
  }

  private isWord(): boolean {
    return this.coursewareKind === 'docx' || this.coursewareKind === 'doc';
  }

  private applyOfficePage(page: OfficePage, stage: number, transition: boolean): void {
    if (this.isWord()) {
      this.wordLayoutDigest = page.layoutDigest ?? '';
      this.coursewareRecovery?.recordLayout(this.coursewareIndex, this.wordLayoutDigest);
      if (this.coursewareRecovery?.unavailable) this.notifyRecoveryFailure();
    }
    this.closePresentationMedia();
    this.officeNotes = page.notes;
    this.pptStage = stage;
    this.pptStages = page.stages;
    this.pptMedia = page.media;
    const epoch = ++this.pptTransitionEpoch;
    const animated = this.isPresentation() && transition && page.transition.length > 0 && !this.isMotionReduced();
    this.pptTransitionOpacity = animated ? 0 : 1;
    this.pptTransitionX = animated && ['push', 'wipe', 'cover'].includes(page.transition) &&
      (page.direction === 'l' || page.direction === 'r') ? (page.direction === 'l' ? 1 : -1) * this.windowWidth * 0.18 : 0;
    this.pptTransitionY = animated && ['push', 'wipe', 'cover'].includes(page.transition) &&
      (page.direction === 'u' || page.direction === 'd') ? (page.direction === 'u' ? 1 : -1) * this.windowHeight * 0.18 : 0;
    this.replaceCoursewareBitmap(page.bitmap);
    if (animated) {
      setTimeout(() => {
        if (this.pptTransitionEpoch !== epoch) return;
        this.getUIContext().animateTo({ duration: page.duration, curve: Curve.EaseOut }, () => {
          this.pptTransitionOpacity = 1;
          this.pptTransitionX = 0;
          this.pptTransitionY = 0;
        });
      }, 32);
    }
  }

  private async advancePresentation(): Promise<void> {
    if (this.coursewareBusy) return;
    if (!this.isPresentation() || this.pptStage >= this.pptStages) {
      await this.showCoursewarePage(this.coursewareIndex + 1);
      return;
    }
    this.coursewareBusy = true;
    try {
      const stage = this.pptStage + 1;
      this.applyOfficePage(await this.officeSource.render(this.coursewareIndex, stage), stage, false);
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.animationPlayFailed') });
    } finally {
      this.coursewareBusy = false;
    }
  }

  private async prepareExternalPresentation(): Promise<void> {
    if (!is2in1() || !this.isPresentation() || this.coursewareBusy || this.coursewareSize[1] <= 0) return;
    if (this.coursewareCount > 160) {
      promptAction.showToast({ message: t('dialogs.toast.externalSyncLimit') });
      return;
    }
    this.coursewareBusy = true;
    try {
      await this.officeSource.waitForSlideRender();
      const slides = await this.officeSource.fingerprints(this.coursewareCount);
      const session = this.courseware;
      await this.openWindowFollow({
        slides, ratio: this.coursewareSize[0] / this.coursewareSize[1],
        documentAt: (index: number) => session.pageDocument(index)
      });
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.externalSyncFailed') });
    } finally { this.coursewareBusy = false; }
  }

  private mediaViewport(): number {
    return Math.max(64, Math.min(420, this.windowHeight - (this.mobileWorkspace() ? 88 : 112)));
  }

  private async playPresentationMedia(index: number): Promise<void> {
    const item = this.pptMedia[index];
    const storage = this.storage;
    if (!item || storage === null || this.coursewareBusy) return;
    this.pptMediaListOpen = false;
    this.coursewareBusy = true;
    this.closePresentationMedia();
    try {
      await this.officeSource.waitForSlideRender();
      const payload = await this.officeSource.media(this.coursewareIndex, index);
      const relative = 'ppt-media-' + util.generateRandomUUID() + '.' + item.extension;
      this.pptMediaRelative = relative;
      const path = storage.fullPathPublic(relative);
      await writeDocumentBytes(path, payload);
      this.pptMediaName = item.label;
      this.pptMediaPath = path;
      if (item.audio) await this.startPresentationAudio(path, payload.byteLength);
    } catch {
      this.closePresentationMedia();
      promptAction.showToast({ message: t('dialogs.toast.embeddedMediaOpenFailed') });
    } finally { this.coursewareBusy = false; }
  }

  private closePresentationMedia(): void {
    this.pptMediaPath = '';
    this.pptMediaName = '';
    this.pptAudioState = '';
    const player = this.pptAudioPlayer;
    const file = this.pptAudioFile;
    this.pptAudioPlayer = null;
    this.pptAudioFile = null;
    if (player !== null) {
      void player.release().catch(() => {}).then(() => {
        if (file !== null) void fileIo.close(file);
      });
    } else if (file !== null) void fileIo.close(file);
    const relative = this.pptMediaRelative;
    this.pptMediaRelative = '';
    if (relative) setTimeout(() => { this.storage?.delete(relative); }, 120);
  }

  private pptAudioStateText(): string {
    if (this.pptAudioState === PPT_AUDIO_LOADING) return t('app.courseware.audioLoading');
    if (this.pptAudioState === PPT_AUDIO_PLAYING) return t('app.courseware.audioPlaying');
    if (this.pptAudioState === PPT_AUDIO_PAUSED) return t('app.courseware.audioPaused');
    if (this.pptAudioState === PPT_AUDIO_COMPLETED) return t('app.courseware.audioCompleted');
    if (this.pptAudioState === PPT_AUDIO_ERROR) return t('app.courseware.audioError');
    return '';
  }

  private async startPresentationAudio(path: string, length: number): Promise<void> {
    this.pptAudioState = PPT_AUDIO_LOADING;
    const file = await fileIo.open(path, fileIo.OpenMode.READ_ONLY);
    if (this.pptMediaPath !== path) {
      await fileIo.close(file);
      return;
    }
    this.pptAudioFile = file;
    const player = await media.createAVPlayer();
    if (this.pptAudioFile !== file || this.pptMediaPath !== path) {
      await player.release();
      return;
    }
    this.pptAudioPlayer = player;
    const showError = (): void => {
      if (this.pptAudioPlayer === player) this.pptAudioState = PPT_AUDIO_ERROR;
    };
    player.on('error', showError);
    player.on('stateChange', (state: media.AVPlayerState) => {
      if (this.pptAudioPlayer !== player) return;
      if (state === 'initialized') void player.prepare().catch(showError);
      else if (state === 'prepared') {
        if (this.scanBackground) this.pptAudioState = PPT_AUDIO_PAUSED;
        else void player.play().catch(showError);
      } else if (state === 'playing') {
        this.pptAudioState = PPT_AUDIO_PLAYING;
        if (this.scanBackground) void player.pause().catch(showError);
      }
      else if (state === 'paused') this.pptAudioState = PPT_AUDIO_PAUSED;
      else if (state === 'completed') this.pptAudioState = PPT_AUDIO_COMPLETED;
    });
    player.fdSrc = { fd: file.fd, offset: 0, length };
  }

  private async togglePresentationAudio(): Promise<void> {
    const player = this.pptAudioPlayer;
    if (player === null) return;
    try {
      if (this.pptAudioState === PPT_AUDIO_PLAYING) await player.pause();
      else await player.play();
    } catch {
      if (this.pptAudioPlayer === player) this.pptAudioState = PPT_AUDIO_ERROR;
    }
  }

  private async loadWordRows(offset: number): Promise<void> {
    if (this.coursewareBusy || !this.isWord()) return;
    this.coursewareBusy = true;
    try {
      const result = await this.officeSource.paragraphs(offset);
      this.wordOffset = offset;
      this.wordParagraphCount = result.count;
      this.wordRows = result.paragraphs;
      this.wordIndex = -1;
      this.wordEditorOpen = true;
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.wordReadFailed') });
    } finally { this.coursewareBusy = false; }
  }

  private async applyWordParagraph(): Promise<void> {
    if (this.wordIndex < 0 || this.coursewareBusy || this.pdfExportBusy) return;
    if (!this.wordDraftChanged()) { this.wordIndex = -1; return; }
    this.coursewareBusy = true;
    try {
      this.controller.FlushTouchLift();
      if (this.courseware.manifest().Slides.length > 0) {
        if (!await this.confirmOfficeInk(true)) return;
      } else if (this.courseware.InkChanged && !await this.confirmInkDeparture()) return;
      const first = await this.officeSource.editParagraph(this.wordIndex, this.wordText, this.coursewareIndex);
      this.detachCoursewareRecovery(true);
      const rows = this.wordRows.slice();
      rows[this.wordIndex - this.wordOffset] = this.wordText;
      this.wordRows = rows;
      this.wordDirty = true;
      this.wordContentEdited = true;
      this.wordIndex = -1;
      this.coursewareCount = first.count;
      this.coursewareKey = '';
      this.courseware.open(first.count);
      this.coursewareIndex = first.index;
      this.courseware.goto(first.index);
      this.controller.BindDocument(this.courseware.Current, this.courseware.CurrentOfficeHistory);
      this.applyOfficePage(first.page, 0, false);
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.bodyEditFailed') });
    } finally { this.coursewareBusy = false; }
  }

  private wordDraftChanged(): boolean {
    return this.wordIndex >= 0 && this.wordText !== this.wordRows[this.wordIndex - this.wordOffset];
  }

  private async leaveWordEditor(close: boolean): Promise<void> {
    if (this.coursewareBusy) return;
    if (this.wordDraftChanged()) {
      this.coursewareBusy = true;
      let choice = 0;
      try {
        const result = await this.getUIContext().getPromptAction().showDialog({
          title: t('app.office.unsavedChanges.title'),
          buttons: [{ text: t('dialogs.common.back'), color: '#0067C0' },
            { text: t('app.office.applyChanges'), color: '#0067C0' },
            { text: t('dialogs.common.discardChanges'), color: '#AC2C21' }]
        });
        choice = result.index;
      } catch { return; }
      finally { this.coursewareBusy = false; }
      if (choice === 1) {
        await this.applyWordParagraph();
        if (this.wordIndex >= 0) return;
      } else if (choice !== 2) return;
    }
    this.wordIndex = -1;
    if (close) this.wordEditorOpen = false;
  }

  private async confirmOfficeInk(reflow: boolean): Promise<boolean> {
    try {
      const result = await this.getUIContext().getPromptAction().showDialog({
        title: t('app.menu.saveAnnotatedPdf'),
        message: t(reflow ? 'app.office.reflowClearsInk' : 'app.office.unsavedInk'),
        buttons: [{ text: t('dialogs.common.back'), color: '#0067C0' },
          { text: t('app.menu.saveAnnotatedPdf'), color: '#0067C0' },
          { text: t('dialogs.common.discardChanges'), color: '#AC2C21' }]
      });
      if (result.index === 1) {
        const written = this.coursewareKind === 'pdf' ? await this.writeDocumentPdf() : await this.saveOfficePdf();
        return written && !this.courseware.InkChanged;
      }
      return result.index === 2;
    } catch { return false; }
  }

  private async confirmLeavingCourseware(): Promise<boolean> {
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null || this.wordDraftChanged()) return false;
    if (this.wordDirty) return await this.confirmWordReplacement();
    return await this.confirmInkDeparture();
  }

  private async confirmInkDeparture(): Promise<boolean> {
    if (this.autoSaveCourseware()) {
      if (this.saveCoursewareBundle()) return true;
      // A failed local write must leave the document open unless a PDF was successfully
      // written or the user explicitly chose to leave without those edits.
    }
    return !this.courseware.InkChanged || await this.confirmOfficeInk(false);
  }

  // The open/exit operation owns coursewareBusy while the prompt and save picker are active.
  private async confirmWordReplacement(): Promise<boolean> {
    try {
      const result = await this.getUIContext().getPromptAction().showDialog({
        title: t('app.office.unsavedChanges.title'),
        buttons: [{ text: t('dialogs.common.back'), color: '#0067C0' },
          { text: t('app.courseware.saveAsDocx'), color: '#0067C0' },
          { text: t('dialogs.common.discardChanges'), color: '#AC2C21' }]
      });
      if (result.index === 1) return await this.writeWordCopy();
      if (result.index !== 2) return false;
      return !this.courseware.InkChanged || await this.confirmOfficeInk(false);
    } catch { return false; }
  }

  private async saveWordCopy(): Promise<void> {
    if (!this.isWord() || this.coursewareBusy) return;
    if (this.wordDraftChanged()) {
      await this.applyWordParagraph();
      if (this.wordIndex >= 0) return;
    }
    this.coursewareBusy = true;
    try { await this.writeWordCopy(); }
    finally { this.coursewareBusy = false; }
  }

  private async writeWordCopy(): Promise<boolean> {
    try {
      const payload = await this.officeSource.wordFile();
      const base = this.coursewareName.replace(/\.docx?$/i, '').slice(0, 100);
      const uris = await new picker.DocumentViewPicker(getContext(this) as common.UIAbilityContext).save({
        newFileNames: [base + '-编辑.docx']
      });
      if (uris.length === 0) return false;
      const key = await coursewareDataFingerprint(payload);
      await writeDocumentBytes(uris[0], payload, this.originalDocument);
      this.wordDirty = false;
      if (key !== this.coursewareKey && this.storage !== null) {
        const previous = this.coursewareRecovery;
        const archive = new CoursewareRecovery(key, 'docx', new CoursewareVault(this.storage), true);
        archive.read();
        const fresh = archive.attachCopy(this.courseware);
        if (fresh) await this.verifyWordLayout(archive, this.coursewareIndex, this.wordLayoutDigest);
        this.cancelCheckpointTimer();
        this.coursewareRecovery = fresh && archive.writable ? archive : null;
        this.coursewarePrivate = false;
        this.coursewareKey = key;
        if (this.coursewareRecovery && this.saveCoursewareBundle()) previous?.discard();
        else if (this.courseware.InkChanged) this.notifyRecoveryFailure();
        previous?.stop();
      } else if (this.coursewareRecovery?.writable) this.saveCoursewareBundle();
      if (this.courseware.InkChanged) return false;
      promptAction.showToast({ message: t('dialogs.toast.wordCopySaved') });
      return true;
    } catch (error) {
      const same = t('app.office.chooseDifferentTarget');
      promptAction.showToast({ message: (error as Error).message === same ? same : t('dialogs.toast.wordCopySaveFailed') });
      return false;
    }
  }

  private openPdfSearch(): void {
    if (this.pdfSearchOpen) {
      this.getUIContext().getFocusController().requestFocus('pdfSearchInput');
      return;
    }
    if (this.controller.ActiveStroke !== null || this.coursewareBusy || this.pdfExportBusy) return;
    this.pdfSearchOpen = true;
    this.updateCoursewareTransform();
    if (this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
  }

  private closePdfSearch(): void {
    if (!this.pdfSearchOpen) return;
    this.pdfSearchOpen = false;
    this.queuePdfSearch('');
    this.updateCoursewareTransform();
    if (this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
  }

  private queuePdfSearch(query: string): void {
    this.pdfSearchRun++;
    this.pdfSource.cancelSearch();
    if (this.pdfSearchTimer >= 0) clearTimeout(this.pdfSearchTimer);
    this.pdfSearchTimer = -1;
    this.pdfQuery = query;
    this.pdfHitIndex = -1;
    this.pdfHits = [];
    this.pdfHighlights = [];
    this.pdfSearchError = '';
    this.pdfSearchBusy = query.trim().length > 0;
    if (this.pdfSearchBusy) this.pdfSearchTimer = setTimeout(() => this.submitPdfSearch(), 300);
  }

  private submitPdfSearch(): void {
    if (!this.pdfSearchOpen || !this.pdfQuery.trim()) return;
    if (this.pdfHits.length > 0) {
      this.stepPdfSearch(1);
      return;
    }
    if (this.pdfSearchTimer < 0 && this.pdfSearchBusy) return;
    if (this.pdfSearchTimer >= 0) clearTimeout(this.pdfSearchTimer);
    this.pdfSearchTimer = -1;
    const run = ++this.pdfSearchRun;
    this.pdfSearchBusy = true;
    this.pdfSearchError = '';
    void this.pdfSource.search(this.pdfQuery).then((hits: PdfSearchHit[]) => {
      if (run !== this.pdfSearchRun) return;
      this.pdfSearchBusy = false;
      this.pdfHits = hits;
      if (hits.length > 0) this.selectPdfHit(0);
    }).catch((error: Error) => {
      if (run !== this.pdfSearchRun) return;
      this.pdfSearchBusy = false;
      this.pdfSearchError = t('modules.pdf.view.searchFailed') + error.message;
    });
  }

  private stepPdfSearch(direction: number): void {
    this.selectPdfHit(pdfSearchIndex(this.pdfHitIndex, this.pdfHits.length, direction));
  }

  private selectPdfHit(index: number): void {
    const hit = this.pdfHits[index];
    if (hit === undefined || this.controller.ActiveStroke !== null || this.coursewareBusy || this.pdfExportBusy) return;
    this.pdfHitIndex = index;
    const layout = this.pdfReading;
    if (layout === null) {
      if (hit.page !== this.coursewareIndex) void this.showCoursewarePage(hit.page);
      this.updatePdfHighlights();
      return;
    }
    this.jumpPdfPage(hit.page);
    const box = hit.boxes[0];
    if (box === undefined) return;
    const page = layout.pages[hit.page];
    this.pdfView.M31 = this.documentViewport().centerX - (page.Left + (box.x + box.width / 2) * page.width()) * this.pdfZoom;
    this.pdfView.M32 = this.documentViewport().centerY - (page.Top + (box.y + box.height / 2) * page.height()) * this.pdfZoom;
    this.updatePdfReading(false);
  }

  private updatePdfHighlights(): void {
    const hit = this.pdfHits[this.pdfHitIndex];
    if (hit === undefined) return;
    const layout = this.pdfReading;
    if (layout === null && hit.page !== this.coursewareIndex) {
      this.pdfHighlights = [];
      return;
    }
    const page = layout?.pages[hit.page];
    const left = page ? page.Left * this.pdfZoom + this.pdfView.M31 : this.coursewareImageRect[0];
    const top = page ? page.Top * this.pdfZoom + this.pdfView.M32 : this.coursewareImageRect[1];
    const width = page ? page.width() * this.pdfZoom : this.coursewareImageRect[2];
    const height = page ? page.height() * this.pdfZoom : this.coursewareImageRect[3];
    this.pdfHighlights = hit.boxes.map((box: PdfHighlight): PdfHighlight => ({
      x: left + box.x * width, y: top + box.y * height, width: box.width * width, height: box.height * height
    }));
  }

  private clearPdfReading(): void {
    this.stopDocumentScroll();
    this.pdfReading = null;
    this.pdfReadingMode = 0;
    this.controller.CommitAcrossPages = null;
    this.pdfPanPoints.clear();
    if (this.pdfRenderTimer >= 0) clearTimeout(this.pdfRenderTimer);
    this.pdfRenderTimer = -1;
    const released = Array.from(this.pdfBitmaps.values());
    this.pdfBitmaps.clear();
    this.pdfBitmapBytes.clear();
    this.pdfRenderMisses.clear();
    this.pdfWindowKey = '';
    this.pdfWanted = [];
    this.pdfOnScreen = [];
    this.pdfPageCommands.clear();
    this.pdfProgressSize = 0;
    this.pdfReadingImages = [];
    setTimeout(() => released.forEach(bitmap => { void bitmap.release(); }), 100);
  }

  private async setPdfReadingMode(mode: number): Promise<void> {
    if (this.coursewareKind !== 'pdf' || this.coursewareBusy || this.pdfExportBusy || this.pdfPageSizes.length === 0) return;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return;
    if (mode === 0) {
      if (this.pdfReading === null) return;
      const source = this.pdfSource;
      const index = this.coursewareIndex;
      this.coursewareBusy = true;
      try {
        const bitmap = await source.renderPage(index);
        if (this.pdfSource !== source || this.mode !== 'courseware' || this.coursewareKind !== 'pdf' ||
          this.pdfReading === null || this.coursewareIndex !== index) {
          if (bitmap !== null) void bitmap.release();
          return;
        }
        if (bitmap === null) throw new Error(t('app.pdf.renderPageFailed'));
        this.clearPdfReading();
        this.controller.Palm.PptGestureEligible = this.settings.behavior.isEnableFingerGestureSlideShowControl;
        this.resetCoursewareViewport();
        this.replaceCoursewareBitmap(bitmap);
        this.updateCoursewareTransform();
        this.refreshScene();
      } catch {
        promptAction.showToast({ message: t('dialogs.toast.pageSwitchFailed') });
      } finally {
        this.coursewareBusy = false;
      }
      return;
    }
    const layout = new PdfReadingLayout(this.pdfPageSizes, mode, mode === 2 && this.pdfSingleCover,
      this.pdfWideGutter ? 160 : 36);
    const startScrolling = this.pdfReading === null;
    this.clearPdfReading();
    this.pdfReadingMode = mode;
    this.pdfReading = layout;
    this.controller.Palm.PptGestureEligible = false;
    if (startScrolling) {
      this.controller.Tool = InkTool.Pan;
      this.selectedId = 'mouse';
      this.paletteOpen = false;
      this.shapeOpen = false;
    }
    this.pdfZoom = Math.min(1, Math.max(0.05, (this.documentViewport().width - 12) / this.pdfReading.width));
    this.controller.CommitAcrossPages = (strokes: InkStroke[], canRefineReaderPen: boolean): boolean =>
      this.commitPdfStroke(strokes, canRefineReaderPen);
    this.jumpPdfPage(this.coursewareIndex);
  }

  private jumpPdfPage(index: number): void {
    const layout = this.pdfReading;
    if (layout === null || !layout.pages[index]) return;
    this.stopDocumentScroll();
    this.pdfTowardEnd = index >= this.coursewareIndex;
    const page = layout.pages[index];
    this.setPdfActivePage(index);
    this.closeAssistant();
    const viewport = this.documentViewport();
    const x = (viewport.width - layout.width * this.pdfZoom) / 2;
    this.pdfView = new Matrix3x2(this.pdfZoom, 0, 0, this.pdfZoom, x, viewport.top - page.Top * this.pdfZoom);
    this.updatePdfReading(false);
  }

  private setPdfActivePage(index: number): void {
    if (index === this.coursewareIndex) return;
    this.controller.FlushTouchLift();
    this.courseware.goto(index);
    this.coursewareIndex = index;
    this.controller.BindDocument(this.courseware.Current, this.pdfHistory);
  }

  private movePdf(dx: number, dy: number): void {
    if (this.pdfReading === null || this.controller.ActiveStroke !== null) return;
    if (Math.abs(dy) > 0.2) this.pdfTowardEnd = dy < 0;
    const x = this.pdfView.M31;
    const y = this.pdfView.M32;
    this.pdfView.M31 += dx;
    this.pdfView.M32 += dy;
    this.updatePdfReading(true);
    if (dy !== 0 && y === this.pdfView.M32 && x === this.pdfView.M31) this.stopDocumentScroll();
  }

  private stopDocumentScroll(): void {
    this.scrollTicket++;
    this.scrollMotion.stop();
  }

  private coastDocument(ticket: number, previous: number = 0): void {
    this.getUIContext().postFrameCallback(new DocumentFrame((time: number) => {
      if (this.scrollTicket !== ticket || this.pdfReading === null || this.pdfPanPoints.size > 0 ||
        this.controller.Tool !== InkTool.Pan || this.overlayBlocksInk() || this.pdfSearchOpen) return;
      const delta = this.scrollMotion.next(previous === 0 ? 16 : time - previous);
      if (delta === 0) return;
      this.movePdf(0, delta);
      if (ticket === this.scrollTicket) this.coastDocument(ticket, time);
    }));
  }

  private zoomPdf(factor: number, x: number, y: number): void {
    if (this.pdfReading === null || this.controller.ActiveStroke !== null || !Number.isFinite(factor) || factor <= 0) return;
    this.stopDocumentScroll();
    const next = Math.max(0.07, Math.min(2.5, this.pdfZoom * factor));
    const change = next / this.pdfZoom;
    this.pdfZoom = next;
    this.pdfView = new Matrix3x2(next, 0, 0, next, x + (this.pdfView.M31 - x) * change,
      y + (this.pdfView.M32 - y) * change);
    this.updatePdfReading(true);
  }

  private updatePdfReading(choosePage: boolean): void {
    const layout = this.pdfReading;
    if (layout === null || this.windowHeight <= 0 || this.windowWidth <= 0) return;
    const view = this.pdfView;
    const zoom = this.pdfZoom;
    const viewWidth = layout.width * zoom;
    const viewport = this.documentViewport();
    view.M31 = viewWidth <= viewport.width ? (viewport.width - viewWidth) / 2 :
      Math.max(viewport.width - viewWidth, Math.min(0, view.M31));
    const bottom = viewport.top + viewport.height - 8;
    view.M32 = Math.max(Math.min(viewport.top, bottom - layout.height * zoom), Math.min(viewport.top, view.M32));
    if (choosePage) {
      const centerY = (viewport.centerY - view.M32) / zoom;
      const focused = layout.pages[this.coursewareIndex];
      // In a two-page spread the center often lands in the gutter. Keep the
      // touched half active until the reader actually moves to another row.
      const centerX = (viewport.centerX - view.M31) / zoom;
      if (centerY < focused.Top || centerY > focused.Bottom || viewWidth > viewport.width) {
        this.setPdfActivePage(layout.nearest(centerX, centerY));
      }
    }
    const active = layout.pages[this.coursewareIndex];
    this.controller.ViewTransform = new Matrix3x2(zoom, 0, 0, zoom, view.M31 + active.Left * zoom, view.M32 + active.Top * zoom);
    const top = (viewport.top - view.M32) / zoom;
    const end = (this.windowHeight - view.M32) / zoom;
    const visible = layout.visible(top, end);
    const track = Math.max(1, viewport.height - 20);
    const span = layout.height * zoom - (bottom - viewport.top);
    const thumb = span > 0 ? Math.min(track, Math.max(36, track * viewport.height / (layout.height * zoom))) : 0;
    this.pdfProgressSize = thumb;
    this.pdfProgressTop = viewport.top + 8 + (span > 0 ? (track - thumb) * (viewport.top - view.M32) / span : 0);
    const key = visible.join(',') + '/' + this.coursewareIndex + '/' + this.pdfTowardEnd;
    if (key !== this.pdfWindowKey) {
      this.pdfWindowKey = key;
      this.pdfWanted = layout.renderOrder(top, end, this.coursewareIndex, this.pdfTowardEnd);
      for (const index of Array.from(this.pdfRenderMisses)) {
        if (!this.pdfWanted.includes(index) || (visible.includes(index) && !this.pdfOnScreen.includes(index))) {
          this.pdfRenderMisses.delete(index);
        }
      }
      this.pdfOnScreen = visible;
      for (const index of this.pdfPageCommands.keys()) {
        if (index === this.coursewareIndex || !visible.includes(index)) this.pdfPageCommands.delete(index);
      }
      this.queuePdfRender();
    }
    const bitmaps: PdfReadingImage[] = [];
    for (const index of visible) {
      const bitmap = this.pdfBitmaps.get(index) ?? null;
      const page = layout.pages[index];
      bitmaps.push({ index, bitmap, x: page.Left * zoom + view.M31, y: page.Top * zoom + view.M32,
        width: page.width() * zoom, height: page.height() * zoom });
    }
    this.pdfReadingImages = bitmaps;
    this.updatePdfHighlights();
    this.refreshScene();
  }

  private queuePdfRender(): void {
    if (this.pdfReading === null || this.pdfRendering || this.pdfRenderTimer >= 0) return;
    this.pdfRenderTimer = setTimeout(() => { void this.renderPdfReading(); }, 12);
  }

  private releaseReadingPage(index: number): void {
    const bitmap = this.pdfBitmaps.get(index);
    this.pdfBitmaps.delete(index);
    this.pdfBitmapBytes.delete(index);
    // An Image node from the last display list may still reference this map.
    if (bitmap !== undefined) setTimeout(() => { void bitmap.release(); }, 100);
  }

  private async renderPdfReading(): Promise<void> {
    this.pdfRenderTimer = -1;
    const layout = this.pdfReading;
    if (layout === null || this.pdfRendering) return;
    const source = this.pdfSource;
    let retained = 0;
    for (const index of Array.from(this.pdfBitmaps.keys())) {
      if (!this.pdfWanted.includes(index)) this.releaseReadingPage(index);
      else retained += this.pdfBitmapBytes.get(index) ?? 0;
    }
    const budget = 64 * 1024 * 1024;
    // Prefer the active page and never let speculative decoding evict visible ink.
    // Rendering one page per turn also yields between native synchronous decodes.
    const target = this.pdfWanted.find((index: number) => !this.pdfBitmaps.has(index) &&
      !this.pdfRenderMisses.has(index) && (this.pdfOnScreen.includes(index) || retained < budget - 8 * 1024 * 1024));
    if (target === undefined) return;
    this.pdfRendering = true;
    let bitmap: image.PixelMap | null = null;
    try {
      bitmap = await source.renderPage(target);
      if (this.pdfReading !== layout || this.pdfSource !== source || !this.pdfWanted.includes(target)) return;
      if (bitmap === null) {
        this.pdfRenderMisses.add(target);
        if (this.pdfOnScreen.includes(target)) promptAction.showToast({ message: t('app.pdf.renderPageFailed') });
        return;
      }
      const size = bitmap.getImageInfoSync().size;
      const bytes = size.width * size.height * 4;
      const limit = budget / Math.max(4, this.pdfWanted.length);
      const scale = Math.min(1, Math.sqrt(limit / Math.max(1, bytes)));
      if (scale < 1) await bitmap.scale(scale, scale, image.AntiAliasingLevel.MEDIUM);
      if (this.pdfReading !== layout || this.pdfSource !== source || !this.pdfWanted.includes(target)) return;
      this.pdfBitmaps.set(target, bitmap);
      this.pdfBitmapBytes.set(target, Math.ceil(bytes * scale * scale));
      bitmap = null;
      if (this.pdfOnScreen.includes(target)) this.updatePdfReading(false);
    } catch {
      if (this.pdfReading === layout && this.pdfSource === source) this.pdfRenderMisses.add(target);
    } finally {
      if (bitmap !== null) void bitmap.release();
      this.pdfRendering = false;
      this.queuePdfRender();
    }
  }

  private openPageOrganizer(edit: boolean = false): void {
    if (this.coursewareBusy || this.pdfExportBusy) return;
    this.stopDocumentScroll();
    this.pdfOrganizerEditing = edit && (this.coursewareKind !== 'pdf' || this.pdfCanCopy || this.pdfCanOrganize);
    this.pdfOrganizerOpen = true;
  }

  private closePageOrganizer(): void {
    if (this.pdfOrganizerImportOnly) this.exitCourseware(false, true, true);
    else this.pdfOrganizerOpen = false;
  }

  private async loadPdfThumbnail(index: number, maxSide: number = 204): Promise<image.PixelMap | null> {
    const session = this.courseware;
    const bitmap = this.coursewareKind === 'pdf' ? await this.pdfSource.renderPage(index) :
      (await this.officeSource.thumbnail(index)).bitmap;
    if (bitmap === null) return null;
    if (session !== this.courseware) {
      await bitmap.release();
      return null;
    }
    let release = false;
    try {
      const size = bitmap.getImageInfoSync().size;
      const strokes = session.pageDocument(index).Strokes;
      const scale = Math.min(1, maxSide / Math.max(size.width, size.height));
      if (strokes.length === 0) {
        if (scale < 1) await bitmap.scale(scale, scale, image.AntiAliasingLevel.MEDIUM);
        return bitmap;
      }
      const width = Math.max(1, Math.round(size.width * scale));
      const height = Math.max(1, Math.round(size.height * scale));
      const context = new OffscreenCanvas(width, height).getContext('2d');
      context.drawImage(bitmap, 0, 0, width, height);
      context.scale(width / 1000, width / 1000);
      CanvasInkRenderer.drawCommands(context, strokes.map(stroke => sceneCommandForStroke(stroke, this.inkSmoothEnabled)));
      const thumbnail = context.getPixelMap(0, 0, width, height);
      release = true;
      return thumbnail;
    } catch {
      return bitmap;
    } finally {
      if (release) await bitmap.release();
    }
  }

  private moveDocument(dx: number, dy: number): void {
    if (this.pdfReading !== null) {
      this.movePdf(dx, dy);
    } else if (this.coursewareZoom > 1 && !this.coursewareBusy) {
      this.coursewarePanX += dx;
      this.coursewarePanY += dy;
      this.updateCoursewareTransform();
      this.refreshScene();
    }
  }

  // A page and its strokes share a transform. The free-canvas pan tool would only move the strokes.
  private routeDocumentTouch(type: TouchType, sample: PointerSample): boolean {
    const touchPan = this.settings.gesture.singleFingerPan === true && sample.Kind === PointerKind.Touch &&
      this.controller.Tool !== InkTool.Select && this.controller.Tool !== InkTool.Shape && this.controller.Tool !== InkTool.Pan &&
      !this.controller.IsCalibratedPalmContact(sample);
    const boardPan = this.boardOpen && sample.Kind === PointerKind.Touch && (touchPan || this.controller.Tool === InkTool.Pan);
    if (this.mode !== 'courseware' && !boardPan) return false;
    const layout = this.pdfReading;
    if (type === TouchType.Down && sample.Kind === PointerKind.Pen) {
      this.stopDocumentScroll();
      this.pdfPanPoints.clear();
    }
    if (this.controller.Tool === InkTool.Pan || touchPan) {
      const points = this.pdfPanPoints;
      if (touchPan && (this.controller.ActiveStroke !== null || this.controller.IsLassoErasing ||
        this.controller.PreviewStrokes !== null)) {
        points.clear();
        if (boardPan) this.controller.ResetBoardViewportPinch();
        this.stopDocumentScroll();
        return true;
      }
      if (type === TouchType.Down && points.size < 2) {
        this.stopDocumentScroll();
        if (layout !== null && points.size === 0) this.scrollMotion.begin(sample.TimeMs);
        points.set(sample.Id, sample);
        if (boardPan && points.size === 2) {
          const pair = Array.from(points.values());
          this.controller.ApplyBoardViewportPinch(pair[0], pair[1]);
        }
      } else if (type === TouchType.Move) {
        const previous = points.get(sample.Id);
        if (previous === undefined) return true;
        const second = Array.from(points.values()).find(pointer => pointer.Id !== sample.Id);
        points.set(sample.Id, sample);
        if (boardPan && second !== undefined) {
          const pair = Array.from(points.values());
          this.controller.ApplyBoardViewportPinch(pair[0], pair[1]);
        } else if (second !== undefined) {
          const distance = Math.hypot(previous.X - second.X, previous.Y - second.Y);
          const next = Math.hypot(sample.X - second.X, sample.Y - second.Y);
          const x = (previous.X + second.X) / 2;
          const y = (previous.Y + second.Y) / 2;
          const dx = (sample.X - previous.X) / 2;
          const dy = (sample.Y - previous.Y) / 2;
          const zoom = distance > 6 && (!touchPan || this.settings.gesture.isEnableTwoFingerZoom) ? next / distance : 1;
          if (zoom !== 1) this.zoomCourseware(zoom, x, y);
          this.moveDocument(dx, dy);
        } else if (boardPan) {
          this.controller.adjustViewport(previous.X, previous.Y, sample.X - previous.X, sample.Y - previous.Y, 1);
        } else {
          if (layout !== null) this.scrollMotion.drag(sample.Y - previous.Y, sample.TimeMs);
          this.moveDocument(sample.X - previous.X, sample.Y - previous.Y);
        }
      } else {
        if (boardPan && type === TouchType.Up && points.size === 2 && points.has(sample.Id)) {
          points.set(sample.Id, sample);
          const pair = Array.from(points.values());
          this.controller.ApplyBoardViewportPinch(pair[0], pair[1]);
        }
        const tracked = points.delete(sample.Id);
        if (boardPan && tracked) {
          this.controller.ResetBoardViewportPinch();
          if (!points.size) this.rememberBoardPage();
          else if (type === TouchType.Cancel) this.rememberBoardPage();
        }
        if (type === TouchType.Cancel) {
          points.clear();
          this.stopDocumentScroll();
        } else if (layout !== null && tracked && points.size === 0 && !this.isMotionReduced() &&
          this.scrollMotion.release(sample.TimeMs)) this.coastDocument(this.scrollTicket);
      }
      return true;
    }
    if (layout === null) return false;
    if (type === TouchType.Down && this.controller.ActiveStroke === null) {
      this.setPdfActivePage(layout.nearest((sample.X - this.pdfView.M31) / this.pdfZoom,
        (sample.Y - this.pdfView.M32) / this.pdfZoom));
      const page = layout.pages[this.coursewareIndex];
      this.controller.ViewTransform = new Matrix3x2(this.pdfZoom, 0, 0, this.pdfZoom,
        this.pdfView.M31 + page.Left * this.pdfZoom, this.pdfView.M32 + page.Top * this.pdfZoom);
    }
    return false;
  }

  private readerInkContext(page: number = this.coursewareIndex): ReaderInkOptions | null {
    if (this.mode !== 'courseware') return null;
    const placement = this.pdfReading?.pages[page];
    const mode = this.controller.SmartScriptMode;
    const options = smartScriptOptions(mode);
    return {
      enabled: this.settings.canvas.readerSmartScript === true && (this.coursewareKind !== 'pdf' || this.pdfCanAnnotate),
      width: placement?.width() ?? this.coursewareSize[0],
      height: placement?.height() ?? this.coursewareSize[1],
      strength: mode === SmartScriptMode.Off ? 0.65 : options.strength,
      straightenStrokes: this.controller.SmartScriptStraightenStrokes,
      optimizeCjk: this.controller.SmartScriptOptimizeCjk
    };
  }

  private commitPdfStroke(strokes: InkStroke[], canRefineReaderPen: boolean = false): boolean {
    const layout = this.pdfReading;
    if (layout === null || strokes.length !== 1) return false;
    const parts: PdfStrokePart[] = layout.split(strokes[0], this.coursewareIndex);
    if (parts.length === 0) return false;
    if (parts.length === 1 && canRefineReaderPen) {
      const part = parts[0];
      const options = this.readerInkContext(part.index);
      if (options !== null && options.enabled) {
        part.stroke = refineReaderPen(part.stroke, this.courseware.pageDocument(part.index).Strokes, options);
      }
    }
    for (const part of parts) this.courseware.pageDocument(part.index).add(part.stroke);
    const session = this.courseware;
    this.pdfHistory.push({
      Name: t('app.pdf.crossPageInkUndo'),
      Apply: (): void => {
        for (const part of parts) session.pageDocument(part.index).add(part.stroke);
      },
      Revert: (): void => {
        for (const part of parts) session.pageDocument(part.index).removeAll([part.stroke]);
      }
    });
    return true;
  }

  // ---- AI 魔法套索：入口与采集 -------------------------------------------

  private lassoEntryX(): number {
    if (this.cursorVisible) {
      return this.cursorX + 18;
    }
    return Math.max(24, this.windowWidth - 190);
  }

  private lassoEntryY(): number {
    if (this.cursorVisible) {
      return this.cursorY + 18;
    }
    return Math.max(96, this.windowHeight * 0.5);
  }

  private armMagicLasso(): void {
    this.lassoArmed = true;
    this.lassoPoints = [];
    this.lassoActive = false;
    promptAction.showToast({ message: t('app.ai.lassoHint'), duration: 2000 });
  }

  // A normal selection can include images. A freehand magic lasso passes only
  // the matching strokes and never inherits the previous object selection.
  private triggerMagicLasso(): void {
    if (this.controller.HasSelection) {
      this.captureSelectedObjects(false);
    } else if (this.controller.Tool === InkTool.Select) {
      this.armMagicLasso();
    }
  }

  private captureSelectedObjects(attachment: boolean): void {
    const selected: BoardAsset[] = [];
    for (const item of this.controller.SelectedElements) {
      const asset = item instanceof BoardSelectionElement ? item.selectedAsset() : null;
      if (asset === null) {
        this.assistantNotice(t('app.ai.invalidSelection'));
        return;
      }
      selected.push(asset);
    }
    this.stageSelectedItems(this.controller.Selection.slice(), selected, attachment);
  }

  private stageSelectedItems(hits: InkStroke[], selected: BoardAsset[], attachment: boolean): void {
    const assets = this.boardOpen ? this.board.Current.Images.concat(this.board.Current.Media) : [];
    const plan = planBoardCapture(this.controller.Document.Strokes, hits, assets, selected, CAPTURE_MAX_EDGE);
    if (plan === null) {
      this.assistantNotice(t('app.ai.invalidSelection'));
      return;
    }
    const area: SelectionRect = { Left: plan.Left, Top: plan.Top, Right: plan.Right, Bottom: plan.Bottom };
    void this.prepareAssistantCapture(this.worldRectToView(area), plan, attachment);
  }

  private handleLassoTouch(type: TouchType, id: number, x: number, y: number): boolean {
    if (this.controller.Tool !== InkTool.Select) {
      return false;
    }
    if (!this.lassoArmed) {
      return false;
    }
    if (type === TouchType.Down) {
      this.lassoActive = true;
      this.lassoPointerId = id;
      this.lassoPoints = [{ X: x, Y: y }];
      return true;
    }
    if (!this.lassoActive || id !== this.lassoPointerId) {
      return false;
    }
    if (type === TouchType.Move) {
      const count = this.lassoPoints.length;
      if (count > 0) {
        const last = this.lassoPoints[count - 1];
        const dx = x - last.X;
        const dy = y - last.Y;
        if (dx * dx + dy * dy >= 4) {
          this.lassoPoints.push({ X: x, Y: y });
        }
      }
      return true;
    }
    if (type === TouchType.Up) {
      this.lassoActive = false;
      this.lassoPointerId = -1;
      this.finishLasso();
      return true;
    }
    if (type === TouchType.Cancel) {
      this.lassoActive = false;
      this.lassoArmed = false;
      this.lassoPointerId = -1;
      this.lassoPoints = [];
      return true;
    }
    return false;
  }

  private finishLasso(): void {
    const points = this.lassoPoints;
    this.lassoPoints = [];
    this.lassoArmed = false;
    if (points.length < 4 || !isClosedPath(points)) {
      promptAction.showToast({ message: t('app.ai.closedRegionRequired'), duration: 1600 });
      return;
    }
    const bounds = lassoBounds(points);
    if (!usableSelection(bounds)) {
      promptAction.showToast({ message: t('app.ai.invalidSelection'), duration: 1600 });
      return;
    }
    const polygon = closePath(points);
    const worldPolygon = this.toWorldPolygon(polygon);
    const hits: InkStroke[] = [];
    const strokes = this.controller.Document.Strokes;
    for (let i = 0; i < strokes.length; i++) {
      const strokePoints = this.strokeAsLassoPoints(strokes[i]);
      if (strokePoints.length > 0 && strokeHitByLasso(strokePoints, worldPolygon)) {
        hits.push(strokes[i]);
      }
    }
    if (hits.length === 0) {
      promptAction.showToast({ message: t('app.ai.noInkInSelection'), duration: 1600 });
      return;
    }
    this.stageSelectedItems(hits, [], false);
  }

  private strokeAsLassoPoints(stroke: InkStroke): LassoPoint[] {
    const points: LassoPoint[] = [];
    for (let i = 0; i < stroke.Count; i++) {
      const point = stroke.Points[i];
      points.push({ X: point.X, Y: point.Y });
    }
    return points;
  }

  private toWorldPolygon(points: LassoPoint[]): LassoPoint[] {
    const world: LassoPoint[] = [];
    for (let i = 0; i < points.length; i++) {
      const converted = this.controller.toWorld(points[i].X, points[i].Y);
      world.push({ X: converted.X, Y: converted.Y });
    }
    return world;
  }

  private viewRectToWorld(rect: SelectionRect): SelectionRect {
    const topLeft = this.controller.toWorld(rect.Left, rect.Top);
    const bottomRight = this.controller.toWorld(rect.Right, rect.Bottom);
    return {
      Left: Math.min(topLeft.X, bottomRight.X),
      Top: Math.min(topLeft.Y, bottomRight.Y),
      Right: Math.max(topLeft.X, bottomRight.X),
      Bottom: Math.max(topLeft.Y, bottomRight.Y)
    };
  }

  private worldRectToView(rect: SelectionRect): SelectionRect {
    const topLeft = transformPointByMatrix(this.controller.ViewTransform, rect.Left, rect.Top);
    const bottomRight = transformPointByMatrix(this.controller.ViewTransform, rect.Right, rect.Bottom);
    return {
      Left: Math.min(topLeft.X, bottomRight.X),
      Top: Math.min(topLeft.Y, bottomRight.Y),
      Right: Math.max(topLeft.X, bottomRight.X),
      Bottom: Math.max(topLeft.Y, bottomRight.Y)
    };
  }

  private viewScale(): number {
    const view = this.controller.ViewTransform;
    const determinant = view.M11 * view.M22 - view.M12 * view.M21;
    const scale = Math.sqrt(Math.abs(determinant));
    return scale > 0.01 ? scale : 1;
  }

  // ---- AI 魔法套索：会话与请求 -------------------------------------------

  private assistantConfig(): AiConfig {
    const config = readAiConfig();
    const profile = this.assistantProfiles[this.assistantModelIndex - 1];
    if (profile !== undefined) {
      config.Endpoint = profile.endpoint;
      config.Model = profile.model;
      config.Protocol = profile.protocol ?? AssistantProtocol.Gateway;
      config.CredentialId = profile.credentialId ?? '';
    }
    return config;
  }

  private loadAssistantLibrary(): void {
    this.assistantModelNames = [t('app.assistant.environmentDefault')];
    try {
      const raw = this.storage?.readText('assistant-models.json');
      if (raw !== null && raw !== undefined) {
        const preferences = JSON.parse(raw) as AssistantPreferences;
        this.assistantProfiles = preferences.profiles;
        this.assistantModelIndex = Math.min(Math.max(0, preferences.active), preferences.profiles.length);
        this.assistantModelNames = [t('app.assistant.environmentDefault'),
          ...preferences.profiles.map((profile: AssistantModelProfile) => profile.name)];
      }
    } catch (error) {
      this.assistantProfiles = [];
      this.assistantModelIndex = 0;
    }
    this.assistantDemoMode = this.assistantConfig().Endpoint.length === 0;
    try {
      const raw = this.storage?.readText('assistant-archive.json');
      if (raw !== null && raw !== undefined) {
        this.assistantArchives = JSON.parse(raw) as AssistantArchive[];
        this.syncAssistantArchiveNames();
      }
    } catch (error) {
      this.assistantArchives = [];
      this.assistantArchiveNames = [];
    }
  }

  private async saveAssistantProfiles(profiles: AssistantModelProfile[], active: number): Promise<boolean> {
    if (active < 0 || active > profiles.length) return false;
    const current = this.assistantConfig();
    const target = profiles[active - 1];
    const next = readAiConfig();
    const differentService = (target?.endpoint ?? next.Endpoint) !== current.Endpoint ||
      (target?.protocol ?? AssistantProtocol.Gateway) !== current.Protocol;
    const endChat = differentService && this.assistantOpen;
    if (endChat) {
      const files = this.assistantAttachmentNames;
      const message = this.assistantModelNames[this.assistantModelIndex] + ' → ' +
        (target?.name ?? t('app.assistant.environmentDefault')) + (files.length ?
        '\n' + t('controls.panel.remove') + ' · ' + t('controls.assistantLibrary.attachments') + ' (' + files.length + ')' : '');
      if (!await this.confirmAssistantChange(t('dialogs.common.close') + ' · ' + t('controls.assistant.title'),
        message, t('dialogs.common.close'))) return false;
    }
    const preferences: AssistantPreferences = { active: active, profiles: profiles };
    if (!this.storage?.writeTextAtomic('assistant-models.json', JSON.stringify(preferences))) {
      promptAction.showToast({ message: t('dialogs.toast.modelSaveFailed') });
      return false;
    }
    // A new service must never receive a previous service's selection, image or transcript automatically.
    if (endChat) this.closeAssistant();
    this.assistantProfiles = profiles;
    this.assistantModelIndex = active;
    const config = this.assistantConfig();
    this.assistantDemoMode = config.Endpoint.length === 0;
    this.assistantModelNames = [t('app.assistant.environmentDefault'),
      ...profiles.map((profile: AssistantModelProfile) => profile.name)];
    if (this.assistantOpen) this.assistantClient = new AiClient(config);
    return true;
  }

  private async confirmAssistantChange(title: string, message: string, action: string): Promise<boolean> {
    try {
      const choice = await this.getUIContext().getPromptAction().showDialog({ title, message, buttons: [
        { text: t('dialogs.common.cancel'), color: '#0067C0' }, { text: action, color: '#C42B1C' }
      ] });
      return choice.index === 1;
    } catch { return false; }
  }

  private async selectAssistantModel(index: number): Promise<boolean> {
    if (this.assistantProfileBusy) return false;
    if (index === this.assistantModelIndex) return true;
    this.assistantProfileBusy = true;
    try {
      return await this.saveAssistantProfiles(this.assistantProfiles, index);
    } finally {
      this.assistantProfileBusy = false;
    }
  }

  private async addAssistantModel(input: AssistantModelProfile, key: string, forget: boolean): Promise<number> {
    if (this.assistantProfileBusy) return -1;
    this.assistantProfileBusy = true;
    const name = input.name.trim();
    const model = input.model.trim();
    const protocol = input.protocol ?? AssistantProtocol.Gateway;
    let created = '';
    try {
      const parsed = arkUrl.URL.parseURL(input.endpoint.trim());
      const profiles = this.assistantProfiles.slice();
      const existing = profiles.findIndex((profile: AssistantModelProfile) => profile.name === name);
      const index = existing < 0 ? profiles.length : existing;
      if (parsed.protocol !== 'https:' || !parsed.hostname || parsed.username || parsed.password || parsed.hash ||
        parsed.search || !name || !model || name.length > 80 || model.length > 256 || index >= 24 ||
        name === this.assistantModelNames[0] || (existing >= 0 && existing + 1 !== this.assistantModelIndex)) {
        promptAction.showToast({ message: t('dialogs.toast.invalidModelConfig') });
        return -1;
      }
      const previous = profiles[index];
      const oldId = previous?.credentialId ?? '';
      const keep = !forget && previous?.endpoint === parsed.href &&
        (previous?.protocol ?? AssistantProtocol.Gateway) === protocol;
      if (oldId && !keep && !key.trim() && !await this.confirmAssistantChange(
        t('modules.ai.archive.apiKeyLabel'), name + ' · ' + t('controls.panel.remove') + ' · ' +
        t('modules.ai.archive.apiKeyLabel'), t('controls.panel.remove'))) return -1;
      if (key.trim()) created = await storeAssistantKey(parsed.href, protocol, key.trim());
      const credentialId = created || (keep ? oldId : '');
      profiles[index] = { name, endpoint: parsed.href, model, protocol, credentialId };
      if (!await this.saveAssistantProfiles(profiles, index + 1)) return -1;
      created = '';
      if (oldId && oldId !== credentialId) await this.discardAssistantKey(oldId);
      promptAction.showToast({ message: t('modules.ai.connectionSettings.savedNextMessage') });
      return index + 1;
    } catch {
      promptAction.showToast({ message: t('dialogs.toast.modelSaveFailed') });
      return -1;
    } finally {
      if (created) await this.discardAssistantKey(created);
      this.assistantProfileBusy = false;
    }
  }

  private async discardAssistantKey(id: string): Promise<void> {
    try {
      await removeAssistantKey(id);
    } catch {
      promptAction.showToast({ message: t('modules.ai.connectionSettings.credentialsUnreadable') });
    }
  }

  private async removeAssistantModel(index: number): Promise<boolean> {
    if (this.assistantProfileBusy || index <= 0 || index > this.assistantProfiles.length) return false;
    this.assistantProfileBusy = true;
    try {
      const profiles = this.assistantProfiles.slice();
      const removed = profiles.splice(index - 1, 1)[0];
      if (!await this.confirmAssistantChange(t('modules.ai.connectionSettings.deleteAiConnection'),
        removed.name + '\n' + t('modules.ai.connectionSettings.deleteConfirm'), t('dialogs.common.delete'))) return false;
      if (!await this.saveAssistantProfiles(profiles, 0)) return false;
      if (removed.credentialId) await this.discardAssistantKey(removed.credentialId);
      return true;
    } finally {
      this.assistantProfileBusy = false;
    }
  }

  private async readAssistantOffice(path: string, kind: string): Promise<string> {
    if (this.coursewareBusy || this.scanOpen) throw new Error(t('dialogs.toast.attachmentReadFailed'));
    this.coursewareBusy = true;
    const mounted = this.officeRendererMounted;
    try {
      this.officeRendererMounted = true;
      return await this.officeSource.attachmentText(path, kind);
    } finally {
      this.officeRendererMounted = mounted;
      this.coursewareBusy = false;
    }
  }

  private async attachAssistantFile(): Promise<void> {
    if (this.assistantAttachBusy || this.coursewareBusy) return;
    if (this.assistantAttachments.length >= 6) {
      promptAction.showToast({ message: t('controls.assistantLibrary.attachments') + ' 6 / 6' });
      return;
    }
    const run = this.assistantRun;
    this.assistantAttachBusy = true;
    try {
      const context = getContext(this) as common.UIAbilityContext;
      const paths = await new picker.DocumentViewPicker(context).select({
        maxSelectNumber: 1, fileSuffixFilters: [t('controls.assistantLibrary.attachments') + '|' + ASSISTANT_SUFFIXES]
      });
      if (paths.length === 0 || run !== this.assistantRun) return;
      const attachment = await readAssistantFile(paths[0], context.cacheDir,
        (path: string, kind: string): Promise<string> => this.readAssistantOffice(path, kind));
      if (run === this.assistantRun) this.appendAssistantAttachment(attachment);
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.attachmentReadFailed') });
    } finally {
      this.assistantAttachBusy = false;
    }
  }

  private appendAssistantAttachment(attachment: AssistantAttachment): void {
    if (this.assistantAttachments.length >= 6) {
      this.assistantNotice(t('controls.assistantLibrary.attachments') + ' 6 / 6');
      return;
    }
    const files = this.assistantAttachments.concat([attachment]);
    let length = 0;
    for (const file of files) length += file.Text.length + (file.ImageBase64?.length ?? 0);
    if (length > 6 * 1024 * 1024) {
      this.assistantNotice(t('modules.ai.agent.materialOverBudget'));
      return;
    }
    this.assistantAttachments = files;
    this.syncAssistantAttachments();
  }

  private removeAssistantAttachment(index: number): void {
    if (index === -1) {
      this.assistantThumb = '';
      this.assistantPreviewPending = false;
      this.assistantPendingQuestion = '';
      this.assistantMode = AssistantMode.Chat;
      return;
    }
    if (index < 0 || index >= this.assistantAttachments.length) return;
    this.assistantAttachments.splice(index, 1);
    this.syncAssistantAttachments();
    if (!this.assistantThumb && !this.assistantAttachmentImages.some((item: string): boolean => item.length > 0)) {
      this.assistantMode = AssistantMode.Chat;
    }
  }

  private syncAssistantAttachments(): void {
    this.assistantAttachmentNames = this.assistantAttachments.map((file: AssistantAttachment) => file.Name);
    this.assistantAttachmentImages = this.assistantAttachments.map((file: AssistantAttachment) => file.ImageBase64 ?? '');
  }

  private inspectAssistantPicture(index: number): void {
    const picture = index === -1 ? this.assistantThumb : this.assistantAttachmentImages[index];
    if (!picture) return;
    this.assistantPictureIndex = index;
    this.assistantPicture = picture;
  }

  private dismissAssistantPicture(remove: boolean): void {
    const index = this.assistantPictureIndex;
    if (remove && this.assistantPicture && this.assistantPicture ===
      (index === -1 ? this.assistantThumb : this.assistantAttachmentImages[index])) {
      this.removeAssistantAttachment(index);
    }
    this.assistantPictureIndex = -2;
    this.assistantPicture = '';
  }

  private archiveAssistantSession(): void {
    const session = this.assistantSession;
    if (!session.SessionId || (session.State !== AssistantState.Done && session.State !== AssistantState.Error) ||
      (!session.Text && !session.Formula && session.Messages.length === 0)) return;
    // Keep image bytes out of the synchronous JSON history. They are only used by the current chat.
    const latest: AssistantArchive = { time: Date.now(), session, attachments:
      this.assistantAttachments.filter((file: AssistantAttachment) => !file.ImageBase64) };
    const entries = this.assistantArchives.filter((item: AssistantArchive) => item.session.SessionId !== session.SessionId);
    this.saveAssistantArchives([latest, ...entries].slice(0, 12));
  }

  private saveAssistantArchives(entries: AssistantArchive[]): void {
    if (!this.storage?.writeTextAtomic('assistant-archive.json', JSON.stringify(entries))) {
      promptAction.showToast({ message: t('dialogs.toast.archiveSaveFailed') });
      return;
    }
    this.assistantArchives = entries;
    this.syncAssistantArchiveNames();
  }

  private syncAssistantArchiveNames(): void {
    this.assistantArchiveNames = this.assistantArchives.map((entry: AssistantArchive) => {
      const label = entry.session.Messages[0]?.Text || entry.session.Formula || entry.session.Text || t('app.assistant.sessionFallback');
      return label.replace(/\s+/g, ' ').slice(0, 46) + ' · ' + new Date(entry.time).toLocaleDateString();
    });
  }

  private deleteAssistantArchive(index: number): void {
    if (index < 0 || index >= this.assistantArchives.length) return;
    const entries = this.assistantArchives.slice();
    entries.splice(index, 1);
    this.saveAssistantArchives(entries);
  }

  private newAssistantChat(): void {
    this.closeAssistant();
    this.showAssistantChat(createSession(AssistantMode.Chat, util.generateRandomUUID()));
  }

  private restoreAssistantArchive(index: number): void {
    const archive = this.assistantArchives[index];
    if (archive === undefined) return;
    this.closeAssistant();
    this.assistantAttachments = (archive.attachments ?? []).slice();
    this.syncAssistantAttachments();
    this.showAssistantChat(archive.session);
  }

  // Opening an empty conversation must not capture the screen or start a request.
  private showAssistantChat(session: AssistantSession): void {
    const config = this.assistantConfig();
    this.assistantClient = new AiClient(config);
    this.assistantDemoMode = config.Endpoint.length === 0;
    this.assistantSession = session;
    this.assistantMode = session.Mode;
    this.assistantLastMode = session.Messages.length ? AssistantMode.Chat : session.Mode;
    this.assistantState = session.State;
    this.assistantFormula = session.Formula;
    this.assistantError = session.Error;
    this.assistantCanPaste = assistantAnswerText(session).length > 0 || session.Formula.length > 0;
    const anchor: SelectionRect = { Left: this.windowWidth / 2, Top: this.windowHeight / 2,
      Right: this.windowWidth / 2 + 1, Bottom: this.windowHeight / 2 + 1 };
    this.assistantAnchorView = anchor;
    this.assistantAnchorWorld = this.viewRectToWorld(anchor);
    this.layoutAssistantCard(anchor);
    this.rebuildAssistantContent();
    this.assistantLibraryOpen = false;
    this.assistantOpen = true;
  }

  private assistantNotice(message: string): void {
    try { this.getUIContext().getPromptAction().showToast({ message: message, duration: 2000 }); } catch {}
  }

  // A null plan is reserved for the explicit "explain this courseware page"
  // action. Selection failures never fall back to a rectangle or the full page.
  private async prepareAssistantCapture(area: SelectionRect, plan: BoardCapturePlan | null,
    attachment: boolean): Promise<void> {
    if (this.assistantAttachBusy || this.assistantProfileBusy || this.boardFileBusy ||
      this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Streaming) return;
    if (plan === null && (attachment || this.mode !== 'courseware')) return;
    const run = this.assistantRun;
    this.assistantAttachBusy = true;
    try {
      const jpeg = plan === null ?
        await captureRegionBase64('coursewareInk', area.Left, area.Top, area.Right, area.Bottom) :
        await captureSelection(plan, this.boardOpen ? this.board.Current.Media : [],
          this.boardOpen ? this.boardBackgroundColor() : (this.mode === 'courseware' || !this.dark ? '#FFFFFF' : '#1B1B1B'),
          this.inkSmoothEnabled);
      if (run !== this.assistantRun) return;
      if (!jpeg) throw new Error('capture');
      if (attachment) {
        const file: AssistantAttachment = { Name: t('controls.assistant.status.capturing') + '.jpg',
          Text: '', ImageBase64: jpeg };
        this.appendAssistantAttachment(file);
      } else {
        this.closeAssistant();
        const mode = plan === null ? AssistantMode.Chat : AssistantMode.Auto;
        this.showAssistantChat(createSession(mode, util.generateRandomUUID()));
        this.assistantAnchorView = area;
        this.assistantAnchorWorld = this.viewRectToWorld(area);
        this.layoutAssistantCard(area);
        this.assistantThumb = jpeg;
        this.assistantPendingQuestion = plan === null ? t('app.assistant.coursewarePrompt') : '';
        this.assistantPreviewPending = true;
      }
    } catch {
      if (run === this.assistantRun) this.assistantNotice(t('modules.ai.visualContext.screenshotFailed'));
    } finally {
      this.assistantAttachBusy = false;
    }
  }

  private confirmAssistantPreview(question: string): void {
    if (!this.assistantOpen || !this.assistantPreviewPending || !this.assistantThumb || this.assistantAttachBusy) return;
    const mode = this.assistantMode;
    const prompt = question.trim() || this.assistantPendingQuestion;
    this.assistantPreviewPending = false;
    this.assistantPendingQuestion = '';
    this.assistantLastMode = mode;
    this.assistantState = AssistantState.Recognizing;
    this.assistantStatus = this.statusTextFor(mode);
    this.assistantSession = beginRecognize(beginCapture(createSession(mode, this.assistantSession.SessionId), Date.now()));
    if (prompt.length) this.assistantSession = beginFollowUp(this.assistantSession, prompt, Date.now());
    this.rebuildAssistantContent();
    this.startAssistantTimer();
    this.launchAssistantRequest(mode);
  }

  private launchAssistantRequest(mode: number): void {
    if (this.assistantClient === null || this.assistantAnchorView === null || this.assistantPreviewPending ||
      this.assistantAttachBusy || !this.assistantOpen) {
      return;
    }
    const tools: AssistantToolDefinition[] = this.assistantClient.Config().Protocol === AssistantProtocol.Gateway &&
      is2in1() && this.mcpAssistantEnabled ?
      this.mcpTools.filter((item: McpTool) => item.kind === 'tools').slice(0, 80)
        .map((item: McpTool): AssistantToolDefinition => ({
          name: item.name, description: item.description, inputSchema: item.inputSchema
        })) : [];
    const run = this.assistantRun;
    const request: AssistantRequest = {
      ImageBase64: this.assistantThumb,
      // Send the reviewed JPEG only. Raw strokes may contain off-screen points,
      // timestamps or later edits not present in the approved snapshot.
      InkStrokes: [],
      Viewport: { Scale: this.viewScale(), Rect: this.assistantAnchorView },
      Mode: mode,
      InitialMode: this.assistantSession.Mode,
      SessionId: this.assistantSession.SessionId,
      Messages: this.assistantSession.Messages,
      Attachments: this.assistantAttachments.length > 0 ? this.assistantAttachments.slice() : undefined,
      Tools: tools.length > 0 ? tools : undefined,
      ToolResults: this.assistantToolResults.length > 0 ? this.assistantToolResults.slice() : undefined
    };
    this.assistantState = AssistantState.Recognizing;
    this.assistantStatus = this.statusTextFor(mode);
    this.assistantStream = this.assistantClient.start(
      request,
      (event: AssistantEvent) => {
        if (run === this.assistantRun) this.applyAssistantEvent(event);
      },
      (message: string) => {
        if (run === this.assistantRun) this.handleAssistantError(message);
      },
      () => {
        if (run === this.assistantRun && this.assistantState !== AssistantState.Error) {
          if (this.assistantToolCalls.length > 0) void this.completeAssistantTools(run, mode);
          else this.handleAssistantDone();
        }
      }
    );
  }


  private applyAssistantEvent(event: AssistantEvent): void {
    if (event.Type === AssistantEventType.Error) {
      this.handleAssistantError(event.Text);
      return;
    }
    if (event.Type === AssistantEventType.Done) return;
    if (event.Type === AssistantEventType.ToolCall && event.ToolCall !== undefined) {
      this.clearAssistantTimer();
      if (this.assistantToolCalls.length + this.assistantToolResults.length >= 8) {
        this.abortAssistantStream();
        this.handleAssistantError(t('app.assistant.toolCallLimit'));
      } else {
        this.assistantToolCalls.push(event.ToolCall);
      }
      return;
    }
    this.assistantSession = applyEvent(this.assistantSession, event, Date.now());
    if (event.Type === AssistantEventType.Token) {
      this.clearAssistantTimer();
      this.assistantState = AssistantState.Streaming;
      this.assistantStatus = t('app.assistant.generating');
      this.rebuildAssistantContent();
    } else if (event.Type === AssistantEventType.Formula) {
      this.clearAssistantTimer();
      this.assistantFormula = event.Latex;
      this.assistantState = AssistantState.Streaming;
      this.rebuildAssistantContent();
    } else if (event.Type === AssistantEventType.Step || event.Type === AssistantEventType.ShapeAnnotation) {
      this.clearAssistantTimer();
      this.assistantState = AssistantState.Streaming;
      this.rebuildAssistantContent();
    }
  }

  private async completeAssistantTools(run: number, mode: number): Promise<void> {
    this.assistantStream = null;
    const calls = this.assistantToolCalls.splice(0);
    this.assistantState = AssistantState.Streaming;
    this.assistantStatus = t('app.assistant.callingTools');
    for (const call of calls) {
      if (run !== this.assistantRun) return;
      const previous = this.assistantToolResults.find((result: AssistantToolResult) => result.id === call.id);
      if (previous !== undefined) {
        this.handleAssistantError(t('app.assistant.duplicateToolCall'));
        return;
      }
      let result = '';
      let failed = false;
      try {
        const client = this.mcpClient;
        const tool = this.mcpTools.find((item: McpTool) => item.kind === 'tools' && item.name === call.name);
        if (!is2in1() || !this.mcpAssistantEnabled || client === null || tool === undefined) {
          throw new Error(t('app.assistant.toolUnavailable'));
        }
        const json = JSON.stringify(call.arguments);
        if (json.length > 128 * 1024) throw new Error(t('app.assistant.toolArgumentsTooLarge'));
        result = await client.invoke(tool, json);
        failed = (JSON.parse(result) as Record<string, Object>)['isError'] === true;
      } catch (error) {
        result = (error as Error).message;
        failed = true;
      }
      if (run !== this.assistantRun) return;
      this.assistantToolResults.push({ id: call.id, name: call.name, result: result.slice(0, 24000), error: failed });
    }
    if (run === this.assistantRun) this.launchAssistantRequest(mode);
  }

  private rebuildAssistantContent(): void {
    let text = assistantTranscript(this.assistantSession);
    if (this.assistantSession.Annotations.length > 0) {
      text += '\n\n> ' + t('app.assistant.shapeAnnotationNote');
    }
    this.assistantText = text;
    if (this.assistantState === AssistantState.Done && this.assistantCanPaste) {
      const answer = assistantAnswerText(this.assistantSession);
      const direct = assistantFormulaSource(this.assistantFormula, answer, this.assistantMode === AssistantMode.Formula);
      this.assistantFormulaChoices = assistantFormulaCandidates(answer).filter((item: string): boolean => item !== direct);
    } else if (this.assistantFormulaChoices.length) {
      this.assistantFormulaChoices = [];
    }
  }

  private statusTextFor(mode: number): string {
    if (mode === AssistantMode.Shape) {
      return t('app.assistant.understandingShape');
    }
    if (mode === AssistantMode.Solve) {
      return t('app.assistant.recognizingFormula');
    }
    return t('app.assistant.recognizingInk');
  }

  private handleAssistantDone(): void {
    this.clearAssistantTimer();
    this.assistantSession = finish(this.assistantSession);
    this.assistantState = AssistantState.Done;
    const answer = assistantAnswerText(this.assistantSession);
    if (answer.trim()) {
      this.latestAssistantAnswer = answer;
      this.assistantAnswerReady = true;
    }
    this.assistantCanPaste = assistantAnswerText(this.assistantSession).length > 0 || this.assistantFormula.length > 0;
    this.rebuildAssistantContent();
    this.assistantStream = null;
    this.archiveAssistantSession();
  }

  private handleAssistantError(message: string): void {
    this.clearAssistantTimer();
    this.assistantSession = fail(this.assistantSession, message);
    this.assistantState = AssistantState.Error;
    this.assistantError = message;
    this.assistantStream = null;
  }

  private startAssistantTimer(): void {
    this.clearAssistantTimer();
    const timeout = this.assistantClient === null ? 15000 : this.assistantClient.Config().TimeoutMs;
    this.assistantTimeoutTimer = setTimeout(() => {
      if (this.assistantOpen &&
        (this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Capturing)) {
        this.abortAssistantStream();
        this.handleAssistantError(t('app.assistant.firstTokenTimeout', timeout));
      }
    }, timeout);
  }

  private clearAssistantTimer(): void {
    if (this.assistantTimeoutTimer >= 0) {
      clearTimeout(this.assistantTimeoutTimer);
      this.assistantTimeoutTimer = -1;
    }
  }

  private abortAssistantStream(): void {
    this.assistantRun++;
    this.assistantToolCalls = [];
    this.assistantToolResults = [];
    if (this.assistantStream !== null) {
      this.assistantStream.Abort();
      this.assistantStream = null;
    }
  }

  private stopAssistant(): void {
    this.abortAssistantStream();
    this.clearAssistantTimer();
    if (this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Streaming) {
      this.assistantSession = finish(this.assistantSession);
      this.assistantState = AssistantState.Done;
      this.assistantCanPaste = assistantAnswerText(this.assistantSession).length > 0 || this.assistantFormula.length > 0;
      this.rebuildAssistantContent();
    }
  }

  private closeAssistant(): void {
    this.dismissAssistantPicture(false);
    const hadSession = this.assistantOpen;
    this.abortAssistantStream();
    this.archiveAssistantSession();
    if (hadSession) {
      this.assistantAttachments = [];
      this.syncAssistantAttachments();
    }
    this.clearAssistantTimer();
    this.assistantOpen = false;
    this.assistantClient = null;
    this.assistantState = AssistantState.Idle;
    this.assistantText = '';
    this.assistantFormula = '';
    this.assistantStatus = '';
    this.assistantError = '';
    this.assistantThumb = '';
    this.assistantCanPaste = false;
    this.assistantAnchorView = null;
    this.assistantAnchorWorld = null;
    this.assistantPreviewPending = false;
    this.assistantPendingQuestion = '';
    this.assistantCardDragX = 0;
    this.assistantCardDragY = 0;
    this.assistantSession = createSession(AssistantMode.Auto, '');
  }

  private retryAssistant(): void {
    if (!this.assistantOpen || this.assistantState !== AssistantState.Error || this.assistantAnchorView === null) return;
    this.abortAssistantStream();
    this.assistantSession = retryAssistantTurn(this.assistantSession, Date.now());
    this.assistantState = AssistantState.Recognizing;
    this.assistantError = '';
    this.assistantFormula = '';
    this.assistantCanPaste = false;
    this.rebuildAssistantContent();
    this.startAssistantTimer();
    this.launchAssistantRequest(this.assistantLastMode);
  }

  private rephraseAssistant(): string {
    if (this.assistantAnchorView === null) return '';
    const messages = this.assistantSession.Messages;
    const last = messages[messages.length - 1];
    this.abortAssistantStream();
    this.assistantSession = reviseAssistantTurn(this.assistantSession);
    this.assistantMode = AssistantMode.Chat;
    this.assistantState = AssistantState.Idle;
    this.assistantCanPaste = false;
    this.assistantError = '';
    this.assistantFormula = '';
    this.rebuildAssistantContent();
    return last?.Role === AssistantRole.User ? last.Text : '';
  }

  private switchAssistantMode(mode: number): void {
    if (this.assistantAnchorView === null || this.assistantAttachBusy || this.assistantProfileBusy ||
      this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Streaming) return;
    if (!this.assistantThumb) {
      if (this.assistantAttachmentImages.some((item: string): boolean => item.length > 0)) this.assistantMode = mode;
      return;
    }
    if (!this.assistantPreviewPending) {
      this.archiveAssistantSession();
      this.abortAssistantStream();
      this.clearAssistantTimer();
      this.assistantSession = createSession(mode, util.generateRandomUUID());
      this.assistantState = AssistantState.Idle;
      this.assistantCanPaste = false;
      this.assistantError = '';
      this.assistantFormula = '';
      this.rebuildAssistantContent();
    }
    this.assistantMode = mode;
    this.assistantPreviewPending = true;
  }

  private followUpAssistant(question: string): void {
    if (this.assistantAnchorView === null || this.assistantAttachBusy || this.assistantProfileBusy ||
      this.assistantState === AssistantState.Recognizing || this.assistantState === AssistantState.Streaming) return;
    if (this.assistantPreviewPending) {
      this.confirmAssistantPreview(question);
      return;
    }
    const pictures = this.assistantAttachmentImages.some((item: string): boolean => item.length > 0);
    if (!question.trim() && !pictures) return;
    const mode = pictures ? this.assistantMode : AssistantMode.Chat;
    const prompt = question.trim() || buildPrompt(mode === AssistantMode.Chat ? AssistantMode.Auto : mode);
    this.abortAssistantStream();
    this.clearAssistantTimer();
    this.assistantSession = beginFollowUp(this.assistantSession, prompt, Date.now());
    this.assistantLastMode = mode;
    this.assistantCanPaste = false;
    this.assistantState = AssistantState.Recognizing;
    this.assistantError = '';
    this.assistantFormula = '';
    this.assistantStatus = t('app.assistant.understandingFollowUp');
    this.rebuildAssistantContent();
    this.startAssistantTimer();
    this.launchAssistantRequest(mode);
  }

  // ---- AI 魔法套索：浮窗定位与拖拽 ---------------------------------------

  private layoutAssistantCard(viewRect: SelectionRect): void {
    const size = assistantCardSize(this.windowWidth, this.windowHeight);
    this.assistantCardW = size.Width;
    this.assistantCardMaxH = size.Height;
    const placement = placeCard(
      viewRect, size,
      { Width: this.windowWidth, Height: this.windowHeight }
    );
    this.assistantCardX = placement.X;
    this.assistantCardY = placement.Y;
  }

  private updateAssistantCardPosition(): void {
    if (!this.assistantOpen || this.assistantAnchorWorld === null || this.windowWidth <= 0) {
      return;
    }
    const viewRect = this.worldRectToView(this.assistantAnchorWorld);
    const size = assistantCardSize(this.windowWidth, this.windowHeight);
    this.assistantCardMaxH = size.Height;
    this.assistantCardW = size.Width;
    const placement = placeCard(
      viewRect, size,
      { Width: this.windowWidth, Height: this.windowHeight }
    );
    const clamped = clampPlacement(
      placement.X + this.assistantCardDragX,
      placement.Y + this.assistantCardDragY,
      size,
      { Width: this.windowWidth, Height: this.windowHeight }
    );
    if (Math.abs(this.assistantCardX - clamped[0]) > 0.5) {
      this.assistantCardX = clamped[0];
    }
    if (Math.abs(this.assistantCardY - clamped[1]) > 0.5) {
      this.assistantCardY = clamped[1];
    }
  }

  private pointInAssistantCard(x: number, y: number): boolean {
    const height = this.assistantCardMaxH;
    return x >= this.assistantCardX && x <= this.assistantCardX + this.assistantCardW &&
      y >= this.assistantCardY && y <= this.assistantCardY + height;
  }

  private dragAssistantCard(dx: number, dy: number): void {
    this.assistantCardDragX += dx;
    this.assistantCardDragY += dy;
    this.updateAssistantCardPosition();
  }

  // ---- AI 魔法套索：贴回与复制 -------------------------------------------

  private async pasteAssistant(chosen: string = ''): Promise<void> {
    const anchor = this.assistantAnchorView;
    const answer = assistantAnswerText(this.assistantSession);
    const source = formulaPreview(answer.trim(), 20000);
    const latex = chosen || assistantFormulaSource(this.assistantFormula, answer, this.assistantMode === AssistantMode.Formula);
    if (anchor === null || (!source && !latex) || this.boardFileBusy) return;
    if (latex.length > FORMULA_MAX_EDITABLE) {
      this.assistantNotice(t('modules.ai.archive.responseTooLong'));
      return;
    }
    if (!await this.prepareBoardInsertion()) return;
    const location = transformPointByMatrix(invertMatrix(this.controller.ViewTransform), anchor.Left, anchor.Bottom + 12);
    if (!this.addNativeBoardObject(source, latex, location.X, location.Y)) return;
    this.assistantPasteFlash = true;
    setTimeout(() => { this.assistantPasteFlash = false; }, 900);
    this.assistantNotice(latex ? t('app.assistant.insertedFormula') : t('app.assistant.insertedText'));
  }

  private addNativeBoardObject(source: string, latex: string, x: number, y: number): boolean {
    if (latex.length > 0) {
      const point = transformPointByMatrix(this.controller.ViewTransform, x, y);
      return this.placeBoardFormula(latex, 'ai', point.X, point.Y);
    }
    const page = this.board.Current;
    const before = page.TextObjects;
    const native: AssistantBoardObject = {
      Id: util.generateRandomUUID(), FontSize: 22, Left: x, Top: y,
      Width: Math.min(440, Math.max(180, this.windowWidth * 0.65)) / this.viewScale(),
      Height: Math.min(520, Math.max(90, source.split('\n').length * 27 + 55)),
      Source: 'ai', CreatedAt: Date.now()
    };
    native.Type = 'text';
    native.Content = source;
    const after = [...(before ?? []), native];
    const update = (objects: Object[] | undefined): void => {
      page.TextObjects = objects;
      if (this.board.Current === page) this.refreshNativeBoardObjects();
    };
    update(after);
    page.History.push({ name: t('app.assistant.undoInsert'), redo: () => update(after), undo: () => update(before) });
    this.syncHistoryButtons();
    return true;
  }

  private async exportAssistantSlides(): Promise<void> {
    if (this.coursewareBusy) return;
    const source = (assistantAnswerText(this.assistantSession).trim() || this.assistantFormula.trim()).slice(0, 24000);
    if (!source) return;
    this.coursewareBusy = true;
    const mounted = this.officeRendererMounted;
    try {
      this.officeRendererMounted = true;
      const deck = await this.officeSource.createSlides(source);
      const paths = await new picker.DocumentViewPicker().save({ newFileNames: ['InkCanvas-课堂讲义.pptx'] });
      if (paths.length === 0) return;
      await writeDocumentBytes(paths[0], deck);
      promptAction.showToast({ message: t('dialogs.toast.slidesSaved') });
    } catch (error) {
      promptAction.showToast({ message: t('app.assistant.exportSlidesFailed', (error as Error).message) });
    } finally {
      this.officeRendererMounted = mounted;
      this.coursewareBusy = false;
    }
  }

  private copyAssistant(): void {
    const text = this.assistantFormula.length > 0 ? this.assistantFormula : assistantAnswerText(this.assistantSession);
    if (text.length === 0) {
      return;
    }
    try {
      const data = pasteboard.createData(pasteboard.MIMETYPE_TEXT_PLAIN, text);
      pasteboard.getSystemPasteboard().setData(data).then(() => {
        promptAction.showToast({ message: t('dialogs.toast.copied'), duration: 1200 });
      }).catch(() => {
        promptAction.showToast({ message: t('dialogs.toast.copyFailed'), duration: 1200 });
      });
    } catch (e) {
      promptAction.showToast({ message: t('dialogs.toast.copyFailed'), duration: 1200 });
    }
  }

  // ---- AI 教学助手：端侧确定性引擎 + 演示交互（真实服务接入时只替换 core 实现） ----
  // ---- 画板命令 ----
  private cycleBoardBackground(): void {
    this.setBoardPaper(((this.boardBackground + 1) % 8) as BoardBackground);
  }

  private confirmPageRemoval(clearOnly: boolean = false): void {
    if (!this.boardOpen || (clearOnly ? !this.board.Current.HasContent : this.board.PageCount <= 1)) return;
    const target = this.board.Current;
    const revision = target.Document.Version;
    const title = clearOnly ? t('board.sideBoard.clearCurrentPage') : t('board.page.deleteTitle');
    const message = t('app.board.pageLabel', this.boardIndex + 1) + (clearOnly ? '' : ' · ' + t('board.page.deleteMessage'));
    this.askDecision(title, message, clearOnly ? t('board.toolbar.clear') : t('dialogs.common.delete'), () => {
      if (!this.boardOpen || this.board.Current !== target || target.Document.Version !== revision) return;
      if (clearOnly) this.clearBoardPage();
      else if (this.board.removePage(this.boardIndex)) this.syncBoard();
    });
  }

  private leaveMobileSheet(): void {
    const parents = this.mobileParents.slice();
    this.mobileSheet = parents.pop() ?? '';
    this.mobileParents = parents;
  }

  private toolOptions(id: string): void {
    if (this.coursewareBusy || this.pdfExportBusy || this.boardFileBusy || !this.toolAvailable(id)) return;
    if (id === 'pen' || id === 'inkWash' || id === 'highlighter') {
      this.activateInkBrush(id === 'inkWash' ? InkBrush.InkWash :
        id === 'highlighter' ? InkBrush.Highlighter : this.savedPenBrush(), true);
    } else if (id === 'shapes') {
      this.paletteOpen = false;
      this.toolsOpen = false;
      this.shapeLibrary = false;
      this.shapePolygons = false;
      this.shapeOpen = true;
    } else if (id === 'select') {
      this.handleAction('select');
      if (this.controller.Tool !== InkTool.Select) return;
      this.toolsOpen = false;
      this.selectionModeOpen = !this.selectionModeOpen;
    } else if (id.startsWith('eraser')) {
      this.handleMobileCommand('eraserOptions');
    }
  }

  private tapSelectionTool(): void {
    if (this.controller.Tool === InkTool.Select) this.toolOptions('select');
    else this.handleAction('select');
  }

  private selectionPanelAnchored(): boolean {
    return this.boardOpen && !this.mobileWorkspace() && !this.writingLayout() && this.selectionDockX >= 0;
  }

  private selectionPanelLeft(): number {
    const panelWidth = Math.min(420, Math.max(1, this.windowWidth - 20));
    return Math.max(10, Math.min(this.selectionDockX, this.windowWidth - panelWidth - 10));
  }

  private chooseSelectionMode(id: string): void {
    this.selectionModeOpen = false;
    if (id === 'all') this.controller.SelectAll();
    else if (id === 'invert') this.controller.InvertSelection();
    else if (id === 'multiSelect') this.controller.SetMultiSelect(!this.controller.MultiSelect);
    else {
      this.controller.CancelRegionSelection();
      this.lassoSelection = id === 'lasso';
      this.controller.UseLassoSelection = this.lassoSelection;
      this.settings.canvas.selectionMode = this.lassoSelection ? 1 : 0;
      this.touchSettings();
    }
  }

  private darkShapePaper(): boolean {
    return this.boardOpen ? this.boardBackground === BoardBackground.Black || this.boardBackground === BoardBackground.Green :
      this.mode === 'annotate' && this.dark && !this.transparentAnnotate;
  }

  private shapeColor(): number {
    return (this.settings.canvas.penColor ?? (this.darkShapePaper() ? 0xFFFFFFFF : 0xFF000000)) >>> 0;
  }

  private pickStyledShape(kind: number, hold: boolean, count: number, color: number, width: number): void {
    if (!this.toolAvailable('shapes')) return;
    if (kind === ShapeKind.Polygon && this.polygonCount !== polygonSides(count)) {
      this.polygonCount = polygonSides(count);
      this.controller.PolygonVertexCount = this.polygonCount;
      this.persistUiPrefs();
    }
    this.chooseShape(kind, hold);
    if (color !== this.shapeColor()) this.chooseBoardColor(color);
    if (width !== this.widthMenu) this.setWritingSize(width);
  }

  private chooseShape(kind: number, sticky: boolean): void {
    if (!this.toolAvailable('shapes')) return;
    this.selectedShape = kind;
    this.shapeLibrary = false;
    this.shapePolygons = false;
    this.controller.SelectShape(kind as ShapeKind, sticky);
    this.shapeSticky = sticky;
    this.shapeOpen = false;
    this.selectedId = 'shapes';
    if (this.settings.canvas.shapeKind !== kind) {
      this.settings.canvas.shapeKind = kind;
      this.touchSettings();
    }
  }

  private handleMobileCommand(id: string): void {
    if (id === 'navigateBack') { this.onBackPress(); return; }
    if (!this.toolAvailable(id)) return;
    if (id === 'layerClear' || id === 'layerDelete') {
      this.confirmLayerRemoval(id === 'layerDelete');
      return;
    }
    if (this.boardOpen && this.mobileSheet === 'paper') {
      if (id.startsWith('spacing:')) {
        const value = Number(id.slice(8));
        if (Number.isFinite(value) && this.hasBoardGrid()) {
          this.board.Current.GridSpacing = Math.max(12, Math.min(160, Math.round(value)));
          this.drawBoardGrid();
        }
        return;
      }
      if (id === 'boardZoomIn' || id === 'boardZoomOut' || id === 'boardReset') {
        if (id === 'boardReset') this.resetBoardView();
        else this.zoomBoard(id === 'boardZoomIn' ? 1.25 : 0.8);
        return;
      }
    }
    if (id === 'back') {
      this.leaveMobileSheet();
      return;
    }
    if (id === 'visualizer') {
      this.handleAction(id);
      return;
    }
    const previous = this.mobileSheet;
    const parents = this.mobileParents;
    this.mobileParents = [];
    this.mobileSheet = '';
    this.toolsOpen = false;
    if (id === 'dismiss') return;
    if (id === 'shapes' && previous === 'more') {
      this.toolOptions(id);
      return;
    }
    if (id !== 'pen' && id !== 'inkWash' && id !== 'highlighter') this.paletteOpen = false;
    if (id !== 'shapes') this.shapeOpen = false;
    if (id === 'select') {
      this.tapSelectionTool();
    } else if (id === 'pen' || id === 'inkWash' || id === 'highlighter') {
      this.handleAction(id);
    } else if (id === 'eraser' || id === 'eraserOptions') {
      const active = this.controller.Tool === InkTool.Eraser;
      if (!active) this.handleAction('eraser');
      if (id === 'eraserOptions' || active) {
        if (previous && previous !== 'eraser') this.mobileParents = [...parents, previous];
        this.mobileSheet = 'eraser';
      }
    } else if (id === 'more' || id === 'layers' || id === 'files' || (this.boardOpen && id === 'paper') ||
      (id === 'presentation' && this.presentationFullscreen)) {
      if (id === 'layers' && this.boardOpen) this.layerHasInk = this.board.Current.HasActiveInk;
      this.mobileSheet = id;
    } else if (this.boardOpen && id.startsWith('paper:')) {
      const kind = boardPaper(id.slice(6), this.boardBackground);
      if (backgroundName(kind) === id.slice(6)) this.setBoardPaper(kind);
    } else if (id === 'pages') {
      if (this.boardOpen) {
        this.rememberBoardPage();
        this.mobileSheet = 'pages';
      }
      else if (this.coursewareKind === 'pdf') this.openPageOrganizer();
      else if (this.isPresentation() || this.isWord()) void this.openOfficeSlides();
      else this.mobileSheet = 'documentPages';
    } else if (id.startsWith('jump:')) {
      const index = Number(id.slice(5));
      if (this.boardOpen && index >= 0 && index < this.board.PageCount) this.boardNavigate(index - this.boardIndex);
      else if (this.mode === 'courseware') void this.showCoursewarePage(index);
    } else if (id.startsWith('layer:') && this.boardOpen) {
      const index = Number(id.slice(6));
      if (Number.isInteger(index) && index >= 0 && index < this.inkLayerCount) this.switchBoardLayer(index);
    } else if (id === 'layerPrev' || id === 'layerNext' || id === 'layerAdd') {
      this.mobileSheet = previous;
      if (id === 'layerAdd') this.addBoardLayer();
      else this.switchBoardLayer(this.activeInkLayer + (id === 'layerNext' ? 1 : -1));
    } else if (id === 'clonePage') {
      this.cloneSelectionToNewPage();
    } else if (id === 'mouse') {
      if (this.mode === 'courseware') this.enterMouseMode();
      else {
        this.controller.Tool = InkTool.Pan;
        this.selectedId = 'mouse';
      }
    } else if (id === 'pagePrev' && this.mode === 'courseware') {
      void this.showCoursewarePage(this.coursewareIndex - 1);
    } else if (id === 'pageNext' && this.mode === 'courseware') {
      void this.advancePresentation();
    } else if (id === 'text') {
      void this.openOfficeText();
    } else if (id === 'slides') {
      void this.openOfficeSlides();
    } else if (id === 'fullscreen') {
      void this.togglePresentationFullscreen();
    } else if (id === 'notes') {
      this.officeNotesOpen = true;
    } else if (id === 'media') {
      this.pptMediaListOpen = true;
    } else if (id === 'wordOriginal') {
      void this.openWordOriginal();
    } else if (id === 'editWord') {
      void this.loadWordRows(0);
    } else if (id === 'saveWord') {
      void this.saveWordCopy();
    } else if (id === 'zoomIn' || id === 'zoomOut') {
      this.zoomCourseware(id === 'zoomIn' ? 1.25 : 0.8);
    } else if (id === 'fitPage') {
      this.fitCourseware();
    } else if (id === 'search') {
      if (this.pdfSearchOpen) this.closePdfSearch();
      else this.openPdfSearch();
    } else if (id === 'reading') {
      this.setPdfReadingMode((this.pdfReadingMode + 1) % 3);
    } else if (id === 'cover' || id === 'gutter') {
      if (id === 'cover') this.pdfSingleCover = !this.pdfSingleCover;
      else this.pdfWideGutter = !this.pdfWideGutter;
      this.setPdfReadingMode(2);
    } else if (id === 'explain') {
      this.explainCoursewarePage();
    } else if (this.boardOpen) {
      this.handleBoardCommand(id);
    } else {
      this.handleAction(id);
    }
    if (this.mobileSheet && previous) {
      this.mobileParents = this.mobileSheet === previous ? parents : parents.concat([previous]);
    }
  }

  private handleBoardCommand(id: string): void {
    if (id === 'boardTools') {
      this.handleAction('tools');
      return;
    }
    this.toolsOpen = false;
    if (id !== 'pen' && id !== 'inkWash' && id !== 'highlighter') this.paletteOpen = false;
    if (id !== 'shapes') this.shapeOpen = false;
    if (id === 'select' || id === 'boardSelect') {
      this.tapSelectionTool();
      return;
    }
    if (id === 'pages' || id === 'more' || id === 'eraser' || id === 'layers' || id === 'files' || id === 'paper') {
      this.handleMobileCommand(id);
    } else if (id === 'pagePrev') {
      this.boardNavigate(-1);
    } else if (id === 'mouse') {
      this.controller.Tool = InkTool.Pan;
      this.selectedId = 'mouse';
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'boardZoomOut') {
      this.zoomBoard(0.8);
    } else if (id === 'boardZoomIn') {
      this.zoomBoard(1.25);
    } else if (id === 'fitContent') {
      this.fitBoardContent();
    } else if (id === 'pageNext') {
      this.boardNavigate(1);
    } else if (id === 'pageAdd') {
      this.rememberBoardPage();
      this.board.addPage();
      this.syncBoard();
    } else if (id === 'duplicatePage') {
      let budget = this.remainingBoardBytes();
      for (const asset of this.board.Current.Images.concat(this.board.Current.Media)) {
        budget -= Math.floor(asset.Data.length * 0.75) + Math.floor((asset.PosterData ?? '').length * 0.75);
      }
      if (budget < 0) {
        promptAction.showToast({ message: t('modules.pdf.module.importTooLarge') });
        return;
      }
      this.rememberBoardPage();
      const prefix = util.generateRandomUUID() || 'copy-' + Date.now() + '-' + this.board.PageCount;
      if (this.board.duplicateCurrentPage(prefix)) this.syncBoard();
    } else if (id === 'pageMoveUp' || id === 'pageMoveDown') {
      this.rememberBoardPage();
      if (this.board.moveCurrentPage(this.boardIndex + (id === 'pageMoveUp' ? -1 : 1))) this.syncBoard();
    } else if (id === 'pageRemove') {
      this.confirmPageRemoval();
    } else if (id === 'clearPage') {
      this.confirmPageRemoval(true);
    } else if (id === 'bgCycle') {
      this.cycleBoardBackground();
    } else if (id === 'insertImage') {
      this.insertBoardImage();
    } else if (id === 'insertPdf') {
      void this.openCourseware(false, null, this.board);
    } else if (id === 'insertVideo') {
      this.insertBoardVideo();
    } else if (id === 'save') {
      this.saveBoard();
    } else if (id === 'open') {
      this.loadBoard();
    } else if (id === 'exit') {
      if (this.boardFileBusy || this.shareBusy || this.writingInProgress()) return;
      if (this.sideBoardOpen) this.toggleSideBoard();
      else this.exitBoard();
    } else {
      this.handleAction(id);
    }
  }

  private aiInkSummary(): AiInkSummary {
    return summarizeInk(this.controller.Document.Strokes);
  }

  private openAiCapture(kind: number): void {
    this.toolsOpen = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.selectionToolbarOpen = false;
    this.aiResultOpen = false;
    this.aiCaptureKind = kind === 1 ? 1 : 0;
    this.aiScanning = false;
    this.aiCaptureOpen = true;
  }

  // 端侧 OCR：截取画布（不含遮罩/工具栏）→ 按圈选区域裁剪 → 文字识别。
  // Text 为空时通过 Available 区分“设备无 OCR 能力”和“未识别到文字”，绝不编造内容。
  private async ocrRegion(region: AiRegion): Promise<OcrOutcome> {
    let snapshot: image.PixelMap | null = null;
    try {
      if (this.smartScriptFrameTimer >= 0 || this.controller.SmartScriptMorphs.active) {
        this.stopSmartScriptPaint();
        this.paintInkScene();
      }
      snapshot = await componentSnapshot.get('inkCanvas');
      const info = await snapshot.getImageInfo();
      const ratio = this.windowWidth > 0 ? info.size.width / this.windowWidth : 1;
      const x = Math.max(0, Math.round(region.Left * ratio));
      const y = Math.max(0, Math.round(region.Top * ratio));
      const width = Math.max(1, Math.round(region.Width * ratio));
      const height = Math.max(1, Math.round(region.Height * ratio));
      if (x < info.size.width && y < info.size.height) {
        await snapshot.crop({
          x: x,
          y: y,
          size: {
            width: Math.min(width, info.size.width - x),
            height: Math.min(height, info.size.height - y)
          }
        });
      }
      if (!this.ocrTried) {
        this.ocrTried = true;
        this.ocrReady = await textRecognition.init();
      }
      if (!this.ocrReady) {
        return { Text: '', Available: false };
      }
      const recognized = await textRecognition.recognizeText({ pixelMap: snapshot });
      return { Text: recognized.value, Available: true };
    } catch (error) {
      void error;
      return { Text: '', Available: this.ocrReady };
    } finally {
      if (snapshot !== null) {
        await snapshot.release();
      }
    }
  }

  private async handleAiCapture(region: AiRegion): Promise<void> {
    const ink = this.aiInkSummary();
    const kind = this.aiCaptureKind === 1 ? 1 : 0;
    this.aiScanning = true;
    const started = Date.now();
    let outcome: OcrOutcome = { Text: '', Available: this.ocrReady };
    try {
      outcome = await this.ocrRegion(region);
    } catch (error) {
      void error;
    }
    const result = recognizeFromText({ Kind: kind, Text: outcome.Text, Available: outcome.Available, Region: region, Ink: ink });
    const remaining = Math.max(0, 1250 - (Date.now() - started));
    setTimeout(() => {
      this.aiCaptureOpen = false;
      this.aiScanning = false;
      this.aiResult = result;
      this.aiResultOpen = true;
    }, remaining);
  }

  private copyAiResult(): void {
    const result = this.aiResult;
    let text = result.Title + '\n' + result.Question;
    if (result.Formula !== '') {
      text += '\n' + t('app.assistant.formulaLine', result.Formula);
    }
    for (let i = 0; i < result.Steps.length; i++) {
      text += '\n' + (i + 1) + '. ' + result.Steps[i];
    }
    text += '\n(' + result.Engine + ')';
    this.copyText(text, t('dialogs.toast.aiResultCopied'));
  }

  private openAiNotes(): void {
    this.toolsOpen = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.aiNotesGenerating = true;
    this.aiNotesProgress = 0;
    let progress = 0;
    const timer = setInterval(() => {
      progress = Math.min(0.96, progress + 0.07);
      this.aiNotesProgress = progress;
    }, 60);
    const now = new Date();
    const minutes = now.getMinutes();
    const label = now.getHours() + ':' + (minutes < 10 ? '0' + String(minutes) : String(minutes));
    const pageIndex = this.boardOpen ? this.boardIndex : 0;
    const ink = this.aiInkSummary();
    setTimeout(() => {
      clearInterval(timer);
      this.aiNotesProgress = 1;
      this.aiNotes = buildLectureNotes(ink, pageIndex, label);
      setTimeout(() => {
        this.aiNotesGenerating = false;
        this.aiNotesOpen = true;
      }, 200);
    }, 1300);
  }

  private copyAiNotes(): void {
    this.copyText(this.aiNotes.Markdown, t('dialogs.toast.notesCopied'));
  }

  private openAiSnap(): void {
    this.toolsOpen = false;
    this.paletteOpen = false;
    this.shapeOpen = false;
    this.aiSnapOptions = shapeSnapOptions(this.aiInkSummary());
    this.aiSnapOpen = true;
  }

  private applyAiSnap(kind: number): void {
    this.aiSnapOpen = false;
    let label = t('app.snap.circle');
    if (kind === 5) {
      label = t('app.snap.rectangle');
    } else if (kind === 4) {
      label = t('app.snap.triangle');
    } else if (kind === 1) {
      label = t('app.snap.line');
    }
    promptAction.showToast({
      message: t('app.ai.snapPreview', label),
      duration: 2200
    });
  }

  private copyText(text: string, okMessage: string): void {
    try {
      const data = pasteboard.createData(pasteboard.MIMETYPE_TEXT_PLAIN, text);
      pasteboard.getSystemPasteboard().setData(data).then(() => {
        promptAction.showToast({ message: okMessage, duration: 1800 });
      }).catch((err: Error) => {
        void err;
        promptAction.showToast({ message: t('dialogs.toast.clipboardUnavailable'), duration: 1800 });
      });
    } catch (error) {
      void error;
      promptAction.showToast({ message: t('dialogs.toast.copyFailed'), duration: 1800 });
    }
  }

  private handleAction(id: string, confirmed: boolean = false): void {
    if (this.boardOpen && (id === 'insertImage' || id === 'insertPdf' || id === 'insertVideo')) {
      this.handleBoardCommand(id);
      return;
    }
    if (this.mode === 'courseware' && (this.coursewareBusy || this.coursewarePasswordOpen || this.pdfExportBusy)) return;
    if (!this.toolAvailable(id)) return;
    if (id === 'inkCast') {
      this.toolsOpen = false;
      this.inkCastPanelOpen = this.boardOpen;
      return;
    }
    if (id === 'shareCanvas') {
      this.toolsOpen = false;
      void this.shareCanvas();
      return;
    }
    if (id === 'geometryConstruction') {
      this.toolsOpen = false;
      this.openConstruction();
      return;
    }
    if (id === 'physicsLab') {
      this.toolsOpen = false;
      this.openPhysicsLab();
      return;
    }
    if (id === 'smartScriptPage') {
      this.refineHandwriting(false);
      return;
    }
    if (id === 'smartScriptSettings') {
      this.toolsOpen = false;
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.selectSettingsPage(SettingsPage.Writing);
      this.writingSection = 2;
      this.settingsOpen = true;
      return;
    }
    if (id === 'paperScan' || id === 'visualizer') {
      if (id === 'paperScan') this.toolsOpen = false;
      if (id === 'visualizer' && !this.prepareVisualizer()) return;
      this.scanCameraFirst = id === 'visualizer';
      this.scanOpen = true;
      return;
    }
    if (id === 'saveUink') {
      this.toolsOpen = false;
      void this.saveUink();
      return;
    }
    if (id === 'toolPresets') {
      this.toolsOpen = false;
      this.toolPresetOpen = true;
      return;
    }
    if (id === 'renderHud') {
      this.toolsOpen = false;
      this.renderHudOpen = !this.renderHudOpen;
      this.renderHudAt = Date.now();
      this.renderHudTime = 0;
      this.renderHudFrames = 0;
      this.renderHudText = t('app.renderHud.sampling');
      if (this.renderHudOpen) this.refreshScene();
      return;
    }
    if (id === 'boardNavigator') {
      this.toolsOpen = false;
      this.boardNavigatorOpen = !this.boardNavigatorOpen;
      if (this.boardNavigatorOpen) this.updateBoardNavigator();
      return;
    }
    if (id === 'boardSide') {
      this.toolsOpen = false;
      this.toggleSideBoard();
      return;
    }
    if (id === 'assistantSelection') {
      this.toolsOpen = false;
      this.captureSelectedObjects(false);
      return;
    }
    if (id === 'aiLibrary') {
      this.toolsOpen = false;
      this.assistantLibraryOpen = true;
      return;
    }
    if (id === 'follow') {
      this.toolsOpen = false;
      void this.openWindowFollow();
      return;
    }
    if (id === 'desktopWebAnnotation') {
      if (!is2in1()) return;
      this.toolsOpen = false;
      this.webAnnotationOpen = true;
      return;
    }
    if (id === 'detachDesktopToolbar') {
      this.toolsOpen = false;
      this.openDesktopToolbar();
      return;
    }
    if (id === 'pdfOrganizer') {
      if (this.mode !== 'courseware') return;
      this.toolsOpen = false;
      this.openPageOrganizer(true);
      return;
    }
    if (id === 'boardCloud') {
      this.stopCloudPublications();
      this.toolsOpen = false;
      this.cloudOpen = true;
      return;
    }
    if (id === 'watchCloudPresentation') {
      if (!this.cloudWatchAvailable() || this.scanBackground) return;
      this.stopCloudPublications();
      this.controller.FlushTouchLift();
      this.toolsOpen = false;
      this.cloudWatchOpen = true;
      return;
    }
    if (id === 'publishCloudScreen') {
      if (!this.cloudScreenAvailable() || this.scanBackground) return;
      this.controller.FlushTouchLift();
      this.toolsOpen = false;
      if (!this.cloudScreenOpen) {
        this.closeBoardCloud();
        if (this.cloudWatchOpen) this.cloudViewerNavigation.suspend();
        this.cloudWatchOpen = false;
        this.stopCloudPublications();
        this.cloudScreenModal = true;
        this.cloudScreenOpen = true;
      }
      return;
    }
    if (id === 'boardLibrary') {
      this.toolsOpen = false;
      this.openLibrary();
      return;
    }
    if (id === 'openBoardPage' || id === 'openBoard') {
      this.toolsOpen = false;
      void this.loadBoard(id === 'openBoard');
      return;
    }
    if (id === 'saveBoardPage' || id === 'saveBoard') {
      this.toolsOpen = false;
      void this.saveBoard(id === 'saveBoard');
      return;
    }
    if (id === 'saveEnb') {
      this.toolsOpen = false;
      void this.saveEnb();
      return;
    }
    if (id === 'exportBoardPdf' || id === 'exportBoardPng') {
      this.toolsOpen = false;
      this.mobileSheet = '';
      this.mobileParents = [];
      void this.exportBoardVisual(id === 'exportBoardPdf');
      return;
    }
    if (id === 'desktopMcp' || id === 'desktopScreenCapture') {
      if (!is2in1()) return;
      this.toolsOpen = false;
      if (id === 'desktopMcp') this.mcpOpen = true;
      else this.captureDesktopRegion();
      return;
    }
    if (id === 'boardFormula') {
      this.toolsOpen = false;
      this.openFormulaEditor(null);
      return;
    }
    if (id === 'formulaPlot') {
      this.toolsOpen = false;
      this.plotError = '';
      this.plotOpen = true;
      return;
    }
    if (id === 'pen' || id === 'inkWash' || id === 'highlighter') {
      const brush = id === 'inkWash' ? InkBrush.InkWash : id === 'highlighter' ? InkBrush.Highlighter : this.savedPenBrush();
      this.activateInkBrush(brush, id === 'inkWash' || (this.selectedId === id && !this.paletteOpen));
    } else if (id === 'laser' && this.controller.Tool === InkTool.Laser) {
      this.handleAction('pen');
    } else if (id === 'laser') {
      this.controller.Tool = InkTool.Laser;
      this.toolsOpen = false;
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.selectedId = 'laser';
    } else if (id === 'shapes') {
      this.toolsOpen = false;
      this.paletteOpen = false;
      if (this.shapeOpen) this.shapeOpen = false;
      else if (this.selectedShape >= 0 && this.controller.Tool !== InkTool.Shape) this.chooseShape(this.selectedShape, false);
      else { this.shapeLibrary = false; this.shapePolygons = false; this.shapeOpen = true; }
    } else if (id === 'eraser') {
      this.activateEraser();
    } else if (id === 'eraserCircle' || id === 'eraserStroke' || id === 'eraserLasso') {
      this.storeEraserSetting(id === 'eraserLasso' ? 3 : id === 'eraserStroke' ? 2 : 1);
      this.activateEraser();
      this.touchSettings();
    } else if (id === 'select') {
      this.controller.Tool = InkTool.Select;
      this.selectedId = id;
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'mouse') {
      this.enterMouseMode();
    } else if (id === 'fingerPan') {
      this.changeFingerPan(!this.settings.gesture.singleFingerPan);
    } else if (id === 'fingerMode') {
      this.toggleFingerMode();
    } else if (id === 'exit') {
      this.requestExit();
    } else if (id === 'clear' || id === 'clearAndMouse') {
      if (this.controller.Document.Count > 0 && !confirmed) {
        const document = this.controller.Document;
        const revision = document.Version;
        const layer = this.controller.ActiveInkLayer;
        this.askDecision(t('floatingBar.clear.label'), t('app.shell.clearInkConfirm'), t('board.toolbar.clear'), () => {
          if (this.controller.Document === document && document.Version === revision &&
            this.controller.ActiveInkLayer === layer) this.handleAction(id, true);
        });
        return;
      }
      if (this.canSnapshotInk() && this.autoSave !== null &&
        this.controller.Document.Strokes.length >= this.settings.automation.minimumAutomationStrokeNumber) {
        this.autoSave.saveSnapshot(this.controller.Document.Strokes, 'clear');
      }
      this.controller.ClearSelection();
      this.controller.Clear();
      this.castClear();
      if (id === 'clearAndMouse') {
        this.controller.Tool = InkTool.Pan;
        this.selectedId = 'mouse';
      }
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'undo') {
      this.undoAction();
    } else if (id === 'redo') {
      this.redoAction();
    } else if (id === 'lrSwitch') {
      const middle = (this.windowWidth - this.barFrameW) / 2;
      this.barDragX = (this.barFrameX + this.barDragX < middle ? this.windowWidth - this.barFrameW - 12 : 12)
        - this.barFrameX;
      this.clampBarToWindow();
    } else if (id === 'toggleCollapse' || id === 'hideControl') {
      animateMotion(this.getUIContext(), this.isMotionReduced(), MOTION_STANDARD, () => {
        this.collapsed = !this.collapsed;
        if (this.mode === 'courseware') this.updateCoursewareTransform();
        if (this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
      });
    } else if (id === 'fold') {
      animateMotion(this.getUIContext(), this.isMotionReduced(), MOTION_STANDARD, () => {
        this.collapsed = true;
        if (this.mode === 'courseware') this.updateCoursewareTransform();
      });
    } else if (id === 'gesture' || id === 'settings') {
      this.toolsOpen = false;
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.settingsPage = id === 'gesture' ? SettingsPage.Touch : SettingsPage.General;
      this.settingsQuery = '';
      this.settingsSearching = false;
      this.settingsCategoryOpen = id === 'gesture';
      this.settingsOpen = true;
    } else if (id === 'tools') {
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.toolsOpen = !this.toolsOpen;
    } else if (id === 'closeTools') {
      this.toolsOpen = false;
    } else if (id === 'desmos') {
      this.toolsOpen = false;
      openExternalUrl(getContext(this) as common.UIAbilityContext, 'https://www.desmos.com/calculator');
    } else if (id === 'update') {
      this.toolsOpen = false;
      this.updateOpen = true;
    } else if (id === 'screenshot') {
      this.toolsOpen = false;
      this.takeScreenshot();
    } else if (id === 'aiCapture') {
      this.openAiCapture(0);
    } else if (id === 'aiCaptureFormula') {
      this.openAiCapture(1);
    } else if (id === 'aiNotes') {
      this.openAiNotes();
    } else if (id === 'aiSnap') {
      this.openAiSnap();
    } else if (id === 'countdown') {
      this.toolsOpen = false;
      this.countdownOpen = true;
    } else if (id === 'calculator' || id === 'scoreboard') {
      this.toolsOpen = false;
      this.classroomPanel = id;
    } else if (id === 'lottery') {
      this.toolsOpen = false;
      this.lotteryOpen = true;
    } else if (id === 'replay') {
      this.toolsOpen = false;
      this.openReplay();
    } else if (id === 'guide') {
      this.toolsOpen = false;
      this.guideOpen = true;
    } else if (id === 'changelog') {
      this.toolsOpen = false;
      this.changelogOpen = true;
    } else if (id === 'courseware') {
      this.openCourseware();
    } else if (id === 'saveAnnotatedPdf') {
      this.toolsOpen = false;
      this.saveAnnotatedCoursewarePdf();
    } else if (id === 'pptWps') {
      this.toolsOpen = false;
      void this.openCourseware(true);
    } else if (id === 'pptExit') {
      this.exitCourseware();
    } else if (id === 'board') {
      this.paletteOpen = false;
      this.shapeOpen = false;
      if (this.boardOpen) { this.exitBoard(); } else { void this.prepareBoardInsertion(); }
    }
  }

  private loadToolPresets(): void {
    this.interactionHints = this.storage?.readText('interaction-hints.json') === 'true';
    desktopToolbar.interactionHints = this.interactionHints;
    try {
      const raw = this.storage?.readText('tool-presets.json');
      if (raw) this.toolPresets = JSON.parse(raw) as ToolPreset[];
    } catch (error) {
      this.toolPresets = [];
    }
  }

  private saveToolPresets(presets: ToolPreset[]): boolean {
    if (!this.storage?.writeTextAtomic('tool-presets.json', JSON.stringify(presets))) {
      promptAction.showToast({ message: t('dialogs.toast.toolPresetSaveFailed') });
      return false;
    }
    this.toolPresets = presets;
    return true;
  }

  private addToolPreset(): void {
    const name = this.toolPresetName.trim();
    if (!name || name.length > 48) {
      promptAction.showToast({ message: t('dialogs.toast.toolPresetNameInvalid') });
      return;
    }
    const entries = this.toolPresets.filter((preset: ToolPreset) => preset.name !== name);
    if (entries.length >= 24) {
      promptAction.showToast({ message: t('dialogs.toast.toolPresetLimit') });
      return;
    }
    if (this.saveToolPresets([...entries, { name: name, settings: stringifySettings(this.settings) }])) {
      this.toolPresetName = '';
    }
  }

  private removeToolPreset(index: number): void {
    const entries = this.toolPresets.slice();
    entries.splice(index, 1);
    this.saveToolPresets(entries);
  }

  private applyToolPreset(preset: ToolPreset): void {
    const profile = parseSettings(preset.settings);
    const previous = this.settings;
    const updated = parseSettings(stringifySettings(previous));
    updated.canvas = profile.canvas;
    updated.gesture = profile.gesture;
    updated.inkToShape = profile.inkToShape;
    this.settings = updated;
    if (!this.persistSettings()) {
      this.settings = previous;
      promptAction.showToast({ message: t('dialogs.toast.toolPresetApplyFailed') });
      return;
    }
    this.applySettings();
    this.refreshScene();
    this.toolPresetOpen = false;
  }

  private sampleRenderHud(start: number, strokes: number, commands: number): void {
    const now = Date.now();
    this.renderHudFrames++;
    this.renderHudTime += now - start;
    if (now - this.renderHudAt < 500) return;
    this.renderHudText = t('app.renderHud.stats', strokes, commands,
      (this.renderHudTime / Math.max(1, this.renderHudFrames)).toFixed(1));
    this.renderHudAt = now;
    this.renderHudFrames = 0;
    this.renderHudTime = 0;
  }

  private showInkToolHint(): void {
    const tool = this.controller.Tool;
    const label = tool === InkTool.Pen ? t('app.toolHint.pen') : tool === InkTool.Highlighter ? t('settings.writing.section.highlighter') :
      tool === InkTool.Pan ? t('app.toolHint.pan') : tool === InkTool.Select ? t('settings.canvas.section.selection') : tool === InkTool.Laser ? t('app.menu.laser') : '';
    if (label) promptAction.showToast({ message: label, duration: 1200 });
  }

  private checkBoardEdge(): void {
    const now = Date.now();
    const width = this.windowWidth;
    const height = this.windowHeight;
    if (!this.interactionHints || !this.boardOpen || this.controller.Tool !== InkTool.Pen ||
      now - this.lastEdgeHint < 10000 || width < 400 || height < 300) return;
    const document = this.controller.Document;
    const stroke = document.Strokes[document.Count - 1];
    if (stroke === undefined || stroke.Count < 2 || stroke.ShapeSource !== null || stroke.IsRecognizedShape) return;
    const points = stroke.Points;
    const last = points[points.length - 1];
    const view = this.controller.ViewTransform;
    const endpoint = transformPointByMatrix(view, last.X, last.Y);
    const x = endpoint.X;
    const y = endpoint.Y;
    if (x < 0 || x > width || y < 0 || y > height - 68) return;
    const dx = x < 34 ? width * 0.23 : x > width - 34 ? -width * 0.23 : 0;
    const dy = y < 34 ? height * 0.23 : y > height - 100 ? -height * 0.23 : 0;
    if (dx === 0 && dy === 0) return;
    let length = 0;
    const scale = this.viewScale();
    for (let index = 1; index < points.length && length * scale < 35; index++) {
      length += Math.hypot(points[index].X - points[index - 1].X, points[index].Y - points[index - 1].Y);
    }
    if (length * scale < 35) return;
    this.dismissBoardEdgeHint();
    this.lastEdgeHint = now;
    this.edgeHintDocument = document;
    this.edgeHintX = dx;
    this.edgeHintY = dy;
    this.boardEdgeHint = true;
    this.edgeHintTimer = setTimeout(() => this.dismissBoardEdgeHint(), 5000);
  }

  private dismissBoardEdgeHint(): void {
    if (this.edgeHintTimer >= 0) clearTimeout(this.edgeHintTimer);
    this.edgeHintTimer = -1;
    this.boardEdgeHint = false;
    this.edgeHintDocument = null;
  }

  private makeBoardSpace(): void {
    if (this.boardOpen && this.edgeHintDocument === this.controller.Document &&
      this.controller.ActiveStroke === null && !this.controller.IsViewManipulating) {
      const translation = new Matrix3x2(1, 0, 0, 1, this.edgeHintX, this.edgeHintY);
      this.controller.ViewTransform = multiplyMatrix(this.controller.ViewTransform, translation);
      this.rememberBoardPage();
      this.refreshScene();
    }
    this.dismissBoardEdgeHint();
  }

  private async openDesktopToolbar(followTarget: window.MainWindowInfo | null = null): Promise<void> {
    if ((!is2in1() && !supportsTabletToolbar()) || this.desktopToolbarOpen || this.desktopToolbarStarting) return;
    this.desktopToolbarStarting = true;
    this.pendingFollowTarget = followTarget;
    AppStorage.setOrCreate(DESKTOP_TOOLBAR_TOOL, this.selectedId);
    if (supportsTabletToolbar()) {
      try {
        await desktopToolbar.openTablet();
      } catch (error) {
        const message = (error as Error).message;
        promptAction.showToast({ message: message || t('dialogs.toast.toolbarDetachUnsupported') });
      } finally {
        this.desktopToolbarStarting = false;
      }
      return;
    }
    this.desktopToolbarTimer = setTimeout(() => {
      this.desktopToolbarTimer = -1;
      if (!this.desktopToolbarOpen) desktopToolbar.close();
    }, 5000);
    const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
    try {
      await context.startAbility({ bundleName: context.abilityInfo.bundleName, abilityName: 'DesktopToolbarAbility',
        parameters: { keepMainVisible: followTarget !== null } });
    } catch (error) {
      if (this.desktopToolbarTimer >= 0) clearTimeout(this.desktopToolbarTimer);
      this.desktopToolbarTimer = -1;
      this.desktopToolbarStarting = false;
      this.pendingFollowTarget = null;
      promptAction.showToast({ message: t('dialogs.toast.desktopToolbarFailed') });
    }
  }

  private async openWindowFollow(presentation: FollowPresentation | null = null): Promise<void> {
    if (!is2in1() || this.desktopToolbarStarting) return;
    this.windowFollowPresentation = presentation;
    try {
      const context = this.getUIContext().getHostContext() as common.UIAbilityContext;
      const targets = await listFollowWindows(context, desktopToolbar.ownWindowIds());
      if (targets.length === 0) {
        this.windowFollowPresentation = null;
        promptAction.showToast({ message: t('dialogs.toast.noExternalWindow') });
        return;
      }
      this.windowFollowTargets = targets;
      this.windowFollowOpen = true;
    } catch (error) {
      this.windowFollowPresentation = null;
      if ((error as BusinessError).code !== 100001) {
        promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.followWindowFailed') });
      }
    }
  }

  private async chooseFollowWindow(target: window.MainWindowInfo): Promise<void> {
    this.windowFollowOpen = false;
    if (!this.desktopToolbarOpen || !desktopToolbar.desktopDetached) {
      await this.openDesktopToolbar(target);
      return;
    }
    const presentation = this.windowFollowPresentation;
    this.windowFollowPresentation = null;
    try {
      await desktopToolbar.followWindow(target, presentation);
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.followWindowFailed') });
    }
  }

  private handleDesktopToolbar(action: string): void {
    switch (action) {
      case 'screen':
        this.toolsOpen = false;
        this.captureDesktopRegion(true);
        break;
      case 'follow':
        this.toolsOpen = false;
        void this.openWindowFollow();
        break;
      case 'mcp': this.handleAction('desktopMcp'); break;
      case 'library': this.handleAction('boardLibrary'); break;
      case 'tools':
        this.toolsOpen = !this.toolsOpen;
        break;
      case 'eraser':
        this.handleAction('eraser');
        AppStorage.setOrCreate(DESKTOP_TOOLBAR_TOOL, 'eraser');
        break;
      case 'laser':
        this.handleAction('laser');
        AppStorage.setOrCreate(DESKTOP_TOOLBAR_TOOL, 'laser');
        break;
      case 'pen':
        this.handleAction('pen');
        this.paletteOpen = false;
        AppStorage.setOrCreate(DESKTOP_TOOLBAR_TOOL, 'pen');
        break;
      default: this.handleAction(action); break;
    }
  }
}
