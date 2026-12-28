"""Local 1.3 scans. All actions on stored directories require revalidation."""
import re, hashlib, json, time, datetime, colorsys, shutil
from collections import defaultdict, Counter
from pathlib import Path
import manager12 as mgr, library as lib, hub, artisan as art, swap, wardrobe11 as ward
from manager12 import need
from PIL import Image

words={'短裙':r'\b(?:mini[ -]?skirt|short skirt)\b|短裙','裙子':r'skirt|dress|裙','长裙':r'maxi|long (?:dress|skirt)|长裙','连衣裙':r'dress|连衣裙','哥特':r'gothic|goth\b|哥特','日常':r'casual|日常','泳装':r'swim|bikini|泳装','礼服':r'gown|礼服','可爱':r'cute|kawaii|可爱','制服':r'uniform|制服','黑色':r'\bblack\b|黑色','白色':r'\bwhite\b|白色','红色':r'\bred\b|红色','蓝色':r'\bblue\b|蓝色','粉色':r'\bpink\b|粉色'}
def labels(m):
 text=' '.join(str(s or '') for s in (m.get('Name'),m.get('Description'),m.get('ModTags'),m.get('Tags')))[:4096]
 return ' '.join(k for k,v in words.items() if re.search(v,text,re.I))
def colors(pic):
 if not pic or lib.linked(Path(pic)):return []
 with Image.open(pic) as im:
  need(im.width*im.height<=32000000,'图片过大')
  im.thumbnail((64,64));w,h=im.size
  img=im.convert('RGBA').crop((w//4,h//5,w-w//4,h-h//5))
  samples=Counter()
  for r,g,b,a in img.getdata():
   if a<128:continue
   hue,s,v=colorsys.rgb_to_hsv(r/255,g/255,b/255)
   shade='黑' if v<.23 else ('白' if v>.86 else '灰') if s<.16 else ('红','橙','黄','绿','青','蓝','紫','粉','红')[sum(hue*360>n for n in (15,43,68,157,192,252,294,345))]
   samples[shade+'色']+=1
  return [k for k,n in samples.most_common(2) if n>=samples.total()*.18]
def originals(md):
 try:
  state=lib.latest(md.p);digest=state['original']
  if state['after']!=md.hash or not re.fullmatch('[0-9a-f]{64}',digest):return {}
  raw=(lib.ticket(md.p)/(digest+'.bak')).read_bytes()
  if lib.digest(raw)!=digest:return {}
  return {k:s for k,(_,_,s) in lib.slots(raw.decode('utf-8-sig')).items() if k in md.fields and s and s!=md.fields[k]}
 except Exception:return {}
def translations(md,k):
 return [dict(mod=k,name=md.name,hash=md.hash,key=list(field),kind=lib.label(field),src=md.fields[field],original=s,dst=md.fields[field],old=md.fields[field],selected=True) for field,s in originals(md).items()]

def dependencies(mods,enabled):
 providers=defaultdict(list);wanted=[]
 tests={'Bibo+':r'\bbibo(?:\+|\b)','TBSE':r'\btbse\b','Gen3':r'\bgen ?3\b','YAB':r'\byab\b','IVCS':r'\bivcs\b','YAS':r'\byas\b'}
 for k,(md,m) in mods:
  name=m['Name'];text=name+' '+str(m.get('Description') or '')[:4096]
  paths='\n'.join(art.resources(m))
  base='/body/' in paths or '.sklb' in paths or '.skp' in paths
  if base or re.search(r'body base|skeleton|体型本体|骨骼本体',name,re.I):
   for tag,pat in tests.items():
    if re.search(pat,name+' '+paths,re.I):providers[tag].append(k)
  if not base:
   for tag,pat in tests.items():
    if re.search(pat,text,re.I):wanted.append((k,tag,'标题或作者说明'))
   if 'bibo' in paths and not re.search(tests['Bibo+'],text,re.I):wanted.append((k,'Bibo+','资源路径'))
  for line in text.splitlines():
   hit=re.search(r'(?:requires?[: ]+|依赖[:： ]+|前置[:： ]+)(.{2,70})',line,re.I)
   if hit and not any(re.search(v,hit[1],re.I) for v in tests.values()):wanted.append((k,hit[1].strip(),'请核对作者要求'))
 rows=[]
 for k,tag,why in wanted:
  keys=[x for x in providers[tag] if x!=k]
  status='可能已启用' if any(x in enabled for x in keys) else '疑似未启用' if keys else '未识别到本体'
  rows.append(dict(key=k,tag=tag,why=why,status=status,providers=keys))
 rows.sort(key=lambda r:r['status']=='可能已启用')
 return dict(rows=rows,msg=f'识别到 {len(rows)} 条前置线索，含可选体型及不同版本，请以作者要求为准。')

def recognize(q,mods):
 states=q['states'];matches=defaultdict(list);result=defaultdict(set);uncertain=set()
 wearing={ward.item_keys.get(x) for x in q['items']};wearing.discard(None)
 for k,(md,m) in mods:
  if k not in states:continue
  refs,skipped=mgr.resources(m,states[k]['options'])
  for p in refs:
   hit=re.search(r'/equipment/(e\d{4})/.*?_(met|top|glv|dwn|sho)(?:[._/]|$)',p)
   if hit and hit[2]+':'+hit[1] in wearing:
    race=re.search(r'/model/c(\d{4})',p)
    if race and q.get('race') and race[1]!=q['race']:continue
    matches[p].append((k,ward.SLOTS[hit[2]]))
   if '/accessory/' in p or '/equipment/' in p and not hit:
    for part in q.get('ipc',{}).get(k,[]):
     if (part in ('耳饰','项链','手镯','左戒指','右戒指'))==('/accessory/' in p):
      slot=next((s for s,n in ward.SLOTS.items() if '_'+s in p and n==part),None)
      if slot or '戒指' in part and ('_rir' in p or '_ril' in p):matches[p].append((k,part))
 for p,hits in matches.items():
  top=max(states[k]['priority'] for k,_ in hits)
  best=[(k,s) for k,s in hits if states[k]['priority']==top]
  for k,s in best:
   result[k].add(s)
   if len(best)>1 or states[k].get('temp'):uncertain.add(k)
 observed={name for values in matches.values() for name,_ in values}
 for k,parts in q.get('ipc',{}).items():
  if k not in result and k in states and k not in observed:
   result[k].update(parts);uncertain.add(k)
 rows=[dict(key=k,parts=' / '.join(sorted(v)),check=k not in uncertain) for k,v in result.items()]
 return dict(matches=rows,msg=f'找到 {len(rows)} 件候选，已勾选 {len(result)-len(uncertain)} 件。并列、临时或仅装备命中请手动核对。')

def occupied(mods):
 used=defaultdict(set)
 for k,(_,m) in mods:
  for p in art.resources(m):
   e=re.search(r'/(?:equipment|accessory)/([ea]\d{4})/.*?_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)(?:[._/]|$)',p)
   if e:used[e[2]+':'+e[1]].add(k)
   elif '/emote/' in p:
    step=re.search(r'/emote/([^/.]+)\.(?:pap|tmb)$',p)
    if step:used['dance:'+re.sub(r'_(?:loop|start|end)$','',step[1])].add(k)
 return used
def recommendations(src,opts,used):
 seen={};dest=[];kind=src.split(':')[0];everything='\n'.join(v[0] for _,v in opts)
 def rank(name):
  # A name that finds only itself in the item search beats a short piece of many names.
  return (name.startswith('皇帝的新'),everything.count(name),len(name))
 for text,v in opts:
  tag=kind+':'+v[2]
  if tag in used:continue
  row=dict(name=text,lock=v[3] if kind=='dance' else 0)
  if kind=='dance':
   if tag not in seen:seen[tag]=((),row)
  else:
   score=rank(v[0])
   if tag not in seen or score<seen[tag][0]:seen[tag]=(score,row)
 dest=[row for score,row in (seen.values() if kind=='dance' else sorted(seen.values(),key=lambda x:x[0]))]
 return dict(free=dest,occupied=len(used.get(src,[])))
def validate_target(src,dest,mods):
 need(src.split(':')[0]+':'+dest[2] not in occupied(mods),'目标已占用，请重新识别')

def inventory(p):
 # Never follow links, including junctions. Incomplete trees cannot be moved.
 pending=[p]
 while pending:
  here=pending.pop()
  need(not lib.linked(here),'链接目录')
  for f in here.iterdir():
   need(not lib.linked(f),'发现链接')
   if f.is_dir():pending.append(f)
   elif f.is_file():yield f
def space(root,mods,report,data):
 allrows=[];extra=[];textures=defaultdict(list);skip=0
 for k,(md,m) in mods:
  report('检查占用  '+k[:50])
  d=root/k
  refs={str(v).replace('\\','/').casefold() for o in hub.maps(m) for v in (o.get('Files') or {}).values()}
  try:
   total=0;spare=[]
   for f in inventory(d):
    rel=f.relative_to(d).as_posix();n=f.stat().st_size;total+=n
    if f.suffix.lower()=='.tex' and n:textures[n].append((k,rel,f))
    if f.suffix.lower() in ('.tex','.mdl','.mtrl','.pap','.tmb','.tmp','.bak') and rel.casefold() not in refs:spare.append(dict(key=k,path=rel,size=n))
   allrows.append(dict(key=k,size=total,hash=md.hash))
   extra.extend(spare)
  except Exception:skip+=1
 dup=[]
 for n,files in textures.items():
  if len(files)<2:continue
  by=defaultdict(list)
  for k,r,f in files:
   report('核对同大小贴图 '+k[:40])
   try:
    if lib.linked(f) or not f.resolve().is_relative_to((root/k).resolve()):continue
    with f.open('rb') as s:digest=hashlib.file_digest(s,'sha256').digest()
    by[digest].append(dict(key=k,path=r))
   except OSError:skip+=1
  for rows in by.values():
   if len(rows)>1:dup.append(dict(items=rows,size=n*(len(rows)-1)))
 backup=0
 for folder in [mgr.store(root),data/'模组备份',data/'撤销安装',data/'备份']:
  try:
   if folder.is_dir():backup+=sum(f.stat().st_size for f in inventory(folder))
  except Exception:skip+=1
 def order(rows):return sorted(rows,key=lambda row:-row['size'])
 return dict(rows=order(allrows),spare=order(extra),textures=order(dup),total=sum(x['size'] for x in allrows),backup=backup,possible=sum(x['size'] for x in dup),msg=f'已统计 {len(allrows)} 个可读模组，跳过 {skip} 处异常。')
def trash(q,root):
 k=mgr.namepart(q['key']);p=root/k
 mgr.clean_dir(p)
 need(lib.current(p/'meta.json')==q['hash'],'配置已改变，请重新扫描')
 _,token,size=mgr.fingerprint(p)
 need(size+(p/'meta.json').stat().st_size==q['size'],'目录大小已变化，请重新扫描')
 box=mgr.switch(root,k,token,None,'回收站')
 return dict(parked=k,box=box.name,refresh=True,msg='已移入星匣回收站，若列表未更新请重扫 Penumbra')
def bins(root):
 rows=mgr.vault(root)['vault'];out=[]
 for r in rows:
  if r['kind'] not in ('回收站','重复移出'):continue
  box=mgr.store(root)/r['id']
  try:
   r['age']=(datetime.datetime.now(datetime.timezone.utc)-datetime.datetime.fromisoformat(r['time'])).days
   r['size']=sum(f.stat().st_size for f in inventory(box))
   r['record']=lib.current(box/'record.json')
   out.append(r)
  except Exception:continue
 return dict(rows=out,msg=f'共 {len(out)} 份可还原的回收项目')
def purge(q,root):
 ident=q['box'];need(re.fullmatch('[a-f0-9]{32}',ident),'记录无效')
 box=mgr.store(root)/ident;mgr.clean_dir(box)
 f=box/'record.json'
 need(not lib.linked(f) and lib.current(f)==q['record'],'记录已变化')
 r=hub.read(f.read_bytes())
 need(r['kind'] in ('回收站','重复移出') and not r['after'] and q['key']==r['key'],'禁止清理版本备份')
 need(set(x.name for x in box.iterdir())<={'original','record.json','状态.json','source.json','updated.json'},'回收目录有额外内容')
 need(mgr.fingerprint(box/'original')[1]==r['before'],'回收后文件已变化，已停止')
 need(sum(f.stat().st_size for f in inventory(box))==q['size'],'回收内容已变化')
 shutil.rmtree(box)
 return dict(msg='已彻底删除选中的回收项目')
