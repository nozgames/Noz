"""Query words to vectors, without loading the model at every search.

The model's text half takes about five seconds to load, so the first search starts a helper that keeps it (CPU only, about 1.5 GB of
memory) and goes away after ten idle minutes. It listens on 127.0.0.1 only, on a free port, and answers only who knows the key in
the data folder's data/ear.json, which it writes when ready. It gets words and gives vectors; it reads no files for anyone.

ask() gives None when there is no environment or no helper comes up: the search then goes by names alone."""
import hmac
import importlib.util
import json
import os
import secrets
import socket
import subprocess
import sys
import time

from . import config, models

IDLE = 600
MOST = 65536             # bytes of a question


def _address():
    return config.home() / 'data' / 'ear.json'


def _python():
    """The interpreter to start the helper with: this one, or None where it lacks the environment or this is no Windows."""
    return sys.executable if os.name == 'nt' and all(importlib.util.find_spec(m) for m in ('torch', 'transformers')) else None


def _line(connection):
    data = b''
    while not data.endswith(b'\n'):
        part = connection.recv(65536)
        if not part or len(data) > 10_000_000:
            raise OSError('cut off')
        data += part
    return json.loads(data)


def _try(text, model):
    try:
        at = json.loads(_address().read_text('utf-8'))
        if at['model'] != model:
            return None
        with socket.create_connection(('127.0.0.1', at['port']), timeout=1) as c:
            c.settimeout(20)
            c.sendall(json.dumps({'key': at['key'], 'text': text}).encode() + b'\n')
            return _line(c)['vector']
    except (OSError, ValueError, KeyError):
        return None


def ask(text, model=models.PeAv.name, patience=40):
    """The vector of a text, or None. Starts the helper when there is none."""
    if config.home(needed=False) is None:
        return None
    found = _try(text, model)
    python = None if found else _python()
    if python is None:
        return found
    flags = subprocess.CREATE_NO_WINDOW | subprocess.CREATE_NEW_PROCESS_GROUP
    _address().parent.mkdir(parents=True, exist_ok=True)
    with open(_address().with_name('ear.log'), 'ab') as log:
        helper = subprocess.Popen([python, '-P', '-m', 'soundsearch.ear'], cwd=config.home(), env={**os.environ, 'PYTHONPATH': str(config.TOOL)},
                                  stdin=subprocess.DEVNULL, stdout=log, stderr=log, creationflags=flags, close_fds=True)
    print('starting the audio model: some seconds, then it stays ready for ten minutes', file=sys.stderr)
    until = time.time() + patience
    while time.time() < until:
        time.sleep(0.1)
        found = _try(text, model)
        if found:
            return found
        if helper.poll() not in (None, 0):       # 0: another helper is already starting
            return None
    return None


def serve(model, idle=IDLE):
    """Answers until nobody has asked for `idle` seconds."""
    address = _address()
    key = secrets.token_hex(16)
    with socket.socket() as s:
        s.bind(('127.0.0.1', 0))
        s.listen(16)
        s.settimeout(idle)
        fresh = address.with_suffix('.new')
        fresh.write_text(json.dumps({'port': s.getsockname()[1], 'key': key, 'model': model.name, 'pid': os.getpid()}), 'utf-8')
        os.replace(fresh, address)
        try:
            while True:
                try:
                    c, _ = s.accept()
                except TimeoutError:
                    return
                with c:
                    try:
                        c.settimeout(2)
                        data = b''
                        while not data.endswith(b'\n') and len(data) < MOST:
                            part = c.recv(MOST)
                            if not part:
                                break
                            data += part
                        asked = json.loads(data)
                        if hmac.compare_digest(str(asked['key']), key):
                            vector = model.text([str(asked['text'])[:2000]])[0]
                            c.sendall(json.dumps({'vector': [round(float(x), 6) for x in vector]}).encode() + b'\n')
                    except (OSError, ValueError, KeyError, TypeError):
                        pass                       # a bad question ends its own connection only
        finally:
            address.unlink(missing_ok=True)


def main():
    import msvcrt
    lock = open(_address().with_name('ear.lock'), 'a+')
    try:
        msvcrt.locking(lock.fileno(), msvcrt.LK_NBLCK, 1)      # one helper at a time, however many searches start at once
    except OSError:
        return 0
    import torch
    torch.set_num_threads(4)                                   # a query is a tenth of a second of work: more threads only wait for each other
    serve(models.PeAvWords())
    return 0


if __name__ == '__main__':
    sys.exit(main())
