"""One request on stdin per invocation. Only protocol JSON goes to stdout."""
from pathlib import Path
import os,sys,json,zipfile,threading,shutil,uuid,re,tempfile,time,hashlib,urllib.request,io
import manager12 as mgr, manage13 as plus
import converter11,wardrobe11,recovery11,coat14
import hymt,names as people,swap15
import hub,engine,library as lib,artisan as art,swap,firstuse,bundle31,repair31
from hub import read,encode,safe
DATA=Path(os.environ['LOCALAPPDATA'])/'XaesStarBridge'/'StarCoffer3'
def init(data=DATA):
 global DATA
 DATA=engine.DATA=lib.DATA=data
 data.mkdir(exist_ok=True,parents=True)
 engine.init();engine.SMART=True
 swap.extend(data/'首饰目录.json')
stop=threading.Event()
def emit(**obj):
 print(json.dumps(obj,ensure_ascii=False,separators=(',',':')),flush=True)
last=0
def report(text):
 global last
 if time.monotonic()-last>.12:
  emit(progress=text);last=time.monotonic()
def progress(i,n):report(f'汉化文本  {i} / {n}')
def require(ok,msg):
 if not ok:raise ValueError(msg)
def local(s):
 v=firstuse.clean(s)
 require(v,'请选择本机完整路径')
 return Path(v)
def package(s):
 p=local(s)
 require(p.is_file() and not lib.linked(p) and p.suffix.lower() in {'.zip','.pmp','.ttmp2','.rar','.7z'},'请选择 PMP、TTMP2、ZIP、RAR 或 7Z 文件')
 require(p.stat().st_size<=hub.LIMIT,'文件大于 3 GB，请手动处理')
 return p
def directory(s):
 p=local(s)
 require(p.is_dir() and p!=p.parent and not lib.linked(p),'请选择可用文件夹')
 return p
def mod(root,k):
 require(bool(k) and safe(k)==k and '/' not in k,'无效的模组名')
 p=root/k/'meta.json'
 md=lib.load(p)
 return md,read(p.read_bytes())
def mods(root):
 for md in lib.scan(root)[0]:
  engine.guard(stop)
  yield md.p.parent.name,(md,read(md.p.read_bytes()))
def config(q):
 if q.get('useApi'):
  c=(q['url'].strip(),q['model'].strip(),q.get('secret','').strip())
  engine.validate_api(c);return c
 return None
def prepare(q):
 # What every translation of this job needs to know: which local model, and whose names to leave alone.
 hymt.ON=q.get('engine')=='hy'
 authors=[q.get('author')]
 try:root=local(q['path'])
 except Exception:root=None
 if root and root.is_dir():
  for d in root.iterdir():
   f=d/'meta.json'
   try:
    if not lib.linked(d) and f.stat().st_size<64*1024*1024:authors.append(read(f.read_bytes()).get('Author'))
   except Exception:pass
 people.set_authors(authors)
def translator(lines,q):
 return engine.Engine().translate(lines,config(q),stop,progress)
filetag=bundle31.stamp
def key(s):return hashlib.sha256(s.encode()).hexdigest()[:24]
def cachepic(pic,label):
 dst=DATA/'封面'/(key(label)+'.jpg')
 if not dst.exists():
  raw=art.thumbnail(pic).split(',')[1]
  lib.atom(dst,art.base64.b64decode(raw))
 return str(dst)
def displaypic(p,m):
 directory=DATA/'我的封面'
 base=key(str(p));custom=directory/(base+'.jpg')
 pointer=directory/(base+'.txt')
 if pointer.is_file() and not lib.linked(pointer) and pointer.stat().st_size<64:
  tag=pointer.read_text(encoding='ascii',errors='ignore').strip()
  if re.fullmatch('[0-9a-f]{24}',tag):
   f=directory/(base+'-'+tag+'.jpg')
   if f.is_file() and not lib.linked(f):custom=f
 f=custom if custom.is_file() else art.cover(p,m)
 return str(f) if f and f.suffix.lower() in ('.png','.jpg','.jpeg','.webp') and f.stat().st_size<=16*1024**2 else ''
def small(f):
 """The picture a list should show: a small copy when one exists. Second value: a copy still has to be made."""
 if not f:return '',False
 p=Path(f);s=p.stat()
 if s.st_size<=150000 or p.parent==DATA/'我的封面':return f,False
 base=DATA/'缩略图'/key(f'{f}|{s.st_size}|{s.st_mtime_ns}')
 for ext in ('.jpg','.png'):
  if base.with_suffix(ext).is_file():return str(base.with_suffix(ext)),False
 return f,True
def shrink(f):
 again,todo=small(f)
 if not todo:return again
 s=Path(f).stat();base=DATA/'缩略图'/key(f'{f}|{s.st_size}|{s.st_mtime_ns}')
 with art.Image.open(f) as im:
  if im.width*im.height>120000000:raise ValueError('图片过大')
  im.draft('RGB',(1260,960))
  im=art.ImageOps.exif_transpose(im);im.thumbnail((720,540))
  clear=im.mode in ('RGBA','LA','PA') or 'transparency' in im.info
  if clear:im=im.convert('RGBA');clear=im.getextrema()[3][0]<255
  out=io.BytesIO()
  if clear:im.save(out,format='PNG')
  else:im.convert('RGB').save(out,format='JPEG',quality=88)
 dst=base.with_suffix('.png' if clear else '.jpg');lib.atom(dst,out.getvalue());return str(dst)
def shrinks(q,root):
 from concurrent.futures import ThreadPoolExecutor
 def one(k):
  try:return k,shrink(displaypic(root/k,mod(root,k)[1]))
  except Exception:return k,''
 require(len(q['ids'])<=100,'一次最多 100 张')
 # Two at a time, so the game keeps the rest of the processor.
 with ThreadPoolExecutor(2) as pool:return dict(pics={k:v for k,v in pool.map(one,q['ids']) if v},msg='')
def labels(m):
 return {**swap.choices(m),**{s:'发型 '+s for s in art.hairs(m)}}
def undo_copy(root,k,token):
 require(re.fullmatch(r'Star_[0-9a-f]{12}_.{1,68}',k) and re.fullmatch(r'[0-9a-f]{32}',token),'只允许撤销本次星匣安装')
 base=root/k;marker=base/'.star-install'
 require(not lib.linked(base) and not lib.linked(marker) and marker.read_text('ascii')==token,'安装记录不匹配')
 md,m=mod(root,k);hub.verify(m,base)
 area=DATA/'撤销备份'
 require(not area.resolve().is_relative_to(root),'备份目录必须在模组目录外')
 area.mkdir(exist_ok=True)
 def snapshot():
  result={}
  for p in base.rglob('*'):
   require(not lib.linked(p) and p.resolve().is_relative_to(base),'有链接，无法保证完整备份')
   if not p.is_file() or p==marker:continue
   r=safe(p.relative_to(base).as_posix());info=p.stat()
   require(info.st_nlink==1,'存在共享文件，无法撤销')
   result[r]=[info.st_size,info.st_mtime_ns]
  require(sum(v[0] for v in result.values())<=hub.LIMIT,'备份超过 3 GB')
  return result
 files=snapshot()
 with tempfile.TemporaryDirectory(dir=area) as td:
  tmp=Path(td)/'undo.pmp'
  with zipfile.ZipFile(tmp,'x',zipfile.ZIP_DEFLATED,compresslevel=2) as z:
   for i,r in enumerate(files):
    report(f'备份全部文件  {i+1} / {len(files)}');z.write(base/r,r)
  with zipfile.ZipFile(tmp) as z:
   require(len(hub.entries(z))==len(files) and not z.testzip(),'备份校验失败')
  require(files==snapshot() and lib.current(md.p)==md.hash and marker.read_text('ascii')==token,'备份期间文件已变化')
  out=area/(hub.short(md.name)+'-'+uuid.uuid4().hex[:10]+'.pmp')
  tmp.rename(out)
 return dict(undoFile=str(out),marker=token,msg='恢复包已校验  '+str(out))
def title_names(files,q):
 # Only the basename of a verified candidate is eligible for translation.
 # Paths, extensions, file bytes and the source archive remain untouched.
 labels=[Path(display).stem for display,f in files]
 raw=[re.sub(r'[_-]+',' ',re.sub('([a-z])([A-Z])',r'\1 \2',s)).strip() for s in labels]
 sizes={'XS':'特小码','S':'小码','M':'中码','L':'大码','XL':'加大码','XXL':'特大码'}
 def tidy(s):
  return re.sub(r'(?<![A-Za-z0-9])(XS|S|M|L|XL|XXL)(?![A-Za-z0-9])',lambda x:sizes[x[0]],s)
 if len(raw)<=1:return [tidy(s) for s in raw],''
 report('翻译候选文件名')
 try:
  limited=not q.get('useApi') and (q.get('namesOnlyLocalTerms') or not ((DATA/'offline-en-zh-1.9'/'model.bin').is_file() or hymt.ON and hymt.ready(DATA)))
  vals=engine.Engine().translate(raw,config(q),stop,progress,dictionary_only=limited)
  notice='候选名仅使用本机词库和翻译记忆，未识别的词保留原文。' if limited else ''
 except engine.Cancelled:raise
 except Exception:
  try:vals=translator(raw,{}) if q.get('useApi') else {}
  except engine.Cancelled:raise
  except Exception:vals={}
  notice='文件名已使用本机翻译。' if vals else '未能翻译文件名，已保留原文。'
 result=[]
 for s in raw:
  t=tidy(vals.get(s,s)).strip()
  if not t or not engine.CJK.search(t):t=tidy(s)
  result.append(t)
 return result,notice
def inspect_info(files,p,pic,notes,tag,password,q,listing):
 if not pic or not notes:
  try:
   with zipfile.ZipFile(files[0][1]) as z:
    if password:z.setpassword(password.encode('utf8'))
    entries=hub.entries(z)
    mi=next((it for it in entries.values() if it.filename.lower().endswith('meta.json') and it.file_size<4*1024**2),None)
    meta=read(z.read(mi)) if mi else {}
    if not notes:notes=str(meta.get('Description') or '')[:1800]
    preferred=str(meta.get('Image','')).replace('\\','/').casefold()
    for name,it in entries.items():
     if not pic and it.file_size<=12*1024**2 and (name==preferred or name.endswith(('preview.jpg','cover.jpg','_metaimage.png','preview.png','cover.png'))):
      pic=cachepic(io.BytesIO(z.read(it)),str(p)+tag+name)
  except (OSError,ValueError,RuntimeError,zipfile.BadZipFile,AttributeError):pass
 zh,notice=title_names(files,q)
 return dict(stage='choose',names=[n for n,f in files],zh=zh,pic=pic,notes=notes,tag=tag,file=str(p),entries=listing,notice=notice)
class Review(Exception):pass
def install(q,root,op):
 p=package(q['file']);tag=filetag(p);ext=p.suffix.lower()
 require(not q.get('tag') or q['tag']==tag,'文件已更改，请重新检查')
 if op=='probe' or (op=='install' and ext in bundle31.BUNDLES and not q.get('pick')):
  if ext in bundle31.BUNDLES:return bundle31.describe(p)
  return dict(review=True,stage='probe',kind='single',file=str(p),tag=tag,names=[p.name],entries=[p.name],msg='发现一个独立模组包。')
 flags=q.get('flags',[False,True,True]) if q.get('translate',True) else [False]*3
 if op=='upgrade':
  require(ext in bundle31.PACKS,'请选择原始 PMP 或 TTMP2')
  return dict(msg=hub.build(root,p,op,build_options(q,flags),stop,report))
 shelf=bundle31.Shelf(DATA)
 cache=q.get('cache','')
 cached=shelf.get(cache,p,tag)
 if cache and not cached:
  if ext in bundle31.BUNDLES:return {**bundle31.describe(p),'msg':'临时包已清理，需重新确认解压。'}
  raise ValueError('临时文件已清理，请重新导入')
 tmp=shelf.new()
 keep=''
 try:
  report('检查模组包和目录')
  password=q.get('password') or ''
  if cached:
   files,info=cached
   info['cache']=cache
  else:
   if ext in bundle31.BUNDLES:
    files,pic,notes,listing=bundle31.extract(p,tmp,password,report,cachepic)
   else:
    files,pic,notes,listing=[(p.name,bundle31.leaf_password(p,password,tmp,report))],'','',[p.name]
   require(filetag(p)==tag,'压缩包已改变，请重新检查')
   if not files:
    return dict(review=True,file=str(p),tag=tag,stage='unknown',kind='unknown',entries=listing,names=[],zh=[],msg='未找到可用的 PMP、TTMP2 或 Penumbra 目录。可查看文件清单，手动解压后拖入独立包，或跳过。')
   if op=='inspect' or len(files)>1:
    info=inspect_info(files,p,pic,notes,tag,password,q,listing)
   else:
    info=dict(stage='choose',names=[files[0][0]],zh=[],pic=pic,notes=notes,file=str(p),tag=tag,entries=listing)
  def retain():
   nonlocal keep
   keep=cache or shelf.save(tmp,p,tag,files,info)
   info['cache']=keep
  if op=='inspect' or (len(files)>1 and not q.get('pick')):
   retain()
   return dict(review=True,msg=info.get('notice','')+(f'发现 {len(files)} 个模组包，请选择需要的版本' if len(files)>1 else '等你确认导入'),**info)
  response=install_selected(q,root,p,files,tag,info,flags)
  if response.get('review'):
   retain()
   response['cache']=keep
  return response
 except bundle31.Locked as e:
  return dict(review=True,file=str(p),tag=tag,stage='probe',kind='encrypted',names=[],entries=[],msg=str(e))
 except (bundle31.Unsupported,zipfile.BadZipFile,bundle31.Unsafe) as e:
  unsafe=isinstance(e,bundle31.Unsafe)
  return dict(review=True,file=str(p),tag=tag,stage='unknown',kind='unsafe' if unsafe else 'unknown',names=[],entries=[],msg='压缩包损坏或格式不受支持，请手动核对。' if isinstance(e,zipfile.BadZipFile) else str(e))
 finally:
  if keep!=tmp.name:shelf.drop(tmp.name)
  if cache and not keep:shelf.drop(cache)
def build_options(q,flags):
 return dict(flags=flags,cfg=config(q) if any(flags) else None,game=local(q['game']) if q.get('game') else DATA/'未设置游戏',tt=local(q['tt']) if q.get('tt') else DATA/'未设置TexTools')
def install_selected(q,root,p,files,tag,info,flags):
 picks=q.get('pick') or [0]
 require(len(set(picks))==len(picks) and all(type(i)==int and 0<=i<len(files) for i in picks),'包的选择已失效')
 opt=build_options(q,flags)
 out=[];warn=[];errors=[];targets=[];results=[]
 pic=info.get('pic')
 def preflight(m,stage):
  report('检查与衣柜中已有资源的重叠')
  hit=art.resources(m)
  clashes=[]
  if hit and not q.get('allowOverlap'):
   for name,(_,other) in mods(root):
    if hit & art.resources(other):clashes.append(str(other['Name'])[:65])
    if len(clashes)>=5:break
  sources=list(labels(m).values())
  if clashes:raise Review('可能覆盖相同资源  '+'、'.join(clashes))
  targets.extend(sources[:4])
  if not art.cover(stage,m) and pic and not (stage/'preview.jpg').exists() and Path(pic).parent==DATA/'封面' and not lib.linked(Path(pic)) and Path(pic).is_file():shutil.copyfile(pic,stage/'preview.jpg')
 opt['preflight']=preflight
 changes={};reloaded=[]
 opt['stop']=stop;opt['manage']=q.get('manage12',False)
 for i in picks:
  name,f=files[i]
  stats=dict(name=Path(name).stem,folder='',status='error',translated=0,candidates=0,mode=('api' if opt['cfg'] else 'local') if any(flags) else 'none',reason='',pic='',source=name)
  opt['stats']=stats;opt['decision']=(q.get('decisions') or {}).get(str(i))
  results.append(stats)
  try:
   require(filetag(p)==tag,'下载内容已变化')
   if f.suffix.lower()=='.ttmp2':require(q.get('game'),'请先设置游戏目录')
   report('安装 '+name[:60])
   folder=hub.build(root,f,'install',opt,stop,report)
   if stats.get('updated'):reloaded.append(folder)
   else:out.append(folder)
   try:recovery11.remember(root/folder,p if p.suffix.lower()=='.pmp' and not q.get('keepPack') else f,q.get('keepPack',False))
   except Exception:errors.append('安装成功，但未能记录或归档原包 '+name)
   stats.update(folder=folder,status='installed')
   if not any(flags):stats['reason']='没有翻译，保留原文'
   elif not stats['candidates']:stats['reason']='所选范围没有可汉化的英文'
   elif not stats['translated']:stats['reason']='没有可写入的有效译文，已保留原文'
   elif stats['translated']<stats['candidates']:stats['reason']='部分原文已保留'
   try:stats['pic']=displaypic(root/folder,read((root/folder/'meta.json').read_bytes()))
   except Exception:pass
  except Review as ex:
   warn.append([i,str(ex)]);stats.update(status='overlap',reason=str(ex),translated=0)
  except engine.Cancelled:raise
  except Exception as ex:
   if stats.get('match'):
    changes[str(i)]=stats['match'];stats['status']='overlap'
    warn.append([i,'识别到同款模组，请选择更新、独立安装或跳过'])
    continue
   why='模组包打不开，可能没下载完整。请重新下载。' if isinstance(ex,zipfile.BadZipFile) else str(ex)[:180]
   for secret in [q.get('password',''),q.get('secret','')]:
    if secret:why=why.replace(secret,'***')
   errors.append(name+'  '+why)
   stats.update(status='duplicate' if isinstance(ex,hub.Duplicate) else 'error',reason=why,translated=0)
 msg=('已写入 '+str(len(out))+' 个模组' if out else '')+('  ·  '+' / '.join(targets[:3]) if targets else '')
 if errors:msg+='  '+'；'.join(errors[:4])
 if not warn and out and not errors and len(out)==len(files) and q.get('archive') and p.parent==local(q['drop']) and filetag(p)==tag:
  try:
   dst=p.parent/'星匣已安装'
   dst.mkdir(exist_ok=True)
   require(not lib.linked(dst) and dst.resolve().parent==p.parent,'归档目录无效')
   target=dst/p.name
   if target.exists():target=dst/(p.stem+'-'+uuid.uuid4().hex[:6]+p.suffix)
   p.rename(target);msg+='  ·  原包已归档'
  except Exception:msg+='  ·  原包留在下载目录'
 if reloaded:msg+=f' 已更新 {len(reloaded)} 个，原目录可从版本备份恢复'
 if warn:
  msg+='  '+warn[0][1]
  return dict(review=True,warning=True,changes=changes,reload=reloaded,pick=[x[0] for x in warn],results=results,added=out,msg=msg,**info)
 return dict(msg=msg,added=out,results=results,reload=reloaded,failed=not (out or reloaded),whole=len(out)+len(reloaded)==len(files) and not errors)
def dispatch(q):
 op=q['op']
 if op=='component':
  return converter11.setup(local(q['file']) if q.get('file') else None,report)
 if op=='backupList':
  rows=[]
  for name in ['模组备份','撤销备份','原包归档','升级副本']:
   directory_path=DATA/name
   if lib.linked(directory_path):continue
   for f in directory_path.glob('*.pmp'):
    if f.is_file() and not lib.linked(f):
     stats=f.stat()
     rows.append(dict(file=str(f),size=stats.st_size,time=int(stats.st_mtime),group=name))
  return dict(backups=sorted(rows,key=lambda row:-row['time']),msg=f'找到 {len(rows)} 份备份及副本')
 if op=='outfit':
  return dict(models=[wardrobe11.item_keys.get(i,'') for i in q['items']])
 if op=='detect':
  d=firstuse.discover(DATA)
  return {k:x['value'] if x['ok'] else '' for k,x in d.items()}
 if op=='check':
  d=firstuse.verified({k:q.get(k,'') for k in firstuse.KEYS},allow_empty=True)
  return dict(**d,msg='目录检查通过')
 if op=='test':
  c=config(q);require(c,'请先填写接口');return dict(msg=str(engine.check_models(c))[:450])
 if op=='balance':
  c=config(q);require(c and c[0]=='https://api.deepseek.com/chat/completions','仅支持 DeepSeek 官方接口')
  v=engine.request_json(urllib.request.Request('https://api.deepseek.com/user/balance',headers={'Authorization':'Bearer '+c[2]}),14)
  return dict(msg='  '.join(x['currency']+' '+str(x['total_balance']) for x in v['balance_infos']))
 if op=='note':
  text=q['notes'][:1800];return dict(notes=translator([text],q)[text])
 if op=='names':
  names=q['names']
  require(isinstance(names,list) and 0<len(names)<=48 and all(isinstance(x,str) and len(x)<4096 for x in names),'名称清单有变化，请重新选择。')
  translated,notice=title_names([(x,None) for x in names],q)
  return dict(zh=translated,msg=notice or '候选文件名已更新')
 if op=='fetch':
  folder=directory(q['drop']);name=art.fetch(q['link'],folder,stop,report)
  return dict(msg='已下载 '+name,file=str(folder/name))
 if op in ('probe','inspect'):return install(q,None,op)
 if op=='discard':
  bundle31.Shelf(DATA).drop(q.get('cache'))
  return dict(msg='已清理临时包')
 if op=='word':
  f=engine.init();terms=read(f.read_bytes());mode=q.get('mode','')
  if mode=='export':
   dest=DATA/'导出'/('词库-'+uuid.uuid4().hex[:6]+'.json')
   lib.atom(dest,encode({**engine.memories(),**terms}));return dict(msg='已导出 '+str(dest))
  if mode in ['save','del','import']:
   if mode=='import':
    src=local(q['file']);require(src.suffix.lower()=='.json' and src.stat().st_size<=10**7,'请选择词库 JSON')
    update=read(src.read_bytes())
   elif mode=='save':update={q['src']:q['dst']}
   else:terms.pop(q['src'],None);update={}
   require(isinstance(update,dict) and all(isinstance(s,str) and s.strip() for pair in update.items() for s in pair),'术语需要原文和译文')
   terms.update(update);lib.atom(f,encode(terms))
  usage=[0,0];log=DATA/'用量.jsonl'
  if log.exists():
   for line in log.read_text('utf8').splitlines():
    try:x=read(line.encode());usage[0]+=x[2];usage[1]+=x[3]
    except Exception:pass
  memory=engine.memories()
  return dict(words=[[k,v,'术语'] for k,v in terms.items()]+[[k,v,'记忆'] for k,v in memory.items()],msg=f'个人术语 {len(terms)} 条   翻译记忆 {len(memory)} 条   API 输入 / 输出  {usage[0]} / {usage[1]} Token')
 root=directory(q['path'])
 require(not (root/'sqpack').exists() and not (root/'meta.json').exists(),'请核对 Penumbra 模组根目录')
 if op in ('install','upgrade'):return install(q,root,op)
 if op=='lookpic':
  value=q['capture']
  require(isinstance(value,str) and 0<len(value)<=8*1024**2,'截图大小不符')
  binary=art.base64.b64decode(value,validate=True)
  require(binary.startswith(b'\x89PNG\r\n\x1a\n'),'截图格式异常')
  raw=art.base64.b64decode(art.thumbnail(io.BytesIO(binary)).split(',')[1])
  name=q['look'];single=q.get('pick') is True;dst=DATA/('单件照片' if single else '搭配封面')/(key(name+lib.digest(raw))+'.jpg')
  lib.atom(dst,raw)
  return dict(msg='这一件的照片已保存' if single else '已保存搭配封面',pick=single,look=name,pic=str(dst))
 if op=='space13':return plus.space(root,mods(root),report,DATA)
 if op=='bin13':return plus.bins(root)
 if op=='trash13':return plus.trash(q,root)
 if op=='purge13':return plus.purge(q,root)
 if op=='recognize13':return plus.recognize(q,mods(root))
 if op=='deps13':return plus.dependencies(mods(root),set(q['enabled']))
 if op=='tags13':
  found={}
  for k,(md,m) in mods(root):
   names=plus.labels(m).split()
   if q.get('image'):
    try:names+=plus.colors(displaypic(md.p.parent,m))
    except Exception:pass
   if names:found[k]=sorted(set(names))
  return dict(found=found,msg=f'生成 {len(found)} 组标签建议，保留已有标签。')
 if op=='conflict12':return mgr.diagnose(q,root,mods(root))
 if op=='dupes12':return mgr.duplicates(root,mods(root),report)
 if op=='park12':return mgr.park(q,root)
 if op=='vault12':return mgr.vault(root)
 if op=='restore12':return mgr.restore(q,root)
 if op in ('plan15','moves15'):
  require(0<len(q['ids'])<=250,'请先勾选 1 到 250 个模组')
  if op=='plan15':return swap15.plan(q,root,mods(root),report)
  return swap15.apply(q,root,mods(root),stop,report,DATA)
 if op=='thumbs':return shrinks(q,root)
 if op=='library':
  cards=[];slow=[]
  for k,(md,m) in mods(root):
   try:
    profile=wardrobe11.classify(m);pic,todo=small(displaypic(md.p.parent,m))
    cards.append(dict(k=k,name=md.name,a=m.get('Author') or '未知作者',v=m.get('Version') or '',**profile,raw=plus.originals(md).get(('Name',),''),site=art.website(m),smart=plus.labels(m),blurb=str(m.get("Description") or "")[:500],pic=pic,bk=md.saved,left=len(md.select([False,True,True])),pending=[sum(1 for _ in md.select(f)) for f in ([True,False,False],[False,True,False],[False,False,True])],date=int(md.p.stat().st_ctime)))
    if todo:slow.append(k)
   except Exception:continue
  return dict(cards=cards,slow=slow,msg=f'读取了 {len(cards)} 个可编辑模组')
 if op=='batchRepair':
  return recovery11.batch(root,q['plans'],mod,report)
 if op=='health':
  readable,broken=lib.scan(root)
  allmods={md.p.parent.name:(md,read(md.p.read_bytes())) for md in readable}
  h=art.health(allmods,report,stop)
  lines=[]
  for k,title in [('missing','缺失'),('legacy','旧模型'),('conflicts','路径重叠'),('dupes','重复文件')]:
   for row in h[k][:150]:lines.append(title+'   '+'   ·   '.join(' / '.join(x[:5]) if isinstance(x,list) else str(x) for x in row))
  grouped={}
  for k,rel in h['missing']:grouped.setdefault(k,[]).append(rel)
  missing=[dict(folder=k,name=allmods[k][0].name,paths=sorted(rels)) for k,rels in grouped.items()]
  clashes=[dict(path=path,folders=folders) for path,folders in h['conflicts']]
  if q.get('autoFind',True):recovery11.candidates(allmods,missing,q,report)
  legacy={}
  for k,rel in h['legacy']:legacy.setdefault(k,[]).append(rel)
  old=[dict(folder=k,name=allmods[k][0].name,paths=paths) for k,paths in legacy.items()]
  return dict(lines=lines,missing=missing,legacy=old,broken=broken,scanned=len(allmods),conflicts=clashes,msg=f"路径重叠 {h['total']}   缺失 {len(h['missing'])}   疑似旧资源 {len(h['legacy'])}   重复文件 {h['num']}")
 ids=q.get('ids',[])
 require(0<len(ids)<=250,'请先勾选 1 到 250 个模组')
 ms={k:mod(root,k) for k in ids}
 md,m=next(iter(ms.values()))
 if op=='upgradeMany':
  opts=build_options(q,[])
  files=[];details=[]
  for current,info in ms.values():
   try:
    item=converter11.upgrade_installed(current,info,opts['game'],opts['tt'],report)
    files.append(item['file'])
    details.append(current.name+' · '+Path(item['file']).name)
   except Exception as exc:
    details.append(current.name+' · 跳过 '+str(exc)[:140])
  return dict(details=details,files=files,msg=f'生成 {len(files)} 个升级副本，跳过 {len(details)-len(files)} 个。请查看修复记录。')
 if op=='backup':
  out=DATA/'模组备份'
  out.mkdir(exist_ok=True)
  for md,m in ms.values():
   hub.verify(m,md.p.parent)
   art.pack([(md,m)],out/(hub.short(md.name)+'-'+uuid.uuid4().hex[:8]+'.pmp'))
  return dict(msg=f'已在模组备份目录创建 {len(ms)} 个独立 PMP')
 if op=='upgradeInstalled':
  opts=build_options(q,[])
  return converter11.upgrade_installed(md,m,opts['game'],opts['tt'],report)
 if op=='coat14':
  require(len(ids)==1,'每次只能处理一个模组')
  return dict(**coat14.switch(md,bool(q.get('on'))),reload=[ids[0]],refresh=True,coat=True)
 if op=='undo':return undo_copy(root,ids[0],q['marker'])
 if op in ('repairPreview','repair'):
  require(len(ids)==1,'每次只能修复一个模组')
  return repair31.process(md,m,package(q['file']),q,report)
 if op=='detail':
  paths=art.resources(m)
  clashes=[other['Name'] for k,(_,other) in mods(root) if k not in ids and paths & art.resources(other)]
  return dict(site=art.website(m),coat=coat14.state(md,m),zh=plus.translations(md,ids[0]),**wardrobe11.classify(m,True),title=m['Name'],desc=str(m.get('Description') or '')[:4000],groups=[g['Name'] for g in m.get('Groups',[])],sources=labels(m),clashes=clashes[:24],total=len(paths),pic=displaypic(md.p.parent,m))
 if op=='cover':
  if q.get('onlyEmpty') and displaypic(md.p.parent,m):return dict(ignored=True)
  if 'capture' in q:
   value=q['capture']
   require(isinstance(value,str) and 0<len(value)<=8*1024**2,'截图大小不符，请重新拍摄')
   binary=art.base64.b64decode(value,validate=True)
   require(binary.startswith(b'\x89PNG\r\n\x1a\n'),'截图格式异常，请重新拍摄')
   source=io.BytesIO(binary)
  else:
   source=local(q['file'])
   require(source.is_file() and not lib.linked(source) and source.suffix.lower() in ('.png','.jpg','.jpeg','.webp','.bmp'),'请选 PNG、JPG、BMP 或 WebP 格式的图片')
   require(source.stat().st_size<=32*1024**2,'封面不能超过 32 MB')
  try:raw=art.base64.b64decode(art.thumbnail(source).split(',')[1])
  except Exception:raise ValueError('图片无法打开，请检查格式和尺寸，最大支持 3200 万像素') from None
  base=key(str(md.p.parent));tag=lib.digest(raw)[:24]
  dst=DATA/'我的封面'/(base+'-'+tag+'.jpg')
  lib.atom(dst,raw)
  lib.atom(dst.parent/(base+'.txt'),tag.encode('ascii'))
  if q.get('discard'):
   # A picture that was only written for this request, never one the user picked.
   try:
    if source.resolve().parent==(DATA/'临时封面').resolve():source.unlink()
   except (OSError,AttributeError):pass
  return dict(msg='已将游戏截图设为个人封面' if 'capture' in q else '封面已保存',pic=str(dst),refresh=True)
 if op=='targets' or op=='move':
  src=q['src'];require(src in labels(m),'来源已变化，请重选')
  hair=src.startswith('h') and ':' not in src
  opts=[('发型 '+h[1:],h) for h in art.hairtargets(m,src)] if hair else swap.targets(src)
  if op=='targets':
   if not hair:swap.check_compatibility(m,src)
   return dict(targets=[x[0] for x in opts],looks=[] if hair or src.startswith('dance:') else [x[1][2]+'/'+str(x[1][3]) for x in opts],**({} if hair else plus.recommendations(src,opts,plus.occupied(mods(root)))))
  dest=next((y for x,y in opts if x==q['target']),None)
  require(dest,'目标已变化，请重选')
  if q.get('freeOnly') and not hair:plus.validate_target(src,dest,mods(root))
  out=hub.build(root,md.p.parent,'hair' if hair else 'move',dict(src=src,dst=dest),stop,report)
  return dict(added=[out],msg='已生成副本  '+q['target']+'。切换前请关闭原版')
 if op=='pack':
  dest=DATA/'导出';dest.mkdir(exist_ok=True)
  out=dest/(hub.short(md.name)+'-'+uuid.uuid4().hex[:6]+'.pmp')
  art.pack(list(ms.values()),out,q.get('group',-1))
  return dict(msg='已导出 '+str(out))
 flags=q.get('flags',[False,True,True])
 if op=='cost':
  e=engine.Engine();e.load()
  pieces={t for x,_ in ms.values() for s in x.select(flags).values() for use,t in e.whole(s) if use}
  if q.get('rateModel'):
   db=DATA/'缓存.sqlite'
   if db.is_file():
    try:
     with engine.sqlite3.connect(db) as con:pieces.difference_update(x[0] for x in con.execute('SELECT src FROM cache WHERE k=?',('api2:'+q.get('rateUrl','')+'|'+q['rateModel'],)))
    except engine.sqlite3.Error:pass
  length=sum(map(len,pieces))
  a=int(length*.5+1300*((len(pieces)+11)//12));b=int(length*.45+len(pieces)*12)
  return dict(inTok=a,outTok=b,msg=f'粗估输入 {a} Token，输出 {b} Token。实际以服务商为准')
 if op in ('preview','autoText'):
  picked={k:x.select(flags) for k,(x,_) in ms.items()}
  # Mods that are Chinese already can be done again from the English kept in the backup.
  former={k:{f:s for f,s in plus.originals(x).items() if f not in picked[k] and lib.eligible(s) and (flags[0] if f==('Name',) else flags[1] if f[-1]=='Description' else flags[2])} for k,(x,_) in ms.items()} if q.get('again') and op=='preview' else {}
  texts=[s for group in (picked,former) for x in group.values() for s in x.values()]
  values=translator(texts,q)
  rows=[]
  for k,fields in former.items():
   x=ms[k][0]
   for field,v in lib.dedup(x,{f:values.get(s,s) for f,s in fields.items() if values.get(s,s)!=s}).items():
    rows.append(dict(mod=k,name=x.name,hash=x.hash,key=list(field),kind=lib.label(field)+' · 重译',src=x.fields[field],original=fields[field],dst=v,old=v,selected=True))
  for k,(x,_) in ms.items():
   for field,v in lib.changes(x,flags,values).items():
    rows.append(dict(mod=k,name=x.name,hash=x.hash,key=list(field),kind=lib.label(field),src=x.fields[field],dst=v,old=v,selected=True))
  if op=='preview':return dict(rows=rows,msg=f'共 {len(rows)} 条译文。取消勾选可以跳过')
  q['rows']=rows
 if op in ('commit','restore','autoText'):
  changed=[];errors=[];corrections={}
  for k,(x,_) in ms.items():
   try:
    if op=='restore':ok=lib.restore(x)
    else:
     items=[r for r in q['rows'] if r['mod']==k and r['selected']]
     if not items:continue
     require(all(r['hash']==x.hash and x.fields[tuple(r['key'])]==r['src'] for r in items),'模组已变化，请重新预览')
     ok=lib.apply(x,{tuple(r['key']):r['dst'] for r in items})
     if ok:
      for r in items:
       if r['dst']!=r['old']:corrections[r.get('original') or r['src']]=r['dst']
    if ok:changed.append(k)
   except Exception as e:errors.append(str(e)[:95])
  if corrections:
   t=engine.init();lib.atom(t,encode({**read(t.read_bytes()),**corrections}))
  return dict(reload=changed,msg=f'文字已更新 {len(changed)} 个模组  '+'  '.join(errors[:3]),failed=bool(errors))
 raise ValueError('未识别的操作')
if __name__=='__main__':
 sys.stdin.reconfigure(encoding='utf-8-sig');sys.stdout.reconfigure(encoding='utf-8')
 try:
  init()
  q=json.loads(sys.stdin.readline())
  if q.get('op') in ('preview','autoText','note','install','names','probe','inspect'):prepare(q)
  result=dispatch(q)
  if hymt.NOTE:result['msg']=(hymt.NOTE+'  '+str(result.get('msg') or '')).strip()
  emit(**result)
 except Exception as e:
  msg=str(e)[:390]
  for field in ('secret','password'):
   val=globals().get('q',{}).get(field,'')
   if val:msg=msg.replace(val,'***')
  emit(error=msg or '操作失败，请检查文件和目录')

