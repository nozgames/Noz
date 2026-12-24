"""What the sounds sound like: one vector per sound and model, for "sounds like these words" and "more like this".

`sounds listen` makes them (run), one per sound, from its best file; only new and changed sounds the next time, since a vector goes when its
file changes (index.py). The model is PE-AV (models.py); another one has another name, so its vectors stand beside these.
A vector is kept as one signed byte a number: 1 KB a sound, and the likeness of two sounds stays right to about 0.001. A sound that could not
be heard is kept with no vector (dim 0), so it is not tried at every run; it is tried again when its file changes."""
import os
import time
from concurrent.futures import ThreadPoolExecutor

from . import models, store

MODEL = models.PeAv.name
KINDS = ('sfx', 'speech', 'vocal', 'ambience')       # not music: many hours to hear, and seldom asked for by how it sounds
ASKED = 'The sound of {}.'                           # how a query is put to the model: best of three wordings in queries/compare.py
BATCH, BATCH_SECONDS = 320, 900                     # kept together: at most this many sounds and about this much to hear (170 MB)


def missing(db, model=MODEL, kinds=KINDS):
    """[(file id, full path)]: the best file of every sound of these kinds without a vector of this model."""
    root = store.get(db, 'root')
    return [(r[0], os.path.join(root, r[1])) for r in db.execute(f"""
        SELECT f.id, f.path FROM files f JOIN places p ON p.file_id = f.id AND p.sound_id = f.id
        LEFT JOIN embeddings e ON e.file_id = f.id AND e.model = ?
        WHERE e.file_id IS NULL AND p.kind IN ({','.join('?' * len(kinds))}) ORDER BY f.path""", (model, *kinds))]


def pack(vector):
    import numpy as np
    v = np.asarray(vector, np.float32)
    return np.round(v * (127 / max(float(np.abs(v).max()), 1e-12))).astype(np.int8).tobytes()


def put(db, model, vectors):
    """vectors: {file id: array}."""
    with db:
        db.executemany('INSERT OR REPLACE INTO embeddings VALUES(?,?,?,?)', [(i, model, len(v), pack(v)) for i, v in vectors.items()])


def vector(db, model, file_id):
    """The vector of one sound, length 1, or None."""
    import numpy as np
    r = db.execute('SELECT vector FROM embeddings WHERE file_id=? AND model=? AND dim > 0', (file_id, model)).fetchone()
    if not r:
        return None
    v = np.frombuffer(r[0], np.int8).astype(np.float32)
    return v / max(float(np.linalg.norm(v)), 1e-12)


def likeness(db, model, vector, less=None):
    """(file ids, likeness of each to the vector) for every sound in the index that has a vector. less: a vector taken off every sound
    first (and the caller takes it off its own)."""
    import numpy as np
    rows = db.execute("""SELECT e.file_id, e.vector FROM embeddings e JOIN places p ON p.file_id = e.file_id AND p.sound_id = e.file_id
                         WHERE e.model = ? AND e.dim > 0""", (model,)).fetchall()
    if not rows:
        return np.zeros(0, np.int64), np.zeros(0, np.float32)
    ids = np.fromiter((r[0] for r in rows), np.int64, len(rows))
    vectors = np.frombuffer(b''.join(r[1] for r in rows), np.int8).reshape(len(rows), -1)
    vector = np.asarray(vector, np.float32)
    columns = np.stack([vector, less]) .T if less is not None else vector[:, None]
    out = np.empty(len(rows), np.float32)
    for i in range(0, len(rows), 4096):                                # in parts: as floats they are four times the size
        part = vectors[i:i + 4096].astype(np.float32)
        length = np.sqrt(np.einsum('ij,ij->i', part, part))
        dots = (part @ columns) / np.maximum(length, 1e-12)[:, None]    # with the vector, and with what is taken off
        if less is None:
            out[i:i + 4096] = dots[:, 0]
        else:                                                           # (u - l).q / |u - l|, u of length 1
            out[i:i + 4096] = (dots[:, 0] - float(less @ vector)) / np.sqrt(np.maximum(1 - 2 * dots[:, 1] + float(less @ less), 1e-12))
    return ids, out


def nearest(db, model, vector, limit=20, less=None):
    """[(file id, likeness -1..1)], the most alike first."""
    import numpy as np
    if less is not None:
        vector = vector - less
        vector = vector / max(float(np.linalg.norm(vector)), 1e-12)
    ids, like = likeness(db, model, vector, less)
    return [(int(ids[i]), float(like[i])) for i in np.argsort(-like, kind='stable')[:limit]]


def usual_sound(db, model):
    """The mean of all sounds' vectors. Sounds have much in common (its length is near 0.9), so even unrelated sounds are much alike; with
    it taken off both, unrelated is near 0, close kin 75% and more, and the order barely changes. Kept until a tenth more have been heard."""
    import json

    import numpy as np
    key = f'usual sound {model}'
    count = db.execute('SELECT count(*) FROM embeddings WHERE model=? AND dim > 0', (model,)).fetchone()[0]
    kept = json.loads(store.get(db, key) or '{"count": 0}')
    if count and abs(count - kept['count']) > count / 10:
        total = np.zeros(0, np.float64)
        for (blob,) in db.execute('SELECT vector FROM embeddings WHERE model=? AND dim > 0', (model,)):
            v = np.frombuffer(blob, np.int8).astype(np.float64)
            total = total + v / np.linalg.norm(v) if total.size else v / np.linalg.norm(v)
        kept = {'count': count, 'mean': [round(float(x), 6) for x in total / count]}
        with db:
            store.put(db, key, json.dumps(kept))
    return np.array(kept['mean'], np.float32) if count else None


def usual_words(db, model, text):
    """The mean vector of 2000 names from the library put as queries: what any words have in common. A query is compared without it, or
    sounds that are a little near to everything come up for everything (queries/compare.py shows what it brings)."""
    import json
    import random

    import numpy as np
    key = f'usual words {model}'
    kept = store.get(db, key)
    if kept:
        return np.array(json.loads(kept), np.float32)
    names = sorted({r[0].lower() for r in db.execute("SELECT name FROM sets WHERE kind NOT IN ('music', 'speech')")})
    names = random.Random(1).sample(names, min(2000, len(names)))
    mean = np.mean([v for i in range(0, len(names), 50) for v in text([ASKED.format(n) for n in names[i:i + 50]])], axis=0)
    with db:
        store.put(db, key, json.dumps([round(float(x), 6) for x in mean]))
    return mean


def batches(db, todo):
    """todo in parts of one batch each."""
    from .listen import spans
    lengths = dict(db.execute('SELECT id, duration FROM files').fetchall())
    part, seconds = [], 0.0
    for job in todo:
        own = sum(n for _, n in spans(lengths.get(job[0]) or 1))
        if part and (len(part) == BATCH or seconds + own > BATCH_SECONDS):
            yield part
            part, seconds = [], 0.0
        part.append(job)
        seconds += own
    if part:
        yield part


def run(db, model, read, hear, limit=None, seconds=None, say=print):
    """read(path, rate) -> pieces; hear(model, [pieces]) -> vectors. Kept batch by batch: stop it and run it again at any time."""
    import numpy as np
    todo = missing(db, model.name)
    if not todo:
        return say('0 sounds to hear')
    left = len(todo)
    todo = todo[:limit]
    say(f'{left} sounds to hear' + (f', {len(todo)} now' if len(todo) < left else ''))
    started, said, done, heard, failed, silent = time.time(), time.time(), 0, 0.0, [], 0

    def one(job):
        try:
            return read(job[1], model.rate)
        except Exception as e:
            return f'{type(e).__name__}: {e}'

    def load(jobs, pool):
        return jobs, list(pool.map(one, jobs))
    with ThreadPoolExecutor(6) as pool, ThreadPoolExecutor(1) as ahead:      # the next batch is read while this one is heard
        parts = batches(db, todo)
        coming = ahead.submit(load, next(parts, []), pool)
        while done < len(todo):
            jobs, waves = coming.result()
            coming = ahead.submit(load, next(parts, []), pool)
            good = []
            for job, w in zip(jobs, waves):
                if isinstance(w, str):
                    failed.append((job[1], w))
                elif max(float(np.abs(p).max()) for p in w) < 1e-4:
                    silent += 1
                else:
                    good.append((job[0], w))
            if good:
                heard_now = dict(zip([g[0] for g in good], hear(model, [g[1] for g in good])))
                odd = [i for i, v in heard_now.items() if not np.isfinite(v).all()]
                failed += [(path, 'the model gave no number') for i, path in jobs if i in odd]
                put(db, model.name, {i: v for i, v in heard_now.items() if i not in odd})
            done += len(jobs)
            heard += sum(len(p) for _, w in good for p in w) / model.rate
            spent = time.time() - started
            del waves, good
            if time.time() - said > 60:
                said = time.time()
                say(f'  {done} of {len(todo)}, {heard / 3600:.1f} h heard in {spent / 60:.0f} min, about {spent / done * (len(todo) - done) / 60:.0f} min to go')
            if seconds and spent > seconds:
                break
    if failed:
        ids = {path: i for i, path in todo}
        with db:
            db.executemany('INSERT OR REPLACE INTO embeddings VALUES(?,?,0,?)', [(ids[path], model.name, b'') for path, _ in failed])
    for path, error in failed[:20]:
        say(f'  could not hear {path}: {error}')
    say(f'{done} done ({len(failed)} could not be heard, {silent} silent), {left - done} left, {heard / 3600:.1f} h in {(time.time() - started) / 60:.0f} min')


def listen_all(db, limit=None, seconds=None, say=print):
    """`sounds listen`: hears what is missing with the real model. SystemExit says why it can't."""
    from . import listen
    try:
        import soundfile, soxr, torch, transformers  # noqa: F401, E401
    except ImportError as e:
        raise SystemExit(f'no audio model here ({e}): see "Setup" in the README')
    store.repack_embeddings(db)
    if not missing(db) and store.get(db, f'usual words {MODEL}'):
        return say('0 sounds to hear')
    if not torch.cuda.is_available():
        raise SystemExit('hearing sounds needs an NVIDIA card (README, "Setup")')
    models.be_modest()
    model = models.PeAv('cuda')
    usual_words(db, model.name, model.text)
    model.forget_words()
    run(db, model, listen.waves, models.hear, limit, seconds, say=say)
