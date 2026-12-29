import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const fixture = JSON.parse(readFileSync(new URL('../shared/mobile/selection-interactions.json', import.meta.url), 'utf8'));

function materialize({ points, group, layer }) {
  const attributes = new StrokeAttributes();
  attributes.BaseWidth = 2;
  const stroke = new InkStroke(attributes);
  stroke.restorePoints(points.map(([x, y]) => new InkPoint(x, y, 0.5, 2)));
  if (group) stroke.ShapeSource = { GroupId: group, Provider: 'synthetic' };
  stroke.InkLayerIndex = layer ?? 0;
  return stroke;
}

for (const scenario of fixture.cases) {
  test('Harmony touch selection · ' + scenario.name, () => {
    const board = new InkController();
    board.Tool = InkTool.Select;
    board.UseLassoSelection = scenario.lasso ?? false;
    board.RequireFullRegionSelection = false;
    const strokes = fixture.strokes.map(materialize);
    const ids = new Map(strokes.map((s, i) => [s, fixture.strokes[i].id]));
    board.Document.addRange(strokes);
    let clock = 0;
    for (const [i, step] of scenario.steps.entries()) {
      const context = 'step ' + (i + 1) + ' ' + JSON.stringify(step);
      if ('multi' in step) {
        board.SetMultiSelect(step.multi);
      } else {
        const sample = ([x, y]) => new PointerSample(i + 1, x, y, 0.5, 0, 0,
          PointerKind.Touch, clock += 16, step.shift ?? false, step.control ?? false);
        board.onPointerDown(sample(step.path[0]));
        for (const point of step.path.slice(1)) board.onPointerMove(sample(point));
        const last = sample(step.path.at(-1));
        if (step.cancel) board.onPointerCanceled(last);
        else board.onPointerUp(last);
        clock += 350;
      }
      assert.deepEqual(board.Selection.map(s => ids.get(s)).sort(), [...step.expect].sort(), context);
      assert.equal(board.MultiSelect, step.mode, context);
      assert.equal(board.RegionSelectionActive, false, context);
      assert.equal(board.History.CanUndo, false, context);
      assert.deepEqual(board.Document.Strokes.map(s => s.Points.map(p => [p.X, p.Y])),
        fixture.strokes.map(s => s.points), context);
    }
  });
}
