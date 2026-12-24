"""`sounds look`, `check`, `traits`, tags in search and `verdict`, on small signals made here (test data, never a game's sound) in a temporary
folder. Needs the environment; skipped without it."""
import json
import os
import sqlite3
import unittest
from pathlib import Path
from unittest import mock

from soundsearch import check, cli, given, prints, store, tags, traits, verdicts

try:
    from .test_export import ENVIRONMENT, Library, run, write
except ImportError:                                      # discover -s tests: the folder is the top
    from test_export import ENVIRONMENT, Library, run, write

if ENVIRONMENT:
    import numpy as np

RATE = 44100


def burst(seconds=0.4, fall=0.03, seed=1, low=0.0, room=0.0):
    """Noise that dies away (60 dB in about 7 x fall); low: how much of a 90 Hz thump, room: the level of a long tail under it."""
    t = np.arange(round(seconds * RATE)) / RATE
    noise = np.random.default_rng(seed)
    x = noise.standard_normal(len(t)) * np.exp(-t / fall) + low * 4 * np.sin(2 * np.pi * 90 * t) * np.exp(-t / fall)
    x += room * noise.standard_normal(len(t)) * np.exp(-t / 0.3)
    fade = np.minimum(1, (len(t) - np.arange(len(t))) / (0.05 * RATE))
    return 0.8 * x * fade / np.abs(x).max()


def chime(seconds=0.6, hz=880):
    t = np.arange(round(seconds * RATE)) / RATE
    return 0.7 * np.sin(2 * np.pi * hz * t) * np.exp(-t / 0.12) * np.minimum(1, t / 0.005)


@unittest.skipUnless(ENVIRONMENT, 'needs the environment')
class Judging(Library):
    """A library of 40 dry 'gunshots' of two packs, each with more lows than the last, in sets of one."""

    def setUp(self):
        super().setUp()
        self.out = self.folder / 'out'
        patch = mock.patch.dict(os.environ, {'SOUNDS_VERDICTS': str(self.folder / 'log')})
        patch.start()
        self.addCleanup(patch.stop)

    def fill(self, count=40, measured=True):
        names = [a + ' ' + b for a in ('iron', 'oak', 'clay', 'sand', 'moss', 'salt', 'reed', 'bone') for b in ('north', 'south', 'east', 'west', 'upper')]
        for i, name in enumerate(names[:count]):
            write(self.root / f'Guns {i % 2}' / 'Gunshots' / f'Rifle {name} Gunshot.wav', burst(seed=i, low=i / count, fall=0.02 + 0.0005 * (i % 7)))
        self.index()
        if measured:
            traits.run(self.db, workers=1, say=lambda _: None)

    def sounds(self, *args):
        return run(*args, '--db', str(self.db_path))

    def kinds(self, x, *more, name='x.wav', rate=RATE, role=None, against=(), subtype='PCM_16'):
        path = write(self.out / name, x, rate, subtype=subtype)
        group = tags.group(self.db, role) if role else None
        found = check.check([given.load(None, str(path))], group, [given.load(None, str(a)) for a in against], *more)
        return [w['kind'] for w in found['sounds'][0]['warnings']]


class Numbers(Judging):
    def test_what_they_say(self):
        dry, roomy, note = traits.measure(burst()), traits.measure(burst(1.5, room=0.3)), traits.measure(chime())
        self.assertGreater(dry['c50'], roomy['c50'] + 10)
        self.assertGreater(roomy['late'], dry['late'] + 8)
        self.assertGreater(min(note['tonal'], note['pitch']), 0.9)
        self.assertLess(max(dry['tonal'], dry['pitch']), 0.4)
        self.assertAlmostEqual(2 ** note['bright'], 880, delta=60)
        self.assertGreater(traits.measure(burst(low=1))['boom'], dry['boom'] + 6)
        self.assertIsNone(traits.measure(np.zeros(RATE)))

    def test_rumble_is_told_apart_and_changes_nothing_else(self):
        x = burst(1.0)
        shaken = x + 0.3 * np.sin(2 * np.pi * 15 * np.arange(len(x)) / RATE)
        a, b = traits.measure(x), traits.measure(shaken / np.abs(shaken).max())
        self.assertLess(a['rumble'], 0.05)
        self.assertGreater(b['rumble'], 0.5)
        for name in ('late', 'boom', 'bright'):
            self.assertAlmostEqual(a[name], b[name], delta=2)

    def test_level_and_lead_do_not_matter(self):
        x = burst()
        a, b = traits.measure(x), traits.measure(np.concatenate([np.zeros(5000), x * 0.1]))
        for name in traits.NAMES:
            self.assertAlmostEqual(a[name], b[name], delta=0.05 * abs(a[name]) + 1.1, msg=name)

    def test_a_long_file_gives_no_times(self):
        path = write(self.out / 'long.wav', np.tile(burst(1.0), 40))
        x, partial = traits.read(path)
        self.assertTrue(partial)
        self.assertAlmostEqual(len(x) / RATE, traits.CAP, places=2)
        found = traits.measure(x, partial)
        self.assertIsNone(found['c50'])
        self.assertIsNotNone(found['bright'])

    def test_the_run_is_resumable_and_a_broken_file_does_not_stop_it(self):
        self.fill(6, measured=False)
        next(self.root.rglob('*iron north*')).write_bytes(b'gone bad')
        said = []
        traits.run(self.db, limit=2, workers=1, say=said.append)
        traits.run(self.db, workers=1, say=said.append)
        self.assertIn('4 left', said[1])
        self.assertIn('1 could not be', ' '.join(said))
        self.assertEqual(traits.missing(self.db), [])
        self.assertEqual(self.db.execute('SELECT count(*) FROM traits WHERE error IS NULL').fetchone()[0], 5)

    def test_an_index_from_before_keeps_its_vectors(self):
        self.fill(3, measured=False)
        self.db.execute('INSERT INTO embeddings VALUES(1, ?, 2, ?)', ('m', b'ab'))
        self.db.execute('DROP TABLE traits')
        self.db.commit()
        again = store.connect(self.db_path)
        self.addCleanup(again.close)
        self.assertEqual(bytes(again.execute('SELECT vector FROM embeddings').fetchone()[0]), b'ab')
        self.assertEqual(again.execute('SELECT count(*) FROM traits').fetchone()[0], 0)
        self.assertEqual(store.get(again, 'schema'), '1')          # an older checkout still opens it

    def test_a_changed_file_is_measured_again(self):
        self.fill(3)
        path = next(self.root.rglob('*iron north*'))
        write(path, chime(0.5))
        self.index()
        self.assertEqual(len(traits.missing(self.db)), 1)


class Tags(Judging):
    def test_spellings(self):
        self.assertEqual([t[:2] for t in tags.parse(['boomy,-roomy', 'not-thin', 'dry', 'dark', 'echoey', '-dry'])],
                         [('boomy', True), ('roomy', False), ('thin', False), ('roomy', False), ('bright', False), ('roomy', True), ('roomy', True)])
        with self.assertRaises(SystemExit):
            tags.parse(['tasty'])

    def test_every_role_reads_and_every_tag_has_a_confidence(self):
        self.assertIn('close gunshot', tags.roles())
        self.assertEqual(tags.find_role('close gunshots'), 'close gunshot')
        self.assertEqual(tags.find_role('UI clicks'), 'ui click')
        self.assertIsNone(tags.find_role('gunshot'))                # three have it
        self.assertEqual({tags.confidence(t) for t in (*tags.TAGS, *tags.OPPOSITE)}, {'good', 'fair', 'unproven'})

    def test_ranks_within_a_role(self):
        self.fill()
        group = tags.group(self.db, 'close gunshot')
        self.assertEqual(len(group), 40)
        ranks = [group.tags(n)['boomy'] for _, n in sorted(group.rows.items(), key=lambda r: r[1]['boom'])]
        self.assertEqual(ranks, sorted(ranks))
        self.assertLess(ranks[0], 5)
        self.assertGreater(ranks[-1], 95)

    def test_ad_hoc_groups(self):
        self.fill()
        ids = [r[0] for r in self.db.execute('SELECT file_id FROM places ORDER BY file_id')]
        self.assertEqual(len(tags.group(self.db, f'{ids[0]}-{ids[9]},{ids[12]}')), 11)
        self.assertEqual(len(tags.group(self.db, 'upper gunshot')), 8)
        with self.assertRaises(SystemExit):
            tags.group(self.db, 'submarine')

    def test_search_by_tag(self):
        self.fill()
        code, out, _ = self.sounds('search', 'gunshot', '--words-only', '--json', '--tag', 'boomy', '--limit', '40')
        boomy = json.loads(out)['results']
        self.assertTrue(0 < len(boomy) <= 14)
        worth = [r['tags']['boomy'] * r['score'] for r in boomy]     # the words count as well as the tag: no knife before a sword
        for better, worse in zip(worth, worth[1:]):
            self.assertGreaterEqual(better, worse * 0.97)            # both are rounded in the answer
        code, out, _ = self.sounds('search', 'gunshot', '--words-only', '--json', '--tag', '-boomy', '--limit', '40')
        self.assertFalse({r['id'] for r in boomy} & {r['id'] for r in json.loads(out)['results']})
        code, out, _ = self.sounds('search', 'gunshot', '--words-only', '--tag', 'boomy', '--tag', 'punchy')
        self.assertIn('boomy: good, punchy: unproven', out)

    def test_search_by_tag_without_numbers_says_so(self):
        self.fill(12, measured=False)
        code, _, err = self.sounds('search', 'gunshot', '--words-only', '--tag', 'boomy')
        self.assertEqual(code, 1)
        self.assertIn('sounds traits', err)

    def test_info(self):
        self.fill()
        found = json.loads(self.sounds('info', '1', '--json')[1])
        self.assertIn('close gunshot', found['tags']['among'])
        self.assertIn('boomy', found['tags']['good'])
        self.assertIn('punchy', found['tags']['unproven'])


class Checking(Judging):
    def test_a_clean_sound_has_no_warnings(self):
        self.fill()
        self.assertEqual(self.kinds(burst(seed=99), role='close gunshot'), [])

    def test_a_room(self):
        self.fill()
        self.assertEqual(self.kinds(burst(1.2, seed=99, room=0.4), role='close gunshot'), ['rings like a room'])

    def test_each_fault_alone(self):
        x = burst()
        t = np.arange(RATE) / RATE
        loud = np.clip(4 * burst(1.0, fall=0.2, seed=3, low=1), -0.9, 0.9)
        self.assertEqual(self.kinds(chime()), ['chime-like'])
        self.assertEqual(self.kinds(loud), ['clipped'])
        self.assertEqual(self.kinds(np.concatenate([np.zeros(RATE // 10), x])), ['silence at the head'])
        self.assertEqual(self.kinds(0.5 * burst(1.0) + 0.03), ['DC offset', 'click at the end'])
        self.assertEqual(self.kinds(burst(1.0, fall=0.3)[:RATE // 4]), ['cut off at the end'])
        wave = 0.5 * np.sin(2 * np.pi * 100 * t) * np.minimum(1, t / 0.01) + 0.05 * burst(1.0, fall=1)
        self.assertIn('click at the end', self.kinds(wave[:int(RATE * 0.5025)]))
        self.assertEqual(self.kinds(0.3 * burst(1.0) + 0.6 * np.sin(2 * np.pi * 15 * t) * np.minimum(1, (1 - t) / 0.2)), ['inaudible rumble'])
        self.assertEqual(self.kinds(np.zeros(RATE)), ['silent'])

    def test_a_slow_wave_is_not_clipped(self):
        t = np.arange(RATE) / RATE
        self.assertNotIn('clipped', self.kinds(0.95 * np.sin(2 * np.pi * 45 * t)))

    def test_the_seam_of_a_loop(self):
        noise = np.random.default_rng(4).standard_normal(4 * RATE)
        noise /= 2 * np.abs(noise).max()
        self.assertEqual(self.kinds(noise, True), [])
        self.assertEqual(self.kinds(noise * np.linspace(0.05, 1, len(noise)), True), ['bad loop seam'])
        hum = 0.5 * np.sin(2 * np.pi * 100 * np.arange(int(3.0025 * RATE)) / RATE)
        self.assertIn('bad loop seam', self.kinds(hum, True))

    def test_unlike_the_references(self):
        ref = write(self.out / 'ref.wav', burst(low=1))
        self.assertEqual(self.kinds(burst(low=0.9, seed=5), against=[ref]), [])
        self.assertIn('thinner than the references', self.kinds(burst(seed=5), against=[ref]))
        self.assertIn('much longer than the references', self.kinds(burst(2.0, fall=0.2, low=1), against=[ref]))

    def test_takes_that_differ(self):
        for i, level in enumerate((1, 0.9, 0.3), 1):
            write(self.out / f'shot_0{i}.wav', level * burst(seed=i))
        code, out, _ = self.sounds('check', str(self.out / 'shot_*.wav'))
        self.assertIn('set shot (3 takes)\n  ! uneven loudness', out)
        self.assertIn('and shot_03', out)

    def test_voices_may_hold_a_note(self):
        rows = {1: traits.measure(chime())}
        path = write(self.out / 'x.wav', chime())
        for notes, kinds in ((False, ['chime-like']), (True, [])):
            found = check.check([given.load(None, str(path))], tags.Group('grunt', rows, notes=notes))
            self.assertEqual([w['kind'] for w in found['sounds'][0]['warnings']], kinds)

    def test_silence_is_not_told_of_a_library_sound(self):
        path = write(self.root / 'Doors' / 'Door Slam.wav', np.concatenate([np.zeros(RATE // 10), burst()]))
        self.index()
        self.assertEqual(check.check([given.load(self.db, '1')])['sounds'][0]['warnings'], [])
        self.assertEqual(self.kinds(given.load(self.db, '1').raw), ['silence at the head'])

    def test_ids_as_a_range(self):
        self.fill(5, measured=False)
        self.assertEqual(given.names(self.db, ['2-4', '1']), ['2', '3', '4', '1'])

    def test_layers(self):
        a, b = write(self.out / 'a.wav', burst()), write(self.out / 'b+c@2.wav', burst(0.8, seed=2))
        mixed = given.load(None, f'{a}@0.5+{b}@0.25')
        self.assertEqual([p[2] for p in mixed.parts], [0.5, 0.25])
        x, y = given.load(None, str(a)).x, given.load(None, str(b)).x
        np.testing.assert_allclose(mixed.x[:len(x)], 0.5 * x + 0.25 * y[:len(x)], atol=1e-6)
        self.assertEqual(len(mixed.x), len(y))
        with self.assertRaises(SystemExit):
            given.load(None, f'{a}+nothing.wav')

    def test_json(self):
        self.fill()
        path = write(self.out / 'x.wav', burst(seed=7))
        code, out, _ = self.sounds('check', str(path), '--role', 'close gunshot', '--json')
        found = json.loads(out)
        self.assertEqual((found['role'], found['group']), ('close gunshot', 40))
        self.assertEqual(set(found['sounds'][0]['tags']), set(tags.TAGS))


class Looking(Judging):
    def test_a_picture(self):
        from PIL import Image
        a, b = write(self.out / 'a.wav', burst()), write(self.out / 'b.wav', chime())
        picture = self.out / 'sheet.png'
        code, out, err = self.sounds('look', str(a), str(b), '--against', str(b), '--out', str(picture))
        self.assertEqual(out.strip(), str(picture), err)
        with Image.open(picture) as image:
            self.assertLessEqual(max(image.size), 1200)
            pixels = np.asarray(image.convert('RGB')).astype(int)
        blue = (np.abs(pixels - (42, 120, 214)).sum(axis=2) < 10).sum()
        grey = (np.abs(pixels - (160, 158, 151)).sum(axis=2) < 10).sum()
        self.assertGreater(blue, 500)
        self.assertGreater(grey, 200)

    def test_no_more_than_fit(self):
        paths = [str(write(self.out / f'{i}.wav', burst(0.1, seed=i))) for i in range(9)]
        self.assertEqual(self.sounds('look', *paths)[0], 1)


class Verdicts(Judging):
    def say(self, *args):
        code, out, err = self.sounds('verdict', '--no-listen', *args)
        self.assertEqual(code or 0, 0, err)
        return out

    def test_kept_and_listed(self):
        a = write(self.out / 'a.wav', burst(1.0, fall=0.1))
        self.say(str(a), 'a bit “thin”, but ok', '--for', 'door', '--bad', '--note', 'heard raw')
        kept = json.loads((self.folder / 'log' / 'verdicts.jsonl').read_text('utf-8'))
        self.assertEqual((kept['words'], kept['for'], kept['verdict'], kept['note']), ('a bit “thin”, but ok', 'door', 'bad', 'heard raw'))
        self.assertIn('a bit “thin”, but ok', self.sounds('verdicts')[1])
        self.assertIn('no verdicts with', self.sounds('verdicts', 'window')[1])

    def test_the_words_are_not_forgotten(self):
        a, b = write(self.out / 'a.wav', burst()), write(self.out / 'b.wav', burst(seed=2))
        self.assertEqual(self.sounds('verdict', '--no-listen', str(a), str(b))[0], 1)
        self.assertFalse((self.folder / 'log').exists())

    def test_known_again_as_an_exported_file(self):
        self.fill()
        self.say('3', 'lovely', '--good')
        target = self.out / 'game.wav'
        code, _, err = self.sounds('export', '3', '--to', str(target), '--start', '0.004', '--fade', '0.2', '--peak', '0.5', '--rate', '48000')
        self.assertEqual(code, 0, err)
        self.assertIn('the same recording): "lovely"', self.sounds('check', str(target))[1])
        self.assertNotIn('lovely', self.sounds('check', '4')[1])
        self.assertIn('lovely', self.sounds('info', '3')[1])

    def test_another_take_of_the_set(self):
        for i in (1, 2):
            write(self.root / 'Doors' / f'Door Slam 0{i}.wav', burst(1.0, fall=0.1, seed=i))
        self.index()
        self.say('1', 'too loud')
        self.assertIn('another take of it', self.sounds('check', '2')[1])

    def test_layers_are_known(self):
        a, b = write(self.out / 'a.wav', burst(1.0, fall=0.1)), write(self.out / 'b.wav', burst(1.0, fall=0.1, seed=2))
        self.say(f'{a}@0.5+{b}@0.5', 'echoy')
        self.assertIn('as a layer of it', self.sounds('check', str(a))[1])

    def test_near_neighbours(self):
        from soundsearch import embed
        self.fill(12)
        random = np.random.default_rng(1)
        common, own = random.standard_normal(64), random.standard_normal((12, 64))
        own[1] = own[0] + 0.1 * own[1]
        embed.put(self.db, embed.MODEL, {i + 1: 2 * common + v for i, v in enumerate(own)})
        self.say('1', 'too thin')
        log = verdicts.Log()
        near = lambda i: log.near(given.load(self.db, i), self.db)
        self.assertEqual([v['words'] for v in near('2')], ['too thin'])
        self.assertEqual(near('3'), [])

    def test_prints_tell_recordings_apart(self):
        a, b = burst(1.0, fall=0.1), burst(1.0, fall=0.1, seed=2)
        kept = prints.make(a)
        self.assertLess(prints.Probe(a[300:30000] * np.linspace(1, 0.1, 29700)).difference(kept), 0.05)
        self.assertGreater(prints.Probe(b).difference(kept), 0.3)


if __name__ == '__main__':
    unittest.main()
