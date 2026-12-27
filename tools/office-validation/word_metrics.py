"""Inspect the layout metadata of a verified package from word-metrics.mjs."""
import collections
import io
import json
import sys
import xml.etree.ElementTree as ET
import zipfile

package = zipfile.ZipFile(io.BytesIO(sys.stdin.buffer.read()))


def xml(part):
    name = 'word/' + part + '.xml'
    if name not in package.namelist():
        return ET.Element(part)
    if package.getinfo(name).file_size > 32 * 1024 * 1024:
        raise ValueError('XML size limit')
    data = package.read(name)
    if b'<!DOCTYPE' in data.upper():
        raise ValueError('DTD is not supported')
    root = ET.fromstring(data)
    for item in root.iter():
        item.tag = item.tag.rsplit('}', 1)[-1]
        item.attrib = {k.rsplit('}', 1)[-1]: v for k, v in item.attrib.items()}
    return root


def props(node, path, allowed):
    source = node.find(path)
    if source is None:
        return {}
    return {item.tag: (item.get('val') if set(item.attrib) == {'val'} else item.attrib or True)
            for item in source if item.tag in allowed}


run = 'rFonts sz szCs spacing lang kern position vertAlign w'.split()
para = ('pStyle spacing ind jc widowControl keepNext keepLines contextualSpacing snapToGrid '
        'pageBreakBefore adjustRightInd wordWrap kinsoku autoSpaceDE autoSpaceDN textAlignment').split()
body = xml('document').find('body')
styles = xml('styles')
records = []
indices = {}
for p in body.iter('p'):
    indices[p] = len(records)
    record = dict(index=len(records), size=sum(len(k.text or '') for k in p.iter('t')),
                  props=props(p, 'pPr', para), mark=props(p, 'pPr/rPr', run))
    faces = collections.Counter(tuple(f.attrib.get(k) for k in ['ascii', 'eastAsia', 'hAnsi'])
                                for f in p.findall('r/rPr/rFonts'))
    record['fonts'] = [face for face, _ in faces.most_common(3)]
    record['sizes'] = collections.Counter(k.get('val') for k in p.findall('r/rPr/sz')).most_common(5)
    record['breaks'] = [k.get('type', 'line') for k in p.iter('br')]
    record['cached'] = len(list(p.iter('lastRenderedPageBreak')))
    record['tabs'] = len(p.findall('r/tab'))
    record['drawings'] = sum(len(list(p.iter(t))) for t in ['drawing', 'pict', 'object'])
    records.append(record)

tables = []
for tbl in body.iter('tbl'):
    rows = []
    for row in tbl.findall('tr'):
        rows.append(dict(props=props(row, 'trPr', ['trHeight', 'cantSplit', 'tblHeader']),
                         cells=[[indices[p] for p in cell.iter('p')] for cell in row.findall('tc')]))
    tables.append(dict(rows=rows, props=props(tbl, 'tblPr', ['tblStyle', 'tblLayout', 'tblW', 'tblInd', 'tblCellSpacing'])))
sections = []
for p in body:
    section = p.find('pPr/sectPr') if p.tag == 'p' else p if p.tag == 'sectPr' else None
    if section is not None:
        data = props(section, '.', ['type', 'docGrid', 'pgMar', 'pgSz', 'cols', 'lineNumType'])
        data['last'] = indices.get(p, len(records) - 1)
        sections.append(data)

print(json.dumps(dict(paragraphs=records, tables=tables, sections=sections,
                      defaults=props(styles, 'docDefaults/rPrDefault/rPr', run),
                      spacing=props(styles, 'docDefaults/pPrDefault/pPr', para),
                      compat=[v.tag for v in xml('settings').findall('compat/*') if v.tag != 'compatSetting'],
                      styles={s.get('styleId'): [s.get('default'), props(s, 'pPr', para), props(s, 'rPr', run)]
                              for s in styles.findall('style') if s.get('type') == 'paragraph'}),
                 ensure_ascii=False))
