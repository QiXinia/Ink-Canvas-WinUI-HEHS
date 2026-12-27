import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import { runInNewContext } from 'node:vm';
import { InkColor, InkPoint, InkStroke, StrokeAttributes } from '@inkcanvas/core';
import { planBoardCapture } from '../harmony/features/src/main/ets/board/BoardCapture.ts';
import { BoardDocument } from '../harmony/features/src/main/ets/board/BoardDocument.ts';
import { BoardSelectionElement } from '../harmony/features/src/main/ets/board/BoardSelectionElement.ts';
import { sceneCommandForStroke } from '../harmony/ink/src/main/ets/SceneBuilder.ts';
import { AI_CARD_CONTENT_TYPE } from '../harmony/core/src/main/ets/assistant/PasteBackModel.ts';
import { AssistantMode, AssistantState } from '../harmony/core/src/main/ets/assistant/AssistantTypes.ts';
import {
  placeCard, assistantCardSize, clampPlacement, SAFE_MARGIN
} from '../harmony/core/src/main/ets/assistant/AnchorLayout.ts';
import { beginCapture, beginRecognize, beginFollowUp, createSession } from '../harmony/core/src/main/ets/assistant/AssistantMachine.ts';
import { layoutFormula, formulaPreview } from '../harmony/core/src/main/ets/assistant/FormulaLayout.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

function stroke(color, x = 0) {
  const pen = new StrokeAttributes();
  pen.Color = InkColor.fromPackedArgb(color);
  const item = new InkStroke(pen);
  item.restorePoints([new InkPoint(x, 0, .6, 2, 32), new InkPoint(x + 120, 40, .8, 3, 90)]);
  item.complete();
  return item;
}

const picture = (text, extra = {}) => ({ Id: 'duplicate', ContentType: 'image/jpeg', Name: 'duplicate.jpg',
  Data: Buffer.from(text).toString('base64'), Left: 0, Top: 0, Width: 50, Height: 40, Transform: null, ...extra });

test('an overlapping stroke, page image or duplicate ID does not join the selection by accident', () => {
  const board = new BoardDocument();
  const selected = picture('selected');
  const cover = picture('unselected');
  board.Current.Images = [cover, selected];
  const entry = new BoardSelectionElement(board, selected, false);
  const red = stroke(0xffff0000);
  const blue = stroke(0xff0000ff);
  const plan = planBoardCapture([blue, red], [red], board.Current.Images, [entry.selectedAsset()], 1600);
  assert.deepEqual(plan.Strokes, [red]);
  assert.deepEqual(plan.Images, [selected]);
  assert.equal(plan.Width, 1600);
  assert.ok(plan.Height < 1600 && plan.Height > 0);
  assert.ok(plan.Left <= -6 && plan.Top <= -6);
  assert.equal(planBoardCapture([blue], [red], [], [], 1600), null);
  assert.equal(planBoardCapture([], [], [cover], [selected], 1600), null);
  entry.setPresent(false);
  assert.equal(entry.selectedAsset(), null);
  assert.equal(planBoardCapture([], [], board.Current.Images, [selected], 1600), null);
  assert.equal(planBoardCapture([red], [], [cover], [], 1600), null);
  assert.equal(planBoardCapture([red], [red], [], [], Number.NaN), null);
});

test('rotated assets, single points and a stale page are bounded in world space', () => {
  const sample = picture('selected', { Transform: [0, 1, -1, 0, -12, 16] });
  const plan = planBoardCapture([], [], [sample], [sample], 1600);
  assert.deepEqual([plan.Left, plan.Top, plan.Right, plan.Bottom], [-58, 10, -6, 72]);
  assert.equal(plan.Height, 1600);
  const dot = new InkStroke(new StrokeAttributes());
  dot.addPoint(80000, -6500);
  dot.complete();
  const one = planBoardCapture([dot], [dot], [], [], 1600);
  assert.ok(one.Width > 0 && one.Height > 0 && one.Width <= 1600 && one.Height <= 1600);
  const bad = picture('bad', { Transform: [1, 0, 0, 1, NaN, 20] });
  assert.equal(planBoardCapture([], [], [bad], [bad], 1600), null);
  const hidden = picture('hidden', { Opacity: 0 });
  assert.equal(planBoardCapture([], [], [hidden], [hidden], 1600), null);
});

// Run the real ArkTS capture and JPEG packer with recording Canvas/Kit interfaces.
// No device screenshot, gallery access, real pictures or network connection.
async function projection() {
  const draws = [];
  const pixels = [];
  const kit = globalThis.assistantProjectionKit = {
    sceneCommandForStroke, AI_CARD_CONTENT_TYPE, layoutFormula, formulaPreview,
    CanvasInkRenderer: { drawCommands(_, commands) {
      for (const command of commands) {
        assert.ok(command.Contours.length > 0);
        draws.push(['ink', command.Color >>> 0]);
      }
    } },
    paintFormulaBox: (_, box) => draws.push(['formula', box.Plain]),
    util: { Base64Helper: class {
      decodeSync(data) { return Uint8Array.from(Buffer.from(data, 'base64')); }
      encodeToStringSync(data) { return Buffer.from(data).toString('base64'); }
    } },
    image: {
      createImageSource(bytes) {
        const label = Buffer.from(bytes).toString();
        return {
          getImageInfoSync: () => ({ size: { width: 3200, height: 1600 } }),
          createPixelMapSync(options) {
            assert.deepEqual(options.desiredSize, { width: 1600, height: 800 });
            return { label, release() { pixels.push(label); } };
          },
          release() {}
        };
      },
      createImagePacker() {
        return {
          async packToData(_, options) {
            if (kit.fail) throw new Error('packing failed');
            assert.equal(options.format, 'image/jpeg');
            return Uint8Array.from([0xff, 0xd8, 0xff, 0xd9]).buffer;
          },
          async release() { pixels.push('packer'); }
        };
      }
    }
  };
  globalThis.OffscreenCanvas = class {
    constructor(w, h, unit) {
      assert.equal(unit, 1);
      assert.ok(w <= 1600 && h <= 1600);
      this.size = { width: w, height: h };
    }
    getContext() { return this; }
    fillRect() {}
    save() {}
    restore() {}
    scale() {}
    translate() {}
    transform() {}
    drawImage(pixel) { draws.push(['image', pixel.label]); }
    getPixelMap() {
      return { getImageInfo: async () => ({ size: this.size }), async release() { pixels.push('capture'); } };
    }
  };
  const kits = {
    '@kit.ArkUI': 'export const LengthMetricsUnit = { PX: 1 }, componentSnapshot = {}, display = {};',
    '@kit.ArkTS': 'export const {util} = globalThis.assistantProjectionKit;',
    '@kit.ImageKit': 'export const {image} = globalThis.assistantProjectionKit;',
    '@inkcanvas/core': 'export const {AI_CARD_CONTENT_TYPE, layoutFormula, formulaPreview}=globalThis.assistantProjectionKit;',
    '@inkcanvas/ink': 'export const {sceneCommandForStroke}=globalThis.assistantProjectionKit;',
    '@inkcanvas/controls': 'export const {paintFormulaBox}=globalThis.assistantProjectionKit;'
  };
  const platform = await loadAdapter(new URL('../harmony/platform/src/main/ets/assistant/AssistantCapture.ets', import.meta.url), kits);
  Object.assign(kit, platform);
  kits['@inkcanvas/platform'] = 'export const {CanvasInkRenderer,CAPTURE_MAX_EDGE,encodeCaptureBase64}=globalThis.assistantProjectionKit;';
  const { captureSelection } = await loadAdapter(new URL('../harmony/entry/src/main/ets/pages/AssistantSelection.ets', import.meta.url), kits);
  return { draws, pixels, kit, captureSelection };
}

test('offscreen projection draws only selected ink, pictures, legacy formula cards and static video posters', async () => {
  const { draws, pixels, kit, captureSelection } = await projection();
  const red = stroke(0xffff0000);
  const blue = stroke(0xff0000ff);
  const cover = picture('unselected');
  const image = picture('selected');
  const movie = picture('raw-video', { PosterData: picture('poster').Data });
  const card = picture('', { ContentType: AI_CARD_CONTENT_TYPE, Data: JSON.stringify({ Latex: '\\alpha^2' }) });
  const plan = planBoardCapture([red, blue], [red], [cover, image, card, movie], [movie, card, image], 1600);
  const jpeg = await captureSelection(plan, [movie], '#FFFFFF', true);
  assert.equal(jpeg, '/9j/2Q==');
  assert.deepEqual(draws, [['image', 'selected'], ['formula', 'α^2'], ['image', 'poster'], ['ink', 0xffff0000]]);
  assert.deepEqual(pixels, ['selected', 'poster', 'packer', 'capture']);
  kit.fail = true;
  assert.equal(await captureSelection(plan, [movie], '#FFFFFF', false), '');
  assert.deepEqual(pixels.slice(-2), ['packer', 'capture']);
  movie.PosterData = undefined;
  await assert.rejects(captureSelection(plan, [movie], '#FFFFFF', true), /missing image/);
  assert.ok(!JSON.stringify(draws).includes('raw-video'));
});

// Exercise the entry page's production handlers without compiling ArkUI
// builders. Only these fixed, repository-local methods enter the test class.
const source = readFileSync(new URL('../harmony/entry/src/main/ets/pages/Index.ets', import.meta.url), 'utf8').replaceAll('\r', '');
function nativeMethod(name) {
  const start = source.search(new RegExp('^  private (async )?' + name + '\\(', 'm'));
  const end = source.indexOf('\n  }', start);
  assert.ok(start >= 0 && end > start, name);
  return source.slice(start, end + 4);
}

const handlers = ['prepareAssistantCapture', 'confirmAssistantPreview', 'launchAssistantRequest', 'switchAssistantMode',
  'followUpAssistant', 'closeAssistant', 'abortAssistantStream', 'appendAssistantAttachment', 'removeAssistantAttachment',
  'syncAssistantAttachments', 'inspectAssistantPicture', 'dismissAssistantPicture', 'newAssistantChat', 'statusTextFor',
  'layoutAssistantCard', 'updateAssistantCardPosition', 'pointInAssistantCard', 'dragAssistantCard'];
const testClass = stripTypeScriptTypes('class CapturePage {\n' + handlers.map(nativeMethod).join('\n') + '\n}', { mode: 'transform' });
const area = { Left: 20, Top: 10, Right: 250, Bottom: 90 };
function pageFixture(capture = async () => 'reviewed-image') {
  const requests = [], notices = [], screenshots = [];
  const env = {
    AssistantMode, AssistantState, beginCapture, beginRecognize, beginFollowUp, createSession, placeCard,
    assistantCardSize, clampPlacement,
    captureSelection: capture, captureRegionBase64: async (...args) => { screenshots.push(args); return 'page-image'; },
    util: { generateRandomUUID: () => 'id' }, t: key => key, buildPrompt: mode => 'prompt-' + mode,
    AssistantProtocol: { Gateway: 0 }, is2in1: () => false
  };
  const Target = runInNewContext('(' + testClass + ')', env, {
    timeout: 1000, contextCodeGeneration: { strings: false, wasm: false }
  });
  const client = {
    Config: () => ({ Protocol: 0 }),
    start(request) { requests.push(request); return { Abort() {} }; }
  };
  const page = Object.assign(new Target(), {
    mode: 'board', boardOpen: true, board: { Current: { Media: [] } }, boardBackgroundColor: () => '#FFFFFF',
    assistantOpen: false, assistantRun: 0, assistantAttachments: [], assistantAttachmentImages: [],
    assistantThumb: '', assistantPicture: '', assistantState: AssistantState.Idle, assistantStream: null,
    assistantClient: null, assistantSession: createSession(AssistantMode.Auto, ''),
    assistantToolResults: [], assistantToolCalls: [], assistantPreviewPending: false,
    assistantNotice: value => notices.push(value), archiveAssistantSession() {}, startAssistantTimer() {}, clearAssistantTimer() {},
    viewRectToWorld: rect => rect, worldRectToView: rect => rect, windowWidth: 360, windowHeight: 690,
    viewScale: () => 1, rebuildAssistantContent() {},
    showAssistantChat(session) {
      this.assistantSession = session;
      this.assistantMode = session.Mode;
      this.assistantClient = client;
      this.assistantAnchorView = area;
      this.assistantOpen = true;
    }
  });
  return { page, requests, notices, screenshots };
}

test('capture, mode changes, zoom preview and cancellation stay local. Only Send submits the reviewed JPEG once', async () => {
  const { page, requests, screenshots } = pageFixture();
  await page.prepareAssistantCapture(area, {}, false);
  assert.equal(page.assistantPreviewPending, true);
  page.switchAssistantMode(AssistantMode.Formula);
  page.inspectAssistantPicture(-1);
  assert.equal(page.assistantPicture, 'reviewed-image');
  page.dismissAssistantPicture(false);
  page.launchAssistantRequest(AssistantMode.Formula);
  assert.equal(requests.length, 0);
  page.followUpAssistant('identify');
  page.followUpAssistant('identify');
  assert.equal(requests.length, 1);
  assert.equal(requests[0].ImageBase64, 'reviewed-image');
  assert.equal(requests[0].Mode, AssistantMode.Formula);
  assert.equal(requests[0].InkStrokes.length, 0);
  assert.equal(requests[0].Messages[0].Text, 'identify');
  assert.deepEqual(screenshots, []);
  page.closeAssistant();
  assert.equal(page.assistantThumb, '');
  assert.equal(page.assistantPicture, '');
  assert.equal(page.assistantPreviewPending, false);
});

test('the attachment library stages images without sending. Removing the last image returns to text chat', async () => {
  const { page, requests } = pageFixture();
  await page.prepareAssistantCapture(area, {}, true);
  assert.equal(page.assistantAttachmentImages[0], 'reviewed-image');
  page.newAssistantChat();
  page.switchAssistantMode(AssistantMode.Shape);
  page.inspectAssistantPicture(0);
  assert.equal(requests.length, 0);
  page.dismissAssistantPicture(true);
  assert.equal(page.assistantAttachmentImages.length, 0);
  assert.equal(page.assistantMode, AssistantMode.Chat);
  page.followUpAssistant('');
  assert.equal(requests.length, 0);
  page.followUpAssistant('only text');
  assert.equal(requests.length, 1);
  assert.equal(requests[0].ImageBase64, '');
  assert.equal(requests[0].Attachments, undefined);
  assert.equal(requests[0].Mode, AssistantMode.Chat);
});

test('selection as an attachment is sent once in the mode selected by the user', async () => {
  const { page, requests } = pageFixture();
  await page.prepareAssistantCapture(area, {}, true);
  page.newAssistantChat();
  page.switchAssistantMode(AssistantMode.Formula);
  page.followUpAssistant('');
  assert.equal(requests.length, 1);
  assert.equal(requests[0].Mode, AssistantMode.Formula);
  assert.equal(requests[0].ImageBase64, '');
  assert.equal(requests[0].Attachments.length, 1);
  assert.equal(requests[0].Attachments[0].ImageBase64, 'reviewed-image');
});

test('a failed, dismissed or outdated capture never falls back to a page or sends unreviewed bytes', async () => {
  for (const capture of [async () => '', async () => { throw new Error('decode failed'); }]) {
    const { page, requests, screenshots, notices } = pageFixture(capture);
    await page.prepareAssistantCapture(area, {}, false);
    assert.equal(page.assistantOpen, false);
    assert.equal(page.assistantAttachBusy, false);
    assert.equal(requests.length + screenshots.length, 0);
    assert.equal(notices[0], 'modules.ai.visualContext.screenshotFailed');
  }
  let complete;
  const { page, requests } = pageFixture(() => new Promise(resolve => { complete = resolve; }));
  const pending = page.prepareAssistantCapture(area, {}, false);
  page.closeAssistant();
  complete('late');
  await pending;
  assert.equal(page.assistantOpen, false);
  assert.equal(requests.length, 0);
  const other = pageFixture();
  await other.page.prepareAssistantCapture(area, {}, false);
  other.page.inspectAssistantPicture(-1);
  other.page.dismissAssistantPicture(true);
  other.page.followUpAssistant('');
  assert.equal(other.requests.length, 0);
  assert.equal(other.page.assistantThumb, '');
});

test('the separate whole-page courseware action requires review before sending', async () => {
  const { page, requests, screenshots } = pageFixture();
  await page.prepareAssistantCapture(area, null, false);
  assert.equal(screenshots.length, 0);
  page.mode = 'courseware';
  page.boardOpen = false;
  await page.prepareAssistantCapture(area, null, false);
  assert.deepEqual(screenshots, [['coursewareInk', 20, 10, 250, 90]]);
  assert.equal(requests.length, 0);
  page.followUpAssistant('');
  assert.equal(requests[0].Messages[0].Text, 'app.assistant.coursewarePrompt');
  assert.equal(requests[0].ImageBase64, 'page-image');
});

test('assistant preview stays inside narrow split-screen, keyboard and rotated viewports after dragging', async () => {
  const { page, requests } = pageFixture();
  await page.prepareAssistantCapture(area, {}, false);
  for (const [width, height] of [[180, 300], [240, 193], [320, 410], [390, 852], [852, 390], [968, 720]]) {
    page.windowWidth = width;
    page.windowHeight = height;
    for (const delta of [5000, -10000, 5000]) {
      page.dragAssistantCard(delta, -delta);
      const { assistantCardW: w, assistantCardMaxH: h, assistantCardX: x, assistantCardY: y } = page;
      assert.ok(w > 0 && h > 0 && x >= SAFE_MARGIN && y >= SAFE_MARGIN);
      assert.ok(x + w <= width - SAFE_MARGIN && y + h <= height - SAFE_MARGIN);
      assert.equal(page.pointInAssistantCard(x + w - 1, y + h - 1), true);
    }
  }
  assert.equal(requests.length, 0);
});
