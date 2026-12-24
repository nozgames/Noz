"""`sounds look`: sounds as one picture, for an agent, who can read a picture and not hear. A row for each sound: a spectrogram (pitch up, time
to the right, darker is louder), its level over time and its spectrum, all rows on one scale, the references' curves in grey behind.
Every sound is drawn from its first moment, at its own peak and without what is under 40 Hz, as tags are measured."""
import math
import os
import re
import tempfile

from . import given, traits

BACK, INK, SOFT, GRID = (252, 252, 251), (11, 11, 11), (82, 81, 78), (225, 224, 217)
OWN, OTHER = (42, 120, 214), (160, 158, 151)
RAMP = ((252, 252, 251), (205, 226, 251), (134, 182, 239), (57, 135, 229), (24, 79, 149), (13, 54, 107), (5, 20, 45))
LOW, HIGH, DEPTH = 40.0, 16000.0, 65.0                 # hertz, hertz, and how many dB the colours span
WIDTH, TALLEST, MOST = 1180, 1200, 8
MARKS = ((100, '100'), (1000, '1k'), (10000, '10k'))


def add_parser(sub, common, as_json):
    c = sub.add_parser('look', parents=[common], help='a picture of how sounds sound: spectrogram, level, spectrum, on one scale',
                       description='Draws one PNG an agent can read: a row for each sound with its spectrogram, level over time and '
                                   '1/3-octave spectrum, all on the same scales, the references\' curves in grey behind, and a few numbers. '
                                   'At most 8 rows. Prints the picture\'s path. `sounds guide` says how to read it.')
    given.add_argument(c)
    c.add_argument('--against', nargs='+', default=[], metavar='SOUND', help='references: drawn behind every sound, then in rows of their own')
    c.add_argument('--seconds', type=float, metavar='S', help='how much time to show (default: the longest sound, 10 s at most)')
    c.add_argument('--variations', action='store_true', help='every take of each library sound\'s set')
    c.add_argument('--out', metavar='FILE.png', help='where to write it (default: a file in the temporary folder)')
    c.set_defaults(run=_run)


def _run(args):
    from .export import needs
    needs()
    db = given.index(args)
    sounds = [given.load(db, t) for t in given.names(db, args.sound, args.variations)]
    others = [given.load(db, t) for t in given.names(db, args.against)]
    if len(sounds) > MOST:
        raise SystemExit(f'{len(sounds)} sounds: at most {MOST} fit one picture')
    out = args.out or os.path.join(tempfile.gettempdir(), 'sounds-look', re.sub(r'[^\w-]+', '_', sounds[0].name)[:60] + '.png')
    picture = draw(sounds, others, args.seconds)
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    picture.save(out)
    print(os.path.abspath(out))
    if len(sounds) + len(others) > MOST:
        print(f'{len(sounds) + len(others) - MOST} references have no row of their own: {MOST} fit')


def _ready(x):
    """From its first moment, 10 s at most, peak 1, without what is under 40 Hz."""
    import numpy as np
    x = np.asarray(x, np.float32)
    x = x[max(0, traits.onset(x) - traits.RATE // 10):][:int((traits.CAP + 0.1) * traits.RATE)]
    x = traits.high_pass(x)
    x = x[max(0, traits.onset(x) - traits.RATE // 200):]
    return x / max(float(np.abs(x).max()), 1e-9)


def level(x, ms=5):
    """dB under its loudest `ms`, every millisecond."""
    import numpy as np
    power = traits.envelope(x if len(x) >= traits.MS else np.pad(x, (0, traits.MS)), ms)
    return 10 * np.log10(power / power.max())


def thirds(x):
    """(centres in Hz, dB under the strongest) of 1/3-octave bands, six steps an octave."""
    import numpy as np
    n = traits.fast_length(max(len(x), 65536))
    power, f = np.concatenate([[0], np.cumsum(np.abs(np.fft.rfft(x, n)) ** 2)]), np.fft.rfftfreq(n, 1 / traits.RATE)
    centres = LOW * 2 ** (np.arange(0, int(6 * math.log2(HIGH / LOW)) + 1) / 6)
    bands = power[np.searchsorted(f, centres * 2 ** (1 / 6))] - power[np.searchsorted(f, centres / 2 ** (1 / 6))]
    return centres, 10 * np.log10(bands / max(bands.max(), 1e-20) + 1e-12)


def spectrogram(x, seconds, width, height):
    """(height, width, 3): power an octave; the lows from a long window, which tells pitches apart, the rest from a short one."""
    import numpy as np
    hop = 64 if seconds < 1.5 else 256
    need = int(seconds * traits.RATE)
    x = np.pad(x[:need], (0, max(0, need - len(x)) + 4096))
    f = LOW * (HIGH / LOW) ** (np.arange(height)[::-1] / (height - 1))
    at = np.arange(width + 1) / width * need / hop
    layers = []
    for size in (1024, 4096):
        power = traits.spectra(x, size, hop)
        edges = np.minimum(at.astype(int), len(power) - 1)
        columns = np.stack([power[a:max(a + 1, b)].mean(axis=0) for a, b in zip(edges[:-1], edges[1:])])
        bins = np.fft.rfftfreq(size, 1 / traits.RATE)
        layers.append(np.stack([np.interp(f, bins, c) for c in columns], axis=1) / size ** 2 * 1024 ** 2)
    short = (1 / (1 + (400 / f) ** 6))[:, None]
    power = (layers[0] * short + layers[1] / 4 * (1 - short)) * f[:, None]
    db = 10 * np.log10(power + 1e-12)
    v = np.clip((db - db.max() + DEPTH) / DEPTH, 0, 1) * (len(RAMP) - 1)
    i = np.minimum(v.astype(int), len(RAMP) - 2)
    ramp, t = np.array(RAMP, float), (v - i)[..., None]
    return (ramp[i] * (1 - t) + ramp[i + 1] * t).astype(np.uint8)


def words(sound):
    """The key numbers of a row."""
    n = sound.numbers()
    if not n:
        return 'silent'
    out = [] if n['seconds'] is None else [f"{n['seconds']:.2f} s", f"rings {n['late']:+.0f} dB"]
    out += [f"middle {2 ** n['bright'] / 1000:.1f} kHz", f"lows {n['boom']:+.0f} dB", f"notes {min(n['tonal'], n['pitch']):.2f}"]
    if n['rumble'] > 0.05:
        out.append(f"{n['rumble']:.0%} under 30 Hz")
    return '   '.join(out)


def _step(seconds):
    return next(s for s in (0.02, 0.05, 0.1, 0.2, 0.5, 1, 2) if seconds / s <= 6)


def draw(sounds, others=(), seconds=None):
    """A PIL picture."""
    import numpy as np
    from PIL import Image, ImageDraw
    small, bold = _font('segoeui.ttf', 14), _font('seguisb.ttf', 16)
    rows = [(s, False) for s in sounds] + [(s, True) for s in others]
    rows = rows[:MOST]
    ready = {id(s): _ready(s.x) for s in (*sounds, *others)}
    levels = {k: level(x) for k, x in ready.items()}
    bands = {k: thirds(x) for k, x in ready.items()}
    if not seconds:
        end = lambda s: float(np.flatnonzero(levels[id(s)] > -50)[-1] + 1) / 1000
        own = max(map(end, sounds))
        seconds = max([own] + [min(end(o), 2 * own) for o in others]) * 1.08
    seconds = min(traits.CAP, max(0.05, seconds))

    if seconds > 1.5:
        levels = {k: level(x, 25) for k, x in ready.items()}                    # or the line is as thick as the sound
    left, top, gap = 40, 70, 58
    height = min(150, (TALLEST - top) // len(rows) - gap)
    spans = ((left, 470), (left + 470 + 46, 330), (left + 470 + 46 + 330 + 46, WIDTH - (left + 470 + 46 + 330 + 46) - 14))
    picture = Image.new('RGB', (WIDTH, top + len(rows) * (height + gap)), BACK)
    d = ImageDraw.Draw(picture)
    d.text((left, 6), 'each sound from its first moment, at its own peak, without what is under 40 Hz; all rows on one scale', SOFT, font=small)
    for (x, _), text in zip(spans, ('spectrogram: Hz, darker is louder', 'level: dB under its loudest moment', 'spectrum: dB under its strongest band')):
        d.text((x, 25), text, SOFT, font=small)
    if others:
        text = 'grey curves: ' + ', '.join(o.name for o in others)
        x = WIDTH - 14 - min(WIDTH // 2 - 60, d.textlength(text, font=small))
        d.text((x, 6), _fit(d, text, WIDTH // 2 - 60, small), SOFT, font=small)

    tick = _step(seconds)
    for r, (sound, other) in enumerate(rows):
        y = top + r * (height + gap)
        numbers = words(sound)
        space = WIDTH - left - 30 - d.textlength(numbers, font=small)
        name = _fit(d, ('reference: ' if other else '') + sound.name, space, bold)
        d.text((left, y - 28), name, SOFT if other else INK, font=bold)
        d.text((left + d.textlength(name, font=bold) + 16, y - 26), numbers, SOFT, font=small)
        (x1, w1), (x2, w2), (x3, w3) = spans
        picture.paste(Image.fromarray(spectrogram(ready[id(sound)], seconds, w1, height)), (x1, y))
        pitch = lambda f: y + (height - 1) * (1 - math.log(f / LOW) / math.log(HIGH / LOW))
        for f, text in MARKS:
            d.line((x1 - 4, pitch(f), x1, pitch(f)), SOFT)
            d.text((x1 - 7, pitch(f)), text, SOFT, font=small, anchor='rm')
        for k in range(int(seconds / tick + 1e-6) + 1):
            for x, w in spans[:2]:
                at = x + w * k * tick / seconds
                if x == x2:
                    d.line((at, y, at, y + height), GRID)
                d.line((at, y + height, at, y + height + 4), SOFT)
                d.text((at, y + height + 5), f'{k * tick:.3g}' + (' s' if k == 0 else ''), SOFT, font=small, anchor='ma')
        for db in (0, -20, -40, -60):
            at = y + (height - 1) * -db / 60
            for x, w in spans[1:]:
                d.line((x, at, x + w, at), GRID)
                d.text((x - 6, at), str(db), SOFT, font=small, anchor='rm')
        across = lambda f: x3 + w3 * math.log(f / LOW) / math.log(HIGH / LOW)
        for f, text in MARKS:
            d.line((across(f), y, across(f), y + height), GRID)
            d.text((across(f), y + height + 5), text, SOFT, font=small, anchor='ma')
        for s in (*(o for o in others if o is not sound), sound):
            colour, wide = (OWN, 2) if s is sound else (OTHER, 1 if len(others) > 2 else 2)
            down = lambda db: y + (height - 1) * min(60.0, -db) / 60
            curve = levels[id(s)][:int(seconds * 1000)]
            points = [(x2 + w2 * i / 1000 / seconds, down(v)) for i, v in enumerate(curve)]
            quiet = next((i for i in range(len(points), 0, -1) if curve[i - 1] > -60), 0)
            if quiet > 1:
                d.line(points[:quiet + 1], colour, wide, joint='curve')
            d.line([(across(f), down(v)) for f, v in zip(*bands[id(s)])], colour, wide, joint='curve')
    return picture


def _fit(d, text, width, font):
    if d.textlength(text, font=font) <= width:
        return text
    while text and d.textlength(text + '…', font=font) > width:
        text = text[:-1]
    return text + '…'


def _font(name, size):
    from PIL import ImageFont
    try:
        return ImageFont.truetype(name, size)
    except OSError:
        return ImageFont.load_default(size)
