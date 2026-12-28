export interface ShortWritingSettingsLayout {
  compact: boolean;
  previewWidth: number;
  previewHeight: number;
}

export function shortWritingSettingsLayout(width: number, height: number, sidebar: boolean): ShortWritingSettingsLayout {
  const compact = width > height && height < 460;
  const contentWidth = sidebar ? Math.min(width * 0.94, 1080) - (width >= 1000 ? 260 : 226) - 1 : width;
  const contentHeight = sidebar ? Math.min(height * 0.88, 780) : height;
  const split = compact && contentWidth >= 420 && contentHeight >= 240;
  return { compact, previewWidth: split ? Math.min(310, Math.floor((contentWidth - 24) * 0.46)) : 0,
    previewHeight: split ? Math.min(142, Math.floor(contentHeight - 184)) : 142 };
}
