// @parity src/InkCanvas.Ink/Rendering/InkSceneRenderer.cs（ArkUI Canvas 实现）
// 已提交墨迹保留在底层 Canvas，活动层只重画变化笔段及其相交内容。
import { WASH_OPACITY } from '@inkcanvas/core';
import type { InkWashChunk } from '@inkcanvas/core';
import type { AdvancedSelectionOverlay, DrawCommand, HandlePoint, Invalidation, InkRenderer, InkScene, LaserPoint,
  LiveInkFrame } from '@inkcanvas/ink';
import type { image } from '@kit.ImageKit';

const MATRIX_EPSILON: number = 1e-6;
const WORLD_BOX_PADDING_VP: number = 1;
const SCREEN_BOX_PADDING_VP: number = 1.5;
const MORPH_AREA_LIMIT_VP2 = 180000;
const MORPH_VIEW_FRACTION = 0.22;
const MORPH_SCAN_COMMAND_LIMIT = 12000;
const MORPH_SCAN_VERTEX_LIMIT = 400000;
const MORPH_SCAN_RASTER_LIMIT = 512;
const MORPH_DRAW_COMMAND_LIMIT = 192;
const MORPH_DRAW_VERTEX_LIMIT = 16000;
const MORPH_DRAW_RASTER_LIMIT = 6;

export interface CanvasRasterLayer {
  Before: number;
  Pixels: image.PixelMap;
  Left: number;
  Top: number;
  Width: number;
  Height: number;
  Alpha: number;
  Transform: number[] | null;
}

interface LocalMorphPlan {
  commands: DrawCommand[];
  raster: CanvasRasterLayer[];
  view: number[];
  dirty: number[];
  inkSlots: number[];
  imageSlots: number[];
  baseVertices: number;
}

export class CanvasInkRenderer implements InkRenderer {
  readonly Kind: string = 'arkui-canvas';
  private committedLayer: CanvasRenderingContext2D;
  private active: CanvasRenderingContext2D;
  private widthVp: number = 0;
  private heightVp: number = 0;

  private cachedView: number[] | null = null;
  private cachedClip: number[] | null = null;
  private cachedCommands: DrawCommand[] = [];
  private cachedRaster: CanvasRasterLayer[] = [];
  private plannedMorph: LocalMorphPlan | null = null;
  private paintedMorph: LocalMorphPlan | null = null;
  private morphBoundsView: number[] | null = null;
  private commandScreenBounds = new WeakMap<DrawCommand, number[] | null>();
  private previousLive: LiveInkFrame | null = null;
  private previousOverlay: number[] | null = null;
  private previousSelection: boolean = false;
  private previousSelectionBounds: number[] | null = null;
  private previousMarquee: number[] | null = null;
  private previousAdvancedSelection: number[] | null = null;

  // Pen Kit 报点预测临时段：世界坐标扁平点列 [x0,y0,x1,y1,...]。
  // 只存在于活动层。抬笔或取消时由宿主清空。
  private prediction: number[] = [];
  private predictionColor: number = 0;
  private predictionWidth: number = 0;

  constructor(committed: CanvasRenderingContext2D, active: CanvasRenderingContext2D) {
    this.committedLayer = committed;
    this.active = active;
  }

  // 更新本帧预测段（世界坐标）。传空数组等价于本帧不绘制预测。
  // 入口自防御：点列必须为偶数个坐标对且全部有限、线宽为正；任一不满足直接丢弃，
  // 避免 NaN/Infinity 脏盒把局部帧降级为全屏重绘或画出发散路径。
  setPrediction(pointsWorld: number[], colorPacked: number, widthWorld: number): void {
    if (pointsWorld.length < 4 || pointsWorld.length % 2 !== 0 || widthWorld <= 0) {
      this.clearPrediction();
      return;
    }
    for (let i = 0; i < pointsWorld.length; i++) {
      if (!Number.isFinite(pointsWorld[i])) {
        this.clearPrediction();
        return;
      }
    }
    this.prediction = pointsWorld;
    this.predictionColor = colorPacked;
    this.predictionWidth = widthWorld;
  }

  clearPrediction(): void {
    this.prediction = [];
    this.predictionColor = 0;
    this.predictionWidth = 0;
  }

  resize(widthVp: number, heightVp: number): void {
    if (this.widthVp === widthVp && this.heightVp === heightVp) return;
    this.widthVp = widthVp;
    this.heightVp = heightVp;
    this.invalidateSurface();
  }

  invalidateSurface(): void {
    this.cachedView = null;
    this.cachedClip = null;
    this.cachedCommands = [];
    this.cachedRaster = [];
    this.plannedMorph = null;
    this.paintedMorph = null;
    this.morphBoundsView = null;
    this.previousLive = null;
    this.previousOverlay = null;
    this.previousSelection = false;
    this.previousSelectionBounds = null;
    this.previousMarquee = null;
    this.previousAdvancedSelection = null;
  }

  render(scene: InkScene, invalidation: Invalidation, raster: CanvasRasterLayer[] = [], poses: Map<number, DrawCommand> | null = null): void {
    void invalidation;
    if (this.widthVp <= 0 || this.heightVp <= 0) return;

    const view = scene.View;
    const clip = scene.Clip;
    const clipChanged = this.cachedClip !== clip && (this.cachedClip === null || clip === null ||
      this.cachedClip.some((value: number, index: number) => value !== clip[index]));
    const viewChanged = this.cachedView === null || !CanvasInkRenderer.viewsEqual(this.cachedView, view) || clipChanged;
    const staticLayers = !viewChanged && this.rasterMatches(raster);
    const planned = this.plannedMorph;
    const paint = poses !== null && clip === null && planned !== null && this.sameMorph(planned, scene.Committed, raster, view) ? planned : null;
    const previous = this.paintedMorph;
    if (staticLayers && paint !== null && (paint === previous || this.canSwitchMorphLocally(paint, previous))) {
      this.drawLocalMorph(paint, poses);
    } else if (staticLayers && paint === null && previous !== null && this.sameMorph(previous, scene.Committed, raster, view)) {
      this.drawLocalMorph(previous, null);
    } else {
      const start = staticLayers && previous === null && paint === null ? this.appendStart(scene.Committed) : -1;
      if (start < scene.Committed.length || start === -1) {
        const commands = paint === null || poses === null ? scene.Committed : scene.Committed.slice();
        if (paint !== null && poses !== null) poses.forEach((pose: DrawCommand, slot: number): void => { commands[slot] = pose; });
        this.drawCommitted(view, clip, commands, raster, start);
      }
    }
    this.paintedMorph = paint;
    if (paint === null) this.plannedMorph = null;
    if (viewChanged) this.cachedView = view.slice();
    this.cachedClip = clip;
    this.cachedCommands = scene.Committed;
    this.cachedRaster = raster;
    this.renderActiveLayer(scene, viewChanged);
  }

  private canSwitchMorphLocally(plan: LocalMorphPlan, previous: LocalMorphPlan | null): boolean {
    if (previous !== null && !CanvasInkRenderer.contains(plan.dirty, previous.dirty)) return false;
    let changed = 0;
    const before = this.cachedCommands;
    const after = plan.commands;
    for (let i = 0; i < Math.max(before.length, after.length); i++) {
      if (before[i] === after[i]) continue;
      if (++changed > 64) return false;
      const oldBounds = before[i] === undefined ? null : this.commandBounds(before[i], plan.view);
      const newBounds = after[i] === undefined ? null : this.commandBounds(after[i], plan.view);
      if ((oldBounds !== null && !CanvasInkRenderer.contains(plan.dirty, oldBounds)) ||
        (newBounds !== null && !CanvasInkRenderer.contains(plan.dirty, newBounds))) return false;
    }
    return true;
  }

  private drawCommitted(view: number[], clip: number[] | null, commands: DrawCommand[], raster: CanvasRasterLayer[], start: number): void {
    const context = this.committedLayer;
    if (start === -1) {
      context.setTransform(1, 0, 0, 1, 0, 0);
      context.clearRect(0, 0, this.widthVp, this.heightVp);
    }
    context.save();
    context.setTransform(1, 0, 0, 1, 0, 0);
    if (clip !== null) this.clipBounds(context, clip);
    context.setTransform(view[0], view[1], view[2], view[3], view[4], view[5]);
    if (start < 0 && raster.length > 0) this.drawMixed(context, commands, raster);
    else CanvasInkRenderer.drawCommands(context, commands, Math.max(0, start));
    context.restore();
  }

  prepareLocalMorph(commands: DrawCommand[], raster: CanvasRasterLayer[], view: number[], poses: Map<number, DrawCommand>): boolean {
    if (poses.size === 0 || commands.length > MORPH_SCAN_COMMAND_LIMIT || raster.length > MORPH_SCAN_RASTER_LIMIT ||
      this.widthVp <= 0 || this.heightVp <= 0) return false;
    if (this.morphBoundsView === null || !CanvasInkRenderer.viewsEqual(this.morphBoundsView, view)) {
      this.morphBoundsView = view.slice();
      this.commandScreenBounds = new WeakMap<DrawCommand, number[] | null>();
    }
    let bounds: number[] | null = null;
    let extraVertices = 0;
    for (const slot of poses.keys()) {
      if (!Number.isInteger(slot) || slot < 0 || slot >= commands.length) return false;
      const pose = poses.get(slot);
      if (pose === undefined) return false;
      bounds = CanvasInkRenderer.unionScreenBox(bounds, this.commandBounds(pose, view));
      bounds = CanvasInkRenderer.unionScreenBox(bounds, this.commandBounds(commands[slot], view));
      if (this.commandBounds(pose, view) !== null || this.commandBounds(commands[slot], view) !== null) {
        extraVertices += Math.max(0, CanvasInkRenderer.vertexCount(pose) - CanvasInkRenderer.vertexCount(commands[slot]));
      }
    }
    if (bounds === null) return false;
    const existing = this.plannedMorph;
    if (existing !== null && this.sameMorph(existing, commands, raster, view)) {
      if (!CanvasInkRenderer.contains(existing.dirty, bounds) || existing.baseVertices + extraVertices > MORPH_DRAW_VERTEX_LIMIT) return false;
      for (const slot of poses.keys()) {
        const pose = poses.get(slot);
        if (pose !== undefined && this.commandBounds(pose, view) !== null && !existing.inkSlots.includes(slot)) return false;
      }
      return true;
    }
    const dirty = [Math.max(0, Math.floor(bounds[0]) - 2), Math.max(0, Math.floor(bounds[1]) - 2),
      Math.min(this.widthVp, Math.ceil(bounds[2]) + 2), Math.min(this.heightVp, Math.ceil(bounds[3]) + 2)];
    if ((dirty[2] - dirty[0]) * (dirty[3] - dirty[1]) >
      Math.min(MORPH_AREA_LIMIT_VP2, this.widthVp * this.heightVp * MORPH_VIEW_FRACTION)) return false;

    const inkSlots: number[] = [];
    const imageSlots: number[] = [];
    let scanned = 0;
    let vertices = 0;
    for (let i = 0; i < commands.length; i++) {
      const command = commands[i];
      if (!this.commandScreenBounds.has(command) && !CanvasInkRenderer.hasCommandBounds(command)) {
        scanned += CanvasInkRenderer.vertexCount(command);
        if (scanned > MORPH_SCAN_VERTEX_LIMIT) return false;
      }
      const pose = poses.get(i);
      const coverage = CanvasInkRenderer.unionScreenBox(this.commandBounds(command, view),
        pose === undefined ? null : this.commandBounds(pose, view));
      if (!CanvasInkRenderer.overlaps(coverage, dirty)) continue;
      inkSlots.push(i);
      vertices += CanvasInkRenderer.vertexCount(command);
      if (inkSlots.length > MORPH_DRAW_COMMAND_LIMIT || vertices + extraVertices > MORPH_DRAW_VERTEX_LIMIT) return false;
    }
    for (let i = 0; i < raster.length; i++) {
      const layer = raster[i];
      if (!Number.isFinite(layer.Left + layer.Top + layer.Width + layer.Height + layer.Alpha) ||
        layer.Width <= 0 || layer.Height <= 0 || (layer.Transform !== null &&
          (layer.Transform.length !== 6 || !layer.Transform.every((value: number): boolean => Number.isFinite(value))))) return false;
      const screen = this.rasterBounds(layer, view);
      if (!CanvasInkRenderer.overlaps(screen, dirty)) continue;
      imageSlots.push(i);
      if (imageSlots.length > MORPH_DRAW_RASTER_LIMIT) return false;
    }
    this.plannedMorph = { commands, raster, view: view.slice(), dirty, inkSlots, imageSlots, baseVertices: vertices };
    return true;
  }

  private sameMorph(plan: LocalMorphPlan, commands: DrawCommand[], raster: CanvasRasterLayer[], view: number[]): boolean {
    return plan.commands === commands && plan.raster === raster && CanvasInkRenderer.viewsEqual(plan.view, view);
  }

  private static vertexCount(command: DrawCommand): number {
    let count = 0;
    for (const vertices of command.Contours) count += vertices.length / 2;
    for (const chunk of command.Wash ?? []) {
      for (const cutout of chunk.cutouts) count += cutout.length / 2;
    }
    return count;
  }

  private static hasCommandBounds(command: DrawCommand): boolean {
    return command.Bounds !== undefined && command.Bounds.length === 4 &&
      command.Bounds.every((value: number): boolean => Number.isFinite(value));
  }

  private static overlaps(a: number[] | null, b: number[]): boolean {
    return a !== null && a[0] <= b[2] && a[1] <= b[3] && a[2] >= b[0] && a[3] >= b[1];
  }

  private static contains(outer: number[], inner: number[]): boolean {
    return inner[0] >= outer[0] && inner[1] >= outer[1] && inner[2] <= outer[2] && inner[3] <= outer[3];
  }

  private rasterBounds(layer: CanvasRasterLayer, view: number[]): number[] | null {
    const left = layer.Left;
    const top = layer.Top;
    const right = left + layer.Width;
    const bottom = top + layer.Height;
    const matrix = layer.Transform;
    if (matrix === null) return this.worldToScreenBox([left, top, right, bottom], view);
    const pointsX = [left, right, left, right];
    const pointsY = [top, top, bottom, bottom];
    const world: number[] = [Infinity, Infinity, -Infinity, -Infinity];
    for (let i = 0; i < 4; i++) {
      const x = matrix[0] * pointsX[i] + matrix[2] * pointsY[i] + matrix[4];
      const y = matrix[1] * pointsX[i] + matrix[3] * pointsY[i] + matrix[5];
      world[0] = Math.min(world[0], x);
      world[1] = Math.min(world[1], y);
      world[2] = Math.max(world[2], x);
      world[3] = Math.max(world[3], y);
    }
    return this.worldToScreenBox(world, view);
  }

  private drawLocalMorph(plan: LocalMorphPlan, poses: Map<number, DrawCommand> | null): void {
    const context = this.committedLayer;
    const dirty = plan.dirty;
    const view = plan.view;
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.clearRect(dirty[0], dirty[1], dirty[2] - dirty[0], dirty[3] - dirty[1]);
    context.save();
    this.clipBounds(context, dirty);
    context.setTransform(view[0], view[1], view[2], view[3], view[4], view[5]);
    let cursor = 0;
    for (const slot of plan.imageSlots) {
      const image = plan.raster[slot];
      while (cursor < plan.inkSlots.length && plan.inkSlots[cursor] < image.Before) {
        const ink = plan.inkSlots[cursor++];
        CanvasInkRenderer.drawCommand(context, poses?.get(ink) ?? plan.commands[ink]);
      }
      this.drawRaster(context, image);
    }
    while (cursor < plan.inkSlots.length) {
      const ink = plan.inkSlots[cursor++];
      CanvasInkRenderer.drawCommand(context, poses?.get(ink) ?? plan.commands[ink]);
    }
    context.restore();
  }

  private commandBounds(command: DrawCommand, view: number[]): number[] | null {
    const cached = this.commandScreenBounds.get(command);
    if (cached !== undefined) return cached;
    const world = CanvasInkRenderer.commandBox(command, WORLD_BOX_PADDING_VP);
    const screen = world === null ? null : this.worldToScreenBox(world, view);
    this.commandScreenBounds.set(command, screen);
    return screen;
  }

  private rasterMatches(raster: CanvasRasterLayer[]): boolean {
    if (raster === this.cachedRaster) return true;
    if (raster.length !== this.cachedRaster.length) return false;
    return raster.every((layer: CanvasRasterLayer, i: number): boolean => {
      const previous = this.cachedRaster[i];
      const m = layer.Transform;
      const p = previous.Transform;
      return layer.Before === previous.Before && layer.Pixels === previous.Pixels && layer.Left === previous.Left &&
        layer.Top === previous.Top && layer.Width === previous.Width && layer.Height === previous.Height &&
        layer.Alpha === previous.Alpha && (m === p || (m !== null && p !== null && CanvasInkRenderer.viewsEqual(m, p)));
    });
  }

  private drawMixed(context: CanvasRenderingContext2D, commands: DrawCommand[], raster: CanvasRasterLayer[]): void {
    let start = 0;
    for (const layer of raster) {
      CanvasInkRenderer.drawCommands(context, commands, start, layer.Before);
      this.drawRaster(context, layer);
      start = layer.Before;
    }
    CanvasInkRenderer.drawCommands(context, commands, start);
  }

  private drawRaster(context: CanvasRenderingContext2D, layer: CanvasRasterLayer): void {
    const matrix = layer.Transform;
    context.save();
    if (matrix !== null) context.transform(matrix[0], matrix[1], matrix[2], matrix[3], matrix[4], matrix[5]);
    context.globalAlpha = layer.Alpha;
    context.drawImage(layer.Pixels, layer.Left, layer.Top, layer.Width, layer.Height);
    context.restore();
  }

  private appendStart(commands: DrawCommand[]): number {
    const previous = this.cachedCommands;
    if (previous === commands) return previous.length;
    if (commands.length < previous.length) return -1;
    for (let i = 0; i < previous.length; i++) {
      if (previous[i] !== commands[i]) return -1;
    }
    return previous.length;
  }

  private changedLiveBounds(frame: LiveInkFrame | null): number[] | null {
    const previous = this.previousLive;
    if (previous === frame) return null;
    const before = previous?.Chunks ?? [];
    const after = frame?.Chunks ?? [];
    let shared = 0;
    if (previous?.Color === frame?.Color) {
      while (shared < before.length && shared < after.length && before[shared] === after[shared]) shared++;
    }
    let bounds: number[] | null = null;
    for (let i = shared; i < before.length; i++) bounds = CanvasInkRenderer.unionScreenBox(bounds, before[i].Bounds);
    for (let i = shared; i < after.length; i++) bounds = CanvasInkRenderer.unionScreenBox(bounds, after[i].Bounds);
    return bounds;
  }

  private renderActiveLayer(scene: InkScene, viewChanged: boolean): void {
    if (scene.Active === null && scene.LiveInk === null) this.clearPrediction();
    const view = scene.View;
    const selection = scene.Selection !== null;
    const selectionBounds = scene.Selection?.ScreenSpace === true ? this.screenSelectionBounds(scene.Selection.Handles) : null;
    const marquee = CanvasInkRenderer.padScreenBox(scene.Marquee, this.widthVp, this.heightVp);
    const advanced = scene.AdvancedSelection ?? null;
    const advancedBounds = CanvasInkRenderer.padScreenBox(advanced?.Bounds ?? null, this.widthVp, this.heightVp);
    let overlay = CanvasInkRenderer.unionScreenBox(this.predictionAabb(),
      CanvasInkRenderer.commandsBox(scene.Preview, WORLD_BOX_PADDING_VP));
    const laser = scene.Laser;
    const laserScale = Math.max(0.01, Math.hypot(view[0], view[1]));
    const laserPad = 8 / laserScale;
    for (const point of laser) {
      overlay = CanvasInkRenderer.unionScreenBox(overlay,
        [point.X - laserPad, point.Y - laserPad, point.X + laserPad, point.Y + laserPad]);
    }
    if (scene.Active !== null) {
      overlay = CanvasInkRenderer.unionScreenBox(overlay, CanvasInkRenderer.commandBox(scene.Active, WORLD_BOX_PADDING_VP));
    }
    const full = viewChanged || (selection && selectionBounds === null) ||
      (this.previousSelection && this.previousSelectionBounds === null);
    const changed = CanvasInkRenderer.unionScreenBox(this.changedLiveBounds(scene.LiveInk),
      CanvasInkRenderer.unionScreenBox(overlay, this.previousOverlay));
    const screenChange = changed === null ? null : this.worldToScreenBox(changed, view);
    const currentOverlay = CanvasInkRenderer.unionScreenBox(advancedBounds,
      CanvasInkRenderer.unionScreenBox(selectionBounds, marquee));
    const previousOverlay = CanvasInkRenderer.unionScreenBox(this.previousAdvancedSelection,
      CanvasInkRenderer.unionScreenBox(this.previousSelectionBounds, this.previousMarquee));
    const dirty = full ? [0, 0, this.widthVp, this.heightVp] : CanvasInkRenderer.unionScreenBox(screenChange,
      CanvasInkRenderer.unionScreenBox(currentOverlay, previousOverlay));

    this.previousLive = scene.LiveInk;
    this.previousOverlay = overlay;
    this.previousSelection = selection;
    this.previousSelectionBounds = selectionBounds;
    this.previousMarquee = marquee;
    this.previousAdvancedSelection = advancedBounds;
    if (dirty === null) return;

    const context = this.active;
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.clearRect(dirty[0], dirty[1], dirty[2] - dirty[0], dirty[3] - dirty[1]);
    context.save();
    if (!full) this.clipBounds(context, dirty);
    if (scene.Clip !== null) this.clipBounds(context, scene.Clip);
    context.setTransform(view[0], view[1], view[2], view[3], view[4], view[5]);
    if (scene.LiveInk !== null) {
      const wash: InkWashChunk[] = [];
      context.fillStyle = CanvasInkRenderer.cssColor(scene.LiveInk.Color);
      context.beginPath();
      for (const chunk of scene.LiveInk.Chunks) {
        const box = this.worldToScreenBox(chunk.Bounds, view);
        if (box === null || box[2] < dirty[0] || box[0] > dirty[2] || box[3] < dirty[1] || box[1] > dirty[3]) continue;
        if (chunk.Wash) wash.push(chunk.Wash);
        else CanvasInkRenderer.addContours(context, chunk.Contours);
      }
      if (wash.length > 0) CanvasInkRenderer.drawWash(context, wash, scene.LiveInk.Color);
      else context.fill('nonzero');
    }
    if (scene.Active !== null) CanvasInkRenderer.drawCommands(context, [scene.Active]);
    this.drawPrediction(view);
    CanvasInkRenderer.drawCommands(context, scene.Preview);
    if (selection) {
      this.drawSelectionMarks(scene);
      this.drawSelection(scene);
    }
    if (advanced !== null) this.drawAdvancedSelection(advanced);
    if (scene.Marquee !== null) this.drawMarquee(scene.Marquee);
    if (laser.length > 0) this.drawLaser(laser, view, laserScale);
    context.restore();
  }

  private screenSelectionBounds(handles: HandlePoint[]): number[] | null {
    if (handles.length < 4) return null;
    let left = Infinity;
    let top = Infinity;
    let right = -Infinity;
    let bottom = -Infinity;
    for (const handle of handles) {
      left = Math.min(left, handle.X);
      top = Math.min(top, handle.Y);
      right = Math.max(right, handle.X);
      bottom = Math.max(bottom, handle.Y);
    }
    return CanvasInkRenderer.padScreenBox([left - 8, top - 8, right + 8, bottom + 8], this.widthVp, this.heightVp);
  }

  private clipBounds(context: CanvasRenderingContext2D, bounds: number[]): void {
    context.beginPath();
    context.rect(bounds[0], bounds[1], bounds[2] - bounds[0], bounds[3] - bounds[1]);
    context.clip();
  }

  private drawLaser(points: LaserPoint[], view: number[], scale: number): void {
    const context = this.active;
    const now = Date.now();
    context.setTransform(view[0], view[1], view[2], view[3], view[4], view[5]);
    context.lineCap = 'round';
    context.lineWidth = 4 / scale;
    for (let i = 0; i < points.length; i++) {
      const point = points[i];
      const alpha = Math.pow(1 - Math.max(0, Math.min(1, (now - point.Time - 420) / 520)), 2);
      const color = 'rgba(255,45,62,' + alpha.toFixed(3) + ')';
      context.beginPath();
      if (i === 0 || point.Start) {
        context.arc(point.X, point.Y, 2 / scale, 0, 2 * Math.PI);
        context.fillStyle = color;
        context.fill();
      } else {
        context.moveTo(points[i - 1].X, points[i - 1].Y);
        context.lineTo(point.X, point.Y);
        context.strokeStyle = color;
        context.stroke();
      }
    }
  }

  // 预测段世界坐标轴对齐包围盒；点数不足（不足一条线段）时返回 null。
  private predictionAabb(): number[] | null {
    if (this.prediction.length < 4) {
      return null;
    }
    let minX = Number.POSITIVE_INFINITY;
    let minY = Number.POSITIVE_INFINITY;
    let maxX = Number.NEGATIVE_INFINITY;
    let maxY = Number.NEGATIVE_INFINITY;
    for (let i = 0; i + 1 < this.prediction.length; i += 2) {
      const x = this.prediction[i];
      const y = this.prediction[i + 1];
      if (x < minX) {
        minX = x;
      }
      if (y < minY) {
        minY = y;
      }
      if (x > maxX) {
        maxX = x;
      }
      if (y > maxY) {
        maxY = y;
      }
    }
    if (!Number.isFinite(minX) || !Number.isFinite(minY) || !Number.isFinite(maxX) || !Number.isFinite(maxY)) {
      return null;
    }
    // 线宽一半作为额外填充，避免圆角线帽被裁掉。
    const pad = WORLD_BOX_PADDING_VP + this.predictionWidth * 0.5;
    return [minX - pad, minY - pad, maxX + pad, maxY + pad];
  }

  // 在活动层按当前视图矩阵描边预测段；调用方已设置好 transform（局部分支已 clip 到脏盒）。
  private drawPrediction(v: number[]): void {
    if (this.prediction.length < 4 || this.predictionWidth <= 0) {
      return;
    }
    const context = this.active;
    context.save();
    context.setTransform(v[0], v[1], v[2], v[3], v[4], v[5]);
    context.strokeStyle = CanvasInkRenderer.cssColor(this.predictionColor);
    context.lineWidth = this.predictionWidth;
    context.lineCap = 'round';
    context.lineJoin = 'round';
    context.beginPath();
    context.moveTo(this.prediction[0], this.prediction[1]);
    for (let i = 2; i + 1 < this.prediction.length; i += 2) {
      context.lineTo(this.prediction[i], this.prediction[i + 1]);
    }
    context.stroke();
    context.restore();
  }

  static drawCommands(context: CanvasRenderer, commands: DrawCommand[], start: number = 0,
    end: number = commands.length): void {
    for (let i = start; i < end; i++) {
      CanvasInkRenderer.drawCommand(context, commands[i]);
    }
  }

  private static drawCommand(context: CanvasRenderer, command: DrawCommand): void {
    if (command.Wash) {
      CanvasInkRenderer.drawWash(context, command.Wash, command.Color);
      return;
    }
    context.fillStyle = CanvasInkRenderer.cssColor(command.Color);
    context.beginPath();
    CanvasInkRenderer.addContours(context, command.Contours);
    context.fill('nonzero');
  }

  // Clip the three ink layers to the complement of the dry streaks. This never
  // clears an earlier stroke or the document beneath the transparent ink layer.
  private static drawWash(context: CanvasRenderer, chunks: InkWashChunk[], color: number): void {
    let left = Infinity;
    let top = Infinity;
    let right = -Infinity;
    let bottom = -Infinity;
    let holes = false;
    for (const chunk of chunks) {
      left = Math.min(left, chunk.bounds[0]);
      top = Math.min(top, chunk.bounds[1]);
      right = Math.max(right, chunk.bounds[2]);
      bottom = Math.max(bottom, chunk.bounds[3]);
      if (chunk.cutouts.length) holes = true;
    }
    if (!Number.isFinite(left + top + right + bottom)) return;
    const alpha = color >>> 24;
    for (let i = 0; i < WASH_OPACITY.length; i++) {
      const clip = holes && i !== 1;
      if (clip) {
        context.save();
        context.beginPath();
        context.rect(left - 1, top - 1, right - left + 2, bottom - top + 2);
        for (const chunk of chunks) CanvasInkRenderer.addContours(context, chunk.cutouts);
        context.clip('evenodd');
      }
      const opacity = Math.round(alpha * WASH_OPACITY[i] / 255);
      context.fillStyle = CanvasInkRenderer.cssColor((opacity << 24) | (color & 0xFFFFFF));
      context.beginPath();
      for (const chunk of chunks) CanvasInkRenderer.addContours(context, chunk.layers[i]);
      context.fill('nonzero');
      if (clip) context.restore();
    }
  }

  private static addContours(context: CanvasRenderer, contours: number[][]): void {
    for (const contour of contours) {
      if (contour.length < 6 || !contour.every((value: number) => Number.isFinite(value))) continue;
      context.moveTo(contour[0], contour[1]);
      for (let i = 2; i + 1 < contour.length; i += 2) context.lineTo(contour[i], contour[i + 1]);
      context.closePath();
    }
  }

  private static addFrames(context: CanvasRenderer, frames: HandlePoint[][]): void {
    for (const corners of frames) {
      if (corners.length !== 4 || !corners.every(p => Number.isFinite(p.X) && Number.isFinite(p.Y))) continue;
      context.moveTo(corners[0].X, corners[0].Y);
      for (let i = 1; i < 4; i++) context.lineTo(corners[i].X, corners[i].Y);
      context.closePath();
    }
  }

  private drawAdvancedSelection(overlay: AdvancedSelectionOverlay): void {
    const context = this.active;
    context.save();
    CanvasInkRenderer.drawCommands(context, overlay.GhostInk);
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.strokeStyle = '#55B6FF';
    context.lineWidth = 1.6;
    context.setLineDash([5, 3]);
    context.beginPath();
    CanvasInkRenderer.addFrames(context, overlay.GhostFrames);
    if (overlay.Guides.length === 2) {
      context.moveTo(overlay.Guides[0].X, overlay.Guides[0].Y);
      context.lineTo(overlay.Guides[1].X, overlay.Guides[1].Y);
    }
    context.stroke();
    context.setLineDash([]);
    for (const point of overlay.Guides) {
      context.beginPath();
      context.arc(point.X, point.Y, 7, 0, Math.PI * 2);
      context.fillStyle = '#FFFFFF';
      context.fill();
      context.stroke();
    }
    context.restore();
  }

  private drawSelectionMarks(scene: InkScene): void {
    if (!scene.SelectedInkOutline.length && !scene.SelectedElementFrames.length) return;
    const context = this.active;
    context.save();
    if (scene.SelectedInkOutline.length) {
      context.strokeStyle = 'rgba(76,178,255,0.88)';
      context.lineWidth = 2.5 / (Math.hypot(scene.View[0], scene.View[1]) || 1);
      context.lineJoin = 'round';
      context.beginPath();
      CanvasInkRenderer.addContours(context, scene.SelectedInkOutline);
      context.stroke();
    }
    if (scene.SelectedElementFrames.length) {
      context.setTransform(1, 0, 0, 1, 0, 0);
      context.fillStyle = 'rgba(76,178,255,0.12)';
      context.strokeStyle = 'rgba(76,178,255,0.88)';
      context.lineWidth = 1.5;
      context.beginPath();
      CanvasInkRenderer.addFrames(context, scene.SelectedElementFrames);
      context.fill('nonzero');
      context.stroke();
    }
    context.restore();
  }

  private drawSelection(scene: InkScene): void {
    const selection = scene.Selection;
    if (selection === null) {
      return;
    }
    const handles = selection.Handles;
    if (handles.length < 4 || !handles.every(p => Number.isFinite(p.X) && Number.isFinite(p.Y))) return;
    const context = this.active;
    context.save();
    let scale = 1;
    if (selection.ScreenSpace) {
      context.setTransform(1, 0, 0, 1, 0, 0);
    } else {
      const cx = (selection.Bounds[0] + selection.Bounds[2]) / 2;
      const cy = (selection.Bounds[1] + selection.Bounds[3]) / 2;
      context.translate(cx, cy);
      context.rotate(selection.RotationRadians);
      context.translate(-cx, -cy);
      scale = Math.hypot(scene.View[0], scene.View[1]) || 1;
    }
    context.strokeStyle = 'rgba(0,120,212,1)';
    context.lineWidth = 1.5 / scale;
    context.beginPath();
    context.moveTo(handles[0].X, handles[0].Y);
    for (let i = 1; i < 4; i++) context.lineTo(handles[i].X, handles[i].Y);
    context.closePath();
    if (handles.length > 4) {
      context.moveTo((handles[0].X + handles[1].X) / 2, (handles[0].Y + handles[1].Y) / 2);
      context.lineTo(handles[4].X, handles[4].Y);
    }
    context.stroke();
    context.fillStyle = '#FFFFFF';
    if (handles.length > 4) {
      for (let i = 0; i < handles.length; i++) {
        const radius = (i === 4 ? 7 : i < 4 ? 6 : 4.5) / scale;
        context.beginPath();
        context.arc(handles[i].X, handles[i].Y, radius, 0, Math.PI * 2);
        context.fill();
        context.stroke();
      }
    }
    context.restore();
  }

  // F3 框选橡皮筋：视图 DIP 矩形，平台通用选择框样式——虚线描边 + 淡色半透明填充，
  // accent 与现有选区同款 rgba(0,120,212,*)。必须在身份变换下绘制，不套视图矩阵。
  private drawMarquee(bounds: number[]): void {
    if (bounds.length !== 4) {
      return;
    }
    const left = bounds[0];
    const top = bounds[1];
    const right = bounds[2];
    const bottom = bounds[3];
    if (right <= left || bottom <= top) {
      return;
    }
    const context = this.active;
    context.save();
    context.setTransform(1, 0, 0, 1, 0, 0);
    context.fillStyle = 'rgba(0,120,212,0.12)';
    context.fillRect(left, top, right - left, bottom - top);
    context.strokeStyle = 'rgba(0,120,212,1)';
    context.lineWidth = 1.5;
    context.setLineDash([4, 4]);
    context.strokeRect(left, top, right - left, bottom - top);
    context.setLineDash([]);
    context.restore();
  }

  private static viewsEqual(a: number[], b: number[]): boolean {
    if (a.length !== 6 || b.length !== 6) {
      return false;
    }
    for (let i = 0; i < 6; i++) {
      if (Math.abs(a[i] - b[i]) > MATRIX_EPSILON) {
        return false;
      }
    }
    return true;
  }

  private static commandBox(command: DrawCommand, padding: number): number[] | null {
    const bounds = command.Bounds;
    if (bounds !== undefined && CanvasInkRenderer.hasCommandBounds(command)) {
      return [bounds[0] - padding, bounds[1] - padding, bounds[2] + padding, bounds[3] + padding];
    }
    let minX = Number.POSITIVE_INFINITY;
    let minY = Number.POSITIVE_INFINITY;
    let maxX = Number.NEGATIVE_INFINITY;
    let maxY = Number.NEGATIVE_INFINITY;
    for (let c = 0; c < command.Contours.length; c++) {
      const contour = command.Contours[c];
      for (let p = 0; p + 1 < contour.length; p += 2) {
        const x = contour[p];
        const y = contour[p + 1];
        if (x < minX) {
          minX = x;
        }
        if (y < minY) {
          minY = y;
        }
        if (x > maxX) {
          maxX = x;
        }
        if (y > maxY) {
          maxY = y;
        }
      }
    }
    if (!Number.isFinite(minX) || !Number.isFinite(minY) ||
        !Number.isFinite(maxX) || !Number.isFinite(maxY)) {
      return null;
    }
    return [minX - padding, minY - padding, maxX + padding, maxY + padding];
  }

  private static unionBox(a: number[], b: number[]): number[] {
    return [
      Math.min(a[0], b[0]),
      Math.min(a[1], b[1]),
      Math.max(a[2], b[2]),
      Math.max(a[3], b[3])
    ];
  }

  // 视图 DIP 矩形加屏幕填充并夹取到视口；空/退化/非有限返回 null。
  private static padScreenBox(bounds: number[] | null, widthVp: number, heightVp: number): number[] | null {
    if (bounds === null || bounds.length !== 4) {
      return null;
    }
    const l = bounds[0];
    const t = bounds[1];
    const r = bounds[2];
    const b = bounds[3];
    if (!Number.isFinite(l) || !Number.isFinite(t) || !Number.isFinite(r) || !Number.isFinite(b)) {
      return null;
    }
    const left = Math.max(0, l - SCREEN_BOX_PADDING_VP);
    const top = Math.max(0, t - SCREEN_BOX_PADDING_VP);
    const right = Math.min(widthVp, r + SCREEN_BOX_PADDING_VP);
    const bottom = Math.min(heightVp, b + SCREEN_BOX_PADDING_VP);
    if (right <= left || bottom <= top) {
      return null;
    }
    return [left, top, right, bottom];
  }

  // 可空屏幕盒并集；任一为 null 时退化为另一个。
  private static unionScreenBox(a: number[] | null, b: number[] | null): number[] | null {
    if (a === null) {
      return b;
    }
    if (b === null) {
      return a;
    }
    return [
      Math.min(a[0], b[0]), Math.min(a[1], b[1]),
      Math.max(a[2], b[2]), Math.max(a[3], b[3])
    ];
  }

  // 多条命令的世界坐标并集包围盒；全部为空/退化为 null。
  private static commandsBox(commands: DrawCommand[], padding: number): number[] | null {
    let result: number[] | null = null;
    for (let i = 0; i < commands.length; i++) {
      const box = CanvasInkRenderer.commandBox(commands[i], padding);
      if (box !== null) {
        result = result === null ? box : CanvasInkRenderer.unionBox(result, box);
      }
    }
    return result;
  }

  // 世界坐标脏盒经仿射视图矩阵映射为屏幕空间轴对齐包围盒，并与视口求交。
  private worldToScreenBox(world: number[], v: number[]): number[] | null {
    const cornersX: number[] = [world[0], world[2], world[0], world[2]];
    const cornersY: number[] = [world[1], world[1], world[3], world[3]];
    let minX = Number.POSITIVE_INFINITY;
    let minY = Number.POSITIVE_INFINITY;
    let maxX = Number.NEGATIVE_INFINITY;
    let maxY = Number.NEGATIVE_INFINITY;
    for (let i = 0; i < 4; i++) {
      const x = cornersX[i];
      const y = cornersY[i];
      const sx = v[0] * x + v[2] * y + v[4];
      const sy = v[1] * x + v[3] * y + v[5];
      if (!Number.isFinite(sx) || !Number.isFinite(sy)) {
        return null;
      }
      if (sx < minX) {
        minX = sx;
      }
      if (sy < minY) {
        minY = sy;
      }
      if (sx > maxX) {
        maxX = sx;
      }
      if (sy > maxY) {
        maxY = sy;
      }
    }
    minX = Math.max(0, minX - SCREEN_BOX_PADDING_VP);
    minY = Math.max(0, minY - SCREEN_BOX_PADDING_VP);
    maxX = Math.min(this.widthVp, maxX + SCREEN_BOX_PADDING_VP);
    maxY = Math.min(this.heightVp, maxY + SCREEN_BOX_PADDING_VP);
    if (maxX <= minX || maxY <= minY) {
      return null;
    }
    return [minX, minY, maxX, maxY];
  }

  private static cssColor(packed: number): string {
    const n = packed >>> 0;
    const a = ((n >>> 24) & 0xff) / 255;
    const r = (n >>> 16) & 0xff;
    const g = (n >>> 8) & 0xff;
    const b = n & 0xff;
    return 'rgba(' + r + ',' + g + ',' + b + ',' + a.toFixed(3) + ')';
  }
}
