import { common } from '@kit.AbilityKit';
import { util } from '@kit.ArkTS';
import { fileUri, picker } from '@kit.CoreFileKit';
import { t } from '@inkcanvas/core';
import { commitPickedDocument } from '@inkcanvas/platform';
import type { SourceDocument } from '@inkcanvas/platform';

export interface DocumentSaveRequest {
  name: string;
  extension: string;
  type: string;
  output: Uint8Array | string;
  original: SourceDocument | null;
}

export async function savePickedDocument(context: common.UIAbilityContext, request: DocumentSaveRequest,
  confirmReplace: (name: string) => Promise<boolean>): Promise<boolean> {
  const options: picker.DocumentSaveOptions = {
    newFileNames: [request.name],
    fileSuffixChoices: [request.type.replace(/\|/g, ' ') + '|' + request.extension]
  };
  if (canIUse('SystemCapability.FileManagement.UserFileService.FolderSelection')) options.autoCreateEmptyFile = false;
  const uris = await new picker.DocumentViewPicker(context).save(options);
  if (uris.length !== 1 || !uris[0]) return false;
  const uri = uris[0];
  let name = '';
  try { name = new fileUri.FileUri(uri).name; } catch {}
  if (name && (!name.toLowerCase().endsWith(request.extension) ||
    !name.slice(0, -request.extension.length).trim() || /[\\/:*?"<>|\u0000-\u001f\u007f]/.test(name))) {
    throw new Error(t('dialogs.toast.saveFailed'));
  }
  const backupPath = context.cacheDir.length > 0 ? context.cacheDir + '/save-original-' + util.generateRandomUUID() + '.bak' : '';
  return await commitPickedDocument(request.output, { uri, name, backupPath, original: request.original, confirmReplace });
}
