// Optional independent decoder for the headless Office benchmark. Only the generated,
// image-only PDF reaches the application codec. The original documents are never opened by COM.
import { execFile } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { existsSync } from 'node:fs';
import { writeFile, unlink } from 'node:fs/promises';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const dotnet = promisify(execFile);
const reader = fileURLToPath(new URL('./InkCanvas.VectorGen/bin/x64/Release/net11.0-windows10.0.26100.0/win-x64/InkCanvas.VectorGen.dll', import.meta.url));

export function windowsInkCheck(directory) {
  if (!existsSync(reader)) throw new Error('Build tools/InkCanvas.VectorGen x64 Release before --windows-ink');
  return async (request, response, pages) => {
    const chunks = [];
    let length = 0;
    for await (const chunk of request) {
      length += chunk.length;
      if (length > 48 * 1024 * 1024) throw new Error('Oversized test PDF');
      chunks.push(chunk);
    }
    const pdf = Buffer.concat(chunks);
    if (pdf.length < 200 || pdf.toString('ascii', 0, 5) !== '%PDF-' || pages < 1 || pages > 40) {
      throw new Error('Invalid test export');
    }
    const path = join(directory, 'office-ink-' + randomUUID() + '.pdf');
    await writeFile(path, pdf, { flag: 'wx' });
    try {
      const { stdout } = await dotnet('dotnet', [reader, '--verify-office-ink', path, String(pages)],
        { windowsHide: true, timeout: 30000, maxBuffer: 16384 });
      if (stdout.trim() !== 'PASS Office PDF ' + pages) throw new Error('Incorrect Windows response');
      response.writeHead(204).end();
    } catch (error) {
      console.error(error.stderr?.trim().slice(-180) || 'Windows PDF validation did not finish');
      response.writeHead(422).end();
    } finally { await unlink(path); }
  };
}
