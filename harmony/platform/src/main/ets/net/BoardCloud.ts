import { http } from '@kit.NetworkKit';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { url } from '@kit.ArkTS';

export interface CloudBoardEntry {
  id: string;
  name: string;
  sha256: string;
  size: number;
}

interface UploadTicket {
  complete: boolean;
  id: string;
  upload_url: string;
  headers: Record<string, string>;
}

const MAX_TRANSFER: number = 64 * 1024 * 1024;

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
    return this.list();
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
    this.request?.destroy();
    this.request = null;
    this.accessToken = '';
    this.base = '';
  }

  private async api(path: string, method: http.RequestMethod, payload?: Object): Promise<Record<string, Object>> {
    if (!this.base) throw new Error('请先登录云同步');
    const headers: Record<string, string> = { 'Content-Type': 'application/json' };
    if (this.accessToken.length > 0) headers['Authorization'] = 'Bearer ' + this.accessToken;
    const response = await this.send(this.base + path, {
      method: method, header: headers, extraData: payload === undefined ? undefined : JSON.stringify(payload),
      expectDataType: http.HttpDataType.STRING, maxLimit: 1024 * 1024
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
        throw new Error(response.responseCode === 401 ? '登录失败或已过期' : '云同步失败（HTTP ' + response.responseCode + '）');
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
