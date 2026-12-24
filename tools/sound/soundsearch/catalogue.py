"""The csv and xlsx lists some packs ship: rows that name a sound file, with its description and keywords."""
import csv
import io
import re
import zipfile
from xml.etree import ElementTree

# Header (lower case, letters only) -> field. Anything else in a list is not used.
COLUMNS = {'filename': 'file', 'file': 'file', 'description': 'description', 'fxname': 'title', 'category': 'category',
           'subcategory': 'category', 'keywords': 'keywords', 'library': 'library', 'libraryname': 'library', 'supplier': 'supplier'}


def rows(path, name):
    table = _xlsx(path) if name.lower().endswith('.xlsx') else _csv(path)
    header = None
    for cells in table:
        if header is None:
            keys = [COLUMNS.get(re.sub(r'[^a-z]', '', c.lower())) for c in cells]
            if 'file' in keys:
                header = keys
            continue
        out = {}
        for key, cell in zip(header, cells):
            cell = re.sub(r'\s+', ' ', cell).strip(' ,')
            if key and cell:
                out[key] = f'{out[key]}, {cell}' if key in out else cell
        if 'file' in out and len(out) > 1:
            yield out.pop('file'), out


def _csv(path):
    with open(path, 'rb') as f:
        raw = f.read()
    if raw[:2] in (b'\xff\xfe', b'\xfe\xff'):
        text = raw.decode('utf-16', 'replace')
    else:
        try:
            text = raw.decode('utf-8-sig')
        except UnicodeDecodeError:
            text = raw.decode('cp1252', 'replace')
    first = text[:2000]
    return csv.reader(io.StringIO(text, newline=''), delimiter=max(',;\t', key=first.count))


def _xlsx(path):
    with zipfile.ZipFile(path) as z:
        names = z.namelist()
        tag = lambda e: e.tag.rsplit('}', 1)[-1]
        shared = []
        if 'xl/sharedStrings.xml' in names:
            for item in ElementTree.fromstring(z.read('xl/sharedStrings.xml')):
                shared.append(''.join(t.text or '' for t in item.iter() if tag(t) == 't'))
        for sheet in sorted(n for n in names if re.fullmatch(r'xl/worksheets/sheet\d+\.xml', n)):
            for row in ElementTree.fromstring(z.read(sheet)).iter():
                if tag(row) != 'row':
                    continue
                cells = []
                for c in row:
                    letters = re.match(r'[A-Z]+', c.get('r', ''))
                    if letters:
                        column = 0
                        for x in letters.group():
                            column = column * 26 + ord(x) - 64
                        cells += [''] * (column - 1 - len(cells))
                    text = ''.join(t.text or '' for t in c.iter() if tag(t) in ('v', 't'))
                    cells.append(shared[int(text)] if c.get('t') == 's' and text.isdigit() else text)
                yield cells
