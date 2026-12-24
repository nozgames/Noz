"""`sounds traits`: raw numbers behind the tags (tags.py), for the best file of every sound but music. Resumable; needs the environment.

Only numbers are kept, never a tag: what is boomy among gunshots is thin among explosions, so a tag is a rank within a group, worked out when
it is asked for. Every number but `rumble` starts from a 40 Hz high-pass (what a small speaker drops; rumble passes for a room's tail
otherwise), one channel, the peak at full scale, from the first moment within 26 dB of the peak, 10 s at most.

rumble      share of the energy under 30 Hz, before the high-pass
seconds     from the start to the last moment within 40 dB of the loudest 5 ms
rise, decay   ms from 15 dB under the loudest 5 ms up to them; from them to the last moment within 20 dB
c50         clarity: energy of the first 50 ms against all after it, dB (a room acoustics measure: low = it rings on)
late        level of 50 to 150 ms against the first 50 ms, dB
tail30      ms from the loudest 5 ms to the last moment within 30 dB
bright      the ear-weighted spectrum's middle, octaves (10 = 1 kHz, 12 = 4 kHz)
boom, thin  40-200 Hz against what is above, dB; how little there is under 400 Hz, dB
warm, harsh 150-500 Hz against 2-16 kHz, dB; the share of 2.5-6 kHz, dB
loud        its loudest 400 ms, ear-weighted, dB under full scale (the peak at full scale)
hit, punch  its loudest 30 ms against those 400 ms, dB; the strongest 30 ms of 60-400 Hz, dB
tonal, pitch  share of the energy in steady spectral lines; how periodic it is (1 = one pure note)
metal       share of steady lines over 1.2 kHz after the hit, dB
A sound over 30 s is measured on 10 s from its middle: the numbers of time (rise, decay, c50, late, tail30, seconds) mean nothing there."""
import math
import os
import time
from concurrent.futures import ProcessPoolExecutor

from . import store
from .config import long_path

RATE = 44100
MS = 44                  # samples a millisecond, near enough
CAP = 10.0               # seconds measured
WHOLE = 30.0             # a longer file gives a piece of its middle
KINDS = ('sfx', 'speech', 'vocal', 'ambience')
NAMES = ('rumble', 'seconds', 'rise', 'decay', 'c50', 'late', 'tail30', 'bright', 'boom', 'thin', 'warm', 'harsh', 'loud', 'hit', 'punch',
         'tonal', 'pitch', 'metal')
OF_TIME = ('seconds', 'rise', 'decay', 'c50', 'late', 'tail30')
VERSION = 1              # raise it when a number changes its meaning: `sounds traits` then measures all again


def read(path):
    """(mono samples at 44.1 kHz, partial): the sound from its file's start, or 10 s of the middle of one over 30 s."""
    import numpy as np
    import soundfile

    from .listen import to_mono
    with soundfile.SoundFile(long_path(path)) as f:
        partial = f.frames > WHOLE * f.samplerate
        if partial:
            f.seek(int((f.frames - CAP * f.samplerate) / 2))
        x = to_mono(np.nan_to_num(f.read(int(CAP * f.samplerate) if partial else -1, dtype='float32', always_2d=True)))
        return at_rate(x, f.samplerate), partial


def at_rate(x, rate):
    import soxr
    return x if rate == RATE else soxr.resample(x, rate, RATE, quality='HQ')


def onset(x):
    """The first sample within 26 dB of the peak."""
    import numpy as np
    a = np.abs(x)
    return int(np.argmax(a >= a.max() * 0.05)) if len(a) else 0


def high_pass(x, hz=40.0):
    """Fourth order, no phase shift."""
    import numpy as np
    n = fast_length(len(x) + RATE // 2)
    spectrum = np.fft.rfft(x, n)
    r = (np.fft.rfftfreq(n, 1 / RATE) / hz) ** 4
    return np.fft.irfft(spectrum * (r / np.sqrt(1 + r * r)), n)[:len(x)].astype(np.float32)


def fast_length(n):
    """The next length an FFT is quick at: 2, 3 or 5 times a power of two."""
    best = 1 << max(0, (n - 1).bit_length())
    for odd in (3, 5):
        k = odd << max(0, ((n + odd - 1) // odd - 1).bit_length())
        if n <= k < best:
            best = k
    return best


def envelope(x, ms=5):
    """Mean square of every millisecond, smoothed over `ms`."""
    import numpy as np
    n = len(x) // MS
    power = (x[:n * MS].astype(np.float64) ** 2).reshape(n, MS).mean(axis=1)
    if ms > 1:
        power = np.convolve(power, np.ones(ms) / ms, 'same')
    return power + 1e-12


def ear_weight(f):
    """Power response near BS.1770's two filters."""
    import numpy as np
    f = np.maximum(f, 1e-3)
    return 1 / (1 + (45 / f) ** 4) * (1 + 1.51 * (f / 1700) ** 4 / (1 + (f / 1700) ** 4))


def _db(v):
    return 10 * math.log10(max(float(v), 1e-12))


def spectra(x, size, hop):
    """Power spectra of frames (Hann), the sound padded by half a frame at its start and a frame at its end."""
    import numpy as np
    x = np.pad(x, (size // 2, size))
    at = np.arange(0, len(x) - size, hop)[:, None] + np.arange(size)
    return np.abs(np.fft.rfft(x[at] * np.hanning(size).astype(np.float32), axis=1)) ** 2


def lines(power, over, size=4096, low=100, high=10000):
    """(frequencies, power of the bins that stand `over` times above the median of their 31 neighbours, power) between low and high."""
    import numpy as np
    f = np.fft.rfftfreq(size, 1 / RATE)
    a, b = np.searchsorted(f, (low, high))
    around = np.lib.stride_tricks.sliding_window_view(power[:, a - 5:b + 15] if a >= 15 else np.pad(power, ((0, 0), (15, 15)), 'edge')[:, a:b + 30],
                                                      31, axis=1)[:, :b - a]
    part = power[:, a:b]
    return f[a:b], np.where(part > over * np.median(around, axis=2), part, 0), part


def periodic(x):
    """How much each 60 ms repeats itself at a pitch of 80 to 2000 Hz, weighted by its energy: 1 = one steady note, under 0.3 = noise."""
    import numpy as np
    n = 2646
    if len(x) < n:
        x = np.pad(x, (0, n - len(x)))
    window = np.hanning(n)
    frames = np.lib.stride_tricks.sliding_window_view(x, n)[::n // 2] * window
    energy = (frames ** 2).sum(axis=1)
    loud = energy > max(1e-9, energy.max() * 1e-5)
    if not loud.any():
        return 0.0
    size = fast_length(2 * n)
    own = np.fft.irfft(np.abs(np.fft.rfft(window, size)) ** 2)[:n]
    repeats = np.fft.irfft(np.abs(np.fft.rfft(frames[loud], size, axis=1)) ** 2, axis=1)[:, :n]
    repeats = (repeats / repeats[:, :1] / (own / own[0] + 1e-3))[:, RATE // 2000:RATE // 80]
    best = [r[np.argmax(r < 0.2):].max() if (r < 0.2).any() else 0.0 for r in repeats]      # past the first peak, at no delay
    return float(np.average(best, weights=energy[loud]))


def measure(x, partial=False):
    """{name: number} of a mono sound at 44.1 kHz; None for a silent one. Numbers that mean nothing are None."""
    import numpy as np
    x = np.asarray(x, np.float32)
    if not len(x) or np.abs(x).max() < 1e-4:
        return None
    x = x[max(0, onset(x) - RATE // 20):][:int((CAP + 0.05) * RATE)]
    n = fast_length(max(len(x), 8192))
    f = np.fft.rfftfreq(n, 1 / RATE)
    power = np.abs(np.fft.rfft(x, n)) ** 2
    out = {'rumble': float(power[(f > 1) & (f < 30)].sum() / max(power[f > 1].sum(), 1e-20))}
    x = high_pass(x)
    x = x[onset(x):]
    peak = float(np.abs(x).max())
    if peak < 1e-5:
        return None
    x = np.pad(x / peak, (0, max(0, RATE // 20 - len(x))))

    one, five = envelope(x, 1), envelope(x, 5)
    level = 10 * np.log10(five / five.max())
    top = int(five.argmax())
    out['seconds'] = float(np.flatnonzero(level > -40)[-1] + 1) / 1000
    quiet = np.flatnonzero(level[:top + 1] < -15)
    out['rise'] = float(top - (quiet[-1] if len(quiet) else 0))
    out['decay'] = float(np.flatnonzero(level[top:] > -20)[-1])
    out['tail30'] = float(np.flatnonzero(level[top:] > -30)[-1])
    first, rest = float(one[:50].sum()), float(one[50:].sum())
    out['c50'] = min(40.0, _db(first / max(rest, 1e-9)))
    out['late'] = max(-60.0, _db(one[50:150].sum() / 100 / (first / 50))) if len(one) > 60 else -60.0

    n = fast_length(max(len(x), 8192))
    f = np.fft.rfftfreq(n, 1 / RATE)
    spectrum = np.fft.rfft(x, n)
    ear = ear_weight(f)
    power = np.abs(spectrum) ** 2 * ear
    upto = np.concatenate([[0], np.cumsum(power)])

    def share(a, b):
        i, j = np.searchsorted(f, (a, b))
        return (upto[j] - upto[i]) / whole + 1e-7
    i, j = np.searchsorted(f, (30, 16000))
    whole = max(upto[j] - upto[i], 1e-20)
    out['bright'] = float((power[i:j] * np.log2(f[i:j])).sum() / whole)
    out['boom'] = _db(share(40, 200) / share(200, 16000))
    out['thin'] = -_db(share(40, 400))
    out['warm'] = _db(share(150, 500) / share(2000, 16000))
    out['harsh'] = _db(share(2500, 6000))
    weighted = envelope(np.fft.irfft(spectrum * np.sqrt(ear), n)[:len(x)], 1)
    sums = np.concatenate([np.zeros(400), np.cumsum(weighted)])
    k = np.arange(400, len(sums))
    body = _db((sums[k] - sums[k - 400]).max() / 400)
    out['loud'] = body
    out['hit'] = _db((sums[k] - sums[k - 30]).max() / 30) - body
    low = envelope(np.fft.irfft(spectrum * np.sqrt(1 / (1 + (60 / np.maximum(f, 1e-3)) ** 8) / (1 + (f / 400) ** 8)), n)[:len(x)], 1)
    out['punch'] = _db(np.convolve(low, np.ones(30) / 30).max())

    sliced = spectra(x, 4096, 2048)
    _, standing, part = lines(sliced, 8)
    out['tonal'] = float(standing.sum() / max(part.sum(), 1e-20))
    out['pitch'] = periodic(x)
    after = x[RATE // 20:RATE * 2 // 5]
    out['metal'] = -50.0
    if len(after) > 2048 and float((after ** 2).sum()) > 1e-9:
        sliced = spectra(after, 4096, 1024)
        f, standing, part = lines(sliced, 10)
        out['metal'] = _db(standing[:, f > 1200].sum() / max(part.sum(), 1e-20) + 1e-5)
    if partial:
        out.update(dict.fromkeys(OF_TIME))
    return out


def _one(job):
    file_id, path = job
    try:
        found = measure(*read(path))
        return (file_id, VERSION, *((found or {}).get(n) for n in NAMES), None if found else 'silent')
    except Exception as e:
        return (file_id, VERSION, *[None] * len(NAMES), f'{type(e).__name__}: {e}')


def missing(db, ids=None):
    """[(file id, full path)] not measured yet: every sound but music, or these."""
    root = store.get(db, 'root')
    rows = db.execute(f"""
        SELECT f.id, f.path FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id LEFT JOIN traits t ON t.file_id = f.id AND t.version = ?
        WHERE t.file_id IS NULL AND f.error IS NULL {'' if ids is not None else f"AND p.kind IN ({','.join('?' * len(KINDS))})"} ORDER BY f.path""",
                      (VERSION, *(() if ids is not None else KINDS)))
    wanted = None if ids is None else set(ids)
    return [(r[0], os.path.join(root, r[1])) for r in rows if wanted is None or r[0] in wanted]


def run(db, ids=None, limit=None, seconds=None, workers=4, say=print):
    """Kept batch by batch: stop it and run it again at any time."""
    from .flac import modest
    todo = missing(db, ids)
    left = len(todo)
    todo = todo[:limit]
    say(f'{left} sounds to measure' + (f', {len(todo)} now' if len(todo) < left else ''))
    if not todo:
        return
    started = said = time.time()
    done = failed = 0
    for name in ('OPENBLAS_NUM_THREADS', 'OMP_NUM_THREADS'):
        os.environ.setdefault(name, '1')
    with ProcessPoolExecutor(max(1, min(4, workers)), initializer=modest, initargs=(True,)) as pool:
        for i in range(0, len(todo), 400):
            rows = list(pool.map(_one, todo[i:i + 400], chunksize=8))
            with db:
                db.executemany(f"INSERT OR REPLACE INTO traits(file_id, version, {', '.join(NAMES)}, error) VALUES({','.join('?' * (len(NAMES) + 3))})",
                               rows)
            done += len(rows)
            failed += sum(r[-1] is not None and r[-1] != 'silent' for r in rows)
            spent = time.time() - started
            if time.time() - said > 60:
                said = time.time()
                say(f'  {done} of {len(todo)}, {done / spent:.0f} a second, about {spent / done * (len(todo) - done) / 60:.0f} min to go')
            if seconds and spent > seconds:
                break
    say(f'{done} measured ({failed} could not be), {left - done} left, {time.time() - started:.0f} s')
