import { asset } from '@kit.AssetStoreKit';
import { util } from '@kit.ArkTS';
import { BusinessError } from '@kit.BasicServicesKit';
import { AssistantProtocol, t } from '@inkcanvas/core';

interface AssistantSecret {
  endpoint: string;
  protocol: AssistantProtocol;
  key: string;
}

function alias(id: string): asset.AssetMap {
  if (!/^[0-9a-f-]{36}$/i.test(id)) throw new Error(t('modules.ai.connectionSettings.credentialsUnreadable'));
  const query: asset.AssetMap = new Map<asset.Tag, asset.Value>();
  query.set(asset.Tag.ALIAS, util.TextEncoder.create('utf-8').encodeInto('inkcanvas.ai.' + id));
  return query;
}

export async function storeAssistantKey(endpoint: string, protocol: AssistantProtocol, key: string): Promise<string> {
  if (!endpoint.startsWith('https://') || !/^[\x21-\x7e]{1,1024}$/.test(key)) {
    throw new Error(t('dialogs.toast.invalidModelConfig'));
  }
  const id = util.generateRandomUUID();
  const attrs = alias(id);
  const secret: AssistantSecret = { endpoint, protocol, key };
  const bytes = util.TextEncoder.create('utf-8').encodeInto(JSON.stringify(secret));
  attrs.set(asset.Tag.SECRET, bytes);
  attrs.set(asset.Tag.ACCESSIBILITY, asset.Accessibility.DEVICE_UNLOCKED);
  try {
    await asset.add(attrs);
    return id;
  } finally {
    bytes.fill(0);
  }
}

export async function readAssistantKey(id: string, endpoint: string, protocol: AssistantProtocol): Promise<string> {
  if (!id) return '';
  const query = alias(id);
  query.set(asset.Tag.RETURN_TYPE, asset.ReturnType.ALL);
  const values = await asset.query(query);
  const bytes = values[0]?.get(asset.Tag.SECRET) as Uint8Array;
  if (!(bytes instanceof Uint8Array)) throw new Error(t('modules.ai.connectionSettings.credentialsUnreadable'));
  try {
    const value = JSON.parse(util.TextDecoder.create('utf-8').decodeToString(bytes)) as AssistantSecret;
    if (value.endpoint !== endpoint || value.protocol !== protocol || !value.key) {
      throw new Error(t('modules.ai.connectionSettings.credentialsUnreadable'));
    }
    return value.key;
  } finally {
    bytes.fill(0);
  }
}

export async function removeAssistantKey(id: string): Promise<void> {
  if (!id) return;
  try {
    await asset.remove(alias(id));
  } catch (error) {
    if ((error as BusinessError).code !== asset.ErrorCode.NOT_FOUND) {
      throw new Error(t('modules.ai.connectionSettings.credentialsUnreadable'));
    }
  }
}
