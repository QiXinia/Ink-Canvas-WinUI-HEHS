import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { matrixFromArray } from '../harmony/core/src/main/ets/math/Matrix3x2.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';

const data = JSON.parse(readFileSync(new URL('../shared/mobile/page-ink-selection.json', import.meta.url), 'utf8'));
assert.equal(data.version, 1);

for (const scenario of data.cases) {
  test('Page ink · ' + scenario.name, () => {
    for (const { name, scale, left, top } of data.views) {
      const ink = new InkController();
      ink.Tool = InkTool.Select;
      ink.UseLassoSelection = !!scenario.lasso;
      ink.RequireFullRegionSelection = false;
      ink.ViewTransform = matrixFromArray([scale, 0, 0, scale, left, top]);
      const ids = new Map(data.strokes.map(({ id, points }) => {
        const style = new StrokeAttributes();
        style.BaseWidth = 2;
        const stroke = new InkStroke(style);
        stroke.restorePoints(points.map(([x, y]) => new InkPoint(x, y, 0.5, 2)));
        return [stroke, id];
      }));
      ink.Document.addRange([...ids.keys()]);
      const order = () => ink.Document.Strokes.map(s => ids.get(s));
      const before = order();
      let clock = 0;
      const packet = ([x, y]) => new PointerSample(7, x * scale + left, y * scale + top,
        0.5, 4, 4, PointerKind.Touch, clock += 16);
      ink.onPointerDown(packet(scenario.path[0]));
      for (const p of scenario.path.slice(1)) ink.onPointerMove(packet(p));
      if (scenario.cancel) ink.onPointerCanceled(packet(scenario.path.at(-1)));
      else ink.onPointerUp(packet(scenario.path.at(-1)));
      assert.deepEqual(ink.Selection.map(s => ids.get(s)).sort(), [...scenario.expect].sort(), name);
      assert.deepEqual(order(), before, name);
      assert.equal(ink.History.CanUndo, false, name);
      ink.DeleteSelection();
      const remaining = before.filter(id => !scenario.expect.includes(id));
      assert.deepEqual(order(), remaining, name);
      assert.equal(ink.History.CanUndo, scenario.expect.length > 0, name);
      if (scenario.expect.length === 0) continue;
      ink.Undo();
      assert.deepEqual(order(), before, name + ' undo must restore original stacking');
      assert.equal(ink.History.CanUndo, false, name);
      ink.Redo();
      assert.deepEqual(order(), remaining, name + ' redo');
      ink.Undo();
      assert.deepEqual(order(), before, name + ' second undo');
      assert.deepEqual(ink.Document.Strokes.map(s => s.Points.map(p => [p.X, p.Y])),
        data.strokes.map(s => s.points), name);
    }
  });
}
