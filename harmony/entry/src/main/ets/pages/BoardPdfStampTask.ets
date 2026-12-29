import { taskpool } from '@kit.ArkTS';
import { transformPdfInk, restorePdfInk } from './PdfEditableInk';
import { boardPdfInkTransform, buildPdfStamp } from './OfficePdf';
import type { PdfInkSnapshot, PdfPageSize, PdfStamp } from './OfficePdf';
import { compressPdfStream } from './PdfCompression';
import { readCompressedBoardStamp, writeCompressedBoardStamp } from './BoardPdfStampPayload';

@Concurrent
async function prepareBoardInk(data: ArrayBuffer, layers: ArrayBuffer, contours: ArrayBuffer,
  bounds: number[], width: number, height: number, smooth: boolean): Promise<ArrayBuffer | null> {
  if (taskpool.Task.isCanceled()) return null;
  const strokes = restorePdfInk(new Uint8Array(data), new Uint8Array(layers), new Uint8Array(contours));
  const paper: PdfPageSize = { width: width, height: height };
  const transform = boardPdfInkTransform(bounds, paper);
  for (let i = 0; i < strokes.length; i++) {
    if (taskpool.Task.isCanceled()) return null;
    strokes[i] = transformPdfInk(strokes[i], transform);
  }
  const stamp = buildPdfStamp(strokes, paper, smooth, () => taskpool.Task.isCanceled());
  if (taskpool.Task.isCanceled()) return null;
  stamp.appearance = await compressPdfStream(stamp.appearance);
  if (taskpool.Task.isCanceled()) return null;
  stamp.data = await compressPdfStream(stamp.data);
  if (taskpool.Task.isCanceled()) return null;
  if (stamp.contours.length > 0) stamp.contours = await compressPdfStream(stamp.contours);
  return taskpool.Task.isCanceled() ? null : writeCompressedBoardStamp(stamp);
}

function exactBuffer(bytes: Uint8Array): ArrayBuffer {
  return bytes.byteOffset === 0 && bytes.byteLength === bytes.buffer.byteLength ? bytes.buffer as ArrayBuffer :
    bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
}

export async function prepareBoardPdfInk(snapshot: PdfInkSnapshot, bounds: number[], paper: PdfPageSize,
  smooth: boolean, active: () => boolean): Promise<PdfStamp | undefined> {
  if (!active()) return undefined;
  const data = exactBuffer(snapshot.data);
  const layers = exactBuffer(snapshot.layers);
  const contours = exactBuffer(snapshot.contours);
  const task = new taskpool.Task(prepareBoardInk, data, layers, contours, bounds, paper.width, paper.height, smooth);
  task.setTransferList([data, layers, contours]);
  const timer = setInterval(() => {
    if (active()) return;
    clearInterval(timer);
    try { taskpool.cancel(task); } catch {}
  }, 32);
  try {
    const result = await taskpool.execute(task, taskpool.Priority.MEDIUM) as ArrayBuffer | null;
    return active() && result !== null ? readCompressedBoardStamp(result) : undefined;
  } finally { clearInterval(timer); }
}
