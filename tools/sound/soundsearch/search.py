"""Finding sounds. By words: each is looked up on its own (FTS5, bm25), and a set of variations is ranked by how many of them it has, then by
how well. By sound: the query and every sound are vectors of one audio model (embed.py), and a set counts by how far its best sound stands out
from the rest of the library. `search` adds the two up; without vectors or the model it is the words alone. Nothing here writes."""
import json
import os
import re
from functools import lru_cache

from . import config, store
from .words import natural

COLUMN_WEIGHTS = (10.0, 5.0, 4.0, 2.0, 2.0)       # name, folder, keywords, description, pack
OTHER_WORD = 0.55                                  # a word of vocabulary.txt against the searched word itself
ELSEWHERE = 0.6                                    # a word found only outside the name
MODIFIER = 0.5                                     # words that say how, not what: lacking one costs less
MODIFIERS = {'big', 'small', 'large', 'little', 'heavy', 'light', 'long', 'short', 'loud', 'soft', 'quiet', 'high', 'low', 'fast', 'slow',
             'deep', 'distant', 'far', 'close', 'near', 'old', 'new', 'good', 'bad', 'loop', 'looping', 'medium', 'huge', 'tiny', 'gentle'}
STOP = {'a', 'an', 'the', 'of', 'for', 'with', 'in', 'on', 'to', 'and', 'or', 'sound', 'sounds', 'some', 'like', 'is', 'that', 'at', 'by'}


def vocabulary():
    return _vocabulary(config.rules('vocabulary.txt'))


@lru_cache
def _vocabulary(paths):
    out = {}
    for path in paths:
        here = {}
        for line in path.read_text('utf-8').splitlines():
            word, colon, others = line.partition(':')
            if colon and not line.startswith('#'):
                here.setdefault(word.strip().lower(), []).extend(o.strip().lower() for o in others.split(',') if o.strip())
        for word, others in here.items():                          # what both files have counts once: twice would weigh double
            have = out.get(word, [])
            out[word] = have + [o for o in others if o not in have]
    return out


def query_words(query):
    found = re.findall(r"[^\W_]+", query.lower().replace("'", ''))
    return [w for w in dict.fromkeys(found) if w not in STOP] or list(dict.fromkeys(found))


def _match(db, phrases):
    """{set id: bm25}, lower where the name itself has none of the phrases."""
    if not phrases:
        return {}
    expression = ' OR '.join(f'"{p}"' for p in phrases)
    found = db.execute(f'SELECT rowid, -bm25(words, {", ".join(map(str, COLUMN_WEIGHTS))}) FROM words WHERE words MATCH ?', (expression,))
    named = {r[0] for r in db.execute('SELECT rowid FROM words WHERE words MATCH ?', (f'name: ({expression})',))}
    return {row: score if row in named else score * ELSEWHERE for row, score in found}


def rank(db, query):
    """[(set id, score, share of the words matched)] best first."""
    asked = query_words(query)
    total, matched = {}, {}
    weights = {w: MODIFIER if w in MODIFIERS and len(asked) > 1 else 1.0 for w in asked}
    for word in asked:
        joined = [a + b for a, b in zip(asked, asked[1:]) if word in (a, b)]      # 'power up' is also 'powerup'
        own = _match(db, [word])
        for row, score in _match(db, joined).items():
            own[row] = max(own.get(row, 0), score / 2)                              # both words find it
        others = _match(db, vocabulary().get(word, ()))
        for row in own.keys() | others.keys():
            total[row] = total.get(row, 0) + weights[word] * max(own.get(row, 0), OTHER_WORD * others.get(row, 0))
            matched[row] = matched.get(row, 0) + weights[word] * (1 if row in own else OTHER_WORD)
    whole = sum(weights.values())
    scored = [(row, score * (matched[row] / whole) ** 2, matched[row] / whole) for row, score in total.items()]
    scored.sort(key=lambda t: (-t[1], t[0]))
    return scored


SOUND = 0.6                  # what the best sound is worth against a set whose name has all the words
FAINT, CLEAR = 3.0, 5.0      # standard deviations above the library's mean: a sound counts from the first on, and in full when it is the
                             # query's best and above the second. Words that mean nothing here still bring up sounds at 4; good finds reach 5 to 7


def by_sound(db, query):
    """{set id: 0..1}, how clearly its best sound stands out for these words; None when nothing can listen."""
    from . import ear, embed
    usual = store.get(db, f'usual words {embed.MODEL}')
    if not usual or not db.execute('SELECT 1 FROM embeddings WHERE model=? LIMIT 1', (embed.MODEL,)).fetchone():
        return None
    try:
        import numpy as np
    except ImportError:
        return None
    asked = ear.ask(embed.ASKED.format(query), embed.MODEL)
    if asked is None:
        return None
    ids, like = embed.likeness(db, embed.MODEL, np.array(asked, np.float32) - np.array(json.loads(usual), np.float32))
    sets = dict(db.execute('SELECT file_id, set_id FROM places WHERE file_id = sound_id').fetchall())
    stands = (like - like.mean()) / max(float(like.std()), 1e-9)
    top = max(CLEAR, float(stands.max()))
    out = {}
    for i in np.flatnonzero(stands > FAINT):
        clear = (float(stands[i]) - FAINT) / (top - FAINT)
        out[sets[int(ids[i])]] = max(out.get(sets[int(ids[i])], 0), clear)
    return out


KIND_GROUPS = {'voice': ('speech', 'vocal')}


def search(db, query, kind=None, pack=None, min_duration=None, max_duration=None, limit=10, variations=4, listen=True, publisher=None, tag=()):
    worded = rank(db, query)
    sounding = by_sound(db, query) if listen else None
    best = worded[0][1] if worded else 1
    found = {}
    for set_id, score, matched in worded:
        found[set_id] = (matched ** 2 * (0.7 + 0.3 * score / best), matched, 0.0)
    for set_id, clear in (sounding or {}).items():
        words, matched, _ = found.get(set_id, (0.0, 0.0, 0.0))
        found[set_id] = (words + SOUND * clear, matched, clear)
    if sounding is None:
        ordered = [(set_id, {'score': round(score, 1), 'match': round(matched, 2)}) for set_id, score, matched in worded]
    else:
        ordered = [(set_id, {'score': round(score, 2), 'match': round(matched, 2), 'sound': round(clear, 2), 'found_by': _found_by(matched, clear)})
                   for set_id, (score, matched, clear) in sorted(found.items(), key=lambda t: (-t[1][0], t[0]))]
    tagged = {}
    if tag:
        ordered, tagged = _tagged(db, ordered, tag, (kind, pack, min_duration, max_duration, publisher))
    return {'query': query, 'listened': sounding is not None, **tagged,
            **_show(db, ordered, kind, pack, min_duration, max_duration, limit, variations, publisher)}


GOOD_ENOUGH, POOL = 0.5, 400      # a result ranks beside the others for its tags when its score is at least this share of the best one's


def _tagged(db, ordered, asked, filters):
    """The results with these tags, the best by both words and tags first: each ranked among the good results for the same words that pass the filters."""
    from . import tags
    asked = tags.parse(asked)
    best = max((said['score'] for _, said in ordered), default=0)
    pool = [(set_id, said) for set_id, said in ordered if said['score'] >= GOOD_ENOUGH * best]
    kind, pack, low, high, publisher = filters
    kinds = KIND_GROUPS.get(kind, (kind,)) if kind else None
    packs = {p['id'] for p in find_packs(db, pack, publisher)}
    takes = {}
    for set_id, _ in pool:
        s = db.execute('SELECT pack_id, kind FROM sets WHERE id=?', (set_id,)).fetchone()
        if s['pack_id'] in packs and (not kinds or s['kind'] in kinds):
            takes[set_id] = [r['id'] for r in set_sounds(db, set_id) if (low is None or (r['duration'] or 0) >= low)
                             and (high is None or r['duration'] is not None and r['duration'] <= high)]
            if len(takes) == POOL:
                break
    takes = {k: v for k, v in takes.items() if v}
    few = {i for ids in takes.values() for i in ids[:tags.TAKES]}
    group = tags.Group('these results', tags.numbers(db, few)) if few else None
    if not group or len(group) < 8:
        raise SystemExit(f'{len(group) if group else 0} results are measured, too few to rank by tag: use wider words, or run `sounds traits`')
    out, unmeasured = [], 0
    for set_id, said in pool:
        if set_id not in takes:
            continue
        ranks = [group.tags(n) for n in tags.numbers(db, takes[set_id]).values()]
        if not ranks:
            unmeasured += 1
            continue
        middle = {name: sorted(v)[len(v) // 2] for name, _, _ in asked if (v := [r[name] for r in ranks if r[name] is not None])}
        if len(middle) < len({name for name, _, _ in asked}):
            continue
        fit = min(middle[name] if high_ else 100 - middle[name] for name, high_, _ in asked)
        if fit >= 100 * 2 / 3:
            out.append((fit, set_id, {**said, 'tags': {name: round(v) for name, v in middle.items()}}))
    out.sort(key=lambda t: -t[0] * t[2]['score'])
    return [(set_id, said) for _, set_id, said in out], {'tagged': len(takes), 'unmeasured': unmeasured,
                                                          'confidence': {name: tags.confidence(name) for name, _, _ in asked}}


def _found_by(matched, clear):
    words, sound = matched ** 2 >= 0.15, clear >= 0.15
    return 'words and sound' if words == sound else 'words' if words else 'sound'


def like(db, text, kind=None, pack=None, min_duration=None, max_duration=None, limit=10, variations=4, publisher=None):
    """The sets with the sounds most like this one, its own left out."""
    from . import embed
    place = db.execute('SELECT * FROM places WHERE file_id=?', (find_file(db, text),)).fetchone()
    if not place:
        raise SystemExit(f'this file could not be read, so nothing is known of it: {text}')
    vector = embed.vector(db, embed.MODEL, place['sound_id'])
    if vector is None:
        raise SystemExit('this sound has not been heard (music is left out; `sounds listen` hears new sounds)')
    sets = dict(db.execute('SELECT file_id, set_id FROM places WHERE file_id = sound_id').fetchall())
    closest = {}
    for file_id, likeness in embed.nearest(db, embed.MODEL, vector, None, embed.usual_sound(db, embed.MODEL)):
        set_id = sets[file_id]
        if set_id != place['set_id']:
            closest.setdefault(set_id, {'like': round(likeness, 2)})
    path = db.execute('SELECT path FROM files WHERE id=?', (place['file_id'],)).fetchone()[0]
    return {'like': os.path.join(store.get(db, 'root'), path),
            **_show(db, closest.items(), kind, pack, min_duration, max_duration, limit, variations, publisher)}


def _show(db, ordered, kind, pack, min_duration, max_duration, limit, variations, publisher=None):
    """The first results that pass the filters, and their packs' licenses. ordered: (set id, what to say of it), the best first."""
    root = store.get(db, 'root')
    kinds = KIND_GROUPS.get(kind, (kind,)) if kind else None
    packs = {p['id']: p for p in find_packs(db, pack, publisher)}
    if publisher and not packs:
        raise SystemExit(f'no publisher has "{publisher}" in its name: `sounds publishers` lists them')
    results = []
    for set_id, said in ordered:
        if len(results) >= limit:
            break
        s = db.execute('SELECT * FROM sets WHERE id=?', (set_id,)).fetchone()
        if s['pack_id'] not in packs or kinds and s['kind'] not in kinds:
            continue
        sounds = [r for r in set_sounds(db, set_id)
                  if (min_duration is None or (r['duration'] or 0) >= min_duration)
                  and (max_duration is None or r['duration'] is not None and r['duration'] <= max_duration)]
        if not sounds:
            continue
        first = sounds[0]
        results.append({
            'id': first['id'], 'name': s['name'], 'kind': s['kind'], 'pack': packs[s['pack_id']]['title'],
            'publisher': packs[s['pack_id']]['publisher'],
            'path': os.path.join(root, first['path']), 'duration': _round(first['duration']),
            'loudness': _round(first['loudness'], 1), **said,
            'variation_count': len(sounds),
            'variations': [os.path.join(root, r['path']) for r in sounds[1:variations + 1]]})
    used = {r['pack'] for r in results}
    licenses = {p['title']: [os.path.join(root, x) for x in p['licenses']] for p in packs.values() if p['title'] in used}
    return {'results': results, 'licenses': licenses}


def _round(value, digits=2):
    return None if value is None else round(value, digits)


def set_sounds(db, set_id):
    rows = db.execute("""
        SELECT f.id, f.path, f.duration, m.loudness FROM places p JOIN files f ON f.id = p.file_id
        LEFT JOIN measures m ON m.file_id = f.id WHERE p.set_id = ? AND p.sound_id = p.file_id""", (set_id,)).fetchall()
    return sorted(rows, key=lambda r: natural(r['path']))


def _plain(t):
    return re.sub(r'[\W_]+', '', (t or '').lower())


def find_packs(db, text=None, publisher=None):
    """Packs whose title or folder has the text, and whose publisher has that one; spaces and punctuation ignored."""
    plain = _plain
    packs = []
    for r in db.execute('SELECT * FROM packs ORDER BY path COLLATE NOCASE'):
        p = dict(r)
        if publisher and plain(publisher) not in plain(p['publisher']):
            continue
        if not text or plain(text) in plain(p['title']) or plain(text) in plain(p['path']):
            p['licenses'] = [x.replace('/', os.sep) for x in json.loads(p['licenses'])]
            p['readmes'] = [x.replace('/', os.sep) for x in json.loads(p['readmes'])]
            packs.append(p)
    return packs


def publishers(db, text=None):
    """[{publisher, packs, sounds, hours}], the most sounds first."""
    rows = db.execute("""
        SELECT k.publisher, count(DISTINCT k.id) AS packs, count(DISTINCT p.sound_id) AS sounds,
               sum(CASE WHEN p.file_id = p.sound_id THEN f.duration ELSE 0 END) / 3600.0 AS hours
        FROM packs k JOIN places p ON p.pack_id = k.id JOIN files f ON f.id = p.file_id
        WHERE k.publisher IS NOT NULL GROUP BY k.publisher""").fetchall()
    out = [{'publisher': r['publisher'], 'packs': r['packs'], 'sounds': r['sounds'], 'hours': round(r['hours'] or 0, 2)} for r in rows
           if not text or _plain(text) in _plain(r['publisher'])]
    out.sort(key=lambda r: (-r['sounds'], r['publisher'].lower()))
    return out


def find_file(db, text):
    """The file id of an id, a full path, a path in the library, or a file name that only one file has."""
    root = store.get(db, 'root').rstrip('\\/') + os.sep
    if re.fullmatch(r'\d+', text):
        rows = db.execute('SELECT id FROM files WHERE id=?', (int(text),)).fetchall()
    else:
        path = text.replace('/', os.sep).removeprefix('\\\\?\\')
        if os.path.normcase(path).startswith(os.path.normcase(root)):
            path = path[len(root):]
        rows = db.execute('SELECT id FROM files WHERE path=? COLLATE NOCASE', (path,)).fetchall()
        if not rows:
            end = os.sep + path
            rows = db.execute('SELECT id FROM files WHERE substr(path, ?) = ? COLLATE NOCASE LIMIT 2', (-len(end), end)).fetchall()
        if not rows:
            rows = _moved(db, text)
    if not rows:
        raise SystemExit(f'not in the index: {text}')
    if len(rows) > 1:
        raise SystemExit(f'more than one file has that name, give the path: {text}')
    return rows[0]['id']


def _moved(db, text):
    """A path of the library before `sounds flac` moved it: the file it is now (the kept form for a dropped one, its own file for a
    dropped one kept beside it by `sounds verify --fix`)."""
    path = text.replace('/', os.sep).removeprefix('\\\\?\\')
    for old_root in {r[0] for r in db.execute('SELECT DISTINCT old_root FROM moves')}:
        prefix = (old_root or '').rstrip('\\/') + os.sep
        if os.path.normcase(path).startswith(os.path.normcase(prefix)):
            path = path[len(prefix):]
    rows = db.execute("SELECT CASE WHEN action='alt' THEN file_id ELSE coalesce(kept_id, file_id) END AS id FROM moves"
                      ' WHERE old_path=? COLLATE NOCASE', (path,)).fetchall()
    return [r for r in rows if r['id'] is not None]


def info(db, text):
    """Everything known about one sound: its file, its other files, its variations, text, measures, pack and licenses."""
    file_id = find_file(db, text)
    root = store.get(db, 'root')
    f = db.execute('SELECT * FROM files WHERE id=?', (file_id,)).fetchone()
    place = db.execute('SELECT * FROM places WHERE file_id=?', (file_id,)).fetchone()
    out = {'id': file_id, 'path': os.path.join(root, f['path']), 'duration': _round(f['duration'], 3), 'rate': f['rate'],
           'channels': f['channels'], 'bits': f['bits'], 'codec': f['codec'], 'bytes': f['size']}
    if f['lossy_source']:
        out['lossy_source'] = f['lossy_source']
    was = db.execute("SELECT old_root, old_path, note FROM moves WHERE file_id=? AND action <> 'dropped'", (file_id,)).fetchone()
    if was:
        out['was'] = os.path.join(was['old_root'] or '', was['old_path'])
        if was['note']:
            out['conversion'] = was['note']
    if f['error']:
        out['error'] = f['error']
    if not place:
        return out
    pack = next(p for p in find_packs(db) if p['id'] == place['pack_id'])
    out.update(kind=place['kind'], kind_why=place['why'], pack=pack['title'], publisher=pack['publisher'],
               pack_folder=os.path.join(root, pack['path'].replace('/', os.sep)),
               licenses=[os.path.join(root, x) for x in pack['licenses']], readmes=[os.path.join(root, x) for x in pack['readmes']])
    m = db.execute('SELECT * FROM measures WHERE file_id=?', (place['sound_id'],)).fetchone()
    if m and not m['error']:
        out['measured'] = {k: _round(m[k], 3) for k in ('peak_db', 'loudness', 'start_s', 'attack_s', 'tail_s', 'brightness_hz')}
        if m['partial']:
            out['measured']['partial'] = True
    _judged(db, out, place['sound_id'], file_id)
    out['text'] = json.loads(f['tags']) if f['tags'] else {}
    if place['listed']:
        out['catalogue'] = json.loads(place['listed'])
    out['same_sound'] = [
        {'id': r['id'], 'path': os.path.join(root, r['path']), 'format': f"{r['codec']} {r['rate']} Hz {r['bits'] or '?'} bit {r['channels']} ch"}
        for r in db.execute('SELECT f.* FROM places p JOIN files f ON f.id = p.file_id WHERE p.sound_id=? AND f.id<>? ORDER BY f.path',
                            (place['sound_id'], file_id))]
    out['left_out'] = [
        f"{os.path.join(r['old_root'] or '', r['old_path'])}  ({r['note'] or 'another form'})"
        for r in db.execute("SELECT old_root, old_path, note FROM moves WHERE kept_id=? AND action='dropped' ORDER BY old_path", (file_id,))]
    if not out['left_out']:
        del out['left_out']
    out['variations'] = [{'id': r['id'], 'path': os.path.join(root, r['path']), 'duration': _round(r['duration'])}
                         for r in set_sounds(db, place['set_id']) if r['id'] != place['sound_id']]
    return out


def _judged(db, out, sound_id, file_id):
    """Its tags among its role, and what the user said of it, where the environment is there to tell."""
    try:
        import numpy, soundfile, soxr  # noqa: F401, E401
    except ImportError:
        return
    from . import given, tags, verdicts
    own = tags.numbers(db, [sound_id]).get(sound_id)
    group = tags.group_of(db, sound_id) if own else None
    if group:
        ranks = {t: v for t, v in group.tags(own).items() if v is not None}
        out['tags'] = {'among': f'{len(group)} sounds, {group.name} (100 = more than all of them)',
                       **{how: ', '.join(f'{t} {v:.0f}' for t, v in ranks.items() if tags.confidence(t) == how) for how in ('good', 'fair', 'unproven')}}
    log = verdicts.Log()
    if log.verdicts and os.path.exists(out['path']):
        said = log.of(given.load(db, str(file_id)), db)
        if said:
            out['verdicts'] = [verdicts.line(v) for v in said]
