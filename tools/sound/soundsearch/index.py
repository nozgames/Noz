"""`sounds index`: walk the library, read what is new or changed, drop what is gone, then arrange (arrange.py)."""
import json
import os
import re
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from . import arrange, catalogue, read, store
from .config import long_path

PAPER = re.compile(r'(?i)licen[cs]e|licensing|\beula\b|terms|read ?me|copyright|credits')
PAPER_EXTENSIONS = ('.txt', '.pdf', '.rtf', '.md', '.html', '.htm', '.doc', '.docx')
BATCH = 1000


def run(db, root, say=print, threads=16, reread=False):
    started = time.time()
    root = _check_root(db, root)
    _read_layout(db, root)
    sounds, lists, papers, unread = walk(root)
    if not sounds:
        raise SystemExit(f'no sounds under {root}: nothing changed in the index')
    say(f'{len(sounds)} sound files found in {time.time() - started:.0f} s')

    known = {r['path']: r for r in db.execute('SELECT id, path, size, mtime FROM files')}
    todo = [(p, s, m) for p, (s, m) in sounds.items()
            if reread or p not in known or (known[p]['size'], known[p]['mtime']) != (s, m)]
    # A folder that could not be listed keeps its sounds: it may be back next time.
    gone = [r['id'] for p, r in known.items() if p not in sounds and not any(p.startswith(d) for d in unread)]
    for d in unread:
        say(f'could not list {d}')
    if todo or gone:
        db.execute("DELETE FROM meta WHERE key='arranged'")
    _forget(db, gone)
    for i in range(0, len(gone), BATCH):
        part = gone[i:i + BATCH]
        db.execute(f'DELETE FROM files WHERE id IN ({",".join("?" * len(part))})', part)
    db.commit()

    failed = 0
    with ThreadPoolExecutor(threads) as pool:
        for i in range(0, len(todo), BATCH):          # committed batch by batch: an interrupted run goes on from here
            part = todo[i:i + BATCH]
            _forget(db, [known[p]['id'] for p, _, _ in part if p in known])
            for (path, size, mtime), (facts, error) in zip(part, pool.map(lambda t: _read(root, t[0]), part)):
                failed += error is not None
                db.execute(
                    'INSERT INTO files(path, size, mtime, duration, rate, channels, bits, codec, data_at, data_size, tags, error, lossy_source)'
                    ' VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?) ON CONFLICT(path) DO UPDATE SET size=excluded.size, mtime=excluded.mtime,'
                    ' duration=excluded.duration, rate=excluded.rate, channels=excluded.channels, bits=excluded.bits, codec=excluded.codec,'
                    ' data_at=excluded.data_at, data_size=excluded.data_size, tags=excluded.tags, error=excluded.error, audio_hash=NULL,'
                    ' lossy_source=excluded.lossy_source',
                    (path, size, mtime, *(facts.get(k) for k in ('duration', 'rate', 'channels', 'bits', 'codec', 'data_at', 'data_size')),
                     json.dumps(facts['tags'], ensure_ascii=False) if facts.get('tags') else None, error, facts.get('lossy_source')))
            db.commit()
            if len(todo) > 5 * BATCH and (i // BATCH) % 20 == 19:
                say(f'  read {i + len(part)} of {len(todo)}')
    say(f'{len(todo)} read ({failed} unreadable), {len(gone)} gone, {time.time() - started:.0f} s')

    _hash_twins(db, root, threads, say)
    _read_lists(db, root, lists)
    db.execute('DELETE FROM papers')
    db.executemany('INSERT INTO papers VALUES(?)', [(p,) for p in papers])
    db.commit()
    if arrange.needed(db):
        t = time.time()
        arrange.run(db)
        say(f'arranged in {time.time() - t:.0f} s')
    say(f'done in {time.time() - started:.0f} s')


def _check_root(db, root):
    before = store.get(db, 'root')
    root = str(Path(root or before or '').absolute()) if (root or before) else None
    if root is None:
        raise SystemExit('give --root (or SOUNDS_ROOT) the first time: the folder of your sounds')
    if not os.path.isdir(long_path(root)):
        raise SystemExit(f'no such folder: {root}' + (' (the library was moved? `sounds relocate <old root> <new root>`)' if before else ''))
    if before and os.path.normcase(before) != os.path.normcase(root):
        raise SystemExit(f'this index is of {before}: give another --db for {root}')
    store.put(db, 'root', root)
    return root


def _read_layout(db, root):
    """A library made by `sounds flac` says how deep its packs are (layout.json at its root): arrange.py reads it from the index."""
    path = os.path.join(long_path(root), LAYOUT_FILE)
    layout = None
    if os.path.isfile(path):
        with open(path, encoding='utf-8') as f:
            layout = json.dumps(json.load(f).get('pack_depth', {}), sort_keys=True)
    if layout != store.get(db, 'layout'):
        if layout is None:
            db.execute("DELETE FROM meta WHERE key='layout'")
        else:
            store.put(db, 'layout', layout)
        db.execute("DELETE FROM meta WHERE key='arranged'")
        db.commit()


LAYOUT_FILE = 'layout.json'
ADDING = '.adding'                 # at the library's root: packs `sounds add` has not finished


def walk(root):
    """{relative path: (size, mtime)} of the sounds, the csv/xlsx lists, the license and readme files, the folders that failed."""
    base = long_path(root)
    cut = len(base.rstrip('\\/')) + 1
    sounds, lists, papers, unread, stack = {}, {}, [], [], [base]
    while stack:
        folder = stack.pop()
        try:
            entries = list(os.scandir(folder))
        except OSError:
            if folder == base:
                raise
            unread.append(folder[cut:] + os.sep)
            continue
        for e in entries:
            if e.is_dir(follow_symlinks=False):
                if e.name not in ('__MACOSX', ADDING):
                    stack.append(e.path)
                continue
            if e.name.startswith('._'):
                continue
            extension = os.path.splitext(e.name)[1].lower()
            path = e.path[cut:]
            if extension in read.EXTENSIONS:
                s = e.stat(follow_symlinks=False)
                sounds[path] = (s.st_size, s.st_mtime_ns)
            elif extension in ('.csv', '.xlsx'):
                lists[path] = e.stat(follow_symlinks=False).st_mtime_ns
            elif extension in PAPER_EXTENSIONS and PAPER.search(e.name.replace('_', ' ')):
                papers.append(path)
    return sounds, lists, sorted(papers), unread


def _read(root, path):
    try:
        return read.read(long_path(os.path.join(root, path))), None
    except Exception as e:
        return {}, f'{type(e).__name__}: {e}'


def _forget(db, ids):
    """What was made from a file's old contents."""
    for table in ('measures', 'traits', 'embeddings'):
        db.executemany(f'DELETE FROM {table} WHERE file_id=?', [(i,) for i in ids])


def _hash_twins(db, root, threads, say):
    """The same take in two packs has the same sound data. Only files with equal length and format are worth reading."""
    todo = db.execute("""
        SELECT f.id, f.path, f.data_at, f.data_size FROM files f JOIN (
            SELECT data_size, rate, channels, bits FROM files WHERE data_size > 0 GROUP BY 1, 2, 3, 4 HAVING count(*) > 1) t
        USING(data_size, rate, channels, bits) WHERE f.audio_hash IS NULL ORDER BY f.path""").fetchall()
    if not todo:
        return
    started = time.time()

    def one(r):
        try:
            return read.audio_hash(long_path(os.path.join(root, r['path'])), r['data_at'], r['data_size']), r['id']
        except OSError:
            return None, r['id']
    with ThreadPoolExecutor(threads) as pool:
        for i in range(0, len(todo), BATCH):
            db.execute("DELETE FROM meta WHERE key='arranged'")
            db.executemany('UPDATE files SET audio_hash=? WHERE id=?', pool.map(one, todo[i:i + BATCH]))
            db.commit()
            if (i // BATCH) % 20 == 19:
                say(f'  compared {i + BATCH} of {len(todo)} possible twins')
    say(f'{len(todo)} possible twins compared in {time.time() - started:.0f} s')


def _read_lists(db, root, lists):
    stamp = json.dumps(sorted(lists.items()))
    if store.get(db, 'lists') == stamp:
        return
    db.execute('DELETE FROM catalogue')
    for path in sorted(lists):
        if path.lower().endswith('.xlsx') and os.path.splitext(path)[0] + '.csv' in lists:
            continue
        try:
            rows = list(catalogue.rows(long_path(os.path.join(root, path)), path))
        except Exception as e:
            print(f'could not read {path}: {type(e).__name__}: {e}')
            continue
        db.executemany('INSERT INTO catalogue VALUES(?,?,?)',
                       [(path, name.lower(), json.dumps(fields, ensure_ascii=False)) for name, fields in rows])
    store.put(db, 'lists', stamp)
    db.execute("DELETE FROM meta WHERE key='arranged'")
