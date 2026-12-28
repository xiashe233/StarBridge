"""Starts a built StarCore.exe the way the plugin does and reads one mod with it."""
import json,os,subprocess,sys,tempfile
from pathlib import Path
exe=str(Path(sys.argv[1]).resolve())
with tempfile.TemporaryDirectory() as t:
 mod=Path(t,'mods','A');mod.mkdir(parents=True)
 (mod/'j.mdl').write_bytes(b'x')
 (mod/'meta.json').write_text(json.dumps(dict(FileVersion=4,Name='Jacket',Author='x',Identifier='00000000-0000-0000-0000-000000000001',DefaultData=dict(Files={'chara/accessory/a0007/model/c0101a0007_wrs.mdl':'j.mdl'}),Groups=[])),'utf-8')
 ask=dict(op='detail',path=str(mod.parent),ids=['A'],mode='install')
 r=subprocess.run([exe],input=json.dumps(ask)+'\n',capture_output=True,encoding='utf-8',timeout=120,env={**os.environ,'LOCALAPPDATA':t,'APPDATA':t})
 answer=json.loads(r.stdout.strip().splitlines()[-1])
 print(str(answer)[:600],r.stderr[-600:])
 assert not answer.get('error') and answer['coat']['parts']==['手镯'],answer
