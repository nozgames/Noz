"""What names and embedded text say: words, the same sound in another format, variations, kinds. Pure functions, no files.

Changing anything here makes the next `index` arrange the sounds again (seconds to a minute, no sound file is read)."""
import re

# Words

def split_words(text):
    """'OakWorksSFX_WoodenDoor-02' -> 'Oak Works SFX Wooden Door 02'."""
    text = re.sub(r"(?<=\w)['’](?=\w)", '', text)
    text = re.sub(r'[^\w]+|_+', ' ', text)
    text = re.sub(r'(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])', ' ', text)
    text = re.sub(r'(?<=[A-Za-z]{2})(?=\d)', ' ', text)
    return re.sub(r'\s+', ' ', text).strip()


def word_set(text):
    return {w for w in split_words(text).lower().split() if len(w) > 1 and not w.isdigit()}


# The same sound in another format

_FORMAT = re.compile(
    r'(?i)(?<![a-z0-9])(?:'
    r'(?:44[._ ]1|88[._ ]2|176[._ ]4|\d+(?:\.\d+)?)\s*-?k(?:hz|bps)|\d{4,6}\s*hz|44100|48000|96000|'
    r'(?:16|24|32)\s*[-_]?\s*bits?|wavs?|mp3s?|oggs?|hd|sd|hq|sq|mono|stereo'
    r')(?![a-z0-9])')
# 16-bit is a file format next to a sample rate or in a folder, and a style next to 8-bit ("Alert B 16-Bit.wav").
_STYLE = re.compile(r'(?i)(?<![a-z0-9])(?:8|16|32)\s*[-_]?\s*bit')


def _plain(text):
    return re.sub(r'[^\w()]+|_+', ' ', text.lower()).strip()


def format_free(text, style=False):
    """The name without its format words. style: the pack also has 8-bit sounds, so N-bit says how it sounds."""
    text = text.replace('_', ' ')
    if style:
        text = _STYLE.sub(lambda m: re.sub(r'\D', '', m.group()) + 'style', text)
    return _plain(_FORMAT.sub(' ', text))


def format_cut(stem, style=False):
    """The same for showing: capitals and punctuation kept."""
    return stem if style else re.sub(r'\s+', ' ', _FORMAT.sub(' ', stem.replace('_', ' '))).strip(' -.,') or stem


def has_8_bit(text):
    return re.search(r'(?i)(?<![a-z0-9])8\s*[-_]?\s*bit', text) is not None


# Variations

# Numbers that are part of what the sound is, not a take: '8 bit', '120 BPM', '9 mm'.
_COUNTED = r'(?![\s\-]*(?:bits?|k|khz|hz|bpm|mm|bars?|st|nd|rd|th)\b)'


def family_name(stem):
    """The name without its takes: 'Gunshot B 001' -> 'Gunshot B', 'Gate Groan 3_3' -> 'Gate Groan', 'tin cup 10 reverb' ->
    'tin cup reverb', 'Owl Sleepy C' -> 'Owl Sleepy'. Only numbers standing alone count ('Level2' stays, 'plop2' ends in a take)."""
    s = whole = re.sub(r'\s+', ' ', stem.replace('_', ' ')).strip()
    s = re.sub(r'[(\[]\s*(?:\d+|[A-Za-z])\s*[)\]]', ' ', s)                 # 'Beep (123), UI', 'Jar Drop 01 [001234]', 'Oh 1 (Q)'
    s = re.sub(r'(?i)(?<=\s)(?:lv?|v)\d{1,2}(?!\w)', ' ', s)                 # layers and versions: 'Big Bell L2'
    s = re.sub(r'(?i)(?<![\w.])\d+(?![\w.]*[a-z])' + _COUNTED + r'(?:[\-.]\d+)*(?!\w)\s*[.)]?', ' ', s)
    if not re.search(r'\d', whole) or re.search(r'\d', s):
        s = re.sub(r'(?<=[a-z])\d{1,3}\s*$', '', s)                        # 'plop2'
    s = re.sub(r'(?<=\w)\s+[A-Z](?=\s+\d+[\s\-]*[Bb]it\s*$)', '', s)           # 'Alert C 16-Bit'
    if not re.search(r'\d', whole):
        s = re.sub(r'(?<=\w)[\s\-]+[A-Z]\s*$', '', s)                      # '... C'
    s = re.sub(r'\s+(?=[,.])', '', re.sub(r'(?:\s*-\s*){2,}', ' - ', s))
    s = re.sub(r'\s+', ' ', s).strip(' -.,#')
    return s if re.search(r'[^\W\d]{2}', s) else whole


def natural(text):
    return [(0, int(p), '') if p.isdigit() else (1, 0, p) for p in re.findall(r'\d+|\D+', text.lower())]


# Kinds: sfx, speech (words), vocal (grunts, screams, creatures), music, ambience

KINDS = ('sfx', 'speech', 'vocal', 'music', 'ambience')
_KIND_WORDS = [   # asked in this order of the file's name, then of its folder, the folder above, up to the pack
    ('music', r'\d+ ?bpm|bpm|music(?! box)|songs?|soundtracks?|ost|melod(?:y|ies)|jingles?|stingers?|fanfares?|mx|musc'),
    ('ambience', r'ambien(?:ce|ces|t)|ambian(?:ce|ces)|amb|atmos|atmospheres?|room ?tones?|soundscapes?'),
    ('sfx', r'crowds?|applause|audience'),
    ('vocal', r'vocal sounds|vocali[sz]ations?|human vocals|voice (?:orc|goblin|zombie|pirate|cute|cartoon)|(?:creature|monster|animal|reptile|mollusk|life form|beast)s? voices?|'
              r'battle cr(?:y|ies)|interjections?|exclamations?|screams?|screaming|grunts?|grunting|groans?|moans?|laugh(?:s|ter|ing)?|cough(?:s|ing)?|growls?|growling|'
              r'roars?|roaring|snarls?|yelping|yelps?|shouts?|shouting|whimpers?|gasps?|gasping'),
    ('speech', r'voice ?overs?|vo|voices?|dialogues?|narrat(?:or|ion)|announcers?|callouts?|speech|spoken|phrases|single word'),
    ('sfx', r'sfx|sound ?fx|fx|sound effects?|foley|ui|user interface|footsteps?'),
]
_KIND_WORDS = [(k, re.compile(rf'(?<![a-z0-9])(?:{r})(?![a-z0-9])')) for k, r in _KIND_WORDS]


def kind_of(folders, stem, duration, genre='', rules=(), path=''):
    """(kind, why). folders: from the top folder down. rules: (pattern, least seconds, kind) of rules/kinds.txt, which win when in the path."""
    path = path.replace('\\', '/').lower()
    for pattern, longer, kind in rules:
        if pattern in path and (duration or 0) >= longer:
            return kind, f'rules/kinds.txt "{pattern}"'
    name = split_words(stem).lower()
    places = [('name', name)] + [(f'folder "{f}"', split_words(f).lower()) for f in reversed(folders)]
    for place, text in places:
        for kind, words in _KIND_WORDS:
            m = words.search(text)
            if m:
                return kind, f'"{m.group()}" in the {place}'
    if re.search(r'(?i)\b(music|soundtrack)\b', genre):
        return 'music', f'genre tag "{genre}"'
    if duration and duration >= 45:
        return 'ambience', 'a guess: long, and no word says what it is'
    return 'sfx', 'a guess: no word says otherwise'


# Embedded text

_JUNK = re.compile(r'(?i)copyright|©|ⓒ|www\.|https?:|\.com\b|all rights|royalty|produit par|modified by|tagged by|'
                   r'sound is from|sound effect from|^sounds? (by|from)\b')
_TECH = re.compile(r'(?i)\d+\s*-?bits?|\d+([.,]\d+)?\s*-?k?hz|\b(?:mono|stereo)\b')
_PRAISE = re.compile(r'(?i)[,.;]?\s*\b(?:(?:is|are|being)\s+)?(?:suitable|ideal|perfect|great|designed|excellent|useful|best)\s+(?:for|to)\b[^.;]*')


def clean_text(text):
    """(description, keywords) of one embedded text, '' for what says nothing about the sound."""
    if not re.search(r'[^\W\d]{2}', _TECH.sub(' ', text)):
        return '', ''
    if _JUNK.search(text):
        # Copyright lines say nothing, but a good description may end with a link.
        text = re.sub(r'\S*(?:https?:|www\.)\S*', ' ', text)
        if _JUNK.search(text):
            return '', ''
    m = re.match(r'(?is)\s*description\s*:\s*(.*?)[\s;]*(?:keywords\s*:\s*(.*))?$', text)
    if m:
        return _PRAISE.sub('', m.group(1)).strip(), (m.group(2) or '').strip()
    if text.count(',') >= 2 and max(len(p.split()) for p in text.split(',')) <= 4:
        return '', text
    return _PRAISE.sub('', text).strip(), ''


# Folder names written as one word

def segment(word, known):
    """'cupsandsaucers' -> 'cups and saucers', by the words the library itself uses; '' when that fails."""
    best = [(0, [])] + [None] * len(word)
    for end in range(1, len(word) + 1):
        for start in range(max(0, end - 16), end):
            part = word[start:end]
            if best[start] is not None and len(part) > 1 and part in known:
                cost = best[start][0] + 1 + (0.5 if part in ('and', 'of') else 3 / len(part))
                if best[end] is None or cost < best[end][0]:
                    best[end] = (cost, best[start][1] + [part])
    return ' '.join(best[-1][1]) if best[-1] and len(best[-1][1]) > 1 else ''
