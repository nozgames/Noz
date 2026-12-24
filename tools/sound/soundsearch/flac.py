"""`sounds flac`: a new library of FLAC files made from the old one, one file a sound in each pack, arranged by the data
folder's rules/layout.txt.

    plan     reads the index of the old library and writes the plan: every old file, kept as which new file, dropped for which, or copied
    run      carries the plan out, in several processes; stopped and run again it goes on, verified files are not done twice
    repoint  moves the index over to the new library (backed up first): kept files keep their id, vectors and measures

The old library is only read. What a file becomes:
    integer PCM WAV        FLAC at the same rate, bits and channels, checked sample for sample against the source
    float WAV              24-bit FLAC, scaled down to fit when its peak is over full scale; checked to within half a 24-bit step
    mp3, ogg, ADPCM WAV    (only when the pack has no lossless form of the sound) decoded to 16-bit FLAC, marked LOSSY_SOURCE
    anything else          copied as it is, and listed; so is a file that fails to read or to check
Embedded text goes into the FLAC's Vorbis comments; the WAV chunks of an integer WAV (bext, iXML, LIST, cue, smpl, ...) also go in whole,
as APPLICATION 'riff' blocks the way `flac --keep-foreign-metadata` stores them."""
import json
import os
import re
import shutil
import sqlite3
import struct
import time
from collections import Counter, defaultdict
from concurrent.futures import FIRST_COMPLETED, ProcessPoolExecutor, wait

from . import arrange, layout, read, store, words
from .config import long_path

JUNK_NAMES = {'.ds_store', 'thumbs.db', 'desktop.ini'}
SKIPPED = {'.meta': "Unity's import settings for the old file: Unity makes new ones",        # left out of a pack (not of a project)
           '.reapeaks': "REAPER's peak cache of the old file", '.pkf': "Audition's peak cache of the old file",
           '.asd': "Ableton's analysis of the old file", 'sononym.db': "Sononym's cache of the old files"}
LOSSY = ('mp3', 'vorbis', 'opus', 'adpcm')
BLOCK = 1 << 18                                 # frames encoded and checked at a time
IN_MEMORY = 256 << 20                           # a FLAC up to this size is put together in memory, a larger one on disk
FLAC_RATES = 655350
EXPECTED = {'flac': 0.6, 'float': 0.45, 'lossy': 3.0, 'copy': 1.0}      # output / input bytes, for the estimate before the run


# The plan

def plan(db, target_root, rules=None, source_root=None, chosen=None, one_pack=False):
    """{'items': [...], 'summary': {...}, 'missing': {old pack: suggested line}}. Each item: src, dst (relative to the roots), action
    (flac | float | lossy | copy | dropped | skipped), size, file_id, pack, and for a dropped form kept (the src it was dropped for).
    one_pack: the source is one pack, not a library (add.py): its old name is '', and rules has its line."""
    source_root = source_root or store.get(db, 'root')
    rules = layout.load() if rules is None else rules
    files = [dict(r) for r in db.execute(
        'SELECT id, path, size, duration, rate, channels, bits, codec, tags, audio_hash, error, lossy_source FROM files')]
    readable = [f for f in files if not f['error']]
    shelves = {p.split('/')[0] for p in rules if '/' in p}
    tops = {re.split(r'[\\/]', f['path'])[0] for f in files} if one_pack else ()
    packs = arrange._packs(readable, {top: 0 for top in tops} if one_pack else {shelf: 2 for shelf in shelves})
    kinds = {r[0]: r[1] for r in db.execute('SELECT file_id, kind FROM places')}
    sounds = arrange._sounds(readable, packs)
    shelves |= {p.split('/')[0] for p in packs if '/' in p}
    for f in files:
        if f['error']:
            parts = re.split(r'[\\/]', f['path'])
            f['pack'] = '' if one_pack else _pack_of(parts, shelves)
            depth = f['pack'].count('/') + 1 if f['pack'] else 0
            f['folders'], f['stem'] = parts[depth:-1], os.path.splitext(parts[-1])[0]
            f['folders_key'] = ()

    # One file a sound in each pack: the best form by arrange.py's order. Forms are files of one name (format words aside) in one folder
    # (format folders aside); the same audio under another name or in another folder is kept. A DAW project keeps every file.
    def verbatim(pack):
        return rules.get(pack, '').split('/')[0] == layout.VERBATIM
    kept, dropped = [], []
    for s in sounds:
        by_pack = defaultdict(list)
        for f in s.files:
            by_pack[f['pack']].append(f)
        for pack, group in by_pack.items():
            if verbatim(pack):
                kept.extend(group)
                continue
            eight = packs[pack]['eight']
            forms = defaultdict(list)
            for f in group:
                forms[(f['folders_key'], words.format_free(f['stem'], eight))].append(f)
            for same in forms.values():
                kept.append(same[0])
                dropped.extend((f, same[0]) for f in same[1:])
    kept, more = _near_folders(kept, packs, verbatim)
    dropped.extend(more)
    kept.extend(f for f in files if f['error'])

    others = _other_files(source_root, {f['path'] for f in files}, None if one_pack else shelves)
    missing = {}
    for pack in sorted({f['pack'] for f in kept} | {o['pack'] for o in others}):
        if pack not in rules and (not chosen or pack_chosen(pack, chosen)):
            members = [{**f, 'kind': kinds.get(f['id'])} for f in readable if f['pack'] == pack]
            missing[pack] = layout.suggest(pack, members) if members else f'Projects/{layout.segment(pack.rsplit("/", 1)[-1] or "Loose files")}'
    if missing:
        return {'items': [], 'summary': {}, 'missing': missing}

    if chosen:
        kept = [f for f in kept if pack_chosen(f['pack'], chosen)]
        dropped = [(f, best) for f, best in dropped if pack_chosen(f['pack'], chosen)]
        others = [o for o in others if pack_chosen(o['pack'], chosen)]
    by_pack = defaultdict(list)
    for f in kept:
        by_pack[f['pack']].append(f)
    shape = {}                              # pack: (folders that only wrap it, has 8-bit sounds, copied as it is)
    for pack in set(by_pack) | {o['pack'] for o in others}:
        whole = verbatim(pack)
        members = by_pack.get(pack, [])
        shape[pack] = ([] if whole else layout.wrapper([f['folders'] for f in members]),
                       packs[pack]['eight'] if pack in packs else False, whole)

    items = []
    for f in kept:
        wrapped, eight, whole = shape[f['pack']]
        action = 'copy' if whole else _action(f)
        name = os.path.basename(f['path'])
        if action in ('flac', 'float', 'lossy'):
            name = os.path.splitext(name)[0] + '.flac'
        items.append({'src': f['path'], 'action': action, 'size': f['size'], 'file_id': f['id'], 'pack': f['pack'],
                      'new_pack': rules[f['pack']], 'folders': f['folders'] if whole else layout.target_folders(f['folders'], wrapped, eight),
                      'name': name, 'codec': f['codec'], 'bits': f['bits'], 'kind': kinds.get(f['id']), 'why': f['error'] or ''})
    for o in others:
        wrapped, eight, whole = shape[o['pack']]
        o['new_pack'] = rules[o['pack']]
        o['folders'] = o['folders'] if whole else layout.target_folders(o['folders'], wrapped, eight)
        why = SKIPPED.get(os.path.splitext(o['name'])[1].lower()) or SKIPPED.get(re.sub(r'-(?:wal|shm)$', '', o['name'].lower()))
        if not whole and why:
            o['action'], o['why'] = 'skipped', why
        items.append(o)
    for f, best in dropped:
        items.append({'src': f['path'], 'action': 'dropped', 'size': f['size'], 'file_id': f['id'], 'pack': f['pack'], 'kept': best['path'],
                      'codec': f['codec'], 'bits': f['bits'], 'kind': kinds.get(f['id'])})

    _place(items, target_root, source_root)
    return {'items': items, 'summary': summarize(items), 'missing': {}}


def pack_chosen(pack, chosen):
    """--packs: an old pack whose path has one of these in it; '(loose files)' for the root's own files."""
    return any(pack == '' if c == '(loose files)' else c.lower() in pack.lower() for c in chosen)


def _near_folders(kept, packs, verbatim):
    """Forms of one sound in folders whose names differ by a slip ('... Dinosaurus [HD WAV]' and '... Dinosaurs [SD WAV]'): arrange.py
    keeps them apart, as they are no exact match. The same name, folders that read the same but for a letter or two, and the same
    length: one sound; the best form is kept."""
    import difflib
    by_pack = defaultdict(list)
    for f in kept:
        by_pack[f['pack']].append(f)
    out, dropped = [], []
    for pack, members in by_pack.items():
        keys = sorted({f['folders_key'] for f in members})
        canon = {}
        for k in keys:
            for c in dict.fromkeys(canon.values()):
                if len(c) == len(k) and c != k and all(a == b or (len(a) > 12 and difflib.SequenceMatcher(None, a, b).ratio() >= 0.95)
                                                         for a, b in zip(c, k)):
                    canon[k] = c
                    break
            else:
                canon[k] = k
        if verbatim(pack) or len(set(canon.values())) == len(keys):
            out.extend(members)
            continue
        eight = packs[pack]['eight']
        groups = defaultdict(list)
        for f in members:
            groups[(canon[f['folders_key']], words.format_free(f['stem'], eight))].append(f)
        for group in groups.values():
            group.sort(key=lambda f: (arrange.is_lossy(f), -(f['bits'] or 0), -(f['rate'] or 0), -(f['channels'] or 0), f['path'].lower()))
            best = group[0]
            out.append(best)
            for f in group[1:]:
                a, b = best['duration'] or 0, f['duration'] or 0
                if len({x['folders_key'] for x in (best, f)}) == 2 and a and b and abs(a - b) <= max(0.15, 0.02 * max(a, b)):
                    dropped.append((f, best))
                else:
                    out.append(f)
    return out, dropped


def _pack_of(parts, shelves):
    """The old pack of a path, as arrange.py would have it: a shelf's folder (FX/<pack>), a top folder, or '' for the root."""
    if len(parts) == 1:
        return ''
    if parts[0] in shelves and len(parts) > 2:
        return f'{parts[0]}/{parts[1]}'
    return parts[0]


def _action(f):
    codec, bits = f['codec'], f['bits']
    if f['error']:
        return 'copy'
    if (f['channels'] or 0) > 8 or (f['rate'] or 0) > FLAC_RATES or not f['rate']:
        return 'copy'
    if codec == 'pcm' and bits in (8, 16, 24):
        return 'flac'
    if codec == 'float' and bits in (32, 64):
        return 'float'
    if codec in LOSSY:
        return 'lossy'
    return 'copy'


def _other_files(root, known, shelves):
    """Every file of the old library that is no sound in the index: license, readme, pictures, DAW files. Junk left out.
    shelves None: the root is one pack."""
    base = long_path(root)
    cut = len(base.rstrip('\\/')) + 1
    out, stack = [], [base]
    while stack:
        folder = stack.pop()
        for e in os.scandir(folder):
            if e.is_dir(follow_symlinks=False):
                if e.name != '__MACOSX':
                    stack.append(e.path)
                continue
            path = e.path[cut:]
            if path in known or e.name.startswith('._') or e.name.lower() in JUNK_NAMES or path.lower() == layout_file_name():
                continue
            parts = path.split(os.sep)
            pack = '' if shelves is None else _pack_of(parts, shelves)
            depth = pack.count('/') + 1 if pack else 0
            out.append({'src': path, 'action': 'copy', 'size': e.stat().st_size, 'file_id': None, 'pack': pack,
                        'folders': parts[depth:-1], 'name': e.name, 'other': True, 'why': ''})
    return out


def layout_file_name():
    return 'layout.json'


def _place(items, target_root, source_root=None):
    """Gives every item that is written its new path (dst): new pack/folders/name, short enough, and unique (a clash gets ' (2)')."""
    taken = {}
    placed = [i for i in items if i['action'] not in ('dropped', 'skipped')]
    placed.sort(key=lambda i: (i.get('other', False), i['src'].lower()))
    for i in placed:
        folders, name = layout.fit(target_root, i['new_pack'], [layout.segment(x) for x in i['folders']], layout.file_name(i['name']))
        stem, ext = os.path.splitext(name)
        n = 1
        while True:
            dst = '\\'.join([*i['new_pack'].split('/'), *folders, name])
            if dst.lower() not in taken:
                break
            twin = taken[dst.lower()]
            if i.get('other') and twin.get('other') and source_root and _same_bytes(*(long_path(os.path.join(source_root, x['src']))
                                                                                       for x in (twin, i))):
                break
            n += 1
            name = f'{stem} ({n}){ext}'
        if dst.lower() in taken:
            i['action'], i['why'], i['kept'] = 'skipped', f"the same file as {taken[dst.lower()]['src']}", taken[dst.lower()]['src']
            continue
        taken[dst.lower()] = i
        i['dst'] = dst
        i['renamed'] = n > 1
    new_of = {i['src']: i['dst'] for i in placed if 'dst' in i}
    for i in items:
        if i['action'] == 'dropped':
            i['kept_dst'] = new_of.get(i['kept'])


def summarize(items):
    count, size = Counter(), Counter()
    music = Counter()
    for i in items:
        key = i['action'] if not i.get('other') else f"{i['action']} (other files)"
        count[key] += 1
        size[key] += i['size'] or 0
        if i['action'] in ('lossy', 'float'):
            music[f"{i['action']} {i.get('kind') or '?'}"] += 1
            size[f"{i['action']} {i.get('kind') or '?'}"] += i['size'] or 0
    expected = sum((i['size'] or 0) * EXPECTED.get(i['action'], 0) for i in items if i['action'] not in ('dropped', 'skipped'))
    return {'files': {k: count[k] for k in sorted(count)}, 'gb': {k: round(size[k] / 1e9, 2) for k in sorted(count)},
            'lossy and float by kind': {k: [n, round(size[k] / 1e9, 2)] for k, n in sorted(music.items())}, 'gb in': round(sum(i['size'] or 0 for i in items) / 1e9, 1),
            'gb out, about': round(expected / 1e9, 1), 'renamed for a clash': sum(1 for i in items if i.get('renamed')),
            'longest path': max((len(i.get('dst', '')) for i in items), default=0)}


def write_plan(result, path):
    with open(path, 'w', encoding='utf-8') as f:
        json.dump({'summary': result['summary'], 'items': result['items']}, f, ensure_ascii=False)


def read_plan(path):
    with open(path, encoding='utf-8') as f:
        return json.load(f)


# One file

def convert(src, dst, action):
    """Writes dst from src and checks it. Returns {'status': ok|copied|failed, 'bytes', 'note', 'scaled_db', 'lossy_source', 'peak'}.
    A file that cannot be converted or checked is copied as it is (status copied, note says why)."""
    part = dst + '.part'
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    try:
        if action == 'copy':
            return _copy(src, dst, part, '')
        facts = read.read(src)
        if action == 'flac':
            out = _pcm_to_flac(src, part, facts)
        elif action == 'float':
            out = _float_to_flac(src, part, facts)
        elif action == 'lossy':
            out = _lossy_to_flac(src, part, facts)
        else:
            raise ValueError(f'unknown action {action}')
        os.replace(part, dst)
        out['bytes'] = os.path.getsize(dst)
        out['status'] = 'ok'
        return out
    except Exception as e:
        _remove(part)
        why = f'{type(e).__name__}: {e}'
        fallback = os.path.splitext(dst)[0] + os.path.splitext(src)[1]
        result = _copy(src, fallback, fallback + '.part', why)
        result['dst'] = fallback
        return result


def _remove(path):
    try:
        os.remove(path)
    except OSError:
        pass


def _copy(src, dst, part, why):
    shutil.copyfile(src, part)
    if not _same_bytes(src, part):
        _remove(part)
        raise OSError(f'the copy of {src} differs from it')
    shutil.copystat(src, part)
    os.replace(part, dst)
    return {'status': 'copied' if why else 'ok', 'bytes': os.path.getsize(dst), 'note': why}


def _same_bytes(a, b):
    if os.path.getsize(a) != os.path.getsize(b):
        return False
    with open(a, 'rb') as x, open(b, 'rb') as y:
        while True:
            p, q = x.read(1 << 22), y.read(1 << 22)
            if p != q:
                return False
            if not p:
                return True


def _pcm_blocks(path, facts):
    """The samples of an integer PCM WAV as int32, high bits aligned (what libsndfile writes and reads), BLOCK frames at a time."""
    import numpy as np
    channels, bits = facts['channels'], facts['bits']
    width = bits // 8
    frame = width * channels
    frames = facts['data_size'] // frame
    with open(path, 'rb') as f:
        f.seek(facts['data_at'])
        done = 0
        while done < frames:
            n = min(BLOCK, frames - done)
            raw = f.read(n * frame)
            n = len(raw) // frame
            if n == 0:
                break
            raw = raw[:n * frame]
            if bits == 8:
                x = (np.frombuffer(raw, np.uint8).astype(np.int32) - 128) << 24
            elif bits == 16:
                x = np.frombuffer(raw, '<i2').astype(np.int32) << 16
            else:
                b = np.frombuffer(raw, np.uint8).reshape(-1, 3)
                x = np.zeros((len(b), 4), np.uint8)
                x[:, 1:] = b
                x = x.reshape(-1).view('<i4').copy()
            yield x.reshape(-1, channels)
            done += n


def _float_blocks(path, facts):
    import numpy as np
    channels, bits = facts['channels'], facts['bits']
    frame = bits // 8 * channels
    frames = facts['data_size'] // frame
    with open(path, 'rb') as f:
        f.seek(facts['data_at'])
        done = 0
        while done < frames:
            n = min(BLOCK, frames - done)
            raw = f.read(n * frame)
            n = len(raw) // frame
            if n == 0:
                break
            x = np.frombuffer(raw[:n * frame], '<f4' if bits == 32 else '<f8').astype(np.float64)
            yield x.reshape(-1, channels)
            done += n


def _decoded_blocks(path):
    """A lossy file decoded by libsndfile, as float64, BLOCK frames at a time; with its rate and channels first."""
    import soundfile
    f = soundfile.SoundFile(long_path(path))
    try:
        yield f.samplerate, f.channels
        while True:
            x = f.read(BLOCK, dtype='float64', always_2d=True)
            if not len(x):
                break
            yield x
    finally:
        f.close()


def _encode(part, rate, channels, subtype, blocks, comments, applications, size_hint):
    """FLAC of these int32 blocks, with our own metadata: STREAMINFO from the encoder, then the Vorbis comments and APPLICATION blocks."""
    import io
    import soundfile
    small = size_hint < IN_MEMORY
    sink = io.BytesIO() if small else open(part + '.raw', 'w+b')
    try:
        with soundfile.SoundFile(sink, 'w', rate, channels, subtype, format='FLAC') as w:
            for x in blocks:
                w.write(x)
        sink.seek(0)
        head = sink.read(4)
        if head != b'fLaC':
            raise ValueError('the encoder wrote no FLAC')
        info = None
        while True:
            h = sink.read(4)
            last, kind, n = h[0] & 0x80, h[0] & 0x7F, int.from_bytes(h[1:4], 'big')
            body = sink.read(n)
            if kind == 0:
                info = body
            if last:
                break
        blocks_out = [(0, info), (4, _vorbis_block(comments))] + [(2, b'riff' + a) for a in applications]
        with open(part, 'wb') as out:
            out.write(b'fLaC')
            for k, (kind, body) in enumerate(blocks_out):
                out.write(bytes([kind | (0x80 if k == len(blocks_out) - 1 else 0)]) + len(body).to_bytes(3, 'big') + body)
            shutil.copyfileobj(sink, out, 1 << 22)
    finally:
        if not small:
            sink.close()
            _remove(part + '.raw')


def _vorbis_block(comments):
    vendor = b'soundsearch'
    entries = [f'{k}={v}'.encode('utf-8') for k, v in comments]
    return struct.pack('<I', len(vendor)) + vendor + struct.pack('<I', len(entries)) + b''.join(struct.pack('<I', len(e)) + e for e in entries)


TAG_NAMES = {'title': 'TITLE', 'description': 'DESCRIPTION', 'comment': 'COMMENT', 'keywords': 'KEYWORDS', 'subject': 'SUBJECT',
             'subtitle': 'SUBTITLE', 'category': 'CATEGORY', 'genre': 'GENRE', 'artist': 'ARTIST', 'copyright': 'COPYRIGHT', 'album': 'ALBUM'}


def _comments(facts, extra=()):
    out = []
    for field, texts in facts.get('tags', {}).items():
        for t in texts:
            out.append((TAG_NAMES.get(field, field.upper()), t))
    return out + list(extra)


def wav_chunks(path, limit=(1 << 24) - 13):
    """The WAV's chunks as flac stores foreign metadata: the RIFF header, each chunk before the sound whole, the data chunk's header,
    each chunk after it whole. (blocks, chunks left out for their size)."""
    blocks, left = [], []
    with open(path, 'rb') as f:
        size = os.fstat(f.fileno()).st_size
        head = f.read(12)
        if head[:4] != b'RIFF':
            return [], ['not RIFF']
        blocks.append(head)
        while f.tell() + 8 <= size:
            chunk_head = f.read(8)
            name, n = chunk_head[:4], struct.unpack('<I', chunk_head[4:])[0]
            at = f.tell()
            if name == b'data':
                blocks.append(chunk_head)
            elif 8 + n + (n & 1) <= limit:
                blocks.append(chunk_head + f.read(n + (n & 1)))
            else:
                left.append(f'{name.decode("latin1").strip()} ({n} bytes)')
            f.seek(at + n + (n & 1))
    return blocks, left


def _pcm_to_flac(src, part, facts):
    import numpy as np
    subtype = {8: 'PCM_S8', 16: 'PCM_16', 24: 'PCM_24'}[facts['bits']]
    chunks, left = wav_chunks(long_path(src))
    _encode(part, facts['rate'], facts['channels'], subtype, _pcm_blocks(src, facts), _comments(facts), chunks, facts['data_size'])
    _check(part, _pcm_blocks(src, facts), lambda a, b: np.array_equal(a, b))
    note = f'chunks not carried: {", ".join(left)}' if left else ''
    tail = facts['data_size'] % (facts['channels'] * facts['bits'] // 8)
    if tail:
        note = (note + '; ' if note else '') + f'{tail} bytes of a cut last frame left out'
    return {'note': note}


def _peak(blocks):
    import numpy as np
    peak = 0.0
    for x in blocks:
        x = np.nan_to_num(x, nan=0.0, posinf=0.0, neginf=0.0)
        if len(x):
            peak = max(peak, float(np.abs(x).max()))
    return peak


def _quantize(blocks, scale, bits):
    """float blocks -> int32 high-aligned samples of this many bits, rounded to the nearest step."""
    import numpy as np
    top = 2 ** (bits - 1)
    for x in blocks:
        x = np.nan_to_num(x, nan=0.0, posinf=0.0, neginf=0.0)
        q = np.clip(np.rint(x * (scale * top)), -top, top - 1).astype(np.int32)
        yield q << (32 - bits)


def _near(bits, scale):
    """A check of decoded int32 samples against the float source: within half a step of this many bits (and a hair for rounding)."""
    import numpy as np
    top = 2 ** (bits - 1)

    def same(decoded, source):
        source = np.nan_to_num(source, nan=0.0, posinf=0.0, neginf=0.0) * (scale * top)
        return bool(np.all(np.abs((decoded >> (32 - bits)).astype(np.float64) - source) <= 0.5 + 1e-6))
    return same


def _scale_for(peak, bits):
    full = (2 ** (bits - 1) - 1) / 2 ** (bits - 1)
    return 1.0 if peak <= full else full / peak


def _float_to_flac(src, part, facts):
    import math
    peak = _peak(_float_blocks(src, facts))
    scale = _scale_for(peak, 24)
    extra = [('SCALED', f'{20 * math.log10(scale):.2f} dB')] if scale < 1 else []
    _encode(part, facts['rate'], facts['channels'], 'PCM_24', _quantize(_float_blocks(src, facts), scale, 24),
            _comments(facts, [('SOURCE_FORMAT', f'{facts["bits"]}-bit float WAV'), *extra]), [], facts['data_size'] // 2)
    _check(part, _float_blocks(src, facts), _near(24, scale))
    left = [c for c in _chunk_names(src) if c not in ('fmt', 'data', 'fact', 'PEAK', 'JUNK', 'junk', 'PAD')]
    return {'scaled_db': round(20 * math.log10(scale), 2) if scale < 1 else None, 'peak': peak,
            'note': f'chunks not carried (float source): {", ".join(left)}' if left else ''}


def _chunk_names(src):
    blocks, left = wav_chunks(long_path(src))
    return [b[:4].decode('latin1').strip() for b in blocks[1:]] + [x.split(' ')[0] for x in left]


def _lossy_to_flac(src, part, facts):
    import math
    blocks = _decoded_blocks(src)
    rate, channels = next(blocks)
    peak = _peak(blocks)
    scale = _scale_for(peak, 16)
    codec = facts.get('codec') or 'lossy'
    extra = [('LOSSY_SOURCE', codec)] + ([('SCALED', f'{20 * math.log10(scale):.2f} dB')] if scale < 1 else [])
    comments = _comments(facts, extra)
    if codec in ('vorbis', 'opus'):
        comments = _ogg_comments(src, extra) or comments
    decoded = _decoded_blocks(src)
    next(decoded)
    _encode(part, rate, channels, 'PCM_16', _quantize(decoded, scale, 16), comments, [], os.path.getsize(src) * 12)
    again = _decoded_blocks(src)
    next(again)
    _check(part, again, _near(16, scale))
    note = ''
    if codec == 'mp3':
        frames = _id3_frames(src)
        left = sorted({k for k in frames if k not in read.ID3_FIELDS})
        if left:
            note = f'ID3 frames not carried: {", ".join(left)}'
    return {'lossy_source': codec, 'scaled_db': round(20 * math.log10(scale), 2) if scale < 1 else None, 'peak': peak, 'note': note}


def _ogg_comments(src, extra):
    """Every comment of an ogg as it is (not only the ones read.py searches), and ours."""
    with open(long_path(src), 'rb') as f:
        raw = f.read(1 << 16)
    for mark, skip in ((b'\x03vorbis', 7), (b'OpusTags', 8)):
        i = raw.find(mark)
        if i >= 0:
            try:
                pairs = read.comment_list(raw, i + skip, 1000)
                return [(k.upper(), v) for k, v in pairs if k] + list(extra)
            except Exception:
                return None
    return None


def _id3_frames(src):
    with open(long_path(src), 'rb') as f:
        raw = f.read(1 << 20)
    if raw[:3] != b'ID3':
        return []
    version, end = raw[3], min(len(raw), 10 + read._synchsafe(raw[6:10]))
    at, out = 10, []
    size, head = (3, 6) if version == 2 else (4, 10)
    while at + head <= end and raw[at]:
        key = raw[at:at + size].decode('latin1', 'replace')
        if version == 2:
            n = int.from_bytes(raw[at + 3:at + 6], 'big')
        else:
            n = read._synchsafe(raw[at + 4:at + 8]) if version == 4 else struct.unpack('>I', raw[at + 4:at + 8])[0]
        out.append(key)
        at += head + n
    return out


def _check(part, source_blocks, same):
    """Decodes the written FLAC and compares it with the source, block by block; raises on any difference or a different length."""
    import numpy as np
    import soundfile
    with soundfile.SoundFile(long_path(part)) as f:
        for x in source_blocks:
            y = f.read(len(x), dtype='int32', always_2d=True)
            if y.shape != x.shape or not same(y, x):
                raise ValueError('the FLAC does not decode to the source')
        if len(f.read(1, dtype='int32')):
            raise ValueError('the FLAC is longer than the source')
    return np


# The run

def run(plan_path, source_root, target_root, state_path, log_path, workers=None, say=print, limit=None, packs=None, behind=True):
    """Carries the plan out. state_path: a small SQLite file of what is done; done files are not done again while they are there.
    behind: this process too goes behind what the user does, for good (its workers always do)."""
    data = read_plan(plan_path)
    items = [i for i in data['items'] if i['action'] not in ('dropped', 'skipped')]
    if packs:
        items = [i for i in items if pack_chosen(i['pack'], packs)]
    state = _state(state_path)
    done = {r[0]: r for r in state.execute("SELECT src, dst, bytes FROM done WHERE status IN ('ok', 'copied')")}
    todo = []
    for i in items:
        d = done.get(i['src'])
        if d and os.path.splitext(d[1])[0].lower() == os.path.splitext(i['dst'])[0].lower():      # a failed conversion is a copy: its own extension
            there = long_path(os.path.join(target_root, d[1]))
            if os.path.exists(there) and os.path.getsize(there) == d[2]:
                continue
        todo.append(i)
    todo.sort(key=lambda i: -(i['size'] or 0))           # the big ones first: the end of the run is not one long file alone
    if limit:
        todo = todo[:limit]
    os.makedirs(long_path(target_root), exist_ok=True)
    with open(os.path.join(long_path(target_root), layout_file_name()), 'w', encoding='utf-8') as f:
        json.dump({'made_by': 'soundsearch flac', 'pack_depth': layout.PACK_DEPTH,
                   'rule': '<Kind>/<Publisher>/<Pack>/<the pack\'s own folders>/<name>.flac; Unsorted/<name>; Projects/<name> as they were'},
                  f, indent=1)
    total_bytes = sum(i['size'] or 0 for i in todo)
    log = open(log_path, 'a', encoding='utf-8')

    def note(text):
        line = f'{time.strftime("%Y-%m-%d %H:%M:%S")} {text}'
        log.write(line + '\n')
        log.flush()
        say(line)
    if behind:
        modest()
    note(f'start: {len(todo)} files to do ({total_bytes / 1e9:.1f} GB), {len(items) - len(todo)} already done; '
         f'{workers or default_workers()} processes, in the background')
    started = time.time()
    counts, bytes_in, bytes_out = Counter(), 0, 0
    last = time.time()
    with ProcessPoolExecutor(workers or default_workers(), initializer=modest) as pool:
        pending = {}
        queue = iter(todo)

        def submit():
            for i in queue:
                src = long_path(os.path.join(source_root, i['src']))
                dst = long_path(os.path.join(target_root, i['dst']))
                pending[pool.submit(convert, src, dst, i['action'])] = i
                if len(pending) >= 64:
                    return
        submit()
        while pending:
            finished, _ = wait(pending, return_when=FIRST_COMPLETED)
            for fut in finished:
                i = pending.pop(fut)
                try:
                    r = fut.result()
                except Exception as e:
                    r = {'status': 'failed', 'bytes': 0, 'note': f'{type(e).__name__}: {e}'}
                dst = i['dst']
                if r.get('dst'):
                    dst = os.path.relpath(r['dst'].removeprefix('\\\\?\\'), target_root)
                state.execute('INSERT OR REPLACE INTO done VALUES(?,?,?,?,?,?,?,?,?,?)', (
                    i['src'], dst, i['action'], r['status'], i['size'], r.get('bytes', 0), r.get('note', ''), r.get('scaled_db'),
                    r.get('lossy_source'), r.get('peak')))
                counts[r['status']] += 1
                bytes_in += i['size'] or 0
                bytes_out += r.get('bytes', 0)
                if r['status'] != 'ok':
                    note(f"{r['status']}: {i['src']}: {r.get('note', '')}")
            state.commit()
            submit()
            if time.time() - last > 30 or not pending:
                last = time.time()
                spent = last - started
                rate = bytes_in / spent if spent else 0
                left = (total_bytes - bytes_in) / rate if rate else 0
                note(f'{sum(counts.values())} of {len(todo)} files, {bytes_in / 1e9:.1f} of {total_bytes / 1e9:.1f} GB read, '
                     f'{bytes_out / 1e9:.1f} GB written; {dict(counts)}; {spent / 60:.0f} min, about {left / 60:.0f} min to go')
    note(f'done: {dict(counts)} in {(time.time() - started) / 60:.1f} min')
    log.close()
    state.close()
    return counts


def default_workers():
    """Four processes (fewer on a small machine): slow and light, the machine stays the user's while it runs."""
    return max(1, min(4, (os.cpu_count() or 2) // 2))


def modest(arrays=False):
    """This process behind anything the user does: Windows' background mode (idle CPU priority, low disk and memory priority), else
    the lowest nice value. arrays: for work on large arrays. Windows holds a process in background mode to 32 MB of memory at a time, which
    made `sounds traits` eight times slower at full use of its core; the same mode for this thread alone has no such limit."""
    if os.name == 'nt':
        import ctypes
        from ctypes import wintypes
        kernel = ctypes.WinDLL('kernel32', use_last_error=True)
        kernel.GetCurrentProcess.restype = kernel.GetCurrentThread.restype = wintypes.HANDLE
        kernel.SetPriorityClass.argtypes = (wintypes.HANDLE, wintypes.DWORD)
        kernel.SetThreadPriority.argtypes = (wintypes.HANDLE, ctypes.c_int)
        this = kernel.GetCurrentProcess()
        if arrays:
            kernel.SetThreadPriority(kernel.GetCurrentThread(), 0x00010000)        # THREAD_MODE_BACKGROUND_BEGIN
        else:
            kernel.SetPriorityClass(this, 0x00100000)              # PROCESS_MODE_BACKGROUND_BEGIN: low CPU, disk and memory priority
        kernel.SetPriorityClass(this, 0x00000040)                  # then IDLE_PRIORITY_CLASS (in this order both hold; Task Manager shows it)
    else:
        try:
            os.nice(19)
        except OSError:
            pass


def _state(path):
    db = sqlite3.connect(path)
    db.execute('PRAGMA journal_mode=WAL')
    db.execute('CREATE TABLE IF NOT EXISTS done(src TEXT PRIMARY KEY, dst TEXT, action TEXT, status TEXT, src_bytes INTEGER, bytes INTEGER,'
               ' note TEXT, scaled_db REAL, lossy_source TEXT, peak REAL)')
    return db


def write_listing(result, path, source_root, target_root):
    """The plan to read: its totals, then every file of the old library and what becomes of it."""
    items = sorted(result['items'], key=lambda i: (i['pack'].lower(), i['src'].lower()))
    with open(path, 'w', encoding='utf-8') as f:
        f.write(f'{source_root} -> {target_root}\n{json.dumps(result["summary"], indent=1)}\n\n')
        f.write('flac: integer PCM, the same rate, bits and channels; float: to 24-bit; lossy: an mp3/ogg/ADPCM with no lossless form in its '
                'pack, decoded to 16-bit; copy: as it is (no sound in the index, unreadable, or nothing FLAC can hold); dropped: another '
                'form of a sound kept in the same pack; skipped: not copied\n\n')
        pack = None
        for i in items:
            if i['pack'] != pack:
                pack = i['pack']
                f.write(f'\n== {pack or "(loose files)"} -> {i.get("new_pack") or ""}\n')
            if i['action'] == 'dropped':
                f.write(f"dropped  {i['src']}  (for {i['kept']})\n")
            elif i['action'] == 'skipped':
                f.write(f"skipped  {i['src']}  ({i['why']})\n")
            else:
                why = f"  ({i['why']})" if i.get('why') else ''
                f.write(f"{i['action']:7}  {i['src']} -> {i['dst']}{why}\n")


# Pointing the index at the new library

def repoint(db_file, plan_path, state_path, target_root, say=print):
    """After a whole run: backs the index up beside it, then moves every kept file's row to its new file (same id: its vectors and
    measures stay), records where every old file went (moves), drops the rows of the forms left out, and indexes the new library."""
    from . import index
    modest()
    data = read_plan(plan_path)
    state = _state(state_path)
    done = {r[0]: r for r in state.execute('SELECT src, dst, status, note, lossy_source, scaled_db FROM done')}
    written = [i for i in data['items'] if i['action'] not in ('dropped', 'skipped')]
    missing = [i['src'] for i in written if i['src'] not in done or done[i['src']][2] not in ('ok', 'copied')]
    if missing:
        raise SystemExit(f'{len(missing)} files of the plan are not done yet (first: {missing[0]}): finish `sounds flac --run` first')
    db_file = os.fspath(db_file)
    backup = os.path.join(os.path.dirname(db_file), 'sounds-before-flac.db')
    db = store.connect(__import__('pathlib').Path(db_file))
    old_root = store.get(db, 'root')
    if os.path.normcase(os.path.abspath(old_root)) == os.path.normcase(os.path.abspath(target_root)):
        raise SystemExit(f'the index is already of {target_root}')
    if os.path.exists(backup):
        raise SystemExit(f'{backup} is there already: a repoint was started before. Put it back over {db_file} to start again, or move it away')
    out = sqlite3.connect(backup)
    db.backup(out)
    out.close()
    say(f'index backed up to {backup}')

    ids = {r['path']: r['id'] for r in db.execute('SELECT id, path FROM files')}
    moved, rows = [], []
    for i in written:
        dst, status, note, lossy, scaled = done[i['src']][1:]
        extra = '; '.join(x for x in (
            f"{_format(i)} -> FLAC" if i['action'] in ('flac', 'float', 'lossy') and status == 'ok' else '',
            f'scaled {scaled:.2f} dB to fit' if scaled else '', note or '') if x)
        moved.append((i['src'], old_root, i.get('file_id'), dst, 'converted' if i['action'] in ('flac', 'float', 'lossy') and status == 'ok'
                      else 'copied', None, None, extra or None))
        if i.get('file_id') is not None:
            new = long_path(os.path.join(target_root, dst))
            st = os.stat(new)
            try:
                facts, error = read.read(new), None
            except Exception as e:
                facts, error = {}, f'{type(e).__name__}: {e}'
            rows.append((dst, st.st_size, st.st_mtime_ns, *(facts.get(k) for k in ('duration', 'rate', 'channels', 'bits', 'codec', 'data_at',
                                                                                   'data_size')),
                         json.dumps(facts['tags'], ensure_ascii=False) if facts.get('tags') else None, error, facts.get('lossy_source'),
                         os.path.join(old_root, i['src']), i['file_id']))
    kept_new = {i['src']: done[i['src']][1] for i in written}
    dropped = [i for i in data['items'] if i['action'] == 'dropped']
    for i in dropped:
        moved.append((i['src'], old_root, i['file_id'], None, 'dropped', ids.get(i['kept']), kept_new.get(i['kept']),
                      f"{_format(i)}, another form of the kept file"))
    for i in data['items']:
        if i['action'] == 'skipped':
            moved.append((i['src'], old_root, None, None, 'skipped', None, None, i.get('why')))

    with db:
        db.execute("UPDATE files SET path = '|moving|' || path")       # no clash of a new path with an old one meanwhile ('|' is in no path)
        db.executemany('UPDATE files SET path=?, size=?, mtime=?, duration=?, rate=?, channels=?, bits=?, codec=?, data_at=?, data_size=?,'
                       ' tags=?, error=?, lossy_source=?, source_path=?, audio_hash=NULL WHERE id=?', rows)
        for i in dropped:
            kept = ids.get(i['kept'])
            for table in ('embeddings', 'measures', 'traits'):
                if kept is not None:
                    db.execute(f'UPDATE OR IGNORE {table} SET file_id=? WHERE file_id=?', (kept, i['file_id']))
                db.execute(f'DELETE FROM {table} WHERE file_id=?', (i['file_id'],))
            db.execute('DELETE FROM files WHERE id=?', (i['file_id'],))
        left = db.execute("SELECT count(*) FROM files WHERE path LIKE '|moving|%'").fetchone()[0]
        if left:
            raise SystemExit(f'{left} rows of the index are in no plan: nothing changed (the index was changed since the plan was made?)')
        db.execute('DELETE FROM moves')
        db.executemany('INSERT INTO moves VALUES(?,?,?,?,?,?,?,?)', moved)
        store.put(db, 'root', os.path.abspath(target_root))
        db.execute("DELETE FROM meta WHERE key IN ('arranged', 'lists')")
    say(f'{len(rows)} files moved, {len(dropped)} left-out forms dropped from the index; indexing {target_root}')
    index.run(db, target_root, say=say)
    copied = share_vectors(db)
    say(f'vectors and measures copied to {copied} sounds whose best file changed')


def _format(i):
    return f"{i['codec']} {i['bits']}-bit" if i.get('bits') and i['codec'] in ('pcm', 'float') else i['codec'] or '?'


def share_vectors(db):
    """A sound's vector and measures belong to its best file (sound_id); when another file of the same sound became the best one, the
    vector of the old best one is copied to it: the sound is the same, it is not heard again."""
    n = 0
    with db:
        for table in ('embeddings', 'measures', 'traits'):
            lacking = db.execute(f"""
                SELECT DISTINCT p.sound_id FROM places p WHERE p.file_id = p.sound_id
                AND NOT EXISTS (SELECT 1 FROM {table} t WHERE t.file_id = p.sound_id)""").fetchall()
            for (sound,) in lacking:
                other = db.execute(f"""SELECT t.file_id FROM places p JOIN {table} t ON t.file_id = p.file_id
                                       WHERE p.sound_id=? AND p.file_id<>? LIMIT 1""", (sound, sound)).fetchone()
                if other:
                    cols = [r[1] for r in db.execute(f'PRAGMA table_info({table})') if r[1] != 'file_id']
                    db.execute(f'INSERT INTO {table}(file_id, {", ".join(cols)}) SELECT ?, {", ".join(cols)} FROM {table} WHERE file_id=?',
                               (sound, other[0]))
                    n += table == 'embeddings'
    return n
