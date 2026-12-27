// Device-private at-rest encryption. The file fingerprint and purpose are authenticated
// by binding the relative path. No password, URI, document title or source body is stored.
import { asset } from '@kit.AssetStoreKit';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { util } from '@kit.ArkTS';
import { BusinessError } from '@kit.BasicServicesKit';

const PREFIX = 'ICK-COURSEWARE-2:';
const MAX_PLAINTEXT = 24 * 1024 * 1024;

function bytes(text: string): Uint8Array {
  return util.TextEncoder.create('utf-8').encodeInto(text);
}

function alias(): asset.AssetMap {
  const attrs = new Map<asset.Tag, asset.Value>();
  attrs.set(asset.Tag.ALIAS, bytes('inkcanvas.courseware.v2'));
  return attrs;
}

function readSecret(): Uint8Array {
  const query = alias();
  query.set(asset.Tag.RETURN_TYPE, asset.ReturnType.ALL);
  const rows = asset.querySync(query);
  const raw = rows[0]?.get(asset.Tag.SECRET) as Uint8Array;
  if (!(raw instanceof Uint8Array) || raw.length !== 32) throw new Error('Missing archive key');
  return raw;
}

function loadSecret(create: boolean): Uint8Array {
  try { return readSecret(); }
  catch (error) {
    if (!create || (error as BusinessError).code !== asset.ErrorCode.NOT_FOUND) throw error as Error;
  }
  const value = cryptoFramework.createRandom().generateRandomSync(32).data;
  try {
    const attrs = alias();
    attrs.set(asset.Tag.SECRET, value);
    attrs.set(asset.Tag.ACCESSIBILITY, asset.Accessibility.DEVICE_UNLOCKED);
    attrs.set(asset.Tag.SYNC_TYPE, asset.SyncType.NEVER);
    attrs.set(asset.Tag.CONFLICT_RESOLUTION, asset.ConflictResolution.THROW_ERROR);
    asset.addSync(attrs);
  } catch (error) {
    // A foreground flush and an asynchronous checkpoint may start together.
    if ((error as BusinessError).code !== asset.ErrorCode.DUPLICATED) throw error as Error;
  } finally { value.fill(0); }
  return readSecret();
}

function crypt(path: string, value: Uint8Array, iv: Uint8Array, tag: Uint8Array | null, create: boolean): Uint8Array {
  const secret = loadSecret(create && tag === null);
  try {
    const key = cryptoFramework.createSymKeyGenerator('AES256').convertKeySync({ data: secret });
    try {
      const params: cryptoFramework.GcmParamsSpec = {
        algName: 'GcmParamsSpec',
        iv: { data: iv },
        aad: { data: bytes(PREFIX + path) },
        authTag: { data: tag ?? new Uint8Array(16) }
      };
      const cipher = cryptoFramework.createCipher('AES256|GCM|NoPadding');
      const mode = tag === null ? cryptoFramework.CryptoMode.ENCRYPT_MODE : cryptoFramework.CryptoMode.DECRYPT_MODE;
      cipher.initSync(mode, key, params);
      const result = cipher.doFinalSync({ data: value }).data;
      if (result.length !== value.length + (tag === null ? 16 : 0)) throw new Error('Incomplete archive');
      return result;
    } finally { key.clearMem(); }
  } finally { secret.fill(0); }
}

export function sealCourseware(path: string, text: string, create: boolean): string {
  if (!text.length || text.length > MAX_PLAINTEXT) throw new Error('Invalid archive size');
  const raw = bytes(text);
  try {
    if (raw.length > MAX_PLAINTEXT) throw new Error('Oversized archive');
    const iv = cryptoFramework.createRandom().generateRandomSync(12).data;
    const sealed = crypt(path, raw, iv, null, create);
    const packet = new Uint8Array(iv.length + sealed.length);
    packet.set(iv);
    packet.set(sealed, iv.length);
    return PREFIX + new util.Base64Helper().encodeToStringSync(packet);
  } finally { raw.fill(0); }
}

export function unsealCourseware(path: string, stored: string): string {
  if (!stored.startsWith(PREFIX)) throw new Error('Unsupported archive');
  const packet = new util.Base64Helper().decodeSync(stored.slice(PREFIX.length));
  if (packet.length <= 28 || packet.length > MAX_PLAINTEXT + 28) throw new Error('Invalid archive size');
  const value = crypt(path, packet.slice(12, -16), packet.slice(0, 12), packet.slice(-16), false);
  try { return util.TextDecoder.create('utf-8').decodeToString(value); }
  finally { value.fill(0); }
}
