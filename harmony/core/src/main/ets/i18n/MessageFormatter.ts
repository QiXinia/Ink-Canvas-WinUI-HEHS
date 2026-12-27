// @parity src/InkCanvas.Core/Localization/MessageFormatter.cs
// 纯逻辑：替换参数索引有效的数字占位符，越界索引保留原样；不做 {{ }} 转义。

export function formatMessage(template: string, args: string[]): string {
  let result = '';
  let i = 0;
  while (i < template.length) {
    const ch = template.charAt(i);
    if (ch === '{' && i + 2 < template.length) {
      let end = i + 1;
      while (end < template.length) {
        const digit = template.charAt(end);
        if (digit < '0' || digit > '9') break;
        end += 1;
      }
      if (end > i + 1 && end < template.length && template.charAt(end) === '}') {
        const index = Number(template.substring(i + 1, end));
        if (Number.isSafeInteger(index) && index >= 0 && index < args.length) {
          result += args[index];
          i = end + 1;
          continue;
        }
      }
    }
    result += ch;
    i += 1;
  }
  return result;
}
