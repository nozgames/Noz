"""Where things are. The tool holds no data: the index, the audio model, your own rules and the verdicts are in a data folder of
yours, named by SOUNDS_HOME (README, "The data folder"). Options beat environment variables."""
import os
from pathlib import Path

TOOL = Path(__file__).resolve().parent.parent


def home(needed=True):
    """The data folder; without one an error that says what to do, or None when it is not needed."""
    folder = os.environ.get('SOUNDS_HOME')
    if folder:
        return Path(os.path.abspath(folder))
    if needed:
        raise SystemExit('no data folder: set SOUNDS_HOME to the folder for your index, model and verdicts, anywhere outside this '
                         f'repository ({TOOL / "README.md"}, "The data folder")')
    return None


def db_path(option=None, needed=True):
    given = option or os.environ.get('SOUNDS_DB')
    if given:
        return Path(given)
    folder = home(needed)
    return folder / 'data' / 'sounds.db' if folder else None


def root_option(option=None):
    return option or os.environ.get('SOUNDS_ROOT')


def rules(name):
    """The rule files of this name that are there: the data folder's own first, then the tool's."""
    folder = home(needed=False)
    return tuple(p for p in ([folder / 'rules' / name] if folder else []) + [TOOL / 'rules' / name] if p.exists())


def long_path(path):
    """Windows needs this prefix for paths over 260 characters and names ending in a space or dot."""
    path = os.path.abspath(path)
    if os.name != 'nt' or path.startswith('\\\\?\\'):
        return path
    return '\\\\?\\UNC\\' + path[2:] if path.startswith('\\\\') else '\\\\?\\' + path
