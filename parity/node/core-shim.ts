// Node 向量运行器专用：把 `@inkcanvas/core` 映射到 core HAR 的纯逻辑导出。
// ArkTS 侧使用 harmony/core/Index.ets（oh-package main），本文件不参与 HAP 构建。
export const MODULE: string = 'core';
export { BoardArchive, VerifiedBoardPdf } from '../../harmony/core/src/main/ets/persistence/BoardArchive';
export type { BoardPdfVerifier } from '../../harmony/core/src/main/ets/persistence/BoardArchive';
export { MAX_BOARD_BYTES, readBoardZip } from '../../harmony/core/src/main/ets/persistence/BoardZip';
export { AI_CARD_CONTENT_TYPE } from '../../harmony/core/src/main/ets/assistant/PasteBackModel';
export { FORMULA_MAX_EDITABLE, FORMULA_MAX_LENGTH } from '../../harmony/core/src/main/ets/assistant/FormulaSymbols';
export { compressTargetSize } from '../../harmony/core/src/main/ets/imaging/CompressMath';
export { InkPoint } from '../../harmony/core/src/main/ets/ink/InkPoint';
export { isUnconfirmedLiftHook } from '../../harmony/core/src/main/ets/ink/InkPrediction';
export { InkColor, packArgb, unpackArgb, withAlphaArgb } from '../../harmony/core/src/main/ets/ink/InkColor';
export { StrokeAttributes, TaperKind, PenNib, strokeAttributesEffective } from '../../harmony/core/src/main/ets/ink/StrokeAttributes';
export {
  effectiveWidths, applyTaperAt, createTaperProfile, TaperProfile,
  NoneTaperProfile, VelocityTaperProfile, TailTaperProfile, SimulatedPressureTaperProfile
} from '../../harmony/core/src/main/ets/ink/TaperProfile';
export { OneEuroFilter } from '../../harmony/core/src/main/ets/ink/OneEuroFilter';
export { toTaperKind, toPenStyle, toEraserRadius, menuCatalogProbe } from '../../harmony/core/src/main/ets/settings/OriginalMenuCatalog';
export { InkBrush, INK_WASH_PEN_STYLE, isRegularInkStyle, regularInkStyle, inkBrushColor,
  ERASER_DIAMETERS } from '../../harmony/core/src/main/ets/settings/OriginalMenuCatalog';
export { WASH_CHUNK, WASH_OPACITY, washOptions, washKey, usesInkWash, extendWashArcs, buildWashChunk } from '../../harmony/core/src/main/ets/ink/InkWashGeometry';
export type { InkWashChunk } from '../../harmony/core/src/main/ets/ink/InkWashGeometry';
export type { InkWashOptions } from '../../harmony/core/src/main/ets/settings/AppSettings';
export { InkStroke, Rect, SelectionFrameState, strokeBounds, setTaperAndWidths, strokeTaperProbe } from '../../harmony/core/src/main/ets/ink/InkStroke';
export type { StrokePointInput, StrokeTaperSampleInput, StrokeTaperProbeResult } from '../../harmony/core/src/main/ets/ink/InkStroke';
export { InkDocument, documentHitTestPoint, documentHitTestRect, documentEraseAt, documentBounds } from '../../harmony/core/src/main/ets/ink/InkDocument';
export type { DocumentStrokeInput, DocumentEraseResult } from '../../harmony/core/src/main/ets/ink/InkDocument';
export { buildSegmentOutline, buildUnionContours, buildOutlineFlat, signedAreaOfFlat } from '../../harmony/core/src/main/ets/ink/StrokeGeometry';
export { eraseDisc, eraseDiscSummary, EraseOutcome } from '../../harmony/core/src/main/ets/ink/StrokeEraser';
export { UndoStack, simulateUndo } from '../../harmony/core/src/main/ets/history/UndoStack';
export {
  Point2, Matrix3x2, identityMatrix, matrixFromArray, matrixToArray, multiplyMatrix,
  transformPointByMatrix, createTranslationMatrix, createScaleMatrix, createRotationMatrix,
  invertMatrix, matrixEquals
} from '../../harmony/core/src/main/ets/math/Matrix3x2';
export {
  SelectionHandle, HANDLE_RADIUS, ROTATE_OFFSET, rotateHandlePositionRect, hitTestRect,
  dragMatrixRect, selectionHitTest, selectionDragMatrix, rotateHandlePosition
} from '../../harmony/core/src/main/ets/selection/SelectionGeometry';
export { placeToolbar, boardDockLayout } from '../../harmony/core/src/main/ets/selection/LayoutHelpers';
export { LassoGeometry, SelectionRegion } from '../../harmony/core/src/main/ets/selection/LassoGeometry';
export type { LassoPoint } from '../../harmony/core/src/main/ets/selection/LassoGeometry';
export { BoardViewportPinch, TwoFingerManipulator, simulateTwoFinger } from '../../harmony/core/src/main/ets/ink/TwoFingerManipulator';
export { measurePalmContact, findPalmThreshold, PALM_CALIBRATION_SAMPLES, PalmCalibrationSample,
  PalmCalibrationSession } from '../../harmony/core/src/main/ets/input/TouchCalibration';
export { MatrixTransformCenterPointOptions, resolvePivot } from '../../harmony/core/src/main/ets/ink/MatrixTransformCenter';
export { TouchIntent, TouchDecision, measureContactWidth, boundsWidth, classifyContact } from '../../harmony/core/src/main/ets/input/TouchContactClassifier';
export { PalmRejector, OverlayPointerKind, simulatePalm } from '../../harmony/core/src/main/ets/input/PalmRejector';
export { ReplayClock, simulateReplayClock } from '../../harmony/core/src/main/ets/replay/ReplayClock';
export { InkReplaySession, replayVisibleCounts } from '../../harmony/core/src/main/ets/replay/InkReplaySession';
export { blendOver } from '../../harmony/core/src/main/ets/imaging/PixelCompositing';
export { AppTheme, getMainWindowTheme, getBoardTheme } from '../../harmony/core/src/main/ets/theming/ThemeResolver';
export { AppVersion, parseVersion, compareVersions } from '../../harmony/core/src/main/ets/versioning/AppVersion';
export { mayInstallSilently } from '../../harmony/core/src/main/ets/update/UpdatePolicy';
export { ReleaseInfo, parseLatest, parseNewestStable } from '../../harmony/core/src/main/ets/update/ReleaseFeed';
export { parseSettings, stringifySettings, settingsRoundtrip } from '../../harmony/core/src/main/ets/persistence/SettingsCodec';
export { parseIcink, stringifyIcink, icinkRoundtrip } from '../../harmony/core/src/main/ets/persistence/IcinkCodec';
export { parseBoardPack, stringifyBoardPack, boardRoundtrip, boardSlideId, boardSlideSize, boardImageFitsSlide }
  from '../../harmony/core/src/main/ets/persistence/BoardPackCodec';
export { parsePptManifest, stringifyPptManifest, pptManifestRoundtrip } from '../../harmony/core/src/main/ets/persistence/PptManifestCodec';
export { ShapeKind, generateSolid, isTwoStepSolid, solidBaseEnd, GridShapeOptions, isGridShape, polygonSides, generate, generateCuboidDepth, generateHyperbolaBranches, generateCuboid, isHyperbola, hasHyperbolaFoci, hasHyperbolaAsymptotes, stroke, snapParallelEnd } from '../../harmony/core/src/main/ets/shapes/ShapeGenerator';
export { RecognizedShape, recognize, recognizeHeld, adjustHeldRecognition, recognizeStrokes } from '../../harmony/core/src/main/ets/recognition/ShapeRecognizer';
export type { RecognitionSummary } from '../../harmony/core/src/main/ets/recognition/ShapeRecognizer';
// Tests compare stable message keys without loading the HarmonyOS system locale.
export function t(key: string): string { return key; }
export { AssistantProtocol, assistantProviderBody, assistantEndpoint, assistantHeaders } from '../../harmony/core/src/main/ets/assistant/AssistantWire';
export { AssistantMode, AssistantRole, AssistantEventType, emptyEvent } from '../../harmony/core/src/main/ets/assistant/AssistantTypes';
export { SseParser } from '../../harmony/core/src/main/ets/assistant/SseParser';
export { PdfPageGeometry } from '../../harmony/core/src/main/ets/pdf/PdfLayout';
export { PdfPagePlan } from '../../harmony/core/src/main/ets/pdf/PdfPagePlan';
export { pdfHighlight, pdfSearchIndex } from '../../harmony/core/src/main/ets/pdf/PdfNavigation';
export { decodePdfInkSummary, encodePdfInk, encodePdfInkCooperatively } from '../../harmony/core/src/main/ets/pdf/PdfInkCodec';
export { SmartScriptMode, smartScriptOptions, isHandwritingStroke, isRawSmartScriptInk, refineSmartScriptOnline,
  refineSmartScriptStrokes, adjustSmartScriptSpacing } from '../../harmony/core/src/main/ets/ink/SmartScriptEngine.ts';
export { SmartScriptStyle } from '../../harmony/core/src/main/ets/ink/SmartScriptStyle.ts';
export { SMART_SCRIPT_ONLINE_STROKE_POINTS, refineStableSmartScriptBatch, calculateSmartScriptBatch,
  refineStableSmartScriptOnline } from '../../harmony/core/src/main/ets/ink/SmartScriptOnline.ts';
export { makeSmartScriptRequest, computeSmartScriptRequest, readSmartScriptResult, shouldQueueSmartScript } from
  '../../harmony/core/src/main/ets/ink/SmartScriptBatchTransfer.ts';
export { collectNearbyScriptStrokes } from '../../harmony/core/src/main/ets/ink/SmartScriptBatchBudget.ts';
export { refineReaderPen } from '../../harmony/core/src/main/ets/ink/SmartScriptReader.ts';
export type { ReaderInkOptions } from '../../harmony/core/src/main/ets/ink/SmartScriptReader.ts';
export { StrokePathMode } from '../../harmony/core/src/main/ets/ink/StrokePathBuilder.ts';
export { PressureCurve, PressureCalibration, evaluatePressureCurve } from '../../harmony/core/src/main/ets/ink/PressureCurve.ts';
