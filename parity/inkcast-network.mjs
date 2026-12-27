import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
import { createInterface } from 'node:readline';
import { connect } from 'node:tls';
import { encodeInkAction, parseInkAction } from '../harmony/entry/src/main/ets/pages/InkCastAction.ts';
import { InkCastFrames, InkCastPageFrames, inkCastGreeting, inkCastCertificatePem, parseInkCastInvitation }
  from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';

function processPipes(program, args) {
  const child = spawn(program, args, { windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'], timeout: 35000 });
  const lines = createInterface({ input: child.stdout, crlfDelay: Infinity })[Symbol.asyncIterator]();
  let problem = '';
  child.stderr.setEncoding('utf8');
  child.stderr.on('data', text => {
    // Class names are useful for diagnosis. Never log tickets, credentials or raw peer data.
    const matches = text.match(/\b[\w.]+(?:Exception|Error)\b/g);
    if (matches) problem += matches.slice(0, 2).join(' ') + ' ';
  });
  child.stdin.on('error', () => {});
  const exit = new Promise(resolve => {
    child.once('close', code => resolve(code === 0 ? '' : (problem || 'probe exited ' + code)));
    child.once('error', () => resolve('probe startup failed'));
  });
  return { child, lines, exit };
}

async function next(pipe) {
  const line = await pipe.lines.next();
  if (line.done) throw new Error((await pipe.exit) || 'Probe closed before handshake');
  return line.value;
}

function harmony(ticket, input, output, verify) {
  const peer = parseInkCastInvitation(ticket);
  const outgoing = peer.sends ? encodeInkAction(parseInkAction(readFileSync(input, 'utf8'))) : '';
  const state = new InkCastFrames(outgoing);
  return new Promise((resolve, reject) => {
    const socket = connect({ host: peer.address, port: peer.port, ca: inkCastCertificatePem(peer),
      minVersion: 'TLSv1.2', rejectUnauthorized: true });
    socket.setTimeout(30000, () => socket.destroy(new Error('InkCast timeout')));
    socket.on('error', reject);
    socket.once('secureConnect', () => {
      if (!socket.authorized || socket.getPeerCertificate().raw.toString('base64') !== peer.certificate) {
        socket.destroy(new Error('Wrong peer certificate'));
        return;
      }
      socket.write(inkCastGreeting(peer));
    });
    socket.on('data', chunk => {
      try {
        const prior = state.number;
        const response = state.accept(chunk.toString('utf8'));
        if (state.number && !prior) verify(state.number);
        if (response.length) socket.write(response);
        if (state.done) {
          if (state.incoming) writeFileSync(output, encodeInkAction(state.incoming));
          socket.end();
          resolve();
        }
      } catch (error) { socket.destroy(error); }
    });
    socket.once('close', () => { if (!state.done) reject(new Error('Incomplete InkCast transfer')); });
  });
}

export async function loopback(platform, mode, dll, java, classpath, probe, source, output) {
  const scan = platform === 'scan' || platform === 'small';
  const hostMode = scan ? (mode === 'push' ? 'scanPush' : 'scanPull') : mode;
  const host = processPipes('dotnet', [dll, 'serve', hostMode, source, output]);
  let client;
  try {
    const ticket = await next(host);
    if (!scan) {
      const peer = parseInkCastInvitation(ticket);
      assert.ok(peer.address === '127.0.0.1' && peer.sends === (mode === 'push'));
    }
    let number;
    const approve = new Promise(resolve => { number = resolve; });
    let transfer;
    if (platform === 'android' || scan) {
      client = processPipes(java, ['-cp', classpath, probe, scan ? platform : 'connect', source, output]);
      client.child.stdin.end(ticket + '\n');
      transfer = next(client).then(async code => {
        number(code);
        const problem = await client.exit;
        if (problem) throw new Error('Kotlin transfer failed: ' + problem);
      });
    } else {
      transfer = harmony(ticket, source, output, number);
    }
    const confirmation = Promise.all([next(host), approve]).then(([desktop, mobile]) => {
      assert.ok(/^\d{6}$/.test(desktop) && mobile === desktop, 'Pairing number mismatch');
      host.child.stdin.end(desktop + '\n');
    });
    await Promise.all([confirmation, transfer]);
    const problem = await host.exit;
    if (problem) throw new Error('Windows transfer failed: ' + problem);
  } finally {
    if (client?.child.exitCode === null) client.child.kill();
    if (host.child.exitCode === null) host.child.kill();
  }
}

// Exercise both production mobile frame parsers. The only server-side state
// here is the position on a synthetic three-page board, initially at page 2.
export async function pageLoopback(platform, dll, java, classpath, probe) {
  const mode = platform === 'scan' ? 'scanPages' : 'pages';
  const host = processPipes('dotnet', [dll, 'serve', mode, '-', '-']);
  const sequence = [[0, 2], [1, 3], [0, 3], [-1, 2], [-1, 1], [1, 2]];
  let client, socket;
  const approve = async code => {
    const desktop = await next(host);
    assert.ok(/^\d{6}$/.test(code) && desktop === code, 'Remote pairing code mismatch');
    host.child.stdin.end(code + '\n');
  };
  try {
    const ticket = await next(host);
    if (platform === 'harmony') {
      const peer = parseInkCastInvitation(ticket);
      assert.ok(peer.address === '127.0.0.1' && peer.pages && !peer.sends);
      const state = new InkCastPageFrames();
      socket = connect({ host: peer.address, port: peer.port, ca: inkCastCertificatePem(peer),
        minVersion: 'TLSv1.2', rejectUnauthorized: true });
      socket.setTimeout(12000, () => socket.destroy(new Error('Page control timed out')));
      socket.once('secureConnect', () => {
        if (!socket.authorized || socket.getPeerCertificate().raw.toString('base64') !== peer.certificate) {
          socket.destroy(new Error('Wrong remote certificate'));
          return;
        }
        socket.write(inkCastGreeting(peer));
      });
      let cursor = 0;
      for await (const chunk of socket) {
        const number = state.number, previous = state.state;
        const reply = state.accept(chunk.toString('utf8'));
        if (!number && state.number) await approve(state.number);
        if (reply) socket.write(reply);
        if (state.state === previous) continue;
        const index = sequence[cursor++][1];
        assert.deepEqual(state.state, { index, count: 3, busy: false });
        assert.equal(state.canRequest(-1), index !== 1);
        assert.equal(state.canRequest(1), index !== 3);
        if (cursor === sequence.length) { socket.end(); break; }
        await new Promise(resolve => setTimeout(resolve, 260));
        socket.write(state.request(sequence[cursor][0]));
      }
      assert.equal(cursor, sequence.length);
    } else {
      client = processPipes(java, ['-cp', classpath, probe, mode]);
      client.child.stdin.write(ticket + '\n');
      await approve(await next(client));
      for (const [i, [step, index]] of sequence.entries()) {
        if (i) client.child.stdin.write(step + '\n');
        const reply = JSON.parse(await next(client));
        assert.deepEqual(reply, { Version: 2, Type: 'pages', Index: index, Count: 3, Busy: false });
      }
      client.child.stdin.end('quit\n');
      const problem = await client.exit;
      if (problem) throw new Error('Kotlin page probe failed ' + problem);
    }
    const problem = await host.exit;
    if (problem) throw new Error('Windows page probe failed ' + problem);
  } finally {
    socket?.destroy();
    if (client?.child.exitCode === null) client.child.kill();
    if (host.child.exitCode === null) host.child.kill();
  }
}
