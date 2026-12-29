import { common } from '@kit.AbilityKit';
import { util } from '@kit.ArkTS';
import { fileIo, fileUri, picker } from '@kit.CoreFileKit';
import { t } from '@inkcanvas/core';
import { commitPickedDocument, PickedDocumentRecoveryError } from '@inkcanvas/platform';
import type { SourceDocument } from '@inkcanvas/platform';

export interface DocumentSaveRequest {
  name: string;
  extension: string;
  type: string;
  output: Uint8Array | string;
  original: SourceDocument | null;
  isCurrent?: () => boolean;
}

interface ChosenDocument {
  uri: string;
  name: string;
}

async function chooseOutput(context: common.UIAbilityContext, name: string, extension: string,
  type: string): Promise<ChosenDocument | null> {
  const options: picker.DocumentSaveOptions = {
    newFileNames: [name],
    fileSuffixChoices: [type.replace(/\|/g, ' ') + '|' + extension]
  };
  if (canIUse('SystemCapability.FileManagement.UserFileService.FolderSelection')) options.autoCreateEmptyFile = false;
  const uris = await new picker.DocumentViewPicker(context).save(options);
  if (uris.length !== 1 || !uris[0]) return null;
  const uri = uris[0];
  let chosenName = '';
  try { chosenName = new fileUri.FileUri(uri).name; } catch {}
  if (chosenName && (!chosenName.toLowerCase().endsWith(extension) ||
    !chosenName.slice(0, -extension.length).trim() || /[\\/:*?"<>|\u0000-\u001f\u007f]/.test(chosenName))) {
    throw new Error(t('dialogs.toast.saveFailed'));
  }
  return { uri, name: chosenName };
}

export async function savePickedDocument(context: common.UIAbilityContext, request: DocumentSaveRequest,
  confirmReplace: (name: string) => Promise<boolean>, offerRecovery: (name: string) => Promise<boolean>): Promise<boolean> {
  const chosen = await chooseOutput(context, request.name, request.extension, request.type);
  if (chosen === null || request.isCurrent?.() === false) return false;
  const backupPath = context.cacheDir.length > 0 ? context.cacheDir + '/save-original-' + util.generateRandomUUID() + '.bak' : '';
  try {
    return await commitPickedDocument(request.output, { uri: chosen.uri, name: chosen.name, backupPath,
      original: request.original, confirmReplace, isCurrent: request.isCurrent });
  } catch (error) {
    if (!(error instanceof PickedDocumentRecoveryError)) throw error as Error;
    if (!await offerRecovery(error.originalName)) return false;
    const stem = error.originalName.slice(0, -request.extension.length);
    const name = 'recovered-' + Array.from(stem).slice(0, 54).join('') + request.extension;
    const recovery = await chooseOutput(context, name, request.extension, request.type);
    if (recovery !== null && await commitPickedDocument(error.backupPath, { uri: recovery.uri, name: recovery.name,
      backupPath: '', original: { uri: chosen.uri, fileId: '' }, confirmReplace: async () => false })) {
      try { await fileIo.unlink(error.backupPath); } catch {}
    }
    return false;
  }
}
