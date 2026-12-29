import assert from 'node:assert/strict';
import test from 'node:test';
import { placeToolbar } from '../harmony/core/src/main/ets/selection/LayoutHelpers.ts';
import { InkPoint } from '../harmony/core/src/main/ets/ink/InkPoint.ts';
import { InkStroke } from '../harmony/core/src/main/ets/ink/InkStroke.ts';
import { StrokeAttributes } from '../harmony/core/src/main/ets/ink/StrokeAttributes.ts';
import { InkController } from '../harmony/ink/src/main/ets/InkController.ts';
import { InkTool, PointerKind, PointerSample } from '../harmony/ink/src/main/ets/ControllerTypes.ts';

const protectedArea = ([x, y], radius = 22) => [x - radius, y - radius, x + radius, y + radius];
const overlaps = (a, b) => a[0] < b[2] && a[2] > b[0] && a[1] < b[3] && a[3] > b[1];

test('the touch selection toolbar leaves room for the rotation handle above a resized tablet selection', () => {
  const work = [8, 110, 1432, 852];
  const current = [376, 506, 1177, 845];
  const handles = [[376, 506], [1177, 506], [1177, 845], [376, 845], [776, 478],
    [776, 506], [1177, 675], [776, 845], [376, 675]].map(point => protectedArea(point));
  const legacy = placeToolbar(work, current, [0, 0, 0, 0], 656, 56, 10);
  assert.ok(overlaps(legacy, handles[4]));
  const actual = placeToolbar(work, current, [0, 0, 0, 0], 656, 56, 10, handles);
  assert.ok(handles.every(handle => !overlaps(actual, handle)));
  assert.ok(actual[3] <= handles[4][1]);
});

test('a narrow horizontal workspace keeps the toolbar inside and avoids finger targets when an opening exists', () => {
  const work = [8, 68, 416, 312];
  const box = [92, 120, 370, 288];
  const handles = [[92, 120], [370, 120], [370, 288], [92, 288], [232, 92]]
    .map(point => protectedArea(point, 16));
  const actual = placeToolbar(work, box, [0, 0, 0, 0], 250, 56, 10, handles);
  assert.ok(actual[0] >= work[0] && actual[1] >= work[1] && actual[2] <= work[2] && actual[3] <= work[3]);
  // The viewport fits the toolbar inside the frame, leaving its resize and rotation targets free.
  assert.ok(handles.every(handle => !overlaps(actual, handle)));
});

for (const clone of [false, true]) {
  test(`pinch cancellation rolls back a ${clone ? 'clone' : 'transform'} before late pointer lifts`, () => {
    const controller = new InkController();
    const first = new InkStroke(new StrokeAttributes());
    first.restorePoints([new InkPoint(30, 35, 0.5, 2), new InkPoint(150, 35, 0.5, 2)]);
    const second = new InkStroke(new StrokeAttributes());
    second.restorePoints([new InkPoint(30, 135, 0.5, 2), new InkPoint(150, 135, 0.5, 2)]);
    controller.Document.addRange([first, second]);
    controller.Tool = InkTool.Select;
    controller.MultiTouchEnabled = false;
    controller.SelectAll();
    controller.CloneMode = clone;
    const pointer = (id, x, y, t) => new PointerSample(id, x, y, 0.5, 0, 0, PointerKind.Touch, t);
    controller.onPointerDown(pointer(1, 60, 85, 1));
    controller.onPointerDown(pointer(2, 120, 85, 6));
    controller.onPointerMove(pointer(2, 155, 115, 30));
    assert.ok(controller.SelectionTransformActive);
    if (clone) assert.equal(controller.Document.Count, 4);
    controller.onPointerCanceled(pointer(2, 390, 390, 40));
    controller.onPointerUp(pointer(1, 85, 95, 80));
    assert.equal(controller.SelectionTransformActive, false);
    assert.equal(controller.History.UndoCount, 0);
    assert.deepEqual(controller.Document.Strokes, [first, second]);
    assert.deepEqual(controller.Selection, [first, second]);
    assert.deepEqual(first.Points.map(point => [point.X, point.Y]), [[30, 35], [150, 35]]);
    assert.deepEqual(second.Points.map(point => [point.X, point.Y]), [[30, 135], [150, 135]]);
    assert.deepEqual([first.LayerOrder, second.LayerOrder], [null, null]);
  });
}
