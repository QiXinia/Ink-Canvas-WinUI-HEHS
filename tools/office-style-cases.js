// The independent slide set includes native charts, grouped objects and inherited shape styles.
(async () => {
  'use strict';
  const { api, report, assert, check, receive, open, pixels, all, between } = window.drawingChecks;
  const drawing = 'http://schemas.openxmlformats.org/drawingml/2006/main';

  for (const ext of ['ppt', 'pptx']) {
    await check(ext + ' explicit 3 pt border scales with the displayed page and keeps the center transparent', async () => {
      const full = await open('certificate.' + ext);
      const thumb = await pixels(await receive(api.page(0, 0, 720)));
      for (const { rgb, width } of [full, thumb]) {
        const painted = between(20, 70, x => {
          const [r, , b] = rgb(x, 830);
          return b - r > 60;
        });
        assert(painted >= 6 && painted <= 10, 'Border line width at ' + width + ': ' + painted);
        assert(rgb(120, 720).every(c => c > 240), 'Explicit noFill overridden');
      }
    });
    await check(ext + ' themed gradient, nested shape labels and rotation are visible', async () => {
      const { rgb } = await open('layers.' + ext);
      const top = rgb(530, 345), bottom = rgb(530, 643);
      assert(top[0] > bottom[0] + 32 && top[2] - top[0] > 65 && bottom[2] - bottom[0] > 65,
        'Wrong gradient direction or saturation ' + [top, bottom]);
      const white = x => between(409, 547, y => rgb(x, y).every(c => c > 202)) > 2;
      assert(between(380, 507, white) > 25 && between(342, 364, white) < 5, 'Missing or misplaced white text');
      assert(rgb(1310, 895)[2] - rgb(1310, 895)[0] > 65, 'Lost third object');
    });
  }

  await check('author-defined solid fill and text run override the theme', async () => {
    const { rgb } = await open('layers.pptx', doc => {
      const sp = all(doc, 'sp').find(item => all(item, 'prstGeom')[0]?.getAttribute('prst') === 'ellipse');
      const fill = (parent, hex) => {
        const paint = doc.createElementNS(drawing, 'a:solidFill');
        const color = doc.createElementNS(drawing, 'a:srgbClr');
        color.setAttribute('val', hex);
        paint.appendChild(color);
        parent.appendChild(paint);
      };
      fill(all(sp, 'spPr')[0], '0F842B');
      const style = doc.createElementNS(drawing, 'a:rPr');
      fill(style, 'FCF33B');
      all(sp, 'r')[0].prepend(style);
    });
    for (const y of [345, 643]) {
      const [r, g, b] = rgb(530, y);
      assert(g > 100 && r < 65 && b < 80, 'Lost user fill ' + [r, g, b]);
    }
    const yellow = x => between(409, 547, y => {
      const [r, g, b] = rgb(x, y);
      return r > 180 && g > 190 && b < 120;
    });
    assert(between(380, 507, x => yellow(x) > 1) > 20, 'Lost user font color');
  });

  await check('cached bar chart draws grid, tick labels and rightmost series at native proportions', async () => {
    const { rgb } = await open('chart.pptx');
    const dark = (x, y) => Math.max(...rgb(x, y)) < 168;
    const grid = between(350, 960, y => between(312, 1220, x => dark(x, y)) > 560);
    assert(grid >= 6, 'Missing horizontal grid ' + grid);
    const ticks = between(339, 1030, y => between(155, 236, x => dark(x, y)) > 1);
    assert(ticks > 152, 'Invisible or undersized numeric axis ' + ticks);
    const [red, , blue] = rgb(1340, 922);
    assert(blue - red > 60, 'Legend took the width of the last bar');
    const text = (await receive(api.textPage(0))).join(' ');
    for (const key of ['Temperature by season', 'Water', 'Winter', 'Air']) assert(text.includes(key), 'Missing ' + key);
  });
  await fetch('report', { method: 'POST', body: JSON.stringify(report) });
})();
