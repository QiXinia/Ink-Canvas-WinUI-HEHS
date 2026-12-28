import { http } from '@kit.NetworkKit';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { url } from '@kit.ArkTS';

export interface CloudBoardEntry {
  id: string;
  name: string;
  sha256: string;
  size: number;
}

export interface CloudPresentationEntry {
  id: string;
  kind: string;
  title: string;
  revision: number;
}

export interface CloudPresentationFrame {
  revision: number;
  data: Object | null;
}

export class BoardCloudHttpError extends Error {
  readonly status: number;

  constructor(status: number) {
    super(status === 401 ? '登录失败或已过期' : '云同步失败（HTTP ' + status + '）');
    this.status = status;
  }
}

interface UploadTicket {
  complete: boolean;
  id: string;
  upload_url: string;
  headers: Record<string, string>;
}

const MAX_TRANSFER: number = 64 * 1024 * 1024;
const PRESENTATION_STOP_TIMEOUT = 3000;

function httpsUrl(value: string): url.URL {
  const parsed = url.URL.parseURL(value.trim());
  if (parsed.protocol !== 'https:' || parsed.username || parsed.password || parsed.hash || !parsed.hostname) {
    throw new Error('请输入有效的 HTTPS 地址');
  }
  return parsed;
}

async function sha256(bytes: Uint8Array): Promise<string> {
  const digest = cryptoFramework.createMd('SHA256');
  await digest.update({ data: bytes });
  const output = await digest.digest();
  let value = '';
  for (const byte of output.data) value += byte.toString(16).padStart(2, '0');
  return value;
}

export class BoardCloud {
  private base: string = '';
  private accessToken: string = '';
  private request: http.HttpRequest | null = null;

  async login(endpoint: string, email: string, password: string): Promise<CloudBoardEntry[]> {
    await this.authenticate(endpoint, email, password);
    return this.list();
  }

  async authenticate(endpoint: string, email: string, password: string): Promise<void> {
    this.close();
    const address = httpsUrl(endpoint);
    if (address.search) throw new Error('服务地址不能包含查询参数');
    this.base = address.href.replace(/\/+$/, '') + '/';
    const account: Record<string, string> = { email: email.trim(), password: password };
    const login = await this.api('v1/auth/login', http.RequestMethod.POST, account);
    const token = login['access_token'];
    if (typeof token !== 'string' || token.length === 0 || /[\r\n]/.test(token as string)) {
      throw new Error('云端登录响应无效');
    }
    this.accessToken = token as string;
  }

  async createPresentation(kind: string, title: string): Promise<CloudPresentationEntry> {
    const name = title.trim();
    if ((kind !== 'lab' && kind !== 'screen') || !name || Array.from(name).length > 80 ||
      /[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/.test(name)) throw new Error('Invalid cloud presentation');
    const request: Record<string, string> = { kind, title: name };
    const response = await this.presentationApi('v1/presentations', http.RequestMethod.POST, request);
    const entry = response as Object as CloudPresentationEntry;
    if (!this.validPresentation(entry) || entry.kind !== kind || entry.revision !== 0) {
      throw new Error('Invalid cloud presentation response');
    }
    return entry;
  }

  async listPresentations(): Promise<CloudPresentationEntry[]> {
    const response = await this.presentationApi('v1/presentations', http.RequestMethod.GET);
    const entries = response['items'] as CloudPresentationEntry[];
    if (!Array.isArray(entries) || entries.length > 4 ||
      entries.some((entry: CloudPresentationEntry) => !this.validPresentation(entry)) ||
      new Set<string>(entries.map((entry: CloudPresentationEntry): string => entry.id)).size !== entries.length) {
      throw new Error('Invalid cloud presentation list');
    }
    return entries;
  }

  async pushPresentationFrame(id: string, seq: number, data: Object): Promise<number> {
    if (!Number.isInteger(seq) || seq <= 0 || seq > 2147483647) throw new Error('Invalid presentation sequence');
    const request: Record<string, Object> = { seq, data };
    const path = this.presentationPath(id) + '/frame';
    const response = await this.presentationApi(path, http.RequestMethod.POST, request);
    const revision = response['revision'] as number;
    if (!Number.isSafeInteger(revision) || revision <= 0) throw new Error('Invalid presentation revision');
    return revision;
  }

  async pullPresentationFrame(id: string, after: number): Promise<CloudPresentationFrame> {
    if (!Number.isSafeInteger(after) || after < 0) throw new Error('Invalid presentation revision');
    const path = this.presentationPath(id) + '/frame?after=' + after.toString();
    const response = await this.presentationApi(path, http.RequestMethod.GET);
    const frame = response as Object as CloudPresentationFrame;
    if (!Number.isSafeInteger(frame.revision) || frame.revision < after || frame.data === undefined) {
      throw new Error('Invalid presentation response');
    }
    return frame;
  }

  async stopPresentation(id: string): Promise<void> {
    const request: Record<string, Object> = {};
    let timer = -1;
    try {
      const stopping = this.presentationApi(this.presentationPath(id) + '/stop', http.RequestMethod.POST, request);
      const active = this.request;
      const deadline = new Promise<Record<string, Object>>((_, reject) => {
        timer = setTimeout(() => {
          if (active !== null && this.request === active) this.cancelRequest();
          reject(new Error('Cloud presentation stop timed out'));
        }, PRESENTATION_STOP_TIMEOUT);
      });
      const response = await Promise.race([stopping, deadline]);
      if ((response['stopped'] as boolean) !== true) throw new Error('Cloud presentation did not stop');
    } catch (error) {
      if (!(error instanceof BoardCloudHttpError) || error.status !== 404) throw error as Error;
    } finally { clearTimeout(timer); }
  }

  private validPresentation(entry: CloudPresentationEntry): boolean {
    return !!entry && typeof entry.id === 'string' && /^[a-f0-9]{32}$/.test(entry.id) &&
      (entry.kind === 'lab' || entry.kind === 'screen') && typeof entry.title === 'string' &&
      entry.title.length > 0 && Array.from(entry.title).length <= 80 &&
      !/[\u0000-\u001f\u007f-\u009f\u202a-\u202e\u2066-\u2069]/.test(entry.title) &&
      Number.isSafeInteger(entry.revision) && entry.revision >= 0;
  }

  private presentationPath(id: string): string {
    if (!/^[a-f0-9]{32}$/.test(id)) throw new Error('Invalid cloud presentation identifier');
    return 'v1/presentations/' + id;
  }

  private presentationApi(path: string, method: http.RequestMethod, payload?: Object): Promise<Record<string, Object>> {
    if (!this.accessToken) throw new Error('Cloud presentation is not signed in');
    return this.api(path, method, payload, 10000);
  }

  async list(): Promise<CloudBoardEntry[]> {
    const cloud = await this.api('v1/files?limit=100', http.RequestMethod.GET);
    const files = cloud['files'] as CloudBoardEntry[];
    if (!Array.isArray(files)) throw new Error('云端文稿列表无效');
    return files.filter((item: CloudBoardEntry) => /^[a-f\d]{32}$/i.test(item.id) &&
      typeof item.name === 'string' && item.name.toLowerCase().endsWith('.icink'));
  }

  async upload(name: string, archive: Uint8Array): Promise<CloudBoardEntry[]> {
    if (archive.length === 0 || archive.length > MAX_TRANSFER) throw new Error('白板超过 64 MiB 上传上限');
    const hash = await sha256(archive);
    const metadata: Record<string, Object> = { name: name, sha256: hash, size: archive.length };
    const ticket = await this.api('v1/files/uploads', http.RequestMethod.POST, metadata) as Object as UploadTicket;
    if (!ticket.complete) {
      if (!/^[a-f\d]{32}$/i.test(ticket.id)) throw new Error('上传凭据无效');
      const headers: Record<string, string> = { 'Content-Type': 'application/octet-stream' };
      for (const key of Object.keys(ticket.headers ?? {})) {
        if (key.toLowerCase() !== 'authorization') headers[key] = ticket.headers[key];
      }
      await this.send(httpsUrl(ticket.upload_url).href, {
        method: http.RequestMethod.PUT, header: headers, extraData: archive.slice().buffer,
        readTimeout: 60000, expectDataType: http.HttpDataType.STRING
      });
      await this.api('v1/files/' + ticket.id + '/commit', http.RequestMethod.POST);
    }
    return this.list();
  }

  async download(file: CloudBoardEntry): Promise<Uint8Array> {
    if (!/^[a-f\d]{32}$/i.test(file.id) || !/^[a-f\d]{64}$/i.test(file.sha256) ||
      !Number.isInteger(file.size) || file.size <= 0 || file.size > MAX_TRANSFER) {
      throw new Error('文件元数据无效或超过 64 MiB');
    }
    const ticket = await this.api('v1/files/' + file.id + '/download', http.RequestMethod.GET);
    const data = await this.send(httpsUrl(ticket['download_url'] as string).href, {
      method: http.RequestMethod.GET, expectDataType: http.HttpDataType.ARRAY_BUFFER,
      maxLimit: file.size + 1, readTimeout: 60000
    });
    const bytes = new Uint8Array(data as ArrayBuffer);
    if (bytes.length !== file.size || await sha256(bytes) !== file.sha256.toLowerCase()) {
      throw new Error('云端文稿完整性校验失败');
    }
    return bytes;
  }

  close(): void {
    this.cancelRequest();
    this.accessToken = '';
    this.base = '';
  }

  cancelRequest(): void {
    const previous = this.request;
    this.request = null;
    try { previous?.destroy(); } catch {}
  }

  private async api(path: string, method: http.RequestMethod, payload?: Object,
    readTimeout?: number): Promise<Record<string, Object>> {
    if (!this.base) throw new Error('请先登录云同步');
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (this.accessToken.length > 0) headers['Authorization'] = 'Bearer ' + this.accessToken;
    const response = await this.send(this.base + path, {
      method: method, header: headers, extraData: payload === undefined ? undefined : JSON.stringify(payload),
      expectDataType: http.HttpDataType.STRING, maxLimit: 1024 * 1024, maxRedirects: 0, readTimeout
    });
    return JSON.parse(response as string) as Record<string, Object>;
  }

  private async send(address: string, options: http.HttpRequestOptions): Promise<string | Object | ArrayBuffer> {
    if (this.request !== null) throw new Error('已有云同步请求正在运行');
    options.usingCache = false;
    options.connectTimeout = 10000;
    const request = http.createHttp();
    this.request = request;
    try {
      const response = await request.request(address, options);
      if (this.request !== request) throw new Error('云同步会话已关闭');
      if (response.responseCode < 200 || response.responseCode >= 300) {
        throw new BoardCloudHttpError(response.responseCode);
      }
      return response.result;
    } finally {
      if (this.request === request) {
        request.destroy();
        this.request = null;
      }
    }
  }
}
