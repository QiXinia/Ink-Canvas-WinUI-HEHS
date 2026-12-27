// @parity src/InkCanvas.Ink/Rendering/InkSceneRenderer.cs（ArkUI Canvas 实现）
// 已提交墨迹保留在底层 Canvas，活动层只重画变化笔段及其相交内容。
import { InkWashChunk, WASH_OPACITY } from '@inkcanvas/core';
import { DrawCommand, Invalidation, InkRenderer, InkScene, LaserPoint, LiveInkFrame } from '@inkcanvas/ink';

const MATRIX_EPSILON: number = 1e-6;
const WORLD_BOX_PADDING_VP: number = 1;
const SCREEN_BOX_PADDING_VP: number = 1.5;

export class CanvasInkRenderer implements InkRenderer {
  readonly Kind: string = 'arkui-canvas';
  private committedLayer: CanvasRenderingContext2D;
  private active: CanvasRenderingContext2D;
  private widthVp: number = 0;
  private heightVp: number = 0;

  private cachedView: number[] | null = null;
  private cachedClip: number[] | null = null;
  private cachedCommands: DrawCommand[] = [];
  private previousLive: LiveInkFrame | null = null;
  private previousOverlay: number[] | null = null;
  private previousSelection: boolean = false;
  private previousMarquee: number[] | null = null;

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
    this.previousLive = null;
    this.previousOverlay = null;
    this.previousSelection = false;
    this.previousMarquee = null;
  }

  render(scene: InkScene, invalidation: Invalidation): void {
    void invalidation;
    if (this.widthVp <= 0 || this.heightVp <= 0) return;

    const view = scene.View;
    const clip = scene.Clip;
    const clipChanged = this.cachedClip !== clip && (this.cachedClip === null || clip === null ||
      this.cachedClip.some((value: number, index: number) => value !== clip[index]));
    const viewChanged = this.cachedView === null || !CanvasInkRenderer.viewsEqual(this.cachedView, view) || clipChanged;
    const start = viewChanged ? -1 : this.appendStart(scene.Committed);
    if (start < scene.Committed.length || start === -1) {
      const context = this.committedLayer;
      if (start === -1) {
        context.setTransform(1, 0, 0, 1, 0, 0);
        context.clearRect(0, 0, this.widthVp, this.heightVp);
      }
      context.save();
      context.setTransform(1, 0, 0, 1, 0, 0);
      if (clip !== null) this.clipBounds(context, clip);
      context.setTransform(view[0], view[1], view[2], view[3], view[4], view[5]);
      CanvasInkRenderer.drawCommands(context, scene.Committed, Math.max(0, start));
      context.restore();
    }
    if (viewChanged) this.cachedView = view.slice();
    this.cachedClip = clip;
    this.cachedCommands = scene.Committed;
    this.renderActiveLayer(scene, viewChanged);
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
    const marquee = CanvasInkRenderer.padScreenBox(scene.Marquee, this.widthVp, this.heightVp);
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
    const full = viewChanged || selection || this.previousSelection;
    const changed = CanvasInkRenderer.unionScreenBox(this.changedLiveBounds(scene.LiveInk),
      CanvasInkRenderer.unionScreenBox(overlay, this.previousOverlay));
    const screenChange = changed === null ? null : this.worldToScreenBox(changed, view);
    const dirty = full ? [0, 0, this.widthVp, this.heightVp] :
      CanvasInkRenderer.unionScreenBox(screenChange, CanvasInkRenderer.unionScreenBox(marquee, this.previousMarquee));

    this.previousLive = scene.LiveInk;
    this.previousOverlay = overlay;
    this.previousSelection = selection;
    this.previousMarquee = marquee;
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
    if (selection) this.drawSelection(scene);
    if (scene.Marquee !== null) this.drawMarquee(scene.Marquee);
    if (laser.length > 0) this.drawLaser(laser, view, laserScale);
    context.restore();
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

  static drawCommands(context: CanvasRenderer, commands: DrawCommand[], start: number = 0): void {
    for (let i = start; i < commands.length; i++) {
      const command = commands[i];
      if (command.Wash) {
        CanvasInkRenderer.drawWash(context, command.Wash, command.Color);
        continue;
      }
      context.fillStyle = CanvasInkRenderer.cssColor(command.Color);
      context.beginPath();
      CanvasInkRenderer.addContours(context, command.Contours);
      context.fill('nonzero');
    }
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

  private drawSelection(scene: InkScene): void {
    const selection = scene.Selection;
    if (selection === null) {
      return;
    }
    const left = selection.Bounds[0];
    const top = selection.Bounds[1];
    const right = selection.Bounds[2];
    const bottom = selection.Bounds[3];
    const centerX = (left + right) / 2;
    const centerY = (top + bottom) / 2;
    const context = this.active;
    // 选框/连接线/手柄描边与半径对齐 C# 屏幕固定像素（InkSceneRenderer.cs:73-88 在屏幕空间以 1.5/6/7 绘制）；
    // 鸿蒙在视图矩阵下绘制，故除以视图缩放模长抵消缩放，默认 zoom=1 时逐位不变。
    // 旋转柄 -28 偏移仍为世界单位（C# 同样先取世界坐标再套视图变换），不在此抵消。
    const vm = scene.View;
    const rawScale = Math.sqrt(vm[0] * vm[0] + vm[1] * vm[1]);
    const scale = Number.isFinite(rawScale) && rawScale > 0 ? rawScale : 1;
    context.save();
    context.translate(centerX, centerY);
    context.rotate(selection.RotationRadians);
    context.strokeStyle = 'rgba(0,120,212,1)';
    context.lineWidth = 1.5 / scale;
    context.strokeRect(left - centerX, top - centerY, right - left, bottom - top);
    // 旋转柄连接线（R1 InkSceneRenderer.cs:82-86）：顶边中点局部 (0, top-centerY)，
    // 旋转柄局部 (0, top-28-centerY)，与 SceneBuilder 第 5 手柄点一致。
    context.beginPath();
    context.moveTo(0, top - centerY);
    context.lineTo(0, top - 28 - centerY);
    context.stroke();
    context.fillStyle = '#FFFFFF';
    for (let i = 0; i < selection.Handles.length; i++) {
      const handle = selection.Handles[i];
      const radius = (i === 4 ? 7 : 6) / scale;
      context.beginPath();
      context.arc(handle.X - centerX, handle.Y - centerY, radius, 0, Math.PI * 2);
      context.fill();
      context.stroke();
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
