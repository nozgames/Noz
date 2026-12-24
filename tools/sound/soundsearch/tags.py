"""Tags: what a sound is like among others of its role (rules/roles.txt). A tag is never a fact of a sound alone: it is the mean rank of a few
raw numbers (traits.py) within a group, worked out each time it is asked for. Nothing here writes."""
import re
from functools import lru_cache

from . import config, store, traits

# tag: (confidence, its numbers: + higher is more, - lower is more). Confidence is how well the ranks agreed with the library's own words
# (light/heavy, dry/wet, small/big ... in pairs of otherwise equal names) and with the user's: "unproven" found no such agreement.
TAGS = {
    'bright': ('good', ('+bright',)), 'boomy': ('good', ('+boom',)), 'thin': ('good', ('+thin',)),
    'roomy': ('good', ('+late', '-c50', '+tail30')), 'tonal': ('good', ('+tonal', '+pitch')),
    'subtle': ('fair', ('-loud', '-punch')), 'metallic': ('fair', ('+metal',)),
    'punchy': ('unproven', ('+punch', '+hit', '-rise')), 'snappy': ('unproven', ('-rise', '-decay')),
    'soft': ('unproven', ('+rise', '-harsh', '-loud')), 'warm': ('unproven', ('+warm',)), 'harsh': ('unproven', ('+harsh', '+loud'))}
OPPOSITE = {'dark': 'bright', 'dull': 'bright', 'dry': 'roomy', 'echoey': 'roomy', 'chime-like': 'tonal', 'noisy': 'tonal', 'loud': 'subtle'}
SAME = ('echoey', 'chime-like')                     # other words for the tag itself, not for its opposite
STEPS = ((10, 'very low'), (30, 'low'), (70, 'middle'), (90, 'high'), (101, 'very high'))
LEAST = 30                # sounds a group needs
MOST = 800                # and how many are enough
TAKES = 3                 # of one set: a set of fifty takes must not be the group


def confidence(tag):
    return TAGS[OPPOSITE.get(tag, tag)][0]


def parse(words):
    """['boomy,-roomy', 'not-thin'] -> [(tag, wanted high?, as asked)]."""
    out = []
    for word in (w.strip().lower() for part in words for w in part.split(',')):
        if not word:
            continue
        name, high = re.sub(r'^(-|not[- ]|no[- ])', '', word), True
        if name != word:
            high = False
        if name in OPPOSITE:
            high, name = high == (name in SAME), OPPOSITE[name]
        if name not in TAGS:
            raise SystemExit(f'no tag "{word}": there are {", ".join([*TAGS, *OPPOSITE])} (-tag or not-tag for the opposite)')
        out.append((name, high, word))
    return out


def step(rank):
    return next(name for top, name in STEPS if rank < top)


class Group:
    """Sounds to rank in. rows: {file id: {number: value}}; a set's takes count TAKES at most."""

    def __init__(self, name, rows, loop=False, notes=False):
        import numpy as np
        self.name, self.rows, self.loop, self.notes = name, rows, loop, notes
        self.sorted = {}
        for number in traits.NAMES:
            values = np.array([r[number] for r in rows.values() if r.get(number) is not None], float)
            self.sorted[number] = np.sort(values)
        self.raw = {tag: np.sort([v for r in rows.values() if (v := self._mean(r, tag)) is not None]) for tag in TAGS}

    def __len__(self):
        return len(self.rows)

    def rank(self, number, value):
        """0..100: the share of the group under this value, half of those equal to it."""
        return _rank(self.sorted[number], value)

    def middle(self, number, share=0.5):
        import numpy as np
        return float(np.quantile(self.sorted[number], share)) if len(self.sorted[number]) else None

    def _mean(self, numbers, tag):
        ranks = []
        for part in TAGS[tag][1]:
            value = numbers.get(part[1:])
            if value is None or not len(self.sorted[part[1:]]):
                return None
            r = self.rank(part[1:], value)
            ranks.append(r if part[0] == '+' else 100 - r)
        return sum(ranks) / len(ranks)

    def tags(self, numbers):
        """{tag: 0..100 or None} of a sound's numbers within this group."""
        out = {}
        for tag in TAGS:
            mean = self._mean(numbers, tag)
            out[tag] = None if mean is None else _rank(self.raw[tag], mean)
        return out


def _rank(ordered, value):
    import numpy as np
    if not len(ordered):
        return 50.0
    value = float(value)
    return float(50 * (np.searchsorted(ordered, value, 'left') + np.searchsorted(ordered, value, 'right')) / len(ordered))


def roles():
    """{name: {about, path, not, kind, seconds, loop, notes}}: the data folder's roles in their order, then the tool's own not named there."""
    out = {}
    for path in config.rules('roles.txt'):
        for name, role in _roles(path).items():
            out.setdefault(name, role)
    return out


@lru_cache
def _roles(path):
    out, here = {}, None
    for n, line in enumerate(path.read_text('utf-8').splitlines(), 1):
        line = line.strip()
        if not line or line.startswith('#'):
            continue
        if line.startswith('['):
            here = out.setdefault(line.strip('[] ').lower(), {'about': '', 'path': None, 'not': None, 'kind': ('sfx',), 'seconds': (0, 1e9), 'loop': False, 'notes': False})
            continue
        key, _, value = (p.strip() for p in line.partition('='))
        try:
            if here is None or key not in here:
                raise ValueError('no such line in a role')
            here[key] = (re.compile(value) if key in ('path', 'not') else tuple(value.split()) if key == 'kind' else
                         tuple(float(v) for v in value.split()) if key == 'seconds' else value == 'yes' if key in ('loop', 'notes') else value)
        except (ValueError, re.error) as e:
            raise SystemExit(f'{path}, line {n}: {e}')
    return out


def belongs(role, path, kind, seconds):
    plain = path.lower().replace('_', ' ')
    return (kind in role['kind'] and seconds is not None and role['seconds'][0] <= seconds <= role['seconds'][1]
            and bool(role['path'].search(plain)) and not (role['not'] and role['not'].search(plain)))


def find_role(name):
    """The role's name for what was typed, or None."""
    name = ' '.join(re.findall(r'[a-z]+', name.lower()))
    known = roles()
    if name in known:
        return name
    singular = lambda text: {w.removesuffix('s') if len(w) > 3 else w for w in text.split()}
    asked = singular(name)
    fits = [k for k in known if asked <= singular(k) or singular(k) == asked]
    return fits[0] if len(fits) == 1 else None


def _sounds(db):
    return db.execute("""SELECT f.id, f.path, f.duration, p.kind, p.set_id FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id
                         WHERE f.error IS NULL""").fetchall()


def _few(rows, most=MOST):
    """Ids of at most TAKES of each set and `most` in all, the same ones each time."""
    taken, out = {}, []
    for r in sorted(rows, key=lambda r: (r['id'] * 2654435761) % 2**32):
        if taken.get(r['set_id'], 0) < TAKES:
            taken[r['set_id']] = taken.get(r['set_id'], 0) + 1
            out.append(r['id'])
    return out[:most]


def numbers(db, ids):
    """{file id: {number: value}} of those measured."""
    out, ids = {}, list(ids)
    for i in range(0, len(ids), 500):
        part = ids[i:i + 500]
        for r in db.execute(f"SELECT * FROM traits WHERE version=? AND error IS NULL AND file_id IN ({','.join('?' * len(part))})",
                            (traits.VERSION, *part)):
            out[r['file_id']] = {n: r[n] for n in traits.NAMES}
    return out


def members(db, text):
    """(name, role or None, ids) of a role by its name, of ids ("117651,117652" or "117651-117655"), or of what a search for the words finds."""
    plain = text.replace(' ', '')
    if re.fullmatch(r'\d+(-\d+)?(,\d+(-\d+)?)*', plain):
        ids = []
        for part in plain.split(','):
            a, _, b = part.partition('-')
            ids += range(int(a), int(b or a) + 1)
        places = {r['id']: r for r in _sounds(db)}
        return f'{len(ids)} given sounds', None, [i for i in ids if i in places]
    name = find_role(text)
    if name:
        role = roles()[name]
        return name, role, _few([r for r in _sounds(db) if belongs(role, r['path'], r['kind'], r['duration'])])
    from . import search
    worded = [(set_id, matched) for set_id, _, matched in search.rank(db, text) if matched >= 0.99][:400]
    sets = {s for s, _ in worded}
    rows = [r for r in _sounds(db) if r['set_id'] in sets and r['kind'] not in ('music', 'speech')]
    return f'the search "{text}"', None, _few(rows)


def group(db, text, least=LEAST):
    name, role, ids = members(db, text)
    rows = numbers(db, ids)
    if len(rows) < min(least, max(8, len(ids))) or len(rows) < 8:
        if not ids:
            raise SystemExit(f'no role and nothing in the library for "{text}". Roles: {", ".join(roles())}')
        raise SystemExit(f'{name}: {len(ids)} sounds, {len(rows)} of them measured, too few to rank in'
                         + (f': run `sounds traits --role "{text}"`' if len(rows) < len(ids) else ': use a role or other words'))
    return Group(name, rows, bool(role and role['loop']), bool(role and role['notes']))


def role_of(db, file_id):
    """The first role that has this sound, or None."""
    r = db.execute('SELECT f.path, f.duration, p.kind FROM files f JOIN places p ON p.file_id = f.id WHERE f.id=?', (file_id,)).fetchone()
    if r:
        for name, role in roles().items():
            if belongs(role, r['path'], r['kind'], r['duration']):
                return name
    return None


def group_of(db, file_id):
    """The group to say a library sound's tags in: its role, else sounds of its kind from half to twice its length. None when too few are measured."""
    name = role_of(db, file_id)
    if name:
        rows = numbers(db, members(db, name)[2])
        if len(rows) >= LEAST:
            return Group(name, rows, roles()[name]['loop'], roles()[name]['notes'])
    here = db.execute('SELECT f.duration, p.kind FROM files f JOIN places p ON p.file_id = f.id WHERE f.id=?', (file_id,)).fetchone()
    if not here or not here['duration']:
        return None
    a, b = here['duration'] / 2, here['duration'] * 2
    rows = numbers(db, _few([r for r in _sounds(db) if r['kind'] == here['kind'] and a <= (r['duration'] or 0) <= b], 4 * MOST))
    return Group(f"{here['kind']} of {a:.2g} to {b:.2g} s", rows) if len(rows) >= LEAST else None
