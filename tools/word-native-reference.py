"""Convert the four desktop Word fixture PDFs into browser reference pages."""
import json
from pathlib import Path

import pymupdf


def main():
    folder = Path(__file__).resolve().parents[1] / 'artifacts' / 'current-office-native-word'
    records = []
    for name, token in (
        ('word-classroom.docx', '课堂阅读记录'),
        ('word-problems.doc', '应用题练习'),
        ('word-ledger.docx', '科学观察记录'),
        ('word-assembly.doc', '班会活动安排'),
    ):
        with pymupdf.open(folder / (name + '.pdf')) as pdf:
            if not 2 <= len(pdf) <= 8:
                raise ValueError(f'{name} produced {len(pdf)} pages. Expected a multi-page fixture.')
            pages = []
            for index, page in enumerate(pdf):
                size = page.rect
                scale = 540 / max(size.width, size.height)
                bitmap = page.get_pixmap(matrix=pymupdf.Matrix(scale, scale), alpha=False)
                image = f'{name}-{index}.png'
                bitmap.save(folder / image)
                text = page.get_text()
                if index == 0 and token not in text:
                    raise ValueError(f'Fixture title missing in PDF text layer for {name}')
                pages.append({'image': image, 'text': text, 'aspect': size.width / size.height})
            records.append({'name': name, 'pages': pages, 'token': token})
            print(f'{name} {len(pages)} pages')
    (folder / 'manifest.json').write_text(json.dumps(records, ensure_ascii=False) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
