import re,struct,shutil,uuid,json
from pathlib import Path
from hub import maps,ident,stamp,verify,read,safe,linked,RES
GEAR,DANCES=json.loads((RES/'catalog.json').read_bytes())
ANIM=json.loads((RES/'anim.json').read_bytes())
SLOTS={'met':'Head','top':'Body','glv':'Hands','dwn':'Legs','sho':'Feet'}
CN={'met':'头部','top':'身体','glv':'手部','dwn':'腿部','sho':'脚部'}
# Accessories are listed by the plugin from the game's own item table, see core.init.
JEWELS={'ear':'Ears','nek':'Neck','wrs':'Wrists','rir':'RFinger','ril':'LFinger'}
CN.update(ear='耳饰',nek='项链',wrs='手镯',rir='右戒指',ril='左戒指')
def extend(p):
 try:rows=read(p.read_bytes()) if p.is_file() and not linked(p) and p.stat().st_size<16*1024**2 else []
 except (OSError,ValueError):return
 have={(r[1],r[2],r[5]) for r in GEAR}
 for row in rows:
  if len(row)!=6 or not isinstance(row[0],str) or row[1] not in JEWELS or not re.fullmatch(r'a\d{4}',str(row[2])) or not all(type(x)==int and 0<=x<2**31 for x in row[3:]):continue
  if (row[1],row[2],row[5]) not in have:GEAR.append(row)
RACES=['Midlander','Highlander','Elezen','Miqote','Roegadyn','Lalafell','AuRa','Hrothgar','Viera']
def choices(m):
 result={}
 for obj in maps(m):
  for key in (obj.get('Files') or {}):
   path=key.lower()
   if path.endswith('.pap') and '/bt_common/emote/' in path:
    for n,c,k,l in DANCES:
     if path.endswith(('/'+k+'_loop.pap','/'+k+'.pap')):result['dance:'+k]=n+'  '+c
   a=re.fullmatch(r'chara/equipment/(e\d{4})/model/c\d{4}e\d{4}_(met|top|glv|dwn|sho)\.mdl',path) or re.fullmatch(r'chara/accessory/(a\d{4})/model/c\d{4}a\d{4}_(ear|nek|wrs|rir|ril)\.mdl',path)
   if a:
    eq,slot=a.groups()
    names=[g[0] for g in GEAR if g[1:3]==[slot,eq]]
    result[slot+':'+eq]=CN[slot]+'  '+eq+'  '+(' / '.join(names[:2]) or '自定义')
 return result
def targets(key):
 slot,old=key.split(':')
 if slot=='dance':
  return [(n+'   '+cmd+('    · 普通动作' if not lock else ''),[n,cmd,k,lock]) for n,cmd,k,lock in DANCES if k!=old and (k+'_loop' in ANIM or k in ANIM) and (old not in ANIM or k in ANIM)]
 return [(f'{n}   ·   {e}   /   {i}',[n,s,e,v,mat,i]) for n,s,e,v,mat,i in GEAR if s==slot and e!=old]
def duplicate(stage,v,b):
 p='star_files/'+uuid.uuid4().hex+Path(v).suffix
 (stage/p).parent.mkdir(exist_ok=True)
 (stage/p).write_bytes(b)
 return p.replace('/','\\')
def dance_file(b,ext,new):
 if ext=='.pap':
  if b[:4]!=b'pap ' or len(b)<66 or struct.unpack_from('<H',b,8)[0]!=1 or len(new)>31:raise ValueError('不支持多轨或异常 PAP')
  pos=struct.unpack_from('<I',b,14)[0]
  if pos!=26 or not b[pos:pos+32].split(b'\0')[0].startswith(b'cbem_'):raise ValueError('无法确认动作轨道')
  return b[:pos]+new.ljust(32,b'\0')+b[pos+32:]
 if b[:4]!=b'TMLB' or len(b)!=struct.unpack_from('<I',b,4)[0]:raise ValueError('TMB 头部不匹配')
 out=bytearray(b);p=12;hits=0
 for _ in range(struct.unpack_from('<I',b,8)[0]):
  size=struct.unpack_from('<I',b,p+4)[0]
  if size<8 or p+size>len(b):raise ValueError('TMB 数据不完整')
  if b[p:p+4]==b'C010' and size==40:
   at=p+8+struct.unpack_from('<I',b,p+32)[0]
   if b[at:at+5]==b'cbem_':
    struct.pack_into('<I',out,p+32,len(out)-p-8);out.extend(new+b'\0');hits+=1
  p+=size
 if not hits:raise ValueError('无法确认 TMB 的 C010 动作引用')
 struct.pack_into('<I',out,4,len(out))
 return bytes(out)
def dance(m,stage,old,target):
 new=target[2];count=0
 for obj in maps(m):
  files=obj.get('Files') or {}
  for k,v in list(files.items()):
   a=re.search(r'/emote/'+re.escape(old)+r'(_start|_loop|_end)?\.(pap|tmb)$',k,re.I)
   if not a:continue
   stem=new+('' if new in ANIM else a[1] or '')
   del files[k]
   if a[1] in ('_start','_end') and (new in ANIM or stem not in ANIM):continue
   if stem not in ANIM:raise ValueError('目标动作没有匹配轨道')
   key=k[:a.start()]+'/emote/'+stem+'.'+a[2]
   if key in files:raise ValueError('目标动作已有替换，不能叠加')
   b=dance_file((stage/safe(v)).read_bytes(),'.'+a[2],ANIM[stem].encode())
   files[key]=duplicate(stage,v,b)
   if a[2]=='pap':count+=1
 if not count:raise ValueError('未找到可转移动作')
KEEP=dict(ear='DoNotHideEarrings',nek='DoNotHideNecklace',wrs='DoNotHideBracelets',rir='DoNotHideRingR',ril='DoNotHideRingL')
def gear(m,stage,slot,old,target):
 name,s,new,variant,mat,item=target
 if s!=slot:raise ValueError('只支持同部位装备')
 jewel=slot in JEWELS;part_name=JEWELS[slot] if jewel else SLOTS[slot]
 base=('chara/accessory/' if jewel else 'chara/equipment/')+old+'/'
 changed=0;claimed=set();seen=set();mats=set();needed=set()
 for obj in maps(m):
  files=obj.get('Files') or {};pending={}
  for key,v in list(files.items()):
   if not key.startswith(base) or '_'+slot not in key:continue
   if key.endswith('.mdl'):
    race=re.search(r'/c(\d{4})[ea]\d{4}_',key)
    if not race:raise ValueError('不支持的装备模型路径')
    rc=int(race[1])//100;seen.add(rc)
    if rc<1 or rc>18:raise ValueError('特殊种族模型暂不支持')
    b=(stage/safe(v)).read_bytes();at=68+struct.unpack_from('<I',b,4)[0]
    end=at+8+struct.unpack_from('<I',b,at+4)[0]
    if end>len(b):raise ValueError('装备字符串表异常')
    part=b[at:end].replace((old+'_'+slot).encode(),(new+'_'+slot).encode())
    needed.update(x.decode() for x in re.findall(rb'mt_c\d{4}'+new.encode()+rb'_'+slot.encode()+rb'_[^/\0]+\.mtrl',part))
    dest=key.replace(old,new)
    if dest in files:raise ValueError('当前模组已包含目标装备')
    files[dest]=duplicate(stage,v,b[:at]+part+b[end:]);del files[key];changed+=1
   elif key.endswith('.mtrl'):
    dest=re.sub(r'/v\d{4}/',f'/v{mat:04}/',key.replace(old,new))
    mats.add(dest.rsplit('/',1)[1])
    if dest not in pending or f'/v{mat:04}/' in key:pending[dest]=v
    del files[key]
  for k,v in pending.items():
   if k in files:raise ValueError('目标材质路径冲突')
   files[k]=v
  for mod in obj.get('Manipulations') or []:
   x=mod.get('Manipulation',{})
   if jewel and mod['Type']=='GlobalEqp' and x.get('Condition')==int(old[1:]) and x.get('Type')==KEEP[slot]:x['Condition']=int(new[1:])
   if x.get('SetId')==int(old[1:]) and x.get('Slot')==part_name and mod['Type'] in ('Eqdp','Eqp','Est'):
    x['SetId']=int(new[1:])
    if mod['Type']=='Eqdp':claimed.add((x.get('Race'),x.get('Gender')))
   if x.get('PrimaryId')==int(old[1:]) and x.get('EquipSlot')==part_name and mod['Type']=='Imc':
    x.update(PrimaryId=int(new[1:]),Variant=variant)
    x['Entry']['MaterialId']=mat
 if not changed:raise ValueError('没有匹配的模型')
 if needed-mats:raise ValueError('源模型依赖未打包的原版材质，无法安全换装。缺少 '+next(iter(needed-mats)))
 for rc in seen:
  if rc in (1,2):continue
  race=RACES[(rc-1)//2];gender='Male' if rc%2 else 'Female'
  if (race,gender) in claimed:continue
  entry=3<<(2*list(JEWELS if jewel else SLOTS).index(slot))
  m.setdefault('DefaultData',{}).setdefault('Manipulations',[]).append(dict(Type='Eqdp',Manipulation=dict(Race=race,Gender=gender,SetId=int(new[1:]),Slot=part_name,Entry=entry)))
def clone(source,stage,key,target):
 m=read((source/'meta.json').read_bytes())
 if key not in choices(m) or target not in [v for _,v in targets(key)]:raise ValueError('模组或可选目标已变化')
 verify(m,source)
 check_compatibility(m,key)
 duplicate_all(source,stage)
 slot,old=key.split(':')
 if slot=='dance':dance(m,stage,old,target)
 else:gear(m,stage,slot,old,target)
 return rename(m,stage,'  →  '+target[0])
def clone_parts(source,stage,pairs):
 # Several slots in one copy. A slot that cannot move stays as it was and is reported.
 m=read((source/'meta.json').read_bytes());have=choices(m);done=[];skipped=[]
 verify(m,source)
 if any(key not in have for key,_ in pairs):raise ValueError('模组已变化，请重新配一次')
 duplicate_all(source,stage);extra=stage/'star_files'
 for key,target in pairs:
  slot,old=key.split(':');before=json.dumps(m);files=set(extra.glob('*')) if extra.is_dir() else set()
  try:check_compatibility(m,key);gear(m,stage,slot,old,target);done.append(target[0])
  except (ValueError,OSError,struct.error) as e:
   m=json.loads(before);skipped.append(CN[slot]+'  '+str(e)[:160])
   if extra.is_dir():
    for f in set(extra.glob('*'))-files:f.unlink()
 if not done:raise ValueError(skipped[0] if skipped else '没有选部位')
 return rename(m,stage,'  →  '+done[0]+(f' 等 {len(done)} 件' if len(done)>1 else '')),skipped
def duplicate_all(source,stage):
 for p in source.rglob('*'):
  if linked(p):raise ValueError('跳过含链接的目录')
  if p.is_file() and p.name not in ('meta.json','.star-install','heliosphere.json'):
   dst=stage/p.relative_to(source);dst.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(p,dst)
def rename(m,stage,tail):
 m.update(Name=m['Name']+tail,LastWrite=stamp(),Identifier=ident())
 for g in m.get('Groups') or []:
  g['Id']=ident()
  for o in g.get('Options') or []:o['Id']=ident()
 verify(m,stage)
 return m


def check_compatibility(m,key):
 slot,old=key.split(':')
 if slot=='dance':
  touches=lambda p:'/emote/'+old in p
 else:
  touches=lambda p:('/accessory/' if slot in JEWELS else '/equipment/')+old+'/' in p and '_'+slot in p
 for obj in maps(m):
  for src,dst in (obj.get('FileSwaps') or {}).items():
   if not src.endswith('.tex') and (touches(src.lower()) or touches(dst.lower())):
    raise ValueError('所选目标还借用了游戏内的模型、动作或材质，无法连同借用关系迁移。请换用独立资源版本。')
 if slot=='dance':return
 for group in m.get('Groups') or []:
  if str(group.get('Type')).lower()!='imc':continue
  ident=group.get('Identifier') or {}
  if not isinstance(ident,dict) or not ident.get('PrimaryId') or str(ident.get('PrimaryId'))==str(int(old[1:])):
   raise ValueError('分组「'+str(group.get('Name',''))+'」单独控制装备材质版本，暂时无法迁移。可先在原装备上试穿。')
