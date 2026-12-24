"""`sounds check`: what can be told of a sound without hearing it, before it goes into a game: its tags as ranks within its role (tags.py), and
warnings, each with its evidence and what to do. A warning is worth having only when it is rare and right: the limits here were set by ear
and on real sounds (README, "Judging without hearing"). Only read."""
import math
import os
import re
from functools import lru_cache

from . import config, given, tags, traits

# The limits. A sound "rings like a room" only where its role stops dead (middle C50 over DRY), and against that role.
DRY, RING_RANK, RING_BELOW = 3.0, 90, 7.0
NOTES = 0.8                  # tonal and pitch both: one steady note after another and nothing else
RUMBLE, HEADROOM = 0.2, 1.0  # share of the energy under 30 Hz, and dB louder it could be without it
FLAT = 3                     # flat tops, each 6 samples and more
STEP = 0.02                  # of full scale: a jump from silence
CUT_DB = -30.0               # what still sounds when the file ends, under the loudest
HEAD = 0.04                  # s before it comes within 50 dB of its peak
DC = 0.01
APART_DB, APART_LOWS, LOWS = 5.0, 8.0, 0.1               # takes of one set: loudness, level under 150 Hz where that is this share of it
THIN, DULL, LONG, ROOMY = 8.0, 1.0, 2.5, 8.0             # beyond every reference: dB of lows, octaves, times as long, dB of C50


def add_parser(sub, common, as_json):
    c = sub.add_parser('check', parents=[common, as_json], help='judge sounds before they go into a game: tags within their role, warnings',
                       description='Each tag as a rank among the library\'s sounds of the same role, and plain warnings with their evidence: '
                                   'rings like a room, chime-like, inaudible rumble, clipping, clicks, silence at the head, DC offset, a bad '
                                   'loop seam, too unlike the references, takes of one set that differ. Several files of one name (shot_01, '
                                   'shot_02) are a set. Roles: ' + ', '.join(tags.roles()) + '. Files outside the library work too.')
    given.add_argument(c)
    c.add_argument('--role', metavar='ROLE', help='the group to rank in: a role (above), words to search the library for, or ids (117651-117655,143)')
    c.add_argument('--against', nargs='+', default=[], metavar='SOUND', help='references it should resemble')
    c.add_argument('--variations', action='store_true', help='every take of each library sound\'s set')
    c.add_argument('--loop', action='store_true', help='it runs round: judge the seam, not the ends')
    c.add_argument('--listen', action='store_true', help='hear files from outside the library with the audio model (GPU, about a minute); '
                                                         'library sounds have been heard')
    c.set_defaults(run=_run)


def _run(args):
    from .export import needs
    needs()
    db = given.index(args)
    if db is None and args.role:
        raise SystemExit('no index: --role needs it')
    group = tags.group(db, args.role) if args.role else None
    sounds = [given.load(db, t) for t in given.names(db, args.sound, args.variations)]
    others = [given.load(db, t) for t in given.names(db, args.against)]
    out = check(sounds, group, others, args.loop)
    _hear(db, out, sounds, group, args.role, args.listen)
    _verdicts(db, out, sounds)
    if args.json:
        import json
        return print(json.dumps(out, ensure_ascii=False, indent=1))
    _print(out)


# The warnings

def check(sounds, group=None, others=(), loop=False):
    """{'role', 'sounds': [{name, tags, numbers, warnings}], 'sets': [...]}."""
    loop = loop or bool(group and group.loop)
    reference = [n for o in others if (n := o.numbers())]
    out = {'role': group and group.name, 'group': group and len(group), 'sounds': [], 'sets': []}
    for s in sounds:
        n = s.numbers()
        row = {'name': s.name, 'path': s.parts[0][0] if len(s.parts) == 1 else None, 'id': s.file_id, 'seconds': round(len(s.raw) / s.rate, 3)}
        if n is None:
            row.update(tags=None, numbers=None, warnings=[_warn('silent', 'nothing over -80 dB in it', 'take another file')])
        else:
            row['tags'] = {k: None if v is None else round(v) for k, v in group.tags(n).items()} if group else None
            row['numbers'] = {k: None if v is None else round(v, 3) for k, v in n.items()}
            row['peak_db'] = round(20 * math.log10(float(abs(s.raw).max())), 2)
            row['warnings'] = [w for w in (*_of_group(n, group, loop), *_of_file(s, n, loop, bool(group and group.notes)), *_unlike(n, reference)) if w]
        out['sounds'].append(row)
    for name, rows in _sets(sounds).items():
        if len(rows) > 1:
            out['sets'].append({'name': name, 'sounds': len(rows), 'warnings': [w for w in _uneven(rows) if w]})
    return out


def _warn(kind, evidence, hint):
    return {'kind': kind, 'evidence': evidence, 'hint': hint}


def _of_group(n, group, loop):
    if group is None or loop:
        return
    if n['c50'] is not None and len(group.sorted['c50']):
        usual = group.middle('c50')
        rank = group.tags(n)['roomy']
        if usual > DRY and rank >= RING_RANK and n['c50'] < usual - RING_BELOW:
            yield _warn('rings like a room', f"50 to 150 ms after its start it is still {-n['late']:.0f} dB under the first 50 ms "
                                             f"(usual for a {group.name}: {-group.middle('late'):.0f} dB); roomier than {rank:.0f}% of them"
                        if n['late'] <= 0 else f"it is louder after its first 50 ms than in them (+{n['late']:.0f} dB; usual for a {group.name}: "
                                               f"{group.middle('late'):.0f} dB); roomier than {rank:.0f}% of them",
                        'take a drier recording, or drop its tail layer')


def _of_file(s, n, loop, notes=False):
    import numpy as np
    if n['tonal'] > NOTES and n['pitch'] > NOTES and not notes:
        yield _warn('chime-like', f"{n['tonal']:.0%} of it is steady notes, {n['pitch']:.2f} of 1 on one pitch at a time",
                    'fine for a jingle; anything else will sound like a notification: take a sound with noise and movement in it')
    if n['rumble'] > RUMBLE:
        won = 20 * math.log10(max(float(np.abs(s.x).max()), 1e-9) / max(float(np.abs(traits.high_pass(s.x, 35)).max()), 1e-9))
        if won >= HEADROOM:
            yield _warn('inaudible rumble', f"{n['rumble']:.0%} of its energy is under 30 Hz, where few speakers play; without it the rest could be {won:.0f} dB louder",
                        'high-pass it at 35 to 40 Hz, then level it')
    x, rate = s.raw, s.rate
    mono = x.mean(axis=1)
    peak = float(np.abs(x).max())
    tops = max(_flat_tops(x[:, c]) for c in range(x.shape[1]))
    if tops >= FLAT:
        yield _warn('clipped', f'{tops} flat tops at {20 * math.log10(peak):.1f} dBFS', 'take another recording, or a quieter version of it: turning it down does not mend it')
    quarter = [float(q.mean()) for q in np.array_split(mono, 4) if len(q)]
    if min(quarter) > DC and max(quarter) < 2 * min(quarter) or max(quarter) < -DC and min(quarter) > 2 * max(quarter):     # a slow rumble wanders
        yield _warn('DC offset', f'it sits {abs(float(np.median(quarter))):.1%} of full scale off the middle throughout', 'high-pass it at 20 Hz or more')
    loud = np.abs(mono)
    above = np.flatnonzero(loud > loud.max() * 0.00316)
    head = above[0] / rate if len(above) else 0.0
    if loop:
        yield _seam(mono, rate)
        return
    if head > HEAD and not s.file_id:                              # common in libraries, and export --trim takes it off
        yield _warn('silence at the head', f'{head * 1000:.0f} ms before it starts', 'export it with --trim, or start it earlier in the game')
    few = max(2, int(rate * 0.004))
    for where, edge, near in (('start', mono[0], mono[:few]), ('end', mono[-1], mono[-few:])):
        usual = float(np.abs(np.diff(near)).max()) if len(near) > 1 else 0.0
        if abs(edge) > STEP * peak and abs(edge) > 2 * usual:
            yield _warn(f'click at the {where}', f'it {"begins" if where == "start" else "stops"} at {abs(edge) / peak:.0%} of its peak, a jump from silence',
                        'fade in 2 ms (--fade-in 0.002); --loop if it runs round' if where == 'start' else 'fade it out (--fade 0.05 or more)')
            break
    else:
        tail = _rms_db(mono[-int(rate * 0.005):]) - max(_rms_db(part) for part in np.array_split(mono, max(1, int(len(mono) / rate / 0.005))))
        if tail > CUT_DB:
            yield _warn('cut off at the end', f'it still plays {-tail:.0f} dB under its loudest moment when it stops', 'fade it out (--fade), or keep more of the source; --loop if it runs round')


def _rms_db(x):
    return 10 * math.log10(float((x.astype('f8') ** 2).mean()) + 1e-12) if len(x) else -120.0


def _flat_tops(x):
    """Runs of 6 samples and more that stand still near the peak and are reached by a jump: a clipped wave. A slow wave's top is round."""
    import numpy as np
    peak = float(np.abs(x).max())
    if peak < 0.01:
        return 0
    still = np.abs(np.diff(x)) <= max(1e-4 * peak, 2.5 / 32768)
    still &= np.abs(x[1:]) >= 0.9 * peak
    edges = np.flatnonzero(np.diff(np.concatenate([[0], still.view(np.int8), [0]])))
    count = 0
    for a, b in zip(edges[::2], edges[1::2]):                      # samples a..b stand still
        if b - a + 1 >= 6 and float(x[a:b + 1].max() - x[a:b + 1].min()) <= max(2e-4 * peak, 2.5 / 32768):
            before, after = abs(float(x[max(0, a - 3)])), abs(float(x[min(len(x) - 1, b + 3)]))
            count += min(before, after) < abs(float(x[a])) - 3e-3 * peak
    return count


def _seam(x, rate):
    """The end run into the start, against every other moment of the loop."""
    import numpy as np
    block = int(rate * 0.04)
    if len(x) < 12 * block:
        return None
    steps = np.abs(np.diff(x))
    jump, usual = abs(float(x[0] - x[-1])), float(np.quantile(steps, 0.999))
    if jump > 3 * usual and jump > 0.01 * float(np.abs(x).max()):
        return _warn('bad loop seam', f'it jumps by {jump:.3f} from its end to its start, {jump / max(usual, 1e-9):.0f} times its largest usual step: a click each round',
                     'cross-fade the end into the start, or cut both at a crossing of zero')
    blocks = x[:len(x) // block * block].reshape(-1, block)
    last = x[-block:]
    blocks = np.concatenate([blocks[:-1], last[None]])
    power = np.abs(np.fft.rfft(blocks * np.hanning(block), axis=1)) ** 2
    f = np.fft.rfftfreq(block, 1 / rate)
    at = np.searchsorted(f, 60 * 2 ** np.arange(0, 8.5))
    bands = 10 * np.log10(np.stack([power[:, a:max(a + 1, b)].sum(axis=1) for a, b in zip(at, at[1:])], axis=1) + 1e-9 * power.sum(axis=1).max())
    weight = power.sum(axis=0)
    weight = np.array([weight[a:max(a + 1, b)].sum() for a, b in zip(at, at[1:])]) ** 0.3
    change = lambda a, b: float((np.abs(a - b) * weight).sum() / weight.sum())
    inside = np.array([change(a, b) for a, b in zip(bands, bands[1:])])
    here = change(bands[-1], bands[0])
    if here > 1.3 * float(inside.max()) and here > 4:
        level = float(10 * np.log10((power[0].sum() + 1e-12) / (power[-1].sum() + 1e-12)))
        return _warn('bad loop seam', f'from its end to its start it changes by {here:.0f} dB a band ({level:+.0f} dB in all); nowhere inside by more than {inside.max():.0f}',
                     'cross-fade the end into the start (half a second and more)')
    return None


def _unlike(n, others):
    if not others:
        return
    every = lambda key: [o[key] for o in others if o[key] is not None]
    lows, middle = every('boom'), every('bright')
    if n['boom'] < min(lows) - THIN:
        yield _warn('thinner than the references', f"its lows are {n['boom']:+.0f} dB against the rest, theirs {min(lows):+.0f} to {max(lows):+.0f}",
                    'turn up what is under 200 Hz, or add a low layer')
    if n['bright'] < min(middle) - DULL:
        yield _warn('duller than the references', f"its middle is at {2 ** n['bright']:.0f} Hz, theirs at {2 ** min(middle):.0f} to {2 ** max(middle):.0f}",
                    'take a brighter recording, or turn up what is over 2 kHz')
    if n['seconds'] is None:
        return
    long, clear, late = every('seconds'), every('c50'), every('late')
    if long and n['seconds'] > max(long) * LONG:
        yield _warn('much longer than the references', f"{n['seconds']:.2f} s, theirs {min(long):.2f} to {max(long):.2f}", 'fade it out sooner')
    if clear and n['c50'] < min(clear) - ROOMY and n['late'] > max(late) + 3:
        yield _warn('roomier than the references', f"{n['late']:+.0f} dB after its first 50 ms, theirs {min(late):+.0f} to {max(late):+.0f}", 'take a drier recording')


def _sets(sounds):
    """{name: sounds} by the name without its take number."""
    out = {}
    for s in sounds:
        place = os.path.dirname(s.parts[0][0]) if len(s.parts) == 1 else ''
        out.setdefault((place, re.sub(r'[\s_-]*\d+$', '', s.name)), []).append(s)
    return {name: rows for (_, name), rows in out.items()}


def _uneven(rows):
    """Takes of one set follow each other in the game: one must not stand out."""
    import numpy as np
    loud, lows, share = {}, {}, 0.0
    for s in rows:
        n = s.numbers()
        if n is None:
            continue
        x = traits.high_pass(s.x[:int(traits.WHOLE * traits.RATE)])
        loud[s.name] = n['loud'] + 20 * math.log10(max(float(np.abs(x).max()), 1e-9))
        f = np.fft.rfftfreq(traits.fast_length(len(x)), 1 / traits.RATE)
        power = np.abs(np.fft.rfft(x, traits.fast_length(len(x)))) ** 2
        part = float(power[f < 150].sum() / max(float(power.sum()), 1e-20))
        lows[s.name] = 10 * math.log10(part + 1e-6) + loud[s.name]
        share = max(share, part)
    if share < LOWS:
        lows = {}
    for what, values, limit, hint in (('uneven loudness', loud, APART_DB, 'level them to one loudness, not to one peak'),
                                      ('uneven low end', lows, APART_LOWS, 'match what is under 150 Hz, or leave the odd take out')):
        if len(values) > 1 and max(values.values()) - min(values.values()) > limit:
            least, most = min(values, key=values.get), max(values, key=values.get)
            yield _warn(what, f'{values[most] - values[least]:.0f} dB between {most} and {least}', hint)


# The audio model's hint

def pairs(role):
    """((name, what it is, what it must not be), ...) of the first section of rules/pairs.txt that fits the role: the data folder's file first."""
    return next((found for path in config.rules('pairs.txt') for fits, found in _pairs(path) if fits.search(role or '')), ())


@lru_cache
def _pairs(path):
    out = []
    for n, line in enumerate(path.read_text('utf-8').splitlines(), 1):
        line = line.strip()
        if not line or line.startswith('#'):
            continue
        try:
            if line.startswith('['):
                out.append((re.compile(line[1:-1]), []))
                continue
            name, _, both = line.partition(' = ')
            yes, no = both.split(' | ')
            out[-1][1].append((name.strip(), yes.strip(), no.strip()))
        except (ValueError, IndexError, re.error) as e:
            raise SystemExit(f'{path}, line {n}: {e}')
    return out


def _hear(db, out, sounds, group, role, listen):
    """Adds 'heard': {pair: rank in the group} to each sound the model knows."""
    if db is None or group is None:
        return
    from . import ear, embed
    import numpy as np
    vectors = {i: embed.vector(db, embed.MODEL, s.file_id) for i, s in enumerate(sounds) if s.file_id}
    vectors = {i: v for i, v in vectors.items() if v is not None}
    rest = [i for i, s in enumerate(sounds) if i not in vectors and out['sounds'][i]['numbers']]
    if rest and listen:
        vectors.update(zip(rest, hear([sounds[i].x for i in rest])))
    elif rest:
        out['note'] = f'{len(rest)} not heard by the audio model: --listen does it'
    for i, v in vectors.items():
        sounds[i].vector = v
    inside = [v for i in group.rows if (v := embed.vector(db, embed.MODEL, i)) is not None]
    if not vectors or len(inside) < 20:
        return
    inside = np.stack(inside)
    for name, yes, no in pairs(group.name):
        a, b = ear.ask(yes, embed.MODEL), ear.ask(no, embed.MODEL)
        if a is None or b is None:
            return
        lean = np.array(a, np.float32) - np.array(b, np.float32)
        usual = np.sort(inside @ lean)
        for i, v in vectors.items():
            out['sounds'][i].setdefault('heard', {})[name] = round(tags._rank(usual, v @ lean))


def hear(waves):
    """Vectors of these sounds (one channel, 44.1 kHz) from the audio model, on the GPU."""
    import numpy as np
    import soxr

    from . import listen, models
    models.be_modest()
    model = models.PeAv('cuda')
    model.forget_words()
    pieces = [[soxr.resample(x[int(a * traits.RATE):int((a + n) * traits.RATE)], traits.RATE, model.rate).astype(np.float32)
               for a, n in listen.spans(len(x) / traits.RATE)] for x in waves]
    return models.hear(model, pieces)


def _verdicts(db, out, sounds):
    from . import verdicts
    log = verdicts.Log()
    for row, s in zip(out['sounds'], sounds):
        earlier = log.of(s, db)
        if earlier:
            row['verdicts'] = earlier
        near = log.near(s, db, {v['line'] for v in earlier})
        if near:
            row['near'] = near


# Text

def _print(out):
    from . import verdicts
    if out['role']:
        print(f"among {out['group']} sounds: {out['role']}")
        print('100 = more than all of them. good: ' + ', '.join(t for t in tags.TAGS if tags.confidence(t) == 'good') + '; fair: '
              + ', '.join(t for t in tags.TAGS if tags.confidence(t) == 'fair') + '; unproven (don\'t rely on them): the rest')
    for row in out['sounds']:
        print(f"\n{row['name']}" + (f" [{row['id']}]" if row['id'] else '') + f"  {row['seconds']:.2f} s" + (f", peak {row['peak_db']:.1f} dBFS" if 'peak_db' in row else ''))
        if row['tags']:
            for kind in ('good', 'fair', 'unproven'):
                print(f'  {kind:9}' + '  '.join(f'{t} {v} {tags.step(v)}' for t, v in row['tags'].items() if v is not None and tags.confidence(t) == kind))
        for w in row['warnings']:
            print(f"  ! {w['kind']}: {w['evidence']}\n      -> {w['hint']}")
        if not row['warnings']:
            print('  no warnings')
        if 'heard' in row:
            print('  hint only, the audio model\'s rank in the role: ' + ', '.join(f'{k} {v}' for k, v in row['heard'].items()))
        for v in row.get('verdicts', ()):
            print('  the user on ' + verdicts.line(v))
        for v in row.get('near', ()):
            print(f"  {v['like']:.0%} like a sound with a verdict: " + verdicts.line(v))
    for s in out['sets']:
        for w in s['warnings']:
            print(f"\nset {s['name']} ({s['sounds']} takes)\n  ! {w['kind']}: {w['evidence']}\n      -> {w['hint']}")
    if 'note' in out:
        print('\n' + out['note'])
