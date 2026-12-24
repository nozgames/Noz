"""`sounds add`: new packs into a small FLAC library, both made here. Needs the environment; skipped without it."""
import json
import os
import re
import sqlite3
import unittest
import zipfile
from pathlib import Path
from unittest import mock

from soundsearch import add, embed, flac, index, read, search, store

try:
    from .test_export import ENVIRONMENT
    from .test_sounds import Library, float_wav, info_list, lossy, wav
except ImportError:                                      # discover -s tests: the folder is the top
    from test_export import ENVIRONMENT
    from test_sounds import Library, float_wav, info_list, lossy, wav

BY = dict(IART='Oak Works')


@unittest.skipUnless(ENVIRONMENT, 'needs the environment')
class Adding(Library):
    def setUp(self):
        super().setUp()
        (self.root / 'layout.json').write_text(json.dumps({'pack_depth': {'SFX': 3, 'Ambience': 3, 'Voice': 3, 'Music': 3}}))
        for i, name in enumerate(('Old Bell 1', 'Old Bell 2', 'Old Bell 3')):
            self.bell(self.root / 'SFX' / 'Oak Works' / 'Old Bells' / f'{name}.flac', i)
        self.index()
        self.new = self.folder / 'new'
        listen = mock.patch.object(embed, 'listen_all', self.listen)
        listen.start()
        self.addCleanup(listen.stop)
        self.before = self.files()

    def bell(self, path, i, subtype='PCM_16', level=1.0):
        import numpy as np
        import soundfile
        t = np.arange(4000 + 100 * i) / 8000
        path.parent.mkdir(parents=True, exist_ok=True)
        soundfile.write(str(path), level * 0.5 * np.sin(2 * np.pi * (300 + 40 * i) * t), 8000, subtype)

    def listen(self, db, say=print):
        raise SystemExit('only 2.0 GB of GPU memory is free')

    def files(self, folder=None):
        folder = folder or self.root
        return {p.relative_to(folder).as_posix(): (p.read_bytes(), p.stat().st_mtime_ns) for p in folder.rglob('*') if p.is_file()}

    def pack(self):
        """A pack with two forms of its sounds, a license, and junk."""
        at = self.new / 'Castle Doors'
        for i in range(1, 4):
            wav(at / 'WAV 24bit' / f'Door Slam SFX {i:02}.wav', 0.3 + i / 50, bits=24, tone=300 + 50 * i, extra=info_list(**BY))
            wav(at / 'WAV 16bit' / f'Door Slam SFX {i:02}.wav', 0.3 + i / 50, tone=300 + 50 * i, extra=info_list(**BY))
        float_wav(at / 'WAV 24bit' / 'Door Boom SFX.wav', peak=1.5, extra=info_list(**BY))
        lossy(at / 'Extra' / 'Gate Creak SFX.mp3', 0.4, 16000)
        (at / 'License.txt').write_text('free to use')
        (at / '.DS_Store').write_bytes(b'junk')
        return at

    def zip(self, folder, name='castle_doors_WAV (1).zip'):
        path = self.folder / 'bought' / name
        path.parent.mkdir(exist_ok=True)
        with zipfile.ZipFile(path, 'w') as z:
            for p in sorted(folder.rglob('*')):
                z.write(p, p.relative_to(folder.parent))
        return path

    def add(self, *sources, code=0, plan=False, **options):
        said = []
        self.assertEqual(add.add(self.db_path, [str(s) for s in sources], plan, say=said.append, **options), code, '\n'.join(said))
        return '\n'.join(said)

    def refused(self, *sources, **options):
        with self.assertRaises(SystemExit) as e:
            self.add(*sources, **options)
        return str(e.exception)

    def unchanged(self):
        """The library is as it was and nothing of ours is left about."""
        self.assertEqual(self.files(), self.before)
        self.assertEqual([p.name for p in self.root.iterdir() if p.name == index.ADDING], [])
        adding = self.db_path.parent / 'adding'
        self.assertEqual([p.name for p in adding.iterdir() if p.is_dir()] if adding.exists() else [], [])


class Plans(Adding):
    def test_a_plan_tells_and_changes_nothing(self):
        source = self.zip(self.pack())
        zipped = source.read_bytes()
        said = self.add(source, plan=True)
        self.assertRegex(said, r'kind +SFX')
        self.assertRegex(said, r'publisher +Oak Works  \(by the files. tags\)')
        self.assertRegex(said, r'pack +Castle Doors')
        self.assertIn(str(self.root / 'SFX' / 'Oak Works' / 'Castle Doors'), said)
        self.assertRegex(said, r'sounds +5, .*3 lossless, 1 float, to 24-bit, 1 mp3/ogg')
        self.assertRegex(said, r'left out +3')
        self.assertIn('License.txt', said)
        self.assertRegex(said, r'had before 0 of 5')
        self.unchanged()
        self.assertEqual(source.read_bytes(), zipped)
        self.assertEqual(self.db.execute('SELECT count(*) FROM files').fetchone()[0], 3)

    def test_it_asks_for_what_it_cannot_tell(self):
        for i in range(3):
            wav(self.new / 'sounds' / f'xq{i}.wav', 0.2 + i / 10)
        said = self.add(self.new / 'sounds', code=1)                       # not a plan: nothing is done all the same
        for option in ('--kind', '--publisher', '--name'):
            self.assertIn(f'give {option}', said)
        self.unchanged()
        said = self.add(self.new / 'sounds', plan=True, kind='voice', publisher='oakworks', name='Odd: Words')
        self.assertIn(str(self.root / 'Voice' / 'Oak Works' / 'Odd- Words'), said)     # the library's own spelling of the publisher

    def test_a_publisher_known_by_the_name(self):
        wav(self.new / 'gongs_oakworks' / 'Gong SFX.wav')
        self.assertRegex(self.add(self.new / 'gongs_oakworks', plan=True), r'publisher +Oak Works  \(by its name')

    def test_sounds_the_library_has(self):
        at = self.new / 'Bell Bundle SFX'
        self.bell(at / 'other name.wav', 0)                                 # the same samples
        self.bell(at / 'more bits.wav', 1, 'PCM_24')
        self.bell(at / 'quieter.wav', 2, 'PCM_24', 0.7)
        said = self.add(at, publisher='Other')
        self.assertIn('there is nothing to add', said)
        self.unchanged()
        self.bell(at / 'new.wav', 7)
        wav(at / 'same length.wav', 0.5, tone=620)
        self.assertRegex(self.add(at, plan=True, publisher='Other'), r'had before 3 of 5, as SFX.Oak Works.Old Bells')

    def test_what_it_refuses(self):
        self.assertIn('no such zip', self.refused(self.new / 'nothing.zip'))
        rar = self.folder / 'pack.rar'
        rar.write_bytes(b'Rar!')
        self.assertIn('is no zip', self.refused(rar))
        self.assertIn('in one another', self.refused(self.root / 'SFX' / 'Oak Works' / 'Old Bells'))
        (self.new / 'Pictures').mkdir(parents=True)
        (self.new / 'Pictures' / 'a.aiff').write_bytes(b'FORM')
        self.assertIn('only .aiff', self.refused(self.new / 'Pictures'))
        self.zip(self.new / 'Pictures', 'part 1.zip')
        self.assertIn('has zips in it', self.refused(self.folder / 'bought'))
        broken = self.zip(self.pack())
        raw = bytearray(broken.read_bytes())
        raw[raw.index(b'RIFF') + 100] ^= 255
        broken.write_bytes(raw)
        self.assertIn('could not unzip', self.refused(broken))
        self.unchanged()
        (self.root / 'layout.json').unlink()
        self.assertIn('not arranged', self.refused(self.new / 'Castle Doors'))
        self.root.rename(self.folder / 'moved')
        self.assertIn('sounds relocate', self.refused(self.new / 'Castle Doors'))

    def test_one_at_a_time(self):
        (self.db_path.parent / 'adding').mkdir()
        other = sqlite3.connect(self.db_path.parent / 'adding' / 'lock.db')
        other.execute('BEGIN EXCLUSIVE')
        self.assertIn('another `sounds add`', self.refused(self.pack()))
        other.close()


class Adds(Adding):
    def test_a_zip_goes_in_whole(self):
        at = self.pack()
        bought = self.files(at)
        source = self.zip(at)
        said = self.add(source)
        pack = self.root / 'SFX' / 'Oak Works' / 'Castle Doors'
        self.assertEqual(sorted(p.relative_to(pack).as_posix() for p in pack.rglob('*') if p.is_file()),
                         ['Door Boom SFX.flac', 'Door Slam SFX 01.flac', 'Door Slam SFX 02.flac', 'Door Slam SFX 03.flac',
                          'Extra/Gate Creak SFX.flac', 'License.txt'])
        facts = read.read(str(pack / 'Door Slam SFX 01.flac'))
        self.assertEqual((facts['bits'], facts['tags']['artist']), (24, ['Oak Works']))
        self.assertEqual(read.read(str(pack / 'Extra' / 'Gate Creak SFX.flac'))['lossy_source'], 'mp3')
        now = self.files()
        self.assertEqual({k: now[k] for k in self.before}, self.before)     # what was there is as it was
        self.assertEqual(self.files(at), bought)
        self.assertFalse((self.root / index.ADDING).exists())
        # Indexed, measured; what could not be done here is told with its command.
        self.assertIn('added: SFX/Oak Works/Castle Doors  5 sounds', said)
        self.assertIn('left to do: `sounds listen` (only 2.0 GB', said)
        for table in ('measures', 'traits'):
            self.assertEqual(self.db.execute(f'SELECT count(*) FROM {table}').fetchone()[0], 8, table)
        query, title = re.search(r'try: sounds search "(.*)" --pack "(.*)"', said).groups()
        self.assertTrue(search.search(self.db, query, pack=title, listen=False)['results'])
        # Again: nothing to do, and no second pack.
        before = self.files()
        self.assertIn('already there: SFX/Oak Works/Castle Doors', self.add(source))
        self.assertEqual(self.files(), before)

    def test_another_pack_of_that_name_stays(self):
        wav(self.new / 'Old Bells' / 'Gong SFX.wav', 0.9, extra=info_list(**BY))
        said = self.add(self.new / 'Old Bells', code=1)
        self.assertIn('give another --name', said)
        self.unchanged()
        self.assertRegex(self.add(self.new / 'Old Bells', name='Old Bells 2'), 'added: SFX/Oak Works/Old Bells 2')

    def test_zips_in_a_zip(self):
        at = self.pack()
        inner = self.new / 'bundle' / 'Castle Doors'
        inner.mkdir(parents=True)
        os.replace(self.zip(at / 'WAV 24bit', 'WAV.zip'), inner / 'WAV.zip')
        os.replace(self.zip(at / 'WAV 16bit', 'WAV 16bit.zip'), inner / 'WAV 16bit.zip')
        self.assertIn('Castle Doors  4 sounds', self.add(self.zip(inner, 'bundle.zip')))
        self.assertEqual(list(self.root.rglob('*.zip')), [])

    def test_two_at_once(self):
        wav(self.new / 'Gongs' / 'Gong SFX.wav', 0.9, extra=info_list(**BY))
        said = self.add(self.pack(), self.new / 'Gongs')
        self.assertIn('added: SFX/Oak Works/Castle Doors', said)
        self.assertIn('added: SFX/Oak Works/Gongs', said)


class Stops(Adding):
    """Stopped at each step: the library has the whole pack or nothing of it, and the same command goes on."""
    def stopped(self, source):
        with self.assertRaises(KeyboardInterrupt):
            self.add(source)

    def goes_on(self, source):
        said = self.add(source)
        self.assertIn('added: SFX/Oak Works/Castle Doors  5 sounds', said)
        self.assertFalse((self.root / index.ADDING).exists())
        self.assertEqual([p.name for p in (self.db_path.parent / 'adding').iterdir() if p.is_dir()], [])
        return said

    def test_while_unzipping(self):
        source = self.zip(self.pack())
        with mock.patch.object(add.os, 'rename', side_effect=KeyboardInterrupt):
            self.stopped(source)
        self.unchanged()
        self.goes_on(source)

    def test_while_converting(self):
        source, run = self.zip(self.pack()), flac.run

        def some(*args, **options):
            run(*args, **options, limit=2)
            raise KeyboardInterrupt
        with mock.patch.object(flac, 'run', some):
            self.stopped(source)
        self.assertFalse((self.root / 'SFX' / 'Oak Works' / 'Castle Doors').exists())
        self.assertIn('3 sound files', self.index())                       # an `index` meanwhile sees nothing of it
        self.assertIn('unfinished from before', self.add(self.root.parent / self.gong()))
        self.assertIn('4 files to do', self.goes_on(source))                # 5 sounds and a license, 2 done

    def gong(self):
        wav(self.new / 'Gongs' / 'Gong SFX.wav', 0.9, extra=info_list(**BY))
        return self.new / 'Gongs'

    def test_before_and_after_it_is_in_its_place(self):
        source, rename = self.pack(), os.rename
        with mock.patch.object(add.os, 'rename', side_effect=KeyboardInterrupt):
            self.stopped(source)
        self.assertFalse((self.root / 'SFX' / 'Oak Works' / 'Castle Doors').exists())
        with mock.patch.object(index, 'run', self.no_index(index.run)):
            self.stopped(source)
        self.assertTrue((self.root / 'SFX' / 'Oak Works' / 'Castle Doors' / 'License.txt').exists())
        self.assertIn('nothing was changed', self.add(source, plan=True, code=1))
        self.goes_on(source)

    def no_index(self, run):
        def only_its_own(db, root, **options):
            if root == str(self.root):
                raise KeyboardInterrupt
            return run(db, root, **options)
        return only_its_own

    def test_a_changed_source_begins_anew(self):
        source = self.pack()
        with mock.patch.object(add.os, 'rename', side_effect=KeyboardInterrupt):
            self.stopped(source)
        wav(source / 'WAV 24bit' / 'Door Slam SFX 01.wav', 0.8, bits=24, extra=info_list(**BY))
        (source / 'WAV 16bit' / 'Door Slam SFX 01.wav').unlink()
        self.goes_on(source)
        self.assertAlmostEqual(read.read(str(self.root / 'SFX' / 'Oak Works' / 'Castle Doors' / 'Door Slam SFX 01.flac'))['duration'], 0.8)


del Adding                                                # only its children have tests
