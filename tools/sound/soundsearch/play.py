"""`sounds play`: sounds of the library played aloud on this PC's default output, one after another, for the person at it to hear (agents
can't). Decoded with soundfile and played by Windows' own PlaySound from memory; nothing is written anywhere."""
import io
import os
import threading
import time
import wave

from . import config, search, store

GAP = 1.0


def add_parser(sub, common, as_json):
    c = sub.add_parser('play', parents=[common], help='play sounds aloud, one after another, for a person to hear',
                       description='Play sounds of the library on the default output, one after another with a pause between them. '
                                   'Each one\'s number, id and name is printed as it starts. Ctrl+C stops at once.')
    c.add_argument('sounds', nargs='+', metavar='sound', help='ids from a search, paths, or file names (quote a name with spaces)')
    c.add_argument('--gap', type=float, default=GAP, metavar='S', help=f'seconds of silence between two sounds (default {GAP:g})')
    c.add_argument('--variations', action='store_true', help='play every take of each sound\'s set, in the order `info` lists them')
    c.set_defaults(run=_run)


def _run(args):
    from .export import needs
    needs()
    db = store.connect(config.db_path(args.db))
    try:
        play(db, args.sounds, gap=args.gap, variations=args.variations)
    except KeyboardInterrupt:
        _stop()
        print('stopped', flush=True)
        return 130


def playlist(db, texts, variations=False):
    """[(id, name, full path, seconds)] in the order to play them."""
    root = store.get(db, 'root')
    out = []
    for text in texts:
        file_id = search.find_file(db, text)
        ids = [file_id]
        if variations:
            place = db.execute('SELECT set_id FROM places WHERE file_id=?', (file_id,)).fetchone()
            if place:
                ids = [r['id'] for r in search.set_sounds(db, place['set_id'])] or ids
        for i in ids:
            f = db.execute('SELECT path, duration FROM files WHERE id=?', (i,)).fetchone()
            out.append((i, os.path.splitext(os.path.basename(f['path']))[0], os.path.join(root, f['path']), f['duration']))
    return out


def play(db, texts, gap=GAP, variations=False, output=None, sleep=time.sleep, say=None):
    """Plays each in turn. output(wav bytes) plays one WAV to its end (default: PlaySound on its own thread, so Ctrl+C is heard at once)."""
    output = output or _output
    say = say or (lambda line: print(line, flush=True))
    items = playlist(db, texts, variations)
    for n, (file_id, name, path, seconds) in enumerate(items, 1):
        if n > 1 and gap > 0:
            sleep(gap)
        length = f'  {seconds:.2f} s' if seconds is not None else ''
        say(f'{n}  [{file_id}] {name}{length}')
        output(wav_bytes(path))
    return items


def wav_bytes(path):
    """The sound as a 16-bit PCM WAV in memory, at its own rate and channels (more than two: the first two)."""
    import numpy as np
    import soundfile
    x, rate = soundfile.read(config.long_path(path), dtype='int16', always_2d=True)
    if x.shape[1] > 2:
        x = np.ascontiguousarray(x[:, :2])
    buffer = io.BytesIO()
    with wave.open(buffer, 'wb') as w:
        w.setnchannels(x.shape[1])
        w.setsampwidth(2)
        w.setframerate(rate)
        w.writeframes(x.astype('<i2').tobytes())
    return buffer.getvalue()


def _output(data):
    """PlaySound blocks until the sound ends and can't be asynchronous from memory, so it runs on a thread the main one waits on in short
    steps: a Ctrl+C lands within a tenth of a second, and _stop() cuts the sound."""
    try:
        import winsound
    except ImportError:
        raise SystemExit('`sounds play` needs Windows (winsound)')
    failed = []

    def run():
        try:
            winsound.PlaySound(data, winsound.SND_MEMORY | winsound.SND_NODEFAULT)
        except RuntimeError as e:
            failed.append(e)
    t = threading.Thread(target=run, daemon=True)
    t.start()
    while t.is_alive():
        t.join(0.1)
    if failed:
        raise SystemExit(f'could not play: {failed[0]}')


def _stop():
    try:
        import winsound
        winsound.PlaySound(None, winsound.SND_PURGE)
    except Exception:
        pass
