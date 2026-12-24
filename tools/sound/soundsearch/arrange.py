"""Turns what was read into what is searched: packs, one entry for the same sound in several files, sets of variations, kinds,
cleaned text. Rebuilt whole from the database in one go (no sound file is opened), so a rule changed here or in words.py or
rules/ only needs `sounds index` again."""
import hashlib
import json
import os
import re
from collections import Counter, defaultdict
from pathlib import Path

from . import config, store, words

SEARCHED_FIELDS = ('title', 'subtitle', 'subject', 'comment', 'description', 'keywords', 'category')
TEXT_PER_SET = 3000


def _stamp():
    h = hashlib.sha1()
    for path in (Path(__file__), Path(words.__file__), *config.rules('kinds.txt')):
        h.update(path.read_bytes().replace(b'\r\n', b'\n'))
    return h.hexdigest()


def needed(db):
    return store.get(db, 'arranged') != _stamp()


def load_rules():
    rules = []
    for path in config.rules('kinds.txt'):
        for line in path.read_text('utf-8').splitlines():
            m = re.fullmatch(r'\s*([^#].*?)\s*(?:>\s*(\d+))?\s*=\s*(\w+)\s*', line)
            if m and m.group(3) in words.KINDS:
                rules.append((m.group(1).lower(), int(m.group(2) or 0), m.group(3)))
    return rules


class Sound:
    """One sound: all files that hold it, the best first."""
    __slots__ = ('files', 'set_key', 'kind', 'why')


def run(db):
    files = [dict(r) for r in db.execute(
        "SELECT id, path, duration, rate, channels, bits, codec, tags, audio_hash, lossy_source FROM files WHERE error IS NULL OR error = ''")]
    layout = store.get(db, 'layout')
    packs = _packs(files, json.loads(layout) if layout else None)
    sounds = _sounds(files, packs)
    rules = load_rules()
    sets = defaultdict(list)
    for s in sounds:
        f = s.files[0]
        pack = packs[f['pack']]
        s.set_key = (f['pack'], f['folders_key'], f['family'].lower())
        genre = json.loads(f['tags']).get('genre', [''])[0] if f['tags'] else ''
        above = [pack['top']] if pack['top'] else []
        s.kind, s.why = words.kind_of([*above, pack['words'], *f['folders']], f['stem'], f['duration'], genre, rules, f['path'])
        sets[s.set_key].append(s)
    for members in sets.values():
        members.sort(key=lambda s: words.natural(s.files[0]['path']))

    listed = _listed(db, files)
    prefixes = _prefixes(sets)
    texts, dropped = _texts(sets, listed)
    _write(db, files, packs, sets, listed, prefixes, texts, dropped)


LOSSY = ('mp3', 'vorbis', 'opus', 'adpcm')


def is_lossy(f):
    """Lossy itself, or a FLAC made from a lossy file (`sounds flac`)."""
    return f['codec'] in LOSSY or bool(f.get('lossy_source'))


def _packs(files, layout=None):
    """Finds each file's pack. A top folder that holds only folders of sounds (FX, Music) is a shelf, and its folders are the packs;
    any other top folder is one pack; files in the root are 'loose'. Adds pack, folders, stem to every file.
    layout: {top folder: depth} of a library made by `sounds flac` (its layout.json): SFX/<publisher>/<pack> is 3, Unsorted/<pack> 2."""
    loose, below = Counter(), defaultdict(set)
    for f in files:
        parts = re.split(r'[\\/]', f['path'])
        f['parts'] = parts
        if len(parts) == 2:
            loose[parts[0]] += 1
        elif len(parts) > 2:
            below[parts[0]].add(parts[1])
    packs = {}
    children = defaultdict(set)
    for f in files:
        parts = f.pop('parts')
        if layout and parts[0] in layout:
            depth = min(layout[parts[0]], len(parts) - 1)
        else:
            depth = 0 if len(parts) == 1 else 2 if len(parts) > 2 and not loose[parts[0]] and len(below[parts[0]]) > 1 else 1
        f['pack'] = '/'.join(parts[:depth])
        f['folders'] = parts[depth:-1]
        f['stem'] = os.path.splitext(parts[-1])[0]
        packs.setdefault(f['pack'], {'top': parts[0] if depth >= 2 else '', 'folder': parts[depth - 1] if depth else '', 'eight': False,
                                     'publisher': parts[1] if depth == 3 else None})
        children[f['pack']].add(f['folders'][0] if f['folders'] else None)
        if words.has_8_bit(f['stem']):
            packs[f['pack']]['eight'] = True

    known = Counter()
    for f in files:
        known.update(words.split_words(' '.join([*f['folders'], f['stem']])).lower().split())
    small = {'and', 'of', 'ui', 'fx', 'in', 'on', 'the', 'to', 'vol'}
    known = {w for w, n in known.items() if w in small or (len(w) > 2 and n >= 15 and w.isalpha())}
    for path, p in packs.items():
        inner = children[path]
        only = next(iter(inner)) if len(inner) == 1 else None
        name = p['folder']
        glued = re.fullmatch(r'[a-z0-9_]+', name) is not None
        said = words.split_words(name)
        said = ' '.join(words.segment(w, known) or w if len(w) > 8 and w.isalpha() and w.islower() else w for w in said.split())
        letters = [re.sub(r'[\W_]+', '', x or '').lower()[:5] for x in (only, name)]
        p['title'] = (only.replace('_', ' ') if glued and letters[0] == letters[1] else name.replace('_', ' ') if not glued else said) or '(loose files)'
        p['words'] = said if words.split_words(p['title']) == said else f"{said} {words.split_words(p['title'])}"
        if not p['folder']:
            p['words'] = ''
    return packs


def _sounds(files, packs):
    """Groups the files that hold the same sound: the same path once format words are gone (and nearly the same length),
    or the same sound data anywhere in the library."""
    by_name = defaultdict(list)
    for f in files:
        style = packs[f['pack']]['eight']
        f['folders_key'] = tuple(k for k in (re.sub(r'[()\s]+', ' ', words.format_free(x)).strip() for x in f['folders']) if k)
        f['family'] = words.family_name(words.format_cut(f['stem'], style))
        by_name[(f['pack'], f['folders_key'], words.format_free(f['stem'], style))].append(f)

    parent = {f['id']: f['id'] for f in files}

    def top(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    for group in by_name.values():
        group.sort(key=lambda f: f['duration'] or 0)
        for a, b in zip(group, group[1:]):
            # mp3 adds up to a tenth of a second of padding.
            if a['duration'] and b['duration'] and b['duration'] - a['duration'] <= max(0.15, 0.02 * b['duration']):
                parent[top(b['id'])] = top(a['id'])
    by_hash = {}
    for f in files:
        if f['audio_hash']:
            key = (f['audio_hash'], f['rate'], f['channels'], f['bits'])
            parent[top(f['id'])] = top(by_hash.setdefault(key, f['id']))

    groups = defaultdict(list)
    for f in files:
        groups[top(f['id'])].append(f)
    sounds = []
    for group in groups.values():
        s = Sound()
        s.files = sorted(group, key=lambda f: (f['pack'] == '', is_lossy(f),
                                               -(f['bits'] or 0), -(f['rate'] or 0), -(f['channels'] or 0), f['path'].lower()))
        sounds.append(s)
    return sounds


def _prefixes(sets):
    """{'Oak Works', ...}: makers' names that start nearly every file name of a pack ('Oak Works - Down')."""
    heads, total = defaultdict(Counter), Counter()
    for (pack, _, _), members in sets.items():
        total[pack] += 1
        m = re.match(r'(.{3,40}?)\s*-\s+\S', members[0].files[0]['family'])
        if m:
            heads[pack][m.group(1)] += 1
    out = set()
    for pack, c in heads.items():
        head, n = c.most_common(1)[0]
        if n >= 5 and n >= 0.8 * total[pack]:
            out.add(head)
    return out


def _listed(db, files):
    """{file id: catalogue fields}, for rows of a list in a folder above the file."""
    rows, stems = defaultdict(list), defaultdict(list)
    for r in db.execute('SELECT source, name, fields FROM catalogue'):
        rows[r['name']].append((os.path.dirname(r['source']), r['fields']))
        stems[os.path.splitext(r['name'])[0]].append((os.path.dirname(r['source']), r['fields']))   # x.wav in the list, x.flac now
    out = {}
    for f in files:
        name = re.split(r'[\\/]', f['path'])[-1].lower()
        stem = os.path.splitext(name)[0]
        for folder, fields in rows.get(name) or rows.get(stem) or stems.get(stem, ()):
            if f['path'].startswith(folder):
                out[f['id']] = json.loads(fields)
                break
    return out


def _texts(sets, listed):
    """{set: (keywords, descriptions)} without what a pack repeats over many sets, and what was dropped."""
    found, count, total = {}, defaultdict(Counter), Counter()
    for key, members in sets.items():
        total[key[0]] += 1
        texts = {}
        for s in members:
            for f in s.files:
                tags = json.loads(f['tags']) if f['tags'] else {}
                from_list = listed.get(f['id'], {})
                for field in SEARCHED_FIELDS:
                    for text in [*tags.get(field, ()), *([from_list[field]] if field in from_list else ())]:
                        texts.setdefault(text, field)
        found[key] = texts
        for text in texts:
            count[key[0]][text] += 1
    dropped, out = [], {}
    for pack, c in count.items():
        n = total[pack]
        for text, sets_with in c.items():
            if sets_with >= 40 or (sets_with >= 8 and sets_with >= 0.2 * n):
                dropped.append((pack, sets_with, text))
    gone = {(p, t) for p, _, t in dropped}
    for key, texts in found.items():
        own = words.word_set(sets[key][0].files[0]['family'])
        keywords, descriptions = [], []
        for text, field in texts.items():
            if (key[0], text) in gone:
                continue
            description, listed_words = words.clean_text(text)
            if field in ('keywords', 'category') and description:
                description, listed_words = '', description
            if description and not words.word_set(description) <= own:
                descriptions.append(words.split_words(description))
            if listed_words:
                keywords.append(words.split_words(listed_words))
        for other in sorted({f['family'] for s in sets[key] for f in s.files}):      # the same sound has another name in another pack
            if not words.word_set(other) <= own:
                descriptions.append(words.split_words(other))
        out[key] = (_distinct(keywords), _distinct(descriptions))
    return out, dropped


def _distinct(texts):
    """Each word once, in order: variations repeat each other's text, which would outweigh a sound that says it once."""
    return ' '.join(dict.fromkeys(' '.join(texts).lower().split()))[:TEXT_PER_SET]


def _write(db, files, packs, sets, listed, prefixes, texts, dropped):
    with db:
        for table in ('packs', 'places', 'sets', 'dropped', 'words'):
            db.execute(f'DELETE FROM {table}')
        ids = {path: i + 1 for i, path in enumerate(sorted(packs))}
        papers = [r[0].replace('\\', '/') for r in db.execute('SELECT path FROM papers ORDER BY path')]
        n_files = Counter(f['pack'] for f in files)
        n_sets = Counter(key[0] for key in sets)
        n_sounds = Counter(key[0] for key, members in sets.items() for _ in members)
        for path, p in packs.items():
            own = [x for x in papers if (x.startswith(path + '/') if path else '/' not in x)]
            licenses = [x for x in own if re.search(r'(?i)licen|eula|terms|copyright', x.rsplit('/', 1)[-1].replace('_', ' '))]
            db.execute('INSERT INTO packs(id, path, title, licenses, readmes, files, sounds, sets, publisher) VALUES(?,?,?,?,?,?,?,?,?)', (
                ids[path], path, p['title'], json.dumps(licenses), json.dumps([x for x in own if x not in licenses]),
                n_files[path], n_sounds[path], n_sets[path], p['publisher']))
        places = []
        for key, members in sets.items():
            first = members[0].files[0]
            pack = packs[key[0]]
            set_id = first['id']
            name = first['family']
            prefix = next((p for p in prefixes if re.match(re.escape(p) + r'\s*-\s+\S', name)), '')
            if prefix:
                name = re.sub(r'^\s*-\s+', '', name[len(prefix):])
            lengths = [s.files[0]['duration'] for s in members if s.files[0]['duration'] is not None]
            kind = Counter(s.kind for s in members).most_common(1)[0][0]
            db.execute('INSERT INTO sets VALUES(?,?,?,?,?,?,?)',
                       (set_id, ids[key[0]], name, kind, len(members), min(lengths, default=None), max(lengths, default=None)))
            folders = [words.split_words(x) for x in first['folders'] if x != pack['title'] and x != pack['folder']]
            db.execute('INSERT INTO words(rowid, name, folder, keywords, description, pack) VALUES(?,?,?,?,?,?)',
                       (set_id, words.split_words(name), ' '.join(folders), *texts[key], ' '.join(x for x in (pack['words'], words.split_words(pack['publisher'] or ''), prefix) if x)))
            for s in members:
                for f in s.files:
                    row = listed.get(f['id'])
                    places.append((f['id'], ids[f['pack']], s.files[0]['id'], set_id, s.kind, s.why,
                                   json.dumps(row, ensure_ascii=False) if row else None))
        db.executemany('INSERT INTO places VALUES(?,?,?,?,?,?,?)', places)
        db.executemany('INSERT INTO dropped VALUES(?,?,?)', [(ids[p], n, t) for p, n, t in dropped])
        db.execute("INSERT INTO words(words) VALUES('optimize')")
        store.put(db, 'arranged', _stamp())
