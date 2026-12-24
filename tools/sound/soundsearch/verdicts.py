"""`sounds verdict` and `sounds verdicts`: what the user said of a sound, in their own words, kept for the next time that sound or one like it
is considered. Two plain files in the data folder (or SOUNDS_VERDICTS), to keep in a git of your own: the index can be made again, these can't:

verdicts.jsonl         one verdict a line: date, words, for (the use), verdict (good, bad or none), note (an agent's, not the user's), sounds
verdicts-prints.jsonl  one line a sound judged: its fingerprint (prints.py), and for one from outside the library the audio model's vector

A sound is known again by its samples, its fingerprint (so also as an exported game file) or its path in the library; its set by its path."""
import base64
import datetime
import json
import os
from pathlib import Path

from . import config, given, prints

NEAR = 0.75                  # likeness (as `like` counts it) from which another sound's verdict is worth a line


def add_parser(sub, common, as_json):
    c = sub.add_parser('verdict', parents=[common], help='keep what the user said of a sound, in their own words',
                       description='Keeps the user\'s own words on one or more sounds, with the date, in the data folder\'s verdicts.jsonl. '
                                   'Only words the user really said: never yours, never a summary, nothing for a sound they passed over in silence. '
                                   '`check` and `info` show them for the same sound, also as an exported game file, and for its set.')
    given.add_argument(c)
    c.add_argument('words', help='what the user said, word for word, in quotes')
    c.add_argument('--for', dest='use', metavar='USE', help='what the sound was for: "dungeon door"')
    c.add_argument('--variations', action='store_true', help='they heard every take of each sound\'s set')
    c.add_argument('--note', help='how they heard it or what was done to it (yours, kept apart from their words)')
    way = c.add_mutually_exclusive_group()
    way.add_argument('--good', action='store_const', const='good', dest='verdict', help='they plainly liked or chose it')
    way.add_argument('--bad', action='store_const', const='bad', dest='verdict', help='they plainly did not; neither when it is mixed')
    c.add_argument('--no-listen', action='store_true', help='skip the audio model for files from outside the library (then no likeness to others)')
    c.set_defaults(run=_run)
    c = sub.add_parser('verdicts', parents=[common, as_json], help='what the user said of sounds so far')
    c.add_argument('text', nargs='*', help='only those with this in their words, use, note or sounds')
    c.set_defaults(run=_list)


def folder(needed=True):
    own = os.environ.get('SOUNDS_VERDICTS')
    return Path(own) if own else config.home(needed)


def _run(args):
    from .export import needs
    needs()
    db = given.index(args)
    words = args.words.strip()
    if not words or given.find(db, words):
        raise SystemExit('the last argument is what the user said, in quotes')
    sounds = [given.load(db, t) for t in given.names(db, args.sound, args.variations)]
    vectors = {}
    outside = [s for s in sounds if not s.file_id]
    if outside and not args.no_listen:
        from . import check
        try:
            vectors = dict(zip(map(id, outside), check.hear([s.x for s in outside])))
        except (SystemExit, Exception) as e:
            print(f'kept without the audio model\'s vector ({e})')
    entry = Log().add(sounds, words, args.use, args.verdict, args.note, db, vectors)
    print(line(entry))
    print(f'kept in {folder() / "verdicts.jsonl"}: if that folder is in git, commit it with verdicts-prints.jsonl')


def _list(args):
    text = ' '.join(args.text).lower()
    rows = [v for v in Log().verdicts if text in json.dumps(v, ensure_ascii=False).lower()]
    if args.json:
        return print(json.dumps(rows, ensure_ascii=False, indent=1))
    for v in rows:
        print(line(v))
    if not rows:
        print('no verdicts' + (f' with "{text}"' if text else ' yet'))


def line(v):
    names = [s['name'] for s in v['sounds']]
    more = f' and {len(names) - 3} more' if len(names) > 4 else ''
    return (f"{', '.join(names[:3] if more else names)}{more}" + (f" for {v['for']}" if v.get('for') else '') + f" ({v['date']}"
            + (f", {v['verdict']}" if v.get('verdict') else '') + (f", {v['how']}" if v.get('how') else '') + f"): \"{v['words']}\""
            + (f"  [{v['note']}]" if v.get('note') else ''))


def _read(name):
    where = folder(needed=False)
    path = where and where / name
    if not path or not path.exists():
        return []
    out = []
    for n, text in enumerate(path.read_text('utf-8').splitlines(), 1):
        if text.strip():
            try:
                out.append(json.loads(text))
            except ValueError as e:
                raise SystemExit(f'{path}, line {n}: {e}')
    return out


class Log:
    def __init__(self):
        self.verdicts = _read('verdicts.jsonl')
        for n, v in enumerate(self.verdicts):
            v['line'] = n
        self.prints = {p['key']: p for p in _read('verdicts-prints.jsonl')}

    def add(self, sounds, words, use=None, verdict=None, note=None, db=None, vectors=None):
        entry = {'date': datetime.date.today().isoformat(), 'words': words, 'for': use, 'verdict': verdict, 'note': note, 'sounds': []}
        fresh = []

        def keep(name, x, vector=None):
            key = prints.key(x)
            if key not in self.prints:
                p = {'key': key, 'name': name, 'print': prints.make(x)}
                if vector is not None:
                    from . import embed
                    p['vector'] = base64.b64encode(embed.pack(vector)).decode()
                self.prints[key] = p
                fresh.append(p)
            return key
        for s in sounds:
            row = {'name': s.name, 'key': keep(s.name, s.x, (vectors or {}).get(id(s)))}
            if s.file_id:
                row['path'] = _inside(db, s.file_id)
            if len(s.parts) > 1:
                row['layers'] = []
                for path, file_id, gain in s.parts:
                    layer = given.load(db, path)
                    row['layers'].append({'name': layer.name, 'gain': gain, 'key': keep(layer.name, layer.x)})
                    if file_id:
                        row['layers'][-1]['path'] = _inside(db, file_id)
            entry['sounds'].append(row)
        entry = {k: v for k, v in entry.items() if v is not None}
        folder().mkdir(parents=True, exist_ok=True)
        for name, rows in (('verdicts-prints.jsonl', fresh), ('verdicts.jsonl', [entry])):
            if rows:
                with open(folder() / name, 'a', encoding='utf-8', newline='\n') as f:
                    f.writelines(json.dumps(r, ensure_ascii=False) + '\n' for r in rows)
        entry = {**entry, 'line': len(self.verdicts)}
        self.verdicts.append(entry)
        return entry

    def of(self, s, db=None):
        """The verdicts on this sound (a Given), each with `how` it is known: the same sound, the same recording, a layer of it, or its set."""
        if not self.verdicts:
            return []
        keys = {prints.key(s.x): 'the same sound'}
        probe = prints.Probe(s.x)
        for key, p in self.prints.items():
            if key not in keys and probe.difference(p['print']) <= prints.SAME:
                keys[key] = 'the same recording'
        place = db.execute('SELECT set_id, sound_id FROM places WHERE file_id=?', (s.file_id,)).fetchone() if s.file_id else None
        own = _inside(db, s.file_id) if s.file_id else None
        out = []
        for v in self.verdicts:
            how = None
            for row in v['sounds']:
                layers = row.get('layers', ())
                if row['key'] in keys:
                    how = keys[row['key']]
                    break
                if own and row.get('path') == own:
                    how = 'the same sound'
                    break
                if any(x['key'] in keys or own and x.get('path') == own for x in layers):
                    how = 'as a layer of it'
                elif not how and place and row.get('path') and _set(db, row['path']) == place['set_id']:
                    how = 'another take of it'
            if how:
                out.append({**v, 'how': how})
        return out

    def near(self, s, db, but=(), most=3):
        """Verdicts on other sounds the audio model finds much like this one."""
        if db is None or not self.verdicts:
            return []
        import numpy as np

        from . import embed
        mine = getattr(s, 'vector', None)
        if mine is None and s.file_id:
            mine = embed.vector(db, embed.MODEL, s.file_id)
        if mine is None:
            return []
        usual = embed.usual_sound(db, embed.MODEL)
        if usual is None:
            return []
        unit = lambda v: (v / max(float(np.linalg.norm(v)), 1e-9) - usual)
        mine = unit(np.asarray(mine, np.float32))
        out = []
        for v in self.verdicts:
            if v['line'] in but:
                continue
            best = 0.0
            for row in v['sounds']:
                kept = self.prints.get(row['key'], {}).get('vector')
                theirs = np.frombuffer(base64.b64decode(kept), np.int8).astype(np.float32) if kept else None
                if theirs is None and row.get('path'):
                    found = db.execute('SELECT id FROM files WHERE path=?', (row['path'].replace('/', os.sep),)).fetchone()
                    theirs = embed.vector(db, embed.MODEL, found[0]) if found else None
                if theirs is not None:
                    theirs = unit(theirs)
                    best = max(best, float(mine @ theirs / max(float(np.linalg.norm(mine) * np.linalg.norm(theirs)), 1e-9)))
            if best >= NEAR:
                out.append({**v, 'like': round(best, 2)})
        return sorted(out, key=lambda v: -v['like'])[:most]


def _inside(db, file_id):
    return db.execute('SELECT path FROM files WHERE id=?', (file_id,)).fetchone()[0].replace('\\', '/')


def _set(db, path):
    r = db.execute('SELECT p.set_id FROM files f JOIN places p ON p.file_id = f.id WHERE f.path=?', (path.replace('/', os.sep),)).fetchone()
    return r[0] if r else None
