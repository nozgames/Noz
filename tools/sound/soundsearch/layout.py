"""Where each pack of the old library goes in the new one (`sounds flac`): rules/layout.txt in the data folder, one line a
pack.

    FX/castledoors_oakworks = SFX/Oak Works/Castle Doors

The left side is the pack as the index of the old library knows it (`sounds packs`), the right side its folder in the new library:
<Kind>/<Publisher>/<Pack> with Kind one of SFX, Ambience, Voice, Music; Unsorted/<name> for what is no pack; Projects/<name> for DAW
projects, copied byte for byte. Inside a pack the files keep their own folders, less what only wraps or only names a format
(target_folders)."""
import json
import os
import re
from collections import Counter
from pathlib import Path

from . import config, words

KINDS = ('SFX', 'Ambience', 'Voice', 'Music')
PACK_DEPTH = {**{k: 3 for k in KINDS}, 'Unsorted': 2, 'Projects': 2}      # written to the new library's layout.json
VERBATIM = 'Projects'
OTHER = 'Other'
INDEX_KINDS = {'sfx': 'SFX', 'ambience': 'Ambience', 'speech': 'Voice', 'vocal': 'Voice', 'music': 'Music'}
LONGEST = 240                                       # characters of a whole path, the root's included


def load(path=None):
    """{old pack: new pack folder}."""
    out = {}
    path = path or config.home() / 'rules' / 'layout.txt'
    if not Path(path).exists():
        return out
    for n, line in enumerate(Path(path).read_text('utf-8').splitlines(), 1):
        line = line.split('#', 1)[0].strip() if not line.lstrip().startswith('#') else ''
        if not line:
            continue
        old, eq, new = line.partition(' = ')
        if not eq:
            raise SystemExit(f'{path}:{n}: expected "<old pack> = <Kind>/<Publisher>/<Pack>"')
        old, new = old.strip(), new.strip().replace('\\', '/')
        check(new, f'{path}:{n}')
        out['' if old == '(loose files)' else old.replace('\\', '/')] = new
    return out


def check(new, where):
    parts = new.split('/')
    if parts[0] not in PACK_DEPTH or len(parts) != PACK_DEPTH[parts[0]] or not all(parts):
        raise SystemExit(f'{where}: "{new}" is not one of ' + ', '.join(f'{k}/<Publisher>/<Pack>' for k in KINDS)
                         + ', Unsorted/<name>, Projects/<name>')
    for p in parts:
        if p != segment(p):
            raise SystemExit(f'{where}: "{p}" has a character Windows does not allow in a folder name, or ends in a dot or space')


def file_name(name):
    """A file's own name, kept as it is but for what Windows does not take."""
    return re.sub(r'[<>:"/\\|?*\x00-\x1f]', '-', name).rstrip('. ') or '_'


def segment(name):
    """A folder or file name Windows takes: no <>:"/\\|?* or control characters, no trailing dot or space."""
    name = re.sub(r'[<>:"/\\|?*\x00-\x1f]', '-', name)
    name = re.sub(r'\s+', ' ', name).strip().rstrip('. ')
    return name or '_'


# Inside a pack

_BRACKETED_FORMAT = re.compile(r'\s*[\[(]\s*(?:(?:wav|mp3|ogg|hd|sd|hq|sq|\d+\s*-?\s*bits?|\d+(?:[.,_]\d+)?\s*k(?:hz)?)[\s,]*)+[\])]', re.I)


_FORMAT_ONLY = re.compile(r'(?i)(?:(?:the|all|in|and|files?|versions?|formats?|audio|sounds?|quality|high|low|res(?:olution)?|pcm|format)\s*)+')


def clean_folder(name, eight=False):
    """'' for a folder that only names a format ('WAV', '96kHz-24bit'); else the name without its format words
    ('Pack [HD WAV]' -> 'Pack'). In a pack with 8-bit sounds, 'N-bit' says how they sound and is kept."""
    if eight:
        return segment(name) if words.format_free(name, True).strip() else ''
    left = words.format_free(name).strip()
    if not left or words._FORMAT.search(name.replace('_', ' ')) and _FORMAT_ONLY.fullmatch(left):     # 'WAV Files', '24-bit Version'
        return ''
    cut = _BRACKETED_FORMAT.sub('', name)
    cut = words.format_cut(cut)
    cut = re.sub(r'[\s\-_]+$|^[\s\-_]+', '', re.sub(r'\(\s*\)|\[\s*\]', '', cut))
    return segment(cut if re.search(r'[^\W\d_]', cut) else name)


def wrapper(folder_lists):
    """The folders every one of these files is under (lists of folder names, relative to the pack): they only wrap the pack."""
    if not folder_lists:
        return []
    common = list(folder_lists[0])
    for folders in folder_lists[1:]:
        n = 0
        while n < len(common) and n < len(folders) and common[n].lower() == folders[n].lower():
            n += 1
        del common[n:]
        if not common:
            break
    return common


def target_folders(folders, wrapped, eight):
    """The folders of a file in its new pack: without the wrapper, without format-only folders, format words cut."""
    if [f.lower() for f in folders[:len(wrapped)]] == [w.lower() for w in wrapped]:
        folders = folders[len(wrapped):]
    out = []
    for f in folders:
        c = clean_folder(f, eight)
        if c:
            out.append(c)
    return out


def fit(root, pack, folders, name, longest=LONGEST):
    """Shortens the inner folders, then the name, until root/pack/folders/name fits; the extension is kept."""
    def total(fs, n):
        return len(os.path.join(root, pack, *fs, n))
    if total(folders, name) <= longest:
        return folders, name
    folders = list(folders)
    for keep in (48, 32, 20):
        folders = [segment(f[:keep].rstrip(' -_,.')) for f in folders]
        if total(folders, name) <= longest:
            return folders, name
    stem, ext = os.path.splitext(name)
    room = max(longest - total(folders, ext), 24)
    if len(stem) > room:            # the middle goes: the end has the take number, what tells one file from the next
        tail = min(16, room // 2)
        stem = stem[:room - tail - 1].rstrip(' -_,.') + '~' + stem[-tail:].lstrip()
    return folders, segment(stem) + ext


# A line for a pack the table does not have yet

def suggest(pack_path, files, publisher_hint=None):
    """'<Kind>/<Publisher>/<Pack>' for a pack of the old library: its main kind in the index, its publisher from its tags or 'Other',
    a tidy title. files: dicts with path, kind, tags. Only a suggestion: the table is edited by hand."""
    if not pack_path:
        return 'Unsorted/Loose files'
    kinds = Counter(INDEX_KINDS.get(f.get('kind'), 'SFX') for f in files)
    kind = kinds.most_common(1)[0][0] if kinds else 'SFX'
    publisher = publisher_hint or _publisher(files) or OTHER
    return f'{kind}/{segment(publisher)}/{segment(title(pack_path, files, publisher))}'


_SOFTWARE = re.compile(r'(?i)reaper|pro tools|logic pro|izotope|audition|soundforge|sound forge|nuendo|cubase|wavelab|audacity|lavf|ableton')


def _publisher(files, least=0.3):
    """The maker named by the most files' tags, when it is at least this share of them."""
    found = Counter()
    for f in files:
        tags = json.loads(f['tags']) if f.get('tags') else {}
        for field in ('artist', 'copyright'):
            for v in tags.get(field, [])[:1]:
                v = re.sub(r'(?i)\(c\)|©|copyright|all rights reserved|\b(19|20)\d\d\b|https?://\S+|www\.\S+|\(.*?\)', ' ', v)
                v = re.sub(r'\s+', ' ', v).strip(' -.,')
                if v and not _SOFTWARE.search(v) and re.search(r'[^\W\d]{2}', v):
                    found[v] += 1
    if found:
        name, n = found.most_common(1)[0]
        if n >= least * len(files):
            return name
    return None


def title(pack_path, files, publisher=''):
    """The pack's name for people: its album tag when most files agree, else its folder, less the publisher at its end."""
    albums = Counter()
    for f in files:
        tags = json.loads(f['tags']) if f.get('tags') else {}
        for v in tags.get('album', [])[:1]:
            albums[v] += 1
    if albums:
        name, n = albums.most_common(1)[0]
        if n >= 0.5 * len(files) and len(name) <= 80:
            return name.replace(':', ' -')
    name = pack_path.rsplit('/', 1)[-1]
    maker = re.sub(r'[\W_]+', '', publisher)
    if maker:
        name = re.sub(rf'(?i)(?<=\w)[-_]{maker}$', '', name)
    if re.fullmatch(r'[a-z0-9_]+', name):
        return words.split_words(name).title()
    return name.replace('_', ' ')
