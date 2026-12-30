export const MODULE: string = 'ink';
export { Invalidation, InkScene } from './src/main/ets/Renderer';
export type { DrawCommand, LiveInkFrame, LaserPoint, SelectionOverlay, AdvancedSelectionOverlay } from './src/main/ets/Renderer';
export type { InkRenderer, HandlePoint } from './src/main/ets/Renderer';
export { buildScene, buildSceneFromCommands, CommittedStrokeCommands, LiveStrokeCommands, sceneCommandForStroke, sceneSummary } from './src/main/ets/SceneBuilder';
export type { SceneStrokeInput, ScenePointInput, SceneSelectionInput, SceneSummaryResult } from './src/main/ets/SceneBuilder';
export { InkController, runControllerScenario, transformStroke } from './src/main/ets/InkController';
export { AdvancedSelectionMode, AdvancedSelectionState } from './src/main/ets/AdvancedSelection';
export { fallbackGroupId, rekeyClones, transformGeometry } from './src/main/ets/ShapeGroups';
export { SmartScriptApplyResult, SmartScriptMorphEvent } from './src/main/ets/InkController';
export type { SmartScriptJob } from './src/main/ets/InkController';
export { InkDotAnimation, dotAnimationProbe } from './src/main/ets/InkDotAnimation';
export { InkPlayback, playbackProbe } from './src/main/ets/InkPlayback';
export {
  DrawingObject, LayerAction, sortDrawingObjects, nextLayerOrder, arrangeObjects
} from './src/main/ets/DrawingObject';
export type { ArrangeInput, ArrangeOutput } from './src/main/ets/DrawingObject';
export {
  InkTool,
  InkEraserMode,
  OptionalOperation,
  TransformCenterOption,
  PointerKind,
  PalmTouchMode,
  PointerSample,
  ControllerOptions
} from './src/main/ets/ControllerTypes';
export type {
  ShapeAttributesInput,
  VoidCallback,
  SlideFlipCallback,
  TimeSource,
  AskRemoveAsymptotesCallback,
  ScenarioAttributes,
  ScenarioPoint,
  ScenarioPointer,
  ScenarioSeed,
  ScenarioAdvanced,
  ScenarioPalm,
  ScenarioInitial,
  ScenarioOp,
  ControllerScenario,
  ControllerTraceStep,
  ControllerStrokeSummary,
  ControllerFrameSummary,
  ControllerFinalState,
  ControllerScenarioResult,
  ISelectionElement,
  ElementSnapshot
} from './src/main/ets/ControllerTypes';
