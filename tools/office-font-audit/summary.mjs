const median = values => {
  const list = values.filter(Number.isFinite).sort((a, b) => a - b);
  const n = list.length;
  return n ? Math.round((list[(n - 1) >> 1] + list[n >> 1]) / 2) : '—';
};
const percent = n => Number.isFinite(n) ? (100 * n).toFixed(2) + '%' : '—';
const min = values => Math.min(...values.filter(Number.isFinite));
const turns = rows => rows.flatMap(row => row.pages.map(p => p.turnMs));
const consistent = rows => new Set(rows.map(r => JSON.stringify([r.count, r.recall, r.anchors,
  r.pages.map(p => [p.length, p.recall, p.layout, p.aspectError, p.boundaryDelta])]))).size === 1;
const uniq = values => [...new Set(values)].join(' / ');

export function summarize(report) {
  const lines = ['# Word 字体压力测试', '',
    '本次使用全新配置的桌面无头浏览器，仅反映字体替换带来的排版风险。不能推算安卓或鸿蒙真机速度，也不计入正式验收。', '',
    '原件及参考图来自本地 paired 清单。每种字体栈运行 ' + report.runs + ' 次。首屏含传输、转换、分页及首图，不含文件读取、字体预加载和每种格式的首次预热。耗时取中位数，单位为毫秒。', '',
    '浏览器为 ' + report.browser + '。渲染器摘要为 `' + report.renderer + '`。', '',
    '| 字体栈 | 页数有差异的文件 | 对比桌面基线有文字变动的页面 | 最低整篇召回 | 最低同页召回 | 最低布局 F1 | 段落换页 | 首屏 | 翻页 |',
    '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |'];
  const details = [];
  for (const profile of report.scenarios) {
    const rows = report.rows.filter(r => r.scenario === profile);
    const pages = rows.flatMap(r => r.pages);
    const docs = [...new Set(rows.map(r => r.name))];
    const differences = new Set(rows.filter(r => r.count !== r.expected).map(r => r.name)).size;
    const changed = new Set(rows.flatMap(r => r.pages.filter(p => p.changed).map(p => r.name + '#' + p.index))).size;
    const first = rows.filter(r => r.pass === 1);
    const moved = group => group.reduce((sum, r) => sum + r.anchors.moved, 0) + '/' +
      group.reduce((sum, r) => sum + r.anchors.matched, 0);
    const drift = docs.filter(name => !consistent(rows.filter(r => r.name === name)));
    lines.push('| ' + [profile, differences + '/' + docs.length, changed, percent(min(rows.map(r => r.recall))),
      percent(min(pages.map(p => p.recall))), percent(min(pages.map(p => p.layout))),
      moved(first), median(rows.map(r => r.firstMs)), median(turns(rows))].join(' | ') + ' |');
    details.push('', '## ' + profile, '',
      '| 原件 | 参照页数 | 实测页数 | 整篇召回 | 最低同页召回 | 最低布局 F1 | 分页偏移字符数 | 段落换页 | 同页 P90 | 首屏 | DOC 转换 | Word 加载 | 翻页 |',
      '| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |');
    for (const name of docs) {
      const group = rows.filter(r => r.name === name), all = group.flatMap(r => r.pages);
      details.push('| ' + [name, group[0].expected, uniq(group.map(r => r.count)), percent(min(group.map(r => r.recall))),
        percent(min(all.map(p => p.recall))), percent(min(all.map(p => p.layout))),
        Math.max(...all.map(p => Math.abs(p.boundaryDelta))), moved(group.slice(0, 1)), percent(group[0].anchors.p90),
        median(group.map(r => r.firstMs)), median(group.map(r => r.conversionMs)),
        median(group.map(r => r.wordLoadMs)), median(turns(group))].join(' | ') + ' |');
    }
    if (report.runs > 1) details.push('', drift.length ? '复测指标出现差异的文件包括 ' + drift.join('、') + '。' :
      '各轮的页数、逐页指标和段落坐标统计均一致。');
    const used = new Set(rows.flatMap(r => Object.keys(r.glyphs)));
    details.push('', '字形探针实际使用的字体包括 ' + [...used].sort().join('、') + '。');
  }
  lines.push('', '整篇及同页召回按归一化相邻字符统计。仅在对应页均存在时计入同页召回和布局 F1，缺页和多页另列。分页偏移为相对同轮桌面基线的最大累计字符数差。多轮运行的最低分取最小值，变动页按文件和页码去重。', '段落换页取首轮，分母为与桌面基线成功配对的原文段落。剔除重复、跨页拆分及文字有变的段落。同页 P90 是同一页内首个字母、汉字或数字相对页面的偏移距离第 90 百分位，以页高百分比表示。', ...details, '');
  return lines.join('\n');
}
