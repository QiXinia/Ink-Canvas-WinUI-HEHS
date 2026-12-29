import type { UIContext } from '@kit.ArkUI';
import { setInkIconReady } from '@inkcanvas/controls';

export function registerInkIconFonts(uiContext: UIContext): boolean {
  try {
    const fonts = uiContext.getFont();
    fonts.registerFont({ familyName: 'InkFluentIcons', familySrc: $rawfile('fonts/FluentSystemIcons.ttf') });
    fonts.registerFont({ familyName: 'InkFluentIconsRegular', familySrc: $rawfile('fonts/FluentSystemIcons-Regular.ttf') });
    setInkIconReady(true);
    return true;
  } catch {
    return false;
  }
}
