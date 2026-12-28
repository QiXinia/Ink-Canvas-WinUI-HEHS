// @parity src/InkCanvas.Modules.Pdf/PdfWindow.Toolbar.cs
// Page fields display one-based positions. Accept the decimal keyboards used by
// the bundled locales without accepting JavaScript expressions such as 1e2.
export function documentPageIndex(value: string, count: number): number {
  if (!Number.isSafeInteger(count) || count <= 0) return -1;
  const raw = value.trim().normalize('NFKC');
  let page = 0;
  for (let i = 0; i < raw.length; i++) {
    const code = raw.charCodeAt(i);
    let digit = code - 48;
    for (const zero of [0x660, 0x6f0, 0x966, 0xe50]) {
      if (code >= zero && code <= zero + 9) digit = code - zero;
    }
    if (digit < 0 || digit > 9) return -1;
    page = page * 10 + digit;
    if (page > count) return -1;
  }
  return page - 1;
}
