"""Tests audio models on sounds whose names say what they are: does the name, asked as words, find its sound or its family? They are your own,
in the data folder's queries/named.tsv, a line each: what is asked <tab> the file's path in the library.
Run from this tool's folder with the environment: <data folder>\\.venv\\Scripts\\python -m queries.compare [extra sounds to hide them among]

Family: the other test sounds that share at least half of all the words of both names ('arrow hit', 'arrow hit wood').
Names are taken as the truth and nobody has listened: a miss can be a bad name, and a hit says only that model and name agree."""
import collections
import random
import sys
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

from soundsearch import config, listen, models, store

HERE = Path(__file__).parent
TEMPLATES = ('{}', 'The sound of {}.', '{} sound effect.')
BEST = TEMPLATES[1]
SHORT = {'plain': None}        # another way to try: 'silence to 2 s': 'silence', 'repeated to 2 s': 'repeat'
LENGTHS = (('under 1 s', 0, 1), ('1 to 5 s', 1, 5), ('5 s and longer', 5, 1e9), ('all', 0, 1e9))


def stem(w):
    for end in ('ing', 'ed', 'es', 's', 'y'):
        if w.endswith(end) and len(w) - len(end) >= 3:
            return w[:-len(end)]
    return w


def pad(w, rate, how):
    n = 2 * rate
    if how is None or len(w) >= n:
        return w
    return np.pad(w, (0, n - len(w))) if how == 'silence' else np.tile(w, -(-n // len(w)))[:n]


def main():
    import torch
    sys.stdout.reconfigure(encoding='utf-8', line_buffering=True)
    models.be_modest()
    extra = int(sys.argv[1]) if sys.argv[1:] else 0
    db = store.connect(config.db_path())
    root = Path(store.get(db, 'root'))
    test = [x.split('\t') for x in (config.home() / 'queries' / 'named.tsv').read_text('utf-8').splitlines() if not x.startswith('#')]
    asked = [q for q, _ in test]
    rows = [db.execute('SELECT f.duration, p.pack_id FROM files f JOIN places p ON p.file_id = f.id WHERE f.path=?', (p,)).fetchone() for _, p in test]
    length, packs = np.array([r[0] for r in rows]), {r[1] for r in rows}
    others = [r[0] for r in db.execute("SELECT f.path FROM sets s JOIN files f ON f.id = s.id WHERE s.kind <> 'music' AND f.error IS NULL ORDER BY f.id")]
    others = random.Random(5).sample(sorted(set(others) - {p for _, p in test}), extra)
    paths = [p for _, p in test] + others
    n = len(test)
    said = [{stem(w) for w in q.split()} - {'the', 'of', 'on', 'in', 'and'} for q in asked]
    family = np.array([[len(a & b) >= 0.5 * len(a | b) for b in said] for a in said])
    print(f'{n} named sounds in {len(packs)} packs, {family.sum(1).mean():.1f} in a family, among {len(paths)}')
    names = sorted({r[0].lower() for r in db.execute("SELECT name FROM sets WHERE kind NOT IN ('music', 'speech')")} - set(asked))
    names = random.Random(1).sample(names, 500)
    described = [x for x in (HERE / 'queries.txt').read_text('utf-8').split('# How a sound')[1].splitlines()[1:] if x]

    for make in (models.Clap2, models.PeAv):
        t = time.time()
        model = make('cuda')
        print(f'\n=== {model.name}: loaded in {time.time() - t:.0f} s')
        t = time.time()
        with ThreadPoolExecutor(12) as pool:
            waves = list(pool.map(lambda p: listen.waves(root / p, model.rate), paths))
        heard = sum(len(w) for ws in waves for w in ws) / model.rate
        print(f'{heard / 60:.0f} min to hear, read in {time.time() - t:.0f} s')
        torch.cuda.reset_peak_memory_stats()
        for short, how in SHORT.items():
            models.hear(model, waves[:20])
            t = time.time()
            v = models.hear(model, [[pad(w, model.rate, how) for w in ws] for ws in waves])
            spent = time.time() - t
            for template, centred in [(t, c) for t in TEMPLATES for c in (False, True)]:
                words = model.text([template.format(q) for q in asked])
                likeness = words @ v.T
                if centred:                                    # less what the sound scores for any words: some are near everything
                    usual = model.text([template.format(x) for x in names]).mean(axis=0)
                    likeness = (words - usual) @ v.T
                print(f'-- short sounds: {short}; asked as "{template}"{", centred" if centred else ""}; {spent:.0f} s ({heard / spent:.0f} x real time, {len(paths) / spent:.0f} sounds/s)')
                for among in sorted({n, len(paths)}):
                    order = np.argsort(-likeness[:, :among], axis=1)
                    relevant = np.zeros((n, among), bool)
                    relevant[:, :n] = family
                    first = {'family': np.take_along_axis(relevant, order, 1).argmax(1), 'the sound': (order == np.arange(n)[:, None]).argmax(1)}
                    for what, rank in first.items():
                        print(f'   {what:9} among {among:5}', '  |  '.join(
                            f'{name} ({int(m.sum())}): ' + ' '.join(f'{(rank[m] < k).mean():4.0%}' for k in (1, 5, 10))
                            for name, lo, hi in LENGTHS for m in [(length >= lo) & (length < hi)]))
                if centred and template == BEST:
                    tops = [(q, np.argsort(-((model.text([template.format(q)]) - usual) @ v.T)[0])[:5]) for q in described]
        print(f'most GPU memory {torch.cuda.max_memory_allocated() / 1e9:.1f} GB')
        for q, top in tops:
            print(f'   {q}:  ' + ' | '.join(Path(paths[i]).stem[:45] for i in top))
        del model, waves
        torch.cuda.empty_cache()


if __name__ == '__main__':
    main()
