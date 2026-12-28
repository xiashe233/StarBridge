"""Starts a built StarCore.exe the way the plugin does and reads one mod with it."""
import json,os,shutil,subprocess,sys,tempfile,time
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

if len(sys.argv)>2:
 # The Tencent model, from a folder with Chinese letters like many Windows user names.
 with tempfile.TemporaryDirectory() as t:
  home=Path(t,'用户');place=home/'XaesStarBridge'/'StarCoffer3'/'hy-mt2-1.8b';place.mkdir(parents=True)
  shutil.copyfile(sys.argv[2],place/Path(sys.argv[2]).name)
  mod=Path(t,'mods','A');mod.mkdir(parents=True)
  (mod/'meta.json').write_text(json.dumps(dict(FileVersion=4,Name='Midnight Lace Bodysuit by Illy',Description='Comes with 3 chest sizes for Bibo+. Does not work with hats.',Author='Illy',Identifier='00000000-0000-0000-0000-000000000001',DefaultData={},Groups=[])),'utf-8')
  ask=dict(op='preview',path=str(mod.parent),ids=['A'],flags=[True,True,True],engine='hy')
  start=time.time()
  r=subprocess.run([exe],input=json.dumps(ask)+'\n',capture_output=True,encoding='utf-8',timeout=300,env={**os.environ,'LOCALAPPDATA':str(home),'APPDATA':str(home)})
  answer=json.loads(r.stdout.strip().splitlines()[-1])
  print(json.dumps(answer,ensure_ascii=False)[:900],round(time.time()-start,1),'s',r.stderr[-600:])
  log=home/'XaesStarBridge'/'StarCoffer3'/'腾讯模型日志.txt'
  if answer.get('error'):print(log.read_text('utf-8','replace')[-2500:] if log.is_file() else 'no log')
  rows=answer['rows'];assert len(rows)==2 and 'Illy' in rows[0]['dst'] and 'Bibo+' in rows[1]['dst'] and '小模型' not in answer['msg'],answer
