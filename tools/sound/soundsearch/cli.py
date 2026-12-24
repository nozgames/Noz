import argparse
import json
import os
import sys

from . import config, store

ABOUT = """Find sounds in the local sound library, from any project. The library is never changed.

  sounds search "heavy wooden door slam"
  sounds search "goblin death" --kind voice --max 2
  sounds like 12345            sounds that sound like this one
  sounds info 12345            everything about one result, with all its variations
  sounds look 12345 a.wav      a picture of how they sound; `sounds check` judges them

Variations of one sound (Gunshot B 001..004) are one result; the same sound in other formats is listed by `info`."""


def main(argv=None):
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding='utf-8', errors='replace')
    argv = list(sys.argv[1:] if argv is None else argv)
    for i in range(len(argv) - 1, 0, -1):                   # argparse takes the -roomy of `--tag -roomy` for an option
        if argv[i - 1] == '--tag' and argv[i].startswith('-') and not argv[i].startswith('--'):
            argv[i - 1:i + 1] = [f'--tag={argv[i]}']
    args = _parser().parse_args(argv)
    try:
        return args.run(args) or 0
    except KeyboardInterrupt:
        print('stopped: what was done is kept, run it again to go on', file=sys.stderr)
        return 130


def _parser():
    common = argparse.ArgumentParser(add_help=False)
    common.add_argument('--db', help='the index file (default: $SOUNDS_DB, else data/sounds.db in the data folder, $SOUNDS_HOME)')
    as_json = argparse.ArgumentParser(add_help=False)
    as_json.add_argument('--json', action='store_true', help='JSON instead of text')
    p = argparse.ArgumentParser(prog='sounds', description=ABOUT, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest='command', required=True, metavar='command')

    c = sub.add_parser('search', parents=[common, as_json], help='find sounds by words',
                       description='Find sounds by words: what it is, what it does, what it is made of, how it sounds. Names decide most; the audio '
                                   'model also finds sounds by what they sound like ("found by"). "75% match" on a result means its text '
                                   'lacks some of the words, or has only a related one.')
    c.add_argument('words', nargs='+', help='what to look for')
    _filters(c)
    c.add_argument('--tag', action='append', default=[], metavar='TAG',
                   help='only results in the top third for this tag among those the words find, the best by both first: boomy, -roomy (or not-roomy); '
                        'several at once. ' + _tag_names())
    c.add_argument('--words-only', action='store_true', help='by names and text alone: no model, always instant')
    c.set_defaults(run=_search)

    c = sub.add_parser('like', parents=[common, as_json], help='find sounds that sound like one you have',
                       description='Find sounds that sound like one in the library, whatever they are called. Its own variations are left out: see `info`.')
    c.add_argument('sound', nargs='+', help='an id from a search, a path, or a file name')
    _filters(c)
    c.set_defaults(run=_like)

    c = sub.add_parser('info', parents=[common, as_json], help='everything about one sound')
    c.add_argument('sound', nargs='+', help='an id from a search, a path, or a file name')
    c.set_defaults(run=_info)

    c = sub.add_parser('packs', parents=[common, as_json], help='the packs, with their sizes and license files')
    c.add_argument('name', nargs='*', help='only packs with this in their name')
    c.set_defaults(run=_packs)

    c = sub.add_parser('stats', parents=[common, as_json], help='totals')
    c.add_argument('--dropped', action='store_true', help='also the repeated texts kept out of the search')
    c.set_defaults(run=_stats)

    c = sub.add_parser('index', parents=[common], help='read new and changed sounds, drop removed ones',
                       description='Read new and changed sounds, drop removed ones. Safe to stop: run it again to go on. '
                                   'Also needed after a change to the data folder\'s rules/kinds.txt.')
    c.add_argument('--root', help='the library (default: the one indexed before, else $SOUNDS_ROOT)')
    c.add_argument('--reread', action='store_true', help='read every file again')
    c.set_defaults(run=_index)

    c = sub.add_parser('measure', parents=[common], help='measure loudness, start, attack, tail and brightness of new sounds',
                       description='Measure the sounds not measured yet (FLAC, mp3 and ogg need the environment: README, "Setup"). Safe to stop: run it again to go on.')
    c.add_argument('--limit', type=int, metavar='N', help='at most this many sounds')
    c.add_argument('--seconds', type=float, metavar='S', help='stop after about this long')
    c.set_defaults(run=_measure)

    c = sub.add_parser('traits', parents=[common], help='measure the numbers behind the tags (boomy, roomy, ...) of new sounds',
                       description='Measure the sounds (not music) whose tags have no numbers yet, for `check`, `info` and `search --tag`. In the '
                                   'background, 4 processes at most. Needs the environment (README, "Setup"). Safe to stop: run it again to go on.')
    c.add_argument('--role', help='only the sounds of this role (or of a search, or ids), as `check --role` takes it')
    c.add_argument('--workers', type=int, default=4, choices=range(1, 5), metavar='N', help='processes (default and most 4)')
    c.add_argument('--limit', type=int, metavar='N', help='at most this many sounds')
    c.add_argument('--seconds', type=float, metavar='S', help='stop after about this long')
    c.set_defaults(run=_traits)

    c = sub.add_parser('listen', parents=[common], help='hear new sounds with the audio model, for search by sound and `like`',
                       description='Hear the sounds not heard yet (not music) with the audio model; needs the environment and a GPU '
                                   '(README, "Setup"). Safe to stop: run it again to go on.')
    c.add_argument('--limit', type=int, metavar='N', help='at most this many sounds')
    c.add_argument('--seconds', type=float, metavar='S', help='stop after about this long')
    c.set_defaults(run=_listen)

    c = sub.add_parser('flac', parents=[common], help='make a new library of FLAC files, one file a sound in each pack, and move the index to it',
                       description='A new library made from the indexed one: every sound as FLAC (checked against its source), the other forms '
                                   'of a sound in the same pack left out, arranged as the data folder\'s rules/layout.txt says (Kind/Publisher/Pack). The old '
                                   'library is only read. Steps: --plan (writes the plan, changes nothing), --run (safe to stop: run it again '
                                   'to go on), --repoint (backs the index up, then points it at the new library). README, "The FLAC library".')
    step = c.add_mutually_exclusive_group(required=True)
    step.add_argument('--plan', action='store_true', help='write the plan and its totals; nothing else changes')
    step.add_argument('--run', action='store_true', dest='carry_out', help='carry the plan out')
    step.add_argument('--repoint', action='store_true', help='point the index at the new library (after a whole run)')
    c.add_argument('--target', help='the new library (always needed)')
    c.add_argument('--source', help='the old library (default: the indexed one)')
    c.add_argument('--plan-file', help='the plan (default data/flac-plan.json beside the index)')
    c.add_argument('--packs', nargs='*', help="only old packs with one of these in their path, '(loose files)' for the root's (a trial)")
    c.add_argument('--workers', type=int, help='--run: processes (default 4; every one in the background: low CPU, disk and memory priority)')
    c.add_argument('--limit', type=int, metavar='N', help='--run: at most this many files')
    c.set_defaults(run=_flac)

    c = sub.add_parser('verify', parents=[common], help='check that the new library holds every file of the old one',
                       description='Before the old library is deleted: every file of it is accounted for in the new one: (a) converted and '
                                   'decoding to the same samples, (b) copied byte for byte, (c) a dropped form of a kept sound, compared with it '
                                   'by length and by ear, (d) junk left out on purpose, (e) unaccounted. Report: data/verify-report.txt, log: '
                                   'data/verify.log. Safe to stop: run it again to go on. Changes nothing without --fix.')
    c.add_argument('--source', help='the old library (default: the one `sounds flac` moved the index from)')
    c.add_argument('--target', help='the new library (default: the indexed one)')
    c.add_argument('--workers', type=int, help='processes (default and most 4; every one in the background: low CPU, disk and memory priority)')
    c.add_argument('--fix', action='store_true', help='make the safety copies: a flagged dropped form as "<name> (alt).flac" beside its kept '
                                                      'file (and in the index), an unaccounted file into Unsorted/From old library, a failed '
                                                      'file redone; then check again')
    c.add_argument('--limit', type=int, metavar='N', help='check at most this many files (a trial)')
    c.set_defaults(run=_verify)

    c = sub.add_parser('relocate', parents=[common], help='point the index at the library after it was moved or renamed',
                       description='After the library folder was moved or renamed: every path of the index under '
                                   'the old root is rewritten to the new one, in one transaction, the index backed up first to '
                                   'data/sounds-before-relocate.db. Where files were before (source_path, moves) is history and stays.')
    c.add_argument('old', help='the root the index has now')
    c.add_argument('new', help='where the library is now')
    c.set_defaults(run=_relocate)

    c = sub.add_parser('publishers', parents=[common, as_json], help='the publishers, with their packs, sounds and hours',
                       description='Each publisher of the library (the folder after the kind: SFX/<publisher>/<pack>), most sounds first.')
    c.add_argument('name', nargs='*', help='only publishers with this in their name')
    c.set_defaults(run=_publishers)

    from . import check, export, guide, look, play, verdicts      # for agents putting a sound into a game: their own modules
    for command in (look, check, verdicts, export, play, guide):
        command.add_parser(sub, common, as_json)
    return p


def _tag_names():
    from . import tags
    by = {}
    for t in [*tags.TAGS, *tags.OPPOSITE]:
        by.setdefault(tags.confidence(t), []).append(t)
    return '; '.join(f"{how}: {', '.join(names)}" for how, names in by.items())


def _filters(c):
    c.add_argument('--kind', choices=['sfx', 'voice', 'speech', 'vocal', 'music', 'ambience'],
                   help='voice is speech (words) and vocal (grunts, screams, creatures)')
    c.add_argument('--pack', help='only packs with this in their name')
    c.add_argument('--publisher', help='only packs of publishers with this in their name (`sounds publishers` lists them)')
    c.add_argument('--min', type=float, metavar='S', help='at least this many seconds')
    c.add_argument('--max', type=float, metavar='S', help='at most this many seconds')
    c.add_argument('--limit', type=int, default=10, metavar='N', help='results (default 10)')
    c.add_argument('--variations', type=int, default=4, metavar='N', help='variations named per result (default 4)')


def _open(args, create=False):
    return store.connect(config.db_path(args.db), create)


def _say(text):
    print(text, flush=True)


def _index(args):
    from . import index
    db = _open(args, create=True)
    index.run(db, args.root or store.get(db, 'root') or config.root_option(), say=_say, reread=args.reread)


def _measure(args):
    from . import measure
    measure.run(_open(args), args.limit, args.seconds, say=_say)


def _traits(args):
    from . import tags, traits
    from .export import needs
    needs()
    db = _open(args)
    traits.run(db, tags.members(db, args.role)[2] if args.role else None, args.limit, args.seconds, args.workers, say=_say)


def _listen(args):
    from . import embed, listen, models
    db = _open(args)
    try:
        import soundfile, soxr, torch, transformers  # noqa: F401, E401
    except ImportError as e:
        raise SystemExit(f'no audio model here ({e}): see "Setup" in the README')
    store.repack_embeddings(db)
    if not embed.missing(db) and store.get(db, f'usual words {embed.MODEL}'):
        return _say('0 sounds to hear')
    models.be_modest()
    model = models.PeAv('cuda')
    embed.usual_words(db, model.name, model.text)
    model.forget_words()
    embed.run(db, model, listen.waves, models.hear, args.limit, args.seconds, say=_say)


def _flac(args):
    from . import flac
    if not args.target:
        raise SystemExit('give --target: the folder of the new library')
    db_file = config.db_path(args.db)
    plan_file = args.plan_file or str(db_file.parent / 'flac-plan.json')
    if args.plan:
        db = _open(args)
        source = args.source or store.get(db, 'root')
        result = flac.plan(db, args.target, source_root=source, chosen=args.packs)
        if result['missing']:
            print('the data folder\'s rules/layout.txt has no line for these packs; add them (suggestions below) and run --plan again:')
            for old, new in result['missing'].items():
                print(f'{old or "(loose files)"} = {new}')
            return 1
        flac.write_plan(result, plan_file)
        flac.write_listing(result, plan_file.removesuffix('.json') + '.txt', source, args.target)
        print(json.dumps(result['summary'], indent=1))
        print(f'plan: {plan_file} (readable: {plan_file.removesuffix(".json")}.txt)')
    elif args.carry_out:
        source = args.source or store.get(_open(args), 'root')
        counts = flac.run(plan_file, source, args.target, str(db_file.parent / 'flac-state.db'), str(db_file.parent / 'flac.log'),
                          args.workers, say=_say, limit=args.limit, packs=args.packs)
        return 1 if counts.get('failed') else 0
    else:
        flac.repoint(db_file, plan_file, str(db_file.parent / 'flac-state.db'), args.target, say=_say)


def _verify(args):
    from . import verify
    db_file = config.db_path(args.db)
    db = _open(args)
    target = args.target or store.get(db, 'root')
    olds = [r[0] for r in db.execute('SELECT DISTINCT old_root FROM moves WHERE old_root IS NOT NULL')]
    db.close()
    source = args.source or (olds[0] if len(olds) == 1 else None)
    if not source:
        raise SystemExit('give --source: the index does not say which library the new one was made from')
    data = db_file.parent
    totals = verify.verify(db_file, str(data / 'flac-plan.json'), str(data / 'flac-state.db'), str(data / 'verify-state.db'),
                           str(data / 'verify.log'), str(data / 'verify-report.txt'), source, target, args.workers, args.fix, say=_say,
                           limit=args.limit)
    return 1 if any(totals['problems'].values()) else 0


def _relocate(args):
    from . import relocate
    relocate.relocate(config.db_path(args.db), args.old, args.new, say=_say)


def _publishers(args):
    from . import search
    rows = search.publishers(_open(args), ' '.join(args.name))
    if args.json:
        return _print_json(rows)
    if not rows:
        print('no publishers: the library has none (it is not arranged by publisher), or none has this in its name')
        return 1
    for r in rows:
        print(f"{r['publisher']}  {r['packs']} packs, {r['sounds']} sounds, {r['hours']:.1f} h")


def _print_json(value):
    print(json.dumps(value, ensure_ascii=False, indent=1))


def _length(s):
    return '?' if s is None else f'{s:.2f} s' if s < 10 else f'{s:.0f} s' if s < 90 else f'{int(s) // 60}:{int(s) % 60:02}'


def _search(args):
    from . import search
    found = search.search(_open(args), ' '.join(args.words), args.kind, args.pack, args.min, args.max, args.limit, args.variations,
                          listen=not args.words_only, publisher=args.publisher, tag=args.tag)
    if args.json:
        return _print_json(found)
    if not found['results']:
        print('nothing found: try fewer or other words, or drop a filter')
        return 1
    _results(found)


def _like(args):
    from . import search
    found = search.like(_open(args), ' '.join(args.sound), args.kind, args.pack, args.min, args.max, args.limit, args.variations,
                        publisher=args.publisher)
    if args.json:
        return _print_json(found)
    if not found['results']:
        print('nothing found: drop a filter')
        return 1
    _results(found)


def _results(found):
    if 'tagged' in found:
        print(f"tags: 0 to 100 among {found['tagged']} results for these words; " + ', '.join(f'{t}: {how}' for t, how in found['confidence'].items()))
        if found.get('unmeasured'):
            print(f"{found['unmeasured']} results are left out: not measured yet (`sounds traits`)")
    for r in found['results']:
        more = f", {r['variation_count']} variations" if r['variation_count'] > 1 else ''
        part = f", {r['match']:.0%} match" if 0 < r.get('match', 1) < 1 else ''
        by = f", found by {r['found_by']}" if 'found_by' in r else f", {r['like']:.0%} alike" if 'like' in r else ''
        print(f"[{r['id']}] {r['name']}  ({r['kind']}, {_length(r['duration'])}{more}{part}{by}; {r['pack']})")
        print(f"    {r['path']}")
        if 'tags' in r:
            print('    ' + ', '.join(f'{t} {v}' for t, v in r['tags'].items()))
        rest = r['variation_count'] - 1 - len(r['variations'])
        if r['variations']:
            here = os.path.dirname(r['path'])
            names = [os.path.basename(v) if os.path.dirname(v) == here else v for v in r['variations']]
            print(f"    + {' | '.join(names)}" + (f' | {rest} more' if rest else ''))
    print('licenses:')
    without = [pack for pack, files in found['licenses'].items() if not files]
    for pack, files in found['licenses'].items():
        if files:
            print(f'    {pack}: {files[0]}' + (f' (+{len(files) - 1})' if len(files) > 1 else ''))
    if without:
        print(f"    no license file in: {', '.join(without)}")


def _info(args):
    from . import search
    found = search.info(_open(args), ' '.join(args.sound))
    if args.json:
        return _print_json(found)
    for key, value in found.items():
        if isinstance(value, dict):
            print(f'{key}:')
            for k, v in value.items():
                print(f"    {k}: {' / '.join(v) if isinstance(v, list) else v}")
        elif isinstance(value, list):
            print(f"{key}: {len(value) or 'none'}")
            for v in value:
                if isinstance(v, dict):
                    print(f"    [{v['id']}] {v['path']}  ({v['format'] if 'format' in v else _length(v['duration'])})")
                else:
                    print(f'    {v}')
        else:
            print(f'{key}: {value}')


def _packs(args):
    from . import search
    packs = search.find_packs(_open(args), ' '.join(args.name))
    if args.json:
        return _print_json([{k: p[k] for k in ('path', 'title', 'publisher', 'files', 'sounds', 'sets', 'licenses', 'readmes')} for p in packs])
    for p in packs:
        title = f"  \"{p['title']}\"" if p['title'] != p['path'].rsplit('/', 1)[-1] else ''
        by = f"  by {p['publisher']}" if p['publisher'] else ''
        print(f"{p['path'] or '(root)'}{title}{by}  {p['sets']} results, {p['sounds']} sounds, {p['files']} files"
              + ('' if p['licenses'] else '  (no license file)'))


def _stats(args):
    db = _open(args)

    def one(query):
        return db.execute(query).fetchone()[0] or 0
    out = {
        'index': str(config.db_path(args.db)), 'root': store.get(db, 'root'),
        'files': one('SELECT count(*) FROM files'), 'unreadable': one('SELECT count(*) FROM files WHERE error IS NOT NULL'),
        'sounds': one('SELECT count(DISTINCT sound_id) FROM places'), 'sets of variations': one('SELECT count(*) FROM sets'),
        'hours': round(one('SELECT sum(duration) FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id') / 3600, 1),
        'packs': one('SELECT count(*) FROM packs'), 'packs without a license file': one("SELECT count(*) FROM packs WHERE licenses = '[]'"),
        'kinds': {r[0]: r[1] for r in db.execute('SELECT kind, count(DISTINCT sound_id) FROM places GROUP BY 1 ORDER BY 2 DESC')},
        'kinds guessed': one("SELECT count(DISTINCT sound_id) FROM places WHERE why LIKE 'a guess%'"),
        'traits measured': one('SELECT count(*) FROM traits WHERE error IS NULL'),
        'measured': one('SELECT count(*) FROM measures WHERE error IS NULL'),
        'heard': {r[0]: r[1] for r in db.execute('SELECT model, count(*) FROM embeddings WHERE dim > 0 GROUP BY 1')},
        'could not be heard': one('SELECT count(*) FROM embeddings WHERE dim = 0')}
    if args.dropped:
        out['dropped'] = [{'pack': r[0], 'sets': r[1], 'text': r[2][:120]} for r in db.execute(
            'SELECT p.path, d.sets, d.text FROM dropped d JOIN packs p ON p.id = d.pack_id ORDER BY d.sets DESC')]
    if args.json:
        return _print_json(out)
    for key, value in out.items():
        if key == 'dropped':
            print('dropped (sets, pack, text):')
            for d in value:
                print(f"    {d['sets']:5} {d['pack']}: {d['text']}")
        else:
            print(f"{key}: {', '.join(f'{k} {v}' for k, v in value.items()) or 'none' if isinstance(value, dict) else value}")
