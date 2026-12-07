import { socket } from '@kit.NetworkKit';
import { util } from '@kit.ArkTS';
import { is2in1 } from '../device/DeviceService';
import { dispatchMcpJson } from './McpProtocol';
import type { McpServerHost } from './McpProtocol';

const HOST = '127.0.0.1:18765';
const PROTOCOL = '2025-11-25';
const REQUEST_LIMIT = 32768;
export const DESKTOP_MCP_ENDPOINT = 'http://' + HOST + '/mcp';

export class DesktopMcpServer {
  private server: socket.TCPSocketServer | null = null;
  private clients: Map<number, socket.TCPSocketConnection> = new Map<number, socket.TCPSocketConnection>();
  private token: string = '';
  private encoder = util.TextEncoder.create('utf-8');
  private decoder = util.TextDecoder.create('utf-8', { fatal: true });

  async start(host: McpServerHost): Promise<string> {
    if (!is2in1()) throw new Error('此功能仅适用于鸿蒙电脑');
    if (this.server !== null) return this.token;
    const server = socket.constructTCPSocketServerInstance();
    this.server = server;
    this.token = util.generateRandomUUID(false) + util.generateRandomUUID(false);
    server.on('connect', (connection: socket.TCPSocketConnection): void => this.accept(connection, host));
    try {
      await server.listen({ address: '127.0.0.1', port: 18765, family: 1 });
      if (this.server !== server) throw new Error('MCP 服务已停止');
      return this.token;
    } catch (error) {
      if (this.server === server) await this.stop();
      throw new Error((error as Error).message || 'MCP 服务启动失败');
    }
  }

  async stop(): Promise<void> {
    const server = this.server;
    this.server = null;
    this.token = '';
    const connections = Array.from(this.clients.values());
    this.clients.clear();
    await Promise.all(connections.map(async (connection: socket.TCPSocketConnection): Promise<void> => {
      try { await connection.close(); } catch {}
    }));
    if (server !== null) {
      try { await server.close(); } catch {}
    }
  }

  private accept(connection: socket.TCPSocketConnection, host: McpServerHost): void {
    if (this.server === null || this.clients.size >= 16) {
      connection.close().catch(() => {});
      return;
    }
    const request = new Uint8Array(REQUEST_LIMIT);
    const token = this.token;
    let size = 0;
    let finished = false;
    this.clients.set(connection.clientId, connection);
    const timer = setTimeout(() => { connection.close().catch(() => {}); }, 5000);
    const cleanup = (): void => {
      clearTimeout(timer);
      if (this.clients.get(connection.clientId) === connection) this.clients.delete(connection.clientId);
    };
    connection.on('close', cleanup);
    connection.on('error', () => { cleanup(); connection.close().catch(() => {}); });
    connection.on('message', (info: socket.SocketMessageInfo): void => {
      if (finished) return;
      const chunk = new Uint8Array(info.message);
      if (size + chunk.length > request.length || token !== this.token) {
        finished = true;
        connection.close().catch(() => {});
        return;
      }
      request.set(chunk, size);
      size += chunk.length;
      const response = this.handleRequest(request.subarray(0, size), host, token);
      if (response.length === 0) return;
      finished = true;
      connection.send({ data: response }).catch(() => {}).finally(() => { connection.close().catch(() => {}); });
    });
  }

  private handleRequest(bytes: Uint8Array, host: McpServerHost, token: string): string {
    let bodyOffset = -1;
    for (let i = 3; i < bytes.length; i++) {
      if (bytes[i - 3] === 13 && bytes[i - 2] === 10 && bytes[i - 1] === 13 && bytes[i] === 10) {
        bodyOffset = i + 1;
        break;
      }
    }
    if (bodyOffset < 0) return bytes.length > 8192 ? this.http('431 Request Header Fields Too Large') : '';
    try {
      const lines = this.decoder.decodeToString(bytes.subarray(0, bodyOffset - 4)).split('\r\n');
      const requestLine = lines.shift() ?? '';
      const headers = new Map<string, string>();
      for (const line of lines) {
        const at = line.indexOf(':');
        const key = line.substring(0, at).toLowerCase();
        if (at < 1 || headers.has(key)) return this.http('400 Bad Request');
        headers.set(key, line.substring(at + 1).trim());
      }
      if (headers.has('origin') || headers.get('host') !== HOST) return this.http('403 Forbidden');
      if (headers.get('authorization') !== 'Bearer ' + token) return this.http('401 Unauthorized');
      const fields = requestLine.split(' ');
      if (fields[1] !== '/mcp') return this.http('404 Not Found');
      if (fields[0] !== 'POST') return this.http('405 Method Not Allowed');
      const version = headers.get('mcp-protocol-version');
      if (version !== undefined && version !== PROTOCOL && version !== '2025-06-18') return this.http('400 Bad Request');
      const length = headers.get('content-length') ?? '';
      if (headers.has('transfer-encoding') || !/^\d{1,5}$/.test(length)) return this.http('400 Bad Request');
      const end = bodyOffset + Number(length);
      if (end > REQUEST_LIMIT || bytes.length > end) return this.http('400 Bad Request');
      if (bytes.length < end) return '';
      const response = dispatchMcpJson(this.decoder.decodeToString(bytes.subarray(bodyOffset, end)), host);
      return response === null ? this.http('202 Accepted') : this.http('200 OK', response);
    } catch {
      return this.http('400 Bad Request');
    }
  }

  private http(status: string, body: string = ''): string {
    const length = this.encoder.encodeInto(body).length;
    return 'HTTP/1.1 ' + status + '\r\nConnection: close\r\nCache-Control: no-store\r\n' +
      'Content-Type: application/json\r\nContent-Length: ' + length + '\r\n\r\n' + body;
  }
}
