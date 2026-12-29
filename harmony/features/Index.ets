export const MODULE: string = 'features';
export { MobilePlugins } from './src/main/ets/plugins/GeneratedPluginCatalog';
export type { MobilePlugin, MobileDependency } from './src/main/ets/plugins/GeneratedPluginCatalog';
export { planBoardCapture, planBoardSelectionPng, boardDocumentBounds, boardPageRaster, boardPageDrawItems, editableBoardPdfLayers }
  from './src/main/ets/board/BoardCapture';
export type { BoardCapturePlan, BoardPageRaster, BoardPageDrawItem, BoardSelectionPngPlan } from './src/main/ets/board/BoardCapture';
export { planBoardPaint } from './src/main/ets/board/BoardPaintOrder';
export type { BoardPaintOrder } from './src/main/ets/board/BoardPaintOrder';
export {
  readTransform,
  readTransformArray,
  writeTransform,
  appendTransform,
  hitBoardFrame,
  sameTransform,
  transformedBounds,
  renderMatrix,
  renderMatrix4Values
} from './src/main/ets/board/BoardElementMath';
export {
  BoardBackground,
  BoardPage,
  BoardDocument,
  backgroundName,
  boardPaper,
  boardDocumentSummary,
  boardRoundtrip,
  boardSavePageProbe,
  boardPageOpsProbe
} from './src/main/ets/board/BoardDocument';
export type { BoardAsset, BoardPageInput, BoardDocumentSummary, BoardSavePageProbe, BoardPageCounts } from './src/main/ets/board/BoardDocument';
export {
  BoardElementHistory,
  snapshotGeometry,
  sameGeometry,
  applyGeometry,
  recordTransform,
  elementTransformProbe
} from './src/main/ets/board/BoardElementHistory';
export type { ElementGeometry, ElementAssetLike, ElementUndoEntry } from './src/main/ets/board/BoardElementHistory';
export { BoardSelectionElement, boardElementSelectionProbe } from './src/main/ets/board/BoardSelectionElement';
export { CoursewareSession, coursewareNavigate, coursewareManifestSummary, recommendedPollIntervalMs } from './src/main/ets/courseware/CoursewareSession';
export type { CoursewareBundle, CoursewarePageFile, CoursewareSummary } from './src/main/ets/courseware/CoursewareSession';
export { CoursewareRecovery } from './src/main/ets/courseware/CoursewareRecovery';
export { CountdownEngine, countdownInterval, countdownDisplay, countdownTick } from './src/main/ets/tools/CountdownEngine';
export type { CountdownTickResult } from './src/main/ets/tools/CountdownEngine';
export { LotteryEngine, lotterySequence } from './src/main/ets/tools/LotteryEngine';
export type { LotteryDraw } from './src/main/ets/tools/LotteryEngine';
export { parseRoster, splitFields, rosterProbe } from './src/main/ets/tools/ClassroomRoster';
export { normalizeExpression, compileExpression, FormatError } from './src/main/ets/analytic/MathExpression';
export type { Evaluator, CompiledExpression } from './src/main/ets/analytic/MathExpression';
export {
  PlotKind, CompiledPlotKind, createDefaultPlotDefinition, validatePlotDefinition, compilePlot
} from './src/main/ets/analytic/PlotCompiler';
export type { PlotDefinition, CompiledPlot } from './src/main/ets/analytic/PlotCompiler';
export { samplePlot, PLOT_WIDTH, PLOT_HEIGHT, MAXIMUM_PLOT_POINTS, MAXIMUM_PLOT_EVALUATIONS } from './src/main/ets/analytic/PlotSampler';
export type { PlotPoint, PlotMesh } from './src/main/ets/analytic/PlotSampler';
export {
  applyReplaceRules,
  lotteryDisplayName,
  lotteryFlicker,
  lotteryDrawUnique,
  lotterySplitGroups
} from './src/main/ets/tools/LotteryRoll';
export { plotInk } from './src/main/ets/analytic/PlotInk';
export {
  boardNativeText, insertBoardFormula, editBoardFormula, moveBoardFormula, deleteBoardFormula, hitBoardFormula
} from './src/main/ets/board/BoardNativeText';
export type { BoardNativeText, BoardFormula } from './src/main/ets/board/BoardNativeText';
