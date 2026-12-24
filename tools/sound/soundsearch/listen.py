"""Reading a sound for an audio model: mono, at the model's rate, in pieces when it is long. Needs soundfile and soxr (the environment).

A sound of up to 30 s is heard whole. A longer one is heard as up to six pieces of 10 s spread evenly from its start to its end, and its
vector is their mean: models are trained on clips of half a minute or less, and most long files here are loops and ambiences that stay the
same. A single event deep in a long recording can fall between the pieces."""
from .config import long_path

WHOLE = 30.0
PIECE = 10.0
PIECES = 6


def spans(seconds):
    """[(start, length)] in seconds of what is heard of a sound this long."""
    if seconds <= WHOLE:
        return [(0.0, seconds)]
    n = min(PIECES, -int(-seconds // PIECE))
    return [((seconds - PIECE) * i / (n - 1), PIECE) for i in range(n)]


def to_mono(x):
    """(samples, channels) -> samples. Channels that cancel each other out (wide stereo effects) would leave silence: then the loudest one."""
    import numpy as np
    if x.shape[1] == 1:
        return x[:, 0]
    mono = x.mean(axis=1)
    power = (x * x).mean(axis=0)
    return mono if (mono * mono).mean() >= 0.02 * power.max() else np.ascontiguousarray(x[:, int(power.argmax())])


def waves(path, rate):
    """The pieces of a sound file as mono float32 arrays at this rate."""
    import numpy as np
    import soundfile
    import soxr
    out = []
    with soundfile.SoundFile(long_path(path)) as f:
        if f.frames <= 0:
            raise ValueError('no samples')
        for start, length in spans(f.frames / f.samplerate):
            f.seek(int(start * f.samplerate))
            x = to_mono(np.nan_to_num(f.read(round(length * f.samplerate), dtype='float32', always_2d=True)))
            if len(x):
                out.append(np.ascontiguousarray(soxr.resample(x, f.samplerate, rate), np.float32))
    if not out:
        raise ValueError('no samples')
    return out
