"""`sounds export`, `play` and `guide`, on a small library of generated sounds in a temporary folder. Needs the environment (numpy, soundfile,
soxr); skipped without it."""
import _thread
import contextlib
import io
import json
import os
import threading
import time
import unittest
import wave
from pathlib import Path
from unittest import mock

from soundsearch import cli, export, play, store

try:
    from .test_sounds import Library
except ImportError:                                      # discover -s tests: the folder is the top
    from test_sounds import Library

try:
    import numpy as np
    import soundfile
    import soxr  # noqa: F401
    ENVIRONMENT = True
except ImportError:
    ENVIRONMENT = False


def write(path, left, rate=44100, right=None, subtype='PCM_16'):
    """A sound from its samples (floats, -1..1); two channels when right is given."""
    path.parent.mkdir(parents=True, exist_ok=True)
    data = np.asarray(left, np.float64) if right is None else np.stack([left, right], axis=1)
    soundfile.write(str(path), data, rate, subtype=subtype)
    return path


def tone(seconds, rate=44100, level=0.5, hz=440.0):
    t = np.arange(round(seconds * rate)) / rate
    return level * np.sin(2 * np.pi * hz * t)


def samples(path):
    x, rate = soundfile.read(str(path), dtype='float64', always_2d=True)
    return x, rate


def run(*args):
    out, err = io.TextIOWrapper(io.BytesIO(), 'utf-8'), io.TextIOWrapper(io.BytesIO(), 'utf-8')
    with contextlib.redirect_stdout(out), contextlib.redirect_stderr(err):
        try:
            code = cli.main(list(args))
        except SystemExit as e:
            code = e.code if isinstance(e.code, int) else 1
            print(e.code, file=err)
    out.seek(0)
    err.seek(0)
    return code, out.read(), err.read()


@unittest.skipUnless(ENVIRONMENT, 'needs numpy, soundfile and soxr (the environment)')
class Exporting(Library):
    def setUp(self):
        super().setUp()
        self.out = self.folder / 'out'
        pack = self.root / 'SFX' / 'Doors'
        write(pack / 'Door Slam.wav', tone(1.0, 48000), 48000)
        quiet = np.concatenate([np.zeros(13230), tone(0.5, level=0.3), np.zeros(8820)])        # 0.3 s silence, 0.5 s, 0.2 s silence
        write(pack / 'Late Knock.wav', quiet)
        write(pack / 'Two Sides.wav', tone(0.4, level=0.6), right=tone(0.4, level=0.2))
        write(pack / 'Flat.wav', np.full(44100, 0.5))
        for letter, seconds in zip('ACB', (0.3, 0.5, 0.4)):
            write(pack / f'Creak {letter}.wav', tone(seconds, hz=300))
        (pack / 'License.pdf').write_bytes(b'x')
        write(self.root / 'SFX' / 'Bare' / 'Thud.wav', tone(0.2, hz=80))
        self.index()

    def export(self, sound, to, **options):
        return export.export(self.db, sound, str(self.out / to), **options)

    def test_defaults_rate_mono_and_peak(self):
        made = self.export('Door Slam.wav', 'slam.wav')['files'][0]
        with wave.open(made['file']) as w:
            self.assertEqual((w.getframerate(), w.getnchannels(), w.getsampwidth(), w.getnframes()), (44100, 1, 2, 44100))
        x, _ = samples(made['file'])
        self.assertAlmostEqual(np.abs(x).max(), 0.95, delta=2 / 32768)
        self.assertEqual((made['seconds'], made['peak']), (1.0, 0.95))

    def test_other_rate_stereo_and_bits(self):
        made = self.export('Two Sides.wav', 'two.wav', rate=22050, stereo=True, bits=24, peak=None)['files'][0]
        with wave.open(made['file']) as w:
            self.assertEqual((w.getframerate(), w.getnchannels(), w.getsampwidth()), (22050, 2, 3))
        x, _ = samples(made['file'])
        self.assertAlmostEqual(np.abs(x[:, 0]).max(), 0.6, delta=0.01)
        self.assertAlmostEqual(np.abs(x[:, 1]).max(), 0.2, delta=0.01)

    def test_mono_is_left_and_right_averaged(self):
        x, _ = samples(self.export('Two Sides.wav', 'two.wav', peak=None)['files'][0]['file'])
        self.assertAlmostEqual(np.abs(x).max(), 0.4, delta=0.001)
        self.assertIn('mono (channels averaged)', export.edit_text(self.export('Two Sides.wav', 'b.wav')['files'][0]))

    def test_peak(self):
        x, _ = samples(self.export('Late Knock.wav', 'half.wav', peak=0.5)['files'][0]['file'])
        self.assertAlmostEqual(np.abs(x).max(), 0.5, delta=2 / 32768)
        x, _ = samples(self.export('Late Knock.wav', 'off.wav', peak=None)['files'][0]['file'])
        self.assertAlmostEqual(np.abs(x).max(), 0.3, delta=0.001)

    def test_cut(self):
        made = self.export('Door Slam.wav', 'cut.wav', start=0.25, end=0.75)['files'][0]
        self.assertAlmostEqual(made['seconds'], 0.5, places=3)
        self.assertEqual(made['source_seconds'], [0.25, 0.75])
        self.assertIn('250–750 ms', made['credits'])

    def test_trim(self):
        made = self.export('Late Knock.wav', 'knock.wav', trim=True)['files'][0]
        self.assertAlmostEqual(made['seconds'], 0.5, delta=0.002)
        self.assertAlmostEqual(made['source_seconds'][0], 0.3, delta=0.002)
        self.assertIn('(trimmed)', made['credits'])
        untrimmed = self.export('Late Knock.wav', 'whole.wav')['files'][0]
        self.assertAlmostEqual(untrimmed['seconds'], 1.0, places=3)
        self.assertNotIn('ms', untrimmed['credits'].split('|')[3])

    def test_fades_are_raised_cosine(self):
        made = self.export('Flat.wav', 'flat.wav', fade=0.1, fade_in=0.01, peak=None)['files'][0]
        x, _ = samples(made['file'])
        x = x[:, 0]
        self.assertLess(abs(x[0]), 0.001)
        rise = lambda i, k: 0.5 * (0.5 - 0.5 * np.cos(np.pi * i / k))
        self.assertAlmostEqual(x[220], rise(220, 441), delta=0.0002)    # about halfway into the fade in: 0.25
        self.assertAlmostEqual(x[22050], 0.5, delta=0.0002)             # untouched
        self.assertAlmostEqual(x[-2205], rise(2204, 4410), delta=0.0002)
        self.assertAlmostEqual(x[-1102], rise(1101, 4410), delta=0.0002)
        self.assertLess(abs(x[-1]), 0.001)
        self.assertIn('fade in 10 ms, fade out 100 ms (raised cosine)', made['credits'])

    def test_all_variations_in_order(self):
        out = self.export('Creak A.wav', 'creak.wav', variations=True)
        self.assertEqual([f['name'] for f in out['files']], ['creak_01.wav', 'creak_02.wav', 'creak_03.wav'])
        self.assertEqual([os.path.basename(f['source']) for f in out['files']], ['Creak A.wav', 'Creak B.wav', 'Creak C.wav'])
        self.assertEqual([f['seconds'] for f in out['files']], [0.3, 0.4, 0.5])
        self.assertEqual(len(out['credits'].splitlines()), 3)
        folder = export.export(self.db, 'Creak B.wav', str(self.out / 'set'), variations=True)
        self.assertEqual([f['name'] for f in folder['files']], ['creak_01.wav', 'creak_02.wav', 'creak_03.wav'])
        one = export.export(self.db, 'Creak C.wav', str(self.out / 'one'))
        self.assertEqual(one['files'][0]['name'], 'creak_c.wav')

    def test_never_over_a_file_without_replace(self):
        first = self.export('Door Slam.wav', 'slam.wav')['files'][0]['file']
        before = Path(first).read_bytes()
        with self.assertRaises(SystemExit):
            self.export('Late Knock.wav', 'slam.wav')
        self.assertEqual(Path(first).read_bytes(), before)
        (self.out / 'creak_02.wav').write_bytes(b'mine')
        with self.assertRaises(SystemExit):
            self.export('Creak A.wav', 'creak.wav', variations=True)
        self.assertFalse((self.out / 'creak_01.wav').exists())          # nothing written when one is there
        self.export('Late Knock.wav', 'slam.wav', replace=True)
        self.assertNotEqual(Path(first).read_bytes(), before)

    def test_the_same_export_gives_the_same_bytes(self):
        a = self.export('Door Slam.wav', 'a.wav', trim=True, fade=0.1)['files'][0]['file']
        b = self.export('Door Slam.wav', 'b.wav', trim=True, fade=0.1)['files'][0]['file']
        self.assertEqual(Path(a).read_bytes(), Path(b).read_bytes())

    def test_credits(self):
        out = self.export('Door Slam.wav', 'slam.wav', trim=True, fade=0.2, fade_in=0.002)
        row = out['credits']
        self.assertTrue(row.startswith(f"| `slam.wav` | `{os.path.join('SFX', 'Doors', 'Door Slam.wav')}` | "))
        self.assertIn('48 → 44.1 kHz', row)
        self.assertIn('peak 0.95 |', row)
        self.assertEqual((out['pack'], out['license']), ('Doors', os.path.join('SFX', 'Doors', 'License.pdf')))
        self.db.execute("UPDATE files SET lossy_source='mp3' WHERE path LIKE '%Thud.wav'")
        self.db.commit()
        bare = self.export('Thud.wav', 'thud.wav')
        self.assertIsNone(bare['license'])
        self.assertIn('(LOSSY_SOURCE mp3)', bare['credits'])

    def test_command_line_and_json(self):
        code, text, _ = run('export', 'Thud.wav', '--to', str(self.out), '--db', str(self.db_path))
        self.assertEqual(code, 0)
        self.assertIn(f"wrote {self.out / 'thud.wav'}  0.200 s, peak 0.950", text)
        self.assertIn('license: no license file in the pack', text)
        self.assertIn('| `thud.wav` |', text)
        code, _, err = run('export', 'Thud.wav', '--to', str(self.out), '--db', str(self.db_path))
        self.assertEqual(code, 1)
        self.assertIn('--replace', err)
        code, text, _ = run('export', 'Door Slam.wav', '--to', str(self.out / 's.wav'), '--trim', '--fade', '0.1', '--peak', '0.8', '--json',
                            '--db', str(self.db_path))
        found = json.loads(text)
        self.assertEqual(code, 0)
        self.assertEqual((found['pack'], found['files'][0]['peak'], found['files'][0]['rate']), ('Doors', 0.8, 44100))
        self.assertEqual(found['credits'], found['files'][0]['credits'])
        self.assertEqual(run('export', 'Thud.wav', '--to', str(self.out), '--peak', '2', '--db', str(self.db_path))[0], 1)

    def test_the_index_is_not_written(self):
        changes = self.db.total_changes
        self.export('Door Slam.wav', 'slam.wav', variations=True)
        self.assertEqual(self.db.total_changes, changes)


@unittest.skipUnless(ENVIRONMENT, 'needs numpy, soundfile and soxr (the environment)')
class Playing(Library):
    def setUp(self):
        super().setUp()
        for letter, seconds in zip('AB', (0.2, 0.3)):
            write(self.root / 'SFX' / 'Bells' / f'Bell {letter}.wav', tone(seconds, 22050), 22050)
        write(self.root / 'SFX' / 'Bells' / 'Gong.wav', tone(0.5, hz=100), right=tone(0.5, hz=100))
        self.index()

    def test_plays_in_turn_with_gaps(self):
        heard, slept, said = [], [], []
        items = play.play(self.db, ['Gong.wav', 'Bell A.wav'], gap=0.7, output=heard.append, sleep=slept.append, say=said.append)
        self.assertEqual([i[1] for i in items], ['Gong', 'Bell A'])
        self.assertEqual(slept, [0.7])
        self.assertEqual(len(said), 2)
        self.assertRegex(said[0], r'^1  \[\d+\] Gong  0\.50 s$')
        self.assertRegex(said[1], r'^2  \[\d+\] Bell A')
        with wave.open(io.BytesIO(heard[0])) as w:
            self.assertEqual((w.getnchannels(), w.getsampwidth(), w.getframerate(), w.getnframes()), (2, 2, 44100, 22050))
        with wave.open(io.BytesIO(heard[1])) as w:
            self.assertEqual(w.getframerate(), 22050)

    def test_variations(self):
        heard = []
        items = play.play(self.db, ['Bell A.wav'], variations=True, output=heard.append, sleep=lambda s: None, say=lambda s: None)
        self.assertEqual([i[1] for i in items], ['Bell A', 'Bell B'])
        self.assertEqual(len(heard), 2)

    @unittest.skipUnless(os.name == 'nt', 'Windows only')
    def test_ctrl_c_stops_at_once(self):
        played = []

        def playsound(data, flags):
            played.append(data is not None)
            if data is not None:
                time.sleep(3)                         # a long sound
        timer = threading.Timer(0.3, _thread.interrupt_main)
        with mock.patch('winsound.PlaySound', playsound):
            timer.start()
            began = time.monotonic()
            code, text, _ = run('play', 'Gong.wav', 'Bell A.wav', '--db', str(self.db_path))
            took = time.monotonic() - began
        self.assertEqual(code, 130)
        self.assertLess(took, 1.5)
        self.assertIn('stopped', text)
        self.assertEqual(played, [True, False])         # the first sound, then the stop; never the second


class Guide(unittest.TestCase):
    def test_prints_the_guide(self):
        code, text, _ = run('guide')
        self.assertEqual(code, 0)
        self.assertIn('sounds export', text)
        self.assertIn('sounds play', text)
        self.assertIn('sounds add', text)
        self.assertLess(len(text.splitlines()), 120)
