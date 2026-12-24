"""`sounds verify`: an independent check that every file of the old library is in the new one, before the old one is deleted.

Every file under the old root falls in exactly one group:
    a  converted    its FLAC is there and decodes to the source: equal samples for integer PCM, within half a 24-bit step for float (scaled
                    as the run scaled), within half a 16-bit step for a lossy source decoded by the same decoder; rate, channels, frames
    b  copied       a byte-identical copy is there (both hashed)
    c  dropped      another form of a sound whose kept file passed a or b; the two are compared: decoded lengths (flagged past 50 ms, or
                    past 1% for a sound over 5 s; silence at the ends does not count) and a quick listen (mono at 8 kHz: a waveform
                    correlation under 0.7, or under 0.9 with loudness envelopes under 0.9, is another sound)
    d  junk         a kind of file left out on purpose (Unity .meta, peak caches, Sononym's cache, Mac and Windows folder metadata)
    e  unaccounted  anything else

The old library's WAVs are read by this module's own RIFF reader, not by read.py or flac.py, so a mistake there is not repeated here.
Resumable: what was checked and found good is kept in verify-state.db with both files' size and time, and not checked again while they
stay the same. --fix makes the safety copies: a flagged dropped form converted beside its kept file as '<name> (alt).flac' (and added to the
index), an unaccounted file copied to Unsorted/From old library/<its old path>, a failed a or b redone from its source; then checks again."""
import hashlib
import json
import os
import shutil
import sqlite3
import struct
import time
from collections import Counter, defaultdict
from concurrent.futures import FIRST_COMPLETED, ProcessPoolExecutor, wait

from . import flac, read, store
from .config import long_path

BLOCK = 1 << 18
MAX_WORKERS = 4
FROM_OLD = os.path.join('Unsorted', 'From old library')
OS_JUNK = {'.ds_store': 'macOS folder view settings (.DS_Store)', 'thumbs.db': "Windows' thumbnail cache (Thumbs.db)",
           'desktop.ini': "Windows' folder view settings (desktop.ini)"}
APPLEDOUBLE = "macOS resource forks and Finder info of zipped files (__MACOSX, ._*)"
SIMILAR_RATE = 8000
AUDIBLE = 50                # dB under a file's own peak: quieter than this at its ends is silence, for comparing lengths
SILENT = -90                # dBFS: a file whose peak is under this is silence
LAG = 0.5                   # seconds two forms of a sound may be shifted by
WAVE_SAME = 0.7             # waveform correlation under this: another sound, whatever the envelope (another take, a mono design)
WAVE_CLOSE = 0.9            # under this (an mp3's smeared phase can be), the loudness envelopes must correlate ENVELOPE_SAME
ENVELOPE_SAME = 0.9
LENGTH_SHORT = 5.0
LENGTH_SLACK = 0.05         # seconds, for a sound up to 5 s
LENGTH_SHARE = 0.01         # of the length, for a longer one


# The old library's WAVs, read here without read.py

def wav_format(path):
    """{'tag', 'channels', 'rate', 'block', 'bits', 'data_at', 'data_size'} of a RIFF/RF64 WAVE: the first data chunk, cut to the file."""
    with open(path, 'rb') as f:
        size = os.fstat(f.fileno()).st_size
        head = f.read(12)
        if head[:4] not in (b'RIFF', b'RF64') or head[8:12] != b'WAVE':
            raise ValueError('not a WAVE file')
        big, fmt, data, at = None, None, None, 12
        while at + 8 <= size:
            f.seek(at)
            name, n = struct.unpack('<4sI', f.read(8))
            if name == b'ds64':
                big = struct.unpack('<QQQ', f.read(24))[1]
            elif name == b'fmt ' and fmt is None:
                fmt = f.read(n)
            elif name == b'data' and data is None:
                if n == 0xFFFFFFFF and big is not None:
                    n = big
                n = min(n, size - at - 8)
                data = (at + 8, n)
            at += 8 + n + (n & 1)
    if fmt is None or len(fmt) < 16 or data is None:
        raise ValueError('no fmt or no data chunk')
    tag, channels, rate, _, block, bits = struct.unpack('<HHIIHH', fmt[:16])
    if tag == 0xFFFE and len(fmt) >= 26:
        tag = struct.unpack('<H', fmt[24:26])[0]
    if not channels or not block or block % channels:
        raise ValueError(f'odd format: {channels} channels, {block} bytes a frame')
    return {'tag': tag, 'channels': channels, 'rate': rate, 'block': block, 'bits': bits, 'data_at': data[0], 'data_size': data[1]}


def wav_blocks(path, w):
    """The samples, BLOCK frames at a time: integer PCM as int32 high-aligned by its container, float as float64."""
    import numpy as np
    channels, block = w['channels'], w['block']
    width = block // channels
    frames = w['data_size'] // block
    with open(path, 'rb') as f:
        f.seek(w['data_at'])
        done = 0
        while done < frames:
            n = min(BLOCK, frames - done)
            raw = f.read(n * block)
            n = len(raw) // block
            if not n:
                break
            raw = raw[:n * block]
            if w['tag'] == 3:
                x = np.frombuffer(raw, '<f4' if width == 4 else '<f8').astype(np.float64)
            elif width == 1:
                x = (np.frombuffer(raw, np.uint8).astype(np.int32) - 128) << 24
            elif width == 2:
                x = np.frombuffer(raw, '<i2').astype(np.int32) << 16
            elif width == 3:
                b = np.frombuffer(raw, np.uint8).reshape(-1, 3)
                q = np.zeros((len(b), 4), np.uint8)
                q[:, 1:] = b
                x = q.reshape(-1).view('<i4')
            elif width == 4:
                x = np.frombuffer(raw, '<i4').astype(np.int32)
            else:
                raise ValueError(f'{width} bytes a sample')
            yield x.reshape(-1, channels)
            done += n


def decoded_blocks(path):
    """A file decoded by libsndfile (the run's decoder for lossy sources), as float64 blocks."""
    import soundfile
    with soundfile.SoundFile(long_path(path)) as f:
        while True:
            x = f.read(BLOCK, dtype='float64', always_2d=True)
            if not len(x):
                break
            yield x


def _clean(x):
    import numpy as np
    return np.nan_to_num(x, nan=0.0, posinf=0.0, neginf=0.0)


def _scale(peak, bits):
    full = (2 ** (bits - 1) - 1) / 2 ** (bits - 1)
    return 1.0 if peak <= full else full / peak


# The checks (run in worker processes)

def check_converted(src, dst, action):
    """a: the FLAC decodes to the source. {'ok', 'why', 'frames', 'rate', 'channels', 'scale'}."""
    import numpy as np
    import soundfile
    out = {'ok': False}
    if not os.path.exists(dst):
        return {**out, 'why': 'missing'}
    try:
        f = soundfile.SoundFile(dst)
    except Exception as e:
        return {**out, 'why': f'the FLAC does not open: {type(e).__name__}: {e}'}
    with f:
        if f.format != 'FLAC':
            return {**out, 'why': f'not a FLAC: {f.format}'}
        if action in ('flac', 'float'):
            w = wav_format(src)
            rate, channels, frames = w['rate'], w['channels'], w['data_size'] // w['block']
            if action == 'flac':
                if w['tag'] != 1:
                    return {**out, 'why': f'format tag {w["tag"]} is not integer PCM'}
                width = w['block'] // w['channels']
                want = {1: 'PCM_S8', 2: 'PCM_16', 3: 'PCM_24'}.get(width) or ('PCM_24' if width == 4 and w['bits'] <= 24 else None)
                if want is None:
                    return {**out, 'why': f'{w["bits"]}-bit samples in {width}-byte containers: FLAC holds none such as they are'}
                scale, step = None, None
                source = wav_blocks(src, w)
            else:
                if w['tag'] != 3:
                    return {**out, 'why': f'format tag {w["tag"]} is not float'}
                want, bits = 'PCM_24', 24
                peak = max((float(np.abs(_clean(x)).max()) for x in wav_blocks(src, w) if len(x)), default=0.0)
                scale = _scale(peak, bits)
                source = wav_blocks(src, w)
        else:
            frames = 0
            for x in decoded_blocks(src):
                frames += len(x)
            with soundfile.SoundFile(src) as s:
                rate, channels = s.samplerate, s.channels
            want, bits = 'PCM_16', 16
            peak = max((float(np.abs(_clean(x)).max()) for x in decoded_blocks(src) if len(x)), default=0.0)
            scale = _scale(peak, bits)
            source = decoded_blocks(src)
        out.update(frames=frames, rate=rate, channels=channels, scale=scale)
        if (f.samplerate, f.channels) != (rate, channels):
            return {**out, 'why': f'the FLAC is {f.samplerate} Hz {f.channels} ch, the source {rate} Hz {channels} ch'}
        if f.subtype != want:
            return {**out, 'why': f'the FLAC is {f.subtype}, expected {want}'}
        if f.frames != frames:
            return {**out, 'why': f'the FLAC has {f.frames} frames, the source {frames}'}
        at = 0
        for x in source:
            y = f.read(len(x), dtype='int32', always_2d=True)
            if y.shape != x.shape:
                return {**out, 'why': f'the FLAC ends early, at frame {at + len(y)}'}
            if scale is None:
                if not np.array_equal(x, y):
                    first = int(np.argwhere((x != y).any(axis=1))[0][0])
                    return {**out, 'why': f'samples differ from frame {at + first}'}
            else:
                top = 2 ** (bits - 1)
                err = np.abs((y >> (32 - bits)).astype(np.float64) - _clean(x) * (scale * top))
                if err.max() > 0.5 + 1e-6:
                    first = int(np.argwhere(err.max(axis=1) > 0.5 + 1e-6)[0][0])
                    return {**out, 'why': f'samples off by {err.max():.2f} steps of {bits} bits from frame {at + first}'}
            at += len(x)
        if len(f.read(1, dtype='int32')):
            return {**out, 'why': 'the FLAC is longer than the source'}
    out['ok'] = True
    return out


def file_hash(path):
    h = hashlib.blake2b(digest_size=32)
    with open(path, 'rb') as f:
        while True:
            b = f.read(1 << 22)
            if not b:
                return h.hexdigest()
            h.update(b)


def check_copy(src, dst):
    """b: a byte-identical copy."""
    if not os.path.exists(dst):
        return {'ok': False, 'why': 'missing'}
    if os.path.getsize(src) != os.path.getsize(dst):
        return {'ok': False, 'why': f'{os.path.getsize(dst)} bytes, the source {os.path.getsize(src)}'}
    a, b = file_hash(src), file_hash(dst)
    return {'ok': a == b, 'hash': a, 'why': '' if a == b else 'the bytes differ'}


def _mono_blocks(path):
    """(rate, exact frames or None) first, then the sound as mono float32 blocks. libsndfile reads it; a WAV it will not open is read
    by wav_format. An mp3's or ogg's frames are counted by decoding (an mp3's header can be off)."""
    import numpy as np
    import soundfile
    try:
        f = soundfile.SoundFile(long_path(path))
    except soundfile.LibsndfileError:
        f = None
    if f is not None:
        with f:
            yield f.samplerate, f.frames if f.format in ('WAV', 'WAVEX', 'RF64', 'FLAC') else None
            while True:
                x = f.read(BLOCK, dtype='float32', always_2d=True)
                if not len(x):
                    break
                yield _clean(x).mean(axis=1, dtype=np.float32)
        return
    w = wav_format(path)
    if w['tag'] not in (1, 3):
        raise ValueError(f'format tag {w["tag"]}: libsndfile does not open it')
    yield w['rate'], w['data_size'] // w['block']
    for x in wav_blocks(path, w):
        x = _clean(x.astype(np.float64) / (1.0 if w['tag'] == 3 else 2 ** 31))
        yield x.mean(axis=1).astype(np.float32)


def _scan(path, keep=60.0):
    """{'frames', 'rate', 'span', 'mono'}: span is (first, last) second within AUDIBLE dB of the file's own peak (None for silence),
    from the peaks of 10 ms pieces; mono is the whole sound when it is no longer than keep seconds."""
    import numpy as np
    blocks = _mono_blocks(path)
    rate, frames = next(blocks)
    hop = max(1, rate // 100)
    peaks, kept, carry, count = [], [], np.zeros(0, np.float32), 0
    for x in blocks:
        count += len(x)
        if kept is not None:
            kept.append(x)
            if count > keep * rate:
                kept = None
        x = np.concatenate([carry, x])
        n = len(x) // hop * hop
        if n:
            peaks.append(np.abs(x[:n]).reshape(-1, hop).max(axis=1))
        carry = x[n:]
    if len(carry):
        peaks.append(np.abs(carry).max(keepdims=True))
    p = np.concatenate(peaks) if peaks else np.zeros(0, np.float32)
    span = None
    if len(p) and p.max() > 10 ** (SILENT / 20):
        loud = np.flatnonzero(p >= p.max() * 10 ** (-AUDIBLE / 20))
        span = (loud[0] * hop / rate, min(count, (loud[-1] + 1) * hop) / rate)
    return {'frames': count, 'header_frames': frames, 'rate': rate, 'span': span,
            'mono': np.concatenate(kept) if kept else (np.zeros(0, np.float32) if kept is not None else None)}


def _resampled(x, rate):
    import numpy as np
    import soxr
    return np.ascontiguousarray(soxr.resample(x, rate, SIMILAR_RATE), np.float32) if len(x) else x


def _windows(path, spans):
    """The mono pieces of a sound at these (start, length) seconds, each at SIMILAR_RATE; read through once."""
    import numpy as np
    import soxr
    blocks = _mono_blocks(path)
    rate, _ = next(blocks)
    want = [(int(s * rate), int((s + n) * rate)) for s, n in spans]
    parts = [[] for _ in want]
    at = 0
    end = max(b for _, b in want) if want else 0
    for x in blocks:
        for k, (a, b) in enumerate(want):
            lo, hi = max(a, at), min(b, at + len(x))
            if lo < hi:
                parts[k].append(x[lo - at:hi - at])
        at += len(x)
        if at >= end:
            break
    blocks.close()
    out = []
    for p in parts:
        x = np.concatenate(p) if p else np.zeros(0, np.float32)
        out.append(np.ascontiguousarray(soxr.resample(x, rate, SIMILAR_RATE), np.float32) if len(x) else x)
    return out


def _spans(seconds):
    if seconds <= 60:
        return [(0.0, seconds)]
    return [(0.0, 20.0), (seconds / 2 - 10, 20.0), (seconds - 20, 20.0)]


def similarity(a, b):
    """(waveform correlation, envelope correlation) of two mono 8 kHz pieces, at the best shift within LAG seconds."""
    import numpy as np
    ea, eb = float(np.dot(a, a)), float(np.dot(b, b))
    quiet = 1e-10 * SIMILAR_RATE
    if ea < quiet * len(a) / SIMILAR_RATE + 1e-12 or eb < quiet * len(b) / SIMILAR_RATE + 1e-12:
        both = (ea < 1e-6 * max(len(a), 1)) == (eb < 1e-6 * max(len(b), 1))
        return (1.0, 1.0) if both else (0.0, 0.0)
    n = 1 << int(np.ceil(np.log2(len(a) + len(b))))
    c = np.fft.irfft(np.fft.rfft(a, n) * np.conj(np.fft.rfft(b, n)), n)
    lag_max = int(LAG * SIMILAR_RATE)
    lags = np.concatenate([np.arange(0, min(lag_max, len(a)) + 1), np.arange(-min(lag_max, len(b)), 0)])
    values = c[lags % n]
    best = int(np.argmax(np.abs(values)))
    wave = float(abs(values[best]) / np.sqrt(ea * eb))
    lag = int(lags[best])                                  # a[i + lag] lines up with b[i]
    if lag >= 0:
        a2, b2 = a[lag:], b
    else:
        a2, b2 = a, b[-lag:]
    m = min(len(a2), len(b2))
    hop = SIMILAR_RATE // 50
    frames = m // hop
    if frames < 3:
        return wave, wave
    da = _envelope(a2[:frames * hop], hop)
    db = _envelope(b2[:frames * hop], hop)
    if da.std() < 1e-6 or db.std() < 1e-6:                # a steady level says nothing: the waveform decides
        return wave, wave if da.std() < 1e-6 and db.std() < 1e-6 else 0.0
    return wave, float(np.corrcoef(da, db)[0, 1])


def _envelope(x, hop):
    import numpy as np
    rms = np.sqrt((x.reshape(-1, hop).astype(np.float64) ** 2).mean(axis=1))
    db = 20 * np.log10(np.maximum(rms, 1e-9))
    return np.maximum(db, db.max() - 60)


def length_slack(seconds):
    return LENGTH_SLACK if seconds <= LENGTH_SHORT else LENGTH_SHARE * seconds


def check_dropped(src, kept):
    """c: the dropped form against the kept file: lengths and a quick listen. {'ok', 'flag', 'why', 'len', 'kept_len', 'wave', 'envelope'}.
    Lengths that differ by silence alone (an mp3's encoder delay and padding) are not flagged: the spans from the first to the last
    audible moment are compared, as well as the whole lengths."""
    if not os.path.exists(kept):
        return {'ok': False, 'flag': False, 'why': 'its kept file is missing'}
    try:
        A = _scan(src)
    except Exception as e:
        return {'ok': True, 'flag': True, 'why': f'the dropped form does not decode: {type(e).__name__}: {e}'}
    B = _scan(kept)
    la, lb = A['frames'] / A['rate'], B['frames'] / B['rate']
    sa = A['span'][1] - A['span'][0] if A['span'] else 0.0
    sb = B['span'][1] - B['span'][0] if B['span'] else 0.0
    out = {'ok': True, 'flag': False, 'len': round(la, 4), 'kept_len': round(lb, 4), 'sounding': round(sa, 3), 'kept_sounding': round(sb, 3),
           'rate': A['rate'], 'kept_rate': B['rate']}
    reasons = []
    if abs(la - lb) > length_slack(max(la, lb)):
        if abs(sa - sb) > length_slack(max(sa, sb)):
            reasons.append(f'lengths differ by {abs(la - lb) * 1000:.0f} ms ({la:.3f} s, kept {lb:.3f} s; '
                           f'sounding {sa:.3f} s, kept {sb:.3f} s)')
        else:
            out['padding'] = round(la - lb, 4)          # longer or shorter by silence only
    if (A['span'] is None) != (B['span'] is None):
        reasons.append('one of the two is silent')
    starts = [one['span'][0] if one['span'] else 0.0 for one in (A, B)]      # compared from each one's first audible moment
    spans = _spans(min(la - starts[0], lb - starts[1]))
    pieces = []
    for one, path, at in ((A, src, starts[0]), (B, kept, starts[1])):
        if one['mono'] is not None:
            pieces.append([_resampled(one['mono'][int((at + s0) * one['rate']):int((at + s0 + n) * one['rate'])], one['rate'])
                           for s0, n in spans])
        else:
            pieces.append(_windows(path, [(at + s0, n) for s0, n in spans]))
    waves, envelopes = [], []
    for x, y in zip(*pieces):
        if len(x) and len(y):
            w, e = similarity(x, y)
            waves.append(w)
            envelopes.append(e)
    out['wave'] = round(min(waves), 3) if waves else None
    out['envelope'] = round(min(envelopes), 3) if envelopes else None
    if waves and (min(waves) < WAVE_SAME or min(waves) < WAVE_CLOSE and min(envelopes) < ENVELOPE_SAME):
        reasons.append(f'sounds different (waveform {min(waves):.2f}, envelope {min(envelopes):.2f})')
    if reasons:
        out['flag'], out['why'] = True, '; '.join(reasons)
    return out


def check_alt(src, alt, action):
    """A safety copy of a flagged form: a conversion is checked as in a, a copy as in b."""
    if os.path.splitext(alt)[1].lower() == '.flac' and action in ('flac', 'float', 'lossy'):
        return check_converted(src, alt, action)
    return check_copy(src, alt)


def run_one(kind, args):
    try:
        return {'check_converted': check_converted, 'check_copy': check_copy, 'check_dropped': check_dropped,
                'check_alt': check_alt}[kind](*args)
    except Exception as e:
        return {'ok': False, 'flag': True, 'why': f'{type(e).__name__}: {e}', 'error': True}


# Accounting

def walk(root):
    """{relative path: (size, mtime_ns)} of every file under root."""
    base = long_path(root)
    cut = len(base.rstrip('\\/')) + 1
    out, stack = {}, [base]
    while stack:
        folder = stack.pop()
        for e in os.scandir(folder):
            if e.is_dir(follow_symlinks=False):
                stack.append(e.path)
            else:
                s = e.stat(follow_symlinks=False)
                out[e.path[cut:]] = (s.st_size, s.st_mtime_ns)
    return out


def junk_kind(path):
    """The kind of OS metadata a path is (never a plan item), or None."""
    parts = path.split(os.sep)
    name = parts[-1].lower()
    if '__MACOSX' in parts[:-1] or name.startswith('._'):
        return APPLEDOUBLE
    return OS_JUNK.get(name)


def final_kept(item, by_src):
    """The file a dropped form was finally dropped for: the plan can drop a form for a file that a later step dropped too."""
    seen, kept = set(), item['kept']
    while kept in by_src and by_src[kept]['action'] == 'dropped' and kept not in seen:
        seen.add(kept)
        kept = by_src[kept]['kept']
    return kept


def classify(source_files, plan_items, done):
    """[{'src', 'group', 'action', 'dst', 'kept', 'kind', 'size'}] for every file of the old library."""
    by_src = {i['src']: i for i in plan_items}
    dst_of = {src: row[0] for src, row in done.items()}
    out = []
    for path, (size, _) in source_files.items():
        i = by_src.get(path)
        r = {'src': path, 'size': size}
        if i is None:
            kind = junk_kind(path)
            r.update(group='d', kind=kind) if kind else r.update(group='e')
        elif i['action'] == 'skipped':
            if i.get('kept'):                           # the same bytes as another file that is copied: that copy is its copy
                r.update(group='b', action='copy', dst=dst_of.get(i['kept']), twin=i['kept'])
            else:
                r.update(group='d', kind=i['why'])
        elif i['action'] == 'dropped':
            kept = final_kept(i, by_src)
            r.update(group='c', kept=kept, dst=dst_of.get(kept), codec=i.get('codec'))
            if kept != i['kept']:
                r['via'] = i['kept']
        else:
            d = done.get(path)
            if d is None or d[1] not in ('ok', 'copied'):
                r.update(group='a' if i['action'] in ('flac', 'float', 'lossy') else 'b', action=i['action'], dst=None,
                         why='the run did not finish it')
            elif d[1] == 'copied' or i['action'] == 'copy' or os.path.splitext(d[0])[1].lower() != '.flac':
                r.update(group='b', action='copy', dst=d[0])
            else:
                r.update(group='a', action=i['action'], dst=d[0])
        out.append(r)
    return out


# The state

def _state(path):
    db = sqlite3.connect(path)
    db.execute('PRAGMA journal_mode=WAL')
    db.execute('CREATE TABLE IF NOT EXISTS checked(src TEXT PRIMARY KEY, grp TEXT, ok INTEGER, flag INTEGER, why TEXT, detail TEXT,'
               ' fingerprint TEXT, at REAL)')
    db.execute('CREATE TABLE IF NOT EXISTS alts(src TEXT PRIMARY KEY, dst TEXT, action TEXT, status TEXT, why TEXT, ok INTEGER,'
               ' fingerprint TEXT, file_id INTEGER, at REAL)')
    db.execute('CREATE TABLE IF NOT EXISTS strays(src TEXT PRIMARY KEY, dst TEXT, ok INTEGER, why TEXT, at REAL)')
    db.execute('CREATE TABLE IF NOT EXISTS redone(src TEXT PRIMARY KEY, dst TEXT, status TEXT, why TEXT, at REAL)')
    return db


def _fingerprint(*paths):
    parts = []
    for p in paths:
        try:
            s = os.stat(p)
            parts.append(f'{s.st_size}:{s.st_mtime_ns}')
        except OSError:
            parts.append('-')
    return '|'.join(parts)


def _task(r, source_root, target_root):
    src = long_path(os.path.join(source_root, r['src']))
    dst = long_path(os.path.join(target_root, r['dst'])) if r.get('dst') else None
    if r['group'] == 'a':
        return 'check_converted', (src, dst or '', r['action']), (src, dst)
    if r['group'] == 'b':
        return 'check_copy', (src, dst or ''), (src, dst)
    return 'check_dropped', (src, dst or ''), (src, dst)


# The command

def verify(db_file, plan_path, flac_state_path, state_path, log_path, report_path, source_root, target_root, workers=None, fix=False,
           say=print, limit=None):
    """Checks (and with fix, makes the safety copies, then checks again); writes the report. Returns the report's totals."""
    flac.modest()
    workers = max(1, min(MAX_WORKERS, workers or MAX_WORKERS))
    log = open(log_path, 'a', encoding='utf-8')

    def note(text):
        line = f'{time.strftime("%Y-%m-%d %H:%M:%S")} {text}'
        log.write(line + '\n')
        log.flush()
        say(line)
    started = time.time()
    plan = flac.read_plan(plan_path)['items']
    fstate = sqlite3.connect(f'file:{flac_state_path}?mode=ro', uri=True)
    done, notes = {}, Counter()
    for src, dst, status, why in fstate.execute('SELECT src, dst, status, note FROM done'):
        done[src] = (dst, status)
        for part in filter(None, (why or '').split('; ')):
            notes[_note_kind(part)] += 1
    fstate.close()
    state = _state(state_path)
    try:
        rows = _check(note, state, plan, done, source_root, target_root, workers, limit)
        if fix:
            changed = _fix(note, state, rows, plan, done, db_file, source_root, target_root)
            if changed:
                rows = _check(note, state, plan, done, source_root, target_root, workers, limit)
        _check_alts(note, state, source_root, target_root, workers)
        totals = report(state, rows, source_root, target_root, report_path, time.time() - started, notes)
        note(f'report: {report_path}; {json.dumps(totals["problems"])}')
        return totals
    finally:
        state.close()
        log.close()


def _check(note, state, plan, done, source_root, target_root, workers, limit=None):
    note(f'walking {source_root}')
    files = walk(source_root)
    rows = classify(files, plan, done)
    have = {r[0]: r for r in state.execute('SELECT src, ok, flag, fingerprint FROM checked')}
    todo = []
    for r in rows:
        if r['group'] not in ('a', 'b', 'c'):
            continue
        kind, args, paths = _task(r, source_root, target_root)
        fp = _fingerprint(*[p for p in paths if p])
        h = have.get(r['src'])
        if h and h[1] and h[3] == fp:
            continue
        todo.append((r, kind, args, fp))
    todo.sort(key=lambda t: -(t[0]['size'] or 0))
    if limit:
        todo = todo[:limit]
    total = sum(t[0]['size'] or 0 for t in todo)
    note(f'{len(files)} files in {source_root}: {dict(Counter(r["group"] for r in rows))}; {len(todo)} to check ({total / 1e9:.1f} GB), '
         f'the rest checked before; {workers} processes in the background')
    if not todo:
        return rows
    began, last, done_bytes, counts = time.time(), time.time(), 0, Counter()
    with ProcessPoolExecutor(workers, initializer=flac.modest) as pool:
        pending, queue = {}, iter(todo)

        def submit():
            for t in queue:
                pending[pool.submit(run_one, t[1], t[2])] = t
                if len(pending) >= 4 * workers + 8:
                    return
        submit()
        while pending:
            finished, _ = wait(pending, return_when=FIRST_COMPLETED)
            for fut in finished:
                r, kind, args, fp = pending.pop(fut)
                try:
                    res = fut.result()
                except Exception as e:
                    res = {'ok': False, 'flag': True, 'why': f'{type(e).__name__}: {e}', 'error': True}
                ok = bool(res.get('ok'))
                state.execute('INSERT OR REPLACE INTO checked VALUES(?,?,?,?,?,?,?,?)',
                              (r['src'], r['group'], int(ok), int(bool(res.get('flag'))), res.get('why') or '',
                               json.dumps({k: v for k, v in res.items() if k not in ('ok', 'flag', 'why')}), fp if ok else '', time.time()))
                counts[f"{r['group']} {'flagged' if res.get('flag') else 'ok' if ok else 'failed'}"] += 1
                done_bytes += r['size'] or 0
                if not ok or res.get('flag'):
                    note(f"{r['group']} {'flagged' if ok else 'FAILED'}: {r['src']}: {res.get('why')}")
            state.commit()
            submit()
            if time.time() - last > 30 or not pending:
                last = time.time()
                spent = last - began
                left = (total - done_bytes) * spent / done_bytes if done_bytes else 0
                note(f'{sum(counts.values())} of {len(todo)} files, {done_bytes / 1e9:.1f} of {total / 1e9:.1f} GB; {dict(sorted(counts.items()))}; '
                     f'{spent / 60:.0f} min, about {left / 60:.0f} min to go')
    return rows


def _check_alts(note, state, source_root, target_root, workers):
    """Each safety copy of a flagged form is checked against its source (and again whenever it changed)."""
    alts = state.execute('SELECT src, dst, action, ok, fingerprint FROM alts WHERE dst IS NOT NULL').fetchall()
    todo = []
    for src, dst, action, ok, fp in alts:
        s, d = long_path(os.path.join(source_root, src)), long_path(os.path.join(target_root, dst))
        now = _fingerprint(s, d)
        if not (ok and fp == now):
            todo.append((src, s, d, action, now))
    if not todo:
        return
    note(f'checking {len(todo)} safety copies of flagged forms')
    with ProcessPoolExecutor(workers, initializer=flac.modest) as pool:
        futures = {pool.submit(run_one, 'check_alt', (s, d, action)): (src, now) for src, s, d, action, now in todo}
        for fut in futures:
            src, now = futures[fut]
            res = fut.result()
            state.execute('UPDATE alts SET ok=?, why=?, fingerprint=? WHERE src=?',
                          (int(bool(res.get('ok'))), res.get('why') or '', now if res.get('ok') else '', src))
            if not res.get('ok'):
                note(f'safety copy FAILED: {src}: {res.get("why")}')
    state.commit()


# Step 3: the safety copies

def alt_name(kept_dst, taken, ext='.flac'):
    """'<kept stem> (alt)<ext>' beside the kept file, ' (alt 2)' and on when taken (a set of lower-case relative paths)."""
    folder, name = os.path.split(kept_dst)
    stem = os.path.splitext(name)[0]
    n = 1
    while True:
        cand = os.path.join(folder, f'{stem} (alt{"" if n == 1 else f" {n}"}){ext}')
        if cand.lower() not in taken:
            return cand
        n += 1


def _fix(note, state, rows, plan, done, db_file, source_root, target_root):
    checked = {r[0]: r for r in state.execute('SELECT src, grp, ok, flag, why FROM checked')}
    alts = {r[0]: r for r in state.execute('SELECT src, dst, status FROM alts')}
    strays = {r[0]: r for r in state.execute('SELECT src, dst, ok FROM strays')}
    taken = {r[1].lower() for r in alts.values() if r[1]}
    changed = 0
    added = []
    for r in sorted(rows, key=lambda r: r['src'].lower()):
        c = checked.get(r['src'])
        src = long_path(os.path.join(source_root, r['src']))
        if r['group'] == 'c' and c and c[2] and c[3] and not (r['src'] in alts and alts[r['src']][2] in ('ok', 'copied')):
            try:
                facts = read.read(src)
            except Exception:
                facts = None
            action = flac._action({**facts, 'error': None}) if facts else 'copy'
            ext = '.flac' if action in ('flac', 'float', 'lossy') else os.path.splitext(r['src'])[1]
            alt = alt_name(r['dst'], taken, ext)
            while os.path.exists(long_path(os.path.join(target_root, alt))):
                taken.add(alt.lower())
                alt = alt_name(r['dst'], taken, ext)
            taken.add(alt.lower())
            res = flac.convert(src, long_path(os.path.join(target_root, alt)), action)
            if res.get('dst'):
                alt = os.path.relpath(res['dst'].removeprefix('\\\\?\\'), target_root)
            state.execute('INSERT OR REPLACE INTO alts VALUES(?,?,?,?,?,?,?,?,?)',
                          (r['src'], alt, action if res['status'] == 'ok' else 'copy', res['status'], res.get('note') or c[4], 0, '', None,
                           time.time()))
            state.commit()
            note(f'safety copy ({res["status"]}): {r["src"]} -> {alt}  ({c[4]})')
            added.append((r, alt, c[4]))
            changed += 1
        elif r['group'] == 'e' and not (r['src'] in strays and strays[r['src']][2]):
            dst = os.path.join(FROM_OLD, r['src'])
            there = long_path(os.path.join(target_root, dst))
            os.makedirs(os.path.dirname(there), exist_ok=True)
            res = flac._copy(src, there, there + '.part', '')
            state.execute('INSERT OR REPLACE INTO strays VALUES(?,?,?,?,?)', (r['src'], dst, int(res['status'] == 'ok'), '', time.time()))
            state.commit()
            note(f'copied as it was: {r["src"]} -> {dst}')
            changed += 1
        elif r['group'] in ('a', 'b') and c and not c[2] and not c[3]:
            item = next(i for i in plan if i['src'] == r['src'])
            dst = r.get('dst') or item.get('dst')
            res = flac.convert(src, long_path(os.path.join(target_root, dst)), item['action'] if r['group'] == 'a' else 'copy')
            state.execute('INSERT OR REPLACE INTO redone VALUES(?,?,?,?,?)', (r['src'], dst, res['status'], res.get('note') or '', time.time()))
            state.commit()
            note(f'redone ({res["status"]}): {r["src"]} -> {res.get("dst") or dst}')
            changed += 1
    if added and db_file:
        _add_to_index(note, state, db_file, added, source_root, target_root)
    return changed


def _add_to_index(note, state, db_file, added, source_root, target_root):
    """Each safety copy as its own sound in the index (its old path as source_path, its move recorded), then the index arranged again."""
    from . import index
    from pathlib import Path
    db = store.connect(Path(db_file))
    if os.path.normcase(store.get(db, 'root') or '') != os.path.normcase(os.path.abspath(target_root)):
        note(f'the index is not of {target_root}: the safety copies are not added to it')
        db.close()
        return
    backup = os.path.join(os.path.dirname(os.fspath(db_file)), 'sounds-before-verify.db')
    if not os.path.exists(backup):
        out = sqlite3.connect(backup)
        db.backup(out)
        out.close()
        note(f'index backed up to {backup}')
    with db:
        for r, alt, why in added:
            path = long_path(os.path.join(target_root, alt))
            st = os.stat(path)
            try:
                facts, error = read.read(path), None
            except Exception as e:
                facts, error = {}, f'{type(e).__name__}: {e}'
            db.execute(
                'INSERT INTO files(path, size, mtime, duration, rate, channels, bits, codec, data_at, data_size, tags, error, lossy_source,'
                ' source_path) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?) ON CONFLICT(path) DO UPDATE SET size=excluded.size, mtime=excluded.mtime,'
                ' duration=excluded.duration, rate=excluded.rate, channels=excluded.channels, bits=excluded.bits, codec=excluded.codec,'
                ' data_at=excluded.data_at, data_size=excluded.data_size, tags=excluded.tags, error=excluded.error,'
                ' lossy_source=excluded.lossy_source, source_path=excluded.source_path, audio_hash=NULL',
                (alt, st.st_size, st.st_mtime_ns, *(facts.get(k) for k in ('duration', 'rate', 'channels', 'bits', 'codec', 'data_at',
                                                                           'data_size')),
                 json.dumps(facts['tags'], ensure_ascii=False) if facts.get('tags') else None, error, facts.get('lossy_source'),
                 os.path.join(source_root, r['src'])))
            file_id = db.execute('SELECT id FROM files WHERE path=?', (alt,)).fetchone()[0]
            db.execute("UPDATE moves SET action='alt', file_id=?, new_path=?, note=coalesce(note || '; ', '') || ? WHERE old_path=? COLLATE NOCASE",
                       (file_id, alt, f'kept beside it as its own sound: {why}', r['src']))
            state.execute('UPDATE alts SET file_id=? WHERE src=?', (file_id, r['src']))
        db.execute("DELETE FROM meta WHERE key='arranged'")
    state.commit()
    note(f'{len(added)} safety copies added to the index; indexing {target_root}')
    index.run(db, target_root, say=note)
    db.close()


# The report

def _note_kind(note):
    """A run's note without what changes from file to file."""
    import re
    note = re.sub(r"Error opening '.*?'", "Error opening <file>", note)
    note = re.sub(r'\(\d+ bytes\)', '(n bytes)', note)
    return re.sub(r'^\d+ bytes of a cut', 'n bytes of a cut', note)


def _gb(n):
    return f'{n / 1e9:.2f} GB'


def report(state, rows, source_root, target_root, path, seconds, notes=None):
    checked = {r[0]: r for r in state.execute('SELECT src, grp, ok, flag, why, detail FROM checked')}
    alts = {r[0]: r for r in state.execute('SELECT src, dst, action, status, why, ok, file_id FROM alts')}
    strays = {r[0]: r for r in state.execute('SELECT src, dst, ok FROM strays')}
    redone = {r[0]: r for r in state.execute('SELECT src, dst, status, why FROM redone')}
    count, size = Counter(), Counter()
    status = {}
    flagged, unaccounted, failures, unchecked, kept_bad = [], [], [], [], []
    junk = defaultdict(lambda: [0, 0])
    good_kept = {}
    for r in rows:
        if r['group'] in ('a', 'b'):
            c = checked.get(r['src'])
            good_kept[r['src']] = bool(c and c[2])
    for r in rows:
        g = r['group']
        c = checked.get(r['src'])
        if g in ('a', 'b'):
            s = 'ok' if c and c[2] else 'unchecked' if not c else 'FAILED'
            if s == 'FAILED':
                failures.append((r, c[4]))
            elif s == 'unchecked':
                unchecked.append(r)
        elif g == 'c':
            if not c:
                s = 'unchecked'
                unchecked.append(r)
            elif not c[2]:
                s = 'FAILED'
                failures.append((r, c[4]))
            elif not good_kept.get(r['kept']):
                s = 'kept file not verified'
                kept_bad.append(r)
            elif c[3]:
                a = alts.get(r['src'])
                s = 'flagged, safety copy verified' if a and a[5] else 'flagged, no verified safety copy yet'
                flagged.append((r, c, a))
            else:
                s = 'ok'
        elif g == 'd':
            s = 'junk'
            junk[r['kind']][0] += 1
            junk[r['kind']][1] += r['size'] or 0
        else:
            st = strays.get(r['src'])
            s = 'copied to ' + FROM_OLD if st and st[2] else 'NOT COPIED'
            unaccounted.append((r, st))
        status[r['src']] = s
        count[(g, s)] += 1
        size[(g, s)] += r['size'] or 0
    names = {'a': 'a  converted', 'b': 'b  copied as is', 'c': 'c  dropped form', 'd': 'd  skipped junk', 'e': 'e  unaccounted'}
    problems = {
        'a/b failed or missing': sum(1 for r, _ in failures if r['group'] in ('a', 'b')),
        'c failed': sum(1 for r, _ in failures if r['group'] == 'c'),
        'c kept not verified': len(kept_bad),
        'c flagged without a verified safety copy': sum(1 for _, _, a in flagged if not (a and a[5])),
        'e not copied': sum(1 for _, st in unaccounted if not (st and st[2])),
        'unchecked': len(unchecked)}
    all_dst = _target_strays(target_root, rows, alts, strays)
    with open(path, 'w', encoding='utf-8') as f:
        f.write(f'sounds verify, {time.strftime("%Y-%m-%d %H:%M")}: every file of {source_root} against {target_root} ({seconds / 60:.0f} min)\n\n')
        f.write(f'{len(rows)} files, {_gb(sum(r["size"] or 0 for r in rows))}\n\n')
        for g in 'abcde':
            n = sum(v for (gg, _), v in count.items() if gg == g)
            b = sum(v for (gg, _), v in size.items() if gg == g)
            f.write(f'{names[g]:20} {n:7} files  {_gb(b):>10}\n')
            for (gg, s), v in sorted(count.items()):
                if gg == g:
                    f.write(f'    {s:45} {v:7}  {_gb(size[(gg, s)]):>10}\n')
        f.write('\nproblems (all must be 0 before the old library goes):\n')
        for k, v in problems.items():
            f.write(f'    {k:45} {v}\n')
        f.write(f'\nfiles in {target_root} that no old file accounts for: {len(all_dst)}\n')
        for p in all_dst[:200]:
            f.write(f'    {os.path.join(target_root, p)}\n')
        f.write(f'\n== (c) flagged: {len(flagged)} dropped forms that differ from their kept file\n')
        for r, c, a in sorted(flagged, key=lambda t: t[0]['src'].lower()):
            d = json.loads(c[5] or '{}')
            f.write(f'{os.path.join(source_root, r["src"])}\n    kept:  {os.path.join(target_root, r["dst"] or "?")}\n    why:   {c[4]}'
                    + (f'  [waveform {d.get("wave")}, envelope {d.get("envelope")}]' if d.get('wave') is not None else '') + '\n')
            f.write(f'    alt:   {os.path.join(target_root, a[1]) + ("  (verified" + (f", index id {a[6]})" if a[6] else ")")) if a and a[5] else "NOT YET"}\n')
        f.write(f'\n== (e) unaccounted: {len(unaccounted)}\n')
        for r, st in unaccounted:
            f.write(f'{os.path.join(source_root, r["src"])}  ->  {os.path.join(target_root, st[1]) if st and st[2] else "NOT COPIED"}\n')
        f.write(f'\n== (a)/(b)/(c) failures: {len(failures)}\n')
        for r, why in failures:
            f.write(f'{r["group"]}  {os.path.join(source_root, r["src"])}\n    -> {os.path.join(target_root, r["dst"]) if r.get("dst") else "?"}: {why}\n')
        if redone:
            f.write(f'\n== redone from the source: {len(redone)}\n')
            for src, dst, st, why in redone.values():
                f.write(f'{st}: {src} -> {dst} {why}\n')
        f.write(f'\n== (c) whose kept file is not verified: {len(kept_bad)}\n')
        for r in kept_bad:
            f.write(f'{os.path.join(source_root, r["src"])}  (kept: {r["kept"]})\n')
        if unchecked:
            f.write(f'\n== not checked yet: {len(unchecked)}\n')
            for r in unchecked[:100]:
                f.write(f'{r["group"]}  {r["src"]}\n')
        f.write('\n== (d) junk by kind\n')
        for kind, (n, b) in sorted(junk.items(), key=lambda t: -t[1][0]):
            f.write(f'{n:7}  {b / 1e6:9.1f} MB  {kind}\n')
        if notes:
            f.write('\n== what the new library does not hold of the old files (the run\'s notes; the sound itself is all there)\n')
            for kind, n in notes.most_common():
                f.write(f'{n:7}  {kind}\n')
        lengths = [json.loads(c[5] or '{}') for c in checked.values() if c[1] == 'c' and c[2] and not c[3]]
        if lengths:
            waves = sorted(d['wave'] for d in lengths if d.get('wave') is not None)
            if waves:
                f.write(f'\n(c) not flagged: {len(lengths)}; their waveform correlation: lowest {waves[0]:.3f}, '
                        f'1st percentile {waves[len(waves) // 100]:.3f}, median {waves[len(waves) // 2]:.3f}\n')
    return {'counts': {f'{g} {s}': v for (g, s), v in sorted(count.items())}, 'problems': problems, 'strays in target': len(all_dst),
            'flagged': len(flagged)}


def _target_strays(target_root, rows, alts, strays):
    """Files of the new library that are neither a file of the run nor a safety copy (layout.json aside)."""
    if not os.path.isdir(long_path(target_root)):
        return []
    made = {(r.get('dst') or '').lower() for r in rows if r['group'] in ('a', 'b')}
    made |= {(a[1] or '').lower() for a in alts.values()}
    made |= {(s[1] or '').lower() for s in strays.values()}
    made.add('layout.json')
    return sorted(p for p in walk(target_root) if p.lower() not in made)
