"""Fingerprints: the same recording known again after `sounds export`: cut, faded, levelled, resampled, its lows or highs turned up or down.
Not after a change of pitch or speed, nor under a louder layer.

Every 10 ms, 16 bits: whether each of 16 pairs of neighbouring bands (200 Hz to 6 kHz) leans more to its upper one than 10 ms before. A gain,
a fade or a filter moves all of it alike, so the bits stay (Haitsma and Kalker's idea). Two prints are slid along each other; the same sound
differs in few bits, another one in about half. Only moments within 35 dB of the loudest count; 3 s from the start are kept."""
import base64
import hashlib

from . import traits

HOP, SIZE, BANDS = 441, 2048, 17
SECONDS = 3.0
LEAST = 8                # loud frames both must share
SAME = 0.10              # share of differing bits: an export of a sound stays well under it, another take of the same thing over it


def key(x):
    """A name for exactly these samples (one channel, 44.1 kHz), in steps of 16 bits."""
    import numpy as np
    return hashlib.sha1(np.round(np.asarray(x, np.float64) * 32767).astype('<i2').tobytes()).hexdigest()[:16]


def _bits(x):
    """(bits (frames, 16), loud (frames))."""
    import numpy as np
    count = max(0, (len(x) - SIZE) // HOP + 1)
    if count < 2:
        return np.zeros((0, BANDS - 1), bool), np.zeros(0, bool)
    frames = np.lib.stride_tricks.sliding_window_view(x, SIZE)[::HOP][:count] * np.hanning(SIZE)
    power = np.abs(np.fft.rfft(frames, axis=1)) ** 2
    edges = np.searchsorted(np.fft.rfftfreq(SIZE, 1 / traits.RATE), np.geomspace(200, 6000, BANDS + 1))
    upto = np.concatenate([np.zeros((count, 1)), np.cumsum(power, axis=1)], axis=1)
    bands = np.log(upto[:, edges[1:]] - upto[:, edges[:-1]] + 1e-12)
    lean = np.diff(bands, axis=1)
    level = np.log10(upto[:, edges[-1]] - upto[:, edges[0]] + 1e-12) * 10
    return np.diff(lean, axis=0) > 0, (level > level.max() - 35)[1:]


def _ready(x):
    import numpy as np
    x = np.asarray(x, np.float32)
    start = max(0, traits.onset(x) - SIZE)
    x = x[start:start + int(SECONDS * traits.RATE)]
    return np.pad(x / max(float(np.abs(x).max()), 1e-9) if len(x) else x, (SIZE // 2, SIZE // 2))


def make(x):
    """The print as text."""
    import numpy as np
    bits, loud = _bits(_ready(x))
    return base64.b64encode(np.packbits(np.concatenate([bits, loud[:, None]], axis=1), axis=None).tobytes()).decode()


def _parse(text):
    import numpy as np
    flat = np.unpackbits(np.frombuffer(base64.b64decode(text), np.uint8))
    rows = flat[:len(flat) // BANDS * BANDS].reshape(-1, BANDS).astype(bool)
    return rows[:, :-1], rows[:, -1]


class Probe:
    """A sound to compare with many prints: its bits at five offsets within a step, as the other's steps fall anywhere."""

    def __init__(self, x):
        ready = _ready(x)
        self.shifts = [_bits(ready[s:]) for s in range(0, HOP, HOP // 5)]

    def difference(self, text):
        """The least share of differing bits over all places where they share enough; 1 where they never do."""
        import numpy as np
        theirs, their_loud = _parse(text)
        best = 1.0
        for mine, my_loud in self.shifts:
            if not my_loud.any() or not their_loud.any():
                continue
            n = traits.fast_length(len(mine) + len(theirs))
            a = np.column_stack([np.where(mine, 1.0, -1.0) * my_loud[:, None], my_loud])       # bits as +1 and -1, 0 in quiet moments
            b = np.column_stack([np.where(theirs, 1.0, -1.0) * their_loud[:, None], their_loud])
            slid = np.fft.irfft(np.fft.rfft(a, n, axis=0) * np.conj(np.fft.rfft(b, n, axis=0)), n, axis=0)
            both = np.round(slid[:, -1])
            enough = both >= max(LEAST, int(0.6 * min(my_loud.sum(), their_loud.sum())))
            if enough.any():
                bits = both[enough] * (BANDS - 1)
                best = min(best, float(((bits - slid[enough, :-1].sum(axis=1)) / 2 / bits).min()))
        return best
