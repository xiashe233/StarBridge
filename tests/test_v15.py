# SPDX-License-Identifier: GPL-3.0-only
"""Offline checks for the 1.4.1 translation: vocabulary, author names, the Tencent model and doing it again."""
import json, shutil, unittest
from unittest import mock
import test_v14 as base
from test_v14 import core
import engine, hymt, library, names, wear15

shutil.copyfile(base.SRC / 'ffnames.json', base.BASE / 'ffnames.json')


class Words(unittest.TestCase):
    def setUp(self):
        core.init(); names.set_authors(['Pocky, Peachy Moon', 'Rose', 'LunarForge'])
        self.addCleanup(names.set_authors, [])

    def local(self, *lines):
        """Runs the small model's path with a stand-in that marks what it was given."""
        class Fake:
            def run(self, ls): return ['译文' for x in ls]
        e = engine.Engine(); e.local = Fake()
        import threading
        with mock.patch.object(hymt, 'ON', False):
            return e.translate(lines, None, threading.Event(), lambda *a: 0)

    def test_clothing_races_and_sizes_need_no_model(self):
        want = {'Cropped Hoodie': '短款连帽衫', 'Thigh High Boots': '过膝靴', 'Black Crop Top': '黑色露脐上衣', 'High Waisted Denim Shorts': '高腰牛仔短裤',
                'Hide Garter Belt': '隐藏吊袜腰带', 'No Bra': '无文胸', 'Au Ra Female': '敖龙族女性', 'Medium Breasts': '中等胸部', 'Cardigan for Viera': '开衫（适用于维埃拉族）'}
        self.assertEqual(self.local(*want), want)

    def test_authors_stay(self):
        got = self.local("Rose's Dress", '[Pocky] Corset', 'Peachy Moon Boots', '[Rose] Dress', 'Rose Dress', 'Dress by Zyxxa')
        self.assertEqual(got["Rose's Dress"], 'Rose的连衣裙')
        self.assertEqual(got['[Pocky] Corset'], '[Pocky] 束腰')
        self.assertIn('Peachy Moon', got['Peachy Moon Boots'])
        self.assertTrue(got['[Rose] Dress'].startswith('[Rose]'))
        self.assertNotIn('Rose', got['Rose Dress'])  # a flower here
        self.assertIn('Zyxxa', got['Dress by Zyxxa'])

    def test_everyday_words_are_not_authors(self):
        for text in ('Sorted by Color', 'Made by hand', 'Replaced by Default', 'lunarforge'.upper()):
            self.assertEqual(len(names.locks(text)), int(text == 'LUNARFORGE'), text)

    def test_bodies_stay(self):
        for name in ('Bibo+', 'Rue+', 'Gen3', 'TBSE', 'YAS', 'HRBODY'):
            self.assertIn(name, self.local('Lace Dress ' + name)['Lace Dress ' + name])

    def test_line_check(self):
        self.assertTrue(engine.sound('Adds 2 dresses by Pocky for Bibo+', 'Pocky 的两条连衣裙，适用于 Bibo +'))
        for bad in ('Adds 2 dresses by Pocky', '波奇的2条连衣裙'), ('For Bibo+ only', '仅限比博'), ('3 sizes', '尺码'), ('Dress', '连衣裙\n说明：'), ('Dress', 'Dress'):
            self.assertFalse(engine.sound(*bad), bad)


class Tencent(base.Case):
    def setUp(self):
        super().setUp()
        for a in (mock.patch.object(hymt, 'ON', False), mock.patch.object(hymt, 'NOTE', ''), mock.patch.object(hymt, 'ready', lambda d: True)):
            a.start(); self.addCleanup(a.stop)

    def server(self, answers):
        class Fake:
            closed = 0
            def __init__(self, *a): pass
            def ask(self, text, glossary): return answers(text, glossary)
            def close(self): Fake.closed += 1
        p = mock.patch.object(hymt, 'Server', Fake); p.start(); self.addCleanup(p.stop)
        return Fake

    def run_job(self, **q):
        q = dict(path=str(self.root), ids=['A'], flags=[True, True, True], engine='hy', **q)
        core.prepare(q); return core.dispatch(q)

    def named(self, name, author='Illy'):
        self.mod('A', {}, Name=name, Author=author)

    def test_renamed_author_is_put_back(self):
        self.named('Zebulon Gown by Illy')
        fake = self.server(lambda t, g: '伊利的泽布伦礼服' if 'Illy' in t else '泽布伦礼服')
        row = self.run_job(op='preview')['rows'][0]
        self.assertIn('Illy', row['dst']); self.assertIn('礼服', row['dst']); self.assertEqual(fake.closed, 1)

    def test_nonsense_keeps_the_original(self):
        self.named('Zorblax Quux 7')
        self.server(lambda t, g: '')
        self.assertEqual(self.run_job(op='preview')['rows'], [])

    def test_glossary_reaches_the_model(self):
        seen = {}
        self.named('Zebulon thigh high boots for Viera by Illy')
        self.server(lambda t, g: seen.update(g) or 'Illy 的泽布伦过膝靴，适用于维埃拉族')
        self.run_job(op='preview')
        self.assertEqual([seen.get(k) for k in ('thigh high boots', 'Viera', 'Illy')], ['过膝靴', '维埃拉族', 'Illy'])

    def test_no_start_and_no_small_model_is_an_error(self):
        self.named('Zebulon Gown Two')
        def broken(*a): raise RuntimeError('没能启动')
        with mock.patch.object(hymt, 'Server', broken), self.assertRaisesRegex(RuntimeError, '没能启动'):
            self.run_job(op='preview')

    def test_again_uses_the_english_backup(self):
        self.named('Zebulon Nightfall')
        self.server(lambda t, g: '错误的译名')
        rows = self.run_job(op='preview')['rows']
        self.run_job(op='commit', rows=rows)
        self.assertEqual(self.run_job(op='preview')['rows'], [])
        self.server(lambda t, g: '泽布伦的夜幕')
        with mock.patch.object(engine, 'memories', dict):
            import sqlite3
            db = sqlite3.connect(engine.DATA / '缓存.sqlite'); db.execute('DELETE FROM cache'); db.commit(); db.close()
            row = self.run_job(op='preview', again=True)['rows'][0]
        self.assertEqual((row['src'], row['original'], row['dst']), ('错误的译名', 'Zebulon Nightfall', '泽布伦的夜幕'))
        self.run_job(op='commit', rows=[row])
        self.assertEqual(json.loads((self.root / 'A/meta.json').read_text('utf-8'))['Name'], '泽布伦的夜幕')


del base.Case  # otherwise its tests run a second time from here
if __name__ == '__main__':
    unittest.main()
