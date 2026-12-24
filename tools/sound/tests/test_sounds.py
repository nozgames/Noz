"""python -m unittest, from tools/sound. Makes its own small library and data folder in a temporary folder; yours are never touched."""
import contextlib
import io
import json
import math
import os
import shutil
import struct
import tempfile
import threading
import time
import unittest
import zipfile
from pathlib import Path
from unittest import mock

for name in [n for n in os.environ if n.startswith('SOUNDS_')]:
    del os.environ[name]                                 # nothing here may find the real data folder

from soundsearch import (arrange, check, cli, config, ear, embed, flac, index, layout, listen, measure, read, relocate, search, store, tags, verdicts,
                         verify, words)


def chunk(name, body):
    return name + struct.pack('<I', len(body)) + body + b'\0' * (len(body) & 1)


def wav(path, seconds=0.2, rate=8000, channels=1, bits=16, tone=440.0, silence=0.0, level=0.5, extra=b'', data_size=None):
    frames = round(seconds * rate)
    quiet = round(silence * rate)
    width = bits // 8
    body = bytearray()
    for i in range(frames):
        v = 0.0 if i < quiet else level * math.sin(2 * math.pi * tone * i / rate)
        sample = (int(v * 127) + 128).to_bytes(1, 'little') if bits == 8 else int(v * (2 ** (bits - 1) - 1)).to_bytes(width, 'little', signed=True)
        body += sample * channels
    fmt = struct.pack('<HHIIHH', 1, channels, rate, rate * channels * width, channels * width, bits)
    data = chunk(b'data', bytes(body))
    if data_size is not None:
        data = b'data' + struct.pack('<I', data_size) + bytes(body)
    inside = b'WAVE' + chunk(b'fmt ', fmt) + data + extra
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(b'RIFF' + struct.pack('<I', len(inside)) + inside)
    return path


def info_list(**fields):
    return chunk(b'LIST', b'INFO' + b''.join(chunk(k.encode(), v.encode() + b'\0') for k, v in fields.items()))


def bext(description):
    return chunk(b'bext', description.encode().ljust(602, b'\0'))


def id3(*frames):
    body = b''.join(k.encode() + struct.pack('>IH', len(v), 0) + v for k, v in frames)
    n = len(body)
    return b'ID3\x03\0\0' + bytes([n >> 21 & 127, n >> 14 & 127, n >> 7 & 127, n & 127]) + body


def mp3(path, frames=100, tag=b''):
    frame = b'\xff\xfb\x90\x00' + bytes(413)        # MPEG 1 layer 3, 128 kbit/s, 44100 Hz
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(tag + frame * frames)


def ogg(path, seconds=2, rate=44100):
    ident = b'\x01vorbis' + struct.pack('<IBIiiiBB', 0, 2, rate, 0, 0, 0, 0, 1)
    note = b'TITLE=Soft Chime'
    comment = b'\x03vorbis' + struct.pack('<I', 4) + b'test' + struct.pack('<II', 1, len(note)) + note
    page = lambda body, at: b'OggS\0\0' + struct.pack('<qIIIB', at, 1, 0, 0, 1) + bytes([min(len(body), 255)]) + body
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(page(ident, 0) + page(comment, 0) + page(b'x' * 50, seconds * rate))


class Library(unittest.TestCase):
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.folder, ignore_errors=True)
        patch = mock.patch.dict(os.environ, {'SOUNDS_HOME': str(self.folder)})
        patch.start()
        self.addCleanup(patch.stop)
        self.root = self.folder / 'audio'
        self.root.mkdir()
        self.db_path = self.folder / 'data' / 'sounds.db'
        self.db = store.connect(self.db_path, create=True)
        self.addCleanup(self.db.close)

    def index(self, **options):
        said = []
        index.run(self.db, str(self.root), say=said.append, **options)
        return ' '.join(said)

    def find(self, query, **options):
        return search.search(self.db, query, **options)['results']

    def names(self, query, **options):
        return [r['name'] for r in self.find(query, **options)]


class Reading(Library):
    def test_wav_facts_and_text(self):
        ixml = chunk(b'iXML', b'<BWFXML><KEYWORDS>iron, rusty, gate</KEYWORDS><PROJECT>secret</PROJECT></BWFXML>')
        xmp = chunk(b'_PMX', b'<x><dc:description><rdf:Alt><rdf:li xml:lang="x">A &amp; B</rdf:li></rdf:Alt></dc:description></x>')
        tag = chunk(b'id3 ', id3(('TIT2', b'\x01' + 'Höhle'.encode('utf-16')), ('COMM', b'\0eng\0deep cave')))
        p = wav(self.root / 'a.wav', 0.5, 8000, 2, 24, extra=bext('Old gate') + info_list(IKEY='door, creak', ICMT='odd') + ixml + xmp + tag)
        r = read.read(p)
        self.assertEqual((r['duration'], r['rate'], r['channels'], r['bits'], r['codec']), (0.5, 8000, 2, 24, 'pcm'))
        self.assertEqual(r['tags']['description'], ['Old gate', 'A & B'])
        self.assertEqual(r['tags']['keywords'], ['door, creak', 'iron, rusty, gate'])
        self.assertEqual(r['tags']['comment'], ['odd', 'deep cave'])
        self.assertEqual(r['tags']['title'], ['Höhle'])
        self.assertNotIn('secret', json.dumps(r['tags']))

    def test_wav_with_a_wrong_data_size(self):
        r = read.read(wav(self.root / 'a.wav', 0.5, 8000, data_size=0xFFFFFFFF))
        self.assertAlmostEqual(r['duration'], 0.5)

    def test_mp3_and_ogg(self):
        mp3(self.root / 'a.mp3', 100, id3(('TIT2', b'\0Boom')))
        r = read.read(self.root / 'a.mp3')
        self.assertAlmostEqual(r['duration'], 100 * 1152 / 44100, places=1)
        self.assertEqual((r['rate'], r['codec'], r['tags']['title']), (44100, 'mp3', ['Boom']))
        ogg(self.root / 'b.ogg')
        r = read.read(self.root / 'b.ogg')
        self.assertEqual((r['duration'], r['channels'], r['codec'], r['tags']['title']), (2.0, 2, 'vorbis', ['Soft Chime']))

    def test_a_broken_file_is_kept_with_its_error(self):
        wav(self.root / 'good.wav')
        (self.root / 'bad.wav').write_bytes(b'not a sound at all')
        self.assertIn('1 unreadable', self.index())
        self.assertIn('not a wav', search.info(self.db, 'bad.wav')['error'])


class Words(unittest.TestCase):
    def test_split(self):
        self.assertEqual(words.split_words('OakWorksSFX_WoodenDoor-02'), 'Oak Works SFX Wooden Door 02')
        self.assertEqual(words.split_words("Don't"), 'Dont')

    def test_family(self):
        for name, family in {
                'Gunshot B 001': 'Gunshot B', 'Gate Groan 3_3': 'Gate Groan', 'Owl Sleepy C': 'Owl Sleepy', 'plop2': 'plop',
                'tin cup 10 reverb': 'tin cup reverb', 'Beep, Tall (123), UI SFX': 'Beep, Tall, UI SFX',
                'Jar Drop - 01 [001234]': 'Jar Drop', 'Hero_Otto_Oh_1_(Q)': 'Hero Otto Oh', '7- Studio- Down': 'Studio- Down',
                '9mm Shot 3': '9mm Shot', 'Synth 120 BPM 02': 'Synth 120 BPM', 'Big Bell L2': 'Big Bell', '57': '57', 'C': 'C'}.items():
            self.assertEqual(words.family_name(name), family)

    def test_format_words(self):
        same = {words.format_free(n) for n in ('Hit_01', 'Hit 01 48kHz', 'hit_01_24bit', 'Hit 01 [HQ MP3]')}
        self.assertEqual(same, {'hit 01'})
        self.assertNotEqual(words.format_free('Alert 16-Bit', style=True), words.format_free('Alert 32-Bit', style=True))
        self.assertIn('wave', words.format_free('Ocean Wave'))

    def test_kinds(self):
        kind = lambda folders, name, seconds=1, **k: words.kind_of(folders, name, seconds, **k)[0]
        self.assertEqual(kind(['FX', 'Doors'], 'Slam'), 'sfx')
        self.assertEqual(kind(['Music', 'Pack', 'SFX'], 'Dice'), 'sfx')
        self.assertEqual(kind(['Music', 'Ambient Meadow'], 'Rise'), 'ambience')
        self.assertEqual(kind(['FX'], 'Orc Scream 2'), 'vocal')
        self.assertEqual(kind(['FX'], 'Robot_Voice_Good_Day'), 'speech')
        self.assertEqual(kind(['FX'], 'Bass Loop 120BPM'), 'music')
        rules = [('odd/', 30, 'music')]
        self.assertEqual(kind(['FX'], 'x', 60, rules=rules, path='Odd\\x.wav'), 'music')
        self.assertEqual(kind(['FX'], 'x', 2, rules=rules, path='Odd\\x.wav'), 'sfx')

    def test_clean_text(self):
        self.assertEqual(words.clean_text('All files are Copyright Somebody'), ('', ''))
        self.assertEqual(words.clean_text('16bit 44.1khz'), ('', ''))
        self.assertEqual(words.clean_text('Description: A wet thud. Ideal for horror games. Keywords: wet, thud'), ('A wet thud.', 'wet, thud'))
        self.assertEqual(words.clean_text('door, wood, slam'), ('', 'door, wood, slam'))

    def test_segment(self):
        self.assertEqual(words.segment('cupsandsaucers', {'cups', 'and', 'saucers', 'sauce'}), 'cups and saucers')
        self.assertEqual(words.segment('xyzzy', {'bow'}), '')


class Indexing(Library):
    def make(self):
        """Two shelves (FX, Music), a loose folder, files in the root."""
        for i in range(1, 5):
            wav(self.root / 'FX' / 'Guns' / f'Gunshot B {i:03}.wav', 0.2 + i / 100, tone=300 + i)
        for folder, rate in (('44_1kHz-16bit', 8000), ('96kHz-16bit', 16000)):
            wav(self.root / 'FX' / 'doors' / folder / 'Wooden Door Slam 1.wav', 0.5, rate, extra=info_list(IKEY='castle, oak, shut'))
        mp3(self.root / 'FX' / 'doors' / 'MP3' / 'Wooden Door Slam 1.mp3', 19)
        wav(self.root / 'Music' / 'Calm' / 'River Theme.wav', 3, tone=200)
        wav(self.root / 'Music' / 'Wild' / 'Storm Theme.wav', 3, tone=210)
        (self.root / 'FX' / 'Guns' / 'License Agreement.pdf').write_bytes(b'x')

    def test_packs_versions_and_variations(self):
        self.make()
        self.index()
        self.assertEqual([p['path'] for p in search.find_packs(self.db)], ['FX/doors', 'FX/Guns', 'Music/Calm', 'Music/Wild'])
        shots = self.find('gunshot')
        self.assertEqual((len(shots), shots[0]['name'], shots[0]['variation_count']), (1, 'Gunshot B', 4))
        self.assertTrue(shots[0]['path'].endswith('Gunshot B 001.wav'))
        doors = self.find('door slam')
        self.assertEqual((len(doors), doors[0]['variation_count']), (1, 1))
        self.assertIn('96kHz', doors[0]['path'])                       # the best version
        self.assertEqual(len(search.info(self.db, str(doors[0]['id']))['same_sound']), 2)
        found = search.search(self.db, 'gunshot')
        self.assertTrue(found['licenses']['Guns'][0].endswith('License Agreement.pdf'))

    def test_a_different_length_is_a_different_sound(self):
        wav(self.root / 'p' / '16bit' / 'Hum.wav', 0.5)
        wav(self.root / 'p' / '24bit' / 'Hum.wav', 2.0)
        self.index()
        self.assertEqual(self.db.execute('SELECT count(DISTINCT sound_id) FROM places').fetchone()[0], 2)

    def test_the_same_take_in_two_packs_is_one_sound(self):
        wav(self.root / 'FX' / 'One' / 'Boom.wav', 0.3, extra=bext('a tag'))
        wav(self.root / 'FX' / 'Two' / 'Other Name.wav', 0.3)
        wav(self.root / 'FX' / 'Two' / 'Boom.wav', 0.3, tone=900)       # same name and length, another sound
        self.index()
        info = search.info(self.db, str(self.root / 'FX' / 'One' / 'Boom.wav'))
        self.assertEqual([Path(s['path']).name for s in info['same_sound']], ['Other Name.wav'])

    def test_incremental(self):
        self.make()
        self.assertIn('9 read', self.index())
        ids = {r['path']: r['id'] for r in self.db.execute('SELECT id, path FROM files')}
        with mock.patch.object(arrange, 'run') as again:
            self.assertIn('0 read (0 unreadable), 0 gone', self.index())
            again.assert_not_called()
        wav(self.root / 'FX' / 'Guns' / 'Gunshot B 001.wav', 0.9)
        (self.root / 'FX' / 'Guns' / 'Gunshot B 002.wav').unlink()
        wav(self.root / 'FX' / 'Guns' / 'Reload.wav')
        self.db.execute('INSERT INTO embeddings VALUES(?,?,?,?)', (ids[os.path.join('FX', 'Guns', 'Gunshot B 001.wav')], 'm', 1, b''))
        self.assertIn('2 read (0 unreadable), 1 gone', self.index())
        shots = self.find('gunshot')[0]
        self.assertEqual((shots['variation_count'], shots['duration']), (3, 0.9))
        self.assertEqual(len(self.find('reload')), 1)
        for r in self.db.execute('SELECT id, path FROM files'):
            self.assertEqual(r['id'], ids.get(r['path'], r['id']))      # ids stay
        self.assertEqual(self.db.execute('SELECT count(*) FROM embeddings').fetchone()[0], 0)

    def test_interrupted_and_run_again(self):
        self.make()
        with mock.patch.object(index, 'BATCH', 4):
            with mock.patch.object(index, '_read', side_effect=[index._read(str(self.root), p) for p in sorted(index.walk(str(self.root))[0])][:4]
                                   + [KeyboardInterrupt]):
                with self.assertRaises(BaseException):
                    self.index(threads=1)
            self.db.rollback()
            self.assertEqual(self.db.execute('SELECT count(*) FROM files').fetchone()[0], 4)
            self.assertIn('5 read', self.index())
        self.assertEqual(self.find('gunshot')[0]['variation_count'], 4)

    def test_an_empty_or_other_root_changes_nothing(self):
        self.make()
        self.index()
        shutil.move(self.root, self.folder / 'away')
        self.root.mkdir()
        with self.assertRaises(SystemExit):
            self.index()
        with self.assertRaises(SystemExit):
            index.run(self.db, str(self.folder / 'away'), say=lambda t: None)
        self.assertEqual(self.db.execute('SELECT count(*) FROM files').fetchone()[0], 9)

    def test_the_library_is_not_written(self):
        self.make()
        state = lambda: {p: (p.stat().st_size, p.stat().st_mtime_ns) for p in self.root.rglob('*')}
        before = state()
        self.index()
        measure.run(self.db, processes=1, say=lambda t: None)
        self.assertEqual(state(), before)

    def test_repeated_text_is_dropped(self):
        for i, name in enumerate(('Axe', 'Bat', 'Cup', 'Dog', 'Egg', 'Fan', 'Gem', 'Hat', 'Ink')):
            wav(self.root / 'p' / f'{name}.wav', 0.1 + i / 100, extra=bext('From the zebra collection') + info_list(ICMT='Striped giraffe' if i == 0 else ''))
        self.index()
        self.assertEqual(self.names('zebra'), [])
        self.assertEqual(self.names('giraffe'), ['Axe'])

    def test_catalogues(self):
        wav(self.root / 'p' / 'sounds' / 'A1.wav', 0.2)
        wav(self.root / 'q' / 'B1.wav', 0.3)
        (self.root / 'p' / 'list.csv').write_text('Filename,Description,Keywords\nA1.wav,"A rusty hinge, slow","door, hinge"\n', 'utf-8')
        cell = lambda at, text: f'<c r="{at}" t="inlineStr"><is><t>{text}</t></is></c>'
        with zipfile.ZipFile(self.root / 'q' / 'list.xlsx', 'w') as z:
            z.writestr('xl/worksheets/sheet1.xml', '<worksheet xmlns="x"><sheetData><row>' + cell('A1', 'Filename') + cell('C1', 'Keywords')
                       + '</row><row>' + cell('A2', 'B1.wav') + cell('C2', 'owl, hoot') + '</row></sheetData></worksheet>')
        self.index()
        self.assertEqual(self.names('rusty hinge'), ['A1'])
        self.assertEqual(self.names('owl'), ['B1'])
        self.assertEqual(search.info(self.db, 'A1.wav')['catalogue']['keywords'], 'door, hinge')


class Searching(Library):
    def setUp(self):
        super().setUp()
        for path, seconds in {
                'FX/Doors/Wooden Door Slam.wav': 1, 'FX/Doors/Metal Door Slam.wav': 1.1, 'FX/Doors/Wooden Door Creak.wav': 4,
                'FX/Voices/Goblin Scream.wav': 1.2, 'FX/Voices/Goblin Voice Hello.wav': 1.3, 'Music/Tunes/Goblin March Theme.wav': 5,
                'Music/Other/PowerUp Song.wav': 2}.items():
            wav(self.root / path, seconds, tone=200 + 100 * seconds)
        self.index()

    def test_more_words_matched_come_first(self):
        self.assertEqual(self.names('wooden door slam')[0], 'Wooden Door Slam')
        self.assertEqual(self.find('the sound of a wooden door slam')[0]['match'], 1)
        self.assertLess(self.find('wooden door slam')[1]['match'], 1)

    def test_vocabulary_and_joined_words(self):
        self.assertIn('Wooden Door Slam', self.names('shut') + self.names('close'))
        self.assertEqual(self.names('power up')[0], 'PowerUp Song')

    def test_filters(self):
        self.assertEqual(len(self.find('goblin')), 3)
        self.assertEqual(self.names('goblin', kind='music'), ['Goblin March Theme'])
        self.assertEqual(self.names('goblin', kind='vocal'), ['Goblin Scream'])
        self.assertEqual(len(self.find('goblin', kind='voice')), 2)
        self.assertEqual(self.names('door', min_duration=2), ['Wooden Door Creak'])
        self.assertEqual(len(self.find('door', max_duration=2)), 2)
        self.assertEqual(len(self.find('door', limit=1)), 1)
        self.assertEqual(self.names('goblin', pack='tunes'), ['Goblin March Theme'])

    def test_odd_queries_do_not_fail(self):
        for query in ('"', 'door" OR name:*', 'NOT', '(', 'the', "goblin's", '***', 'zzz'):
            self.find(query)

    def test_command_line(self):
        def run(*args):
            out = io.TextIOWrapper(io.BytesIO(), 'utf-8')
            with contextlib.redirect_stdout(out), contextlib.redirect_stderr(io.TextIOWrapper(io.BytesIO(), 'utf-8')):
                code = cli.main([*args, '--db', str(self.db_path)])
            out.seek(0)
            return code, out.read()
        code, text = run('search', 'wooden', 'door')
        self.assertEqual(code, 0)
        self.assertIn(str(self.root / 'FX' / 'Doors' / 'Wooden Door Slam.wav'), text)
        self.assertEqual(len(json.loads(run('search', 'goblin', '--json')[1])['results']), 3)
        self.assertEqual(run('search', 'zzzz')[0], 1)
        self.assertIn('Doors', run('info', 'Wooden Door Slam.wav')[1])
        self.assertIn('FX/Doors', run('packs')[1])
        self.assertIn('files: 7', run('stats')[1])


class Measuring(Library):
    def one(self, **options):
        r = read.read(wav(self.root / 'a.wav', **options))
        values = measure.measure(str(self.root / 'a.wav'), r['data_at'], r['data_size'], r['rate'], r['channels'], r['bits'], r['codec'])
        return dict(zip(('peak', 'loudness', 'start', 'attack', 'tail', 'brightness', 'partial'), values))

    def test_a_tone(self):
        # BS.1770: a 997 Hz sine at full scale in one channel is -3.01 LUFS.
        for bits in (16, 24, 32):
            m = self.one(seconds=2, rate=48000, bits=bits, tone=997, level=1.0)
            self.assertAlmostEqual(m['peak'], 0, delta=0.05)
            self.assertAlmostEqual(m['loudness'], -3.01, delta=0.2)
            self.assertAlmostEqual(m['brightness'], 997, delta=30)

    def test_silence_before_the_sound(self):
        m = self.one(seconds=1, rate=48000, silence=0.4)
        self.assertAlmostEqual(m['start'], 0.4, delta=0.005)
        self.assertLess(m['attack'], 0.02)
        self.assertAlmostEqual(m['start'] + m['attack'] + m['tail'], 1, delta=0.6)

    @unittest.skipUnless(measure._others(), 'needs soundfile')
    def test_an_ogg_measures_like_its_wav(self):
        import numpy as np
        import soundfile
        t = np.arange(48000) / 48000
        x = np.where(t < 0.3, 0, 0.5 * np.sin(2 * np.pi * 997 * t) * np.exp(-8 * (t - 0.3))).astype(np.float32)
        for name in ('a.wav', 'a.ogg'):
            soundfile.write(self.root / name, x, 48000)
        w = read.read(self.root / 'a.wav')
        plain = measure.measure(str(self.root / 'a.wav'), w['data_at'], w['data_size'], 48000, 1, w['bits'], 'pcm')
        other = measure.measure(str(self.root / 'a.ogg'), None, None, 48000, 1, None, 'vorbis')
        for a, b, near in zip(plain, other, (1, 0.5, 0.02, 0.05, 0.05, 60, 0)):
            self.assertAlmostEqual(a, b, delta=near)

    def test_only_silence(self):
        self.assertIsNone(self.one(seconds=0.1, level=0)['loudness'])

    def test_run_is_resumable(self):
        for i in range(3):
            wav(self.root / f'{"xyz"[i]}q.wav', 0.1 + i / 10)
        self.index()
        said = []
        measure.run(self.db, limit=2, processes=1, say=said.append)
        measure.run(self.db, processes=1, say=said.append)
        self.assertIn('1 sounds to measure', said[2])
        self.assertIn('loudness', search.info(self.db, 'xq.wav')['measured'])


class Embedding(Library):
    def test_put_missing_nearest(self):
        for i, name in enumerate(('one', 'two', 'six')):
            wav(self.root / 'FX' / f'{name}.wav', 0.1 + i / 10)
        self.index()
        todo = embed.missing(self.db, 'm1')
        self.assertEqual(len(todo), 3)
        (a, _), (b, _), (c, _) = todo
        embed.put(self.db, 'm1', {a: [1, 0], b: [3, 3]})
        self.assertEqual([i for i, _ in embed.missing(self.db, 'm1')], [c])
        self.assertEqual(len(embed.missing(self.db, 'm2')), 3)
        self.assertEqual([i for i, _ in embed.nearest(self.db, 'm1', [2, 0.1])], [a, b])


class FakeModel:
    """Two directions: the first is 'wet', the second 'dry'."""
    name, rate = embed.MODEL, 8000

    def text(self, texts):
        return [[float('wet' in t), float('dry' in t), 0.1] for t in texts]


class Listening(Library):
    """Search by sound, with a made-up model: what is tested is everything around it."""
    def setUp(self):
        super().setUp()
        for i in range(40):
            wav(self.root / 'FX' / 'Plain' / f'{"abcdefgh"[i % 8]}{"klmno"[i // 8]}q.wav', 0.05 + i / 100)
        wav(self.root / 'FX' / 'Odd' / 'Odd Sound 91.wav', 0.9)
        wav(self.root / 'FX' / 'Odd' / 'Wet Thud.wav', 0.8)
        wav(self.root / 'FX' / 'Odd' / 'Splat 1.wav', 0.7)
        wav(self.root / 'FX' / 'Odd' / 'Splat 2.wav', 0.71)
        wav(self.root / 'Music' / 'Tune Song.wav', 0.6)
        self.index()
        self.vectors = {'Odd Sound 91': [1, 0, 0], 'Splat 1': [0.2, 1, 0], 'Splat 2': [0.98, 0.1, 0]}
        self.heard = []
        self.listen()

    def listen(self, **options):
        said = []

        def hear(model, waves):
            return [w[0] for w in waves]

        def read_sound(path, rate):
            self.heard.append(Path(path).stem)
            if Path(path).stem == self.broken:
                raise ValueError('broken')
            return [__import__('numpy').array(self.vectors.get(Path(path).stem, [0.1, 0.1, 1]), 'f4')]
        with self.db:
            store.put(self.db, f'usual words {embed.MODEL}', '[0, 0, 0.1]')
        embed.run(self.db, FakeModel(), read_sound, hear, say=said.append, **options)
        return ' '.join(said)

    broken = ''

    def ask(self, text, model):
        return FakeModel().text([text])[0]

    def search(self, query, **options):
        with mock.patch.object(ear, 'ask', self.ask):
            return search.search(self.db, query, **options)

    def test_music_is_left_out_and_nothing_is_heard_twice(self):
        self.assertEqual(len(self.heard), 44)
        self.assertNotIn('Tune Song', self.heard)
        self.heard.clear()
        self.assertIn('0 sounds to hear', self.listen())
        wav(self.root / 'FX' / 'Odd' / 'Wet Thud.wav', 0.85)                    # changed
        wav(self.root / 'FX' / 'Odd' / 'New.wav', 0.95)
        self.index()
        self.listen()
        self.assertEqual(sorted(self.heard), ['New', 'Wet Thud'])

    def test_stopped_and_run_again_and_a_broken_file(self):
        with self.db:
            self.db.execute('DELETE FROM embeddings')
        self.heard.clear()
        self.listen(limit=10)
        self.assertEqual(self.db.execute('SELECT count(*) FROM embeddings').fetchone()[0], 10)
        self.broken = 'hoq'
        said = self.listen()
        self.assertIn('34 sounds to hear', said)
        self.assertIn('could not hear', said)
        self.assertEqual(embed.missing(self.db), [])                  # not tried at every run
        self.assertNotIn('hoq', ' '.join(r['name'] for r in self.search('wet', limit=100)['results']))
        self.assertIn('0 sounds to hear', self.listen())
        wav(self.root / 'FX' / 'Plain' / 'hoq.wav', 0.335)                  # changed: tried again
        self.index()
        self.assertEqual(len(embed.missing(self.db)), 1)

    def test_a_weak_name_is_found_by_its_sound(self):
        found = self.search('wet')['results']
        self.assertEqual((found[0]['name'], found[0]['found_by']), ('Wet Thud', 'words'))      # a clear name still wins
        by_sound = {r['name']: r for r in found[1:]}
        self.assertEqual(by_sound['Odd Sound']['found_by'], 'sound')
        self.assertEqual(by_sound['Splat']['variation_count'], 2)                              # a set counts by its best sound
        self.assertNotIn('Odd Sound', ' '.join(self.names('wet', listen=False)))

    def test_filters_hold_for_sounds_too(self):
        self.assertEqual(self.search('wet', max_duration=0.1)['results'], [])
        self.assertEqual(self.search('wet', kind='vocal')['results'], [])

    def test_without_the_model_it_is_the_words_alone(self):
        before = search.search(self.db, 'wet thud', listen=False)
        with mock.patch.object(ear, 'ask', lambda *a: None):
            without = search.search(self.db, 'wet thud')
        self.assertFalse(without['listened'])
        self.assertEqual(without, before)
        self.assertNotIn('found_by', before['results'][0])

    def test_an_older_index_is_repacked(self):
        with self.db:
            self.db.execute('ALTER TABLE embeddings RENAME TO newer')
            self.db.execute('CREATE TABLE embeddings(file_id INTEGER, model TEXT, dim INTEGER, vector BLOB, PRIMARY KEY(file_id, model)) WITHOUT ROWID')
            self.db.execute('INSERT INTO embeddings SELECT * FROM newer')
            self.db.execute('DROP TABLE newer')
        before = [tuple(r) for r in self.db.execute('SELECT * FROM embeddings ORDER BY file_id')]
        for _ in range(2):
            store.repack_embeddings(self.db)
        self.assertEqual([tuple(r) for r in self.db.execute('SELECT * FROM embeddings ORDER BY file_id')], before)
        self.assertNotIn('WITHOUT', self.db.execute("SELECT sql FROM sqlite_master WHERE name='embeddings'").fetchone()[0])

    def test_no_vectors_never_ask_for_the_model(self):
        with self.db:
            self.db.execute('DELETE FROM embeddings')
        with mock.patch.object(ear, 'ask', side_effect=AssertionError):
            self.assertFalse(search.search(self.db, 'wet')['listened'])

    def test_like(self):
        found = search.like(self.db, 'Odd Sound 91.wav', limit=2)
        self.assertEqual(found['results'][0]['name'], 'Splat')
        self.assertGreater(found["results"][0]["like"], 0.5)
        with self.assertRaises(SystemExit):
            search.like(self.db, 'Tune Song.wav')

    def test_long_sounds_are_heard_in_pieces(self):
        self.assertEqual(listen.spans(0.4), [(0.0, 0.4)])
        self.assertEqual(listen.spans(30), [(0.0, 30)])
        self.assertEqual(listen.spans(31), [(0, 10), (7, 10), (14, 10), (21, 10)])
        self.assertEqual([round(a) for a, _ in listen.spans(600)], [0, 118, 236, 354, 472, 590])


class Helper(unittest.TestCase):
    """The process that keeps the text model, here in a thread and with a made-up model."""
    def setUp(self):
        self.folder = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.folder, ignore_errors=True)
        self.address = self.folder / 'data' / 'ear.json'
        (self.folder / 'data').mkdir()
        for patch in (mock.patch.dict(os.environ, {'SOUNDS_HOME': str(self.folder)}), mock.patch.object(ear, '_python', lambda: None)):
            patch.start()
            self.addCleanup(patch.stop)

    def serve(self, idle):
        thread = threading.Thread(target=ear.serve, args=(FakeModel(), idle), daemon=True)
        thread.start()
        while not self.address.exists():
            time.sleep(0.01)
        return thread

    def test_answers_then_goes_away_when_idle(self):
        thread = self.serve(0.5)
        self.assertEqual(ear.ask('wet'), [1.0, 0.0, 0.1])
        self.assertIsNone(ear.ask('wet', model='another model'))
        thread.join(5)
        self.assertFalse(thread.is_alive())
        self.assertFalse(self.address.exists())
        self.assertIsNone(ear.ask('wet'))

    def test_only_who_has_the_key(self):
        self.serve(1)
        kept = json.loads(self.address.read_text())
        self.address.write_text(json.dumps({**kept, 'key': 'wrong'}))
        self.assertIsNone(ear.ask('wet'))
        self.address.write_text('not json')
        self.assertIsNone(ear.ask('wet'))
        self.address.write_text(json.dumps(kept))
        self.assertEqual(ear.ask('dry')[1], 1.0)


def float_wav(path, peak=1.5, seconds=0.2, rate=8000, extra=b''):
    frames = round(seconds * rate)
    body = b''.join(struct.pack('<f', peak * math.sin(2 * math.pi * 300 * i / rate)) for i in range(frames))
    fmt = struct.pack('<HHIIHH', 3, 1, rate, rate * 4, 4, 32)
    inside = b'WAVE' + chunk(b'fmt ', fmt) + chunk(b'fact', struct.pack('<I', frames)) + chunk(b'data', body) + extra
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(b'RIFF' + struct.pack('<I', len(inside)) + inside)
    return path


def lossy(path, seconds=0.5, rate=44100, fmt='MP3'):
    import numpy as np
    import soundfile
    t = np.arange(round(seconds * rate)) / rate
    path.parent.mkdir(parents=True, exist_ok=True)
    soundfile.write(str(path), 0.6 * np.sin(2 * np.pi * 330 * t), rate, format=fmt)
    return path


RULES = {'FX/Doors': 'SFX/Oak Works/Castle Doors', 'FX/Guns': 'SFX/Other/Guns', 'Music/Calm': 'Music/Quiet House/Calm Themes',
         'reaper': 'Projects/reaper', '': 'Unsorted/Loose files'}


@unittest.skipUnless(measure._others(), 'needs soundfile')
class Flac(Library):
    """`sounds flac`: plan, run, repoint, on a small library with every case."""
    def make(self):
        r = self.root
        doors = r / 'FX' / 'Doors'
        # One sound in three forms: 24-bit WAV (kept), 16-bit WAV and mp3 in format folders (left out).
        wav(doors / 'WAV 24bit' / 'Door Slam 01.wav', 0.5, 16000, bits=24, extra=bext('oak door slammed shut') + info_list(IKEY='castle'))
        wav(doors / 'WAV 16bit' / 'Door Slam 01.wav', 0.5, 16000)
        lossy(doors / 'MP3' / 'Door Slam 01.mp3', 0.5, 16000)
        wav(doors / 'WAV 24bit' / 'Door Slam 02.wav', 0.6, 16000, bits=24, tone=500)        # a numbered take: kept
        wav(doors / 'WAV 24bit' / 'Door Creak 8-bit.wav', 0.3, bits=8)
        float_wav(doors / 'WAV 24bit' / 'Door Boom.wav', peak=1.5)                         # over full scale: scaled down
        (doors / 'License.txt').write_text('free to use')
        (doors / 'WAV 24bit' / 'Door Slam 01.wav.meta').write_text('unity')
        guns = r / 'FX' / 'Guns'
        lossy(guns / 'Pistol Shot.mp3', 0.4)                                                # lossy only: decoded to FLAC
        lossy(guns / 'Rifle Shot.ogg', 0.4, fmt='OGG')
        wav(guns / 'Boom.wav', 0.3)
        (guns / 'Broken.mp3').write_bytes(b'not a sound at all' * 50)                       # unreadable: copied as it is
        wav(r / 'Music' / 'Calm' / 'Boom.wav', 0.3)                                         # the same take in another pack: kept there too
        wav(r / 'Music' / 'Calm' / 'River Theme.wav', 1, tone=200)
        wav(r / 'reaper' / 'Media' / 'take 1.wav', 0.2)
        (r / 'reaper' / 'song.rpp').write_text('<REAPER_PROJECT>')
        wav(r / 'Loose Hit.wav', 0.2, tone=700)
        (r / '.DS_Store').write_bytes(b'junk')
        self.index()
        self.target = self.folder / 'library'

    def plan(self, **options):
        result = flac.plan(self.db, str(self.target), rules=RULES, **options)
        return result, {i['src'].replace(os.sep, '/'): i for i in result['items']}

    def run_plan(self, result, **options):
        self.plan_file = str(self.folder / 'plan.json')
        flac.write_plan(result, self.plan_file)
        self.state = str(self.folder / 'state.db')
        return flac.run(self.plan_file, str(self.root), str(self.target), self.state, str(self.folder / 'flac.log'), workers=2,
                        say=lambda _: None, **options)

    def test_plan(self):
        self.make()
        result, items = self.plan()
        self.assertEqual(result['missing'], {})
        kept = items['FX/Doors/WAV 24bit/Door Slam 01.wav']
        self.assertEqual((kept['action'], kept['dst']), ('flac', r'SFX\Oak Works\Castle Doors\Door Slam 01.flac'.replace('\\', os.sep)))
        for form in ('FX/Doors/WAV 16bit/Door Slam 01.wav', 'FX/Doors/MP3/Door Slam 01.mp3'):
            self.assertEqual((items[form]['action'], items[form]['kept']), ('dropped', kept['src']))
        self.assertEqual(items['FX/Doors/WAV 24bit/Door Slam 02.wav']['action'], 'flac')
        self.assertEqual(items['FX/Doors/WAV 24bit/Door Creak 8-bit.wav']['action'], 'flac')
        self.assertEqual(items['FX/Doors/WAV 24bit/Door Boom.wav']['action'], 'float')
        self.assertEqual(items['FX/Guns/Pistol Shot.mp3']['action'], 'lossy')
        self.assertEqual(items['FX/Guns/Rifle Shot.ogg']['action'], 'lossy')
        self.assertEqual(items['FX/Guns/Broken.mp3']['action'], 'copy')
        self.assertEqual(items['Music/Calm/Boom.wav']['action'], 'flac')            # identical to FX/Guns/Boom.wav, another pack
        self.assertEqual(items['FX/Doors/License.txt']['dst'], os.path.join('SFX', 'Oak Works', 'Castle Doors', 'License.txt'))
        self.assertEqual(items['FX/Doors/WAV 24bit/Door Slam 01.wav.meta']['action'], 'skipped')
        self.assertEqual(items['reaper/Media/take 1.wav']['dst'], os.path.join('Projects', 'reaper', 'Media', 'take 1.wav'))
        self.assertEqual(items['reaper/Media/take 1.wav']['action'], 'copy')
        self.assertEqual(items['Loose Hit.wav']['dst'], os.path.join('Unsorted', 'Loose files', 'Loose Hit.flac'))
        self.assertNotIn('.DS_Store', items)
        self.assertEqual(result['summary']['files']['dropped'], 2)

    def test_a_pack_with_no_line_is_named(self):
        self.make()
        result = flac.plan(self.db, str(self.target), rules={k: v for k, v in RULES.items() if k != 'FX/Guns'})
        self.assertEqual(list(result['missing']), ['FX/Guns'])
        self.assertTrue(result['missing']['FX/Guns'].startswith('SFX/'))

    def test_clashes_and_long_paths(self):
        wav(self.root / 'FX' / 'Doors' / 'A' / 'Hit.wav', 0.2)
        wav(self.root / 'FX' / 'Doors' / 'A [WAV]' / 'Hit.wav', 0.4, tone=600)       # not the same sound: kept, named apart
        long = 'Very Long Name Of A Sound Effect That Goes On And On And On - Variation Number ' * 2
        from soundsearch.config import long_path
        for i in (1, 2):
            made = wav(self.folder / f'long{i}.wav', 0.2, tone=300 + 50 * i)
            there = long_path(str(self.root / 'FX' / 'Doors' / ('Folder With A Long Name ' * 4).strip() / f'{long}{i:02}.wav'))
            os.makedirs(os.path.dirname(there), exist_ok=True)
            os.replace(made, there)
        wav(self.root / 'FX' / 'Guns' / 'x.wav', 0.2)
        self.index()
        self.target = self.folder / 'library'
        result, items = self.plan()
        dsts = sorted(Path(i['dst']).name for i in items.values() if 'dst' in i and Path(i['dst']).stem.startswith('Hit'))
        self.assertEqual(dsts, ['Hit (2).flac', 'Hit.flac'])
        longs = [i['dst'] for i in items.values() if 'Variation' in i.get('dst', '')]
        self.assertEqual(len(longs), 2)
        for d in longs:
            self.assertLessEqual(len(os.path.join(str(self.target), d)), layout.LONGEST)
        self.assertEqual(sorted(Path(d).stem[-2:] for d in longs), ['01', '02'])      # the take number survives the cut

    def test_run_checks_and_carries_text(self):
        import numpy as np
        import soundfile
        self.make()
        result, items = self.plan()
        counts = self.run_plan(result)
        self.assertEqual(set(counts), {'ok'})                                          # Broken.mp3 too: copied as planned
        out = lambda src: self.target / items[src]['dst']
        door = out('FX/Doors/WAV 24bit/Door Slam 01.wav')
        facts = read.read(str(door))
        self.assertEqual((facts['codec'], facts['bits'], facts['rate']), ('flac', 24, 16000))
        self.assertIn('oak door slammed shut', facts['tags']['description'])
        self.assertIn('castle', facts['tags']['keywords'])
        # flac --keep-foreign-metadata's riff blocks: header, chunks, data header, then the samples give back the WAV byte for byte.
        blocks, at = [], 4
        raw = door.read_bytes()
        while True:
            kind, n = raw[at] & 0x7F, int.from_bytes(raw[at + 1:at + 4], 'big')
            if kind == 2 and raw[at + 4:at + 8] == b'riff':
                blocks.append(raw[at + 8:at + 4 + n])
            last, at = raw[at] & 0x80, at + 4 + n
            if last:
                break
        samples, _ = soundfile.read(str(door), dtype='int32')
        pcm = (samples >> 8).astype('<i4').view(np.uint8).reshape(-1, 4)[:, :3].tobytes()
        rebuilt = b''.join(b + (pcm if b[:4] == b'data' else b'') for b in blocks)
        self.assertEqual(rebuilt, (self.root / 'FX' / 'Doors' / 'WAV 24bit' / 'Door Slam 01.wav').read_bytes())
        creak, _ = soundfile.read(str(out('FX/Doors/WAV 24bit/Door Creak 8-bit.wav')), dtype='int16')
        self.assertEqual(read.read(str(out('FX/Doors/WAV 24bit/Door Creak 8-bit.wav')))['bits'], 8)
        # The float file: 24-bit, scaled to fit, said so.
        boom = out('FX/Doors/WAV 24bit/Door Boom.wav')
        data, _ = soundfile.read(str(boom), dtype='float64')
        self.assertLess(np.abs(data).max(), 1.0)
        self.assertGreater(np.abs(data).max(), 0.99)
        comments = dict(read.comment_list(raw_block(boom, 4)))
        self.assertTrue(comments['SCALED'].startswith('-3.5'))
        self.assertEqual(read.read(str(boom))['bits'], 24)
        # A FLAC measures as its WAV did.
        source = self.root / 'FX' / 'Doors' / 'WAV 24bit' / 'Door Slam 01.wav'
        before, after = (measure.measure(str(f), x['data_at'], x['data_size'], x['rate'], x['channels'], x['bits'], x['codec'])
                         for f, x in ((source, read.read(str(source))), (door, facts)))
        self.assertEqual([round(v, 3) for v in before[:6]], [round(v, 3) for v in after[:6]])
        # Lossy sources: FLAC, marked.
        pistol = read.read(str(out('FX/Guns/Pistol Shot.mp3')))
        self.assertEqual((pistol['codec'], pistol['bits'], pistol['lossy_source']), ('flac', 16, 'mp3'))
        self.assertEqual(read.read(str(out('FX/Guns/Rifle Shot.ogg')))['lossy_source'], 'vorbis')
        # Copied as they are.
        broken = self.target / 'SFX' / 'Other' / 'Guns' / 'Broken.mp3'
        self.assertEqual(broken.read_bytes(), (self.root / 'FX' / 'Guns' / 'Broken.mp3').read_bytes())
        self.assertEqual((self.target / 'Projects' / 'reaper' / 'Media' / 'take 1.wav').read_bytes(),
                         (self.root / 'reaper' / 'Media' / 'take 1.wav').read_bytes())
        self.assertEqual(json.loads((self.target / 'layout.json').read_text())['pack_depth']['SFX'], 3)
        self.assertEqual(list(self.target.rglob('*.part')), [])
        # Run again: nothing to do. A file gone from the new library is done again.
        out('FX/Guns/Boom.wav').unlink()
        self.assertEqual(sum(self.run_plan(result).values()), 1)
        self.assertEqual(sum(self.run_plan(result).values()), 0)

    def test_a_file_that_does_not_convert_is_copied(self):
        self.make()
        src = str(self.root / 'FX' / 'Doors' / 'WAV 24bit' / 'Door Slam 02.wav')
        with mock.patch.object(flac, '_check', side_effect=ValueError('the FLAC does not decode to the source')):
            r = flac.convert(src, str(self.folder / 'x' / 'Door Slam 02.flac'), 'flac')
        self.assertEqual(r['status'], 'copied')
        self.assertIn('does not decode', r['note'])
        self.assertTrue(r['dst'].endswith('Door Slam 02.wav'))
        self.assertEqual(Path(r['dst']).read_bytes(), Path(src).read_bytes())
        self.assertFalse((self.folder / 'x' / 'Door Slam 02.flac.part').exists())

    def test_repoint(self):
        self.make()
        result, items = self.plan()
        kept_id = items['FX/Doors/WAV 24bit/Door Slam 01.wav']['file_id']
        dropped_id = items['FX/Doors/MP3/Door Slam 01.mp3']['file_id']
        embed.put(self.db, 'm1', {kept_id: [1.0, 0.0]})
        self.db.commit()
        self.run_plan(result)
        self.db.close()
        flac.repoint(self.db_path, self.plan_file, self.state, str(self.target), say=lambda _: None)
        self.assertTrue((self.db_path.parent / 'sounds-before-flac.db').exists())
        self.db = store.connect(self.db_path)
        self.addCleanup(self.db.close)
        self.assertEqual(store.get(self.db, 'root'), str(self.target))
        row = self.db.execute('SELECT path, codec FROM files WHERE id=?', (kept_id,)).fetchone()
        self.assertEqual(tuple(row), (os.path.join('SFX', 'Oak Works', 'Castle Doors', 'Door Slam 01.flac'), 'flac'))
        self.assertIsNone(self.db.execute('SELECT 1 FROM files WHERE id=?', (dropped_id,)).fetchone())
        self.assertEqual(self.db.execute('SELECT count(*) FROM embeddings WHERE file_id=?', (kept_id,)).fetchone()[0], 1)
        doors = self.find('door slam')
        self.assertTrue(doors[0]['path'].startswith(str(self.target)))
        self.assertEqual(doors[0]['publisher'], 'Oak Works')
        info = search.info(self.db, str(kept_id))
        self.assertEqual(info['was'], str(self.root / 'FX' / 'Doors' / 'WAV 24bit' / 'Door Slam 01.wav'))
        self.assertEqual(self.db.execute('SELECT source_path FROM files WHERE id=?', (kept_id,)).fetchone()[0], info['was'])
        self.assertNotIn(kept_id, [i for i, _ in embed.missing(self.db, 'm1')])          # nothing to hear again
        self.assertEqual(len(info['left_out']), 2)
        self.assertEqual(search.find_file(self.db, str(self.root / 'FX' / 'Doors' / 'MP3' / 'Door Slam 01.mp3')), kept_id)  # its old path
        self.assertEqual(self.db.execute("SELECT lossy_source FROM files WHERE path LIKE '%Pistol Shot.flac'").fetchone()[0], 'mp3')
        # Indexing the new library again changes nothing.
        before = self.db.execute('SELECT id, path, size FROM files ORDER BY id').fetchall()
        said = []
        index.run(self.db, str(self.target), say=said.append)
        self.assertIn('0 read (0 unreadable), 0 gone', ' '.join(said))
        self.assertEqual([tuple(r) for r in self.db.execute('SELECT id, path, size FROM files ORDER BY id')], [tuple(r) for r in before])
        packs = {p['path']: p['publisher'] for p in search.find_packs(self.db)}
        self.assertEqual(packs['SFX/Oak Works/Castle Doors'], 'Oak Works')
        self.assertEqual(packs['Unsorted/Loose files'], None)
        with self.assertRaises(SystemExit):                                           # once only: the backup is there
            flac.repoint(self.db_path, self.plan_file, self.state, str(self.target), say=lambda _: None)


def raw_block(path, kind):
    raw, at = Path(path).read_bytes(), 4
    while True:
        k, n = raw[at] & 0x7F, int.from_bytes(raw[at + 1:at + 4], 'big')
        if k == kind:
            return raw[at + 4:at + 4 + n]
        if raw[at] & 0x80:
            return None
        at += 4 + n


class Publishers(Library):
    def setUp(self):
        super().setUp()
        (self.root / 'layout.json').write_text(json.dumps({'pack_depth': layout.PACK_DEPTH}))
        wav(self.root / 'SFX' / 'Oak Works' / 'Castle Doors' / 'Door Slam.wav', 0.5)
        wav(self.root / 'SFX' / 'Oak Works' / 'Gates' / 'Gate Slam.wav', 0.5, tone=300)
        wav(self.root / 'SFX' / 'Oak Works' / 'Gates' / 'Gate Creak.wav', 0.6, tone=310)
        wav(self.root / 'SFX' / 'Iron Forge' / 'Anvils' / 'Anvil Slam.wav', 0.5, tone=900)
        wav(self.root / 'Unsorted' / 'Random' / 'Slam Thing.wav', 0.5, tone=700)
        self.index()

    def run_cli(self, *args):
        out = io.TextIOWrapper(io.BytesIO(), 'utf-8')
        with contextlib.redirect_stdout(out):
            code = cli.main([*args, '--db', str(self.db_path)])
        out.seek(0)
        return code, out.read()

    def test_packs_by_publisher(self):
        packs = {p['path']: (p['publisher'], p['title']) for p in search.find_packs(self.db)}
        self.assertEqual(packs['SFX/Oak Works/Gates'], ('Oak Works', 'Gates'))
        self.assertEqual(packs['Unsorted/Random'], (None, 'Random'))
        rows = search.publishers(self.db)
        self.assertEqual([(r['publisher'], r['packs'], r['sounds']) for r in rows], [('Oak Works', 2, 3), ('Iron Forge', 1, 1)])

    def test_search_by_publisher(self):
        self.assertEqual(len(self.find('slam')), 4)
        self.assertEqual(sorted(r['name'] for r in self.find('slam', publisher='oak')), ['Door Slam', 'Gate Slam'])
        self.assertEqual([r['name'] for r in self.find('slam', publisher='ironforge')], ['Anvil Slam'])
        with self.assertRaises(SystemExit):
            self.find('slam', publisher='nobody')

    def test_command_line(self):
        code, text = self.run_cli('publishers')
        self.assertEqual(code, 0)
        self.assertEqual(text.splitlines()[0], 'Oak Works  2 packs, 3 sounds, 0.0 h')
        code, text = self.run_cli('search', 'slam', '--publisher', 'iron', '--words-only')
        self.assertIn('Anvil Slam', text)
        self.assertNotIn('Door Slam', text)
        self.assertIn('by Oak Works', self.run_cli('packs', 'gates')[1])
        self.assertIn('publisher: Oak Works', self.run_cli('info', 'Door Slam.wav')[1])

class Verifying(Flac):
    """`sounds verify`: every file of the old library accounted for, the safety copies made by --fix."""
    def prepare(self):
        self.make()
        result, items = self.plan()
        # Door Slam 02 (0.6 s at 500 Hz) planned as if it were a form of Door Slam 01 (0.5 s at 440 Hz): a dropped form that is another sound.
        slam2 = items['FX/Doors/WAV 24bit/Door Slam 02.wav']
        slam2.update(action='dropped', kept=items['FX/Doors/WAV 24bit/Door Slam 01.wav']['src'])
        del slam2['dst']
        self.run_plan(result)
        self.items = items
        self.db.close()
        flac.repoint(self.db_path, self.plan_file, self.state, str(self.target), say=lambda _: None)

    def verify(self, fix=False):
        report = self.folder / 'report.txt'
        totals = verify.verify(self.db_path, self.plan_file, self.state, str(self.folder / 'verify-state.db'), str(self.folder / 'verify.log'),
                               str(report), str(self.root), str(self.target), workers=2, fix=fix, say=lambda _: None)
        return totals, report.read_text('utf-8')

    def test_accounts_for_every_file_and_fixes(self):
        import numpy as np
        import soundfile
        self.prepare()
        totals, text = self.verify()
        counts = totals['counts']
        self.assertEqual(counts['a ok'], 9)
        self.assertEqual(counts['b ok'], 4)                                 # Broken.mp3, License.txt, the project's wav and rpp
        self.assertEqual(counts['c ok'], 1)                                 # the 16-bit WAV of Door Slam 01
        # Door Slam 02, and the fixture's mp3 of Door Slam 01, which is a tone of 330 Hz against 440: both other sounds.
        self.assertEqual(counts['c flagged, no verified safety copy yet'], 2)
        self.assertEqual(counts['d junk'], 2)                               # the .meta and .DS_Store
        problems = totals['problems']
        self.assertEqual(problems.pop('c flagged without a verified safety copy'), 2)
        self.assertEqual(set(problems.values()), {0})
        self.assertIn('Door Slam 02.wav', text)
        self.assertIn('lengths differ', text)
        # A FLAC that no longer decodes to its source, and a file nothing accounts for.
        boom = self.target / self.items['FX/Guns/Boom.wav']['dst']
        x, rate = soundfile.read(str(boom), dtype='int16')
        soundfile.write(str(boom), np.roll(x, 1), rate, subtype='PCM_16')
        (self.root / 'FX' / 'Doors' / 'notes.xyz').write_bytes(b'kept by hand')
        totals, text = self.verify()
        self.assertEqual(totals['problems']['a/b failed or missing'], 1)
        self.assertEqual(totals['problems']['e not copied'], 1)
        self.assertIn('samples differ', text)
        self.assertIn('notes.xyz', text)
        # --fix: the FLAC made again, the file copied as it was, the other sound beside its kept file.
        totals, text = self.verify(fix=True)
        self.assertEqual(set(totals['problems'].values()), {0}, text)
        self.assertEqual((self.target / 'Unsorted' / 'From old library' / 'FX' / 'Doors' / 'notes.xyz').read_bytes(), b'kept by hand')
        doors = self.target / 'SFX' / 'Oak Works' / 'Castle Doors'
        self.assertEqual(read.read(str(doors / 'Door Slam 01 (alt).flac'))['lossy_source'], 'mp3')      # the mp3, as the run makes one
        alt = doors / 'Door Slam 01 (alt 2).flac'
        self.assertEqual(soundfile.info(str(alt)).frames, 9600)
        self.assertTrue(verify.check_converted(str(self.root / 'FX' / 'Guns' / 'Boom.wav'), str(boom), 'flac')['ok'])
        # The safety copy is its own sound in the index; its old path finds it.
        self.db = store.connect(self.db_path)
        self.addCleanup(self.db.close)
        old = self.root / 'FX' / 'Doors' / 'WAV 24bit' / 'Door Slam 02.wav'
        row = self.db.execute('SELECT id, source_path FROM files WHERE path=?', (str(alt.relative_to(self.target)),)).fetchone()
        self.assertEqual(row['source_path'], str(old))
        self.assertEqual(search.find_file(self.db, str(old)), row['id'])
        self.assertEqual(self.db.execute('SELECT sound_id FROM places WHERE file_id=?', (row['id'],)).fetchone()[0], row['id'])
        self.assertEqual(search.info(self.db, str(row['id']))['was'], str(old))
        self.assertTrue((self.db_path.parent / 'sounds-before-verify.db').exists())
        # Checked again: nothing to do, nothing made twice.
        totals, _ = self.verify(fix=True)
        self.assertEqual(set(totals['problems'].values()), {0})
        self.assertFalse(alt.with_name('Door Slam 01 (alt 3).flac').exists())

    def test_dropped_forms_compared(self):
        import numpy as np
        import soundfile
        rate = 8000
        t = np.arange(rate) / rate
        tone = 0.5 * np.sin(2 * np.pi * 440 * t) * np.exp(-3 * t)
        a = str(self.folder / 'a.wav')
        soundfile.write(a, tone, rate, subtype='PCM_16')
        padded = str(self.folder / 'padded.wav')                                    # an mp3's delay and padding: silence only
        soundfile.write(padded, np.concatenate([np.zeros(640), tone, np.zeros(400)]), rate, subtype='PCM_16')
        r = verify.check_dropped(padded, a)
        self.assertFalse(r['flag'], r)
        self.assertAlmostEqual(r['padding'], 0.13, 2)
        cut = str(self.folder / 'cut.wav')
        soundfile.write(cut, tone[:rate // 2], rate, subtype='PCM_16')
        self.assertIn('lengths differ', verify.check_dropped(cut, a)['why'])
        other = str(self.folder / 'other.wav')
        soundfile.write(other, 0.5 * np.random.default_rng(1).standard_normal(rate) * t, rate, subtype='PCM_16')       # a rising noise
        self.assertIn('sounds different', verify.check_dropped(other, a)['why'])
        louder = str(self.folder / 'louder.ogg')                                    # another format, rate and level: the same sound
        lossy(Path(louder), 1.0, 44100, fmt='OGG')
        same = str(self.folder / 'same.wav')
        soundfile.write(same, 0.3 * np.sin(2 * np.pi * 330 * np.arange(22050) / 22050), 22050, subtype='PCM_24')
        self.assertFalse(verify.check_dropped(louder, same)['flag'])

    def test_a_wider_container_is_caught(self):
        """A 24-bit WAV in 4-byte containers: flac.py reads 3 bytes a sample and its own check agrees with itself; this check does not."""
        frames = 800
        body = b''.join(struct.pack('<i', int(0.5 * math.sin(i / 5) * 2 ** 23) << 8) for i in range(frames))
        fmt = struct.pack('<HHIIHH', 1, 1, 8000, 32000, 4, 24)
        inside = b'WAVE' + chunk(b'fmt ', fmt) + chunk(b'data', body)
        src = self.folder / 'wide.wav'
        src.write_bytes(b'RIFF' + struct.pack('<I', len(inside)) + inside)
        dst = str(self.folder / 'wide.flac')
        made = flac.convert(str(src), dst, 'flac')
        if made['status'] == 'ok':
            r = verify.check_converted(str(src), dst, 'flac')
            self.assertFalse(r['ok'])
        good = wav(self.folder / 'good.wav', 0.1, bits=24)
        flac.convert(str(good), str(self.folder / 'good.flac'), 'flac')
        self.assertTrue(verify.check_converted(str(good), str(self.folder / 'good.flac'), 'flac')['ok'])

    def test_junk_kinds(self):
        self.assertEqual(verify.junk_kind(os.path.join('vo', '__MACOSX', 'x', '._a.wav')), verify.APPLEDOUBLE)
        self.assertEqual(verify.junk_kind(os.path.join('a', '._b.png')), verify.APPLEDOUBLE)
        self.assertIn('Thumbs.db', verify.junk_kind(os.path.join('a', 'Thumbs.db')))
        self.assertIsNone(verify.junk_kind(os.path.join('a', 'readme.txt')))
        self.assertEqual(verify.alt_name(os.path.join('A', 'Hit.flac'), set()), os.path.join('A', 'Hit (alt).flac'))
        self.assertEqual(verify.alt_name(os.path.join('A', 'Hit.flac'), {os.path.join('a', 'hit (alt).flac')}), os.path.join('A', 'Hit (alt 2).flac'))


class Relocating(Library):
    """`sounds relocate`: the library renamed, the index follows; history stays."""
    def test_relocate(self):
        wav(self.root / 'FX' / 'Doors' / 'Slam.wav', 0.3)
        wav(self.root / 'FX' / 'Doors' / 'Creak.wav', 0.4, tone=300)
        (self.root / 'FX' / 'Doors' / 'License.txt').write_text('free')
        self.index()
        ids = [r[0] for r in self.db.execute('SELECT id FROM files')]
        embed.put(self.db, 'm1', {i: [1.0, 0.0] for i in ids})
        sibling = str(self.root) + '2'                                               # not under it, though its name starts the same
        with self.db:
            self.db.execute('UPDATE files SET source_path=? WHERE id=?', (os.path.join(str(self.root), 'old', 'Slam.wav'), ids[0]))
            self.db.execute('INSERT INTO moves VALUES(?,?,?,?,?,?,?,?)', ('old\\Slam.wav', str(self.root), ids[0], 'FX\\Doors\\Slam.wav',
                                                                            'converted', None, None, None))
            self.db.execute('INSERT INTO papers VALUES(?)', (os.path.join(str(self.root), 'FX', 'x.txt'),))
            self.db.execute('INSERT INTO papers VALUES(?)', (os.path.join(sibling, 'y.txt'),))
        before = [tuple(r) for r in self.db.execute('SELECT id, path, size, mtime, source_path FROM files ORDER BY id')]
        self.db.close()
        new = self.folder / 'library'
        os.rename(self.root, new)
        said = []
        changed = relocate.relocate(self.db_path, str(self.root).upper() + os.sep, str(new), say=said.append)
        self.assertEqual(changed, {('meta', 'value'): 1, ('papers', 'path'): 1})
        self.assertTrue((self.db_path.parent / 'sounds-before-relocate.db').exists())
        self.db = store.connect(self.db_path)
        self.addCleanup(self.db.close)
        self.assertEqual(store.get(self.db, 'root'), str(new))
        self.assertEqual([tuple(r) for r in self.db.execute('SELECT id, path, size, mtime, source_path FROM files ORDER BY id')], before)
        self.assertEqual(self.db.execute('SELECT old_root FROM moves').fetchone()[0], str(self.root))
        papers = sorted(r[0] for r in self.db.execute('SELECT path FROM papers'))
        self.assertIn(os.path.join(str(new), 'FX', 'x.txt'), papers)
        self.assertIn(os.path.join(sibling, 'y.txt'), papers)
        said = []
        index.run(self.db, str(new), say=said.append)
        self.assertIn('0 read (0 unreadable), 0 gone', ' '.join(said))
        self.assertEqual(embed.missing(self.db, 'm1'), [])
        self.assertTrue(self.find('slam')[0]['path'].startswith(str(new)))
        self.db.close()
        with self.assertRaises(SystemExit):                                         # the backup of the first one is there
            relocate.relocate(self.db_path, str(new), str(self.folder), say=said.append)
        (self.db_path.parent / 'sounds-before-relocate.db').unlink()
        with self.assertRaises(SystemExit):                                         # the index is not of that root
            relocate.relocate(self.db_path, str(self.root), str(new), say=said.append)
        with self.assertRaises(SystemExit):                                         # no such folder
            relocate.relocate(self.db_path, str(new), str(self.folder / 'nowhere'), say=said.append)

    def test_command_line(self):
        wav(self.root / 'Slam.wav', 0.3)
        self.index()
        self.db.close()
        new = self.folder / 'moved'
        os.rename(self.root, new)
        out = io.TextIOWrapper(io.BytesIO(), 'utf-8')
        with contextlib.redirect_stdout(out):
            self.assertEqual(cli.main(['relocate', str(self.root), str(new), '--db', str(self.db_path)]), 0)
        self.db = store.connect(self.db_path)
        self.addCleanup(self.db.close)
        self.assertEqual(store.get(self.db, 'root'), str(new))


class DataFolder(Library):
    """Your own rules and data beside the tool's."""
    def rule(self, name, text):
        path = self.folder / 'rules' / name
        path.parent.mkdir(exist_ok=True)
        path.write_text(text, 'utf-8')

    def test_without_one_it_says_what_to_do(self):
        with mock.patch.dict(os.environ):
            del os.environ['SOUNDS_HOME']
            with self.assertRaisesRegex(SystemExit, 'SOUNDS_HOME'):
                cli.main(['search', 'door'])
            self.assertIsNone(ear.ask('door'))
            self.assertIn('close gunshot', tags.roles())
            self.assertEqual(verdicts.Log().verdicts, [])
            self.assertEqual(config.db_path('x.db'), Path('x.db'))

    def test_vocabulary_is_added_to(self):
        self.rule('vocabulary.txt', 'slam: shut, wumm\nzorch: laser\n')
        found = search.vocabulary()
        self.assertEqual(found['zorch'], ['laser'])
        self.assertEqual(sorted(found['slam']), ['bang', 'close', 'shut', 'wumm'])       # 'shut' is in both files: once
        self.assertIn('blade', found['sword'])

    def test_roles_take_the_place_of_the_tools_own(self):
        self.rule('roles.txt', '[teapot]\npath = teapot\n[door]\npath = hatch\n')
        found = tags.roles()
        self.assertEqual(list(found)[:2], ['teapot', 'door'])
        self.assertEqual(found['door']['path'].pattern, 'hatch')
        self.assertIn('footstep', found)

    def test_pairs(self):
        self.assertIn('big rather than small', [name for name, _, _ in check.pairs('close gunshot')])
        self.rule('pairs.txt', '[gun]\nwet = a wet gun | a dry gun\n')
        self.assertEqual(check.pairs('close gunshot'), [('wet', 'a wet gun', 'a dry gun')])
        self.assertIn('metallic', [name for name, _, _ in check.pairs(None)])

    def test_kinds(self):
        wav(self.root / 'FX' / 'Owls' / 'Hoo.wav')
        wav(self.root / 'FX' / 'Cups' / 'Clink.wav', 0.3)
        self.index()
        self.assertEqual(self.find('hoo')[0]['kind'], 'sfx')
        self.rule('kinds.txt', 'fx/owls = vocal\n')
        self.index()
        self.assertEqual(self.find('hoo')[0]['kind'], 'vocal')

    def test_the_guide_ends_with_your_own_notes(self):
        (self.folder / 'guide-local.md').write_text('only here\n', 'utf-8')
        out = io.TextIOWrapper(io.BytesIO(), 'utf-8')
        with contextlib.redirect_stdout(out):
            cli.main(['guide'])
        out.seek(0)
        self.assertTrue(out.read().endswith('\nonly here\n'))

    def test_a_pack_name_without_its_publisher(self):
        self.assertEqual(layout.title('FX/castle_doors_oakworks', [], 'Oak Works'), 'Castle Doors')
        self.assertEqual(layout.title('FX/castle_doors', [], 'Oak Works'), 'Castle Doors')


if __name__ == '__main__':
    unittest.main()
