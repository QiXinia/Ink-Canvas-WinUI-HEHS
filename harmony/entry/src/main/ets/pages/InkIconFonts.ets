import type { UIContext } from '@kit.ArkUI';

export function registerInkIconFonts(uiContext: UIContext): boolean {
  try {
    const fonts = uiContext.getFont();
    fonts.registerFont({ familyName: 'InkFluentIcons', familySrc: $rawfile('fonts/FluentSystemIcons.ttf') });
    fonts.registerFont({ familyName: 'InkFluentIconsRegular', familySrc: $rawfile('fonts/FluentSystemIcons-Regular.ttf') });
    return true;
  } catch {
    return false;
  }
}
