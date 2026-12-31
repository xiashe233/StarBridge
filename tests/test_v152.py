# SPDX-License-Identifier: GPL-3.0-only
"""Moving several slots and several mods to free gear at once."""
import json, tempfile, unittest, uuid
from pathlib import Path
from unittest import mock
from test_v14 import core, hub, mdl, swap

GEAR = [['旧上衣', 'top', 'e0100', 1, 1, 1], ['旧裤子', 'dwn', 'e0100', 1, 1, 2], ['旧鞋', 'sho', 'e0100', 1, 1, 3],
        ['成套上衣', 'top', 'e0200', 1, 2, 11], ['成套裤子', 'dwn', 'e0200', 1, 2, 12], ['成套鞋', 'sho', 'e0200', 1, 2, 13],
        ['单件上衣', 'top', 'e0300', 1, 3, 21], ['连体袍', 'top', 'e0050', 1, 1, 31], ['皇帝的新袍', 'top', 'e0279', 1, 1, 41],
        ['别的裤子', 'dwn', 'e0400', 2, 4, 51], ['别的鞋', 'sho', 'e0500', 1, 5, 61]]


class Batch(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name).resolve() / 'mods'; self.root.mkdir()
        core.init(Path(self.tmp.name).resolve() / 'data')
        p = mock.patch.object(swap, 'GEAR', [list(x) for x in GEAR]); p.start(); self.addCleanup(p.stop)

    def mod(self, key, *slots, code='e0100', groups=(), mats=True):
        base = self.root / key; base.mkdir(); files = {}
        for s in slots:
            name = f'{code}_{s}'
            files[f'chara/equipment/{code}/model/c0101{name}.mdl'] = name + '.mdl'; (base / (name + '.mdl')).write_bytes(mdl(name))
            if mats is True or s in mats:
                files[f'chara/equipment/{code}/material/v0001/mt_c0101{name}_a.mtrl'] = name + '.mtrl'; (base / (name + '.mtrl')).write_bytes(b'x')
        (base / 'meta.json').write_bytes(hub.encode(dict(FileVersion=4, Name=key, Author='', Identifier=str(uuid.uuid4()),
            DefaultData=dict(Files=files, FileSwaps={}, Manipulations=[]), Groups=list(groups))))

    def ask(self, op, **q): return core.dispatch(dict(op=op, path=str(self.root), **q))
    def plan(self, *ids, **q): return self.ask('plan15', ids=list(ids), **q)
    def names(self, row): return [p['to'] and p['to']['name'] for p in row['parts']]
    def files(self, key): return json.loads((self.root / key / 'meta.json').read_bytes())['DefaultData']['Files']

    def move(self, plan):
        items = [dict(mod=r['mod'], parts=[dict(src=p['src'], to=p['to']) for p in r['parts'] if p['to']]) for r in plan['rows']]
        return self.ask('moves15', ids=[r['mod'] for r in plan['rows']], items=items)

    def test_a_set_goes_to_one_set_in_one_copy(self):
        self.mod('A', 'top', 'dwn', 'sho')
        plan = self.plan('A', avoid=[31]); row = plan['rows'][0]
        self.assertEqual(self.names(row), ['成套上衣', '成套裤子', '成套鞋'])
        self.assertEqual(row['parts'][0]['old'], '旧上衣'); self.assertGreater(row['size'], 0)
        r = self.move(plan)
        self.assertEqual((len(r['added']), r['failed'], r['made'][0]['parts'], r['made'][0]['skipped']), (1, [], 3, []))
        want = {f'chara/equipment/e0200/{p}' for s in ('top', 'dwn', 'sho') for p in (f'model/c0101e0200_{s}.mdl', f'material/v0002/mt_c0101e0200_{s}_a.mtrl')}
        self.assertEqual(set(self.files(r['added'][0])), want)
        self.assertIn('e0100', next(iter(self.files('A'))))
        self.assertEqual(len(list(self.root.iterdir())), 2)

    def test_mods_never_share_and_running_out_is_said(self):
        for k in 'ABC': self.mod(k, 'top')
        rows = self.plan('A', 'B', 'C', avoid=[31])['rows']
        self.assertEqual({self.names(r)[0] for r in rows}, {'成套上衣', '单件上衣', None})
        self.assertIn('没有空着的身体', rows[2]['parts'][0]['why'])

    def test_gear_in_use_is_left_alone(self):
        self.mod('A', 'top', 'dwn'); self.mod('B', 'top', code='e0200')
        plan = self.plan('A', avoid=[31])
        self.assertNotIn('成套上衣', self.names(plan['rows'][0])); self.assertIn('top:e0200', plan['used'])
        plan['rows'][0]['parts'][0]['to'] = dict(name='x', model=200, variant=1, mat=0, id=11)
        r = self.move(plan)
        self.assertEqual(r['added'], []); self.assertIn('在用', r['failed'][0]['why'])

    def test_what_the_player_has_comes_first(self):
        self.mod('A', 'top', 'dwn')
        # The robe would hide the trousers, and an unknown model cannot be used.
        own = [[21, 'top', 300, 1, 0, '我的单件'], [31, 'top', 50, 1, 0, '连体袍'], [999, 'dwn', 777, 1, 0, '新裤子'], [77, 'dwn', 400, 2, 0, '同模裤子'], 'bad']
        parts = self.plan('A', own=own, avoid=[31])['rows'][0]['parts']
        self.assertEqual([(p['to']['name'], p['to']['own'], p['to']['id']) for p in parts], [('我的单件', True, 21), ('同模裤子', True, 77)])

    def test_one_bad_slot_does_not_spoil_the_rest(self):
        self.mod('A', 'top', 'dwn', mats=('top',))
        r = self.move(self.plan('A', avoid=[31]))
        self.assertEqual(r['made'][0]['parts'], 1); self.assertIn('腿部', r['made'][0]['skipped'][0])
        files = self.files(r['added'][0])
        self.assertIn('chara/equipment/e0200/model/c0101e0200_top.mdl', files); self.assertIn('chara/equipment/e0100/model/c0101e0100_dwn.mdl', files)
        self.assertEqual(len(list((self.root / r['added'][0] / 'star_files').iterdir())), 1)

    def test_one_bad_mod_does_not_stop_the_others(self):
        self.mod('A', 'top', mats=()); self.mod('B', 'dwn'); self.mod('Empty')
        plan = self.plan('A', 'B', 'Empty', avoid=[31])
        self.assertIn('没有能换的', plan['rows'][2]['why'])
        plan['rows'].pop(); r = self.move(plan)
        self.assertEqual([x['mod'] for x in r['made']], ['B']); self.assertEqual([x['mod'] for x in r['failed']], ['A'])
        self.assertFalse([p for p in self.root.iterdir() if p.name.startswith('.star-stage')])

    def test_separate_material_group_is_reported_in_the_plan(self):
        self.mod('A', 'top', groups=[dict(Name='颜色', Type='Imc', Identifier=dict(PrimaryId=100), Options=[])])
        part = self.plan('A')['rows'][0]['parts'][0]
        self.assertIsNone(part['to']); self.assertIn('颜色', part['why'])

    def test_stop_keeps_what_is_done(self):
        self.mod('A', 'top'); self.mod('B', 'dwn'); plan = self.plan('A', 'B', avoid=[31])
        build = hub.build
        def one(*a):
            out = build(*a); (core.DATA / '停止批量换装').write_text(''); return out
        with mock.patch.object(hub, 'build', one): r = self.move(plan)
        self.assertEqual((len(r['added']), r['stopped']), (1, True)); self.assertIn('还剩 1 件', r['msg'])
        self.assertFalse((core.DATA / '停止批量换装').exists())


if __name__ == '__main__': unittest.main()
