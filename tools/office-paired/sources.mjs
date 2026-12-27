// Predeclared pairs. The base names follow the publishers' download pages.
// Attribution, licence restrictions and the MEXT page offsets are documented in docs/OFFICE-PAIRED.md.
const mhlw = 'https://www.mhlw.go.jp/content/';
const mext = 'https://www.mext.go.jp/component/a_menu/education/detail/__icsFiles/afieldfile/2016/';
const umd = 'https://www.cs.umd.edu/~nau/planning/slides/';
const cos = 'https://www.cs.princeton.edu/courses/archive/spring25/cos418/docs/';
const fall17 = 'https://www.cs.princeton.edu/courses/archive/fall17/cos418/docs/';
const spring17 = 'https://www.cs.princeton.edu/courses/archive/spring17/cos518/docs/';

function pair(name, office, pdf, pages = null) {
  return { name, office, pdf, pages };
}

export const candidates = [
  // All four legacy Word forms with PDF counterparts on the Jisedai page, in source order.
  ...[[36, 38], [45, 44], [49, 100], [53, 51]].map(([doc, pdf]) =>
    pair('jisedai-' + doc + '.doc', mhlw + (1349000 + doc).toString().padStart(9, '0') + '.doc',
      mhlw + (1349000 + pdf).toString().padStart(9, '0') + '.pdf')),
  // Five translations of the same blank form. Do not treat these as five independent designs.
  ...[['en', 780], ['zh', 782], ['ko', 784], ['vi', 801], ['th', 805]].map(([lang, doc]) =>
    pair('form-' + lang + '.docx', mhlw + '001764' + doc + '.docx', mhlw + '001764' + (doc - 1) + '.pdf')),
  pair('mext-1.docx', mext + '12/13/1380556_1.docx', mext + '12/13/1367897_2.pdf', [1]),
  pair('mext-23.docx', mext + '12/13/1380564_5.docx', mext + '03/10/1367897_4.pdf', [5, 6]),
  // The first eight published chapters (chapter 8 does not appear in the index).
  ...['01', '02', '03', '04', '05', '06', '07', '09'].map(n =>
    pair('planning-' + n + '.ppt', umd + 'chapter' + n + '.ppt', umd + 'chapter' + n + '.pdf')),
  ...['intro', 'course-overview', 'rpc', 'rpc-failure', 'time', 'vc', 'snapshots', 'eventual-bayou']
    .map((slug, i) => {
      const path = cos + 'L' + (i + 1) + '-' + slug;
      return pair('cos418-' + (i + 1) + '.pptx', path + '.pptx', path + '.pdf');
    }),
  // Spring 2025 exceeded the intake size limit for all eight PPTX. Supplement before rendering.
  ...['rpc', 'nfs', 'time', 'vc'].map((slug, i) => {
    const path = fall17 + 'L' + (i + 2) + '-' + slug;
    return pair('fall418-' + (i + 2) + '.pptx', path + '.pptx', path + '.pdf');
  }),
  ...['naming-consistency', 'strong-consistency', 'consensus', 'transactions', 'transactions-II', 'db-stores']
    .map((slug, i) => {
      const path = spring17 + 'L' + (i + 2) + '-' + slug;
      return pair('spring518-' + (i + 2) + '.pptx', path + '.pptx', path + '.pdf');
    })
];
