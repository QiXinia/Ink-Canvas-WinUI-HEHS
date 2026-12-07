export interface McpServerHost {
  status: () => string;
  addText: (text: string) => boolean;
}

interface RpcInput {
  jsonrpc: string;
  method: string;
  id?: number | string;
  params?: Record<string, Object>;
}

interface RpcError {
  code: number;
  message: string;
}

interface RpcOutput {
  jsonrpc: string;
  id: number | string;
  result?: Object;
  error?: RpcError;
}

const PROTOCOL = '2025-11-25';
const CATALOG: Object = {
  tools: [
    {
      name: 'canvas_status', description: 'Read the current Ink Canvas surface and page',
      inputSchema: { type: 'object', properties: {}, additionalProperties: false }
    },
    {
      name: 'insert_board_text', description: 'Insert editable text in the open whiteboard',
      inputSchema: {
        type: 'object', properties: { text: { type: 'string', maxLength: 4000 } },
        required: ['text'], additionalProperties: false
      }
    }
  ]
};

export function dispatchMcpJson(raw: string, host: McpServerHost): string | null {
  let request: RpcInput;
  try {
    request = JSON.parse(raw) as RpcInput;
  } catch {
    return JSON.stringify(errorResponse(null, -32700, 'Parse error'));
  }
  if (request === null || typeof request !== 'object' || request.jsonrpc !== '2.0' ||
    typeof request.method !== 'string' || (request.id !== undefined &&
    typeof request.id !== 'string' && typeof request.id !== 'number')) {
    return JSON.stringify(errorResponse(null, -32600, 'Invalid Request'));
  }
  if (request.id === undefined) return null;
  const response: RpcOutput = { jsonrpc: '2.0', id: request.id };
  if (request.method === 'initialize') {
    const requested = request.params?.['protocolVersion'];
    const version = requested === '2025-06-18' ? '2025-06-18' : PROTOCOL;
    response.result = {
      protocolVersion: version, capabilities: { tools: {} },
      serverInfo: { name: 'Ink Canvas Harmony', version: '1.0.0' }
    } as Object;
  } else if (request.method === 'ping') {
    response.result = {} as Object;
  } else if (request.method === 'tools/list') {
    response.result = CATALOG;
  } else if (request.method === 'tools/call') {
    const name = request.params?.['name'];
    const args = request.params?.['arguments'] as Record<string, Object> | undefined;
    const text = args?.['text'];
    if (name === 'canvas_status') {
      response.result = toolResult(host.status(), false);
    } else if (name === 'insert_board_text' && typeof text === 'string' &&
      text.trim().length > 0 && text.length <= 4000) {
      const applied = host.addText(text);
      response.result = toolResult(applied ? '已插入原生白板文字' : '请打开白板后重试', !applied);
    } else {
      response.error = { code: -32602, message: '无效的工具名称或参数' };
    }
  } else {
    response.error = { code: -32601, message: 'Method not found' };
  }
  return JSON.stringify(response);
}

function errorResponse(id: number | string | null, code: number, message: string): Object {
  const response: Record<string, Object> = { jsonrpc: '2.0', error: { code, message } as Object };
  if (id !== null) response['id'] = id;
  return response;
}

function toolResult(text: string, isError: boolean): Object {
  return { content: [{ type: 'text', text }], isError } as Object;
}
