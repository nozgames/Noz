"""Prints the first results of every line of queries.txt, to judge by eye after a change. python -m queries [words of one query]"""
import sys
from pathlib import Path

from soundsearch import config, search, store

sys.stdout.reconfigure(encoding='utf-8', errors='replace')
db = store.connect(config.db_path())
lines = [' '.join(sys.argv[1:])] if sys.argv[1:] else [
    x.strip() for x in Path(__file__).with_name('queries.txt').read_text('utf-8').splitlines() if x.strip() and not x.startswith('#')]
for line in lines:
    print(f'\n## {line}')
    for r in search.search(db, line, limit=5)['results']:
        folder = r['path'].split('\\')[-2]
        print(f"  {r['match']:4.0%} {r['score']:6} {r.get('sound', 0):4} {r.get('found_by', ''):15} {r['kind']:8} {r['duration']:6} x{r['variation_count']:<3} {r['name'][:80]}  <{folder[:40]}>  {{{r['pack'][:45]}}}")
