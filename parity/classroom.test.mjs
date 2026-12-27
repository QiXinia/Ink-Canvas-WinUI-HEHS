import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { calculateClassroom, classroomDecimal, ClassroomScores } from '../harmony/entry/src/main/ets/pages/ClassroomMath.ts';
import { LotteryEngine } from '../harmony/features/src/main/ets/tools/LotteryEngine.ts';

const examples = JSON.parse(readFileSync(new URL('../shared/classroom/examples.json', import.meta.url)));
test('HarmonyOS evaluates the classroom calculator fixtures shared with Kotlin', () => {
  for (const {input, expected} of examples.calculator) {
    const actual = calculateClassroom(input);
    if (expected === null) assert.equal(actual, null, input);
    else {
      assert.notEqual(actual, null, input);
      assert.ok(Math.abs(expected - actual) < 1e-9, input);
      assert.ok(Math.abs(calculateClassroom(classroomDecimal(actual)) - actual) < 1e-9, input);
    }
  }
  assert.equal(classroomDecimal(0.1 + 0.2), '0.3');
  assert.equal(classroomDecimal(-1.2e-9), '-0.0000000012');
  assert.equal(classroomDecimal(-1.2e22), '-12000000000000000000000');
});

test('HarmonyOS scoring, reset and undo use the Kotlin scoreboard fixtures', () => {
  for (const {teams, steps, expected} of examples.scoreboard) {
    const board = new ClassroomScores(teams);
    for (const step of steps) {
      if (step === 'reset') board.reset();
      else if (step === 'undo') board.undo();
      else board.add(...step);
    }
    assert.deepEqual(board.scores, expected);
  }
});

test('editing team count can be undone with names and scores, up to 64 changes', () => {
  const board = new ClassroomScores(12);
  board.rename(7, 'Blue');
  board.add(7, 1);
  board.setTeams(1);
  assert.equal(board.scores.length, 2);
  board.undo();
  assert.equal(board.labels[7], 'Blue');
  assert.equal(board.scores[7], 1);
  for (let i = 0; i < 10005; i++) board.add(0, -1);
  assert.equal(board.scores[0], -9999);
  for (let i = 0; i < 65; i++) board.undo();
  assert.equal(board.scores[0], -9999 + 64);
  assert.equal(board.canUndo, false);
});

test('the roster passed in on every press preserves the current round', () => {
  const engine = new LotteryEngine();
  const next = () => {
    engine.loadNames('  a \r\n b\n\n c');
    engine.PeopleCount = 60;
    engine.NoRepeat = true;
    return engine.drawWith(2, () => 0, 0);
  };
  assert.deepEqual(next(), ['a', 'b']);
  engine.loadNames('a\nb\nc');
  assert.deepEqual(next(), ['c']);
  assert.deepEqual(next(), []);
  assert.equal(engine.History.length, 2);
  assert.equal(engine.RemainingCount, 0);
  engine.reset();
  assert.deepEqual(next(), ['a', 'b']);
});

test('changing names, numbered size or selection mode starts a new round', () => {
  const engine = new LotteryEngine();
  engine.PeopleCount = 2;
  engine.NoRepeat = true;
  assert.equal(engine.pickWith(() => 0), '1');
  assert.equal(engine.pickWith(() => 0), '2');
  assert.equal(engine.pickWith(() => 0), null);
  engine.PeopleCount = 3;
  assert.equal(engine.RemainingCount, 3);
  engine.loadNames('a\nb');
  engine.draw(1);
  engine.PeopleCount = 5;
  assert.equal(engine.RemainingCount, 1);
  engine.loadNames('b\na');
  assert.equal(engine.RemainingCount, 2);
  engine.draw(2);
  engine.NoRepeat = false;
  engine.NoRepeat = true;
  assert.equal(engine.RemainingCount, 2);
});

test('stable random input cannot duplicate the last participant or exhaust by rejection', () => {
  const engine = new LotteryEngine();
  engine.NoRepeat = true;
  engine.PeopleCount = 300;
  const picks = Array.from({length: 300}, () => engine.pickWith(() => 0.7));
  assert.equal(new Set(picks).size, 300);
  assert.equal(engine.pickWith(() => 1), null);
  engine.reset();
  for (let i = 0; i < 25; i++) engine.drawWith(1, () => 0, i);
  assert.equal(engine.History.length, 20);
  assert.equal(engine.History[0].TimeMs, 5);
});
