"""Read-only path discovery and validation for the setup wizard."""
import os,json,ctypes,winreg
from pathlib import Path
import hub,library
KEYS=('path','drop','game','tt')
def load(path):
 try:
  if path.stat().st_size>4000000:return {}
  obj=json.loads(path.read_text(encoding='utf-8-sig'))
  return obj if isinstance(obj,dict) else {}
 except (ValueError,OSError):return {}
def clean(s):
 if not s or not isinstance(s,str):return ''
 s=os.path.expandvars(s.strip().strip('"')).strip()
 if not s or s.startswith(('\\\\','//')):return ''
 p=Path(s)
 if not p.is_absolute():return ''
 try:return str(p.resolve())
 except (OSError,ValueError,RuntimeError):return ''
def penroots():
 base=Path(os.environ['APPDATA'])
 for launcher in ('XIVLauncherCN','XIVLauncher'):
  root=base/launcher/'pluginConfigs'
  for f in (root/'Penumbra/config/penumbra.json',root/'Penumbra.json'):
   m=load(f);s=clean(m.get('ModDirectory'))
   if s:yield s
def downloads():
 try:
  with winreg.OpenKey(winreg.HKEY_CURRENT_USER,r'Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders') as key:
   return os.path.expandvars(winreg.QueryValueEx(key,'{374DE290-123F-4565-9164-39C4925E467B}')[0])
 except OSError:return str(Path.home()/'Downloads')
def candidates(data):
 saved={}
 for filename in ['偏好.json','工坊.json','工作台.json','工作台2.1.json']:
  obj=load(data/filename)
  if filename.startswith('工作台'):obj=obj.get('prefs',{})
  if isinstance(obj,dict):saved.update(obj)
 for k in KEYS:
  if saved.get(k):yield k,saved[k],'上次设置'
 for path in penroots():yield 'path',path,'Penumbra 配置'
 yield 'drop',downloads(),'系统下载目录'
 yield 'drop',str(Path.home()/'Downloads'),'常用目录'
 yield 'tt',str(hub.TT),'常用目录'
 yield 'game',str(hub.GAME),'常用目录'
 for drive in 'CDEFGHIJKLMNOPQRSTUVWXYZ':
  root=drive+':\\'
  if ctypes.windll.kernel32.GetDriveTypeW(root)!=3:continue
  for base in ('最终幻想XIV','FFXIV','最终幻想14','Games/最终幻想XIV','Program Files (x86)/SquareEnix/FINAL FANTASY XIV - A Realm Reborn','SteamLibrary/steamapps/common/FINAL FANTASY XIV Online','Program Files (x86)/Steam/steamapps/common/FINAL FANTASY XIV Online'):
   yield 'game',str(Path(root)/base/'game'),'常用目录'
  for base in ('Program Files/FFXIV TexTools/FFXIV_TexTools','FFXIV TexTools/FFXIV_TexTools','FFXIV_TexTools'):
   yield 'tt',str(Path(root)/base),'常用目录'
  for base in ('ffff14','PenumbraMods','FFXIVMods','XIVMods'):
   yield 'path',str(Path(root)/base),'常用目录'
def check(k,s,roots):
 result=dict(value='',ok=False,hint='暂未设置',n=0,why='')
 value=clean(s)
 def fail(msg):
  result.update(ok=False,hint=msg);return result
 if not value:return fail('请选择本机文件夹' if s else '暂未设置')
 p=Path(value);result['value']=value
 try:
  if p.is_file() and k in ('game','tt'):p=p.parent
  if k=='game' and (p/'game/sqpack/ffxiv').is_dir():p=p/'game'
  if k=='tt' and (p/'FFXIV_TexTools/lib/xivModdingFramework.dll').is_file():p=p/'FFXIV_TexTools'
  result['value']=str(p)
  if not p.is_dir():return fail('找不到这个文件夹')
  if p==p.parent:return fail('请选具体文件夹，不能选整个盘')
  if k=='path':
   if (p/'meta.json').is_file():return fail('选到了单个模组，请选它的上一级')
   if (p/'sqpack').exists() or (p/'game/sqpack').exists() or (p/'lib/xivModdingFramework.dll').exists():return fail('这里不是模组根目录')
   if p in (Path.home(),Path(os.environ['SystemRoot']),Path(downloads())):return fail('请使用专门的模组目录')
   anyfile=False;n=0
   for f in p.iterdir():
    anyfile=True
    if f.is_dir() and not library.linked(f) and (f/'meta.json').is_file():n+=1
   result['n']=n
   if n==0 and anyfile and value.casefold() not in roots:return fail('没有找到模组子目录，请核对 Penumbra 设置')
   result['hint']=f'找到 {n} 个模组目录' if n else '新目录，暂时没有模组'
  elif k=='drop':
   if (p/'sqpack').exists() or (p/'meta.json').exists():return fail('请选存放下载包的文件夹')
   result['hint']='目录可用'
  elif k=='game':
   if not (p/'sqpack/ffxiv').is_dir() or not (p/'ffxiv_dx11.exe').is_file():return fail('未找到 ffxiv_dx11.exe 和 sqpack 数据')
   result['hint']='已找到游戏数据'
  elif k=='tt':
   if not all((p/x).is_file() for x in ('lib/xivModdingFramework.dll','FFXIV_TexTools.exe','ConsoleTools.exe.config')):return fail('请选择含 FFXIV_TexTools.exe 和 lib 的目录')
   result['hint']='已找到转换组件'
  result['ok']=True
 except (OSError,ValueError):return fail('无法读取，请检查权限')
 return result
def inspect(values):
 roots={s.casefold() for s in penroots()}
 out={k:check(k,values.get(k,''),roots) for k in KEYS}
 for a,b in [('path','game'),('path','tt'),('drop','path'),('drop','game'),('drop','tt')]:
  if out[a]['ok'] and out[b]['ok']:
   p=Path(out[a]['value']);q=Path(out[b]['value'])
   if p.is_relative_to(q) or q.is_relative_to(p):
    out[a].update(ok=False,hint='请把模组、下载和软件目录分开')
 return out
def discover(data):
 roots={s.casefold() for s in penroots()}
 found={};why={};checked=set()
 for k,s,note in candidates(data):
  if k in found or (k,s) in checked:continue
  checked.add((k,s))
  row=check(k,s,roots)
  if row['ok'] and (k!='path' or note!='常用目录' or row['n']):
   found[k]=row['value'];why[k]=note
  if len(found)==4:break
 out=inspect(found)
 for k,v in why.items():out[k]['why']=v
 return out
def verified(values,allow_empty=False):
 rows=inspect(values)
 for k,r in rows.items():
  if not r['ok'] and (values.get(k) or (k=='path' and not allow_empty)):raise ValueError(r['hint'])
 return {k:r['value'] for k,r in rows.items()}

