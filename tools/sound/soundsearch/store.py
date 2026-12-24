"""The index: one SQLite file. `files`, `catalogue` and `measures` are what was read; the rest is arranged from them again
whenever something changes (arrange.py)."""
import sqlite3

SCHEMA = 1

TABLES = """
CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT);

-- Read from the library. path is relative to the root.
CREATE TABLE IF NOT EXISTS files(
    id INTEGER PRIMARY KEY, path TEXT UNIQUE NOT NULL, size INTEGER, mtime INTEGER,
    duration REAL, rate INTEGER, channels INTEGER, bits INTEGER, codec TEXT, data_at INTEGER, data_size INTEGER,
    tags TEXT, audio_hash TEXT, error TEXT, lossy_source TEXT,
    source_path TEXT);                                                              -- where it was before `sounds flac`, full path
CREATE TABLE IF NOT EXISTS papers(path TEXT PRIMARY KEY);                           -- license and readme files
CREATE TABLE IF NOT EXISTS catalogue(source TEXT, name TEXT, fields TEXT);          -- rows of csv/xlsx lists that name a file
CREATE INDEX IF NOT EXISTS catalogue_name ON catalogue(name);

-- Measured from the sound itself, for the best file of a sound (measure.py).
CREATE TABLE IF NOT EXISTS measures(
    file_id INTEGER PRIMARY KEY, peak_db REAL, loudness REAL, start_s REAL, attack_s REAL, tail_s REAL, brightness_hz REAL,
    partial INTEGER, error TEXT);

-- More numbers from the sound itself, for ranks within a group of sounds (traits.py, tags.py).
CREATE TABLE IF NOT EXISTS traits(
    file_id INTEGER PRIMARY KEY, version INTEGER, rumble REAL, seconds REAL, rise REAL, decay REAL, c50 REAL, late REAL, tail30 REAL, bright REAL,
    boom REAL, thin REAL, warm REAL, harsh REAL, loud REAL, hit REAL, punch REAL, tonal REAL, pitch REAL, metal REAL, error TEXT);

-- One vector per sound and model (embed.py).
CREATE TABLE IF NOT EXISTS embeddings(file_id INTEGER, model TEXT, dim INTEGER, vector BLOB, PRIMARY KEY(file_id, model));

-- Arranged. sound_id: the best file of the same sound in other formats and packs; set_id: the first sound of its variations.
CREATE TABLE IF NOT EXISTS packs(id INTEGER PRIMARY KEY, path TEXT, title TEXT, licenses TEXT, readmes TEXT, files INTEGER, sounds INTEGER, sets INTEGER,
    publisher TEXT);
CREATE TABLE IF NOT EXISTS places(
    file_id INTEGER PRIMARY KEY, pack_id INTEGER, sound_id INTEGER, set_id INTEGER, kind TEXT, why TEXT, listed TEXT);
CREATE INDEX IF NOT EXISTS places_sound ON places(sound_id);
CREATE INDEX IF NOT EXISTS places_set ON places(set_id);
CREATE TABLE IF NOT EXISTS sets(
    id INTEGER PRIMARY KEY, pack_id INTEGER, name TEXT, kind TEXT, sounds INTEGER, min_duration REAL, max_duration REAL);
CREATE TABLE IF NOT EXISTS dropped(pack_id INTEGER, sets INTEGER, text TEXT);        -- repeated text kept out of the search
-- Where every file of an earlier library went when it was rebuilt (flac.py): kept as which file, or dropped for which.
CREATE TABLE IF NOT EXISTS moves(
    old_path TEXT PRIMARY KEY, old_root TEXT, file_id INTEGER, new_path TEXT, action TEXT, kept_id INTEGER, kept_path TEXT, note TEXT);
CREATE INDEX IF NOT EXISTS moves_file ON moves(file_id);
CREATE INDEX IF NOT EXISTS moves_kept ON moves(kept_id);
CREATE VIRTUAL TABLE IF NOT EXISTS words USING fts5(name, folder, keywords, description, pack, tokenize='porter unicode61 remove_diacritics 2');
"""


def connect(path, create=False):
    if not create and not path.exists():
        raise SystemExit(f'no index at {path}: run `sounds index` first')
    if create:
        path.parent.mkdir(parents=True, exist_ok=True)
    db = sqlite3.connect(path, timeout=60)
    db.row_factory = sqlite3.Row
    if create:
        db.execute('PRAGMA journal_mode=WAL')
        db.executescript(TABLES)
        if get(db, 'schema') is None:
            put(db, 'schema', SCHEMA)
            db.commit()
    db.execute('PRAGMA synchronous=NORMAL')
    if get(db, 'schema') != str(SCHEMA):
        raise SystemExit(f'{path} was made by another version of this tool: index into a new file with --db')
    _add_columns(db)
    return db


ADDED = {'files': [('lossy_source', 'TEXT'), ('source_path', 'TEXT')], 'packs': [('publisher', 'TEXT')]}
ADDED_TABLES = {'moves': TABLES[TABLES.index('-- Where every file'):TABLES.index('CREATE VIRTUAL TABLE')],
                'traits': TABLES[TABLES.index('-- More numbers'):TABLES.index('-- One vector')]}


def _add_columns(db):
    """Columns and tables added after an index was made: added in place, so an index never has to be made again for them."""
    for table, columns in ADDED.items():
        have = {r[1] for r in db.execute(f'PRAGMA table_info({table})')}
        missing = [(c, t) for c, t in columns if c not in have]
        if missing and have:
            with db:
                for c, t in missing:
                    db.execute(f'ALTER TABLE {table} ADD COLUMN {c} {t}')
    have = {r[0] for r in db.execute("SELECT name FROM sqlite_master WHERE type='table'")}
    for table, script in ADDED_TABLES.items():
        if table not in have:
            with db:
                db.executescript(script)


def repack_embeddings(db):
    """An index made before `listen` has this table WITHOUT ROWID, which gives every vector of 1 KB a page of 4 KB. Same columns, same content."""
    made = db.execute("SELECT sql FROM sqlite_master WHERE name='embeddings'").fetchone()
    if made and 'WITHOUT ROWID' not in made[0]:
        return
    with db:
        db.execute('BEGIN IMMEDIATE')
        db.execute('CREATE TABLE repacked(file_id INTEGER, model TEXT, dim INTEGER, vector BLOB, PRIMARY KEY(file_id, model))')
        db.execute('INSERT INTO repacked SELECT * FROM embeddings ORDER BY file_id')
        db.execute('DROP TABLE embeddings')
        db.execute('ALTER TABLE repacked RENAME TO embeddings')


def get(db, key):
    try:
        row = db.execute('SELECT value FROM meta WHERE key=?', (key,)).fetchone()
    except sqlite3.OperationalError:
        return None
    return row[0] if row else None


def put(db, key, value):
    db.execute('INSERT OR REPLACE INTO meta VALUES(?,?)', (key, str(value)))
