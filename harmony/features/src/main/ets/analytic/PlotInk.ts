import { util } from '@kit.ArkTS';
import { InkColor, InkPoint, InkStroke, PenNib, StrokeAttributes, TaperKind, transformPointByMatrix } from '@inkcanvas/core';
import type { Matrix3x2 } from '@inkcanvas/core';
import { compilePlot } from './PlotCompiler';
import type { PlotDefinition } from './PlotCompiler';
import { samplePlot, PLOT_WIDTH, PLOT_HEIGHT } from './PlotSampler';
import type { PlotPoint } from './PlotSampler';

export function plotInk(definition: PlotDefinition, attributes: StrokeAttributes, placement: Matrix3x2): InkStroke[] {
  const mesh = samplePlot(compilePlot(definition), definition);
  if (mesh.Paths.length === 0 || mesh.Limited) {
    throw new Error(mesh.Limited ? '绘图超出计算预算' : '当前坐标范围内没有曲线');
  }
  const group = util.generateRandomUUID();
  const serialized = JSON.stringify(definition);
  const strokes: InkStroke[] = [];
  const add = (path: PlotPoint[], axis: boolean): void => {
    const style = attributes.clone();
    style.TaperKind = TaperKind.None;
    style.Nib = PenNib.Round;
    style.IsHighlighter = false;
    if (axis) {
      style.Color = InkColor.fromPackedArgb(0xff7d858f);
      style.BaseWidth = Math.min(1, style.BaseWidth);
    }
    const stroke = new InkStroke(style);
    stroke.IsRecognizedShape = true;
    stroke.ShapeSource = { GroupId: group, Provider: 'inkcanvas.analytic-geometry', Definition: serialized };
    stroke.restorePoints(path.map((point: PlotPoint): InkPoint => {
      const p = transformPointByMatrix(placement, point.X, point.Y);
      return new InkPoint(p.X, p.Y, 0.5, style.BaseWidth, 0);
    }));
    stroke.complete();
    stroke.importObjectFrame([0, 0, PLOT_WIDTH, PLOT_HEIGHT, placement.M11, placement.M12,
      placement.M21, placement.M22, placement.M31, placement.M32]);
    strokes.push(stroke);
  };
  mesh.Paths.forEach((path: PlotPoint[]) => add(path, false));
  if (definition.IncludeAxes && definition.XMin <= 0 && definition.XMax >= 0) {
    const x = -definition.XMin * PLOT_WIDTH / (definition.XMax - definition.XMin);
    add([{ X: x, Y: 0 }, { X: x, Y: PLOT_HEIGHT }], true);
  }
  if (definition.IncludeAxes && definition.YMin <= 0 && definition.YMax >= 0) {
    const y = definition.YMax * PLOT_HEIGHT / (definition.YMax - definition.YMin);
    add([{ X: 0, Y: y }, { X: PLOT_WIDTH, Y: y }], true);
  }
  return strokes;
}
