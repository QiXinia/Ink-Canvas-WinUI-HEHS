// @parity src/InkCanvas.App/Services/ShellController.cs
import {
  InkCanvasSurface,
  CanvasInkRenderer,
  pointerKind,
  PdfPageSource,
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
import {
  FloatingBar,
  PenPalette,
  ShapePicker,
  IconGlyph,
  symbolForTool,
  fluentCodepointForTool,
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
  selectionSpace,
  mobileLayout,
  documentViewport,
  DocumentViewport,
  BoardNavigator,
  SettingsNavigation,
  SettingsPage,
  settingsPageTitle,
  setIconStyleRegular
} from '@inkcanvas/controls';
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
  Invalidation
} from '@inkcanvas/ink';
import type { DrawCommand, SceneSelectionInput, ISelectionElement } from '@inkcanvas/ink';
import type { AnnotatedPdfResult, PagePlacement } from '@inkcanvas/platform';
import { InkStroke, InkColor, InkDocument, parseSettings, stringifySettings, createDefaultSettings, matrixToArray, transformPointByMatrix, PenNib, calibrationMultiplier, normalizePenOffset, PEN_OFFSET_LIMIT, toTaperKind, toPenStyle, toEraserRadius, resetToRecommendation, TaperKind, placeToolbar, summarizeInk, recognizeFromText, buildLectureNotes, shapeSnapOptions, t, languageTags, languageNativeName } from '@inkcanvas/core';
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
import type { ShapeKind, AppSettings, AdvancedTouchInput } from '@inkcanvas/core';
import type { AiRegion, AiInkSummary, AiRecognizeResult, LectureNotes, LectureNoteCard, ShapeSnapOption } from '@inkcanvas/core';
import { CoursewareSession, CountdownEngine, LotteryEngine, BoardDocument, BoardBackground, renderMatrix4Values, applyReplaceRules, lotteryDisplayName, lotteryFlicker, lotterySplitGroups, appendTransform, transformedBounds, snapshotGeometry, recordTransform, BoardSelectionElement, parseRoster } from '@inkcanvas/features';
import { CoursewareRecovery } from '@inkcanvas/features';
import type { BoardAsset, BoardPageInput, ElementGeometry } from '@inkcanvas/features';
import { ReplayClock } from '@inkcanvas/core';
import { BoardArchive, identityMatrix, matrixFromArray, Matrix3x2, multiplyMatrix, invertMatrix } from '@inkcanvas/core';
import { backgroundName, boardPaper, createDefaultPlotDefinition, plotInk, PLOT_WIDTH, PLOT_HEIGHT } from '@inkcanvas/features';
import {
  boardNativeText, insertBoardFormula, editBoardFormula, moveBoardFormula, deleteBoardFormula, hitBoardFormula
} from '@inkcanvas/features';
import type { BoardNativeText, BoardFormula } from '@inkcanvas/features';
import { hitBoardFrame, planBoardCapture } from '@inkcanvas/features';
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
import type { BoardNavigatorModel } from '@inkcanvas/controls';
import { picker, fileIo, fileUri } from '@kit.CoreFileKit';
import { KeyCode } from '@kit.InputKit';
import { promptAction, matrix4, componentSnapshot, window, screenshot } from '@kit.ArkUI';
import { registerInkIconFonts } from './InkIconFonts';
import { OfficeMedia, OfficePage, OfficePageSource, OFFICE_RENDERER_URL, officeRendererResource } from './OfficePageSource';
import type { SourceDocument } from '@inkcanvas/platform';
import { MAX_DOCUMENT, OFFICE_TYPES } from './OfficeContract';
import { IncomingCourseware, incomingDialogSize, incomingFileLabel, pendingDocument } from './IncomingCourseware';
import { CoursewareReturn } from './CoursewareReturn';
import { organizePdf, writeOfficePdf } from './OfficeOutput';
import { coursewareDataFingerprint } from '@inkcanvas/platform';
import { PdfInkWriteRecord, pdfInkTransform, restorePdfPages, transformPdfInk } from './PdfEditableInk';
import { encodePdfInk, MAX_BOARD_BYTES } from '@inkcanvas/core';
import { pdfBoardPage, pdfBoardTransform } from './PdfBoardImport';
import { DesktopMcpServer, DESKTOP_MCP_ENDPOINT } from '@inkcanvas/platform';
import {
  GeometryConstruction, GEOMETRY_PROVIDER, constructionPlacement, constructionStrokes, newConstruction, parseConstruction
} from './GeometryConstruction';
import { ConstructionPanel } from './ConstructionPanel';
import { ClassroomPanel } from './ClassroomPanel';
import { ClassroomScores } from './ClassroomMath';
import { LotteryPanel } from './LotteryPanel';
import { InkCastPanel } from './InkCastPanel';
import { InkCastForeground } from './InkCastPages';
import { PdfReadingLayout, PdfStrokePart } from './PdfReadingLayout';
import { WordEditorPanel } from './WordEditorPanel';
import { OfficeTextPanel } from './OfficeTextPanel';
import type { OfficeMatch } from './OfficeSearch';
import { OfficeSlidePanel, OfficeSlideThumbnail } from './OfficeSlidePanel';
import { ASSISTANT_SUFFIXES, readAssistantFile } from './AssistantFiles';
import { captureSelection } from './AssistantSelection';
import { OfficeTextBlock, readPresentationText, readWordText } from './OfficeTextReader';
import { UndoStack } from '@inkcanvas/core';
import { textRecognition } from '@kit.CoreVisionKit';
import { pasteboard, BusinessError } from '@kit.BasicServicesKit';
import { common, ConfigurationConstant } from '@kit.AbilityKit';
import { util } from '@kit.ArkTS';
import { url as arkUrl } from '@kit.ArkTS';
import { image } from '@kit.ImageKit';
import { media } from '@kit.MediaKit';
import { PaperScanPanel } from './PaperScanPanel';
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
  bitmap: image.PixelMap;
  x: number;
  y: number;
  width: number;
  height: number;
}

// 应用内 UI 偏好（减少动效开关）。独立于 Settings.json，避免分叉跨端设置格式。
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
  @State paletteHighlighter: boolean = false;
  @State shapeOpen: boolean = false;
  @State toolsOpen: boolean = false;
  @State selectedId: string = 'pen';
  @State widthMenu: number = 5;
  @State alpha: number = 140;
  @State taperIndex: number = 0;
  @State currentPacked: number = 0xFF000000;
  @State selectedShape: number = -1;
  @State collapsed: boolean = false;
  @State pptActive: boolean = false;
  @State mode: string = 'annotate';
  @State coursewarePage: image.PixelMap | null = null;
  @State coursewareIndex: number = 0;
  @State coursewareCount: number = 0;
  @State coursewareName: string = '';
  @State coursewareKind: string = '';
  @State coursewareBusy: boolean = false;
  @State officeRendererMounted: boolean = false;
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
  @State selectionToolbarWidth: number = 344;
  @State cloneMode: boolean = false;
  @State canRaiseSelection: boolean = false;
  @State canLowerSelection: boolean = false;
  @State hasInkSelection: boolean = false;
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
  @State settingsQuery: string = '';
  @State settingsCategoryOpen: boolean = false;
  @State settingsFileBusy: boolean = false;
  @State storedBoardCount: number = 0;
  @State storedHistoryCount: number = 0;
  @State storedInkCount: number = 0;
  private settingsScroller: Scroller = new Scroller();
  @State boardOpen: boolean = false;
  @State shareBusy: boolean = false;
  @State inkCastPanelOpen: boolean = false;
  private inkCastForeground: InkCastForeground = new InkCastForeground();
  @State mobileSheet: string = '';
  private coursewareFromBoard: boolean = false;
  private coursewareFromSideBoard: boolean = false;
  private coursewareReturn: CoursewareReturn | null = null;
  @State boardIndex: number = 0;
  @State boardPageCount: number = 1;
  @State boardBackground: number = 0;
  @State boardImagesVersion: number = 0;
  @State yesNoOpen: boolean = false;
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
  private annotateDocument: InkDocument = new InkDocument();
  private pdfSource: PdfPageSource = new PdfPageSource();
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
  @State boardFileBusy: boolean = false;
  @State activeInkLayer: number = 0;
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
  @State libraryBusy: boolean = false;
  @State libraryFiles: string[] = [];
  @State librarySnapshots: string[] = [];
  @State cloudOpen: boolean = false;
  @State cloudBusy: boolean = false;
  @State cloudConnected: boolean = false;
  @State cloudStatus: string = '';
  @State cloudNames: string[] = [];
  @State pdfOrganizerOpen: boolean = false;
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
  private pdfReading: PdfReadingLayout | null = null;
  private pdfPageSizes: number[][] = [];
  private pdfView: Matrix3x2 = identityMatrix();
  private pdfZoom: number = 1;
  private pdfPinchScale: number = 1;
  private pdfPanPoints: Map<number, PointerSample> = new Map<number, PointerSample>();
  private pdfHistory: UndoStack = new UndoStack();
  private pdfBitmaps: Map<number, image.PixelMap> = new Map<number, image.PixelMap>();
  private pdfRenderTimer: number = -1;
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
  private pendingYesNo: string = '';
  private mediaPaths: Map<string, string> = new Map<string, string>();
  private boardPixelMaps: Map<string, image.PixelMap> = new Map<string, image.PixelMap>();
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
    this.inkCastForeground.setVisible(false);
    this.inkCast?.close();
    this.inkCast = null;
    if (this.pdfImportProgress.length > 0) {
      this.pdfImportCancelled = true;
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
    this.storage = new StorageService(getContext(this).filesDir);
    this.mediaCache = new StorageService(getContext(this).cacheDir);
    // 语言必须在其后任何 t() 之前装载：先读 Settings.json，再初始化助手库等文本。
    const settingsText = this.storage.readText('Settings.json');
    if (settingsText !== null) {
      this.settings = parseSettings(settingsText);
    }
    applySavedLanguage(getContext(this) as common.Context, this.settings.appearance.language);
    this.loadAssistantLibrary();
    this.loadToolPresets();
    this.controller.Document = this.annotateDocument;
    this.controller.Invalidated = () => {
      this.refreshScene();
    };
    this.controller.PointerStrokeCommitted = () => {
      this.castLastStroke();
      this.checkBoardEdge();
    };
    this.controller.ToolChanged = () => {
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
        result.push(new BoardSelectionElement(this.board, images[i], false));
      }
      const media = this.board.Current.Media;
      for (let i = 0; i < media.length; i++) {
        result.push(new BoardSelectionElement(this.board, media[i], true));
      }
      return result;
    };
    // 选区变化：元素在场/离场需刷新画板 ForEach；选区工具条（G3）随动。
    this.controller.SelectionChanged = () => {
      // D1：元素在场/离场与选区变化都可能改变层序 → 置脏 + 画板重排。
      this.controller.MarkLayerOrderDirty();
      this.boardImagesVersion++;
      this.selectionToolbarOpen = this.controller.HasSelection;
      if (this.selectionToolbarOpen) {
        this.cloneMode = this.controller.CloneMode;
        this.hasInkSelection = this.controller.Selection.length > 0;
        this.canRaiseSelection = this.controller.CanArrangeSelection(0);
        this.canLowerSelection = this.controller.CanArrangeSelection(3);
        this.updateSelectionToolbarPosition();
      }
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
    try {
      this.systemReduceMotion = systemMotionReduced(getContext(this) as common.UIAbilityContext);
    } catch (e) {
      this.systemReduceMotion = false;
    }
    this.loadUiPrefs();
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
      penOffsetY: this.penOffsetY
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
    if (!this.inkCastEnabled) {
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

  @Builder
  private OfficeOutputActions() {
    Button(t('app.menu.saveAnnotatedPdf')).enabled(!this.coursewareBusy && !this.pdfExportBusy)
      .onClick(() => { void this.saveAnnotatedCoursewarePdf(); })
    Button(t('modules.pdf.toolbar.importToBoard')).enabled(!this.coursewareBusy && !this.pdfExportBusy)
      .onClick(() => { this.pdfOrganizerOpen = true; })
  }

  private mobileWorkspace(): boolean {
    return mobileLayout(this.windowWidth, this.windowHeight, this.mode, this.coursewareKind === 'pdf').compact;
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
    this.controller.ReconnectTouchEnabled = this.settings.gesture.ReconnectTouch === true;
    this.controller.SpeedEraserEnabled = this.settings.canvas.SpeedEraser === true;
    this.controller.RepairLiftHook = this.settings.canvas.RepairLiftHook === true;
    this.controller.CurrentAttributes.Nib = this.settings.canvas.penNib;
    // 画布/识别/日志/抽奖接线（C# AppServices.ApplySettings 对应项）。
    this.controller.EraserRadius = this.eraserRadiusForSize(this.settings.canvas.eraserSize);
    this.applyRecognitionSettings();
    setLogEnabled(this.settings.advanced.isLogEnabled);
    this.lottery.PeopleCount = this.settings.randSettings.peopleCount;
    this.lotteryNoRepeat = this.settings.randSettings.isNotRepeatName;
    if (this.controller.Tool === InkTool.Eraser) {
      this.applyEraserType();
    }
  }

  private applyInkColor(): void {
    const highlighter = this.controller.Tool === InkTool.Highlighter;
    this.currentPacked = highlighter ? (this.settings.canvas.highlighterColor ?? 0xFFEAB308) :
      (this.settings.canvas.penColor ?? 0xFF000000);
    this.controller.CurrentAttributes.Color = InkColor.fromPackedArgb(this.currentPacked);
    this.controller.CurrentAttributes.IsHighlighter = highlighter;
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

  // C# OriginalMenuCatalog.ToEraserRadius：45 * {0.5, 0.8, 1, 1.25, 1.8}[clamp(size,0,4)]。
  private eraserRadiusForSize(size: number): number {
    return toEraserRadius(size);
  }

  // eraserType：0=图标切换（保持当前模式），1=面积擦，2=线条擦。
  private applyEraserType(): void {
    if (this.settings.canvas.eraserType === 1) {
      this.controller.EraserMode = InkEraserMode.Area;
    } else if (this.settings.canvas.eraserType === 2) {
      this.controller.EraserMode = InkEraserMode.WholeStroke;
    }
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
      const mode = context.config.colorMode;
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

  build() {
    Stack({ alignContent: Alignment.TopStart }) {
      if (this.officeRendererMounted) {
        Web({ src: OFFICE_RENDERER_URL, controller: this.officeSource.controller })
          .width('100%').height('100%').opacity(0)
          .javaScriptAccess(true)
          .fileAccess(false)
          .onLoadIntercept(event => event.data.isMainFrame() && event.data.getRequestUrl() !== OFFICE_RENDERER_URL)
          .onInterceptRequest(event => officeRendererResource(event.request.getRequestUrl()))
          .hitTestBehavior(HitTestMode.None)
      }

      if (this.incomingCourseware && this.incomingCourseware !== 'null' && this.canReceiveDocument()) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#55000000').hitTestBehavior(HitTestMode.Block)
          Column({ space: 8 }) {
            Text(t('app.menu.openCourseware')).fontSize(16).fontWeight(FontWeight.Medium)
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
          .backgroundColor(this.boardOpen ? this.boardBackgroundColor() :
            (this.transparentAnnotate && !is2in1() ? Color.Transparent : (this.dark ? '#FF1B1B1B' : '#FFFAFAFA')))

        if (this.boardOpen && this.hasBoardGrid()) {
          Canvas(this.boardGridContext)
            .width('100%')
            .height('100%')
            .onReady(() => { this.drawBoardGrid(); })
        }

        if (this.boardOpen) {
          ForEach(this.orderedBoardAssets(), (asset: BoardAsset) => {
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
              Image(page.bitmap).objectFit(ImageFit.Fill)
                .width(this.pdfReadingImages[slot]?.width ?? 0).height(this.pdfReadingImages[slot]?.height ?? 0)
                .position({ x: this.pdfReadingImages[slot]?.x ?? 0, y: this.pdfReadingImages[slot]?.y ?? 0 })
                .hitTestBehavior(HitTestMode.None)
            }, (page: PdfReadingImage, slot: number) => page.index + ':' + slot)
          } else if (this.mode === 'courseware' && this.coursewarePage !== null) {
            Image(this.coursewarePage)
              .objectFit(ImageFit.Fill)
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
            } else if (this.mode === 'courseware' && this.coursewareKind !== 'pdf' &&
              !this.overlayBlocksInk() && !this.inFloatingBar(event.x, event.y)) {
              this.handleOfficeAxis(event);
            }
          })
          .id('inkCanvas')
        }
        .width('100%').height('100%')
        .id('coursewareInk')
      }.width('100%').height('100%').id('visibleCanvas')

      if (this.mode === 'courseware' && this.coursewareKind === 'pdf' && (!this.mobileWorkspace() || this.pdfSearchOpen)) {
        if (this.pdfSearchOpen) {
          PdfSearchBar({
            dark: this.dark, busy: this.pdfSearchBusy, query: this.pdfQuery, error: this.pdfSearchError,
            hits: this.pdfHits, selected: this.pdfHitIndex,
            onQuery: (query: string) => this.queuePdfSearch(query),
            onSubmit: () => this.submitPdfSearch(),
            onStep: (direction: number) => this.stepPdfSearch(direction),
            onSelect: (index: number) => this.selectPdfHit(index),
            onClose: () => this.closePdfSearch()
          }).width(Math.min(500, Math.max(0, this.windowWidth - (this.mobileWorkspace() && this.windowHeight < 480 ? 94 : 24))))
            .position({ x: 12, y: this.mobileWorkspace() ? 8 : 42 })
        } else {
          Scroll() {
            Row({ space: 5 }) {
              Button(this.pdfReadingMode === 0 ? t('app.courseware.pdfMode.single') : this.pdfReadingMode === 1 ? t('app.courseware.pdfMode.singleContinuous') : t('app.courseware.pdfMode.spreadContinuous'))
                .onClick(() => this.setPdfReadingMode((this.pdfReadingMode + 1) % 3))
              Button(t('app.courseware.page')).onClick(() => { this.pdfOrganizerOpen = true; })
              Button(t('modules.pdf.sidebar.tabSearch')).onClick(() => this.openPdfSearch())
              if (this.pdfReadingMode > 0) {
                Button('−').onClick(() => this.zoomPdf(0.8, this.windowWidth / 2, this.windowHeight / 2))
                Button('+').onClick(() => this.zoomPdf(1.25, this.windowWidth / 2, this.windowHeight / 2))
              }
              if (this.pdfReadingMode === 2) {
                Button(this.pdfSingleCover ? t('app.courseware.singleCover') : t('app.courseware.spreadCover')).onClick(() => {
                  this.pdfSingleCover = !this.pdfSingleCover;
                  this.setPdfReadingMode(2);
                })
                Button(this.pdfWideGutter ? t('app.courseware.wideGutter') : t('app.courseware.narrowGutter')).onClick(() => {
                  this.pdfWideGutter = !this.pdfWideGutter;
                  this.setPdfReadingMode(2);
                })
              }
            }
          }.scrollable(ScrollDirection.Horizontal).position({ x: 12, y: 42 }).constraintSize({ maxWidth: '96%' })
        }
      }

      if (!this.mobileWorkspace() && this.mode === 'courseware' && this.isPresentation() && !this.presentationFullscreen) {
        Scroll() {
          Row({ space: 6 }) {
          Button(t('app.courseware.page')).onClick(() => { void this.openOfficeSlides(); })
          Button(t('app.courseware.text')).onClick(() => { void this.openOfficeText(); })
          this.OfficeOutputActions()
          Button(t('app.courseware.zoomOut')).enabled(this.coursewareZoom > 0.5).onClick(() => this.zoomCourseware(0.8))
          Button(t('app.courseware.zoomIn')).enabled(this.coursewareZoom < 3).onClick(() => this.zoomCourseware(1.25))
          Button(t('app.courseware.fit')).onClick(() => this.fitCourseware())
          Button(t('app.courseware.notes')).onClick(() => { this.officeNotesOpen = true; })
          Button(t('app.courseware.present')).onClick(() => { void this.togglePresentationFullscreen(); })
          if (is2in1()) {
            Button(t('app.courseware.syncExternal')).enabled(!this.coursewareBusy).onClick(() => { void this.prepareExternalPresentation(); })
          }
          if (this.pptStages > 0) {
            Button(t('app.courseware.animation', this.pptStage + '/' + this.pptStages)).enabled(this.pptStage < this.pptStages && !this.coursewareBusy)
              .onClick(() => { void this.advancePresentation(); })
          }
          if (this.pptMedia.length > 0) {
            Button(t('app.courseware.embeddedMedia')).enabled(!this.coursewareBusy).onClick(() => { this.pptMediaListOpen = true; })
          }
          }
        }.scrollable(ScrollDirection.Horizontal).position({ x: 12, y: 42 }).constraintSize({ maxWidth: '96%' })
      }

      if (!this.mobileWorkspace() && this.mode === 'courseware' && this.isWord() && !this.presentationFullscreen) {
        Scroll() {
          Row({ space: 6 }) {
          Button(t('app.courseware.page')).enabled(!this.coursewareBusy).onClick(() => { void this.openOfficeSlides(); })
          Button(t('app.courseware.textPreview')).enabled(!this.coursewareBusy).onClick(() => { void this.openOfficeText(); })
          this.OfficeOutputActions()
          Button(t('app.courseware.systemPreview')).enabled(!this.coursewareBusy).onClick(() => { void this.openWordOriginal(); })
          Button(t('app.courseware.zoomOut')).enabled(this.coursewareZoom > 0.5).onClick(() => this.zoomCourseware(0.8))
          Button(t('app.courseware.zoomIn')).enabled(this.coursewareZoom < 3).onClick(() => this.zoomCourseware(1.25))
          Button(t('app.courseware.fullScreenReading')).onClick(() => { void this.togglePresentationFullscreen(); })
          Button(t('app.courseware.editBody')).enabled(!this.coursewareBusy).onClick(() => { void this.loadWordRows(0); })
          Button(t('app.courseware.saveAsDocx')).enabled(!this.coursewareBusy).onClick(() => { void this.saveWordCopy(); })
          }
        }.scrollable(ScrollDirection.Horizontal).position({ x: 12, y: 42 }).constraintSize({ maxWidth: '96%' })
      }

      if (this.mode === 'courseware' && this.presentationFullscreen) {
        Stack({ alignContent: Alignment.Bottom }) {
          Scroll() {
            Row({ space: 8 }) {
              Button(t('app.courseware.exitPresentation')).onClick(() => { void this.togglePresentationFullscreen(); })
              Button(t('app.courseware.page')).onClick(() => { void this.openOfficeSlides(); })
              if (this.isPresentation()) {
                Button(t('app.courseware.text')).onClick(() => { void this.openOfficeText(); })
                Button(t('app.courseware.notesShort')).onClick(() => { this.officeNotesOpen = true; })
              } else {
                Button(t('app.courseware.body')).onClick(() => { void this.openOfficeText(); })
                Button(t('app.courseware.edit')).onClick(() => { void this.loadWordRows(0); })
              }
              this.OfficeOutputActions()
              Button(t('app.courseware.fitPage')).onClick(() => this.fitCourseware())
              Button('−').enabled(this.coursewareZoom > 0.5).onClick(() => this.zoomCourseware(0.8))
              Text(Math.round(this.coursewareZoom * 100) + '%').fontSize(12).fontColor(Color.White)
              Button('+').enabled(this.coursewareZoom < 3).onClick(() => this.zoomCourseware(1.25))
              Button(t('app.courseware.previousPage')).enabled(this.coursewareIndex > 0)
                .onClick(() => { void this.showCoursewarePage(this.coursewareIndex - 1); })
              Text((this.coursewareIndex + 1) + ' / ' + this.coursewareCount).fontSize(12).fontColor(Color.White)
              Button(this.pptStage < this.pptStages ? t('app.courseware.nextAnimation') : t('app.courseware.nextPage'))
                .enabled(!this.coursewareBusy &&
                  (this.pptStage < this.pptStages || this.coursewareIndex + 1 < this.coursewareCount))
                .onClick(() => { void this.advancePresentation(); })
              Button(t('app.courseware.assistant')).enabled(!this.coursewareBusy).onClick(() => this.explainCoursewarePage())
            }.padding(8).margin(12).borderRadius(8).backgroundColor('#E6242833')
          }.scrollable(ScrollDirection.Horizontal)
        }.width('100%').height('100%').hitTestBehavior(HitTestMode.Transparent).zIndex(22)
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
          start: this.officeSlideStart, thumbnails: this.officeSlideThumbnails, busy: this.officeSlidesBusy,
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
      if (this.selectionToolbarOpen && !this.mobileSheet && !this.presentationFullscreen && !this.assistantOpen) {
        SelectionBar({
          dark: this.dark, enableBlur: this.blurEnabled, useIconFont: this.iconFontReady,
          widthVp: this.selectionToolbarWidth, cloneMode: this.cloneMode, hasInk: this.hasInkSelection,
          canRaise: this.canRaiseSelection, canLower: this.canLowerSelection,
          onCommand: (key: string) => this.handleSelectionCommand(key),
          onColor: (packed: number) => this.recolorSelection(packed),
          onArrange: (layer: number) => this.controller.ArrangeSelection(layer)
        }).position({ x: this.selectionToolbarX, y: this.selectionToolbarY })
          .transition(overlayTransition(this.isMotionReduced()))
      }

      if (this.cursorVisible && (this.settings.canvas.isShowCursor || this.controller.Tool === InkTool.Eraser)) {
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
              this.PenOffsetRow(t('app.calibration.horizontalOffset'), this.penOffsetX, (value: number) => {
                this.penOffsetX = normalizePenOffset(value);
                this.persistUiPrefs();
              })
              this.PenOffsetRow(t('app.calibration.verticalOffset'), this.penOffsetY, (value: number) => {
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

      if (!this.mobileWorkspace() && this.mode === 'courseware' && !this.presentationFullscreen && this.settings.behavior.isShowBottomPPTNavigationPanel) {
        Stack({ alignContent: Alignment.Bottom }) {
          Row({ space: 12 }) {
            Text(t('app.courseware.previousPage'))
              .fontSize(14)
              .fontColor(Color.White)
              .padding(8)
              .backgroundColor('#99000000')
              .borderRadius(6)
              .onClick(() => {
                this.showCoursewarePage(this.coursewareIndex - 1);
              })
            if (this.settings.behavior.isShowPPTNavigationBottom) {
              Text((this.coursewareIndex + 1) + ' / ' + this.coursewareCount)
                .fontSize(14)
                .fontColor(Color.White)
                .padding(8)
                .backgroundColor('#99000000')
                .borderRadius(6)
            }
            Text(t('app.courseware.nextPage'))
              .fontSize(14)
              .fontColor(Color.White)
              .padding(8)
              .backgroundColor('#99000000')
              .borderRadius(6)
              .onClick(() => {
                void this.advancePresentation();
              })
            Button(t('app.courseware.assistant'), { type: ButtonType.Normal })
              .fontSize(14)
              .backgroundColor('#E6242833')
              .onClick(() => this.explainCoursewarePage())
          }
          .margin({ bottom: 170 })
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (!this.mobileWorkspace() && this.mode === 'courseware' && !this.presentationFullscreen && is2in1()) {
        Text(this.coursewareName)
          .position({ x: 12, y: this.settings.behavior.isShowBottomPPTNavigationPanel ? 12 : 52 })
          .constraintSize({ maxWidth: '50%' })
          .maxLines(1).textOverflow({ overflow: TextOverflow.Ellipsis })
          .fontSize(12).fontColor(Color.White).padding({ left: 10, right: 10, top: 6, bottom: 6 })
          .backgroundColor('#99000000').borderRadius(6)
          .hitTestBehavior(HitTestMode.None)
      }

      if (!this.mobileWorkspace() && this.mode === 'courseware' && !this.presentationFullscreen && !this.settings.behavior.isShowBottomPPTNavigationPanel) {
        Button(t('app.courseware.assistant'), { type: ButtonType.Normal })
          .position({ x: 12, y: 12 }).backgroundColor('#E6242833')
          .onClick(() => this.explainCoursewarePage())
      }

      if (this.coursewarePasswordOpen) {
        Stack({ alignContent: Alignment.Center }) {
          Row() {}.width('100%').height('100%').backgroundColor('#66000000').hitTestBehavior(HitTestMode.Block)
          Column({ space: 12 }) {
            Text(t('app.pdf.openEncrypted')).fontSize(20).fontWeight(FontWeight.Medium)
            TextInput({ placeholder: t('app.pdf.password'), text: this.coursewarePassword })
              .type(InputType.Password)
              .onChange((value: string) => { this.coursewarePassword = value; })
            if (this.coursewarePasswordError) Text(t('app.pdf.passwordIncorrect')).fontColor('#FFD13A3A')
            Row({ space: 10 }) {
              Button(t('dialogs.common.cancel')).onClick(() => this.cancelCoursewarePassword())
              Button(t('dialogs.common.open')).onClick(() => { void this.unlockCoursewarePdf(); })
            }
          }
          .width('90%').constraintSize({ maxWidth: 360 }).padding(20)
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

      if (!this.mobileWorkspace() && this.mode === 'courseware' && !this.presentationFullscreen && this.settings.behavior.isShowSidePPTNavigationPanel) {
        Stack({ alignContent: Alignment.Start }) {
          Column({ space: 8 }) {
            Text('▲')
              .fontSize(20).fontColor(Color.White).padding(10).backgroundColor('#99000000').borderRadius(6)
              .onClick(() => { this.showCoursewarePage(this.coursewareIndex - 1); })
            if (this.settings.behavior.isShowPPTNavigationSides) {
              Text((this.coursewareIndex + 1) + '/' + this.coursewareCount)
                .fontSize(12).fontColor(Color.White).padding(6).backgroundColor('#99000000').borderRadius(6)
            }
            Text('▼')
              .fontSize(20).fontColor(Color.White).padding(10).backgroundColor('#99000000').borderRadius(6)
              .onClick(() => { void this.advancePresentation(); })
          }
          .margin({ left: 12 })
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.paletteOpen) {
        Stack({ alignContent: Alignment.Bottom }) {
          PenPalette({
            highlighter: this.paletteHighlighter,
            dark: this.dark,
            lightColorScheme: !this.dark,
            availableHeight: this.windowHeight - this.floatingBarMenuBottomInset() - 12,
            widthMenu: this.paletteHighlighter && typeof this.settings.canvas.highlighterWidth === 'number'
              ? this.settings.canvas.highlighterWidth * 2
              : (!this.paletteHighlighter && this.taperIndex === 7 ? this.settings.canvas.InkWashWidth : this.widthMenu),
            alpha: this.alpha,
            taperIndex: this.taperIndex,
            currentPacked: this.currentPacked,
            uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
            materialBlur: this.blurEnabled,
            showNibToggler: this.settings.appearance.isEnableDisPlayNibModeToggler,
            penNib: this.settings.canvas.penNib,
            onColor: (packed: number) => {
              if (this.paletteHighlighter) this.settings.canvas.highlighterColor = packed;
              else this.settings.canvas.penColor = packed;
              this.applyInkColor();
              this.touchSettings();
              this.paletteOpen = false;
            },
            onWidth: (stored: number) => {
              if (this.paletteHighlighter) {
                // 荧光笔独立宽度（canvas.highlighterWidth，null=跟随笔宽；菜单上限 120）。
                this.settings.canvas.highlighterWidth = Math.min(stored, 60);
              } else if (this.taperIndex === 7) {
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
              // kind 为 TaperKind；taperIndex 持久化菜单索引（ToPenStyle 反向映射）。
              this.taperIndex = toPenStyle(kind as TaperKind);
              this.controller.CurrentAttributes.TaperKind = kind;
              this.persistSettings();
            },
            onToggleScheme: () => {
              this.dark = !this.dark;
              this.settings.appearance.theme = this.dark ? 2 : 1;
              this.persistSettings();
            },
            onNib: (nib: number) => {
              this.settings.canvas.penNib = nib;
              this.controller.CurrentAttributes.Nib = nib === 1 ? PenNib.Ellipse45 : PenNib.Round;
              this.persistSettings();
            },
            onClose: () => {
              this.paletteOpen = false;
            }
          })
            .margin({ bottom: this.floatingBarMenuBottomInset() })
            .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.shapeOpen) {
        Stack({ alignContent: Alignment.Bottom }) {
          ShapePicker({
            dark: this.dark,
            selectedKind: this.selectedShape,
            uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
            materialBlur: this.blurEnabled,
            onClose: () => { this.shapeOpen = false; },
            onSelect: (kind: number, longPress: boolean) => {
              this.selectedShape = kind;
              this.controller.SelectShape(kind as ShapeKind, longPress);
              if (!longPress) {
                this.shapeOpen = false;
                this.selectedId = 'shapes';
              }
            }
          })
            .margin({ bottom: this.floatingBarMenuBottomInset() })
            .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%')
        .height('100%')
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
          Column({ space: 12 }) {
            Text(this.yesNoMessage).fontSize(16).fontColor(this.dark ? Color.White : Color.Black)
            Row({ space: 12 }) {
              Text(t('dialogs.confirm.yes')).fontSize(14).fontColor(Color.White).padding(10)
                .backgroundColor('#FF0067C0').borderRadius(6)
                .onClick(() => { this.yesNoOpen = false; this.handleAction(this.pendingYesNo); })
              Text(t('dialogs.confirm.no')).fontSize(14).fontColor(Color.White).padding(10)
                .backgroundColor('#666666').borderRadius(6)
                .onClick(() => { this.yesNoOpen = false; this.pendingYesNo = ''; })
            }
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
        Stack({ alignContent: Alignment.Bottom }) {
          Scroll() {
            Column({ space: 8 }) {
              this.ToolSection(t('app.menu.section.courseware'))
              this.ToolEntry(t('app.menu.openCourseware'), 'courseware')
              this.ToolEntry(t('app.menu.openInOffice'), 'pptWps')
              this.ToolEntry(t('app.module.library'), 'boardLibrary')
              if (this.boardOpen) {
                this.ToolSection(t('app.menu.section.boardFiles'))
                this.ToolEntry(t('app.menu.openPage'), 'openBoardPage')
                this.ToolEntry(t('app.board.openBoard.title'), 'openBoard')
                this.ToolEntry(t('app.menu.savePage'), 'saveBoardPage')
                this.ToolEntry(t('app.menu.saveBoard'), 'saveBoard')
              }
              if (this.mode === 'courseware') {
                this.ToolEntry(t('app.menu.saveAnnotatedPdf'), 'saveAnnotatedPdf')
                this.ToolEntry(this.coursewareKind === 'pdf' ? t('app.menu.pdfOrganizer') :
                  t('modules.pdf.toolbar.importToBoard'), 'pdfOrganizer')
              }
              this.ToolSection(t('app.menu.section.ai'))
              this.ToolEntry(t('app.menu.aiCapture'), 'aiCapture')
              this.ToolEntry(t('app.menu.aiCaptureFormula'), 'aiCaptureFormula')
              this.ToolEntry(t('app.menu.aiNotes'), 'aiNotes')
              this.ToolEntry(t('app.menu.aiLibrary'), 'aiLibrary')
              this.ToolEntry(t('app.menu.aiSnap'), 'aiSnap')
              this.ToolEntry(t('app.menu.formulaPlot'), 'formulaPlot')
              this.ToolSection(t('app.menu.section.board'))
              this.ToolEntry(t('app.menu.laser'), 'laser')
              if (this.boardOpen) {
                this.ToolEntry(this.sideBoardOpen ? t('app.menu.backToMainBoard') : t('app.menu.editSideBoard'), 'boardSide')
                this.ToolEntry(t('app.menu.boardNavigator'), 'boardNavigator')
                this.ToolEntry(t('board.aiCard.latexLabel'), 'boardFormula')
                this.ToolEntry(t('app.construction.title'), 'geometryConstruction')
                this.ToolEntry(t('app.inkCast.title'), 'inkCast')
                this.ToolEntry(t('app.menu.saveUink'), 'saveUink')
              }
              this.ToolEntry(t('app.module.cloudSync'), 'boardCloud')
              this.ToolEntry(t('app.menu.paperScan'), 'paperScan')
              this.ToolSection(t('app.menu.section.desktop'))
              if (is2in1()) {
                this.ToolEntry(t('app.menu.detachDesktopToolbar'), 'detachDesktopToolbar')
                this.ToolEntry(t('app.menu.desktopScreenCapture'), 'desktopScreenCapture')
                this.ToolEntry(t('app.menu.followWindow'), 'follow')
                this.ToolEntry(t('settings.classroom.webAnnotation.title'), 'desktopWebAnnotation')
                this.ToolEntry(t('app.module.mcp'), 'desktopMcp')
              } else if (supportsTabletToolbar()) {
                this.ToolEntry(t('app.menu.detachFloatingToolbar'), 'detachDesktopToolbar')
              } else {
                this.ToolHint(t('app.menu.desktopOnly'))
              }
              this.ToolSection(t('app.menu.section.tools'))
              this.ToolEntry(t('app.module.toolProfiles'), 'toolPresets')
              this.ToolEntry(this.renderHudOpen ? t('app.menu.closeRenderDiagnostics') : t('app.menu.renderDiagnostics'), 'renderHud')
              this.ToolEntry(t('app.mobile.shareImage'), 'shareCanvas')
              this.ToolEntry(t('app.menu.screenshot'), 'screenshot')
              this.ToolEntry('Desmos', 'desmos')
              this.ToolEntry(t('app.menu.countdown'), 'countdown')
              this.ToolEntry(t('app.lottery.title'), 'lottery')
              this.ToolEntry(t('app.classroom.scoreboard'), 'scoreboard')
              this.ToolEntry(t('app.classroom.calculator'), 'calculator')
              this.ToolEntry(t('app.menu.replay'), 'replay')
              this.ToolSection(t('app.menu.section.app'))
              this.ToolEntry(t('settings.common.checkUpdate'), 'update')
              this.ToolEntry(t('settings.about.changelog.title'), 'changelog')
              this.ToolEntry(t('settings.extensions.settings'), 'settings')
              this.ToolEntry(t('app.menu.guide'), 'guide')
              this.ToolEntry(t('app.menu.close'), 'closeTools')
            }
            .padding({ left: 10, right: 10, top: 10, bottom: 12 })
          }
          .width(this.fullLayout() ? 300 : 286)
          .constraintSize({ maxHeight: Math.max(48, this.windowHeight - this.floatingBarMenuBottomInset() - 12) })
          .backgroundColor(panelBackground(this.dark, this.blurEnabled))
          .backgroundBlurStyle(panelBlurStyle(this.blurEnabled))
          .borderRadius(8)
          .margin({ bottom: this.floatingBarMenuBottomInset() })
          .transition(overlayTransition(this.isMotionReduced()))
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (!this.pdfOrganizerOpen && this.pdfImportProgress.length > 0 && this.mode === 'courseware') {
        Stack({ alignContent: Alignment.Center }) {
          Row({ space: 8 }) {
            LoadingProgress().width(24).height(24)
            Text(this.pdfImportProgress).layoutWeight(1).fontColor(this.dark ? Color.White : Color.Black)
            Button(t('dialogs.common.cancel')).onClick(() => { this.pdfImportCancelled = true; })
          }.padding(12).width('92%').constraintSize({ maxWidth: 420 }).borderRadius(12)
            .backgroundColor(panelBackground(this.dark, false))
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(40).onClick(() => {})
      }

      if (this.pdfOrganizerOpen && this.mode === 'courseware') {
        Stack({ alignContent: Alignment.Center }) {
          PdfOrganizerPanel({
            dark: this.dark, useIconFont: this.iconFontReady, desktop: is2in1(),
            count: this.coursewareCount, busy: this.pdfExportBusy,
            office: this.coursewareKind !== 'pdf', shortWindow: this.windowHeight < 480,
            current: this.coursewareIndex, progress: this.pdfImportProgress,
            onImport: (pages: number[], rotations: number[]) => { void this.importPdfPages(pages, rotations); },
            onCancelImport: () => { this.pdfImportCancelled = true; },
            loadThumbnail: (index: number) => this.loadPdfThumbnail(index),
            loadOutline: () => this.pdfSource.outline(),
            onNavigate: (index: number) => { this.pdfOrganizerOpen = false; void this.showCoursewarePage(index); },
            onExport: (order: number[], rotations: number[]) => this.saveAnnotatedCoursewarePdf(order, rotations),
            onClose: () => { this.pdfOrganizerOpen = false; }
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
          BoardLibraryPanel({
            dark: this.dark, desktop: is2in1(), busy: this.libraryBusy, files: this.libraryFiles,
            snapshots: this.librarySnapshots,
            onClose: () => { this.libraryOpen = false; },
            onOpen: (name: string) => this.openLibraryBoard(name),
            onRestore: (name: string) => this.restoreBoardSnapshot(name),
            onCheckpoint: () => this.checkpointBoard(),
            onSave: (name: string) => this.addLibraryBoard(name),
            onImport: () => { this.libraryOpen = false; this.loadBoard(); }
          })
        }.width('100%').height('100%').backgroundColor('#33000000').zIndex(20).onClick(() => {})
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
            viewHeight: this.windowHeight, foreground: this.inkCastForeground,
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
        }.width('100%').height('100%').backgroundColor('#55000000').zIndex(24).onClick(() => {})
      }

      if (is2in1() && this.webAnnotationOpen) {
        WebAnnotationPanel({ onClose: () => { this.webAnnotationOpen = false; } })
          .zIndex(30).hitTestBehavior(HitTestMode.Default)
      }

      if (this.selectedId === 'select' && !this.boardOpen) {
        MagicLassoEntry({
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

      if (!this.mobileWorkspace() && !this.boardOpen && (!this.desktopToolbarOpen || (is2in1() && this.desktopMainVisible))) {
        Stack({ alignContent: Alignment.Bottom }) {
          FloatingBar({
          dark: this.dark,
          showLabels: this.settings.appearance.isEnableDisPlayFloatBarText,
          uiScale: this.settings.appearance.enableViewboxFloatingBarScaleTransform / 100,
          selectedId: this.selectedId,
          folded: this.collapsed,
          pptActive: this.pptActive,
          materialBlur: this.blurEnabled && this.glassEnabled,
          glassIntensity: this.glassIntensity,
          availableWidth: this.windowWidth,
          symbolIcons: this.symbolIcons,
          useIconFont: this.iconFontReady,
          reduceMotion: this.isMotionReduced(),
          showEraserButton: this.settings.appearance.isShowEraserButton,
          showHideControlButton: this.settings.appearance.isShowHideControlButton,
          showLRSwitchButton: this.settings.appearance.isShowLRSwitchButton,
          showExitButton: this.settings.appearance.isShowExitButton,
          showFingerToggle: this.settings.appearance.isShowModeFingerToggleSwitch,
          colorfulBackground: this.settings.appearance.isColorfulViewboxFloatingBar,
          transparentButtons: this.settings.appearance.isTransparentButtonBackground,
          onAction: (id: string) => {
            this.handleAction(id);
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
            // 拖拽位置完全由 translate（barDrag）表达；不再额外钳制，
            // 否则 onAreaChange 的位置与 translate 叠加会导致第二次拖动跳位。
            void 0;
          }
        })
          .margin({ bottom: this.settings.appearance.floatingBarBottomMargin })
          .translate({ x: this.barDragX, y: this.barDragY })
          .onAreaChange((oldValue: Area, newValue: Area) => {
            this.barFrameX = Number(newValue.position.x);
            this.barFrameY = Number(newValue.position.y);
            this.barFrameW = Number(newValue.width);
            this.barFrameH = Number(newValue.height);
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
          renderer: this.officeSource, gallery: $scanGallery, back: this.scanBack, inBackground: this.scanBackground,
          allowAutomatic: !this.desktopToolbarOpen && !this.desktopToolbarStarting && !this.countdownPiPActive,
          onClose: () => { this.scanOpen = false; },
          onInsert: (pages: ScanPreview[], asPages: boolean) => this.insertPaperScans(pages, asPages)
        }).zIndex(1000)
      }

      if (this.assistantOpen) {
        AssistantCard({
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

      if (this.mobileWorkspace() && !this.presentationFullscreen && !this.desktopToolbarOpen && !this.yesNoOpen &&
        !this.assistantOpen && !this.assistantLibraryOpen && !this.assistantPicture.length) {
        PhoneWorkspace({
          dark: this.dark, useIconFont: this.iconFontReady, widthVp: this.windowWidth, heightVp: this.windowHeight,
          folded: this.collapsed, selected: this.selectedId, mode: this.mode, kind: this.coursewareKind,
          singleCover: this.pdfSingleCover, wideGutter: this.pdfWideGutter,
          sheet: this.mobileSheet, searchOpen: this.pdfSearchOpen, reading: this.pdfReadingMode,
          busy: this.coursewareBusy || this.pdfExportBusy || this.shareBusy, sideBoard: this.sideBoardOpen,
          page: this.boardOpen ? this.boardIndex : this.coursewareIndex,
          count: this.boardOpen ? this.boardPageCount : this.coursewareCount,
          layer: this.activeInkLayer, layerCount: this.inkLayerCount,
          nextAnimation: this.pptStage < this.pptStages, hasNotes: this.officeNotes.length > 0,
          hasMedia: this.pptMedia.length > 0, selectedInk: '#' + (this.currentPacked >>> 0).toString(16).padStart(8, '0'),
          hasSelection: this.selectionToolbarOpen,
          onCommand: (id: string) => this.handleMobileCommand(id)
        }).zIndex(this.mobileSheet ? 19 : 0)
      } else if (this.boardOpen && !this.mobileWorkspace()) {
        Stack({ alignContent: Alignment.Bottom }) {
          BoardDock({
            dark: this.dark,
            useIconFont: this.iconFontReady,
            tablet: isTablet() || this.windowWidth < 960,
            desktop: is2in1() && this.windowWidth >= 960,
            uiScale: this.settings.appearance.enableViewboxBlackBoardScaleTransform / 100,
            zoom: this.boardZoom(),
            pageIndex: this.boardIndex,
            pageCount: this.boardPageCount,
            boardBackground: this.boardBackground,
            selectedId: this.selectedId,
            materialBlur: this.blurEnabled && this.glassEnabled,
            glassIntensity: this.glassIntensity,
            onCommand: (id: string) => {
              this.handleBoardCommand(id);
            }
          })
            .margin({ bottom: 16 })
          this.BoardLayerSwitcher()
        }
        .width('100%')
        .height('100%')
        .hitTestBehavior(HitTestMode.Transparent)
      }

      if (this.boardOpen && this.boardNavigatorOpen) {
        Stack({ alignContent: Alignment.TopEnd }) {
          BoardNavigator({
            dark: this.dark,
            mapWidth: Math.min(isTablet() ? 292 : 268, Math.max(220, this.windowWidth - 24)),
            mapHeight: Math.min(isTablet() ? 170 : 156, Math.max(120, this.windowHeight * 0.3)),
            model: this.boardNavigator,
            onNavigate: (x: number, y: number) => this.navigateBoardTo(x, y),
            onZoom: (factor: number) => this.zoomBoard(factor),
            onFitContent: () => this.fitBoardContent(),
            onResetView: () => this.resetBoardView(),
            onClose: () => { this.boardNavigatorOpen = false; }
          }).margin(12)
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
      this.windowWidth = nextWidth;
      this.windowHeight = nextHeight;
      if (!this.mobileWorkspace()) this.mobileSheet = '';
      this.updateCoursewareTransform();
      if (sizeChanged && this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
      // F3：对齐 C# InkSurface.OnDraw 的 ViewCenter 语义，在视口尺寸变化（onAreaChange）时按半尺寸刷新
      // （vp，与触摸手势同单位）；C# 为每帧刷新，此处事件驱动在默认 1920×1080vp 视口下与旧值逐位相等。
      // 布局尚未给出有效尺寸时保留控制器默认 960×540。
      if (this.windowWidth > 0 && this.windowHeight > 0) {
        this.controller.ViewCenter.X = this.windowWidth / 2;
        this.controller.ViewCenter.Y = this.windowHeight / 2;
      }
      // 同尺寸回调跳过 resize+refresh，避免无谓的全量重绘。
      if (this.renderer !== null && sizeChanged) {
        this.renderer.resize(this.windowWidth, this.windowHeight);
        this.refreshScene();
      }
      if (this.boardOpen && this.hasBoardGrid()) {
        this.drawBoardGrid();
      }
      // 旋转 / 折叠屏 / 自由多窗改变尺寸后，让拖动过的工具栏回到默认位置，
      // 避免旧位移在新窗口形态下越界（比按旧坐标钳制更可预测）。
      setTimeout(() => {
        this.barDragX = 0;
        this.barDragY = 0;
        this.barDragBaseX = 0;
        this.barDragBaseY = 0;
      }, 80);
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
        Text('✦')
          .fontSize(12)
          .fontColor('#FF0067C0')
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

  private floatingBarMenuBottomInset(): number {
    if (this.mobileWorkspace()) return this.windowHeight < 480 && this.windowWidth > this.windowHeight ? 8 : 80;
    const barInset = this.settings.appearance.floatingBarBottomMargin + this.barFrameH - this.barDragY + 8;
    return Math.max(8, Math.min(barInset, this.windowHeight * 0.5));
  }

  @Builder
  ToolEntry(label: string, id: string) {
    Row({ space: 8 }) {
      IconGlyph({
        symbol: symbolForTool(id),
        fallback: label.substring(0, 1),
        size: 16,
        color: this.dark ? Color.White : Color.Black,
        enabled: this.symbolIcons,
        fluentCodepoint: fluentCodepointForTool(id),
        regular: this.settings.appearance.isIconRegularStyle,
        useIconFont: this.iconFontReady
      })
      Text(label)
        .fontSize(14)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
        .textAlign(TextAlign.Center)
    }
    .width('100%')
    .height(44)
    .padding({ left: 10, right: 10, top: 8, bottom: 8 })
    .borderRadius(8)
    .backgroundColor(this.dark ? '#12FFFFFF' : '#08000000')
    .hoverEffect(HoverEffect.Highlight)
    .onClick(() => {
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

  @Builder
  ToolHint(text: string) {
    Text(text)
      .fontSize(12)
      .fontColor(this.dark ? '#88FFFFFF' : '#77000000')
      .padding({ left: 10, right: 10, top: 4, bottom: 4 })
  }

  private selectSettingsPage(page: SettingsPage): void {
    if (this.settingsCategoryOpen || this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH) {
      this.settingsScroller.scrollEdge(Edge.Top);
    }
    if (page === SettingsPage.Storage) this.refreshStorageCounts();
    this.settingsPage = page;
    this.settingsCategoryOpen = true;
    this.settingsQuery = '';
  }

  private closeSettingsPage(): void {
    if (this.windowWidth < SETTINGS_WIDE_MIN_WIDTH && this.settingsCategoryOpen) {
      this.settingsCategoryOpen = false;
    } else {
      this.settingsOpen = false;
    }
  }

  onPageHide(): void {
    this.inkCastForeground.setVisible(false);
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
    this.inkCastForeground.setVisible(true);
    this.scanBackground = false;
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
      this.controller.PreviewStrokes !== null || this.controller.MarqueeBounds !== null ||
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
    if (!this.canReceiveDocument() || this.writingInProgress() || (!explicit && this.workspaceHasContent())) return;
    this.incomingCourseware = '';
    if (this.desktopToolbarOpen) desktopToolbar.close();
    this.mobileSheet = '';
    this.boardNavigatorOpen = false;
    void this.openCourseware(false, incoming);
  }

  onBackPress(): boolean {
    if (this.incomingCourseware && this.canReceiveDocument()) { this.incomingCourseware = ''; return true; }
    if (this.assistantPicture) { this.dismissAssistantPicture(false); return true; }
    if (this.assistantAttachBusy) { this.abortAssistantStream(); return true; }
    if (this.pdfImportProgress.length > 0) {
      this.pdfImportCancelled = true;
      return true;
    }
    if (this.mobileSheet) { this.mobileSheet = ''; return true; }
    if (this.inkCastPanelOpen) {
      this.inkCastForeground.stop();
      this.inkCastPanelOpen = false;
      return true;
    }
    if (this.classroomPanel.length > 0) { this.classroomPanel = ''; return true; }
    if (this.lotteryOpen) { this.closeLottery(); return true; }
    if (this.constructionOpen) { if (!this.coursewareBusy) this.constructionOpen = false; return true; }
    if (this.formulaOpen) { this.closeFormulaEditor(); return true; }
    if (this.plotOpen) { this.plotOpen = false; return true; }
    if (this.yesNoOpen) { this.yesNoOpen = false; this.pendingYesNo = ''; return true; }
    if (this.toolsOpen) { this.toolsOpen = false; return true; }
    if (this.paletteOpen || this.shapeOpen) { this.paletteOpen = false; this.shapeOpen = false; return true; }
    if (this.boardNavigatorOpen) { this.boardNavigatorOpen = false; return true; }
    if (this.pptMediaListOpen) { this.pptMediaListOpen = false; return true; }
    if (this.pptMediaPath.length) { this.closePresentationMedia(); return true; }
    if (this.officeNotesOpen) { this.officeNotesOpen = false; return true; }
    if (this.coursewarePasswordOpen) {
      if (!this.coursewareBusy) this.cancelCoursewarePassword();
      return true;
    }
    if (this.scanOpen) {
      this.scanBack++;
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
      if (this.pdfImportProgress) this.pdfImportCancelled = true;
      else if (!this.pdfExportBusy) this.pdfOrganizerOpen = false;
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
    if (this.presentationFullscreen) {
      void this.togglePresentationFullscreen();
      return true;
    }
    if (this.mode !== 'courseware') return false;
    this.exitCourseware();
    return true;
  }

  @Builder
  SettingsSidebar() {
    Column({ space: 6 }) {
      TextInput({ placeholder: t('settings.search.placeholder'), text: this.settingsQuery })
        .fontSize(14)
        .height(40)
        .fontColor(this.dark ? Color.White : '#1B1B1B')
        .placeholderColor(this.dark ? '#BFFFFFFF' : '#99000000')
        .backgroundColor(this.dark ? '#20FFFFFF' : '#FFFFFFFF')
        .borderRadius(6)
        .accessibilityText(t('settings.search.placeholder'))
        .onChange((value: string) => { this.settingsQuery = value; })
      Column() {
        SettingsNavigation({ page: this.settingsPage, query: this.settingsQuery, dark: this.dark,
          useIconFont: this.iconFontReady, regular: this.settings.appearance.isIconRegularStyle,
          onSelect: (page: SettingsPage) => this.selectSettingsPage(page) })
      }
      .layoutWeight(1)
    }
    .height('100%')
    .padding({ left: 10, right: 10, top: 10 })
  }

  @Builder
  SettingsContent() {
    Scroll(this.settingsScroller) {
      Column({ space: 5 }) {
        Text(settingsPageTitle(this.settingsPage))
          .fontSize(24)
          .fontWeight(FontWeight.Medium)
          .fontColor(this.dark ? Color.White : '#1B1B1B')
          .margin({ bottom: 6 })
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
      }
      .width('100%')
      .constraintSize({ maxWidth: 780 })
      .padding({ left: 18, right: 18, top: 16, bottom: 20 })
      .alignItems(HorizontalAlign.Start)
    }
    .width('100%')
    .height('100%')
    .align(Alignment.Top)
    .scrollBar(BarState.Auto)
  }

  @Builder
  SettingsWorkspace() {
    Column() {
      Row({ space: 8 }) {
        if (this.windowWidth < SETTINGS_WIDE_MIN_WIDTH && this.settingsCategoryOpen) {
          Button('‹', { type: ButtonType.Normal })
            .width(42).height(42).padding(0).fontSize(24)
            .fontColor(this.dark ? Color.White : '#1B1B1B')
            .backgroundColor(Color.Transparent)
            .accessibilityText(t('app.settings.backToCategories'))
            .onClick(() => this.closeSettingsPage())
        }
        Text(t('settings.window.title'))
          .fontSize(16)
          .fontWeight(FontWeight.Medium)
          .fontColor(this.dark ? Color.White : '#1B1B1B')
          .layoutWeight(1)
          .accessibilityText(t('settings.window.title'))
        Button('×', { type: ButtonType.Normal })
          .width(42).height(42).padding(0).fontSize(23)
          .fontColor(this.dark ? Color.White : '#1B1B1B')
          .backgroundColor(Color.Transparent)
          .accessibilityText(t('app.settings.close'))
          .onClick(() => { this.settingsOpen = false; })
      }
      .width('100%')
      .padding({ left: 12, right: 8, top: 4, bottom: 4 })
      Divider().color(this.dark ? '#22FFFFFF' : '#18000000')
      Row() {
        if (this.windowWidth >= SETTINGS_WIDE_MIN_WIDTH) {
          Column() { this.SettingsSidebar() }
            .width(224)
            .height('100%')
            .backgroundColor(this.dark ? '#FF20242A' : '#FFE8EDF5')
          Column() { this.SettingsContent() }.layoutWeight(1).height('100%')
        } else if (this.settingsCategoryOpen) {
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
    .backgroundColor(this.dark ? '#FF272A31' : '#FFF4F6FA')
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
  SettingToggle(label: string, isOn: boolean, onChanged: (value: boolean) => void) {
    Row({ space: 12 }) {
      Text(label)
        .fontSize(14)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
      Toggle({ type: ToggleType.Switch, isOn: isOn })
        .accessibilityText(label)
        .onChange((value: boolean) => {
          onChanged(value);
        })
    }
    .width('100%')
    .constraintSize({ minHeight: 50 })
    .padding({ left: 12, right: 12, top: 4, bottom: 4 })
    .borderRadius(6)
    .backgroundColor(this.dark ? '#FF30343C' : '#FFFFFFFF')
  }

  @Builder
  PenOffsetRow(label: string, value: number, onChanged: (value: number) => void) {
    Row({ space: 6 }) {
      Text(label)
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
      Button('−', { type: ButtonType.Normal })
        .width(44).height(44)
        .accessibilityText(t('app.settings.decrease', label))
        .enabled(value > -PEN_OFFSET_LIMIT)
        .onClick(() => { onChanged(value - 0.5); })
      Text(value.toFixed(1))
        .width(38)
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
        .textAlign(TextAlign.Center)
      Button('+', { type: ButtonType.Normal })
        .width(44).height(44)
        .accessibilityText(t('app.settings.increase', label))
        .enabled(value < PEN_OFFSET_LIMIT)
        .onClick(() => { onChanged(value + 0.5); })
    }
    .width(240)
  }

  @Builder
  SettingSlider(label: string, value: number, min: number, max: number, step: number,
    onChanged: (value: number) => void) {
    Column({ space: 2 }) {
      Text(label + '：' + (step < 1 ? value.toFixed(2) : Math.round(value).toString()))
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
      Slider({ value: value, min: min, max: max, step: step })
        .width('100%')
        .accessibilityText(label)
        .onChange((v: number, mode: SliderChangeMode) => {
          if (mode === SliderChangeMode.End || mode === SliderChangeMode.Click) onChanged(v);
        })
    }
    .width('100%')
    .alignItems(HorizontalAlign.Start)
    .padding({ left: 12, right: 12, top: 8 })
    .borderRadius(6)
    .backgroundColor(this.dark ? '#FF30343C' : '#FFFFFFFF')
  }

  @Builder
  SettingOptions(label: string, options: string[], selected: number, onPick: (index: number) => void) {
    Column({ space: 4 }) {
      Text(label)
        .fontSize(14)
        .fontColor(this.dark ? Color.White : Color.Black)
      Flex({ wrap: FlexWrap.Wrap }) {
        ForEach(options, (option: string, index: number) => {
          Text(option)
            .fontSize(12)
            .fontColor(selected === index ? Color.White : (this.dark ? Color.White : Color.Black))
            .backgroundColor(selected === index ? '#FF0067C0' : (this.dark ? '#33FFFFFF' : '#1A000000'))
            .borderRadius(4)
            .padding({ left: 10, right: 10, top: 8, bottom: 8 })
            .constraintSize({ minHeight: 40 })
            .margin({ right: 6, bottom: 4 })
            .onClick(() => {
              onPick(index);
            })
        }, (option: string, index: number) => index.toString() + option)
      }
      .width('100%')
    }
    .width('100%')
    .alignItems(HorizontalAlign.Start)
  }

  @Builder
  SettingButton(label: string, buttonLabel: string, onTap: () => void, enabled: boolean = true) {
    Row({ space: 12 }) {
      Text(label)
        .fontSize(13)
        .fontColor(this.dark ? Color.White : Color.Black)
        .layoutWeight(1)
      Button(buttonLabel, { type: ButtonType.Normal })
        .fontSize(13)
        .fontColor(this.dark ? Color.White : '#002E59')
        .padding({ left: 10, right: 10 })
        .backgroundColor(this.dark ? '#FF42566D' : '#FFE4EDF9')
        .borderRadius(5)
        .enabled(enabled)
        .constraintSize({ minHeight: 36 })
        .onClick(() => {
          onTap();
        })
    }
    .width('100%')
    .constraintSize({ minHeight: 50 })
    .padding({ left: 12, right: 12, top: 4, bottom: 4 })
    .borderRadius(6)
    .backgroundColor(this.dark ? '#FF30343C' : '#FFFFFFFF')
  }

  @Builder
  SettingInfo(note: string) {
    Text(note)
      .fontSize(11)
      .fontColor(this.dark ? '#A8FFFFFF' : '#9E000000')
      .width('100%')
  }

  @Builder
  SettingsStartup() {
    this.SettingSection(t('settings.general.section.startup'))
    this.SettingToggle(t('settings.general.foldAtStartup.title'), this.settings.startup.isFoldAtStartup, (v: boolean) => {
      this.settings.startup.isFoldAtStartup = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.general.confirmExit.title'), this.settings.advanced.isSecondConfimeWhenShutdownApp, (v: boolean) => {
      this.settings.advanced.isSecondConfimeWhenShutdownApp = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.general.section.appManagement'))
    this.SettingButton(t('settings.general.resetRecommended.title'), t('dialogs.common.reset'), () => { void this.resetSettingsFromPanel(); })
    this.SettingButton(t('settings.general.endSession.title'), t('settings.general.exitSession.action'), () => {
      this.settingsOpen = false;
      this.requestExit();
    })
  }

  @Builder
  SettingsCanvas() {
    this.SettingSection(t('settings.canvas.section.board'))
    this.SettingToggle(t('settings.canvas.compress.title'), this.settings.canvas.isCompressPicturesUploaded, (v: boolean) => {
      this.settings.canvas.isCompressPicturesUploaded = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.writing.cursor.title'), this.settings.canvas.isShowCursor, (v: boolean) => {
      this.settings.canvas.isShowCursor = v;
      if (!v) {
        this.cursorVisible = false;
      }
      this.touchSettings();
    })
    this.SettingToggle(t('settings.canvas.hideInk.title'), this.settings.canvas.hideStrokeWhenSelecting, (v: boolean) => {
      this.settings.canvas.hideStrokeWhenSelecting = v;
      this.touchSettings();
      this.refreshScene();
    })
    this.SettingToggle(t('settings.canvas.smoothInk.title'), this.inkSmoothEnabled, (value: boolean) => {
      this.inkSmoothEnabled = value;
      this.persistUiPrefs();
      this.refreshScene();
    })
    this.SettingToggle(t('settings.canvas.whiteboard.title'), this.settings.canvas.usingWhiteboard, (v: boolean) => {
      this.settings.canvas.usingWhiteboard = v;
      this.board.Background = v ? BoardBackground.White : BoardBackground.Black;
      if (this.boardOpen) this.boardBackground = this.board.Background;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.canvas.autoClear.title'), this.settings.automation.isAutoClearWhenExitingWritingMode, (v: boolean) => {
      this.settings.automation.isAutoClearWhenExitingWritingMode = v;
      this.touchSettings();
    })
  }

  @Builder
  SettingsWriting() {
    this.SettingSection(t('settings.writing.section.pen'))
    this.SettingOptions(t('settings.writing.inkStyle.title'), [t('settings.inkOptions.style.tail'), t('settings.inkOptions.style.velocity'), t('settings.inkOptions.style.none'), t('settings.inkOptions.style.smooth'), t('settings.inkOptions.style.soft'), t('settings.inkOptions.style.natural'), t('settings.inkOptions.style.calligraphy'), t('settings.inkOptions.style.inkWash')],
      this.settings.canvas.inkStyle, (i: number) => {
        this.settings.canvas.inkStyle = i;
        this.taperIndex = i;
        this.controller.CurrentAttributes.TaperKind = toTaperKind(i);
        this.touchSettings();
      })
    this.SettingOptions(t('settings.writing.penNib.title'), [t('settings.inkOptions.nib.round'), t('settings.inkOptions.nib.ellipse')],
      this.settings.canvas.penNib, (i: number) => {
        this.settings.canvas.penNib = i;
        this.controller.CurrentAttributes.Nib = i;
        this.touchSettings();
      })
    this.SettingSlider(t('settings.writing.penWidth.title'), this.widthMenu, 1, 30, 1, (v: number) => {
      this.widthMenu = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.writing.hardwarePressure.title'), this.settings.canvas.UseHardwarePressure, (v: boolean) => {
      this.settings.canvas.UseHardwarePressure = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.writing.penTilt.title'), this.settings.canvas.UsePenTilt, (v: boolean) => {
      this.settings.canvas.UsePenTilt = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.writing.section.inkWash'))
    InkWashPreview({ brushWidth: this.settings.canvas.InkWashWidth, dryness: this.settings.canvas.InkWash.Dryness,
      angle: this.settings.canvas.InkWash.Angle, flatness: this.settings.canvas.InkWash.Flatness, dark: this.dark })
    this.SettingSlider(t('settings.writing.inkWashWidth.title'), this.settings.canvas.InkWashWidth, 1, 120, 1, (v: number) => {
      this.settings.canvas.InkWashWidth = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.writing.inkWashDryness.title'), this.settings.canvas.InkWash.Dryness * 100, 0, 100, 1, (v: number) => {
      this.settings.canvas.InkWash.Dryness = v / 100;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.writing.inkWashAngle.title'), this.settings.canvas.InkWash.Angle, -180, 180, 1, (v: number) => {
      this.settings.canvas.InkWash.Angle = v;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.writing.inkWashFlatness.title'), this.settings.canvas.InkWash.Flatness * 100, 0, 90, 1, (v: number) => {
      this.settings.canvas.InkWash.Flatness = v / 100;
      this.applyPenWidths();
      this.touchSettings();
    })
    this.SettingSection(t('settings.writing.section.highlighter'))
    this.SettingToggle(t('settings.writing.highlighterFollow.title'), typeof this.settings.canvas.highlighterWidth !== 'number', (v: boolean) => {
      this.settings.canvas.highlighterWidth = v ? null : this.widthMenu / 2;
      this.applyPenWidths();
      this.touchSettings();
    })
    if (typeof this.settings.canvas.highlighterWidth === 'number') {
      this.SettingSlider(t('settings.writing.highlighterWidth.title'), this.settings.canvas.highlighterWidth * 2, 1, 120, 1, (v: number) => {
        this.settings.canvas.highlighterWidth = v / 2;
        this.applyPenWidths();
        this.touchSettings();
      })
    }
    this.SettingSlider(t('settings.writing.highlighterOpacity.title'), this.alpha, 20, 240, 20, (v: number) => {
      this.alpha = v;
      this.controller.CurrentAttributes.HighlighterAlpha = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.writing.section.eraser'))
    this.SettingToggle(t('settings.writing.speedEraser.title'), this.settings.canvas.SpeedEraser === true, (v: boolean) => {
      this.settings.canvas.SpeedEraser = v;
      this.controller.SpeedEraserEnabled = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.writing.repairLift.title'), this.settings.canvas.RepairLiftHook === true, (v: boolean) => {
      this.settings.canvas.RepairLiftHook = v;
      this.controller.RepairLiftHook = v;
      this.touchSettings();
    })
    this.SettingOptions(t('settings.writing.eraserSize.title'), [t('settings.inkOptions.eraserSize.small'), t('settings.inkOptions.eraserSize.smaller'), t('settings.inkOptions.eraserSize.medium'), t('settings.inkOptions.eraserSize.larger'), t('settings.inkOptions.eraserSize.large')],
      this.settings.canvas.eraserSize, (i: number) => {
        this.settings.canvas.eraserSize = i;
        this.controller.EraserRadius = this.eraserRadiusForSize(i);
        this.touchSettings();
      })
    this.SettingOptions(t('settings.writing.eraserMode.title'), [t('settings.inkOptions.eraserMode.icon'), t('settings.inkOptions.eraserMode.area'), t('settings.inkOptions.eraserMode.stroke')],
      this.settings.canvas.eraserType, (i: number) => {
        this.settings.canvas.eraserType = i;
        if (this.controller.Tool === InkTool.Eraser) {
          this.applyEraserType();
        }
        this.touchSettings();
      })
  }

  @Builder
  SettingsGesture() {
    this.SettingSection(t('settings.touch.section.transform'))
    this.SettingToggle(t('settings.touch.penPriority.title'), this.settings.gesture.PenHasPriority, (v: boolean) => {
      this.settings.gesture.PenHasPriority = v;
      this.controller.Palm.PenHasPriority = v;
      this.touchSettings();
    })
    this.SettingOptions(t('settings.touch.palm.title'), [t('settings.touch.palm.eraseWhileWriting'), t('settings.touch.palm.globalLock'), t('settings.touch.palm.rejectOnly'), t('settings.touch.palm.off')],
      this.settings.gesture.PalmTouchMode ?? (this.settings.gesture.PalmErases ? PalmTouchMode.ExclusiveErase : PalmTouchMode.Reject),
      (i: number) => {
        this.settings.gesture.PalmTouchMode = i;
        this.settings.gesture.PalmErases = i === PalmTouchMode.ParallelErase || i === PalmTouchMode.ExclusiveErase;
        this.controller.PalmMode = i;
        this.controller.PalmErases = this.settings.gesture.PalmErases;
        this.touchSettings();
      })
    this.SettingToggle(t('settings.touch.reconnect.title'), this.settings.gesture.ReconnectTouch === true, (v: boolean) => {
      this.controller.FlushTouchLift();
      this.settings.gesture.ReconnectTouch = v;
      this.controller.ReconnectTouchEnabled = v;
      this.touchSettings();
    })
    this.SettingOptions(t('settings.touch.transformCenter.title'), [t('settings.touch.transformCenter.canvas'), t('settings.touch.transformCenter.content'), t('settings.touch.transformCenter.gesture')],
      this.settings.gesture.matrixTransformCenterPoint, (i: number) => {
        this.settings.gesture.matrixTransformCenterPoint = i;
        this.controller.TransformCenterOption = i;
        this.touchSettings();
      })
    this.SettingToggle(t('settings.touch.autoTwoFinger.title'), this.settings.gesture.AutoSwitchTwoFingerGesture, (v: boolean) => {
      this.settings.gesture.AutoSwitchTwoFingerGesture = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.twoFingerRotateSelection.title'), this.settings.gesture.isEnableTwoFingerRotationOnSelection, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerRotationOnSelection = v;
      this.controller.GesturesTargetSelection = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.multiTouch.title'), this.settings.gesture.isEnableMultiTouchMode, (v: boolean) => {
      this.settings.gesture.isEnableMultiTouchMode = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingInfo(t('settings.touch.multiTouch.note'))
    this.SettingSection(t('settings.touch.section.twoFinger'))
    this.SettingToggle(t('settings.touch.twoFingerZoom.title'), this.settings.gesture.isEnableTwoFingerZoom, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerZoom = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.twoFingerTranslate.title'), this.settings.gesture.isEnableTwoFingerTranslate, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerTranslate = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.twoFingerRotate.title'), this.settings.gesture.isEnableTwoFingerRotation, (v: boolean) => {
      this.settings.gesture.isEnableTwoFingerRotation = v;
      this.applyGestures();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.stylusGesture.title'), this.settings.gesture.isEnableStylusGesture, (v: boolean) => {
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
    this.SettingToggle(t('settings.canvas.inkToShape.title'), this.settings.inkToShape.isInkToShapeEnabled, (v: boolean) => {
      this.settings.inkToShape.isInkToShapeEnabled = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.canvas.holdDelay.title'), this.settings.inkToShape.HoldMilliseconds, 300, 1500, 50, (v: number) => {
      this.settings.inkToShape.HoldMilliseconds = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.canvas.roundShapes.title'), this.settings.inkToShape.RecognizeRoundShapes, (v: boolean) => {
      this.settings.inkToShape.RecognizeRoundShapes = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.canvas.polygons.title'), this.settings.inkToShape.RecognizePolygons, (v: boolean) => {
      this.settings.inkToShape.RecognizePolygons = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    this.SettingSection(t('settings.canvas.section.autoAlign'))
    this.SettingToggle(t('settings.canvas.autoAlign.title'), this.settings.inkToShape.AutoAlign, (v: boolean) => {
      this.settings.inkToShape.AutoAlign = v;
      this.applyRecognitionSettings();
      this.touchSettings();
    })
    if (this.settings.inkToShape.AutoAlign) {
      this.SettingSlider(t('settings.canvas.alignAngle.title'), this.settings.inkToShape.AlignmentAngle, 1, 12, 1, (v: number) => {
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
    this.SettingOptions(t('settings.appearance.language.title'), this.languageOptionLabels(),
      this.languageOptionIndex(), (i: number) => { this.pickLanguage(i); })
    this.SettingInfo(t('settings.appearance.language.note'))
    this.SettingSection(t('settings.appearance.section.theme'))
    if (is2in1() || supportsTabletToolbar()) {
      this.SettingButton(is2in1() ? t('settings.appearance.toolbar.desktop') : t('settings.appearance.toolbar.floating'), this.desktopToolbarOpen ? t('settings.appearance.toolbar.fold') : t('settings.appearance.toolbar.detach'), () => {
        this.settingsOpen = false;
        if (this.desktopToolbarOpen) desktopToolbar.close();
        else this.openDesktopToolbar();
      })
    }
    this.SettingOptions(t('settings.appearance.colorTheme.title'), [t('settings.inkOptions.theme.light'), t('settings.inkOptions.theme.dark'), t('settings.inkOptions.theme.system')],
      this.settings.appearance.theme === 1 ? 0 : (this.settings.appearance.theme === 2 ? 1 : 2),
      (i: number) => {
        const values: number[] = [1, 2, 0];
        this.settings.appearance.theme = values[i];
        this.dark = this.resolveDark();
        this.touchSettings();
      })
    this.SettingToggle(t('settings.appearance.floatBarText.title'), this.settings.appearance.isEnableDisPlayFloatBarText, (v: boolean) => {
      this.settings.appearance.isEnableDisPlayFloatBarText = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.floatBarColor.title'), this.settings.appearance.isColorfulViewboxFloatingBar, (v: boolean) => {
      this.settings.appearance.isColorfulViewboxFloatingBar = v;
      this.touchSettings();
    })
    this.SettingSlider(t('settings.appearance.bottomMargin.title'), this.settings.appearance.floatingBarBottomMargin, 0, 200, 1, (v: number) => {
      this.settings.appearance.floatingBarBottomMargin = v;
      this.touchSettings();
    })
    this.SettingSlider(t('settings.appearance.floatBarScale.title'), this.settings.appearance.enableViewboxFloatingBarScaleTransform, 50, 150, 1, (v: number) => {
      this.settings.appearance.enableViewboxFloatingBarScaleTransform = v;
      this.touchSettings();
    })
    this.SettingSlider(t('settings.appearance.boardScale.title'), this.settings.appearance.enableViewboxBlackBoardScaleTransform, 50, 200, 5, (v: number) => {
      this.settings.appearance.enableViewboxBlackBoardScaleTransform = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.transparentBackground.title'), this.settings.appearance.isTransparentButtonBackground, (v: boolean) => {
      this.settings.appearance.isTransparentButtonBackground = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.regularIcons.title'), this.settings.appearance.isIconRegularStyle, (v: boolean) => {
      this.settings.appearance.isIconRegularStyle = v;
      setIconStyleRegular(v);
      this.touchSettings();
      this.refreshScene();
    })
    this.SettingToggle(t('settings.appearance.exitButton.title'), this.settings.appearance.isShowExitButton, (v: boolean) => {
      this.settings.appearance.isShowExitButton = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.eraserButton.title'), this.settings.appearance.isShowEraserButton, (v: boolean) => {
      this.settings.appearance.isShowEraserButton = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.hideButton.title'), this.settings.appearance.isShowHideControlButton, (v: boolean) => {
      this.settings.appearance.isShowHideControlButton = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.lrSwitch.title'), this.settings.appearance.isShowLRSwitchButton, (v: boolean) => {
      this.settings.appearance.isShowLRSwitchButton = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.fingerModeButton.title'), this.settings.appearance.isShowModeFingerToggleSwitch, (v: boolean) => {
      this.settings.appearance.isShowModeFingerToggleSwitch = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.nibModeToggler.title'), this.settings.appearance.isEnableDisPlayNibModeToggler, (v: boolean) => {
      this.settings.appearance.isEnableDisPlayNibModeToggler = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.appearance.reduceMotion.title'), this.reduceMotion, (v: boolean) => {
      this.reduceMotion = v;
      this.persistUiPrefs();
    })
    this.SettingSection(t('settings.appearance.section.material'))
    this.SettingToggle(t('settings.appearance.glass.title'), this.glassEnabled, (v: boolean) => {
      this.glassEnabled = v;
      this.persistUiPrefs();
    })
    this.SettingSlider(t('settings.appearance.glassIntensity.title'), this.glassIntensity, 0, 100, 1, (v: number) => {
      this.glassIntensity = v;
      this.persistUiPrefs();
    })
    this.SettingInfo(this.blurEnabled
      ? t('settings.appearance.glass.info.system')
      : t('settings.appearance.glass.info.fallback'))
    this.SettingInfo(this.systemReduceMotion
      ? t('settings.appearance.motion.info.reduced')
      : t('settings.appearance.motion.info.manual'))
    this.SettingSection(t('settings.appearance.section.annotation'))
    this.SettingToggle(t('settings.appearance.transparentAnnotate.title'), this.transparentAnnotate, (v: boolean) => {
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
    this.SettingInfo(t('settings.appearance.transparentAnnotate.info'))
  }

  @Builder
  SettingsBehavior() {
    this.SettingSection(t('settings.presentation.section.navigation'))
    this.SettingToggle(t('settings.presentation.bottomPanel.title'), this.settings.behavior.isShowBottomPPTNavigationPanel, (v: boolean) => {
      this.settings.behavior.isShowBottomPPTNavigationPanel = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.bottomPage.title'), this.settings.behavior.isShowPPTNavigationBottom, (v: boolean) => {
      this.settings.behavior.isShowPPTNavigationBottom = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.sidePanel.title'), this.settings.behavior.isShowSidePPTNavigationPanel, (v: boolean) => {
      this.settings.behavior.isShowSidePPTNavigationPanel = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.sidePage.title'), this.settings.behavior.isShowPPTNavigationSides, (v: boolean) => {
      this.settings.behavior.isShowPPTNavigationSides = v;
      this.touchSettings();
    })
    this.SettingSection(t('settings.presentation.section.presentation'))
    this.SettingToggle(t('settings.presentation.wpsSupport.title'), this.settings.behavior.isSupportWPS, (v: boolean) => {
      this.settings.behavior.isSupportWPS = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.fingerSlideNav.title'), this.settings.behavior.isEnableFingerGestureSlideShowControl, (v: boolean) => {
      this.settings.behavior.isEnableFingerGestureSlideShowControl = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.saveInk.title'), this.settings.behavior.isAutoSaveStrokesInPowerPoint, (v: boolean) => {
      this.settings.behavior.isAutoSaveStrokesInPowerPoint = v;
      if (v) this.scheduleCoursewareCheckpoint();
      else {
        this.cancelCheckpointTimer();
        this.coursewareRecovery?.cancelCheckpoint();
      }
      this.touchSettings();
    })
    this.SettingToggle(t('settings.presentation.noClearOnSelect.title'), this.settings.behavior.isNoClearStrokeOnSelectWhenInPowerPoint, (v: boolean) => {
      this.settings.behavior.isNoClearStrokeOnSelectWhenInPowerPoint = v;
      this.settings.behavior.isShowStrokeOnSelectInPowerPoint = v;
      this.touchSettings();
      this.refreshScene();
    })
    this.SettingToggle(t('settings.presentation.showInkOnSelect.title'), this.settings.behavior.isShowStrokeOnSelectInPowerPoint, (v: boolean) => {
      this.settings.behavior.isShowStrokeOnSelectInPowerPoint = v;
      this.touchSettings();
      this.refreshScene();
    })
  }

  @Builder
  SettingsAdvanced() {
    this.SettingSection(t('settings.touch.section.adaptation'))
    this.SettingToggle(t('settings.touch.nibMode.title'), this.settings.startup.isEnableNibMode, (v: boolean) => {
      this.settings.startup.isEnableNibMode = v;
      this.controller.Palm.NibMode = v;
      this.touchSettings();
    })
    this.SettingInfo(t('settings.touch.specialScreen.note'))
    this.SettingToggle(t('settings.touch.specialScreen.title'), this.settings.advanced.isSpecialScreen, (v: boolean) => {
      this.settings.advanced.isSpecialScreen = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.touchMultiplier.title'), this.settings.advanced.touchMultiplier, 0, 5, 0.01, (v: number) => {
      this.settings.advanced.touchMultiplier = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingButton(t('settings.touch.calibrationPanel.title'), t('settings.touch.calibrationPanel.open'), () => {
      this.settingsOpen = false;
      this.calibrationSamples = [];
      this.calibrationOpen = true;
    })
    this.SettingSlider(t('settings.touch.nibBounds.title'), this.settings.advanced.nibModeBoundsWidth, 1, 50, 1, (v: number) => {
      this.settings.advanced.nibModeBoundsWidth = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.fingerBounds.title'), this.settings.advanced.fingerModeBoundsWidth, 1, 50, 1, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidth = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.nibThreshold.title'), this.settings.advanced.nibModeBoundsWidthThresholdValue, 0, 10, 0.01, (v: number) => {
      this.settings.advanced.nibModeBoundsWidthThresholdValue = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.fingerThreshold.title'), this.settings.advanced.fingerModeBoundsWidthThresholdValue, 0, 10, 0.01, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidthThresholdValue = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.nibEraserSize.title'), this.settings.advanced.nibModeBoundsWidthEraserSize, 0.01, 10, 0.01, (v: number) => {
      this.settings.advanced.nibModeBoundsWidthEraserSize = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingSlider(t('settings.touch.fingerEraserSize.title'), this.settings.advanced.fingerModeBoundsWidthEraserSize, 0.01, 10, 0.01, (v: number) => {
      this.settings.advanced.fingerModeBoundsWidthEraserSize = v;
      this.applySettings();
      this.touchSettings();
    })
    this.SettingToggle(t('settings.touch.quadIr.title'), this.settings.advanced.isQuadIR, (v: boolean) => {
      this.settings.advanced.isQuadIR = v;
      this.applySettings();
      this.touchSettings();
    })
  }

  @Builder
  SettingsAutomation() {
    this.SettingSection(t('settings.archive.section.inkScreenshots'))
    this.SettingToggle(t('settings.archive.clearSaveInk.title'), this.settings.automation.isAutoSaveStrokesAtClear, (v: boolean) => {
      this.settings.automation.isAutoSaveStrokesAtClear = v;
      this.touchSettings();
      this.rebuildAutoSave();
    })
    this.SettingToggle(t('settings.archive.shotDateFolders.title'), this.settings.automation.isSaveScreenshotsInDateFolders, (v: boolean) => {
      this.settings.automation.isSaveScreenshotsInDateFolders = v;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.archive.shotSaveInk.title'), this.settings.automation.isAutoSaveStrokesAtScreenshot, (v: boolean) => {
      this.settings.automation.isAutoSaveStrokesAtScreenshot = v;
      this.touchSettings();
    })
    this.SettingSlider(t('settings.archive.minStrokes.title'), this.settings.automation.minimumAutomationStrokeNumber, 0, 10, 1, (v: number) => {
      this.settings.automation.minimumAutomationStrokeNumber = Math.round(v);
      this.touchSettings();
    })
    this.SettingInfo(t('settings.archive.strokesLocation.info'))
    this.SettingSection(t('settings.archive.section.retention'))
    this.SettingToggle(t('settings.archive.autoDelete.title'), this.settings.automation.autoDelSavedFiles, (v: boolean) => {
      this.settings.automation.autoDelSavedFiles = v;
      this.touchSettings();
      this.rebuildAutoSave();
    })
    this.SettingOptions(t('settings.archive.retentionDays.title', this.settings.automation.autoDelSavedFilesDaysThreshold),
      ['1', '3', '5', '7', '15', '30', '60', '100', '365'],
      [1, 3, 5, 7, 15, 30, 60, 100, 365].indexOf(this.settings.automation.autoDelSavedFilesDaysThreshold),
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
    this.SettingSlider(t('settings.lottery.drawCount.title'), this.settings.randSettings.peopleCount, 1, 200, 1, (v: number) => {
      this.settings.randSettings.peopleCount = Math.round(v);
      this.lottery.PeopleCount = Math.round(v);
      this.lotteryRemaining = -1;
      this.touchSettings();
    })
    this.SettingToggle(t('settings.lottery.noRepeat.title'), this.settings.randSettings.isNotRepeatName, (v: boolean) => {
      this.settings.randSettings.isNotRepeatName = v;
      this.lotteryNoRepeat = v;
      this.lottery.NoRepeat = v;
      this.lotteryRemaining = -1;
      this.touchSettings();
    })
    this.SettingSection(t('settings.lottery.section.roster'))
    this.SettingButton(t('settings.lottery.openPanel.title'), t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('lottery');
    })
  }

  @Builder
  SettingsExtensions() {
    this.SettingSection(t('settings.classroom.section.tools'))
    this.SettingToggle(t('app.module.interactionHints'), this.interactionHints, (enabled: boolean) => {
      if (this.storage?.writeTextAtomic('interaction-hints.json', JSON.stringify(enabled))) {
        this.interactionHints = enabled;
        desktopToolbar.interactionHints = enabled;
        if (!enabled) this.dismissBoardEdgeHint();
      }
    })
    this.SettingButton(t('app.module.geometry'), t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('formulaPlot');
    })
    this.SettingButton(t('settings.classroom.cloudBoard.title'), t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.handleAction('boardCloud');
    })
    if (is2in1()) {
      this.SettingSection(t('settings.classroom.desktop.section'))
      this.SettingButton(t('settings.classroom.webAnnotation.title'), t('dialogs.common.open'), () => {
        this.settingsOpen = false;
        this.handleAction('desktopWebAnnotation');
      })
      this.SettingButton(t('app.module.mcp'), t('dialogs.common.open'), () => {
        this.settingsOpen = false;
        this.handleAction('desktopMcp');
      })
    }
    this.SettingSection(t('settings.classroom.inkCast.section'))
    this.SettingToggle(t('settings.classroom.inkCast.enabled.title'), this.inkCastEnabled, (v: boolean) => {
      this.inkCastEnabled = v;
      this.persistUiPrefs();
      this.syncInkCast();
    })
    if (this.inkCastEnabled) this.SettingInfo(t('settings.classroom.inkCast.target.info', this.inkCastHost, this.inkCastPort))
  }

  @Builder
  SettingsStorage() {
    this.SettingSection(t('settings.storage.section.application'))
    this.SettingButton(t('settings.storage.library.title', this.storedBoardCount, this.storedHistoryCount), t('dialogs.common.open'), () => {
      this.settingsOpen = false;
      this.openLibrary();
    })
    this.SettingInfo(t('settings.storage.autoSaved.title', this.storedInkCount))
    this.SettingSection(t('settings.storage.section.backup'))
    this.SettingInfo(t('settings.storage.backup.info'))
    this.SettingButton(t('settings.storage.backup.save.title'), t('dialogs.common.export'), () => { void this.exportSettingsFile(); }, !this.settingsFileBusy)
    this.SettingButton(t('settings.storage.backup.restore.title'), t('dialogs.common.import'), () => { void this.importSettingsFile(); }, !this.settingsFileBusy)
  }

  @Builder
  SettingsAbout() {
    this.SettingSection(t('settings.about.section.version'))
    this.SettingInfo('Ink Canvas 3.4.0 · HarmonyOS · GPL-3.0')
    this.SettingButton(t('settings.about.marketUpdate.title'), t('settings.common.checkUpdate'), () => { void this.doCheckUpdate(); })
    this.SettingButton(t('settings.about.viewChanges.title'), t('settings.about.changelog.title'), () => { this.settingsOpen = false; this.changelogOpen = true; })
    this.SettingSection(t('settings.about.section.diagnosticsHelp'))
    this.SettingToggle(t('settings.about.log.title'), this.settings.advanced.isLogEnabled, (v: boolean) => {
      this.settings.advanced.isLogEnabled = v;
      setLogEnabled(v);
      this.touchSettings();
    })
    this.SettingButton(t('settings.about.guide.shortcuts.title'), t('settings.about.guide.title'), () => {
      this.settingsOpen = false;
      this.guideOpen = true;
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
    const bitmap = this.pdfSource.renderPage(index);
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

  private async importPdfPages(selected: number[], rotations: number[]): Promise<void> {
    if (this.mode !== 'courseware' || this.coursewareBusy || this.pdfExportBusy ||
      this.presentationWindowChanging || this.controller.ActiveStroke !== null) return;
    const office = this.isWord() || this.isPresentation();
    if (!office && this.coursewareKind !== 'pdf') return;
    const remaining = BoardDocument.MAX_PAGES - this.board.PageCount;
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
    if (this.wordDirty || (!autoSave && this.courseware.changedOutside(selected))) {
      this.coursewareBusy = true;
      try { if (!await this.confirmLeavingCourseware()) return; }
      finally { this.coursewareBusy = false; }
    }
    this.pdfExportBusy = true;
    this.pdfImportCancelled = false;
    this.pdfImportProgress = t('modules.pdf.module.preparingPages');
    let inserted = false;
    try {
      this.controller.FlushTouchLift();
      const width = this.windowWidth;
      const height = this.windowHeight;
      const prepared: BoardPageInput[] = [];
      let budget = this.remainingBoardBytes();
      const encoder = new util.Base64Helper();
      for (const page of selected) {
        if (this.pdfImportCancelled) return;
        const frame = office ? await this.officeSource.jpeg(page) : null;
        const size = frame === null ? this.pdfPageSizes[page] : [1000, 1000 * frame.height / frame.width];
        const transform = pdfBoardTransform(size[0], size[1], rotations[page] ?? 0, width, height);
        const bytes = frame === null ? new Uint8Array(await this.renderBoardPdfImage(page)) : frame.data;
        if (this.pdfImportCancelled) return;
        budget -= bytes.byteLength;
        if (budget < 0) throw new Error(t('modules.pdf.module.importTooLarge'));
        if (bytes.byteLength === 0) throw new Error(t('app.pdf.renderPageFailed'));
        const title = t('modules.pdf.module.pageTitle', this.coursewareName, page + 1);
        prepared.push(pdfBoardPage(this.courseware.pageDocument(page), size, transform,
          encoder.encodeToStringSync(bytes), title, () => util.generateRandomUUID()));
        this.pdfImportProgress = t('modules.pdf.module.preparedProgress', prepared.length, selected.length);
        await new Promise<void>(resolve => setTimeout(resolve, 0));
      }
      if (this.pdfImportCancelled || (autoSave && !this.saveCoursewareBundle())) return;
      inserted = this.board.insertPagesAfterCurrent(prepared);
      if (!inserted) throw new Error(t('modules.pdf.module.importFailed'));
    } catch (error) {
      if (!this.pdfImportCancelled) promptAction.showToast({ message: (error as Error).message || t('modules.pdf.module.importFailed') });
    } finally {
      this.pdfImportProgress = '';
      this.pdfExportBusy = false;
    }
    if (inserted) {
      this.exitCourseware(false, true);
      this.openBoard();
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
      const output = readPdfGeometries(target);
      if (output === null || output.length !== order.length) throw new Error('Invalid output');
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
    const geometries = readPdfGeometries(this.coursewareSourcePath, this.openedPdfPassword);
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
    const editable = this.openedPdfPassword.length === 0 && !this.coursewarePrivate;
    const annotationPrefix = editable ? util.generateRandomUUID() : '';
    this.pdfExportBusy = true;
    try {
      // Keep the PDF Kit path for ordinary INK annotations, encrypted documents and large files.
      // Never bypass the shared plan's reference checks after a failed attempt.
      const planned = order !== null && editable && fileIo.statSync(this.coursewareSourcePath).size <= MAX_DOCUMENT;
      const result: AnnotatedPdfResult = planned && order !== null ?
        await this.writeOrganizedPdf(target, order, rotations, pages) :
        await writeAnnotatedPdf(this.coursewareSourcePath, target, pages, geometries, placements,
          order, this.openedPdfPassword, rotations, annotationPrefix);
      if (!result.Ok || result.Limited) throw new Error(t('dialogs.toast.pdfExportFailed'));
      if (!planned && editable && result.Annotations > 0) {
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
      const uris = await new picker.DocumentViewPicker(context).save({
        newFileNames: [base + (order === null ? t('modules.pdf.document.annotationSuffix') : '-InkCanvas') + '.pdf']
      });
      if (uris.length === 0) return false;
      await copyDocumentFile(target, uris[0], this.originalDocument);
      this.pdfOrganizerOpen = false;
      this.finishPageExport(versions, order, !editable && result.Annotations > 0 ? t('dialogs.toast.pdfExportedEditable') :
        (result.MarginLimited ? t('dialogs.toast.pdfExportedMargin') :
          t('dialogs.toast.pdfExportedCount', result.Annotations)));
      return true;
    } catch (error) {
      promptAction.showToast({ message: (error as Error).message || t('dialogs.toast.pdfExportFailed') });
      return false;
    } finally {
      this.pdfExportBusy = false;
      storage.delete(relative);
      if (order !== null) storage.delete(relative + '.json');
    }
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
    return this.mode === 'courseware' && this.settings.behavior.isAutoSaveStrokesInPowerPoint &&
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
    if (event.type !== KeyType.Down) {
      return;
    }
    const code = event.keyCode;
    if (this.incomingCourseware && this.canReceiveDocument()) {
      if (code === KeyCode.KEYCODE_ESCAPE) this.incomingCourseware = '';
      return;
    }
    if (this.assistantLibraryOpen || this.scanOpen || this.assistantOpen || this.pdfImportProgress.length > 0) {
      if (code === KeyCode.KEYCODE_ESCAPE) this.onBackPress();
      return;
    }
    if (this.settingsOpen) {
      if (code === KeyCode.KEYCODE_ESCAPE) this.closeSettingsPage();
      return;
    }
    if (this.coursewarePasswordOpen) {
      if (code === KeyCode.KEYCODE_ESCAPE) this.cancelCoursewarePassword();
      return;
    }
    if (this.mode === 'courseware' && (this.coursewareBusy || this.pdfExportBusy)) return;
    if (this.wordEditorOpen) {
      if (code === KeyCode.KEYCODE_ESCAPE) void this.leaveWordEditor(this.wordIndex < 0);
      else if (ctrl && code === KeyCode.KEYCODE_S) void this.saveWordCopy();
      return;
    }
    if (this.officeTextOpen || this.officeSlidesOpen || this.officeNotesOpen ||
      this.pptMediaListOpen || this.pptMediaPath.length > 0 || this.pdfOrganizerOpen) {
      if (code === KeyCode.KEYCODE_ESCAPE && !this.coursewareBusy && !this.pdfExportBusy) {
        this.officeNotesOpen = false;
        this.officeTextOpen = false;
        this.officeSlidesOpen = false;
        this.releaseOfficeSlideThumbnails();
        this.pptMediaListOpen = false;
        this.closePresentationMedia();
        this.pdfOrganizerOpen = false;
      }
      return;
    }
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
        if (code === KeyCode.KEYCODE_ESCAPE) this.closePdfSearch();
        if (code === KeyCode.KEYCODE_F3) this.stepPdfSearch(shift ? -1 : 1);
        return;
      }
    }
    if (this.presentationFullscreen) {
      if (code === KeyCode.KEYCODE_ESCAPE) void this.togglePresentationFullscreen();
      else if (code === KeyCode.KEYCODE_DPAD_LEFT || code === KeyCode.KEYCODE_PAGE_UP) {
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
        case KeyCode.KEYCODE_ESCAPE: this.exitCourseware(); return;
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
    if (cached !== undefined) {
      return cached;
    }
    try {
      const helper = new util.Base64Helper();
      const bytes = helper.decodeSync(asset.Data);
      const source = image.createImageSource(bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer);
      try {
        const pixelMap = source.createPixelMapSync();
        this.boardPixelMaps.set(asset.Id, pixelMap);
        return pixelMap;
      } finally { void source.release(); }
    } catch (e) {
      return null;
    }
  }

  private releaseBoardPixelMaps(): void {
    this.boardPixelMaps.forEach((pixelMap: image.PixelMap) => {
      try { pixelMap.release(); } catch (e) { void e; }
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
    const v = renderMatrix4Values(left, top, width, height, appendTransform(transform, this.boardView));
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
    const documents: BoardDocument[] = [this.mainBoard];
    if (this.sideBoard !== null) documents.push(this.sideBoard);
    for (const document of documents) {
      for (const page of document.Pages) {
        for (const asset of page.Images.concat(page.Media)) {
          budget -= Math.floor(asset.Data.length * 0.75) + Math.floor((asset.PosterData ?? '').length * 0.75);
        }
      }
    }
    return budget;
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
      return true;
    }
    const prepared: BoardPageInput[] = [];
    const visibleHeight = Math.max(120, this.windowHeight - 112);
    for (const page of pages) {
      const scale = Math.min(this.windowWidth * 0.94 / page.width, visibleHeight * 0.94 / page.height);
      const width = page.width * scale;
      const height = page.height * scale;
      const id = 'scan-' + util.generateRandomUUID();
      const asset: BoardAsset = {
        Id: id, Name: id + '.jpg', Data: page.encoded, ContentType: 'image/jpeg',
        Left: (this.windowWidth - width) / 2, Top: (visibleHeight - height) / 2,
        Width: width, Height: height, LayerOrder: null, Opacity: 1, Transform: null
      };
      prepared.push({ Name: t('modules.other.visualizer.window.photoName', prepared.length + 1),
        Strokes: [], Images: [asset] });
    }
    this.rememberBoardPage();
    if (!this.board.insertPagesAfterCurrent(prepared)) throw new Error(t('modules.other.visualizer.export.boardRejected'));
    this.syncBoard();
    return true;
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
    video: boolean): void {
    const page = this.board.Current;
    const visibleHeight = Math.max(120, this.windowHeight - 112);
    const center = transformPointByMatrix(invertMatrix(this.controller.ViewTransform), this.windowWidth / 2, visibleHeight / 2);
    const box = fitBoardMedia(width, height, center.X, center.Y, this.windowWidth, visibleHeight, this.viewScale());
    const inserted: BoardAsset = {
      Id: id, Name: id + '.' + extension, Data: data, ContentType: type,
      Left: box.left, Top: box.top, Width: box.width, Height: box.height, LayerOrder: null,
      NaturalWidth: width, NaturalHeight: height, Opacity: 1, Transform: null
    };
    const assets = (): BoardAsset[] => video ? page.Media : page.Images;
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
    this.boardImagesVersion++;
    this.refreshScene();
  }

  private applyGestures(): void {
    const useBoardGestures = this.boardOpen && this.settings.gesture.AutoSwitchTwoFingerGesture;
    this.controller.MultiTouchEnabled = this.mode !== 'courseware' && !useBoardGestures && this.settings.gesture.isEnableMultiTouchMode;
    this.controller.ConfigureGestures(
      this.mode !== 'courseware' && (useBoardGestures || this.settings.gesture.isEnableTwoFingerZoom),
      this.mode !== 'courseware' && (useBoardGestures || this.settings.gesture.isEnableTwoFingerTranslate),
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
      nextId = 'eraserCircle';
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

  private boardBackgroundColor(): string {
    if (this.boardBackground === BoardBackground.White || this.boardBackground === BoardBackground.Coordinate) {
      return '#FFFAFAFA';
    }
    if (this.boardBackground === BoardBackground.Cream) return '#FFF4ECD9';
    return '#FF1F3B2C';
  }

  private hasBoardGrid(): boolean {
    return this.boardBackground === BoardBackground.Grid || this.boardBackground === BoardBackground.Lined ||
      this.boardBackground === BoardBackground.Coordinate;
  }

  private setBoardPaper(background: BoardBackground): void {
    this.board.Current.Paper = backgroundName(background);
    this.boardBackground = background;
    if (this.hasBoardGrid()) this.drawBoardGrid();
  }

  // G1 套索擦覆盖层：闭合路径 + 虚线描边 + 35α 填充（视图 DIP，与控制器 LassoPath 同坐标）。
  private drawLassoOverlay(): void {
    const lasso = this.controller.IsLassoErasing && this.controller.LassoPath.length >= 2;
    const effectsVisible = lasso || this.controller.DotAnimations.length > 0;
    if (!this.inkEffectsVisible && !effectsVisible) return;
    this.inkEffectsVisible = effectsVisible;
    const context = this.lassoContext;
    context.clearRect(0, 0, this.windowWidth, this.windowHeight);
    if (!lasso) return;
    const path = this.controller.LassoPath;
    context.beginPath();
    context.moveTo(path[0].X, path[0].Y);
    for (let i = 1; i < path.length; i++) {
      context.lineTo(path[i].X, path[i].Y);
    }
    context.closePath();
    context.fillStyle = '#230067C0';
    context.fill();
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
    this.boardGridContext.clearRect(0, 0, width, height);
    this.boardGridContext.strokeStyle = this.boardBackground === BoardBackground.Grid ? '#22FFFFFF' : '#33000000';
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
      this.boardGridContext.strokeStyle = '#886781A0';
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
    this.controller.BindDocument(this.board.Current.Document);
    this.boardOpen = true;
    this.mode = 'board';
    this.applyGestures();
    this.syncBoard();
    this.refreshScene();
  }

  private exitBoard(): void {
    this.closeFormulaEditor();
    this.finishFormulaDrag();
    this.finishImageDrag(false);
    this.rememberBoardPage();
    this.board = this.mainBoard;
    this.sideBoardOpen = false;
    this.releaseBoardPixelMaps();
    this.boardOpen = false;
    this.mode = 'annotate';
    this.controller.BindDocument(this.annotateDocument);
    this.controller.ViewTransform = identityMatrix();
    this.applyGestures();
    this.refreshScene();
  }

  // 切换到鼠标模式：若启用「退出书写模式自动清屏」且当前在书写且有墨迹，则清空。
  private enterMouseMode(): void {
    const wasWriting = this.controller.Tool === InkTool.Pen || this.controller.Tool === InkTool.Highlighter;
    if (this.settings.automation.isAutoClearWhenExitingWritingMode && wasWriting && this.controller.Document.Count > 0) {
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

  // 退出应用：二次确认（advanced.isSecondConfimeWhenShutdownApp）后 terminateSelf。
  private requestExit(): void {
    if (this.settings.advanced.isSecondConfimeWhenShutdownApp && this.pendingYesNo !== 'exit') {
      this.yesNoMessage = t('app.shell.exitConfirm');
      this.pendingYesNo = 'exit';
      this.yesNoOpen = true;
      return;
    }
    this.pendingYesNo = '';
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

  // G3 选区工具条放置：选区 AABB → 视图矩形 → FloatingToolbarLayout 候选评分（G16）。
  private updateSelectionToolbarPosition(): void {
    const bounds = this.controller.SelectionBounds;
    if (bounds.isEmpty()) {
      this.selectionToolbarOpen = false;
      return;
    }
    const view = this.controller.ViewTransform;
    const corners: number[][] = [
      [bounds.Left, bounds.Top], [bounds.Right, bounds.Top],
      [bounds.Right, bounds.Bottom], [bounds.Left, bounds.Bottom]
    ];
    let left = Number.MAX_VALUE;
    let top = Number.MAX_VALUE;
    let right = -Number.MAX_VALUE;
    let bottom = -Number.MAX_VALUE;
    for (let i = 0; i < corners.length; i++) {
      const p = transformPointByMatrix(view, corners[i][0], corners[i][1]);
      left = Math.min(left, p.X);
      top = Math.min(top, p.Y);
      right = Math.max(right, p.X);
      bottom = Math.max(bottom, p.Y);
    }
    const space = selectionSpace(this.windowWidth, this.windowHeight, this.presentationFullscreen,
      this.collapsed, this.coursewareKind === 'pdf' && this.pdfSearchOpen);
    const placed = placeToolbar(space.work, [left, top, right, bottom], [0, 0, 0, 0], space.width, space.height, 10);
    this.selectionToolbarWidth = space.width;
    this.selectionToolbarX = placed[0];
    this.selectionToolbarY = placed[1];
  }

  // 选区工具条动作（G3：Recolor/ScaleWidth/RestoreWidth/Delete/克隆开关/取消）。
  private handleSelectionCommand(key: string): void {
    switch (key) {
      case 'assistantSelection': this.triggerMagicLasso(); break;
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

  private recolorSelection(packed: number): void {
    this.controller.RecolorSelection(InkColor.fromPackedArgb(packed));
  }

  // D1：画板元素按 DrawingObjects 层序渲染（墨迹仍整体画在独立画布——单画布架构下的
  // 已记录简化；元素间 z 序完整保留）。空层序时回退 图片→视频 页序。
  private orderedBoardAssets(): BoardAsset[] {
    const images = this.board.Current.Images;
    const media = this.board.Current.Media;
    const byId = new Map<string, BoardAsset>();
    for (let i = 0; i < images.length; i++) {
      byId.set(images[i].Id, images[i]);
    }
    for (let i = 0; i < media.length; i++) {
      byId.set(media[i].Id, media[i]);
    }
    const result: BoardAsset[] = [];
    const objects = this.controller.DrawingObjects;
    for (let i = 0; i < objects.length; i++) {
      const element = objects[i].Element;
      if (element !== null && element.isPresent()) {
        const asset = byId.get(element.id());
        if (asset !== undefined) {
          result.push(asset);
          byId.delete(element.id());
        }
      }
    }
    // 未入层序体系（无 GetSelectableElements 数据）的剩余元素按页序补尾。
    const rest: BoardAsset[] = [];
    for (let i = 0; i < images.length; i++) {
      if (byId.has(images[i].Id)) {
        rest.push(images[i]);
      }
    }
    for (let i = 0; i < media.length; i++) {
      if (byId.has(media[i].Id)) {
        rest.push(media[i]);
      }
    }
    return result.concat(rest);
  }

  // 应用触摸校准：乘数 = 目标参考宽度 / 平均接触宽度，写入 advanced.touchMultiplier。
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
    this.controller.BindDocument(this.board.Current.Document);
    this.controller.ViewTransform = this.board.Current.ViewTransform === undefined ?
      identityMatrix() : matrixFromArray(this.board.Current.ViewTransform);
    this.controller.SetActiveInkLayer(this.board.Current.ActiveInkLayer);
    this.refreshNativeBoardObjects();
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
    return this.boardBackground === BoardBackground.White || this.boardBackground === BoardBackground.Cream ||
      this.boardBackground === BoardBackground.Coordinate ? '#FF14263F' : '#FFF8FAFF';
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
    const width = Math.min(Math.max(80, this.windowWidth - 40) / scale,
      Math.max(64 / scale, box.Width * font + 18 / scale));
    const lines = box.Mode === 'layout' ? box.Height : Math.min(5, Math.ceil(box.Width * font / width)) * 1.25;
    const height = Math.min(Math.max(86, this.windowHeight * 0.5) / scale,
      Math.max(44 / scale, lines * font + 14 / scale));
    return [width, height];
  }

  private placeBoardFormula(latex: string, origin: string, x: number = -1, y: number = -1): boolean {
    if (!this.boardOpen || this.boardFileBusy) return false;
    const scale = this.viewScale();
    const font = Math.min(400, Math.max(8, 24 / scale));
    const size = this.formulaSize(latex, font);
    const freeX = Math.max(0, this.windowWidth - size[0] * scale);
    const inset = this.mobileWorkspace() ? this.floatingBarMenuBottomInset() : 148;
    const freeY = Math.max(0, this.windowHeight - inset - size[1] * scale);
    const left = x < 0 ? freeX / 2 : Math.max(0, Math.min(freeX - 12, x));
    const top = y < 0 ? freeY / 2 : Math.max(0, Math.min(freeY - 12, y));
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
      if (!this.boardOpen || this.controller.Tool !== InkTool.Select || this.boardFileBusy ||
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

  @Builder
  BoardLayerSwitcher() {
    Row({ space: 8 }) {
      Button('‹').enabled(this.activeInkLayer > 0)
        .onClick(() => this.switchBoardLayer(this.activeInkLayer - 1))
      Text(t('app.board.layerLabel', this.activeInkLayer + 1, this.inkLayerCount))
        .fontSize(13).fontColor(this.dark ? Color.White : Color.Black)
      Button('›').enabled(this.activeInkLayer + 1 < this.inkLayerCount)
        .onClick(() => this.switchBoardLayer(this.activeInkLayer + 1))
      Button('+').accessibilityText(t('app.board.newLayer')).enabled(this.inkLayerCount < 64)
        .onClick(() => this.addBoardLayer())
      Button(t('app.module.library')).onClick(() => this.openLibrary())
    }
    .padding(6)
    .backgroundColor(panelBackground(this.dark, this.blurEnabled))
    .borderRadius(12)
    .margin({ bottom: is2in1() || isTablet() || this.windowWidth < 960 ? 148 : 88 })
  }

  private switchBoardLayer(layer: number): void {
    if (this.controller.SetActiveInkLayer(layer)) {
      this.activeInkLayer = layer;
      this.board.Current.ActiveInkLayer = layer;
    }
  }

  private addBoardLayer(): void {
    const doc = this.board.Current.Document;
    const count = doc.InkLayerCount;
    if (count >= 64) return;
    doc.restoreInkLayers(count + 1);
    this.switchBoardLayer(count);
    if (this.activeInkLayer !== count) doc.restoreInkLayers(count);
    this.inkLayerCount = doc.InkLayerCount;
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
      const placement = frame?.length === 6 ? new Matrix3x2(frame[0], frame[1], frame[2], frame[3], frame[4], frame[5]) :
        multiplyMatrix(constructionPlacement(model, this.windowWidth, this.windowHeight), invertMatrix(this.controller.ViewTransform));
      const existing = this.controller.Document.Strokes.find((stroke: InkStroke): boolean =>
        stroke.ShapeSource?.GroupId === this.constructionGroup);
      const group = this.constructionGroup || util.generateRandomUUID();
      const strokes = constructionStrokes(model, placement, existing?.Attributes ?? this.controller.CurrentAttributes, group);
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
          const scale = Math.min(this.windowWidth * 0.9 / rect.width, this.windowHeight * 0.82 / rect.height);
          const width = rect.width * scale;
          const height = rect.height * scale;
          this.board.Current.Images.push({
            Id: util.generateRandomUUID(), Name: '屏幕取景.jpg',
            Data: new util.Base64Helper().encodeToStringSync(new Uint8Array(data)), ContentType: 'image/jpeg',
            Left: (this.windowWidth - width) / 2, Top: (this.windowHeight - height) / 2,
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
    if (!Number.isFinite(bounds[0]) || !Number.isFinite(bounds[1]) ||
      !Number.isFinite(bounds[2]) || !Number.isFinite(bounds[3])) {
      this.resetBoardView();
      return;
    }

    const contentWidth = Math.max(1, bounds[2] - bounds[0]);
    const contentHeight = Math.max(1, bounds[3] - bounds[1]);
    const visibleHeight = Math.max(120, this.windowHeight - 152);
    const scale = Math.max(0.125, Math.min(1,
      (this.windowWidth - 64) / contentWidth,
      (visibleHeight - 64) / contentHeight));
    const centerX = this.windowWidth / 2;
    const centerY = visibleHeight / 2;
    const contentCenterX = (bounds[0] + bounds[2]) / 2;
    const contentCenterY = (bounds[1] + bounds[3]) / 2;
    this.controller.ViewTransform = new Matrix3x2(
      scale, 0, 0, scale,
      centerX - contentCenterX * scale,
      centerY - contentCenterY * scale
    );
    this.rememberBoardPage();
    this.refreshScene();
  }

  // 原子清空当前画板页，单次撤销恢复墨迹、媒体、文本和公式。
  private clearBoardPage(): void {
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

  private async saveBoard(entireBoard: boolean = true): Promise<void> {
    if (this.boardFileBusy) {
      return;
    }
    this.boardFileBusy = true;
    try {
      this.controller.FlushTouchLift();
      this.rememberBoardPage();
      const bytes = entireBoard
        ? this.captureBoardArchive()
        : util.TextEncoder.create('utf-8').encodeInto(this.board.savePageJson(this.boardIndex));
      const docPicker = new picker.DocumentViewPicker();
      const uris = await docPicker.save({ newFileNames: [entireBoard ? 'board.icink' : 'page.icink'] });
      if (uris.length === 0) {
        return;
      }
      await writeBoardArchive(uris[0], bytes);
      promptAction.showToast({ message: entireBoard ? t('app.board.saved') : t('app.board.pageSaved'), duration: 2000 });
    } catch (e) {
      promptAction.showToast({ message: t('dialogs.toast.saveFailed'), duration: 2000 });
    } finally {
      this.boardFileBusy = false;
    }
  }

  private async loadBoard(entireBoard: boolean = true): Promise<void> {
    if (this.boardFileBusy) {
      return;
    }
    this.boardFileBusy = true;
    try {
      const docPicker = new picker.DocumentViewPicker();
      const uris = await docPicker.select({ maxSelectNumber: 1, fileSuffixFilters: ['.icink', '.icboard', '.uink'] });
      if (uris.length === 0) {
        return;
      }
      if (coursewareFileName(uris[0]).toLowerCase().endsWith('.uink')) {
        await this.openUink(uris[0]);
      } else if (entireBoard) {
        const hasContent = this.mainBoard.Pages.some((page) => page.HasContent) ||
          (this.sideBoard?.Pages.some((page) => page.HasContent) ?? false) ||
          (this.sideBoard === null && this.boardArchive?.SideJson != null);
        if (hasContent) {
          const result = await this.getUIContext().getPromptAction().showDialog({
            title: t('app.board.openBoard.title'),
            message: t('app.board.openBoard.message'),
            buttons: [{ text: t('dialogs.common.cancel'), color: '#666666' }, { text: t('dialogs.common.replace'), color: '#0067C0' }]
          });
          if (result.index !== 1) return;
        }
        await this.applyBoardFile(uris[0]);
      } else {
        const result = await readBoardArchive(uris[0]);
        const incoming = new BoardDocument();
        incoming.loadJson(result.Json);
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
    const sidePack = side?.toPack(side.Pages.map((_, index: number) => index));
    return BoardArchive.save(this.mainBoard.toPack(indices), this.boardArchive, sidePack, side?.CurrentIndex ?? 0);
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
    return await this.applyBoardArchive(await readBoardArchive(uri));
  }

  private async applyBoardArchive(archive: BoardArchive): Promise<boolean> {
    const main = new BoardDocument();
    main.loadJson(archive.Json);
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
      const archive = await readBoardArchive(this.storage.fullPathPublic('board-history/' + name));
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
      const archive = await decodeBoardArchive(bytes);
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
      uris = await docPicker.select({ maxSelectNumber: 1, fileSuffixFilters: ['.csv', '.txt', '.tsv'] });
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
    return this.toolsOpen || this.mobileSheet.length > 0 || this.inkCastPanelOpen || this.constructionOpen
      || this.scanOpen || this.plotOpen || this.formulaOpen || this.assistantLibraryOpen || this.assistantPicture.length > 0
      || this.assistantAttachBusy || this.cloudOpen || this.toolPresetOpen
      || this.pdfOrganizerOpen || this.pdfExportBusy
      || this.windowFollowOpen
      || this.coursewarePasswordOpen
      || this.coursewareBusy || this.wordEditorOpen || this.officeTextOpen || this.officeSlidesOpen ||
      this.officeNotesOpen || this.pptMediaListOpen || this.pptMediaPath.length > 0
      || this.paletteOpen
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
      || this.calibrationOpen
      || this.aiCaptureOpen
      || this.aiResultOpen
      || this.aiNotesGenerating
      || this.aiNotesOpen
      || this.aiSnapOpen;
  }

  private inFloatingBar(x: number, y: number): boolean {
    if (this.mobileWorkspace()) return false;
    if (this.boardOpen) {
      return false;
    }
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
    const timeMs = event.timestamp / 1000000;
    const touches = event.changedTouches;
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
      const touchPressure = touch.pressure === undefined ? 0 : touch.pressure;
      let pressure = 0.5;
      let hasPressure = false;
      if (usePressure && touchPressure > 0) {
        pressure = Math.min(Math.max(touchPressure / 65535, 0), 1);
        hasPressure = true;
      } else if (usePressure && event.pressure > 0) {
        pressure = event.pressure;
        hasPressure = true;
      }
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
        pressure,
        width,
        height,
        pointerKind(event.source, event.sourceTool),
        timeMs,
        false,
        false,
        tiltX,
        tiltY,
        hasPressure
      );
      if (this.settings.canvas.isShowCursor || this.controller.Tool === InkTool.Eraser) {
        this.cursorX = inkX;
        this.cursorY = inkY;
        this.cursorVisible = event.type === TouchType.Down || event.type === TouchType.Move;
      }
      if ((this.lassoArmed || this.ctrlHeld) && !this.assistantOpen &&
        this.handleLassoTouch(event.type, touch.id, px, py)) continue;
      if (this.routeFormulaDrag(event.type, touch.id, px, py) || this.routeBoardImageDrag(event.type, touch.id, px, py)) {
        continue;
      }
      if (this.assistantOpen && this.pointInAssistantCard(touch.x, touch.y)) {
        continue;
      }
      if (this.handleLassoTouch(event.type, touch.id, touch.x, touch.y)) {
        continue;
      }
      if (this.routePdfReading(event.type, sample)) continue;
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
    if (this.renderer === null) {
      return;
    }
    const active = this.controller.ActiveStroke;
    if (active === null || active.Count === 0) {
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
    if (!this.boardOpen) {
      return false;
    }
    const tool = this.controller.Tool;
    if (type === TouchType.Down) {
      if (this.dragAsset !== null || this.formulaPointer >= 0 || this.boardFileBusy ||
        (tool !== InkTool.Select && tool !== InkTool.Pan) || (this.assistantOpen && this.pointInAssistantCard(x, y))) {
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
        return true;
      }
    }
    if (type === TouchType.Up || type === TouchType.Cancel) {
      this.finishImageDrag(type === TouchType.Up);
      return true;
    }
    return false;
  }

  private finishImageDrag(commit: boolean): void {
    if (this.dragAsset === null || this.dragBefore === null) return;
    if (commit) {
      recordTransform(this.board.Current.History, this.dragAsset, this.dragBefore, snapshotGeometry(this.dragAsset), 'move image');
    } else this.dragAsset.Transform = this.dragBefore.Transform;
    this.boardImagesVersion++;
    this.dragAsset = null;
    this.dragBefore = null;
    this.dragPointerId = -1;
  }

  private hitBoardImage(x: number, y: number): BoardAsset | null {
    const images = this.board.Current.Images;
    for (let i = images.length - 1; i >= 0; i--) {
      const asset = images[i];
      if (hitBoardFrame(asset.Left, asset.Top, asset.Width, asset.Height, asset.Transform, this.boardView, x, y)) {
        return asset;
      }
    }
    return null;
  }

  // 撤销/重做协调：画板模式下元素变换历史优先（存在时），否则墨迹撤销。
  // 简化说明：C# 页内 History 与墨迹撤销按时间统一；此处元素历史优先，见 manifest board-images 备注。
  private undoAction(): void {
    if (this.boardOpen && this.board.Current.History.CanUndo) {
      this.board.Current.History.undo();
      this.refreshNativeBoardObjects(true);
      this.refreshScene();
      return;
    }
    this.controller.Undo();
  }

  private redoAction(): void {
    if (this.boardOpen && this.board.Current.History.CanRedo) {
      this.board.Current.History.redo();
      this.refreshNativeBoardObjects(true);
      this.refreshScene();
      return;
    }
    this.controller.Redo();
  }

  private refreshScene(): void {
    if (this.deferInkRefresh) {
      this.inkRefreshPending = true;
      return;
    }
    this.inkRefreshPending = false;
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
        if (this.hasBoardGrid()) this.drawBoardGrid();
      }
    }
    if (this.renderer === null) {
      return;
    }
    const document = this.controller.Document;
    const hiddenInk = !this.boardOpen && this.controller.Tool === InkTool.Pan && !this.replayOpen &&
      (this.mode === 'courseware' ? this.coursewareKind !== 'pdf' && !this.settings.behavior.isShowStrokeOnSelectInPowerPoint :
        this.settings.canvas.hideStrokeWhenSelecting);
    const playback = this.replayOpen ? this.controller.Playback : null;
    const previewActive = this.controller.PreviewStrokes !== null;
    let committed: DrawCommand[] = [];
    if (!hiddenInk) {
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
    let selection: SceneSelectionInput | null = null;
    if (this.controller.Selection.length > 0) {
      const frame = this.controller.selectionFrameSummary();
      const b = frame.Bounds;
      const m = frame.Transform;
      selection = {
        Left: b[0], Top: b[1], Right: b[2], Bottom: b[3],
        RotationRadians: Math.atan2(m[1], m[0])
      };
    }
    if (!hiddenInk && this.pdfReading !== null) {
      committed = committed.slice();
      const active = this.pdfReading.pages[this.coursewareIndex];
      for (const page of this.pdfReadingImages) {
        if (page.index === this.coursewareIndex) continue;
        const bounds = this.pdfReading.pages[page.index];
        const offset = new Matrix3x2(1, 0, 0, 1, bounds.Left - active.Left, bounds.Top - active.Top);
        for (const stroke of this.courseware.pageDocument(page.index).Strokes) {
          committed.push(sceneCommandForStroke(stroke, this.inkSmoothEnabled, offset));
        }
      }
    }
    const scene = buildSceneFromCommands(
      committed, null, selection, matrixToArray(this.controller.ViewTransform),
      previewCommands, marquee
    );
    scene.LiveInk = this.liveCommands.get(this.controller.ActiveStroke, this.inkSmoothEnabled);
    scene.Laser = this.controller.LaserTrail;
    const renderStart = this.renderHudOpen ? Date.now() : 0;
    this.renderer.render(scene, Invalidation.full());
    if (this.renderHudOpen) this.sampleRenderHud(renderStart, document.Count, committed.length);
    this.drawLassoOverlay();
    this.drawDotAnimations();
    this.ensureDotTimer();
    this.updateAssistantCardPosition();
  }

  private canReplaceCourseware(): boolean {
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

  private async openCourseware(external: boolean = false, incoming: IncomingCourseware | null = null): Promise<void> {
    this.controller.FlushTouchLift();
    const storage = this.storage;
    if (storage === null || this.coursewareBusy || this.presentationWindowChanging ||
      this.coursewarePasswordOpen || this.pdfExportBusy) return;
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
        fileSuffixFilters: [t('dialogs.picker.coursewareFilter')]
      });
      if (uris.length === 0) return;
      let name = incoming === null ? coursewareFileName(uris[0]) : incomingFileLabel(JSON.stringify(incoming));
      const ext = incoming?.format ?? name.split('.').pop()?.toLowerCase() ?? '';
      if (incoming !== null && !name.toLowerCase().endsWith('.' + ext)) name += '.' + ext;
      if (ext !== 'pdf' && !OFFICE_TYPES.includes(ext)) {
        throw new Error(t('dialogs.toast.chooseCoursewareType'));
      }
      if (external) {
        await this.openExternalCourseware(uris[0], name, ext);
        return;
      }

      relative = 'courseware-' + util.generateRandomUUID() + '.' + ext;
      const path = storage.fullPathPublic(relative);
      const original: SourceDocument = { uri: uris[0], fileId: '' };
      const fingerprint = await importCoursewareFile(uris[0], path, true, ext === 'pdf' ? 0 : MAX_DOCUMENT, original);
      if (this.mode === 'courseware' && fingerprint === this.coursewareKey) return;
      if (ext === 'pdf') {
        keepFile = await this.openPdfCourseware(path, fingerprint, name, '', original);
      } else {
        this.officeRendererMounted = true;
        const allow = await allowsOfficeRecovery(path, ext);
        const archive = await this.restoreCoursewareBundle(fingerprint, ext, allow);
        if (archive === null) return;
        let candidate: image.PixelMap | null = null;
        try {
          const first = await this.officeSource.open(path, ext, archive.session.CurrentIndex);
          candidate = first.page.bitmap;
          archive.requireCount(first.count);
          if (!this.canReplaceCourseware()) {
            await this.officeSource.discard();
            return;
          }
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
      const message = e instanceof RangeError ? t('app.office.fileTooLarge') :
        ((e as Error).message || t('dialogs.toast.coursewareOpenFailed'));
      promptAction.showToast({ message: message, duration: 2800 });
    } finally {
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
    original: SourceDocument | null): Promise<boolean> {
    const source = new PdfPageSource();
    const status = source.open(path, password);
    if (status === PdfOpenResult.PasswordRequired) {
      this.pendingPdfPath = path;
      this.pendingPdfKey = fingerprint;
      this.pendingPdfName = name;
      this.pendingPdfOriginal = original;
      this.coursewarePasswordError = this.coursewarePasswordOpen;
      this.coursewarePasswordOpen = true;
      return true;
    }
    if (status !== PdfOpenResult.Opened) {
      throw new Error(status === PdfOpenResult.Unavailable ? t('app.pdf.renderServiceUnavailable') : t('app.pdf.openInvalid'));
    }
    this.coursewarePasswordError = false;
    let sourcePath = path;
    let imageMap: image.PixelMap | null = null;
    let accepted = false;
    try {
      const count = source.PageCount;
      const allow = password.length === 0 && source.allowsRecovery(path);
      const archive = await this.restoreCoursewareBundle(fingerprint, 'pdf', allow);
      if (archive === null) return false;
      archive.requireCount(count);
      if (allow) sourcePath = await this.loadEditablePdfInk(path, source, archive);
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
      imageMap = source.renderPage(index);
      if (imageMap === null) throw new Error(t('app.pdf.renderPageFailed'));
      if (!this.canReplaceCourseware()) return false;

      this.startCourseware(archive, count, index, name, 'pdf', !allow, imageMap);
      accepted = true;
      this.pdfSource = source;
      this.coursewareSourcePath = sourcePath;
      this.originalDocument = original;
      if (sourcePath !== path) this.deleteImportedPdf(path);
      this.openedPdfPassword = password;
      this.pdfHistory = new UndoStack();
      this.controller.BindDocument(session.Current, this.pdfHistory);
      this.pdfPageSizes = sizes;
      if (this.officeRendererMounted) await this.officeSource.close();
      return true;
    } finally {
      if (!accepted) {
        source.close();
        if (sourcePath !== path) this.deleteImportedPdf(sourcePath);
        if (imageMap !== null) await imageMap.release();
      }
    }
  }

  private async loadEditablePdfInk(path: string, source: PdfPageSource, archive: CoursewareRecovery): Promise<string> {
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
      const identities: string[] = [];
      restored.pages.forEach((strokes: InkStroke[], index: number) => {
        for (const stroke of strokes) identities.push(index + '/' + (stroke.FileId ?? ''));
      });
      archive.requirePdfInk(indices.length === records.length ? identities : null);
      if (indices.length === 0) return path;
      cleanPath = path + '.editable.pdf';
      this.writePdfBytes(cleanPath, await this.officeSource.stripPdfInk(indices));
      const count = source.PageCount;
      if (source.open(cleanPath) !== PdfOpenResult.Opened || source.PageCount !== count) {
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
        source.open(path);
        this.deleteImportedPdf(cleanPath);
      }
      return path;
    }
  }

  private async unlockCoursewarePdf(): Promise<void> {
    if (!this.coursewarePasswordOpen || this.coursewareBusy) return;
    this.coursewareBusy = true;
    try {
      const accepted = await this.openPdfCourseware(this.pendingPdfPath, this.pendingPdfKey, this.pendingPdfName,
        this.coursewarePassword, this.pendingPdfOriginal);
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
    this.coursewarePassword = '';
    this.coursewarePasswordOpen = false;
    this.coursewarePasswordError = false;
  }

  private deleteImportedPdf(path: string): void {
    if (path) this.storage?.delete(path.substring(path.lastIndexOf('/') + 1));
  }

  private startCourseware(archive: CoursewareRecovery, count: number, index: number,
    name: string, kind: string, protectedSource: boolean, bitmap: image.PixelMap): void {
    this.resetOfficePage();
    this.closePdfSearch();
    this.pdfOrganizerOpen = false;
    this.clearPdfReading();
    if (this.mode === 'courseware') {
      this.detachCoursewareRecovery(true);
      this.pdfSource.close();
      this.deleteImportedPdf(this.coursewareSourcePath);
      this.coursewareSourcePath = '';
      this.openedPdfPassword = '';
      this.closeAssistant();
    } else {
      this.coursewareFromBoard = this.boardOpen;
      this.coursewareFromSideBoard = this.boardOpen && this.sideBoardOpen;
      this.coursewareReturn = new CoursewareReturn(this.controller, this.selectedId);
      if (this.boardOpen) this.exitBoard();
      this.annotateDocument = this.controller.Document;
      this.annotateView = this.controller.ViewTransform;
    }
    const session = archive.session;
    if (session.PageCount === 0) session.open(count);
    session.goto(index);
    archive.activate();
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
    this.pptActive = true;
    if (archive.unavailable || !archive.writable) this.notifyRecoveryFailure();
    this.controller.BindDocument(session.Current);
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
      index === this.coursewareIndex || index < 0 || index >= this.coursewareCount) return;
    this.controller.FlushTouchLift();
    if (this.pdfReading !== null) {
      this.jumpPdfPage(index);
      return;
    }
    this.coursewareBusy = true;
    try {
      const page = this.coursewareKind === 'pdf' ? null : await this.officeSource.render(index);
      const bitmap = page?.bitmap ?? this.pdfSource.renderPage(index);
      if (bitmap === null) throw new Error('无法渲染课件页面');
      this.closeAssistant();
      this.courseware.goto(index);
      this.coursewareIndex = index;
      this.resetCoursewareViewport();
      this.controller.BindDocument(this.courseware.Current, this.coursewareKind === 'pdf' ? this.pdfHistory : null);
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
    return documentViewport(this.windowWidth, this.windowHeight, this.presentationFullscreen, this.collapsed,
      this.coursewareKind === 'pdf' && this.pdfSearchOpen);
  }

  private zoomCourseware(factor: number, x: number = this.documentViewport().centerX,
    y: number = this.documentViewport().centerY): void {
    if (this.mode !== 'courseware' || this.coursewareKind === 'pdf' || !Number.isFinite(factor) || factor <= 0) return;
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

  private handleOfficeAxis(event: AxisEvent): void {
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
    this.coursewareZoom = 1;
    this.coursewarePanX = 0;
    this.coursewarePanY = 0;
    this.coursewarePinchScale = 1;
  }

  private fitCourseware(): void {
    this.controller.FlushTouchLift();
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
    this.detachCoursewareRecovery(true);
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
    if (previous !== null && previous.restore(this.controller)) this.selectedId = previous.selectedId;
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
      this.controller.BindDocument(this.courseware.Current);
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
    this.pdfReading = null;
    this.pdfReadingMode = 0;
    this.controller.CommitAcrossPages = null;
    this.pdfPanPoints.clear();
    if (this.pdfRenderTimer >= 0) clearTimeout(this.pdfRenderTimer);
    this.pdfRenderTimer = -1;
    const released = Array.from(this.pdfBitmaps.values());
    this.pdfBitmaps.clear();
    this.pdfReadingImages = [];
    setTimeout(() => released.forEach(bitmap => { void bitmap.release(); }), 100);
  }

  private setPdfReadingMode(mode: number): void {
    if (this.coursewareKind !== 'pdf' || this.coursewareBusy || this.pdfExportBusy || this.pdfPageSizes.length === 0) return;
    this.controller.FlushTouchLift();
    if (this.controller.ActiveStroke !== null) return;
    this.clearPdfReading();
    this.pdfReadingMode = mode;
    if (mode === 0) {
      this.controller.Palm.PptGestureEligible = this.settings.behavior.isEnableFingerGestureSlideShowControl;
      const bitmap = this.pdfSource.renderPage(this.coursewareIndex);
      if (bitmap !== null) this.replaceCoursewareBitmap(bitmap);
      else this.updateCoursewareTransform();
      return;
    }
    this.pdfReading = new PdfReadingLayout(this.pdfPageSizes, mode, mode === 2 && this.pdfSingleCover,
      this.pdfWideGutter ? 160 : 36);
    this.controller.Palm.PptGestureEligible = false;
    this.pdfZoom = Math.min(1, Math.max(0.05, (this.documentViewport().width - 12) / this.pdfReading.width));
    this.controller.CommitAcrossPages = (strokes: InkStroke[]) => this.commitPdfStroke(strokes);
    this.jumpPdfPage(this.coursewareIndex);
  }

  private jumpPdfPage(index: number): void {
    const layout = this.pdfReading;
    if (layout === null) return;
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
    this.pdfView.M31 += dx;
    this.pdfView.M32 += dy;
    this.updatePdfReading(true);
  }

  private zoomPdf(factor: number, x: number, y: number): void {
    if (this.pdfReading === null || this.controller.ActiveStroke !== null || !Number.isFinite(factor) || factor <= 0) return;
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
    const bottom = viewport.top + viewport.height - (this.mobileWorkspace() ? 8 : 100);
    view.M32 = Math.max(Math.min(viewport.top, bottom - layout.height * zoom), Math.min(viewport.top, view.M32));
    if (choosePage) this.setPdfActivePage(layout.nearest((viewport.centerX - view.M31) / zoom,
      (viewport.centerY - view.M32) / zoom));
    const active = layout.pages[this.coursewareIndex];
    this.controller.ViewTransform = new Matrix3x2(zoom, 0, 0, zoom, view.M31 + active.Left * zoom, view.M32 + active.Top * zoom);
    const visible = layout.visible(-view.M32 / zoom, (this.windowHeight - view.M32) / zoom);
    const bitmaps: PdfReadingImage[] = [];
    for (const index of visible) {
      const bitmap = this.pdfBitmaps.get(index);
      if (bitmap === undefined) continue;
      const page = layout.pages[index];
      bitmaps.push({ index, bitmap, x: page.Left * zoom + view.M31, y: page.Top * zoom + view.M32,
        width: page.width() * zoom, height: page.height() * zoom });
    }
    this.pdfReadingImages = bitmaps;
    this.updatePdfHighlights();
    this.refreshScene();
    if (this.pdfRenderTimer < 0) {
      this.pdfRenderTimer = setTimeout(() => this.renderPdfReading(), 16);
    }
  }

  private renderPdfReading(): void {
    this.pdfRenderTimer = -1;
    const layout = this.pdfReading;
    if (layout === null) return;
    const visible = layout.visible(-this.pdfView.M32 / this.pdfZoom,
      (this.windowHeight - this.pdfView.M32) / this.pdfZoom);
    const visibleSet = new Set<number>(visible);
    this.pdfBitmaps.forEach((bitmap: image.PixelMap, index: number) => {
      if (!visibleSet.has(index)) {
        this.pdfBitmaps.delete(index);
        setTimeout(() => { void bitmap.release(); }, 100);
      }
    });
    let changed = false;
    for (const index of visible) {
      if (this.pdfBitmaps.has(index)) continue;
      const bitmap = this.pdfSource.renderPage(index);
      if (bitmap !== null) {
        this.pdfBitmaps.set(index, bitmap);
        changed = true;
      }
    }
    if (changed) this.updatePdfReading(false);
  }

  private async loadPdfThumbnail(index: number): Promise<image.PixelMap | null> {
    const bitmap = this.coursewareKind === 'pdf' ? this.pdfSource.renderPage(index) :
      (await this.officeSource.thumbnail(index)).bitmap;
    if (bitmap === null) return null;
    let release = false;
    try {
      const size = bitmap.getImageInfoSync().size;
      const strokes = this.courseware.pageDocument(index).Strokes;
      const scale = Math.min(1, 100 / Math.max(size.width, size.height));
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

  private routePdfReading(type: TouchType, sample: PointerSample): boolean {
    const layout = this.pdfReading;
    if (layout === null) return false;
    if (this.controller.Tool === InkTool.Pan) {
      const points = this.pdfPanPoints;
      if (type === TouchType.Down && points.size < 2) {
        points.set(sample.Id, sample);
      } else if (type === TouchType.Move) {
        const previous = points.get(sample.Id);
        if (previous === undefined) return true;
        const second = Array.from(points.values()).find(pointer => pointer.Id !== sample.Id);
        points.set(sample.Id, sample);
        if (second !== undefined) {
          const distance = Math.hypot(previous.X - second.X, previous.Y - second.Y);
          const next = Math.hypot(sample.X - second.X, sample.Y - second.Y);
          if (distance > 6) this.zoomPdf(next / distance, (previous.X + second.X) / 2, (previous.Y + second.Y) / 2);
          this.movePdf((sample.X - previous.X) / 2, (sample.Y - previous.Y) / 2);
        } else this.movePdf(sample.X - previous.X, sample.Y - previous.Y);
      } else {
        points.delete(sample.Id);
      }
      return true;
    }
    if (type === TouchType.Down && this.controller.ActiveStroke === null) {
      this.setPdfActivePage(layout.nearest((sample.X - this.pdfView.M31) / this.pdfZoom,
        (sample.Y - this.pdfView.M32) / this.pdfZoom));
      const page = layout.pages[this.coursewareIndex];
      this.controller.ViewTransform = new Matrix3x2(this.pdfZoom, 0, 0, this.pdfZoom,
        this.pdfView.M31 + page.Left * this.pdfZoom, this.pdfView.M32 + page.Top * this.pdfZoom);
    }
    return false;
  }

  private commitPdfStroke(strokes: InkStroke[]): boolean {
    const layout = this.pdfReading;
    if (layout === null || strokes.length !== 1) return false;
    const parts: PdfStrokePart[] = layout.split(strokes[0], this.coursewareIndex);
    if (parts.length === 0) return false;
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
    // 桌面/2in1：按住 Ctrl 框选直接进入魔法套索（触摸设备仍走入口/Q）。
    if (!this.lassoArmed && this.ctrlHeld && type === TouchType.Down) {
      this.lassoArmed = true;
      this.lassoPoints = [];
      this.lassoActive = false;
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
  // ---- 画板三栏底栏命令 ----
  private cycleBoardBackground(): void {
    this.setBoardPaper(((this.boardBackground + 1) % 7) as BoardBackground);
  }

  private async confirmPageRemoval(): Promise<void> {
    if (!this.boardOpen || this.board.PageCount <= 1) return;
    const target = this.board.Current;
    try {
      const answer = await this.getUIContext().getPromptAction().showDialog({
        title: t('board.page.deleteTitle'), message: t('board.page.deleteMessage'),
        buttons: [{ text: t('dialogs.common.cancel'), color: '#0067C0' }, { text: t('dialogs.common.delete'), color: '#B42318' }]
      });
      if (answer.index === 1 && this.boardOpen && this.board.Current === target &&
        this.board.removePage(this.boardIndex)) this.syncBoard();
    } catch {}
  }

  private handleMobileCommand(id: string): void {
    const previous = this.mobileSheet;
    this.mobileSheet = '';
    this.toolsOpen = false;
    if (id === 'dismiss') return;
    const paletteWasOpen = this.paletteOpen;
    this.paletteOpen = false;
    if (id !== 'shapes') this.shapeOpen = false;
    if (id === 'pen' || id === 'highlighter') {
      const alreadySelected = this.selectedId === id;
      this.handleAction(id);
      this.paletteOpen = alreadySelected && !paletteWasOpen;
    } else if (id === 'eraser' || id === 'eraserOptions') {
      if (id === 'eraserOptions' || this.selectedId.startsWith('eraser')) this.mobileSheet = 'eraser';
      else this.handleAction(this.settings.canvas.eraserType === 2 ? 'eraserStroke' : 'eraserCircle');
    } else if (id === 'more') {
      this.mobileSheet = 'more';
    } else if (id === 'pages') {
      if (this.boardOpen) this.mobileSheet = 'pages';
      else if (this.coursewareKind === 'pdf') this.pdfOrganizerOpen = true;
      else if (this.isPresentation() || this.isWord()) void this.openOfficeSlides();
      else this.mobileSheet = 'documentPages';
    } else if (id.startsWith('jump:')) {
      const index = Number(id.slice(5));
      if (this.boardOpen && index >= 0 && index < this.board.PageCount) this.boardNavigate(index - this.boardIndex);
      else if (this.mode === 'courseware') void this.showCoursewarePage(index);
    } else if (id === 'layerPrev' || id === 'layerNext' || id === 'layerAdd') {
      if (id === 'layerAdd') this.addBoardLayer();
      else this.switchBoardLayer(this.activeInkLayer + (id === 'layerNext' ? 1 : -1));
      this.mobileSheet = previous;
    } else if (id === 'clonePage') {
      this.cloneSelectionToNewPage();
    } else if (id === 'mouse') {
      this.controller.Tool = InkTool.Pan;
      this.selectedId = 'mouse';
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
  }

  private handleBoardCommand(id: string): void {
    if (id === 'boardTools') {
      this.toolsOpen = !this.toolsOpen;
      return;
    }
    if (id === 'boardSelect') {
      this.handleAction('select');
      return;
    }
    if (id === 'pagePrev') {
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
    } else if (id === 'pageRemove') {
      void this.confirmPageRemoval();
    } else if (id === 'clearPage') {
      this.clearBoardPage();
    } else if (id === 'bgCycle') {
      this.cycleBoardBackground();
    } else if (id === 'insertImage') {
      this.insertBoardImage();
    } else if (id === 'insertVideo') {
      this.insertBoardVideo();
    } else if (id === 'save') {
      this.saveBoard();
    } else if (id === 'open') {
      this.loadBoard();
    } else if (id === 'exit') {
      this.exitBoard();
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

  private handleAction(id: string): void {
    if (this.mode === 'courseware' && (this.coursewareBusy || this.coursewarePasswordOpen || this.pdfExportBusy)) return;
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
    if (id === 'paperScan') {
      this.toolsOpen = false;
      this.officeRendererMounted = true;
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
      this.pdfOrganizerOpen = true;
      return;
    }
    if (id === 'boardCloud') {
      this.toolsOpen = false;
      this.cloudOpen = true;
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
    if (id === 'pen') {
      this.controller.Tool = InkTool.Pen;
      this.controller.CurrentAttributes.IsHighlighter = false;
      this.paletteHighlighter = false;
      this.paletteOpen = true;
      this.selectedId = 'pen';
    } else if (id === 'laser') {
      this.controller.Tool = InkTool.Laser;
      this.toolsOpen = false;
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.selectedId = 'laser';
    } else if (id === 'highlighter') {
      this.controller.Tool = InkTool.Highlighter;
      this.controller.CurrentAttributes.IsHighlighter = true;
      this.paletteHighlighter = true;
      this.paletteOpen = true;
      this.selectedId = 'highlighter';
    } else if (id === 'shapes') {
      this.shapeOpen = !this.shapeOpen;
    } else if (id === 'eraserCircle') {
      this.controller.Tool = InkTool.Eraser;
      this.controller.EraserMode = InkEraserMode.Area;
      this.settings.canvas.eraserType = 1;
      this.persistSettings();
      this.selectedId = id;
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'eraserStroke') {
      this.controller.Tool = InkTool.Eraser;
      this.controller.EraserMode = InkEraserMode.WholeStroke;
      this.settings.canvas.eraserType = 2;
      this.persistSettings();
      this.selectedId = id;
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'eraserLasso') {
      // G1 套索擦：会话级模式（不落 eraserType 设置；与 C# EraserPalette 套索入口一致）。
      this.controller.Tool = InkTool.Eraser;
      this.controller.EraserMode = InkEraserMode.Lasso;
      this.selectedId = id;
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'select') {
      this.controller.Tool = InkTool.Select;
      this.selectedId = id;
      this.paletteOpen = false;
      this.shapeOpen = false;
    } else if (id === 'mouse') {
      this.enterMouseMode();
    } else if (id === 'fingerMode') {
      this.toggleFingerMode();
    } else if (id === 'exit') {
      this.requestExit();
    } else if (id === 'clear' || id === 'clearAndMouse') {
      if (this.controller.Document.Count > 0 && this.pendingYesNo !== id) {
        this.yesNoMessage = t('app.shell.clearInkConfirm');
        this.pendingYesNo = id;
        this.yesNoOpen = true;
        return;
      }
      this.pendingYesNo = '';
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
    } else if (id === 'toggleCollapse') {
      animateMotion(this.getUIContext(), this.isMotionReduced(), MOTION_STANDARD, () => {
        this.collapsed = !this.collapsed;
        if (this.mobileWorkspace()) this.updateCoursewareTransform();
        if (this.selectionToolbarOpen) this.updateSelectionToolbarPosition();
      });
    } else if (id === 'fold') {
      animateMotion(this.getUIContext(), this.isMotionReduced(), MOTION_STANDARD, () => {
        this.collapsed = true;
      });
    } else if (id === 'gesture') {
      this.selectedId = 'gesture';
    } else if (id === 'tools') {
      this.paletteOpen = false;
      this.shapeOpen = false;
      this.toolsOpen = !this.toolsOpen;
      this.selectedId = 'tools';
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
    } else if (id === 'settings') {
      this.toolsOpen = false;
      this.settingsPage = SettingsPage.General;
      this.settingsQuery = '';
      this.settingsCategoryOpen = false;
      this.settingsOpen = true;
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
      this.selectedId = id;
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
        this.handleAction('eraserCircle');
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
