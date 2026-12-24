"""`sounds export`: one sound of the library written as a game-ready WAV, with the credits row that says where it came from. The library is only
read; the WAV goes where --to says, never over a file unless --replace.

The steps, in this order: cut (--start/--end, in the source's seconds), channels (mono: left and right averaged), rate (soxr), trim (silence
below --trim-db under the sound's own peak, at both ends), fades (raised cosine), peak (normalized), bits (TPDF dither when the samples don't
already sit on the output's grid)."""
import os
import re
import wave

from . import config, search, store

RATE, BITS, PEAK, TRIM_DB = 44100, 16, 0.95, -60.0
DITHER_SEED = 1          # the same export twice gives the same bytes


def add_parser(sub, common, as_json):
    c = sub.add_parser('export', parents=[common, as_json], help='write one sound as a game-ready WAV, with its credits row',
                       description='Write a sound of the library as a WAV for a game: 44.1 kHz, 16-bit, mono (left and right averaged), '
                                   'peak-normalized to 0.95 unless told otherwise. Prints each file written with its length and peak, and a '
                                   'Markdown credits row (| file | source | edit |; the source relative to the library root) with the pack, '
                                   'its publisher and its license file. Never writes over a file without --replace.')
    c.add_argument('sound', help='an id from a search, a path, or a file name (as `info` takes it)')
    c.add_argument('--to', required=True, metavar='FILE.wav|FOLDER',
                   help='the WAV to write, or a folder (made if missing) to write it in under a name made from the sound\'s')
    c.add_argument('--rate', type=int, default=RATE, metavar='HZ', help=f'sample rate (default {RATE}); resampled with soxr')
    c.add_argument('--stereo', action='store_true', help='keep two channels (default: mono, left and right averaged)')
    c.add_argument('--bits', type=int, choices=[16, 24], default=BITS, help=f'bits a sample (default {BITS})')
    c.add_argument('--peak', default=str(PEAK), metavar='X|off', help=f'normalize the peak to this (0..1, default {PEAK}); off keeps the level')
    c.add_argument('--start', type=float, metavar='S', help='cut: start at this second of the source')
    c.add_argument('--end', type=float, metavar='S', help='cut: end at this second of the source')
    c.add_argument('--trim', action='store_true', help='cut the silence at both ends: what stays under --trim-db below the sound\'s peak')
    c.add_argument('--trim-db', type=float, default=TRIM_DB, metavar='DB', help=f'the silence level for --trim (default {TRIM_DB:g})')
    c.add_argument('--fade', type=float, default=0.0, metavar='S', help='a raised-cosine fade out over the last S seconds')
    c.add_argument('--fade-in', type=float, default=0.0, metavar='S', help='a raised-cosine fade in over the first S seconds')
    c.add_argument('--all-variations', action='store_true',
                   help='every take of the sound\'s set, in the order `info` lists them, as <name>_01.wav, _02, ...')
    c.add_argument('--replace', action='store_true', help='write over files that are there')
    c.set_defaults(run=_run)


def _run(args):
    peak = None if args.peak.lower() == 'off' else float(args.peak)
    if peak is not None and not 0 < peak <= 1:
        raise SystemExit('--peak is a level above 0 and at most 1, or off')
    needs()
    db = store.connect(config.db_path(args.db))
    out = export(db, args.sound, args.to, rate=args.rate, stereo=args.stereo, bits=args.bits, peak=peak, start=args.start, end=args.end,
                 trim=args.trim, trim_db=args.trim_db, fade=args.fade, fade_in=args.fade_in, variations=args.all_variations,
                 replace=args.replace)
    if args.json:
        import json
        print(json.dumps(out, ensure_ascii=False, indent=1))
        return
    for f in out['files']:
        print(f"wrote {f['file']}  {f['seconds']:.3f} s, peak {f['peak']:.3f} ({f['peak_db']:.2f} dBFS)"
              + (f", {f['clipped']} samples clipped" if f.get('clipped') else ''))
    print(f"pack: {out['pack']} by {out['publisher'] or 'an unnamed publisher'}  ({out['pack_folder']})")
    print(f"license: {out['license'] or 'no license file in the pack'}" + (f" (+{len(out['licenses']) - 1})" if len(out['licenses']) > 1 else ''))
    if out['lossy_source']:
        print(f"LOSSY_SOURCE: the library's file was decoded from {out['lossy_source']}")
    print('credits:')
    print('| File | Source | Edit |')
    print('|---|---|---|')
    print(out['credits'])


def export(db, text, to, rate=RATE, stereo=False, bits=BITS, peak=PEAK, start=None, end=None, trim=False, trim_db=TRIM_DB, fade=0.0,
           fade_in=0.0, variations=False, replace=False):
    """Writes the WAV(s); returns {'files': [...], 'credits': rows, pack, publisher, licenses, ...}."""
    root = store.get(db, 'root')
    file_id = search.find_file(db, text)
    place = db.execute('SELECT * FROM places WHERE file_id=?', (file_id,)).fetchone()
    if not place:
        raise SystemExit(f'this file could not be read, so it can\'t be exported: {text}')
    sources = [file_id]
    if variations:
        sources = [r['id'] for r in search.set_sounds(db, place['set_id'])] or [file_id]
    targets = _targets(db, to, sources, place['set_id'], variations)
    there = [t for t in targets if os.path.exists(t)]
    if there and not replace:
        raise SystemExit('already there (give --replace to write over): ' + ', '.join(there))
    pack = next(p for p in search.find_packs(db) if p['id'] == place['pack_id'])
    out = {'files': [], 'root': root, 'pack': pack['title'], 'publisher': pack['publisher'], 'pack_folder': pack['path'].replace('/', os.sep),
           'licenses': pack['licenses'], 'license': pack['licenses'][0] if pack['licenses'] else None, 'lossy_source': None}
    rows = []
    for source_id, target in zip(sources, targets):
        f = db.execute('SELECT * FROM files WHERE id=?', (source_id,)).fetchone()
        if f['error']:
            raise SystemExit(f"this file could not be read: {os.path.join(root, f['path'])} ({f['error']})")
        made = write(os.path.join(root, f['path']), target, rate=rate, stereo=stereo, bits=bits, peak=peak, start=start, end=end, trim=trim,
                     trim_db=trim_db, fade=fade, fade_in=fade_in)
        made.update(id=source_id, source=f['path'], lossy_source=f['lossy_source'])
        if f['lossy_source']:
            out['lossy_source'] = f['lossy_source']
        made['credits'] = credits_row(made)
        rows.append(made['credits'])
        out['files'].append(made)
    out['credits'] = '\n'.join(rows)
    return out


def _targets(db, to, sources, set_id, variations):
    """The files to write: --to is a file when it ends in .wav, else a folder."""
    to = os.path.abspath(to)
    if to.lower().endswith('.wav'):
        folder, stem = os.path.dirname(to), os.path.splitext(os.path.basename(to))[0]
    else:
        folder = to
        if variations:
            stem = slug(db.execute('SELECT name FROM sets WHERE id=?', (set_id,)).fetchone()[0])
        else:
            path = db.execute('SELECT path FROM files WHERE id=?', (sources[0],)).fetchone()[0]
            stem = slug(os.path.splitext(os.path.basename(path))[0])
    if variations:
        return [os.path.join(folder, f'{stem}_{i:02}.wav') for i in range(1, len(sources) + 1)]
    return [os.path.join(folder, stem + '.wav')]


def slug(name):
    """'Oak Door Slam, Big Hall B' -> 'oak_door_slam_big_hall_b'."""
    return re.sub(r'[^a-z0-9]+', '_', name.lower()).strip('_') or 'sound'


def needs():
    """numpy, soundfile and soxr: the environment (README, "Setup")."""
    try:
        import numpy, soundfile, soxr  # noqa: F401, E401
    except ImportError as e:
        raise SystemExit(f'this needs the environment ({e}): see "Setup" in the README')


def write(source, target, rate=RATE, stereo=False, bits=BITS, peak=PEAK, start=None, end=None, trim=False, trim_db=TRIM_DB, fade=0.0,
          fade_in=0.0):
    """Reads one sound file, writes the WAV; returns what was done, with the cut's place in the source in seconds."""
    import numpy as np
    import soundfile
    x, source_rate = soundfile.read(config.long_path(source), dtype='float64', always_2d=True)
    source_channels, frames = x.shape[1], len(x)
    first = 0 if start is None else max(0, round(start * source_rate))
    last = len(x) if end is None else min(len(x), round(end * source_rate))
    if first >= last:
        raise SystemExit(f'nothing between --start and --end: the source is {len(x) / source_rate:.3f} s long')
    x = x[first:last]
    if not stereo or source_channels == 1:
        x = x.mean(axis=1, keepdims=True)
    elif source_channels > 2:
        x = x[:, :2]
    if rate != source_rate:
        import soxr
        x = soxr.resample(x, source_rate, rate, quality='VHQ')
    before_trim = len(x)
    if trim:
        loud = np.abs(x).max(axis=1)
        top = float(loud.max()) if len(loud) else 0.0
        above = np.flatnonzero(loud >= top * 10 ** (trim_db / 20)) if top > 0 else np.array([], int)
        if len(above):
            x = x[above[0]:above[-1] + 1]
            cut_from = above[0]
        else:
            cut_from = 0
    else:
        cut_from = 0
    begins = first / source_rate + cut_from / rate
    n = len(x)
    for seconds, out in ((fade_in, False), (fade, True)):
        k = min(n, round(seconds * rate))
        if k > 0:
            ramp = 0.5 - 0.5 * np.cos(np.pi * np.arange(k) / k)          # 0 .. nearly 1, raised cosine
            if out:
                x[n - k:] *= ramp[::-1, None]
            else:
                x[:k] *= ramp[:, None]
    top = float(np.abs(x).max()) if n else 0.0
    if peak is not None and top > 0:
        x = x * (peak / top)
    scale = 2 ** (bits - 1)
    y = x * scale
    if not np.array_equal(y, np.round(y)):
        noise = np.random.default_rng(DITHER_SEED)
        y = y + noise.random(y.shape) - noise.random(y.shape)            # TPDF, one step peak to peak each way
    y = np.round(y)
    clipped = int(np.count_nonzero((y > scale - 1) | (y < -scale)))
    y = np.clip(y, -scale, scale - 1).astype(np.int32)
    _write_wav(target, y, rate, bits)
    written = float(np.abs(y).max()) / scale if n else 0.0
    out = {'file': target, 'name': os.path.basename(target), 'seconds': round(n / rate, 4), 'rate': rate, 'bits': bits,
           'channels': y.shape[1], 'peak': round(written, 4), 'peak_db': round(20 * np.log10(written), 2) if written > 0 else None,
           'source_seconds': [round(begins, 4), round(begins + n / rate, 4)], 'source_rate': source_rate, 'source_channels': source_channels,
           'whole': first == 0 and last == frames and n == before_trim,
           'trim': trim, 'fade_in': fade_in, 'fade': fade, 'normalized': peak if peak is not None and top > 0 else None}
    if clipped:
        out['clipped'] = clipped
    return out


def _write_wav(target, samples, rate, bits):
    """A plain PCM WAV (fmt and data only), written beside the target first so a stopped run leaves no half file."""
    import numpy as np
    os.makedirs(os.path.dirname(target) or '.', exist_ok=True)
    width = bits // 8
    if bits == 16:
        raw = samples.astype('<i2').tobytes()
    else:
        raw = samples.astype('<i4').view(np.uint8).reshape(-1, 4)[:, :3].tobytes()
    part = target + '.part'
    with wave.open(part, 'wb') as w:
        w.setnchannels(samples.shape[1])
        w.setsampwidth(width)
        w.setframerate(rate)
        w.writeframes(raw)
    os.replace(part, target)


def _span(a, b):
    if b < 10:
        return f'{round(a * 1000)}–{round(b * 1000)} ms'
    return f'{a:.2f}–{b:.2f} s'


def edit_text(made):
    """What was done to the source, for the credits row's Edit cell."""
    parts = []
    a, b = made['source_seconds']
    if not made['whole']:
        parts.append(_span(a, b) + (' (trimmed)' if made['trim'] else ''))
    if made['channels'] == 1 and made['source_channels'] > 1:
        parts.append('mono (channels averaged)')
    elif made['channels'] == 2:
        parts.append('stereo')
    if made['rate'] != made['source_rate']:
        parts.append(f"{made['source_rate'] / 1000:g} → {made['rate'] / 1000:g} kHz")
    if made['bits'] != 16:
        parts.append(f"{made['bits']}-bit")
    if made['fade_in']:
        parts.append(f"fade in {round(made['fade_in'] * 1000)} ms")
    if made['fade']:
        parts.append(f"fade out {round(made['fade'] * 1000)} ms (raised cosine)")
    parts.append(f"peak {made['normalized']:g}" if made['normalized'] else 'level as in the source')
    return ', '.join(parts)


def credits_row(made):
    lossy = f" (LOSSY_SOURCE {made['lossy_source']})" if made.get('lossy_source') else ''
    return f"| `{made['name']}` | `{made['source']}`{lossy} | {edit_text(made)} |"
