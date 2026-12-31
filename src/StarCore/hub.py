from pathlib import Path,PureWindowsPath
import os,sys,hashlib,shutil,uuid,zipfile,re,stat,threading,datetime,subprocess,json,tempfile,time,contextlib
import engine,library
from library import atom,unique,linked
from engine import RES
PLUS=(RES/'expanded.flag').exists()
BRIDGE=Path(os.environ['LOCALAPPDATA'])/'XaesStarBridge'
TT=Path(os.environ.get('ProgramW6432','C:/Program Files'))/'FFXIV TexTools/FFXIV_TexTools'
GAME=Path(os.environ.get('FFXIV_GAME', 'C:/FFXIV/game'))
LIMIT=3*1024**3
class Duplicate(ValueError):pass
def stamp():return datetime.datetime.now(datetime.timezone.utc).isoformat(timespec='milliseconds').replace('+00:00','Z')
def encode(obj):return json.dumps(obj,ensure_ascii=False,indent=2).encode()
def read(b):return json.loads(b.decode('utf-8-sig'),object_pairs_hook=unique)
def ident():return str(uuid.uuid4())
def safe(s):
 if not isinstance(s,str) or len(s)>500 or not s:raise ValueError('路径为空或过长')
 s=s.replace('\\','/')
 if any(x in ('','.','..') or x[-1] in '. ' or PureWindowsPath(x).is_reserved() or re.search(r'[:*?<>|"\x00-\x1f]',x) for x in s.split('/')):raise ValueError('压缩包路径不安全，已跳过')
 return s
def short(s):
 return re.sub(r'[\\/:*?<>|"\x00-\x1f]','_',s).strip(' .')[:55].rstrip('. ') or 'Mod'
def winname(s,codec='cp437'):
 # On old ZIPs Windows archivers may store Chinese names in the local
 # code page without the Unicode flag. Leave ordinary names untouched.
 if s.isascii() or engine.CJK.search(s):return s
 try:
  raw=s.encode(codec)
  for encoding in ['utf-8','gbk']:
   try:fixed=raw.decode(encoding)
   except UnicodeError:continue
   if engine.CJK.search(fixed):return fixed
 except UnicodeError:pass
 return s
def entries(z):
 files={}
 total=0
 if len(z.infolist())>60000:raise ValueError('文件数量超过 6 万')
 for i in z.infolist():
  if i.is_dir():continue
  if not i.flag_bits&0x800:i.filename=winname(i.filename)
  k=safe(i.filename).casefold()
  if stat.S_ISLNK(i.external_attr>>16) or (i.flag_bits&1 and not z.pwd) or k in files:raise ValueError('压缩包有链接、加密或重复文件。加密 ZIP 请手动输入密码')
  if k.endswith(('.exe','.dll','.scr','.vbs','.ps1','.js','.lnk','.bat','.cmd','.com','.hta','.url','.msi','.reg','.sys','.cpl','.pif')):raise ValueError('混有脚本或可执行文件，已跳过')
  if k.endswith(('.json','.mpl')) and i.file_size>64*1024**2:raise ValueError('配置过大')
  total+=i.file_size
  if total>LIMIT:raise ValueError('展开后超过 3 GB，请手动导入')
  files[k]=i
 return files
def maps(m):
 yield m.get('DefaultData') or {}
 for g in m.get('Groups') or []:
  for o in (g.get('Options') or [])+(g.get('Containers') or []):yield o
def verify(m,base):
 if m.get('FileVersion')!=4 or not isinstance(m.get('Name'),str) or not m['Name'].strip():raise ValueError('不是有效的 Penumbra 模组')
 uuid.UUID(m['Identifier'])
 count=0
 for o in maps(m):
  for k,v in (o.get('Files') or {}).items():
   safe(k);f=base/safe(v)
   if not f.is_file() or not f.resolve().is_relative_to(base.resolve()):raise ValueError('模组缺失文件或越界引用 '+str(v)[:85])
   count+=1
  for k,v in (o.get('FileSwaps') or {}).items():safe(k);safe(v);count+=1
  count+=len(o.get('Manipulations') or [])
 for d in [m]+(m.get('Groups') or [])+list(maps(m)):
  if d.get('Image'):safe(d['Image'])
 if not count and not m.get('Groups'):raise ValueError('没有可安装的替换资源')
def unpack(src,dest):
 with zipfile.ZipFile(src) as z:
  files=entries(z)
  roots=[k[:-9] for k in files if k=='meta.json' or k.endswith('/meta.json')]
  if len(roots)!=1:raise ValueError('未找到唯一 meta.json，请选单个模组包')
  prefix=roots[0]
  def get(k):return read(z.read(files[prefix+k]))
  m=get('meta.json');ver=m.get('FileVersion')
  if ver in (1,2,3):
   if prefix+'default_mod.json' not in files:raise ValueError('缺少 default_mod.json')
   gs=[get(k[len(prefix):]) for k in sorted(files) if k.startswith(prefix) and re.fullmatch('group_[^/]+[.]json',k[len(prefix):])]
   for g in gs:
    if g.get('Type') not in ('Multi','Single','Combining','Imc'):raise ValueError('不支持的旧版分组类型')
    g['Id']=ident()
    for o in g.get('Options') or []:o['Id']=ident()
    g.pop('Version',None)
   m.update(FileVersion=4,Identifier=ident(),DefaultData=get('default_mod.json'),Groups=gs,LastWrite=stamp())
   m['DefaultData'].pop('Version',None)
  elif ver!=4:raise ValueError('暂不支持此 PMP 格式版本')
  if not m.get('Identifier'):m['Identifier']=ident()
  for k,info in files.items():
   if not k.startswith(prefix):continue
   rel='/'.join(safe(info.filename).split('/')[prefix.count('/'):])
   if rel.lower() in ('meta.json','.star-install','heliosphere.json','default_mod.json') or re.fullmatch('group_.*[.]json',rel,re.I):continue
   target=dest/rel;target.parent.mkdir(parents=True,exist_ok=True)
   with z.open(info) as r,target.open('xb') as w:shutil.copyfileobj(r,w,1024*1024)
  verify(m,dest)
  atom(dest/'meta.json',encode(m))
  return m
def convert(source,folder,upgrade,tt=TT,game=GAME):
 import _winapi
 if not (game/'sqpack/ffxiv').is_dir():raise ValueError('请在目录与监听中指定游戏 game 目录')
 with zipfile.ZipFile(source) as z:
  files=entries(z)
  if source.suffix.lower()=='.pmp':
   if 'meta.json' not in files or read(z.read(files['meta.json'])).get('FileVersion',4)>3:raise ValueError('TexTools 旧版升级只接受原始 v1–3 PMP 或 TTMP2')
   for k,i in files.items():
    if k=='default_mod.json' or k.startswith('group_') and k.endswith('.json'):
     x=read(z.read(i))
     for o in [x]+(x.get('Options') or []):
      for a,b in (o.get('Files') or {}).items():safe(a);safe(b)
  else:
   if not any(k.endswith('.mpl') for k in files):raise ValueError('缺少 TTMP 清单')
   for k,i in files.items():
    if k.endswith('.mpl'):
     raw=z.read(i).decode('utf-8-sig')
     for mm in re.finditer(r'"FullPath"\s*:\s*("(?:[^"\\]|\\.)*")',raw,re.I):safe(json.loads(mm[1]))
 run=folder/'converter';run.mkdir()
 import converter11
 if converter11.cache().is_file() or not (tt/'lib/xivModdingFramework.dll').exists():
  converter11.prepare(run)
 else:
  for n in ['lib','converters','Resources','x64','runtimes','zh','en']:
   if (tt/n).is_dir():shutil.copytree(tt/n,run/n)
  shutil.copyfile(tt/'ConsoleTools.exe.config',run/'StarConvert.exe.config')
 shutil.copyfile(RES/'StarConvert.exe',run/'StarConvert.exe')
 fake=run/'game';fake.mkdir()
 if (game/'ffxivgame.ver').exists():shutil.copyfile(game/'ffxivgame.ver',fake/'ffxivgame.ver')
 link=fake/'sqpack';_winapi.CreateJunction(str((game/'sqpack').resolve()),str(link.resolve()))
 out=folder/'result.pmp'
 try:
  p=subprocess.run([str(run/'StarConvert.exe'),str(link/'ffxiv'),'upgrade' if upgrade else 'convert',str(source),str(out)],cwd=run,creationflags=0x08000000,capture_output=True,timeout=420)
 finally:os.rmdir(link)
 if p.returncode==3:raise ValueError('TexTools 未检测到需要升级的内容，未输出副本')
 if p.returncode!=0 or not out.is_file():raise ValueError('TexTools 转换失败，可能版本不兼容或原包缺少文件。代码 '+str(p.returncode))
 return out
def openpack(src,tmp):
 if src.suffix.lower() in ('.rar','.7z'):
  tar=Path(os.environ['SystemRoot'])/'System32/tar.exe'
  cmd=[str(tar),'-tf',str(src)]
  proc=subprocess.run(cmd,capture_output=True,timeout=25,creationflags=0x08000000,stdin=subprocess.DEVNULL)
  names=[n for n in proc.stdout.decode('utf8','replace').splitlines() if n.lower().endswith(('.pmp','.ttmp2'))]
  if proc.returncode or len(names)!=1 or re.search(r'[\[\]*?]',names[0]):raise ValueError('请将 RAR/7z 中的模组包解压后多选导入')
  out=tmp/('inner'+Path(names[0]).suffix.lower())
  with subprocess.Popen([str(tar),'-xOf',str(src),'--',names[0]],stdout=subprocess.PIPE,stdin=subprocess.DEVNULL,stderr=subprocess.DEVNULL,creationflags=0x08000000) as p:
   try:
    with out.open('xb') as w:
     while b:=p.stdout.read(1024*1024):
      if w.tell()+len(b)>LIMIT:raise ValueError('内层文件过大')
      w.write(b)
    if p.wait()!=0:raise ValueError('无法读取内部包')
   finally:
    if p.poll() is None:p.kill()
  return out
 if src.suffix.lower()!='.zip':
  import bundle31
  return bundle31.normal(src,tmp)
 with zipfile.ZipFile(src) as z:
  files=entries(z)
  if any(k.split('/')[-1]=='meta.json' for k in files):return src
  inners=[k for k in files if k.endswith(('.pmp','.ttmp2'))]
  if len(inners)!=1:raise ValueError('ZIP 未包含唯一模组，请解压后多选需要的包')
  out=tmp/('inner'+Path(inners[0]).suffix)
  with z.open(files[inners[0]]) as r,out.open('xb') as w:shutil.copyfileobj(r,w)
  return out
def online(root):
 f=BRIDGE/'online'
 try:return time.time()-f.stat().st_mtime<12 and Path(f.read_text('utf-8-sig'))==root
 except OSError:return False
def notify(root,dest,token,enable):
 if not online(root):return '重扫 Penumbra 后启用'
 try:
  atom(BRIDGE/(token+'.request'),(str(root)+'\n'+dest.name+'\n'+('enable' if enable else 'add')).encode())
  result=BRIDGE/(token+'.result')
  for _ in range(48):
   time.sleep(.2)
   if result.exists():
    msg=result.read_text('utf-8-sig')
    if msg:return msg
 except OSError:pass
 return '未收到卫月回执，请重扫并检查合集'
def installed(root,m,original=False):
 fallback=None
 for p in root.glob('*/meta.json'):
  try:
   if linked(p.parent) or linked(p):continue
   x=read(p.read_bytes())
   if x.get('Identifier')==m['Identifier']:return p.parent.name
   if original and (x.get('Name','').casefold(),x.get('Author') or '')==(m['Name'].casefold(),m.get('Author') or ''):fallback=p.parent.name
  except Exception:continue
 return fallback
def build(root,source,job,opts,stop,report):
 root=Path(root).resolve();source=Path(source).resolve()
 if job!='upgrade' and (not root.is_dir() or root==root.parent or (root/'sqpack').exists() or (root/'meta.json').exists() or root.is_relative_to(opts.get('game',GAME).resolve())):raise ValueError('请核对 Penumbra 根目录')
 with tempfile.TemporaryDirectory(prefix='.star-stage-',dir=root) as td:
  tmp=Path(td);stage=tmp/'mod';stage.mkdir()
  if job=='hair':
   import artisan
   m=artisan.hair(source,stage,opts['src'],opts['dst'])
   atom(stage/'meta.json',encode(m))
   key=hashlib.sha256((str(source)+str(opts['src'])+str(opts['dst'])+library.current(source/'meta.json')).encode()).hexdigest()
  elif job=='move':
   import swap
   m=swap.clone(source,stage,opts['src'],opts['dst'])
   atom(stage/'meta.json',encode(m))
   key=hashlib.sha256((str(source)+str(opts['src'])+str(opts['dst'])+library.current(source/'meta.json')).encode()).hexdigest()
  elif job=='moves':
   import swap
   m,opts['stats']['skipped']=swap.clone_parts(source,stage,opts['pairs'])
   atom(stage/'meta.json',encode(m))
   key=hashlib.sha256((str(source)+json.dumps(opts['pairs'])+library.current(source/'meta.json')).encode()).hexdigest()
  else:
   if source.stat().st_size>LIMIT:raise ValueError('安装包超过 3 GB')
   pack=openpack(source,tmp)
   with pack.open('rb') as r:key=hashlib.file_digest(r,'sha256').hexdigest()
   if job=='upgrade' or pack.suffix.lower() in ('.ttmp2','.ttmp'):
    report('正在调用转换组件，转换独立副本…')
    pack=convert(pack,tmp,job=='upgrade',opts.get('tt',TT),opts.get('game',GAME))
   m=unpack(pack,stage)
   if job=='upgrade':
    target=source.with_name(short(source.stem)+' - DT-'+key[:6]+'.pmp')
    if target.exists():raise ValueError('同名升级副本已存在，未覆盖')
    engine.guard(stop)
    with tempfile.TemporaryDirectory(dir=source.parent) as temp:
     copy=Path(temp)/'upgrade.pmp'
     shutil.copyfile(pack,copy)
     copy.rename(target)
    return '已升级并另存 '+str(target)
  stats=opts.get('stats',{})
  stats['name']=m['Name']
  folder='Star_'+key[:12]+'_'+short(m['Name'])
  dest=root/folder
  for left in root.glob('Star_'+key[:12]+'_*'):
   # Without meta.json this is only the remains of an install that another program emptied.
   # Set it aside, never delete it, so the same package can be installed again.
   if left.is_dir() and not linked(left) and (left/'.star-install').is_file() and not (left/'meta.json').exists():
    aside=library.DATA/'残缺模组';aside.mkdir(exist_ok=True)
    shutil.move(left,aside/(left.name+'-'+uuid.uuid4().hex[:6]))
  if dest.exists() or next(root.glob('Star_'+key[:12]+'_*'),None):raise Duplicate('同一包或转换副本已存在，未重复安装')
  old=installed(root,m,job not in ('move','moves'))
  if old and job=='install' and opts.get('manage'):
   import manager12 as mgr
   if mgr.same_pack(root/old,key):raise Duplicate('同一包已经更新过，已跳过')
   found=mgr.candidate(root,old,m,key)
   request=opts.get('decision') or {}
   if request.get('item')!=found:
    if request:raise ValueError('候选或原包已经变化，请重新导入')
    stats['match']=found
    raise Duplicate('检测到同款模组，等待选择')
   if request.get('action')=='update':
    return mgr.update(root,stage,found,opts,report)
   if request.get('action')=='copy':
    m['Identifier']=ident();m['Name']+=' · 独立版 '+str(m.get('Version') or key[:5])
    atom(stage/'meta.json',encode(m));old=None
   else:raise ValueError('请先选择处理方式')
  elif opts.get('decision'):raise ValueError('原模组已变化，请重新导入')
  if old:raise Duplicate('已有同名同作者或同标识模组，未覆盖 '+old)
  engine.guard(stop)
  if opts.get('preflight'):opts['preflight'](m,stage)
  if job not in ('move','moves','hair') and any(opts['flags']):
   engine.names.add_author(m.get('Author'))
   model=engine.Engine();md=library.load(stage/'meta.json');flags=opts['flags']
   selected=md.select(flags)
   stats['candidates']=len(selected)
   vals=model.translate(selected.values(),opts.get('cfg'),stop,lambda a,b:report(f'安装前汉化   {a} / {b}')) if selected else {}
   upd=library.changes(md,flags,vals)
   if upd:
    raw=md.p.read_bytes();new=library.render(raw,upd);atom(md.p,new)
    where=dest/'meta.json';backup=library.ticket(where);base=library.digest(raw)
    atom(backup/(base+'.bak'),raw)
    atom(backup/'状态.json',encode(dict(file=str(where),original=base,before=base,after=library.digest(new),time=stamp())))
    stats['translated']=sum(1 for v in upd.values() if engine.CJK.search(v))
    stats['name']=upd.get(('Name',),md.name)
  verify(read((stage/'meta.json').read_bytes()),stage)
  token=uuid.uuid4().hex;atom(stage/'.star-install',token.encode())
  engine.guard(stop)
  stage.rename(dest)
  return folder

