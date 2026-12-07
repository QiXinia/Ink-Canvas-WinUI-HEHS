import { http } from '@kit.NetworkKit';
import { url } from '@kit.ArkTS';
import { is2in1 } from '../device/DeviceService';

interface McpEnvelope {
  id?: number;
  result?: Record<string, Object>;
  error?: McpError;
}

interface McpError {
  message: string;
  code?: number;
}

interface McpCatalogItem {
  name: string;
  description?: string;
  inputSchema?: Object;
  uri?: string;
  uriTemplate?: string;
  arguments?: Object[];
}

export interface McpTool {
  kind: string;
  name: string;
  description?: string;
  inputSchema?: Object;
  uri?: string;
  uriTemplate?: string;
}

export class DesktopMcp {
  private url: string = '';
  private token: string = '';
  private session: string = '';
  private protocol: string = '2025-06-18';
  private sequence: number = 0;
  private request: http.HttpRequest | null = null;
  private generation: number = 0;
  private kinds: string[] = [];
  private catalog: McpTool[] = [];
  private refreshTask: Promise<void> | null = null;
  private refreshTimer: number = -1;
  private onCatalogChanged: ((items: McpTool[]) => void) | null = null;

  async connect(address: string, token: string, onChanged?: (items: McpTool[]) => void): Promise<McpTool[]> {
    if (!is2in1()) throw new Error('此功能仅适用于鸿蒙电脑');
    this.disconnect();
    const generation = this.generation;
    const endpoint = url.URL.parseURL(address.trim());
    if (endpoint.protocol !== 'https:' || !endpoint.hostname || endpoint.username || endpoint.password || endpoint.hash ||
      /[\x00-\x1f\x7f]/.test(token)) {
      throw new Error('请输入有效的 HTTPS MCP 地址与令牌');
    }
    this.url = endpoint.href;
    this.token = token.trim();
    this.protocol = '2025-06-18';
    try {
      const info: Record<string, string> = { name: 'Ink Canvas Harmony Edition', version: '1.0.0' };
      const params: Record<string, Object> = { protocolVersion: this.protocol, capabilities: new Object(), clientInfo: info };
      const initialized = await this.send('initialize', params);
      const negotiated = initialized['protocolVersion'];
      if (negotiated !== '2025-03-26' && negotiated !== '2025-06-18' && negotiated !== '2025-11-25') {
        throw new Error('服务端返回了不兼容的 MCP 协议版本');
      }
      this.protocol = negotiated as string;
      await this.send('notifications/initialized', new Object(), true);
      const capabilities = initialized['capabilities'] as Record<string, Object> | undefined;
      for (const kind of ['tools', 'resources', 'prompts']) {
        if (capabilities?.[kind] !== undefined) this.kinds.push(kind);
      }
      this.catalog = await this.readCatalog(generation);
      this.onCatalogChanged = onChanged ?? null;
      if (onChanged !== undefined) {
        this.refreshTimer = setInterval(() => {
          if (this.request === null && this.refreshTask === null) this.refreshTask = this.refreshCatalog();
        }, 12000);
      }
      return this.catalog.slice();
    } catch (error) {
      if (this.generation === generation) this.disconnect();
      throw new Error((error as Error).message);
    }
  }

  async invoke(tool: McpTool, json: string): Promise<string> {
    if (!is2in1()) throw new Error('此功能仅适用于鸿蒙电脑');
    const generation = this.generation;
    if (this.refreshTask !== null) await this.refreshTask;
    if (generation !== this.generation) throw new Error('MCP 会话已断开');
    if (tool.kind === 'resources' || tool.kind === 'resourceTemplates') {
      const uri = tool.kind === 'resources' ? tool.uri ?? '' : json.trim();
      if (!/^[a-zA-Z][a-zA-Z\d+.-]*:[^\s{}]+$/.test(uri) || uri.length > 8192) {
        throw new Error('请输入已展开的资源 URI');
      }
      const params: Record<string, string> = { uri: uri };
      return JSON.stringify(await this.send('resources/read', params), null, 2);
    }
    const args = JSON.parse(json) as Object;
    if (args === null || typeof args !== 'object' || Array.isArray(args)) {
      throw new Error('工具参数必须是 JSON 对象');
    }
    if (tool.kind === 'prompts') {
      const values = args as Record<string, Object>;
      if (Object.keys(values).some((key: string): boolean => typeof values[key] !== 'string')) {
        throw new Error('提示词参数值必须是字符串');
      }
    }
    const params: Record<string, Object> = { name: tool.name, arguments: args };
    const result = await this.send(tool.kind === 'prompts' ? 'prompts/get' : 'tools/call', params);
    return JSON.stringify(result, null, 2);
  }

  private async readCatalog(generation: number): Promise<McpTool[]> {
    const result: McpTool[] = [];
    for (const kind of this.kinds) {
      if (generation !== this.generation) throw new Error('MCP 会话已断开');
      result.push(...await this.listCatalog(kind));
      if (kind === 'resources') result.push(...await this.listCatalog('resourceTemplates'));
    }
    if (generation !== this.generation) throw new Error('MCP 会话已断开');
    return result;
  }

  private async refreshCatalog(): Promise<void> {
    const generation = this.generation;
    try {
      const entries = await this.readCatalog(generation);
      if (JSON.stringify(entries) !== JSON.stringify(this.catalog)) {
        this.catalog = entries;
        this.onCatalogChanged?.(entries.slice());
      }
    } catch (error) {
      // A failed refresh leaves the last successful catalogue available for this session.
    } finally {
      if (generation === this.generation) this.refreshTask = null;
    }
  }

  private async listCatalog(kind: string): Promise<McpTool[]> {
    const entries: McpTool[] = [];
    const keys = new Set<string>();
    const cursors = new Set<string>();
    let cursor = '';
    for (let pageIndex = 0; pageIndex < 40 && entries.length < 1000; pageIndex++) {
      const params: Record<string, string> = {};
      if (cursor.length > 0) params['cursor'] = cursor;
      let page: Record<string, Object>;
      try {
        page = await this.send(kind === 'resourceTemplates' ? 'resources/templates/list' : kind + '/list', params);
      } catch (error) {
        if (kind === 'resourceTemplates' && pageIndex === 0 && (error as Error).name === 'McpMethodNotFound') return [];
        throw new Error((error as Error).message);
      }
      const items = page[kind] as McpCatalogItem[] | undefined;
      if (!Array.isArray(items)) throw new Error('MCP 目录格式无效');
      for (const item of items) {
        if (item === null || typeof item.name !== 'string') continue;
        const key = kind === 'resources' ? item.uri : (kind === 'resourceTemplates' ? item.uriTemplate : item.name);
        if (typeof key !== 'string' || key.length === 0 || keys.has(key)) continue;
        keys.add(key);
        entries.push({ kind: kind, name: item.name, description: item.description, uri: item.uri, uriTemplate: item.uriTemplate,
          inputSchema: kind === 'prompts' ? item.arguments : item.inputSchema });
        if (entries.length >= 1000) break;
      }
      const next = page['nextCursor'];
      if (typeof next !== 'string' || next.length === 0 || cursors.has(next as string)) break;
      cursor = next as string;
      cursors.add(cursor);
    }
    return entries;
  }

  disconnect(): void {
    this.generation++;
    if (this.refreshTimer >= 0) clearInterval(this.refreshTimer);
    this.refreshTimer = -1;
    this.refreshTask = null;
    this.onCatalogChanged = null;
    this.kinds = [];
    this.catalog = [];
    this.request?.destroy();
    this.request = null;
    this.url = '';
    this.token = '';
    this.session = '';
  }

  private async send(method: string, params: Object, notification: boolean = false): Promise<Record<string, Object>> {
    if (this.url.length === 0 || this.request !== null) throw new Error('MCP 会话不可用或有请求正在进行');
    const message: Record<string, Object> = { jsonrpc: '2.0', method: method, params: params };
    const id = ++this.sequence;
    if (!notification) message['id'] = id;
    const headers: Record<string, string> = {
      'Content-Type': 'application/json', 'Accept': 'application/json, text/event-stream'
    };
    if (method !== 'initialize') headers['MCP-Protocol-Version'] = this.protocol;
    if (this.token.length > 0) headers['Authorization'] = 'Bearer ' + this.token;
    if (this.session.length > 0) headers['Mcp-Session-Id'] = this.session;
    const request = http.createHttp();
    this.request = request;
    try {
      const response = await request.request(this.url, {
        method: http.RequestMethod.POST, header: headers, extraData: JSON.stringify(message),
        expectDataType: http.HttpDataType.STRING, usingCache: false, connectTimeout: 10000,
        readTimeout: 20000, maxLimit: 1024 * 1024
      });
      if (this.request !== request) throw new Error('MCP 会话已断开');
      if (response.responseCode < 200 || response.responseCode >= 300) {
        throw new Error('MCP 请求失败（HTTP ' + response.responseCode + '）');
      }
      const responseHeaders = response.header as Record<string, Object>;
      for (const key of Object.keys(responseHeaders)) {
        if (key.toLowerCase() === 'mcp-session-id') {
          const value = responseHeaders[key];
          if (typeof value === 'string') this.session = value as string;
        }
      }
      if (notification) return {};
      const body = response.result as string;
      const messages: string[] = body.trimStart().startsWith('{') ? [body] :
        body.split(/\r?\n\r?\n/).map((event: string): string =>
          event.split(/\r?\n/).filter((line: string): boolean => line.startsWith('data:'))
            .map((line: string): string => line.substring(5).trimStart()).join('\n'));
      for (const data of messages) {
        if (data.length === 0) continue;
        const reply = JSON.parse(data) as McpEnvelope;
        if (reply.id !== id) continue;
        if (reply.error !== undefined) {
          const error = new Error(reply.error.message);
          if (reply.error.code === -32601) error.name = 'McpMethodNotFound';
          throw error;
        }
        if (reply.result !== undefined) return reply.result;
      }
      throw new Error('未收到匹配的 MCP 响应');
    } finally {
      if (this.request === request) {
        this.request = null;
        request.destroy();
      }
    }
  }
}
