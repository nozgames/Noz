"""`sounds measure`: facts measured from the sound itself, for the best file of every sound. Resumable; needs numpy, and soundfile (the
environment, README) for what is not a plain WAV: mp3, ogg, ADPCM.

peak_db        highest sample, dB below full scale
loudness       near LUFS: K-weighted as in ITU BS.1770, gated in 0.4 s blocks, computed from spectra (not a certified meter)
start_s        silence before the sound: the first moment within 40 dB of the peak
attack_s       from the start until the level is within 1 dB of its loudest 5 ms
tail_s         from the loudest moment to the last within 40 dB of the peak
brightness_hz  the spectrum's centre of energy
Files over a minute are measured in eight pieces of 5 s: peak, loudness and brightness only, marked partial."""
import os
import time
from concurrent.futures import ProcessPoolExecutor

from . import store
from .config import long_path

FRAME = 2048
LONG = 60.0
PLAIN = ('pcm', 'float')


def _decode(raw, bits, codec, channels):
    import numpy as np
    width = bits // 8
    raw = raw[:len(raw) // (width * channels) * width * channels]
    if codec == 'float':
        x = np.frombuffer(raw, '<f4' if bits == 32 else '<f8').astype(np.float32)
    elif bits == 8:
        x = (np.frombuffer(raw, np.uint8).astype(np.float32) - 128) / 128
    elif bits == 16:
        x = np.frombuffer(raw, '<i2').astype(np.float32) / 32768
    elif bits == 24:
        b = np.frombuffer(raw, np.uint8).reshape(-1, 3)
        x = np.zeros((len(b), 4), np.uint8)
        x[:, 1:] = b
        x = x.reshape(-1).view('<i4').astype(np.float32) / 2147483648
    elif bits == 32:
        x = np.frombuffer(raw, '<i4').astype(np.float32) / 2147483648
    else:
        raise ValueError(f'{bits} bit {codec}')
    return np.nan_to_num(x.reshape(-1, channels))


def _k_weight(freqs, rate):
    """Power response of the two BS.1770 filters (a shelf of +4 dB above 1.7 kHz, a high pass at 38 Hz)."""
    import numpy as np
    z = np.exp(-2j * np.pi * freqs / rate)

    def biquad(b, a):
        return np.abs((b[0] + b[1] * z + b[2] * z * z) / (1 + a[0] * z + a[1] * z * z)) ** 2
    k, q = np.tan(np.pi * 1681.974450955533 / rate), 0.7071752369554196
    vh = 10 ** (3.999843853973347 / 20)
    vb = vh ** 0.4996667741545416
    a0 = 1 + k / q + k * k
    shelf = biquad(((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0),
                   (2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0))
    k, q = np.tan(np.pi * 38.13547087602444 / rate), 0.5003270373238773
    a0 = 1 + k / q + k * k
    return shelf * biquad((1, -2, 1), (2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0))


def _read_wav(path, at, size, rate, channels, bits, codec):
    """(samples, partial) of a plain WAV."""
    block = channels * bits // 8
    frames = size // block
    partial = frames > LONG * rate
    with open(path, 'rb') as f:
        if partial:
            piece = 5 * rate
            parts = []
            for i in range(8):
                f.seek(at + (frames - piece) * i // 7 * block)
                parts.append(f.read(piece * block))
            raw = b''.join(parts)
        else:
            f.seek(at)
            raw = f.read(frames * block)
    return _decode(raw, bits, codec, channels), partial


def _read_other(path):
    """(samples, rate, partial) of anything libsndfile reads."""
    import numpy as np
    import soundfile
    with soundfile.SoundFile(long_path(path)) as f:
        piece = 5 * f.samplerate
        partial = f.frames > LONG * f.samplerate
        parts = []
        for i in range(8 if partial else 1):
            if partial:
                f.seek((f.frames - piece) * i // 7)
            parts.append(f.read(piece if partial else -1, dtype='float32', always_2d=True))
        return np.nan_to_num(np.concatenate(parts)), f.samplerate, partial


def measure(path, at, size, rate, channels, bits, codec):
    """(peak_db, loudness, start_s, attack_s, tail_s, brightness_hz, partial); None where it means nothing."""
    import numpy as np
    if codec in PLAIN:
        x, partial = _read_wav(path, at, size, rate, channels, bits, codec)
    else:
        x, rate, partial = _read_other(path)
        channels = x.shape[1]
    if not len(x):
        raise ValueError('no samples')
    level = np.abs(x).max(axis=1)
    peak = float(level.max())
    if peak <= 1e-6:
        return -120.0, None, None, None, None, None, partial
    peak_db = 20 * np.log10(peak)

    n = -(-len(x) // FRAME)
    padded = np.zeros((n * FRAME, channels), np.float32)
    padded[:len(x)] = x
    power = np.zeros((n, FRAME // 2 + 1), np.float32)
    for c in range(channels):
        power += np.abs(np.fft.rfft(padded[:, c].reshape(n, FRAME), axis=1)) ** 2
    power[:, 1:-1] *= 2
    freqs = np.fft.rfftfreq(FRAME, 1 / rate)
    weighted = power @ _k_weight(freqs, rate).astype(np.float32) / (FRAME * FRAME)      # mean square of each frame
    per = min(n, max(1, round(0.4 * rate / FRAME)))
    blocks = np.convolve(weighted, np.ones(per) / per, 'valid')
    if len(blocks) == 1:
        blocks = blocks * (n * FRAME / len(x))                                          # the padding is not part of a short sound
    loudness = None
    kept = blocks[blocks > 10 ** ((-70 + 0.691) / 10)]
    if len(kept):
        kept = kept[kept >= kept.mean() / 10]
        loudness = -0.691 + 10 * np.log10(kept.mean())
    total = power[:, 1:].sum(axis=0, dtype=np.float64)
    brightness = (total * freqs[1:]).sum() / max(total.sum(), 1e-20)
    if partial:
        return peak_db, loudness, None, None, None, brightness, True

    above = np.flatnonzero(level >= peak * 0.01)
    start, end = int(above[0]), int(above[-1])
    step = max(1, rate // 1000)
    squares = np.add.reduceat((x * x).sum(axis=1, dtype=np.float64), np.arange(0, len(x), step))
    envelope = np.convolve(squares, np.ones(5))[:len(squares)]                          # energy of the last 5 ms, every ms
    top = int(envelope.argmax())
    reached = int(np.flatnonzero(envelope >= envelope[top] * 0.794)[0])
    return (peak_db, loudness, start / rate, max(0, reached * step - start) / rate, max(0, end - top * step) / rate, brightness, False)


def _one(job):
    file_id, path, *rest = job
    try:
        *values, partial = measure(long_path(path), *rest)
        return (file_id, *(None if v is None else float(v) for v in values), int(partial), None)
    except Exception as e:
        return (file_id, *[None] * 7, f'{type(e).__name__}: {e}')


def _others():
    try:
        import soundfile  # noqa: F401
        return True
    except ImportError:
        return False


def run(db, limit=None, seconds=None, processes=None, say=print):
    root = store.get(db, 'root')
    kinds = "f.codec IN ('pcm', 'float') AND f.data_size > 0"
    if _others():
        kinds = f"({kinds} OR f.codec NOT IN ('pcm', 'float'))"
    todo = [(r['id'], os.path.join(root, r['path']), r['data_at'], r['data_size'], r['rate'], r['channels'], r['bits'], r['codec'])
            for r in db.execute(f"""
                SELECT f.* FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id LEFT JOIN measures m ON m.file_id = f.id
                WHERE m.file_id IS NULL AND {kinds} ORDER BY f.path""")]
    left = len(todo)
    if not _others():
        other = db.execute("""SELECT count(*) FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id LEFT JOIN measures m ON m.file_id = f.id
                              WHERE m.file_id IS NULL AND f.codec NOT IN ('pcm', 'float')""").fetchone()[0]
        if other:
            say(f'{other} FLAC, mp3, ogg or ADPCM sounds are left out: they need soundfile (README, "Setup")')
    todo = todo[:limit]
    say(f'{left} sounds to measure' + (f', {len(todo)} now' if len(todo) < left else ''))
    started, done, failed = time.time(), 0, 0
    batch = 2000
    os.environ.setdefault('OPENBLAS_NUM_THREADS', '1')      # for the workers: there is one for each core already
    with ProcessPoolExecutor(processes or min(12, max(1, (os.cpu_count() or 2) // 2))) as pool:
        for i in range(0, len(todo), batch):           # kept batch by batch: stop it and run it again at any time
            rows = list(pool.map(_one, todo[i:i + batch], chunksize=16))
            with db:
                db.executemany('INSERT OR REPLACE INTO measures VALUES(?,?,?,?,?,?,?,?,?)', rows)
            done += len(rows)
            failed += sum(r[-1] is not None for r in rows)
            spent = time.time() - started
            if i // batch % 5 == 4:
                say(f'  {done} of {len(todo)}, {spent:.0f} s')
            if seconds and spent > seconds:
                break
    say(f'{done} measured ({failed} could not be), {left - done} left, {time.time() - started:.0f} s')
