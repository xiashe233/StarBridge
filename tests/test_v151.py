# SPDX-License-Identifier: GPL-3.0-only
"""Small copies of cover pictures."""
import tempfile, unittest, uuid
from pathlib import Path
from PIL import Image
from test_v14 import core, hub


class Small(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name).resolve() / 'mods'; self.root.mkdir()
        core.init(Path(self.tmp.name).resolve() / 'data')

    def mod(self, key, **more):
        base = self.root / key; base.mkdir(exist_ok=True)
        (base / 'meta.json').write_bytes(hub.encode(dict(FileVersion=4, Name=key, Author='', Identifier=str(uuid.uuid4()),
            DefaultData=dict(Files={}, FileSwaps={}, Manipulations=[]), Groups=[], **more)))

    def ask(self, op, **q): return core.dispatch(dict(op=op, path=str(self.root), **q))

    def pic(self, key, size, mode='RGB', name='cover.png'):
        self.mod(key, Image=name)
        im = Image.effect_noise(size, 90).convert(mode)
        if mode == 'RGBA': im.putpixel((0, 0), (0, 0, 0, 0))
        p = self.root / key / name; im.save(p); return p

    def card(self, r, k): return next(c for c in r['cards'] if c['k'] == k)

    def test_big_picture_gets_a_small_copy_once(self):
        big = self.pic('Big', (1920, 1080)); self.pic('Tiny', (120, 80)); self.pic('Clear', (900, 900), 'RGBA')
        raw = big.read_bytes()
        r = self.ask('library')
        self.assertEqual(set(r['slow']), {'Big', 'Clear'})
        self.assertEqual(Path(self.card(r, 'Big')['pic']), big)
        made = self.ask('thumbs', ids=r['slow'])['pics']
        with Image.open(made['Big']) as im: self.assertEqual(im.size, (720, 405))
        with Image.open(made['Clear']) as im: self.assertEqual(im.mode, 'RGBA')
        r = self.ask('library')
        self.assertEqual(r['slow'], []); self.assertEqual(self.card(r, 'Big')['pic'], made['Big'])
        self.assertEqual(big.read_bytes(), raw)
        self.pic('Big', (1600, 900))
        self.assertEqual(self.ask('library')['slow'], ['Big'])

    def test_broken_picture_is_skipped(self):
        p = self.pic('Bad', (900, 900)); p.write_bytes(b'x' * 200000)
        self.assertEqual(self.ask('thumbs', ids=['Bad', 'Nothing'])['pics'], {})


if __name__ == '__main__': unittest.main()
