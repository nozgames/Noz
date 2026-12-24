"""`sounds relocate <old root> <new root>`: the library folder was moved or renamed (X:\\old -> X:\\new); the index follows it.

Every text value of the index that is a path under the old root (the root setting, and any absolute path a table holds) is rewritten to
the new root, in one transaction, after a backup of the index beside it (sounds-before-relocate.db). The prefix is matched without regard
to case and only as a whole folder: X:\\old is not a prefix of X:\\older\\x. History stays as it was: files.source_path and the moves
table record where files were, and error texts what happened then. Files keep their ids, sizes and times, so `index` on the new root reads
nothing again, and their vectors and measures stay."""
import os
import sqlite3
from pathlib import Path

from . import store

HISTORY = {('files', 'source_path'), ('moves', '*'), ('measures', 'error'), ('files', 'error')}


def _under(value, old):
    """The rest of value after the folder old ('' for old itself), or None when value is not old or under it."""
    if not isinstance(value, str) or len(value) < len(old) or value[:len(old)].lower() != old.lower():
        return None
    rest = value[len(old):]
    if rest and rest[0] not in '\\/':
        return None
    return rest


def _norm(root):
    root = os.path.normpath(root)
    return root if root.endswith(':\\') or root in ('\\', '/') else root.rstrip('\\/')


def _text_columns(db):
    """[(table, column)] of every ordinary table's text columns, history left out (FTS tables and their shadows too: no paths there)."""
    out = []
    for (table, sql) in db.execute("SELECT name, sql FROM sqlite_master WHERE type='table'"):
        if sql is None or 'VIRTUAL TABLE' in sql.upper() or table.startswith('sqlite_') or (table, '*') in HISTORY:
            continue
        if db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND sql LIKE 'CREATE VIRTUAL TABLE%' AND ? LIKE name || '\\_%' ESCAPE '\\'",
                      (table,)).fetchone():
            continue
        for _, column, kind, *_ in db.execute(f'PRAGMA table_info("{table}")'):
            if (table, column) not in HISTORY and (kind or '').upper() in ('TEXT', ''):
                out.append((table, column))
    return out


def relocate(db_file, old_root, new_root, say=print, require_folder=True):
    """Rewrites the index's paths from old_root to new_root. Returns {(table, column): rows changed}."""
    db_file = Path(db_file)
    old, new = _norm(old_root), _norm(new_root)
    if old.lower() == new.lower():
        raise SystemExit('the old and the new root are the same')
    if require_folder and not os.path.isdir(new):
        raise SystemExit(f'no such folder: {new} (move or rename the library first)')
    db = store.connect(db_file)
    root = store.get(db, 'root')
    if root is None or _under(_norm(root), old) is None:
        db.close()
        raise SystemExit(f'the index is of {root}, not under {old}: nothing changed')
    backup = db_file.parent / 'sounds-before-relocate.db'
    if backup.exists():
        db.close()
        raise SystemExit(f'{backup} is there already: move it away first (it is the index as it was before an earlier relocate)')
    out = sqlite3.connect(backup)
    db.backup(out)
    out.close()
    say(f'index backed up to {backup}')
    changed = {}
    try:
        db.execute('BEGIN IMMEDIATE')
        for table, column in _text_columns(db):
            rows = db.execute(f'SELECT rowid, "{column}" FROM "{table}" WHERE substr("{column}", 1, ?) = ? COLLATE NOCASE',
                              (len(old), old)).fetchall()
            updates = [(new + rest, rowid) for rowid, value in rows if (rest := _under(value, old)) is not None]
            if updates:
                db.executemany(f'UPDATE "{table}" SET "{column}"=? WHERE rowid=?', updates)
                changed[(table, column)] = len(updates)
        db.execute('COMMIT')
    except BaseException:
        db.execute('ROLLBACK')
        db.close()
        raise
    db.close()
    for (table, column), n in changed.items():
        say(f'{table}.{column}: {n} rewritten')
    say(f'the index is now of {new}; `sounds index` reads nothing again')
    return changed
