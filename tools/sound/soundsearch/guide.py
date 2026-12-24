"""`sounds guide`: prints GUIDE.md, how an agent in any project finds a sound and puts it into its game, then the data folder's own
guide-local.md, what only holds on this PC (its command, its library)."""
from . import config


def add_parser(sub, common, as_json):
    c = sub.add_parser('guide', help='how an agent finds a sound and puts it into a game (prints GUIDE.md)')
    c.set_defaults(run=_run)


def _run(args):
    print((config.TOOL / 'GUIDE.md').read_text('utf-8'), end='')
    folder = config.home(needed=False)
    if folder and (folder / 'guide-local.md').exists():
        print('\n' + (folder / 'guide-local.md').read_text('utf-8'), end='')
