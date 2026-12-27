import test from 'node:test';
import assert from 'node:assert/strict';
import {
  assistantAnswerText, assistantTranscript, beginFollowUp, createSession, fail,
  finish, retryAssistantTurn, reviseAssistantTurn
} from '../harmony/core/src/main/ets/assistant/AssistantMachine.ts';
import { AssistantMode, AssistantState } from '../harmony/core/src/main/ets/assistant/AssistantTypes.ts';

test('new conversation stays idle, displays all turns and copies only the latest response', () => {
  const empty = createSession(AssistantMode.Chat, 'chat');
  assert.equal(empty.State, AssistantState.Idle);
  assert.equal(assistantTranscript(empty), '');
  const turn = beginFollowUp(empty, 'first\nquestion', 1);
  assert.equal(assistantAnswerText(turn), '');
  const next = beginFollowUp(finish({ ...turn, Text: 'answer' }), 'follow-up', 5);
  const last = finish({ ...next, Text: 'explanation', Steps: [{ Text: 'detail', Latex: 'x + y' }] });
  assert.equal(assistantTranscript(last), '> first\n> question\n\nanswer\n\n> follow-up\n\nexplanation\n\n1. detail\n   $x + y$');
  assert.equal(assistantAnswerText(last), 'explanation\n\n1. detail\n   $x + y$');
});

test('retry keeps the original question and previous answers without duplicating a failed turn', () => {
  const first = finish({ ...createSession(AssistantMode.Formula, 'lesson'), Formula: 'a^2' });
  const follow = beginFollowUp(first, 'derive it', 120);
  const broken = fail({ ...follow, Text: 'partial', FirstTokenAt: 130, TokenCount: 7 }, 'offline');
  const retry = retryAssistantTurn(broken, 500);
  assert.equal(retry.SessionId, first.SessionId);
  assert.equal(retry.Mode, AssistantMode.Formula);
  assert.equal(retry.State, AssistantState.Recognizing);
  assert.equal(retry.StartedAt, 500);
  assert.equal(retry.FirstTokenAt, 0);
  assert.equal(retry.Error, '');
  assert.equal(retry.TokenCount, 0);
  assert.equal(assistantTranscript(retry), '$a^2$\n\n> derive it');
  assert.equal(broken.Text, 'partial');
  assert.equal(broken.Error, 'offline');
});

test('rephrasing removes only the last failed question and sends nothing until submitted', () => {
  const first = beginFollowUp(createSession(AssistantMode.Chat, 'a'), 'start', 1);
  const second = beginFollowUp(finish({ ...first, Text: 'done' }), 'old', 2);
  const draft = reviseAssistantTurn(fail(second, 'offline'));
  assert.equal(draft.State, AssistantState.Idle);
  assert.equal(assistantTranscript(draft), '> start\n\ndone');
  const sent = beginFollowUp(draft, 'new', 3);
  assert.equal(assistantTranscript(sent), '> start\n\ndone\n\n> new');
  assert.equal(second.Messages.length, 3);
});
