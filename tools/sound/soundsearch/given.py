"""A sound as the judging commands take it (`look`, `check`, `verdict`): an id, a path or a name of the library, any sound file, or layers as
a game plays them together, each at its gain: shot.wav@0.54+body.wav@0.27 ('@' and '+' in a file's own name are fine). Only read."""
import glob
import os
import re

from . import config, search, traits


class Given:
    """name; parts [(full path, file id or None, gain)]; raw (frames, channels) at `rate`, as in the file; x one channel at 44.1 kHz."""

    def __init__(self, name, parts, raw, rate):
        from .listen import to_mono
        self.name, self.parts, self.raw, self.rate = name, parts, raw, rate
        self.file_id = parts[0][1] if len(parts) == 1 else None
        self.x = traits.at_rate(to_mono(raw), rate)

    def numbers(self):
        """traits.measure of it; one over 30 s by its middle, as the index has it."""
        partial = len(self.x) > traits.WHOLE * traits.RATE
        cut = int((len(self.x) - traits.CAP * traits.RATE) / 2)
        return traits.measure(self.x[cut:cut + int(traits.CAP * traits.RATE)] if partial else self.x, partial)


def add_argument(c, several=True, **more):
    c.add_argument('sound', **({'nargs': '+'} if several else {}), **more,
                   help='an id, a path or a name of the library, any sound file (* works), or layers with their gains: a.wav@0.54+b.wav@0.27')


def load(db, text):
    parts = split(db, text)
    sounds = [_read(path) for path, _, _ in parts]
    name = '+'.join(os.path.splitext(os.path.basename(path))[0] + (f'@{gain:g}' if gain != 1 else '') for path, _, gain in parts)
    if len(parts) == 1 and parts[0][2] == 1:
        return Given(name, parts, *sounds[0])
    import numpy as np

    from .listen import to_mono
    layers = [traits.at_rate(to_mono(x), rate) * gain for (x, rate), (_, _, gain) in zip(sounds, parts)]
    mixed = np.zeros((max(map(len, layers)), 1), np.float32)
    for layer in layers:                                        # all start together
        mixed[:len(layer), 0] += layer
    return Given(name, parts, mixed, traits.RATE)


def _read(path):
    import numpy as np
    import soundfile
    try:
        x, rate = soundfile.read(config.long_path(path), dtype='float32', always_2d=True)
    except Exception as e:
        raise SystemExit(f'can\'t read {path}: {e}')
    if not len(x):
        raise SystemExit(f'no samples in {path}')
    return np.nan_to_num(x), rate


def find(db, text):
    """(full path, file id or None), or None when there is no such sound."""
    if os.path.isfile(text):
        path = os.path.abspath(text)
        root = _root(db)
        if root and os.path.normcase(path).startswith(os.path.normcase(root + os.sep)):
            row = db.execute('SELECT id FROM files WHERE path=? COLLATE NOCASE', (path[len(root) + 1:],)).fetchone()
            return path, row[0] if row else None
        return path, None
    if db is None:
        return None
    try:
        file_id = search.find_file(db, text)
    except SystemExit as e:
        if 'more than one' in str(e):
            raise
        return None
    path = db.execute('SELECT path FROM files WHERE id=?', (file_id,)).fetchone()[0]
    return os.path.join(_root(db), path), file_id


def _root(db):
    from . import store
    return (store.get(db, 'root') or '').rstrip('\\/') if db is not None else ''


def split(db, text):
    """[(full path, file id or None, gain)]: the text as one sound if there is one of that name, else as layers."""
    whole = find(db, text)
    if whole:
        return [(*whole, 1.0)]
    out, pieces = [], text.split('+')
    while pieces:
        for n in range(1, len(pieces) + 1):                     # the shortest piece that is a sound: a '+' may be in a name
            piece = '+'.join(pieces[:n]).strip()
            gain = re.fullmatch(r'(.+)@(\d*\.?\d+)', piece)
            found = find(db, piece)
            value = 1.0
            if not found and gain:
                found, value = find(db, gain[1].strip()), float(gain[2])
            if found:
                out.append((*found, value))
                pieces = pieces[n:]
                break
        else:
            raise SystemExit(f'no such sound: {"+".join(pieces)}' + ('' if db is not None else ' (and no index to look it up in)'))
    return out


def names(db, texts, variations=False):
    """The texts with * expanded (cmd and PowerShell don't), ids as 117651-117655 too, and every take of each library sound's set when asked."""
    out = []
    for text in texts:
        found = [text]
        if '*' in text and not os.path.isfile(text):
            found = sorted(glob.glob(text))
            if not found:
                raise SystemExit(f'no file fits {text}')
        ids = re.fullmatch(r'(\d+)-(\d+)', text)
        if ids and 0 < int(ids[2]) - int(ids[1]) < 100 and find(db, text) is None:
            found = [str(i) for i in range(int(ids[1]), int(ids[2]) + 1)]
        for t in found:
            file_id = (find(db, t) or (None, None))[1] if variations else None
            place = db.execute('SELECT set_id FROM places WHERE file_id=?', (file_id,)).fetchone() if file_id else None
            out += [str(r['id']) for r in search.set_sounds(db, place['set_id'])] if place else [t]
    return list(dict.fromkeys(out))


def index(args):
    """The index, or None where there is none: files can be judged without it."""
    from . import store
    path = config.db_path(args.db, needed=False)
    db = store.connect(path) if path and path.exists() else None
    return db if db and store.get(db, 'root') else None
