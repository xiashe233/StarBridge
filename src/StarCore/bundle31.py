"""Safe two-stage archive discovery. Listing only until user chooses to inspect."""
from pathlib import Path
from contextlib import contextmanager
from dataclasses import dataclass
import os,sys,ctypes,hashlib,io,json,zipfile,stat,uuid,re,time,shutil,tempfile,subprocess
import hub,library
from hub import read,encode,safe,LIMIT
PACKS=('.pmp','.ttmp2')
BUNDLES=('.zip','.rar','.7z')
BAD=('.exe','.dll','.scr','.vbs','.ps1','.js','.lnk','.bat','.cmd','.com','.hta','.url','.msi','.reg','.sys','.cpl','.pif','.jar','.wsf','.vbe','.jse','.sct','.msix','.msp','.chm','.scf','.desktop')
class Unsafe(ValueError):pass
class Locked(ValueError):pass
class Unsupported(ValueError):pass
def check(ok,message):
 if not ok:raise Unsafe(message)
def stamp(path):
 s=path.stat();return f'{s.st_size}/{s.st_mtime_ns}/{s.st_ino}'
def signature(path):
 with path.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def clean(name):
 try:k=safe(name)
 except ValueError:raise Unsafe('发现不安全的压缩路径，不解压此文件')
 check(not k.casefold().endswith(BAD),'混有脚本、快捷方式或可执行文件，请只选择可信的独立模组包')
 return k
@dataclass
class Part:
 name:str
 size:int
 encrypted:bool
 chunks:object
 def dump(self,stream):
  n=0
  for buf in self.chunks():
   n+=len(buf)
   check(n<=self.size,'文件实际体积超出清单')
   stream.write(buf)
  check(n==self.size,'文件体积与清单不符')
 def read(self):
  stream=io.BytesIO();self.dump(stream);return stream.getvalue()
def checked(source):
 seen=set();total=0
 for e in source:
  e.name=clean(e.name)
  k=e.name.casefold()
  total+=e.size
  check(k not in seen,'包含重复路径，不能安全展开')
  seen.add(k)
  check(e.size>=0 and total<=LIMIT and len(seen)<=60000,'总大小超过 3 GB 或文件数超过 6 万')
  yield e
def kind(p):
 # The extension only says what the author meant. Penumbra goes by content, so do the same:
 # a .pmp may really be 7z or RAR.
 with p.open('rb') as f:head=f.read(8)
 if head[:4] in (b'PK\x03\x04',b'PK\x05\x06'):return '.zip'
 if head[:6]==b'7z\xbc\xaf\x27\x1c':return '.7z'
 if head[:6]==b'Rar!\x1a\x07':return '.rar'
 return ''
def normal(p,tmp,pwd='',report=None):
 """Return a real ZIP for a mod package, repacking 7z/RAR content into tmp."""
 if p.suffix.lower() not in PACKS or zipfile.is_zipfile(p):return p
 fmt=kind(p)
 if fmt not in ('.7z','.rar'):
  with p.open('rb') as f:head=f.read(256).lstrip().lower()
  if fmt=='.zip':raise Unsupported('文件不完整，可能没下载完。请重新下载。')
  if head.startswith((b'<!doc',b'<html')):raise Unsupported('下载到的是网页，不是模组包。请回到网站重新下载。')
  raise Unsupported('认不出这个文件的格式，可能已损坏。请重新下载。')
 out=tmp/(uuid.uuid4().hex+p.suffix.lower());done=0
 try:
  with zipfile.ZipFile(out,'x') as dest:
   for it in checked(win_parts(p,pwd)):
    if it.encrypted and not pwd:raise Locked('模组包有密码，请输入密码。')
    # A fixed date keeps the result identical every time, so its digest still identifies the package.
    with dest.open(zipfile.ZipInfo(it.name,(1980,1,1,0,0,0)),'w',force_zip64=True) as w:it.dump(w)
    done+=it.size;check(done<=LIMIT,'展开后超过 3 GB')
    if report:report(f'读取 {fmt[1:]} 格式的模组包   {done/1024**2:.0f} MB')
 except BaseException:
  out.unlink(missing_ok=True);raise
 return out
def zip_parts(p,password):
 with zipfile.ZipFile(p) as z:
  if password:z.setpassword(password.encode('utf8'))
  for info in z.infolist():
   if info.is_dir():continue
   check(not stat.S_ISLNK(info.external_attr>>16),'压缩包包含符号链接')
   def chunks(info=info):
    try:
     with z.open(info) as src:
      while b:=src.read(1024**2):yield b
    except (RuntimeError,NotImplementedError,zipfile.BadZipFile) as ex:
     if info.flag_bits&1:raise Locked('ZIP 密码有误，或加密格式不支持。请重试或手动解压。') from None
     raise Unsupported('ZIP 数据损坏或压缩方式不受支持') from ex
   label=info.filename if info.flag_bits&0x800 else hub.winname(info.filename)
   yield Part(label,info.file_size,bool(info.flag_bits&1),chunks)
def win_parts(p,password):
 # Windows 11 uses the same libarchive component as Explorer. Read entries
 # into private flat files only. No shell invocation or archive-defined paths.
 import ctypes as c
 dll=Path(os.environ['SystemRoot'])/'System32'/'archiveint.dll'
 V,W,I,L,B,S=c.c_void_p,c.c_wchar_p,c.c_int,c.c_int64,c.c_char_p,c.c_size_t
 try:
  lib=c.CDLL(str(dll))
  def fn(name,result,*args):
   obj=getattr(lib,'archive_'+name);obj.argtypes=args;obj.restype=result;return obj
  new=fn('read_new',V)
  # Stored RAR/7z members may themselves end in ZIP signatures. Letting
  # libarchive auto-detect ZIP here can skip directly to an inner PMP.
  formats={'.rar':('rar','rar5'),'.7z':('7zip',),'.zip':('zip',)}[kind(p) or p.suffix.lower()]
  support=[fn('read_support_format_'+name,I,V) for name in formats]
  openfile=fn('read_open_filename_w',I,V,W,S);next_item=fn('read_next_header',I,V,c.POINTER(V))
  name=fn('entry_pathname_w',W,V);size=fn('entry_size',L,V);typ=fn('entry_filetype',c.c_uint,V)
  symlink=fn('entry_symlink_w',W,V);hardlink=fn('entry_hardlink_w',W,V)
  read_data=fn('read_data',c.c_ssize_t,V,V,S);release=fn('read_free',I,V)
  encrypted=fn('entry_is_encrypted',I,V);addpass=fn('read_add_passphrase',I,V,B)
  err=fn('error_string',B,V)
 except (OSError,AttributeError):
  yield from tar_parts(p);return
 a=new();entry=V()
 if not a:raise Unsupported('无法启动系统解压组件')
 def raise_issue():
  e=(err(a) or b'').lower()
  if password or any(t in e for t in (b'passphrase',b'encrypt',b'password')):
   raise Locked('此压缩包可能需要密码，或系统不支持它的加密方式。可改用手动解压。')
  raise Unsupported('系统不支持该压缩格式，或文件已损坏。可手动解压独立包。')
 try:
  for enable in support:enable(a)
  if password:addpass(a,password.encode('utf8'))
  if openfile(a,str(p),65536)!=0:raise_issue()
  while True:
   ret=next_item(a,c.byref(entry))
   if ret==1:break
   if ret!=0:raise_issue()
   if typ(entry)==stat.S_IFDIR:continue
   check(typ(entry)==stat.S_IFREG and not symlink(entry) and not hardlink(entry),'压缩包包含链接或特殊文件')
   def chunks():
    buffer=c.create_string_buffer(1024**2)
    while True:
     n=read_data(a,buffer,len(buffer))
     if n<0:raise_issue()
     if not n:break
     yield buffer.raw[:n]
   label=name(entry)
   check(bool(label),'文件名无法读取，请手动检查压缩包')
   if (kind(p) or p.suffix.lower())=='.zip':label=hub.winname(label,'cp1252')
   yield Part(label,size(entry),bool(encrypted(entry)),chunks)
 finally:release(a)
def tar_parts(p):
 # Fallback for older Windows releases without archiveint. bsdtar -xO
 # emits bytes to stdout only. Do not pass user paths as shell commands.
 exe=Path(os.environ['SystemRoot'])/'System32'/'tar.exe'
 if not exe.exists():raise Unsupported('系统缺少解压组件，请手动解压')
 import threading
 def blocks(args,limit,seconds):
  with subprocess.Popen([str(exe),*args],stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,creationflags=0x08000000) as proc:
   timeout=threading.Timer(seconds,proc.kill);timeout.start()
   try:
    n=0
    while chunk:=proc.stdout.read(1024*1024):
     n+=len(chunk);check(n<=limit,'内层文件超过上限');yield chunk
    if proc.wait():raise Unsupported('系统 tar 无法读取压缩包，请手动解压')
   finally:
    timeout.cancel()
    if proc.poll() is None:proc.kill()
 raw=b''.join(blocks(['-tf',str(p)],12*1024**2,30))
 try:names=raw.decode('utf-8').splitlines()
 except UnicodeError:names=raw.decode('mbcs').splitlines()
 class TarPart(Part):
  def dump(self,out):
   n=0
   check(not self.name.startswith('-') and not any(c in self.name for c in '*?[]'),'系统 tar 不支持此文件名，请手动解压')
   for chunk in blocks(['-xOf',str(p),'--',self.name],LIMIT,90):n+=len(chunk);out.write(chunk)
   self.size=n
 for n in names:
  if not n.endswith('/'):yield TarPart(n,0,False,None)
def parts(p,pwd=''):
 if (kind(p) or p.suffix.lower())=='.zip':
  with zipfile.ZipFile(p) as z:
   use_win=bool(pwd) and any(x.compress_type==99 for x in z.infolist())
  source=win_parts(p,pwd) if use_win else zip_parts(p,pwd)
 else:source=win_parts(p,pwd)
 yield from checked(source)
def describe(p):
 listing=[];names=[];sets=[];nested=False;protected=False
 try:
  for item in parts(p):
   if len(listing)<20:listing.append(item.name)
   s=item.name.casefold();protected|=item.encrypted
   if s.endswith(PACKS):names.append(item.name)
   if s.endswith(BUNDLES):nested=True
   if s.split('/')[-1]=='meta.json':sets.append(item.name.rpartition('/')[0] or p.name)
  names.extend(sets)
  check(len(names)<=48,'候选包超过 48 个，请分批处理')
  if protected:k,m='encrypted','这是加密压缩包，请输入密码再确认检查。'
  elif nested:k,m='nested','含嵌套压缩包，确认后将在临时目录中检查。'
  elif len(names)>1:k,m='multi',f'发现 {len(names)} 份候选模组。解压并翻译文件名后，可逐项选择。'
  elif names:k,m='single','发现一份候选模组。确认后在临时目录中检查。'
  else:k,m='unknown','没有找到常见模组文件名。可检查内层数据，或跳过该压缩包。'
 except Locked as e:k,m='encrypted',str(e)
 except Unsafe as e:k,m='unsafe',str(e)
 except Exception:k,m='unknown','无法列出此压缩包，可能已损坏或加密。可尝试输入密码或手动处理。'
 return dict(stage='probe',kind=k,review=True,entries=listing,names=names[:48],msg=m,file=str(p),tag=stamp(p))
def leaf_password(p,pwd,tmp,report=None):
 if p.suffix.lower() not in PACKS:return p
 p=normal(p,tmp,pwd,report)
 with zipfile.ZipFile(p) as z:
  if not any(it.flag_bits&1 for it in z.infolist()):return p
  if not pwd:raise Locked('模组内部有加密文件，请输入密码。')
  z.setpassword(pwd.encode('utf8'))
  out=tmp/(uuid.uuid4().hex+p.suffix.lower())
  try:
   with zipfile.ZipFile(out,'x') as dest:
    for it in hub.entries(z).values():
     with z.open(it) as r,dest.open(it.filename,'w',force_zip64=True) as w:shutil.copyfileobj(r,w,1024**2)
  except (RuntimeError,NotImplementedError,zipfile.BadZipFile):raise Locked('密码不正确或加密格式不受支持。') from None
  return out
def extract(p,tmp,pwd,report,previews):
 # A temporary directory contains numbered packages only. The source ZIP
 # is neither modified nor passed to an executable association.
 found=[];notes='';pic='';expanded=0;count=0;listing=[];unknown=0
 def path(ext):return tmp/(uuid.uuid4().hex+ext)
 def add(label,f):
  check(len(found)<48,'最多选择 48 份候选模组')
  try:f=leaf_password(f,pwd,tmp,report)
  except Unsupported:return
  with zipfile.ZipFile(f) as z:
   manifest=hub.entries(z)
   if f.suffix.lower()=='.ttmp2':
    if not any(k.endswith('.mpl') for k in manifest):return
   else:
    mi=[it for k,it in manifest.items() if k.split('/')[-1]=='meta.json']
    if len(mi)!=1:return
    try:m=read(z.read(mi[0]))
    except (UnicodeError,ValueError):return
    if not isinstance(m,dict) or not m.get('Name') or m.get('FileVersion') not in (1,2,3,4):return
  found.append((label,f))
 def scan(zp,label,depth):
  nonlocal notes,pic,expanded,count,unknown
  count+=1;check(count<=24,'内层压缩包超过 24 个')
  # A naked Penumbra folder can appear by itself or next to other mods.
  # Group only explicitly identified roots, and never write untrusted paths.
  meta=[];direct=False
  for it in parts(zp,pwd):
   k=it.name.casefold()
   if k.split('/')[-1]=='meta.json':meta.append(it.name[:-9])
   if k.endswith('.mpl'):direct=True
   check(len(meta)<=48,'模组目录超过 48 个')
  if len(meta)==1 and not direct and zipfile.is_zipfile(zp):
   with zipfile.ZipFile(zp) as z:
    if not any(x.flag_bits&1 or x.filename.lower().endswith(PACKS+BUNDLES) for x in z.infolist()):
     add(label or p.name,zp);return
  groups={r:path('.pmp') for r in meta}
  if not groups and direct:groups={'':path('.ttmp2')}
  writers={}
  try:
   for it in parts(zp,pwd):
    k=it.name.casefold();ext=Path(k).suffix
    if len(listing)<20:listing.append(it.name)
    if it.encrypted and not pwd:raise Locked('压缩包需要密码，请填写后重试。')
    name=(label+' / ' if label else '')+it.name
    target=next((r for r in sorted(groups,key=len,reverse=True) if k.startswith(r.casefold())),None)
    known=ext in PACKS+BUNDLES
    if target is not None and not known:
     if target not in writers:writers[target]=zipfile.ZipFile(groups[target],'x')
     expanded+=it.size;check(expanded<=LIMIT,'内层展开数据超过 3 GB')
     with writers[target].open(it.name[len(target):],'w',force_zip64=True) as dst:it.dump(dst)
     continue
    if it.chunks and not pic and k.endswith(('.jpg','.jpeg','.png','.webp')) and 0<it.size<=12*1024**2:
     try:pic=previews(io.BytesIO(it.read()),str(p)+stamp(p)+k)
     except Locked:raise
     except Exception:pass
     continue
    if it.chunks and not notes and k.endswith('.txt') and 0<it.size<128000 and re.search('readme|read me|说明|必读',k):
     notes=it.read().decode('utf-8-sig',errors='replace')[:1800];continue
    if not known:
     # An extensionless/download-suffixed package may still carry valid ZIP metadata.
     if ext not in ('','.bin','.dat','.download','.pack','.mod') or unknown>=16 or depth>=2:continue
     unknown+=1
    if ext in BUNDLES and depth>=2:continue
    check(expanded+it.size<=LIMIT,'内层展开数据超过 3 GB')
    f=path(ext if known else '.zip')
    report('正在解压候选模组  '+it.name[:62])
    with f.open('xb') as dst:it.dump(dst)
    expanded+=f.stat().st_size;check(expanded<=LIMIT,'内层展开数据超过 3 GB')
    if ext in PACKS:add(name,f)
    elif known or zipfile.is_zipfile(f):scan(f,name,depth+1)
  finally:
   for z in writers.values():z.close()
  for prefix,f in groups.items():
   if f.exists():add((label+' / ' if label else '')+(prefix.rstrip('/') or zp.name if depth==0 else prefix.rstrip('/') or '模组目录'),f)
 scan(p,'',0)
 return found,pic,notes,listing
class Shelf:
 # Directory lifetime is explicit to support multiple one-shot workers.
 def __init__(self,data):
  self.root=data/'临时包'
  check(not library.linked(self.root),'缓存目录不可为链接')
  self.root.mkdir(parents=True,exist_ok=True)
  for slot in self.root.iterdir():
   try:
    if self.slot(slot) and time.time()-slot.stat().st_mtime>6*3600:self.drop(slot.name)
   except OSError:pass
 def slot(self,f):
  return bool(re.fullmatch('[a-f0-9]{32}',f.name) and f.parent==self.root and f.is_dir() and not library.linked(f))
 def drop(self,key):
  if not isinstance(key,str) or not re.fullmatch('[a-f0-9]{32}',key):return
  slot=self.root/key
  if not self.slot(slot):return
  # Only remove specific disposable files created by this engine.
  for f in slot.iterdir():
   if re.fullmatch(r'(?:[a-f0-9]{32}\.(?:pmp|ttmp2|rar|zip|7z)|index\.json)',f.name) and not library.linked(f) and f.is_file():
    f.unlink(missing_ok=True)
  try:slot.rmdir()
  except OSError:pass
 def new(self):
  p=self.root/uuid.uuid4().hex;p.mkdir();return p
 def save(self,tmp,p,tag,files,info):
  check(self.slot(tmp) and stamp(p)==tag,'压缩包已变更，请重新检查')
  if not all(f.parent==tmp for _,f in files):return ''
  records=[]
  for display,f in files:
   records.append([display,f.name,signature(f)])
  for f in tmp.iterdir():
   if f.is_file() and f.name not in {row[1] for row in records}:f.unlink(missing_ok=True)
  library.atom(tmp/'index.json',encode(dict(src=str(p),tag=tag,files=records,info=info)))
  return tmp.name
 def get(self,key,p,tag):
  if not key:return None
  check(isinstance(key,str) and re.fullmatch('[a-f0-9]{32}',key),'无效的临时包标识')
  tmp=self.root/key
  if not self.slot(tmp):return None
  index=tmp/'index.json'
  check(index.is_file() and not library.linked(index) and index.stat().st_size<2*1024**2,'无效的临时清单')
  cache=read(index.read_bytes())
  check(cache['src']==str(p) and cache['tag']==tag,'文件已更新，请重新解压')
  files=[]
  for display,name,digest in cache['files']:
   check(re.fullmatch(r'[a-f0-9]{32}\.(?:pmp|ttmp2|zip)',name),'无效的文件名')
   f=tmp/name
   check(not library.linked(f) and f.is_file() and f.stat().st_nlink==1 and signature(f)==digest,'临时包已更改，请重新解压')
   files.append((display,f))
  return files,cache['info']

