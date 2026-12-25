import re,json,collections,os,struct,shutil,uuid,zipfile,hashlib,base64,io,tempfile,ipaddress,socket,urllib.parse,urllib.request
from pathlib import Path
from PIL import Image,ImageOps
import hub,library,engine,swap
from hub import safe,read,encode,maps,verify,ident,stamp,linked
HAIRS=read((engine.RES/'hair.json').read_bytes())
def hairs(m):
 return sorted({x[1] for obj in maps(m) for k in (obj.get('Files') or {}) if (x:=re.match(r'chara/human/c\d{4}/obj/hair/(h\d{4})/model/.*\.mdl$',k))})
def hairtargets(m,old):
 races={k.split('/')[2] for obj in maps(m) for k in (obj.get('Files') or {}) if k.startswith('chara/human/') and '/obj/hair/'+old+'/model/' in k}
 if not races:return []
 return sorted(set.intersection(*(set(HAIRS.get(r,{})) for r in races))-{old})
def hair(src,dst,old,new):
 m=read((src/'meta.json').read_bytes());verify(m,src)
 if new not in hairtargets(m,old) or new in hairs(m):raise ValueError('目标编号不匹配，或此模组已含该编号')
 if any(o.get('FileSwaps') or o.get('Manipulations') for o in maps(m)):raise ValueError('含元数据或资源交换，请使用简单发型包')
 for p in src.rglob('*'):
  if linked(p):raise ValueError('不支持链接')
  if p.is_file() and p.name not in ('meta.json','heliosphere.json','.star-install'):
   t=dst/p.relative_to(src);t.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,t)
 materials={};need={}
 for o in maps(m):
  files=o.get('Files') or {}
  for k,v in list(files.items()):
   if '/obj/hair/'+old+'/' not in k:continue
   if k.endswith('.mtrl'):materials.setdefault(k.rsplit('/',1)[1],[]).append((files,k,v))
   if not k.endswith('.mdl'):continue
   rc=k.split('/')[2];alias=HAIRS[rc][new]
   b=(dst/safe(v)).read_bytes();p=68+struct.unpack_from('<I',b,4)[0];end=p+8+struct.unpack_from('<I',b,p+4)[0]
   if end>len(b):raise ValueError('模型字符串表损坏')
   def patch(a):
    s=a[0].decode();name='mt_'+alias+new+s[13:]
    source='chara/human/'+s[3:8]+'/obj/hair/'+old+'/material/v0001/'+s
    target='chara/human/'+alias+'/obj/hair/'+new+'/material/v0001/'+name
    need.setdefault(s,set()).add((target,source))
    return name.encode()
   blob,n=re.subn(rb'mt_c\d{4}'+old.encode()+rb'_[^\x00/]+?\.mtrl',patch,b[p:end])
   if n==0 or len(blob)!=end-p:raise ValueError('未找到可转换的材质引用')
   nk=k.replace(old,new)
   if nk in files:raise ValueError('目标模型冲突')
   files[nk]=swap.duplicate(dst,v,b[:p]+blob+b[end:]);del files[k]
 for s,refs in need.items():
  for target,source in refs:
   if s in materials:
    for files,k,v in materials[s]:files[target]=v
   else:m.setdefault('DefaultData',{}).setdefault('FileSwaps',{})[target]=source
  for files,k,v in materials.get(s,[]):files.pop(k,None)
 m.update(Name=m['Name']+' → 发型 '+new[1:],Identifier=ident(),LastWrite=stamp())
 for g in m.get('Groups',[]):
  g['Id']=ident()
  for o in g.get('Options',[]):o['Id']=ident()
 verify(m,dst);return m
def resources(m):
 return {k.lower() for o in maps(m) for f in ('Files','FileSwaps') for k in o.get(f) or {}}
def info(m):
 ks=resources(m);c='其他'
 for key,name in [('/hair/','发型'),('/emote/','动作'),('/equipment/','服装'),('/accessory/','饰品'),('/weapon/','武器'),('/face/','妆容'),('vfx/','特效'),('/body/','体型')]:
  if any(key in k for k in ks):c=name;break
 text=' '.join([m.get('Name') or '',m.get('Description') or '']+[g.get('Name','') for g in m.get('Groups') or []])
 body=[s for s in ['Bibo','YAB','TBSE','Lithe','LavaBod','Rue','Gen3'] if re.search(r'\b'+s+r'\b',text,re.I)]
 races=sorted({int(x[1])//100 for k in ks if k.endswith('.mdl') for x in re.finditer(r'(?:/|_)c(\d{4})',k)})
 labels=['中原','高地','精灵','猫魅','鲁加','拉拉菲尔','敖龙','硌狮','维埃拉']
 return c,body,[labels[(r-1)//2]+('男' if r%2 else '女') for r in races if 1<=r<=18]
WEAR=re.compile(r'chara/(?:equipment/e|accessory/a)(\d{4})/.*[ea]\d{4}_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)[_.]')
ITEMS=collections.defaultdict(list)
for _,_slot,_set,_,_mat,_item in swap.GEAR:ITEMS[_slot,int(_set[1:])].append((_mat,_item))
def wear(m):
 # What to put on to see this mod: [slot, model number, best matching items].
 # Models that cover the most slots come first, so a full outfit stays together.
 found={}
 for k in resources(m):
  a=WEAR.match(k)
  if not a:continue
  mats=found.setdefault((a[2],int(a[1])),set())
  v=re.search(r'/material/v(\d{4})/|/texture/v(\d{2})_',k)
  if v:mats.add(int(v[1] or v[2]))
 size=collections.Counter(n for _,n in found)
 rows=sorted(found.items(),key=lambda x:(-size[x[0][1]],x[0][1],list(SLOT_ORDER).index(x[0][0])))
 return [[slot,n,[i for mat,i in ITEMS.get((slot,n),()) if mat in mats][:8]] for (slot,n),mats in rows[:60]]
SLOT_ORDER=('met','top','glv','dwn','sho','ear','nek','wrs','rir','ril')
def thumbnail(p):
 with Image.open(p) as im:
  if im.width*im.height>32000000:raise ValueError('图片过大')
  im.thumbnail((630,480))
  stream=io.BytesIO();ImageOps.exif_transpose(im).convert('RGB').save(stream,format='JPEG',quality=86)
  return 'data:image/jpeg;base64,'+base64.b64encode(stream.getvalue()).decode()
def cover(root,m):
 for name in [m.get('Image'),'preview.png','cover.png','thumbnail.png','preview.jpg','cover.jpg','images/_MetaImage.png']:
  if not name:continue
  try:
   p=root/safe(name)
   if p.is_file() and p.resolve().is_relative_to(root.resolve()):return p
  except Exception:continue
def health(mods,report,stop):
 bypath=collections.defaultdict(set);errors=[];rev=[];seen={};dup=[];size=0
 for i,(k,(md,m)) in enumerate(mods.items()):
  report(f'检查资源   {i+1} / {len(mods)}');engine.guard(stop)
  for path in resources(m):bypath[path].add(k)
  base=md.p.parent
  for rel in {v for o in maps(m) for v in (o.get('Files') or {}).values()}:
   try:
    p=base/safe(rel)
    if not p.is_file() or not p.resolve().is_relative_to(base.resolve()):raise ValueError()
    n=p.stat().st_size
    if p.suffix.lower()=='.mdl':
     with p.open('rb') as f:
      if f.read(1)==b'\x05':rev.append([k,rel])
    if n>=1024*64:
     with p.open('rb') as f:
      sig=(n,f.read(512))
      if sig in seen:
       prior,a,d=seen[sig]
       if not d:
        with prior.open('rb') as g:d=hashlib.file_digest(g,'sha256').digest()
        seen[sig]=prior,a,d
       f.seek(0)
       if p!=prior and hashlib.file_digest(f,'sha256').digest()==d:
        dup.append([k,a,rel]);size+=n
      else:seen[sig]=(p,k,None)
   except (OSError,ValueError):errors.append([k,rel])
 conflicts=[[p,sorted(a)] for p,a in bypath.items() if len(a)>1]
 return dict(conflicts=conflicts[:500],total=len(conflicts),missing=errors,legacy=rev,dupes=dup[:500],num=len(dup),bytes=size)
def pack(ms,out,group=-1):
 if out.exists():raise ValueError('请选择一个新的文件名')
 if len(ms)>1 and any(resources(a)&resources(b) for i,(_,a) in enumerate(ms) for _,b in ms[i+1:]):raise ValueError('存在相同资源路径，不能直接合并')
 outm=None;files={}
 for i,(md,original) in enumerate(ms):
  base=md.p.parent
  if out.resolve().is_relative_to(base.resolve()):raise ValueError('导出到模组目录之外')
  if library.current(md.p)!=md.hash:raise ValueError('模组已变动，请刷新')
  m=read(encode(original));groups=m.get('Groups') or []
  if group>=0:
   m['Groups']=[groups[group]];m['Name']+=' · '+groups[group]['Name'];m.pop('PageNames',None)
  if len(ms)>1 and (any(o.get('Manipulations') or o.get('FileSwaps') for o in maps(m)) or m.get('PageNames')):raise ValueError('合并仅支持无元数据、无文件交换和自定义页签的独立包')
  def ref(v):
   path=base/safe(v)
   if not path.is_file() or not path.resolve().is_relative_to(base.resolve()):raise ValueError('找不到资源 '+v)
   key=(f'part{i}/' if len(ms)>1 else '')+safe(v)
   files[key]=path;return key.replace('/','\\')
  for o in [m]+(m.get('Groups') or [])+list(maps(m)):
   if o.get('Image'):o['Image']=ref(o['Image'])
   if o.get('Files'):o['Files']={k:ref(v) for k,v in o['Files'].items()}
  if not outm:outm=m
  else:
   outm.setdefault('DefaultData',{}).setdefault('Files',{}).update((m.get('DefaultData') or {}).get('Files',{}))
   outm.setdefault('Groups',[]).extend(m.get('Groups') or [])
 if len(ms)>1:
  outm.update(Name=out.stem,Author=' + '.join(str(m.get('Author') or '') for _,m in ms))
  names=[g['Name'].casefold() for g in outm.get('Groups',[])]
  if len(names)!=len(set(names)):raise ValueError('分组同名，无法合并')
 if group>=0 or len(ms)>1:
  outm.update(Identifier=ident(),LastWrite=stamp())
  for g in outm.get('Groups') or []:
   g['Id']=ident()
   for o in g.get('Options') or []:o['Id']=ident()
 with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
  f=Path(tmp)/'export.pmp'
  with zipfile.ZipFile(f,'x',zipfile.ZIP_DEFLATED,compresslevel=2) as z:
   z.writestr('meta.json',encode(outm))
   for name,p in files.items():z.write(p,name)
  f.rename(out)
 return out.name
def fetch(url,folder,stop,report):
 class Redirect(urllib.request.HTTPRedirectHandler):
  def redirect_request(self,req,fp,code,msg,headers,newurl):
   validate(newurl)
   return super().redirect_request(req,fp,code,msg,headers,newurl)
 def validate(s):
  u=urllib.parse.urlsplit(s)
  if u.scheme!='https' or not u.hostname or u.username or u.password or u.port not in (None,443) or any(not ipaddress.ip_address(i[4][0]).is_global for i in socket.getaddrinfo(u.hostname,443)):raise ValueError('请使用公开 HTTPS 文件直链')
 validate(url)
 with urllib.request.build_opener(Redirect()).open(url,timeout=35) as r:
  name=hub.shortfile(r.headers.get_filename() or urllib.parse.unquote(urllib.parse.urlsplit(r.url).path.rsplit('/',1)[-1]))
  if not name.lower().endswith(('.pmp','.ttmp2','.zip')):raise ValueError('未识别为模组文件直链。登录或购买页面请用浏览器。')
  dest=folder/name
  if dest.exists():raise ValueError('文件已存在')
  with tempfile.TemporaryDirectory(dir=folder) as tmp:
   path=Path(tmp)/'download'
   with path.open('xb') as f:
    while buf:=r.read(1024**2):
     engine.guard(stop);f.write(buf);report(f'已下载 {f.tell()/1024**2:.1f} MB')
     if f.tell()>hub.LIMIT:raise ValueError('文件超过 3GB')
   with zipfile.ZipFile(path) as z:hub.entries(z)
   path.rename(dest)
  return name

