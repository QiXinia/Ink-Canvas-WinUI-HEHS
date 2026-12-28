import { util } from '@kit.ArkTS';
import { BoardCloud, BoardCloudHttpError } from '@inkcanvas/platform';
import { CloudScreenEnd } from './CloudScreenPublish';
import type { CloudScreenConnection } from './CloudScreenPublish';

export function cloudScreenConnection(cloud: BoardCloud = new BoardCloud()): CloudScreenConnection {
  const base64 = new util.Base64Helper();
  return {
    signIn: (host: string, user: string, secret: string) => cloud.authenticate(host, user, secret),
    create: async (title: string): Promise<string> => (await cloud.createPresentation('screen', title)).id,
    upload: (id: string, seq: number, frame: ArrayBuffer) =>
      cloud.pushPresentationFrame(id, seq, base64.encodeToStringSync(new Uint8Array(frame))),
    stop: (id: string) => cloud.stopPresentation(id),
    cancel: () => cloud.cancelRequest(),
    close: () => cloud.close(),
    failure: (error: Object): CloudScreenEnd => {
      if (error instanceof BoardCloudHttpError) {
        if (error.status === 401 || error.status === 403) return CloudScreenEnd.Unauthorized;
        if (error.status === 404) return CloudScreenEnd.Ended;
      }
      return CloudScreenEnd.Network;
    }
  };
}
