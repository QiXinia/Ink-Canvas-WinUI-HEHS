import { fileIo } from '@kit.CoreFileKit';
import { taskpool, util } from '@kit.ArkTS';
import { cryptoFramework } from '@kit.CryptoArchitectureKit';
import { StorageService } from './StorageService';
import { sealCourseware, unsealCourseware } from './CoursewareSeal';
import { canRecoverOfficeInk } from './OfficeInkSource';

@Concurrent
function sealCheckpoint(path: string, text: string, create: boolean): string {
  return sealCourseware(path, text, create);
}

@Concurrent
function inspectOffice(path: string, kind: string): boolean {
  const file = fileIo.createRandomAccessFileSync(path, fileIo.OpenMode.READ_ONLY);
  try {
    const size = fileIo.statSync(path).size;
    return canRecoverOfficeInk(kind, size, (offset: number, count: number): Uint8Array => {
      const bytes = new ArrayBuffer(count);
      file.setFilePointer(offset);
      if (file.readSync(bytes) !== count) throw new Error('Incomplete Office header');
      return new Uint8Array(bytes);
    });
  } finally { file.close(); }
}

export async function allowsOfficeRecovery(path: string, kind: string): Promise<boolean> {
  try { return await taskpool.execute(inspectOffice, path, kind) as boolean; }
  catch { return false; }
}

export class CoursewareVault {
  private storage: StorageService;
  private canCreateKey: boolean = true;

  constructor(storage: StorageService) { this.storage = storage; }

  read(path: string): string | null {
    const file = this.storage.fullPathPublic(path);
    if (!fileIo.accessSync(file)) return null;
    const size = fileIo.statSync(file).size;
    if (!size || size > 34 * 1024 * 1024) throw new Error('Bad courseware archive size');
    return fileIo.readTextSync(file);
  }

  replace(path: string, data: string): boolean {
    return this.storage.writeTextAtomic(path, data, true);
  }

  remove(path: string): boolean { return this.storage.delete(path); }

  seal(path: string, plaintext: string): string {
    const sealed = sealCourseware(path, plaintext, this.canCreateKey);
    this.canCreateKey = false;
    return sealed;
  }

  async sealLater(path: string, plaintext: string): Promise<string> {
    const sealed = await taskpool.execute(sealCheckpoint, path, plaintext, this.canCreateKey) as string;
    this.canCreateKey = false;
    return sealed;
  }

  unseal(path: string, stored: string): string {
    this.canCreateKey = false;
    return unsealCourseware(path, stored);
  }

  digest(stored: string): string {
    const md = cryptoFramework.createMd('SHA256');
    md.updateSync({ data: util.TextEncoder.create('utf-8').encodeInto(stored) });
    return new util.Base64Helper().encodeToStringSync(md.digestSync().data);
  }
}
