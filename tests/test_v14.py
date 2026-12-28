# SPDX-License-Identifier: GPL-3.0-only
"""Offline checks for the 1.4 engine features. Run: python -m unittest discover -s tests"""
import base64, io, json, os, sys, tempfile, types, unittest, uuid
from pathlib import Path

SRC = Path(os.environ.get('STARCORE_SRC') or Path(__file__).parents[1] / 'src/StarCore')
_tmp = tempfile.TemporaryDirectory()
BASE = Path(_tmp.name).resolve()
# The game catalogues ship with the release only, so use small stand-ins.
GEAR = [['长名字的风衣', 'top', 'e0100', 1, 1, 10], ['风衣', 'top', 'e0100', 1, 1, 11], ['风衣改', 'top', 'e0100', 2, 2, 12],
        ['毛衣', 'top', 'e0200', 1, 3, 20], ['厚毛衣', 'top', 'e0200', 1, 3, 21], ['皇帝的新衣', 'top', 'e0300', 1, 1, 30]]
for name, value in [('catalog.json', [GEAR, []]), ('anim.json', {}), ('hair.json', {})]:
    (BASE / name).write_text(json.dumps(value), encoding='utf-8')
sys._MEIPASS = str(BASE)
os.environ.update(LOCALAPPDATA=str(BASE), APPDATA=str(BASE))
if os.name != 'nt':
    sys.modules['winreg'] = types.ModuleType('winreg')
sys.path.insert(0, str(SRC))
import coat14, core, hub, library, manage13, manager12, swap, wardrobe11
from PIL import Image

core.emit = lambda **k: None


def mdl(name):
    table = b'/mt_c0101' + name.encode() + b'_a.mtrl\0'
    return b'\6' + b'\0' * 3 + (0).to_bytes(4, 'little') + b'\0' * 60 + (1).to_bytes(4, 'little') + len(table).to_bytes(4, 'little') + table


class Case(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name).resolve() / 'mods'
        self.root.mkdir()
        core.init(Path(self.tmp.name).resolve() / 'data')

    def tearDown(self):
        self.tmp.cleanup()

    def mod(self, key, files=None, groups=(), **more):
        base = self.root / key
        base.mkdir()
        for _, rel in [*(files or {}).items(), *[x for g in groups for o in g.get('Options', []) + g.get('Containers', []) for x in o.get('Files', {}).items()]]:
            (base / rel).write_bytes(mdl(rel.split('.')[0]))
        meta = dict(FileVersion=4, Name=more.pop('Name', key), Author=more.pop('Author', ''), Identifier=str(uuid.uuid4()),
                    DefaultData=dict(Files=files or {}, FileSwaps={}, Manipulations=[]), Groups=list(groups), **more)
        (base / 'meta.json').write_bytes(hub.encode(meta))
        return base

    def meta(self, key):
        return json.loads((self.root / key / 'meta.json').read_bytes())

    def ask(self, op, **q):
        return core.dispatch(dict(op=op, path=str(self.root), **q))


WRIST = 'chara/accessory/a0007/model/c0101a0007_wrs.mdl'
KEEP = dict(Type='GlobalEqp', Manipulation=dict(Type='DoNotHideBracelets', Condition=7))


class Coat(Case):
    def test_add_then_remove(self):
        self.mod('A', {WRIST: 'a0007_wrs.mdl'})
        self.assertEqual(self.ask('detail', ids=['A'])['coat'], dict(parts=['手镯'], on=False, mine=False))
        self.assertEqual(self.ask('coat14', ids=['A'], on=True)['reload'], ['A'])
        self.assertEqual(self.meta('A')['DefaultData']['Manipulations'], [KEEP])
        self.assertEqual(self.ask('detail', ids=['A'])['coat'], dict(parts=['手镯'], on=True, mine=True))
        self.ask('coat14', ids=['A'], on=True)
        self.assertEqual(len(self.meta('A')['DefaultData']['Manipulations']), 1)
        self.ask('coat14', ids=['A'], on=False)
        self.assertEqual(self.meta('A')['DefaultData']['Manipulations'], [])

    def test_author_setting_is_never_removed(self):
        base = self.mod('A', {WRIST: 'a0007_wrs.mdl'})
        m = self.meta('A'); m['DefaultData']['Manipulations'] = [KEEP]
        (base / 'meta.json').write_bytes(hub.encode(m))
        self.assertEqual(self.ask('detail', ids=['A'])['coat'], dict(parts=['手镯'], on=True, mine=False))
        with self.assertRaises(ValueError):
            self.ask('coat14', ids=['A'], on=False)
        self.assertEqual(self.meta('A')['DefaultData']['Manipulations'], [KEEP])

    def test_plain_clothes_have_no_button(self):
        self.mod('A', {'chara/equipment/e0100/model/c0101e0100_top.mdl': 'e0100_top.mdl'})
        self.assertEqual(self.ask('detail', ids=['A'])['coat'], {})
        with self.assertRaises(ValueError):
            self.ask('coat14', ids=['A'], on=True)

    def test_translation_can_still_be_restored(self):
        base = self.mod('A', {WRIST: 'a0007_wrs.mdl'}, Name='Leather Coat')
        library.apply(library.load(base / 'meta.json'), {('Name',): '皮外套'})
        self.ask('coat14', ids=['A'], on=True)
        self.assertEqual(self.meta('A')['Name'], '皮外套')
        library.restore(library.load(base / 'meta.json'))
        self.assertEqual(self.meta('A')['Name'], 'Leather Coat')
        self.assertEqual(self.meta('A')['DefaultData']['Manipulations'], [KEEP])


class Conflict(Case):
    def scan(self, states, target=''):
        return self.ask('conflict12', target=target, states={k: dict(on=True, priority=p, options=o, temp=False) for k, (p, o) in states.items()})

    def test_kinds_are_separate_and_sorted(self):
        body, top = 'chara/human/c0201/obj/body/b0001/texture/x.tex', 'chara/equipment/e0100/model/c0101e0100_top.mdl'
        self.mod('A', {body: 'a1.tex', top: 'a2.mdl'})
        self.mod('B', {body: 'b1.tex', top: 'b2.mdl'})
        groups = {g['kind']: g for g in self.scan(dict(A=(0, {}), B=(3, {})))['groups']}
        self.assertEqual(set(groups), {'body', 'gear'})
        self.assertEqual([x['key'] for x in groups['gear']['items']], ['B', 'A'])
        self.assertEqual(groups['gear']['parts'], [dict(key='top:e0100', name='身体  风衣')])

    def test_only_enabled_choices_count(self):
        path = 'chara/equipment/e0100/material/v0001/t_top.mtrl'
        group = dict(Name='颜色', Type='Multi', Options=[dict(Name='红', Files={path: 'r.mtrl'}), dict(Name='蓝')])
        self.mod('A', groups=[group]); self.mod('B', {path: 'b.mtrl'})
        self.assertEqual(self.scan(dict(A=(0, {'颜色': ['蓝']}), B=(0, {})))['groups'], [])
        rows = {x['key']: x['options'] for x in self.scan(dict(A=(0, {'颜色': ['红']}), B=(0, {})))['groups'][0]['items']}
        self.assertEqual(rows, dict(A=[dict(group='颜色', option='红', multi=True)], B=[]))

    def test_combining_group_uses_one_container(self):
        path = 'chara/equipment/e0100/material/v0001/t_top.mtrl'
        group = dict(Name='组合', Type='Combining', Options=[dict(Name='甲'), dict(Name='乙')],
                     Containers=[{}, {}, {}, dict(Files={path: 'x.mtrl'})])
        self.mod('A', groups=[group]); self.mod('B', {path: 'b.mtrl'})
        self.assertEqual(self.scan(dict(A=(0, {'组合': ['乙']}), B=(0, {})))['groups'], [])
        self.assertEqual(len(self.scan(dict(A=(0, {'组合': ['甲', '乙']}), B=(0, {})))['groups']), 1)

    def test_recommendation_is_free_and_easy_to_search(self):
        opts = swap.targets('top:e0999')
        free = manage13.recommendations('top:e0999', opts, {})['free']
        self.assertEqual([x['name'].split()[0] for x in free], ['风衣改', '厚毛衣', '皇帝的新衣'])
        self.assertEqual(len(manage13.recommendations('top:e0999', opts, {'top:e0100': {'A'}})['free']), 2)


class Jewels(Case):
    def test_moving_a_bracelet_keeps_it_visible(self):
        rows = [['旧手镯', 'wrs', 'a0007', 1, 1, 70], ['新手镯', 'wrs', 'a0008', 2, 5, 80], ['坏', 'wrs', 'x', 1, 1, 1]]
        (core.DATA / '首饰目录.json').write_bytes(hub.encode(rows))
        core.init(core.DATA)
        self.mod('A', {WRIST: 'a0007_wrs.mdl', 'chara/accessory/a0007/material/v0001/mt_c0101a0007_wrs_a.mtrl': 'a0007_wrs.mtrl'})
        self.ask('coat14', ids=['A'], on=True)
        d = self.ask('detail', ids=['A'])
        self.assertEqual(d['sources'], {'wrs:a0007': '手镯  a0007  旧手镯'})
        t = self.ask('targets', ids=['A'], src='wrs:a0007')
        self.assertEqual((len(t['targets']), t['looks']), (1, ['a0008/2']))
        key = self.ask('move', ids=['A'], src='wrs:a0007', target=t['targets'][0], freeOnly=True)['added'][0]
        data = self.meta(key)['DefaultData']
        self.assertEqual(set(data['Files']), {WRIST.replace('0007', '0008'), 'chara/accessory/a0008/material/v0005/mt_c0101a0008_wrs_a.mtrl'})
        self.assertEqual(data['Manipulations'][0]['Manipulation']['Condition'], 8)
        self.assertEqual(self.meta('A')['DefaultData']['Manipulations'], [KEEP])


class Folding(Case):
    def test_same_model_and_variant_share_a_look(self):
        self.mod('A', {'chara/equipment/e0100/model/c0101e0100_top.mdl': 'e0100_top.mdl'})
        looks = [x['look'] for x in self.ask('detail', ids=['A'])['wear']]
        self.assertEqual(sorted(looks), ['100/1', '100/1', '100/2'])


class Cover(Case):
    def picture(self):
        area = core.DATA / '临时封面'; area.mkdir(exist_ok=True)
        f = area / 'x.png'; Image.new('RGB', (40, 30), 'red').save(f)
        return f

    def test_paste_sets_cover_and_cleans_up(self):
        self.mod('A', {WRIST: 'a0007_wrs.mdl'})
        f = self.picture()
        self.assertTrue(Path(self.ask('cover', ids=['A'], file=str(f), discard=True)['pic']).is_file())
        self.assertFalse(f.exists())

    def test_website_cover_never_replaces_an_existing_one(self):
        base = self.mod('A', {WRIST: 'a0007_wrs.mdl'})
        Image.new('RGB', (40, 30), 'blue').save(base / 'preview.png')
        self.assertEqual(self.ask('cover', ids=['A'], file=str(self.picture()), onlyEmpty=True), dict(ignored=True))

    def test_single_item_photo_is_kept_apart(self):
        raw = io.BytesIO(); Image.new('RGB', (30, 60), 'red').save(raw, 'PNG')
        shot = base64.b64encode(raw.getvalue()).decode()
        one, whole = self.ask('lookpic', capture=shot, look='x1', pick=True), self.ask('lookpic', capture=shot, look='x1')
        self.assertTrue(one['pick'] and not whole['pick'])
        self.assertNotEqual(one['pic'], whole['pic'])
        self.assertTrue(Path(one['pic']).is_file() and Path(whole['pic']).is_file())

    def test_discard_leaves_the_users_own_picture(self):
        self.mod('A', {WRIST: 'a0007_wrs.mdl'})
        own = Path(self.tmp.name) / 'mine.png'; Image.new('RGB', (9, 9)).save(own)
        self.ask('cover', ids=['A'], file=str(own), discard=True)
        self.assertTrue(own.is_file())

    def test_website_address(self):
        self.mod('A', {WRIST: 'a0007_wrs.mdl'}, Website='https://www.xivmodarchive.com/modid/1')
        self.mod('B', {WRIST: 'a0007_wrs.mdl'}, Website='file:///c:/x.exe')
        self.assertEqual([self.ask('detail', ids=[k])['site'] for k in 'AB'], ['https://www.xivmodarchive.com/modid/1', ''])


if __name__ == '__main__':
    unittest.main()
