"""`sounds add <zip or folder> ...`: brings newly bought packs into a FLAC library, then indexes, measures and hears what is new.

Each zip or folder is one pack and is only read. It gets an index of its own in the data folder (data/adding/<key>), and flac.py plans and
converts it as it does a whole library, into <library>/.adding/<key>, which `index` does not look at. Only a pack that is whole is moved to
<Kind>/<Publisher>/<Pack>, by one rename that fails when something is there. So a stop leaves the library as it was, and the same command
goes on from the files already made."""
import hashlib
import json
import os
import re
import shutil
import sqlite3
import time
import zipfile
from collections import Counter, defaultdict
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

from . import arrange, config, embed, export, flac, index, layout, measure, search, store, traits, words
from .config import long_path

UNREAD = ('.aif', '.aiff', '.aifc', '.caf', '.m4a', '.wma', '.w64')      # sounds `index` does not know
NO_NAME = {'', 'audio', 'download', 'downloads', 'files', 'music', 'new', 'pack', 'sfx', 'sound', 'sounds', 'temp', 'unzipped'}
STEPS = ('measure', 'traits', 'listen')


def add_parser(sub, common, as_json):
    c = sub.add_parser('add', parents=[common], help='bring newly bought packs (zips or folders) into the library, then index and hear them',
                       description='Each zip or folder is one pack. It is only read: its sounds go into the library as checked FLAC files, its license '
                                   'and other files beside them, at <Kind>/<Publisher>/<Pack>; then index, measure, traits and listen run. Nothing '
                                   'in the library is ever overwritten or removed. Use --plan first. Safe to stop: run it again to go on.')
    c.add_argument('source', nargs='+', help='a zip, or a folder with one unzipped pack')
    c.add_argument('--plan', action='store_true', help='tell what it would do and change nothing')
    c.add_argument('--kind', type=str.lower, choices=[k.lower() for k in layout.KINDS], help='the kind most of its sounds are')
    c.add_argument('--publisher', help='who made it (`sounds publishers` lists the ones you have); Other when nobody knows')
    c.add_argument('--name', help='the pack\'s name, for one zip or folder')
    c.set_defaults(run=_run)


def _run(args):
    return add(config.db_path(args.db), args.source, args.plan, args.kind, args.publisher, args.name)


def add(db_file, sources, plan_only=False, kind=None, publisher=None, name=None, say=None):
    say = say or (lambda text: print(text, flush=True))
    export.needs()
    if name and len(sources) > 1:
        raise SystemExit('--name is for one zip or folder at a time')
    db = store.connect(db_file)
    root = store.get(db, 'root')
    if not root or not os.path.isdir(long_path(root)):
        raise SystemExit(f'the library is not there: {root} (moved? `sounds relocate <old root> <new root>`)')
    if not os.path.isfile(os.path.join(long_path(root), index.LAYOUT_FILE)):
        raise SystemExit(f'{root} is not arranged as <Kind>/<Publisher>/<Pack> (`sounds flac` makes such a library; README): put the unzipped '
                         'pack into it yourself, then run index, measure, traits and listen')
    sources = [os.path.abspath(s) for s in sources]
    for s in sources:
        _check_source(s, root)
    adding = db_file.parent / 'adding'
    adding.mkdir(exist_ok=True)
    lock = sqlite3.connect(adding / 'lock.db', timeout=0)            # let go by the system however this process ends
    try:
        lock.execute('BEGIN EXCLUSIVE')
    except sqlite3.OperationalError:
        raise SystemExit('another `sounds add` is running: wait for it to end')
    try:
        return _add(db, root, adding, sources, plan_only, layout_kind(kind), publisher, name, say)
    finally:
        lock.close()
        db.close()


def layout_kind(kind):
    return next((k for k in layout.KINDS if k.lower() == (kind or '').lower()), None)


def _check_source(source, root):
    if os.path.isdir(source):
        a, b = (os.path.normcase(os.path.realpath(x)).rstrip('\\/') + os.sep for x in (source, root))
        if a.startswith(b) or b.startswith(a):
            raise SystemExit(f'{source} and the library are in one another: move the new pack out of the library first')
        zips = [f for _, _, files in os.walk(long_path(source)) for f in files if f.lower().endswith('.zip') and not f.startswith('._')]
        if zips:
            raise SystemExit(f'{source} has zips in it ({", ".join(zips[:3])}): give the zips themselves, or, when they are parts of one '
                             'pack, unzip them into one folder and give that')
    elif not os.path.isfile(source):
        raise SystemExit(f'no such zip or folder: {source}')
    elif not zipfile.is_zipfile(source):
        raise SystemExit(f'{source} is no zip: unpack it into a folder and give that')


def _add(db, root, adding, sources, plan_only, kind, publisher, name, say):
    for folder in adding.iterdir():                               # of a run that was killed before it made anything
        if folder.is_dir() and not (folder / 'job.json').exists():
            _delete(folder)
    jobs = [Job(root, adding, s, plan_only) for s in dict.fromkeys(sources)]
    try:
        for job in jobs:
            job.look(db, kind, publisher, name, say)
        ready = all(job.target or job.state == 'known' for job in jobs)
        twice = [t for t, n in Counter((job.target or '').lower() for job in jobs).items() if t and n > 1]
        if twice:
            say(f'two of these would be the same pack ({twice[0]}): unzip them into one folder and give that')
        ready = ready and not twice and all(job.state != 'taken' for job in jobs)
        if plan_only or not ready:
            for job in jobs:
                if not job.begun:
                    job.clear()
            say('nothing was changed' + ('' if ready else ': see above for what to give'))
            return 0 if ready else 1
    except BaseException:
        for job in jobs:
            if not job.begun:
                job.clear()
        raise

    for job in jobs:
        if job.state == 'new':
            job.convert(say)
            job.move_in()
    if any(job.state == 'moved' for job in jobs):
        index.run(db, root, say=say)
    for job in jobs:
        job.clear()
    left = finish(db, say)

    say('')
    for job in jobs:
        _tell(db, job, say)
    for step, why in left:
        say(f'left to do: `sounds {step}` ({why})')
    for other in sorted(adding.glob('*/job.json')):
        old = json.loads(other.read_text('utf-8'))
        say(f"unfinished from before: {old['source']}: `sounds add` it again to go on, or delete {other.parent} and "
            f"{os.path.join(root, index.ADDING, other.parent.name)}")
    return 0


def finish(db, say):
    """measure, traits, listen: [(step, why)] of what could not be done here."""
    left = []
    for step, run in zip(STEPS, (lambda: measure.run(db, processes=flac.default_workers(), say=say),
                                 lambda: traits.run(db, say=say), lambda: embed.listen_all(db, say=say))):
        say(f'{step}:')
        try:
            run()
        except (Exception, SystemExit) as e:                    # no graphics card, its memory in use, no model: the rest is done
            left.append((step, ' '.join(str(e).split())[:300] or type(e).__name__))
    return left


def _tell(db, job, say):
    pack = db.execute('SELECT * FROM packs WHERE path=? COLLATE NOCASE', (job.target,)).fetchone()
    if not pack:
        return say(f'{job.source}: nothing added, the library has all its sounds already')
    say(f"{'already there' if job.state == 'there' else 'added'}: {pack['path']}  {pack['sounds']} sounds, {pack['sets']} results"
        + ('' if json.loads(pack['licenses']) else '  (no license file)'))
    for (set_name,) in db.execute('SELECT name FROM sets WHERE pack_id=? ORDER BY sounds DESC, length(name) DESC LIMIT 20', (pack['id'],)):
        query = words.split_words(set_name).lower()
        if query and search.search(db, query, pack=pack['title'], listen=False)['results']:
            say(f"try: sounds search \"{query}\" --pack \"{pack['title']}\"")
            break


class Job:
    """One zip or folder. state: new, moved (in the library, not in the index yet), there (added before), known (the library has
    all its sounds in other packs), taken (another pack has its place)."""

    def __init__(self, root, adding, source, plan_only):
        self.root, self.source = root, source
        self.key = hashlib.sha1(os.path.normcase(source).encode()).hexdigest()[:12] + ('-plan' if plan_only else '')
        self.work = adding / self.key                            # the unzipped source, its index, the plan and what is done of it
        self.out = os.path.join(root, index.ADDING, self.key)
        self.note = self.work / 'job.json'
        self.target, self.state, self.plan = None, 'new', None
        self.stamp = _stamp(source)
        old = json.loads(self.note.read_text('utf-8')) if self.note.exists() else {}
        if old.get('stamp') != self.stamp:                       # another file under the same name: begin anew
            self.clear()
            old = {}
        self.begun = bool(old)                                   # files were made for it: kept until it is in
        self.moving = old.get('moving')

    def clear(self):
        for folder in (self.work, self.out):
            _delete(folder)
        try:
            os.rmdir(long_path(os.path.dirname(self.out)))       # .adding, when nothing else is in it
        except OSError:
            pass

    def look(self, db, kind, publisher, name, say):
        """What this pack is, where it goes and what the library has of it already; says so."""
        self.work.mkdir(exist_ok=True)
        folder = self.source
        if not os.path.isdir(folder):
            folder = str(self.work / 'src')
            if not os.path.isdir(folder):
                say(f'unzipping {self.source}')
                _unzip(self.source, folder)
        self.folder = folder
        if not index.walk(folder)[0]:
            unread = sorted({e for _, _, files in os.walk(long_path(folder)) for f in files if (e := os.path.splitext(f)[1].lower()) in UNREAD})
            raise SystemExit(f'no wav, flac, mp3 or ogg in {self.source}' + (f', only {", ".join(unread)}: convert them to wav first' if unread else ''))
        own = store.connect(self.work / 'index.db', create=True)
        try:
            index.run(own, folder, say=lambda _: None)
            facts = Facts(db, own, self.source, kind, publisher, name)
            self.target = facts.target
            self.plan = flac.plan(own, self.root, rules={'': self.target or 'Unsorted/x'}, source_root=folder, one_pack=True)
        finally:
            own.close()
        items = self.plan['items']
        kept = [i for i in items if i.get('file_id') is not None and i['action'] not in ('dropped', 'skipped')]
        sounds = [i for i in kept if not i['why']]
        if self.moving and self.target != self.moving and os.path.isdir(self._place(self.moving)):
            raise SystemExit(f'{self.source} is in the library as {self.moving}, but not in the index yet: run the same command as before')
        twins = _twins(db, self.root, folder, sounds, self.target)
        there = bool(self.target) and os.path.isdir(self._place(self.target))
        if there and self.moving == self.target and not os.path.isdir(self._made()):
            self.state = 'moved'
        elif there:
            own_pack = self.target.lower() + '/'
            self.state = 'there' if sounds and all(twins.get(i['src'], '').replace('\\', '/').lower().startswith(own_pack) for i in sounds) else 'taken'
        elif sounds and len(twins) == len(sounds):
            self.state = 'known'
        facts.tell(say)
        self._tell(items, kept, twins, say)

    def _place(self, target):
        return long_path(os.path.join(self.root, *target.split('/')))

    def _made(self):
        return long_path(os.path.join(self.out, *self.target.split('/')))

    def _tell(self, items, kept, twins, say):
        count = Counter(i['action'] for i in kept)
        others = [i for i in items if i.get('other') and i['action'] == 'copy']
        size = lambda some: _size(sum(i['size'] or 0 for i in some))
        said = [f'{count[a]} {what}' for a, what in (('flac', 'lossless'), ('float', 'float, to 24-bit'), ('lossy', 'mp3/ogg, marked LOSSY_SOURCE'),
                                                    ('copy', 'copied as they are')) if count[a]]
        say(f"  sounds     {len(kept)}, {size(kept)} ({', '.join(said)})")
        dropped = [i for i in items if i['action'] == 'dropped']
        if dropped:
            say(f'  left out   {len(dropped)}, {size(dropped)}: the same sounds in other formats')
        broken = [i for i in kept if i['why']]
        if broken:
            say(f"  unreadable {len(broken)}, copied as they are: {', '.join(i['src'] for i in broken[:3])}")
        say(f"  beside     {len(others)} other files, {size(others)}")
        unread = [i for i in others if os.path.splitext(i['name'])[1].lower() in UNREAD]
        if unread:
            say(f"             {len(unread)} of them are sounds the index can't read ({unread[0]['name']}): nobody will find them; convert them to wav first")
        papers = [i['name'] for i in others if index.PAPER.search(i['name'].replace('_', ' '))
                  and os.path.splitext(i['name'])[1].lower() in index.PAPER_EXTENSIONS]
        say(f"  license    {', '.join(papers[:4]) or 'no license or readme file'}")
        say(f'  had before {len(twins)} of {len(kept)}' + (f', as {next(iter(twins.values()))}' if twins else ''))
        if self.state == 'known':
            say('  The library has every one of these sounds: there is nothing to add.')
        elif self.state == 'there':
            say('  This pack is in the library already.')
        elif self.state == 'moved':
            say('  It is in the library but not in the index yet.')
        elif self.state == 'taken':
            say('  Another pack is there, with other sounds, and stays as it is: give another --name (a new version: "<name> 2").')
        elif self.begun:
            say('  Begun before: it goes on from there.')

    def convert(self, say):
        need = sum((i['size'] or 0) * flac.EXPECTED.get(i['action'], 0) for i in self.plan['items'])
        free = shutil.disk_usage(self.root).free
        if free < need * 1.2:
            raise SystemExit(f'{self.root} has {_size(free)} free and this needs about {_size(need * 1.2)}')
        self._write_note()
        self.begun = True
        plan_file, state = str(self.work / 'plan.json'), str(self.work / 'state.db')
        flac.write_plan(self.plan, plan_file)
        say(f'converting {self.source}')
        counts = flac.run(plan_file, self.folder, self.out, state, str(self.work / 'run.log'), say=say, behind=False)
        if counts.get('failed'):
            raise SystemExit(f"{counts['failed']} files could not be written (above): nothing is in the library yet; run it again to go on")

        # The pack folder is to hold what the plan says and nothing else (an earlier run may have had another name or left a .part).
        with sqlite3.connect(state) as done:
            made = {row[0]: row[1] for row in done.execute('SELECT src, dst FROM done')}
        done.close()
        wanted = {os.path.normcase(made[i['src']]) for i in self.plan['items'] if i['action'] not in ('dropped', 'skipped')}
        base = long_path(self.out)
        found = set()
        for folder, _, files in os.walk(base):
            for f in files:
                path = os.path.join(folder, f)
                short = os.path.normcase(path[len(base.rstrip('\\/')) + 1:])
                if short in wanted:
                    found.add(short)
                elif short != index.LAYOUT_FILE:
                    os.remove(path)
        if found != wanted:
            raise SystemExit(f'{len(wanted - found)} files are missing in {self.out}: run it again')

    def _write_note(self, **more):
        part = self.note.with_suffix('.part')
        part.write_text(json.dumps({'source': self.source, 'stamp': self.stamp, **more}), 'utf-8')
        os.replace(part, self.note)

    def move_in(self):
        """One rename on the library's own disk: the pack is there whole or not at all, and never over another."""
        self._write_note(moving=self.target)
        source, place = self._made(), self._place(self.target)
        os.makedirs(os.path.dirname(place), exist_ok=True)
        for wait in (0.2, 0.5, 1, 2, 4, None):
            if os.path.lexists(place):
                raise SystemExit(f'{self.target} has come into the library meanwhile: give another --name')
            try:
                os.rename(source, place)
                break
            except PermissionError:                              # a virus scanner still reads one of the new files
                if wait is None:
                    raise
                time.sleep(wait)
        self.state = 'moved'


class Facts:
    """Kind, publisher and pack: as given, or as the pack itself says; what it does not say is asked for."""

    def __init__(self, db, own, source, kind, publisher, name):
        self.source = source
        files = [dict(r) for r in own.execute('SELECT path, duration, tags FROM files WHERE error IS NULL')]
        for f in files:
            *f['folders'], f['stem'] = re.split(r'[\\/]', os.path.splitext(f['path'])[0])
        wrapped = [c for c in map(layout.clean_folder, layout.wrapper([f['folders'] for f in files])) if c]
        stem = os.path.basename(source) if os.path.isdir(source) else os.path.splitext(os.path.basename(source))[0]
        stem = layout.clean_folder(re.sub(r'\s*\(\d+\)$', '', stem))                 # "Castle Doors (1).zip": downloaded twice
        self.kind, self.kind_why = (kind, 'given') if kind else self._kind(files, stem)
        self.publisher, self.publisher_why = self._publisher(db, files, [stem, *wrapped], publisher)
        self.name, self.name_why = (layout.segment(name), 'given') if name else self._name(files, wrapped[:1], stem)
        self.target = None
        if self.kind and self.publisher and self.name:
            self.target = f'{self.kind}/{self.publisher}/{self.name}'
            layout.check(self.target, source)
        self.alike = [p['path'] for p in search.find_packs(db) if self.name and _plain(p['path'].rsplit('/', 1)[-1]) == _plain(self.name)
                      and p['path'].lower() != (self.target or '').lower()]
        self.root = store.get(db, 'root')

    @staticmethod
    def _kind(files, stem):
        rules = arrange.load_rules()
        said = Counter()
        for f in files:
            genre = (json.loads(f['tags']).get('genre') or [''])[0] if f['tags'] else ''
            kind, why = words.kind_of([stem, *f['folders']], f['stem'], f['duration'], genre, rules, f"{stem}/{f['path']}")
            said['?' if why.startswith('a guess') else layout.INDEX_KINDS[kind]] += 1
        told = ', '.join(f"{n} {'say nothing' if k == '?' else k}" for k, n in said.most_common())
        top, n = said.most_common(1)[0] if said else ('?', 0)
        return (top, f'by the names: {told}') if top != '?' and n >= 2 / 3 * len(files) else (None, f'by the names: {told}')

    @staticmethod
    def _publisher(db, files, names, given):
        had = {_plain(r[0]): r[0] for r in db.execute('SELECT DISTINCT publisher FROM packs WHERE publisher IS NOT NULL')}
        if given:
            return had.get(_plain(given)) or layout.segment(given), 'given'
        tagged = layout._publisher(files, 0.5)
        if tagged:
            return had.get(_plain(tagged)) or layout.segment(tagged), "by the files' tags" + ('' if _plain(tagged) in had else '; new to the library')
        for key in sorted(had, key=len, reverse=True):
            if len(key) >= 5 and any(key in _plain(n) for n in names):
                return had[key], 'by its name; you have packs of theirs'
        return None, 'neither tags nor names say'

    def _name(self, files, wrapped, stem):
        publisher = self.publisher or ''
        folder = wrapped[0] if wrapped else ''
        for text, why in ((folder, 'its folder'), (stem, 'the name of the zip or folder')):
            if not text:
                continue
            title = layout.segment(layout.title(text, files, publisher))
            if _plain(title) not in NO_NAME and _plain(title) != _plain(publisher) and re.search(r'[^\W\d_]{3}', title):
                return title, why if title != layout.title('x', files, publisher) else "the files' album tag"
        return None, 'its name says nothing'

    def tell(self, say):
        say(self.source)
        for what, value, why in (('kind', self.kind, self.kind_why), ('publisher', self.publisher, self.publisher_why), ('pack', self.name, self.name_why)):
            option = 'name' if what == 'pack' else what
            hint = {'kind': '|'.join(k.lower() for k in layout.KINDS), 'publisher': '"<who made it>" (or Other)', 'pack': '"<its name>"'}[what]
            say(f'  {what:10} {value}  ({why})' if value else f"  {what:10} can't tell ({why}): give --{option} {hint}")
        if self.target:
            say(f"  goes to    {os.path.join(self.root, *self.target.split('/'))}")
        if self.alike:
            say(f"  same name  {', '.join(self.alike[:3])}")


def _plain(text):
    return re.sub(r'[\W_]+', '', text or '').lower()


def _size(n):
    return f'{n / 1e9:.1f} GB' if n >= 1e9 else f'{n / 1e6:.1f} MB'


def _delete(folder):
    """A folder of our own; what was copied from a read-only file is read-only too."""
    def writable(remove, path, _):
        os.chmod(path, 0o700)
        remove(path)
    if os.path.isdir(long_path(folder)):
        shutil.rmtree(long_path(folder), onexc=writable)


def _stamp(source):
    """Changes when the zip, or any file of the folder, does."""
    if not os.path.isdir(source):
        s = os.stat(source)
        return f'{s.st_size} {s.st_mtime_ns}'
    base, h = long_path(source), hashlib.sha1()
    for folder, folders, files in os.walk(base):
        folders.sort()
        for f in sorted(files):
            s = os.stat(os.path.join(folder, f))
            h.update(f'{folder[len(base):]}/{f} {s.st_size} {s.st_mtime_ns}\n'.encode('utf-8', 'replace'))
    return h.hexdigest()


def _unzip(source, folder):
    """Into folder, whole or not at all (zipfile checks each file's CRC). Zips inside it are unzipped too, in folders of their names."""
    part = folder + '.part'
    _delete(part)
    todo = [(source, part)]
    try:
        while todo:
            archive, to = todo.pop()
            with zipfile.ZipFile(long_path(archive)) as z:
                need, free = sum(i.file_size for i in z.infolist()), shutil.disk_usage(os.path.dirname(folder)).free
                if need > free * 0.95:
                    raise SystemExit(f'{source} needs {_size(need)} unzipped and {os.path.dirname(folder)} has {_size(free)} free')
                os.makedirs(long_path(to), exist_ok=True)
                seen = set()
                for i in z.infolist():
                    if not i.flag_bits & 0x800:                  # not marked as UTF-8, but often is (made on a Mac)
                        try:
                            i.filename = i.filename.encode('cp437').decode('utf-8')
                        except UnicodeError:
                            pass
                    path = z.extract(i, long_path(to))
                    if i.is_dir():
                        continue
                    if path.lower() in seen:
                        raise SystemExit(f'{source} has two files that would be one here ({i.filename}): unzip it yourself and give the folder')
                    seen.add(path.lower())
                    if path.lower().endswith('.zip') and not os.path.basename(path).startswith('._') and zipfile.is_zipfile(path):
                        to_folder = os.path.splitext(path)[0]
                        todo.append((path, to_folder + ' (zip)' if os.path.exists(to_folder) else to_folder))
            if archive != source:
                os.remove(long_path(archive))
    except (NotImplementedError, RuntimeError, zipfile.BadZipFile) as e:      # a packing Python lacks, a password, a broken download
        raise SystemExit(f'could not unzip {source} ({e}): download it again, or unzip it with another program and give the folder')
    os.rename(long_path(part), long_path(folder))


# What the library has already

PIECE = 2.0                 # seconds compared, from the middle; a sound that is silent there is compared whole


def _twins(db, root, folder, sounds, target):
    """{src: path in the library} of the sounds the library has: the same length in samples and the same samples but for a level and the
    rounding to fewer bits. So another form of the same recording is found too, but not one cut or resampled."""
    import soundfile
    had = defaultdict(list)
    for r in db.execute('SELECT path, rate, channels, duration FROM files WHERE error IS NULL AND duration > 0'):
        had[(r['rate'], r['channels'], round(r['duration'] * r['rate']))].append(r['path'])
    new = defaultdict(list)
    for i in sounds:
        try:
            f = soundfile.info(long_path(os.path.join(folder, i['src'])))
        except Exception:
            continue
        key = (f.samplerate, f.channels, f.frames)
        if key in had:
            new[key].append(i['src'])
    first = (target or '').replace('/', os.sep).lower() + os.sep

    def one(key):
        waiting = {src: _piece(os.path.join(folder, src)) for src in new[key]}
        out = {}
        for path in sorted(had[key], key=lambda p: not p.lower().startswith(first)):      # its own place in the library first
            theirs = _piece(os.path.join(root, path))
            for src in [s for s, x in waiting.items() if _same(x, theirs)]:
                out[src] = path
                del waiting[src]
            if not waiting:
                break
        return out
    found = {}
    with ThreadPoolExecutor(flac.default_workers()) as pool:
        for part in pool.map(one, list(new)):
            found.update(part)
    return found


def _piece(path):
    import numpy as np
    import soundfile
    try:
        with soundfile.SoundFile(long_path(path)) as f:
            n = round(PIECE * f.samplerate)
            f.seek(max(0, (f.frames - n) // 2))
            x = f.read(n, dtype='float32', always_2d=True)
            if not x.any():
                f.seek(0)
                x = f.read(dtype='float32', always_2d=True)
        return np.nan_to_num(x, nan=0.0, posinf=0.0, neginf=0.0)
    except Exception:
        return None


def _same(a, b):
    import numpy as np
    if a is None or b is None or a.shape != b.shape:
        return False
    peak, power = float(np.abs(a).max(initial=0)), float((b * b).sum(dtype=np.float64))
    if not peak or not power:
        return not peak and not power
    level = float((a * b).sum(dtype=np.float64)) / power
    return level > 0 and float(np.abs(a - level * b).max()) <= min(1.6 / 32768 * max(1.0, level), 0.05 * peak)
