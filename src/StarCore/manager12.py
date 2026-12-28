"""Conservative local v4 matching, reversible updates and content comparison."""
import os,uuid,json,hashlib,re,shutil,tempfile
from pathlib import Path
from collections import defaultdict
import library as lib,hub,repair31,engine
def need(ok,why):
 if not ok: raise ValueError(why)
def clean_dir(p):
 need(p.is_dir() and not lib.linked(p) and not (p/'heliosphere.json').exists(),'第三方托管目录或链接，请用原管理器处理')
def namepart(s):
 need(isinstance(s,str) and hub.safe(s)==s and '/' not in s,'目录名无效')
 return s
def fingerprint(p,strict=True,complete=True):
 # complete=False still hashes every byte, but accepts a mod whose files are missing.
 clean_dir(p)
 meta=p/'meta.json'
 lib.check(meta)
 m=hub.read(meta.read_bytes())
 if complete:hub.verify(m,p)
 raw=lib.current(meta)
 # Ignore only presentation and per-copy identities. Compare every payload byte.
 for k in ('Name','Identifier','LastWrite','ImportDate'):m.pop(k,None)
 for group in m.get('Groups') or []:
  group.pop('Id',None)
  for option in group.get('Options') or []:option.pop('Id',None)
 content=hashlib.sha256(json.dumps(m,sort_keys=True).encode())
 full=hashlib.sha256(raw.encode());size=0
 for f in sorted(p.rglob('*')):
  need(not lib.linked(f) and f.resolve().is_relative_to(p.resolve()),'不移动包含链接的目录')
  if f.is_dir() or f==meta:continue
  need(f.is_file() and f.stat().st_nlink==1,'包含非普通文件')
  rel=hub.safe(f.relative_to(p).as_posix());size+=f.stat().st_size
  entry=json.dumps([rel,f.stat().st_size]).encode()
  if strict:
   with f.open('rb') as stream:entry+=hashlib.file_digest(stream,'sha256').digest()
  full.update(entry)
  if rel!='.star-install':content.update(entry)
 return content.hexdigest(),full.hexdigest(),size
def duplicates(root,mods,report):
 buckets=defaultdict(list);matched=defaultdict(list);skip=0
 for k,(md,m) in mods:
  try:buckets[fingerprint(root/k,False)[0]].append(k)
  except Exception:skip+=1
 for keys in buckets.values():
  if len(keys)<2:continue
  for k in keys:
   report('核对文件内容  '+k[:50])
   try:
    sig,token,size=fingerprint(root/k)
    matched[sig].append(dict(key=k,token=token,mb=round(size/1048576,2)))
   except Exception:skip+=1
 groups=[rows for rows in matched.values() if len(rows)>1]
 return dict(groups=groups,msg=f'内容一致 {len(groups)} 组，跳过 {skip} 个不可安全比对的目录。')
def store(root):
 name=lib.digest(str(root.resolve()).casefold().encode())[:14]
 area=root.parent/('StarBridge_Backups_'+name)
 need(not area.exists() or not (area/'meta.json').exists(),'备份目录异常')
 area.mkdir(exist_ok=True)
 need(not lib.linked(area) and area.resolve().parent==root.resolve().parent,'请检查模组目录旁的备份位置')
 return area
def vault(root):
 area=store(root)
 rows=[]
 for box in area.iterdir():
  try:
   if not re.fullmatch('[0-9a-f]{32}',box.name) or lib.linked(box) or not box.is_dir():continue
   r=hub.read((box/'record.json').read_bytes())
   if (box/'original').is_dir():rows.append(dict(id=box.name,key=r['key'],time=r['time'],kind=r['kind']))
  except Exception:continue
 return dict(vault=sorted(rows,key=lambda r:r['time'],reverse=True),area=str(area),msg=f'找到 {len(rows)} 份可核对的原目录')
def switch(root,key,token,stage,kind,complete=True):
 base=root/namepart(key);clean_dir(base)
 box=store(root)/uuid.uuid4().hex;box.mkdir()
 old=box/'original'
 nxt=fingerprint(stage,complete=complete)[1] if stage else ''
 need(fingerprint(base,complete=complete)[1]==token,'原模组已改变，请重新检查')
 log=dict(key=key,kind=kind,time=hub.stamp(),before=token,after=nxt)
 index=lib.ticket(base/'meta.json')
 for file in ('状态.json','source.json','updated.json'):
  f=index/file
  if f.is_file() and not lib.linked(f):shutil.copyfile(f,box/file)
 lib.atom(box/'record.json',hub.encode(log))
 base.rename(old)
 try:
  if stage:stage.rename(base)
 except Exception:
  old.rename(base)
  raise
 return box
def park(q,root):
 k=namepart(q['remove']);keep=namepart(q['keep'])
 need(k.casefold()!=keep.casefold(),'须保留一份')
 a,token,_=fingerprint(root/k)
 need(token==q['token'] and a==fingerprint(root/keep)[0],'文件已经变化，请重新扫描')
 box=switch(root,k,token,None,'重复移出')
 return dict(parked=k,refresh=True,msg='已移到可恢复目录，保留原文件。若列表仍显示，请在 Penumbra 重新扫描。',box=box.name)
def restore(q,root):
 ident=q['box']
 need(re.fullmatch('[a-f0-9]{32}',ident),'记录无效')
 box=store(root)/ident
 clean_dir(box)
 r=hub.read((box/'record.json').read_bytes())
 k=namepart(r['key']);folder=root/k;old=box/'original'
 need(k==q['key'] and fingerprint(old,complete=False)[1]==r['before'],'备份已变化')
 replaced=bool(r['after']) and folder.exists()
 if replaced:
  # Later edits or missing files no longer block a rollback. The current
  # directory is moved to its own backup first, so nothing is lost.
  switch(root,k,fingerprint(folder,complete=False)[1],old,'回退前版本',False)
 else:
  need(not folder.exists(),'原位置已占用，保留两边文件')
  old.rename(folder)
 index=lib.ticket(folder/'meta.json')
 for file in ('状态.json','source.json','updated.json'):
  src=box/file
  if src.is_file() and not lib.linked(src):lib.atom(index/file,src.read_bytes())
  elif (index/file).is_file() and not lib.linked(index/file):(index/file).unlink()
 return dict(added=[] if replaced else [k],reload=[k] if replaced else [],refresh=True,msg='已恢复原目录，请核对合集设置'+('。回退前的版本也已备份' if replaced else ''))
def oldtext(p):
 try:
  idx=lib.latest(p);digest=idx['original']
  if not re.fullmatch('[a-f0-9]{64}',digest) or idx['after']!=lib.current(p):return {}
  raw=(lib.ticket(p)/(digest+'.bak')).read_bytes()
  if lib.digest(raw)!=digest:return {}
  prev=lib.slots(raw.decode('utf-8-sig'));now=lib.load(p).fields
  values={}
  for k,(_,_,s) in prev.items():
   if s and k in now and now[k]!=s:values.setdefault(s,set()).add(now[k])
  return {s:next(iter(v)) for s,v in values.items() if len(v)==1}
 except Exception:return {}
def same_pack(folder,key):
 meta=folder/'meta.json'
 try:
  ref=hub.read((lib.ticket(meta)/'updated.json').read_bytes())
  return key==ref['pack'] and lib.current(meta)==ref['meta']
 except Exception:return False
def candidate(root,k,m,packid):
 p=root/namepart(k)
 old=hub.read((p/'meta.json').read_bytes())
 sameid=old.get('Identifier')==m.get('Identifier')
 a,b=str(old.get('Version') or ''),str(m.get('Version') or '')
 def ver(s):
  if re.fullmatch(r'[vV]?\d+(?:\.\d+){0,4}',s):return tuple(map(int,s.lstrip('vV').split('.')))+(0,)*(4-s.count('.'))
 newer=bool(ver(a) and ver(b) and ver(b)>ver(a))
 limit=not sameid or not newer or (p/'heliosphere.json').exists()
 return dict(key=k,old=a or '未知',new=b or '未知',newer=newer,same=sameid,allowed=not limit,pack=packid,meta=lib.current(p/'meta.json'))
def option_map(old,fresh):
 # Translate old displayed choices to new labels only on unique, stable IDs.
 def pairs(prior,current):
  for entry in prior:
   ident=entry.get('Id')
   if not ident or not entry.get('Name'):continue
   hits=[row for row in current if row.get('Id')==ident and row.get('Name')]
   if len(hits)==1 and sum(row.get('Id')==ident or row.get('Name')==entry['Name'] for row in prior)==1:
    yield entry,hits[0]
 result={}
 for before,after in pairs(old.get('Groups') or [],fresh.get('Groups') or []):
  if before.get('Type') not in ('Single','Multi') or before.get('Type')!=after.get('Type'):continue
  options={a['Name']:b['Name'] for a,b in pairs(before.get('Options') or [],after.get('Options') or [])}
  result[before['Name']]=dict(name=after['Name'],options=options)
 return result
def update(root,stage,details,opts,report):
 k=details['key'];p=root/k;clean_dir(p)
 need(details['allowed'] and lib.current(p/'meta.json')==details['meta'],'仅支持标识相同、版本明确升高的模组')
 report('核对旧版文件并准备可恢复目录')
 oldhash=fingerprint(p)[1]
 old=hub.read((p/'meta.json').read_bytes())
 newmeta=stage/'meta.json';raw=newmeta.read_bytes()
 md=lib.load(newmeta)
 flags=opts['flags'];translations=oldtext(p/'meta.json')
 texts=md.select(flags)
 values={v:translations[v] for v in md.fields.values() if v in translations}
 todo=[v for v in texts.values() if v not in values]
 if todo:values.update(engine.Engine().translate(todo,opts['cfg'],opts['stop'],lambda a,b:report(f'汉化新文本 {a} / {b}')))
 edits=lib.dedup(md,{k:values[s] for k,s in md.fields.items() if s in values and values[s] and values[s]!=s})
 if edits:lib.atom(newmeta,lib.render(raw,edits))
 # Preserve IDs used by Penumbra when the author kept them. Never assign a mismatched group by position.
 fresh=hub.read(newmeta.read_bytes())
 need(old['Identifier']==fresh['Identifier'],'标识变化，已取消更新')
 marker=p/'.star-install'
 if marker.is_file() and not lib.linked(marker) and marker.stat().st_size==32:shutil.copyfile(marker,stage/'.star-install')
 hub.verify(fresh,stage)
 engine.guard(opts['stop'])
 mapping=option_map(old,fresh)
 box=switch(root,k,oldhash,stage,'更新前版本')
 stats=opts['stats']
 stats.update(updated=k,mapping=mapping,rollback=box.name,translated=len(edits),candidates=len(texts),name=fresh['Name'])
 try:
  lib.atom(lib.ticket(p/'meta.json')/'updated.json',hub.encode(dict(pack=details['pack'],meta=lib.current(p/'meta.json'))))
  if edits:
   meta=p/'meta.json';where=lib.ticket(meta);base=lib.digest(raw)
   lib.atom(where/(base+'.bak'),raw)
   lib.atom(where/'状态.json',hub.encode(dict(file=str(meta),original=base,before=base,after=lib.current(meta),time=hub.stamp())))
 except Exception:stats['reason']='已更新，译文索引保存失败，原目录已备份'
 return k
def resources(m,options,origins=None):
 refs={};unknown=0
 def add(d,origin=None):
  for field in ('Files','FileSwaps'):
   for path,rel in (d.get(field) or {}).items():
    name=path.replace('\\','/').lower();refs[name]=rel if field=='Files' else None
    if origins is not None:origins.setdefault(name,set()).add(origin)
 add(m.get('DefaultData') or {})
 for group in m.get('Groups') or []:
  items=group.get('Options') or []
  if group.get('Type')=='Imc':continue
  if group.get('Type') not in ('Single','Multi','Combining') or group.get('Name') not in options:
   unknown+=1;continue
  selected=options[group['Name']]
  if not set(selected)<=set(o.get('Name') for o in items):unknown+=1;continue
  if group['Type']=='Combining':
   # The set of ticked options picks exactly one container.
   boxes=group.get('Containers') or [];at=sum(1<<i for i,o in enumerate(items) if o.get('Name') in selected)
   if at<len(boxes):add(boxes[at],(group['Name'],' + '.join(selected),False))
   else:unknown+=1
   continue
  for row in items:
   if row.get('Name') in selected:add(row,(group['Name'],row['Name'],group['Type']=='Multi'))
 return refs,unknown
BODY=re.compile(r'chara/(?:human|bibo|common)|/skin/|bibo|_skin|tattoo|gen3|/body_')
GEAR=re.compile(r'/(?:equipment|accessory)/([ea]\d{4})/.*?_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)(?:[._/]|$)')
def sort_of(path):
 hit=GEAR.search(path)
 if hit:return 'gear',hit[2]+':'+hit[1]
 return ('body' if BODY.search(path) else 'other'),''
def label(key):
 import swap
 slot,model=key.split(':')
 names=[g[0] for g in swap.GEAR if g[1]==slot and g[2]==model]
 return swap.CN[slot]+'  '+(min(names,key=len) if names else model)
def diagnose(q,root,mods):
 target=q.get('target','')
 states=q['states'];sources={};paths=defaultdict(list);unknown=0;missing=[];found=False;models=set();active=0
 for k,(md,m) in mods:
  if k not in states and k!=target:continue
  state=states.get(k,{});active+=int(bool(state.get('on')))
  refs,skipped=resources(m,state.get('options',{}),sources.setdefault(k,{}));unknown+=skipped
  if k==target:
   found=True
   for r,rel in refs.items():
    if rel:
     try:
      f=root/k/hub.safe(rel)
      ok=f.resolve().is_relative_to((root/k).resolve()) and f.is_file()
     except Exception:ok=False
     if not ok:missing.append(rel)
    if r.endswith('.mdl'):
     mo=re.search(r'c(\d{4})[ea]\d{4}_',r)
     if mo:models.add(mo[1])
  if state.get('on'):
   for r in refs:paths[r].append(k)
 need(not target or found,'该模组未登记或配置无法读取，请检查 Penumbra')
 groups={}
 for path,names in paths.items():
  if len(names)<2 or (target and target not in names):continue
  names.sort(key=lambda k:(-states[k]['priority'],k))
  kind,part=sort_of(path)
  hit=groups.setdefault((kind,*names),dict(path=path,count=0,kind=kind,parts={},where={k:set() for k in names},items=[dict(key=k,priority=states[k]['priority'],temp=states[k].get('temp',False)) for k in names]))
  hit['count']+=1
  if part:hit['parts'][part]=hit['parts'].get(part,0)+1
  for k in names:hit['where'][k]|=sources[k].get(path,{None})
 for hit in groups.values():
  hit['parts']=[dict(key=x,name=label(x)) for x in sorted(hit['parts'],key=lambda x:-hit['parts'][x])]
  where=hit.pop('where')
  for row in hit['items']:
   spots=where[row['key']]
   # Only when every shared file comes from a ticked option can turning options off solve it.
   row['options']=[] if None in spots else [dict(group=g,option=o,multi=many) for g,o,many in sorted(spots)]
 return dict(groups=list(groups.values()),target=target,models=sorted(models),absent=missing[:30],absentCount=len(missing),msg=f'检查 {active} 个已启用模组 · 重叠 {len(groups)} 组 · 跳过 {unknown} 个无法判断的选项组')

