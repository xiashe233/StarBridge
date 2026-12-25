# SPDX-License-Identifier: GPL-3.0-only
"""Offline checks for StarCore. Run: python -m unittest discover -s tests"""
import http.server, io, json, os, sys, tempfile, threading, types, unittest, zipfile
from pathlib import Path
from unittest import mock

SRC = Path(os.environ.get('STARCORE_SRC') or Path(__file__).parents[1] / 'src/StarCore')
_tmp = tempfile.TemporaryDirectory()
BASE = Path(_tmp.name).resolve()
# The game catalogues ship with the release only, so use empty stand-ins.
for name, value in [('catalog.json', [[], []]), ('anim.json', {}), ('hair.json', {})]:
    (BASE / name).write_text(json.dumps(value))
sys._MEIPASS = str(BASE)
os.environ.update(LOCALAPPDATA=str(BASE), APPDATA=str(BASE))
if os.name != 'nt':
    sys.modules['winreg'] = types.ModuleType('winreg')
sys.path.insert(0, str(SRC))
import artisan, core, engine, hub, library

core.emit = lambda **k: None


class FakeApi:
    """Chat Completions stand-in. `script(texts, n)` returns a status or a list."""
    def __init__(self, script):
        self.calls = []
        outer = self

        class Handler(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a): pass

            def do_POST(self):
                body = json.loads(self.rfile.read(int(self.headers['Content-Length'])))
                texts = json.loads(body['messages'][1]['content'])
                outer.calls.append(texts)
                out = script(texts, len(outer.calls))
                self.send_response(out if isinstance(out, int) else 200)
                self.end_headers()
                if not isinstance(out, int):
                    content = json.dumps({'translations': out})
                    self.wfile.write(json.dumps({'choices': [{'message': {'content': content}}]}).encode())
        self.server = http.server.HTTPServer(('127.0.0.1', 0), Handler)
        threading.Thread(target=self.server.serve_forever, kwargs={'poll_interval': .01}, daemon=True).start()
        self.args = dict(translate=True, useApi=True, model='m', secret='',
                         url=f'http://127.0.0.1:{self.server.server_port}/v1/chat/completions')

    def close(self):
        self.server.shutdown()
        self.server.server_close()


class Case(unittest.TestCase):
    def setUp(self):
        self.dir = Path(tempfile.mkdtemp(dir=BASE))
        self.root, self.drop = self.dir / 'mods', self.dir / 'drop'
        self.root.mkdir(), self.drop.mkdir()
        core.init(self.dir / 'data')
        p = mock.patch.object(engine, 'RETRIES', (0, 0), create=True)
        p.start()
        self.addCleanup(p.stop)

    def go(self, op, **q):
        return core.dispatch(dict(op=op, path=str(self.root), drop=str(self.drop), **q))

    def api(self, script):
        api = FakeApi(script)
        self.addCleanup(api.close)
        return api

    def pack(self, file, name='Moon Dress', version='1', asset='chara/x/a.tex', options=('Hide Ribbon', 'Frilly Thing')):
        p = self.drop / file
        group = dict(Name='Style Pieces', Type='Single', Options=[dict(Name=x, Files={}) for x in options])
        with zipfile.ZipFile(p, 'w') as z:
            z.writestr('meta.json', json.dumps(dict(FileVersion=3, Name=name, Author='Ann', Version=version)))
            z.writestr('default_mod.json', json.dumps(dict(Files={asset: 'a.tex'})))
            z.writestr('group_001.json', json.dumps(group))
            z.writestr('a.tex', name + version)
        return str(p)

    def folders(self):
        return sorted(p.name for p in self.root.iterdir())


class Install(Case):
    def test_new_version_asks_then_installs_beside_old(self):
        self.go('install', file=self.pack('v1.pmp'), translate=False)
        new = self.pack('v2.pmp', version='2')
        r = self.go('install', file=new, translate=False)
        self.assertTrue(r.get('warning'), r)
        self.assertEqual(r['pick'], [0])
        self.assertIn('同名同作者', r['msg'])
        self.assertEqual(len(self.folders()), 1)
        r = self.go('install', file=new, translate=False, pick=[0], tag=r['tag'], allowOverlap=True)
        self.assertEqual(r['results'][0]['status'], 'installed')
        metas = [json.loads((self.root / f / 'meta.json').read_text('utf8')) for f in self.folders()]
        self.assertEqual({m['Version'] for m in metas}, {'1', '2'})
        self.assertEqual(len({m['Identifier'] for m in metas}), 2)

    def test_identical_pack_is_still_a_duplicate(self):
        f = self.pack('v1.pmp')
        self.go('install', file=f, translate=False)
        r = self.go('install', file=f, translate=False, allowOverlap=True)
        self.assertEqual(r['results'][0]['status'], 'duplicate')
        self.assertEqual(len(self.folders()), 1)

    def test_two_sizes_with_one_name(self):
        z = self.drop / 'both.zip'
        with zipfile.ZipFile(z, 'w') as out:
            for size in 'SM':
                out.write(self.pack('t.pmp', version=size, asset=f'chara/{size}.tex'), f'Top {size}.pmp')
        r = self.go('install', file=str(z), translate=False, pick=[0, 1])
        self.assertEqual(r.get('pick'), [1], r)
        r = self.go('install', file=str(z), translate=False, pick=[1], tag=r['tag'], cache=r['cache'], allowOverlap=True)
        self.assertEqual(r['results'][0]['status'], 'installed')
        self.assertEqual(len(self.folders()), 2)

    def test_failed_pick_can_be_retried_from_cache(self):
        z = self.drop / 'both.zip'
        with zipfile.ZipFile(z, 'w') as out:
            for n in ('One', 'Two'):
                out.write(self.pack('t.pmp', name=n, asset=f'chara/{n}.tex'), n + '.pmp')
        real = hub.build

        def flaky(root, f, *a):
            if flaky.n == 1:
                flaky.n += 1
                raise OSError('disk busy')
            flaky.n += 1
            return real(root, f, *a)
        flaky.n = 0
        with mock.patch.object(hub, 'build', flaky):
            r = self.go('install', file=str(z), translate=False, pick=[0, 1])
        self.assertEqual(r['retryPick'], [1])
        r = self.go('install', file=str(z), translate=False, pick=[1], cache=r['cache'])
        self.assertEqual(r['results'][0]['status'], 'installed')
        self.assertEqual(list((core.DATA / '临时包').iterdir()), [])


class Translate(Case):
    def test_installs_original_text_when_api_is_down(self):
        api = self.api(lambda texts, n: 429)
        r = self.go('install', file=self.pack('a.pmp'), **api.args)
        row = r['results'][0]
        self.assertEqual(row['status'], 'installed')
        self.assertTrue(row['untranslated'])
        self.assertIn('429', row['reason'])
        self.assertEqual(len(api.calls), 3)
        self.assertIn('Frilly Thing', (self.root / row['folder'] / 'meta.json').read_text('utf8'))

    def test_brief_overload_is_retried(self):
        api = self.api(lambda texts, n: 503 if n == 1 else ['译文'] * len(texts))
        row = self.go('install', file=self.pack('a.pmp'), **api.args)['results'][0]
        self.assertGreater(row['translated'], 0)
        self.assertNotIn('untranslated', row)

    def test_wrong_key_is_not_retried(self):
        api = self.api(lambda texts, n: 401)
        self.go('install', file=self.pack('a.pmp'), **api.args)
        self.assertEqual(len(api.calls), 1)

    def test_one_bad_line_does_not_spoil_the_batch(self):
        words = ['Velvet Gown', 'Broken Line', 'Silken Veil', 'Amber Shawl', 'Lace Mantle', 'Woven Sash']
        api = self.api(lambda texts, n: [] if 'Broken Line' in texts else ['译' + t[0] for t in texts])
        out = engine.Engine().translate(words, core.config(api.args), core.stop, lambda *a: None)
        self.assertEqual(out['Broken Line'], 'Broken Line')
        self.assertTrue(all(engine.CJK.search(out[w]) for w in words if w != 'Broken Line'), out)

    def test_useless_service_stops_soon(self):
        api = self.api(lambda texts, n: [])
        words = [f'Velvet Gown{"x" * i}' for i in range(40)]
        with self.assertRaises(RuntimeError):
            engine.Engine().translate(words, core.config(api.args), core.stop, lambda *a: None)
        self.assertLessEqual(len(api.calls), 8)


class Rename(Case):
    def test_commit_and_restore_report_renamed_labels(self):
        self.go('install', file=self.pack('a.pmp'), translate=False)
        k = self.folders()[0]
        md = library.load(self.root / k / 'meta.json')
        change = {'Style Pieces': '款式', 'Hide Ribbon': '隐藏蝴蝶结'}
        rows = [dict(mod=k, hash=md.hash, key=list(f), src=s, dst=change[s], old=change[s], selected=True)
                for f, s in md.fields.items() if s in change]
        r = self.go('commit', ids=[k], rows=rows)
        self.assertEqual(r['renames'], {k: [dict(old='Style Pieces', new='款式', options={'Hide Ribbon': '隐藏蝴蝶结'})]})
        r = self.go('restore', ids=[k])
        self.assertEqual(r['renames'], {k: [dict(old='款式', new='Style Pieces', options={'隐藏蝴蝶结': 'Hide Ribbon'})]})


class Wear(unittest.TestCase):
    def meta(self, *paths):
        return dict(DefaultData=dict(Files={p: 'x' for p in paths}))

    def test_outfit_slots_and_matching_items(self):
        m = self.meta('chara/equipment/e0009/model/c0101e0009_top.mdl',
                      'chara/equipment/e0100/model/c0201e0100_top.mdl',
                      'chara/equipment/e0100/material/v0003/mt_c0201e0100_top_a.mtrl',
                      'chara/equipment/e0100/model/c0201e0100_sho.mdl',
                      'chara/accessory/a0012/model/c0101a0012_ear.mdl')
        with mock.patch.dict(artisan.ITEMS, {('top', 100): [(1, 11), (3, 33)]}):
            rows = artisan.wear(m)
        # The set that covers two slots leads, and the item using material 3 is preferred.
        self.assertEqual(rows, [['top', 100, [33]], ['sho', 100, []], ['top', 9, []], ['ear', 12, []]])

    def test_texture_only_mod(self):
        m = self.meta('chara/equipment/e0100/texture/v02_c0201e0100_dwn_n.tex')
        with mock.patch.dict(artisan.ITEMS, {('dwn', 100): [(1, 11), (2, 22)]}):
            self.assertEqual(artisan.wear(m), [['dwn', 100, [22]]])

    def test_other_mods_have_nothing_to_wear(self):
        self.assertEqual(artisan.wear(self.meta('chara/human/c0101/obj/hair/h0001/model/c0101h0001_hir.mdl',
                                                'chara/weapon/w0101/obj/body/b0001/model/w0101b0001.mdl')), [])


class Fetch(Case):
    def test_long_link_name_keeps_extension(self):
        buf = io.BytesIO()
        with zipfile.ZipFile(buf, 'w') as z:
            z.writestr('meta.json', '{}')
        url = 'https://example.com/' + 'Very_Long_Mod_Name_' * 5 + '.pmp'
        reply = io.BytesIO(buf.getvalue())
        reply.headers = types.SimpleNamespace(get_filename=lambda: None)
        reply.url = url
        opener = types.SimpleNamespace(open=lambda *a, **k: reply)
        with mock.patch.object(artisan.socket, 'getaddrinfo', return_value=[(0, 0, 0, '', ('93.184.216.34', 443))]), \
             mock.patch.object(artisan.urllib.request, 'build_opener', return_value=opener):
            name = artisan.fetch(url, self.drop, core.stop, lambda s: None)
        self.assertTrue(name.endswith('.pmp') and len(name) < 65, name)
        self.assertTrue((self.drop / name).is_file())


if __name__ == '__main__':
    unittest.main()
