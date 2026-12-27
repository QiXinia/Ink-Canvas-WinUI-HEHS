// @parity src/InkCanvas.Modules.AiAssistant/Providers/AiProviderPayload.cs
import { AssistantRole } from './AssistantTypes';
import type { AssistantRequest } from './AssistantTypes';

export enum AssistantProtocol {
  Gateway = 0,
  Chat = 1,
  Responses = 2,
  Anthropic = 3,
  Google = 4
}

export interface AssistantModelProfile {
  name: string;
  endpoint: string;
  model: string;
  protocol?: AssistantProtocol;
  credentialId?: string;
}

interface ProviderTurn {
  role: string;
  content: string | Object[];
}

interface GoogleTurn {
  role: string;
  parts: Object[];
}

export function assistantEndpoint(endpoint: string, protocol: AssistantProtocol, model: string): string {
  if (protocol === AssistantProtocol.Gateway) return endpoint;
  const base = endpoint.replace(/\/+$/, '').replace(/\/(chat\/completions|messages|responses)$/i, '');
  if (protocol === AssistantProtocol.Responses) return base + '/responses';
  if (protocol === AssistantProtocol.Anthropic) return base + '/messages';
  if (protocol === AssistantProtocol.Google) {
    const root = base.replace(/\/models\/[^/]+:(streamGenerateContent|generateContent)$/i, '');
    return root + '/models/' + encodeURIComponent(model.replace(/^models\//, '')) + ':streamGenerateContent?alt=sse';
  }
  return base + '/chat/completions';
}

export function assistantHeaders(protocol: AssistantProtocol, key: string): Record<string, string> {
  const headers: Record<string, string> = { 'Content-Type': 'application/json', 'Accept': 'text/event-stream' };
  if (protocol === AssistantProtocol.Anthropic) headers['anthropic-version'] = '2023-06-01';
  if (key) {
    if (protocol === AssistantProtocol.Anthropic) headers['x-api-key'] = key;
    else if (protocol === AssistantProtocol.Google) headers['x-goog-api-key'] = key;
    else headers['Authorization'] = 'Bearer ' + key;
  }
  return headers;
}

interface ImageSource {
  type: string;
  media_type: string;
  data: string;
}

interface ProviderPart {
  type?: string;
  text?: string;
  image_url?: string | Record<string, string>;
  source?: ImageSource;
  inlineData?: Record<string, string>;
}

function imagePart(protocol: AssistantProtocol, jpeg: string): ProviderPart {
  if (protocol === AssistantProtocol.Google) return { inlineData: { mimeType: 'image/jpeg', data: jpeg } };
  if (protocol === AssistantProtocol.Anthropic) {
    return { type: 'image', source: { type: 'base64', media_type: 'image/jpeg', data: jpeg } };
  }
  const url = 'data:image/jpeg;base64,' + jpeg;
  if (protocol === AssistantProtocol.Responses) return { type: 'input_image', image_url: url };
  return { type: 'image_url', image_url: { url: url } };
}

export function assistantProviderBody(request: AssistantRequest, protocol: AssistantProtocol, model: string,
  system: string, prompt: string): string {
  const messages: ProviderTurn[] = [];
  if (protocol === AssistantProtocol.Chat) messages.push({ role: 'system', content: system });
  const googleTurns: GoogleTurn[] = [];
  const history = request.Messages ?? [];
  // Automatic recognition has no typed first question. A follow-up still needs a user turn
  // before the first assistant reply, especially for providers enforcing alternating roles.
  if (history[0]?.Role === AssistantRole.Assistant) {
    if (protocol === AssistantProtocol.Google) {
      const first: ProviderPart = { text: prompt };
      googleTurns.push({ role: 'user', parts: [first] });
    } else messages.push({ role: 'user', content: prompt });
  }
  let question = prompt;
  for (let i = 0; i < history.length; i++) {
    const message = history[i];
    const user = message.Role === AssistantRole.User;
    if (user && i === history.length - 1) {
      question = message.Text || prompt;
      break;
    }
    if (!message.Text) continue;
    if (protocol === AssistantProtocol.Google) {
      const text: ProviderPart = { text: message.Text };
      googleTurns.push({ role: user ? 'user' : 'model', parts: [text] });
    } else messages.push({ role: user ? 'user' : 'assistant', content: message.Text });
  }

  const images: string[] = [];
  if (request.ImageBase64) images.push(request.ImageBase64);
  for (const file of request.Attachments ?? []) {
    if (file.ImageBase64) images.push(file.ImageBase64);
    if (file.Text) question += '\n\n[' + file.Name + ']\n' + file.Text;
  }
  const text: ProviderPart = { text: question };
  if (protocol !== AssistantProtocol.Google) text.type = protocol === AssistantProtocol.Responses ? 'input_text' : 'text';
  const parts: ProviderPart[] = [text];
  for (const jpeg of images) parts.push(imagePart(protocol, jpeg));
  if (protocol === AssistantProtocol.Google) {
    googleTurns.push({ role: 'user', parts });
    const instruction: ProviderPart = { text: system };
    const systemInstruction: Record<string, Object> = { 'parts': [instruction] };
    const google: Record<string, Object> = { 'systemInstruction': systemInstruction, 'contents': googleTurns };
    return JSON.stringify(google);
  }
  messages.push({ role: 'user', content: images.length ? parts : question });
  const body: Record<string, Object> = { 'model': model, 'stream': true };
  if (protocol === AssistantProtocol.Responses) {
    body['instructions'] = system;
    body['input'] = messages;
    body['store'] = false;
  } else {
    body['messages'] = messages;
    if (protocol === AssistantProtocol.Anthropic) {
      body['system'] = system;
      body['max_tokens'] = 4096;
    }
  }
  return JSON.stringify(body);
}
