"""Facts and text read from a sound file's own bytes, without decoding any audio. Files are only ever opened 'rb'."""
import hashlib
import html
import os
import re
import struct

EXTENSIONS = ('.wav', '.mp3', '.ogg', '.flac')
TEXT_LIMIT = 4000          # characters kept of one field
CHUNK_LIMIT = 4 << 20      # bytes read of one metadata chunk

INFO_FIELDS = {'INAM': 'title', 'ICMT': 'comment', 'IKEY': 'keywords', 'ISBJ': 'subject', 'IGNR': 'genre',
               'IART': 'artist', 'ICOP': 'copyright', 'IPRD': 'album'}
ID3_FIELDS = {'TIT1': 'subject', 'TIT2': 'title', 'TIT3': 'subtitle', 'TCON': 'genre', 'COMM': 'comment',
              'TPE1': 'artist', 'TCOP': 'copyright', 'TALB': 'album',
              'TT1': 'subject', 'TT2': 'title', 'TT3': 'subtitle', 'TCO': 'genre', 'COM': 'comment',
              'TP1': 'artist', 'TCR': 'copyright', 'TAL': 'album'}
IXML_FIELDS = {'FXNAME': 'title', 'DESCRIPTION': 'description', 'BWF_DESCRIPTION': 'description', 'KEYWORDS': 'keywords',
               'CATEGORY': 'category', 'SUBCATEGORY': 'category', 'NOTE': 'comment', 'LIBRARY': 'album',
               'MANUFACTURER': 'artist'}
XMP_FIELDS = {'dc:description': 'description', 'dc:title': 'title', 'dc:subject': 'keywords', 'xmpDM:genre': 'genre'}
VORBIS_FIELDS = {'title': 'title', 'description': 'description', 'comment': 'comment', 'genre': 'genre',
                 'artist': 'artist', 'copyright': 'copyright', 'album': 'album', 'keywords': 'keywords',
                 'subject': 'subject', 'subtitle': 'subtitle', 'category': 'category'}


def read(path):
    """{'duration', 'rate', 'channels', 'bits', 'codec', 'data_at', 'data_size', 'tags': {field: [texts]}}; raises on a broken file.
    A FLAC made from an mp3 or ogg (flac.py) also has 'lossy_source': that codec."""
    out = {'duration': None, 'rate': None, 'channels': None, 'bits': None, 'codec': None, 'data_at': None, 'data_size': None, 'tags': {}}
    with open(path, 'rb') as f:
        size = os.fstat(f.fileno()).st_size
        if size == 0:
            raise ValueError('empty file')
        head = f.read(12)
        f.seek(0)
        # The bytes decide, not the extension: some .wav files are mp3 inside.
        if head[:4] in (b'RIFF', b'RF64') and head[8:12] == b'WAVE':
            _wav(f, size, out)
        elif head[:4] == b'OggS':
            _ogg(f, size, out)
        elif head[:4] == b'fLaC':
            _flac(f, size, out)
        else:
            _mp3(f, size, out)
    return out


def _add(tags, field, text):
    text = re.sub(r'\s+', ' ', html.unescape(text).replace('\0', ' ')).strip()[:TEXT_LIMIT]
    if len(text) > 1 and text not in tags.setdefault(field, []):
        tags[field].append(text)
    if not tags[field]:
        del tags[field]


def _decode(raw):
    raw = raw.split(b'\0')[0]
    try:
        return raw.decode('utf-8')
    except UnicodeDecodeError:
        return raw.decode('cp1252', 'replace')


# WAV

def _wav(f, size, out):
    f.seek(12)
    big = None
    byte_rate = block = 0
    while f.tell() + 8 <= size:
        name, n = struct.unpack('<4sI', f.read(8))
        at = f.tell()
        if name == b'ds64':
            big = struct.unpack('<QQ', f.read(16))[1]
        elif name == b'fmt ' and n >= 16:
            raw = f.read(min(n, 40))
            tag, out['channels'], out['rate'], byte_rate, block, out['bits'] = struct.unpack('<HHIIHH', raw[:16])
            if tag == 0xFFFE and len(raw) >= 26:
                tag = struct.unpack('<H', raw[24:26])[0]
            out['codec'] = {1: 'pcm', 3: 'float', 2: 'adpcm', 17: 'adpcm', 85: 'mp3'}.get(tag, f'wav-{tag}')
        elif name == b'data':
            if n == 0xFFFFFFFF and big is not None:
                n = big
            n = min(n, size - at)      # a header written before the sound was finished, or a cut file
            out['data_at'], out['data_size'] = at, n
        elif name in (b'bext', b'LIST', b'iXML', b'id3 ', b'ID3 ', b'_PMX'):
            try:
                _wav_text(name, f.read(min(n, CHUNK_LIMIT, size - at)), out['tags'])
            except Exception:
                pass                   # a broken text chunk must not lose the sound
        f.seek(at + n + (n & 1))
    if out['data_size'] is None or not out['rate']:
        raise ValueError('no sound data')
    if out['codec'] in ('pcm', 'float') and block:
        out['duration'] = out['data_size'] / block / out['rate']
    elif byte_rate:
        out['duration'] = out['data_size'] / byte_rate


def _wav_text(name, raw, tags):
    if name == b'bext':
        _add(tags, 'description', _decode(raw[:256]))
        _add(tags, 'artist', _decode(raw[256:288]))
    elif name == b'LIST' and raw[:4] == b'INFO':
        at = 4
        while at + 8 <= len(raw):
            key, n = struct.unpack('<4sI', raw[at:at + 8])
            field = INFO_FIELDS.get(key.decode('latin1'))
            if field:
                _add(tags, field, _decode(raw[at + 8:at + 8 + n]))
            at += 8 + n + (n & 1)
    elif name == b'iXML':
        text = raw.decode('utf-8', 'replace')
        for key, value in re.findall(r'<([A-Z_]+)>([^<]+)</', text):
            if key in IXML_FIELDS:
                _add(tags, IXML_FIELDS[key], value)
    elif name == b'_PMX':
        text = raw.decode('utf-8', 'replace')
        for key, field in XMP_FIELDS.items():
            for body in re.findall(rf'<{key}\b[^>]*>(.*?)</{key}>', text, re.S):
                items = re.findall(r'<rdf:li[^>]*>([^<]+)<', body) or [re.sub(r'<[^>]*>', ' ', body)]
                _add(tags, field, ', '.join(items))
    elif name in (b'id3 ', b'ID3 '):
        _id3(raw, tags)


# ID3v2, at the head of an mp3 or in a WAV chunk

def _synchsafe(b):
    return (b[0] & 127) << 21 | (b[1] & 127) << 14 | (b[2] & 127) << 7 | b[3] & 127


def _id3_text(raw):
    if not raw:
        return ''
    body = raw[1:]
    if raw[0] in (1, 2):
        if raw[0] == 2:
            return body.decode('utf-16-be', 'replace')
        # Each string has its own byte order mark.
        order = 'utf-16-be' if body[:2] == b'\xfe\xff' else 'utf-16-le'
        return body.decode(order, 'replace').replace('\ufeff', '').replace('\ufffe', '')
    if raw[0] == 3:
        return body.decode('utf-8', 'replace')
    return body.decode('cp1252', 'replace')


def _id3(raw, tags):
    if raw[:3] != b'ID3':
        return
    version, flags, end = raw[3], raw[5], min(len(raw), 10 + _synchsafe(raw[6:10]))
    at = 10
    if flags & 0x40 and version > 2:
        n = _synchsafe(raw[10:14]) if version == 4 else struct.unpack('>I', raw[10:14])[0] + 4
        at += n
    key_size, head = (3, 6) if version == 2 else (4, 10)
    while at + head <= end and raw[at]:
        key = raw[at:at + key_size].decode('latin1')
        if version == 2:
            n = int.from_bytes(raw[at + 3:at + 6], 'big')
        else:
            n = _synchsafe(raw[at + 4:at + 8]) if version == 4 else struct.unpack('>I', raw[at + 4:at + 8])[0]
        body = raw[at + head:at + head + n]
        at += head + n
        field = ID3_FIELDS.get(key)
        if not field or not body:
            continue
        if key in ('COMM', 'COM'):
            text = _id3_text(body[:1] + body[4:])
            label, _, text = text.partition('\0')
            if label.startswith('iTun'):
                continue
            _add(tags, field, text or label)
        else:
            _add(tags, field, _id3_text(body).replace('\0', ' '))


# MP3

_BITRATES = {1: (0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320),
             2: (0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160)}
_RATES = {3: (44100, 48000, 32000), 2: (22050, 24000, 16000), 0: (11025, 12000, 8000)}


def _mp3_frame(b):
    """(samples a frame, kbit/s, rate, channels, frame bytes) of a layer 3 frame header, or None."""
    if len(b) < 4 or b[0] != 0xFF or b[1] & 0xE0 != 0xE0 or (b[1] >> 1) & 3 != 1:
        return None
    version, bitrate, rate = (b[1] >> 3) & 3, b[2] >> 4, (b[2] >> 2) & 3
    if version == 1 or bitrate in (0, 15) or rate == 3:
        return None
    one = version == 3
    kbps, hz, samples = _BITRATES[1 if one else 2][bitrate], _RATES[version][rate], 1152 if one else 576
    return samples, kbps, hz, 1 if b[3] >> 6 == 3 else 2, samples // 8 * kbps * 1000 // hz + ((b[2] >> 1) & 1)


def _mp3(f, size, out):
    head = f.read(10)
    start = 0
    if head[:3] == b'ID3' and len(head) == 10:
        start = 10 + _synchsafe(head[6:10])
        f.seek(0)
        try:
            _id3(f.read(min(start, CHUNK_LIMIT)), out['tags'])
        except Exception:
            pass
    f.seek(start)
    raw = f.read(1 << 16)
    at = frame = None
    for at in range(len(raw) - 4):
        frame = _mp3_frame(raw[at:at + 4]) if raw[at] == 0xFF else None
        # Two frames in a row: one match alone is often chance.
        if frame and (at + frame[4] + 4 > len(raw) or _mp3_frame(raw[at + frame[4]:at + frame[4] + 4])):
            break
        frame = None
    if not frame:
        raise ValueError('not a wav, ogg or mp3 file')
    samples, kbps, out['rate'], out['channels'], _ = frame
    out['codec'] = 'mp3'
    first = raw[at:at + 200]
    frames = None
    for mark in (b'Xing', b'Info'):
        i = first.find(mark)
        if i > 0 and first[i + 7] & 1:
            frames = struct.unpack('>I', first[i + 8:i + 12])[0]
    i = first.find(b'VBRI')
    if i > 0:
        frames = struct.unpack('>I', first[i + 14:i + 18])[0]
    if frames:
        out['duration'] = frames * samples / out['rate']
    else:
        f.seek(max(0, size - 128))
        tail = 128 if f.read(3) == b'TAG' else 0
        out['duration'] = (size - start - at - tail) * 8 / (kbps * 1000)


# Ogg (Vorbis and Opus)

def _ogg(f, size, out):
    raw = f.read(1 << 16)
    i, opus = raw.find(b'\x01vorbis'), raw.find(b'OpusHead')
    if i >= 0:
        out['codec'] = 'vorbis'
        out['channels'], out['rate'] = struct.unpack('<BI', raw[i + 11:i + 16])
        comments = raw.find(b'\x03vorbis') + 7
    elif opus >= 0:
        out['codec'], out['rate'], out['channels'] = 'opus', 48000, raw[opus + 9]
        comments = raw.find(b'OpusTags') + 8
    else:
        raise ValueError('an ogg file without vorbis or opus')
    try:
        _vorbis_comments(raw, comments, out['tags'])
    except Exception:
        pass
    f.seek(max(0, size - (1 << 17)))
    tail = f.read()
    i = tail.rfind(b'OggS')
    if i >= 0 and out['rate']:
        out['duration'] = max(0, struct.unpack('<q', tail[i + 6:i + 14])[0]) / out['rate']


def _vorbis_comments(raw, at, tags):
    if at < 10:
        return
    for key, value in comment_list(raw, at):
        if key.lower() in VORBIS_FIELDS:
            _add(tags, VORBIS_FIELDS[key.lower()], value)


def comment_list(raw, at=0, most=100):
    """[(key, value)] of a Vorbis comment list (vendor, count, entries) starting at `at`."""
    out = []
    at += 4 + struct.unpack('<I', raw[at:at + 4])[0]
    count = struct.unpack('<I', raw[at:at + 4])[0]
    at += 4
    for _ in range(min(count, most)):
        n = struct.unpack('<I', raw[at:at + 4])[0]
        key, _, value = raw[at + 4:at + 4 + n].decode('utf-8', 'replace').partition('=')
        out.append((key, value))
        at += 4 + n
    return out


# FLAC: STREAMINFO, Vorbis comments, and the WAV chunks a FLAC made from a WAV carries (APPLICATION 'riff', as flac --keep-foreign-metadata)

def _flac(f, size, out):
    f.seek(4)
    last = False
    while not last and f.tell() + 4 <= size:
        head = f.read(4)
        last, kind, n = head[0] & 0x80, head[0] & 0x7F, int.from_bytes(head[1:4], 'big')
        at = f.tell()
        if kind == 0:
            raw = f.read(34)
            bits = int.from_bytes(raw[10:18], 'big')
            out['rate'] = bits >> 44
            out['channels'] = (bits >> 41 & 7) + 1
            out['bits'] = (bits >> 36 & 31) + 1
            frames = bits & 0xFFFFFFFFF
            if out['rate'] and frames:
                out['duration'] = frames / out['rate']
        elif kind == 4:
            try:
                raw = f.read(min(n, CHUNK_LIMIT))
                for key, value in comment_list(raw, 0, 1000):
                    if key.lower() in VORBIS_FIELDS:
                        _add(out['tags'], VORBIS_FIELDS[key.lower()], value)
                    elif key.lower() == 'lossy_source':
                        out['lossy_source'] = value.strip().lower()
            except Exception:
                pass
        elif kind == 2 and n <= CHUNK_LIMIT:
            raw = f.read(n)
            if raw[:4] == b'riff' and raw[4:8] in (b'bext', b'LIST', b'iXML', b'id3 ', b'ID3 ', b'_PMX'):
                try:
                    _wav_text(raw[4:8], raw[12:12 + int.from_bytes(raw[8:12], 'little')], out['tags'])
                except Exception:
                    pass
        f.seek(at + n)
    out['codec'] = 'flac'
    out['data_at'] = f.tell()
    out['data_size'] = size - out['data_at']
    if not out['rate'] or out['data_size'] <= 0:
        raise ValueError('a FLAC file without sound')


def audio_hash(path, at, size):
    """A hash of the sound data alone, so the same take under other tags matches. Over 8 MB, sixteen pieces spread over it."""
    h = hashlib.blake2b(str(size).encode(), digest_size=16)
    with open(path, 'rb') as f:
        if size <= 8 << 20:
            f.seek(at)
            h.update(f.read(size))
        else:
            piece = 256 << 10
            for i in range(16):
                f.seek(at + (size - piece) * i // 15)
                h.update(f.read(piece))
    return h.hexdigest()
