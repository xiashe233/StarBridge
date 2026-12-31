"""Moves many mods to unused gear in one go: first a plan to look at, then one copy per mod."""
import os, re, shutil
from collections import defaultdict
import hub, swap, manage13 as plus, library as lib
LIMIT=12
def tidy(rows):
 # Gear described by the plugin: id, slot, model, variant, material, name.
 for r in rows or []:
  if not isinstance(r,list) or len(r)!=6 or not all(type(x)==int and 0<=x<2**31 for x in (r[0],r[2],r[3],r[4])):continue
  for slot in ('rir','ril') if r[1]=='rng' else (r[1],):
   if slot in swap.CN:yield slot,('a' if slot in swap.JEWELS else 'e')+f'{r[2]:04}',r
def catalog():
 return {(r[1],r[2],r[3]):r for r in reversed(swap.GEAR)}
def sources(m):
 return {k:v for k,v in swap.choices(m).items() if not k.startswith('dance:')}
class Pool:
 """Best free piece for every slot and model. One the player has beats one that is only easy to find by name."""
 def __init__(self,used,own,avoid):
  self.used=used;self.rows=defaultdict(dict);avoid=set(avoid);names=defaultdict(list)
  for r in swap.GEAR:names[r[1]].append(r[0])
  text={k:'\n'.join(v) for k,v in names.items()};times={}
  for r in swap.GEAR:
   name,slot,code,_,_,item=r
   if item in avoid or name.startswith('皇帝的新') or slot+':'+code in used:continue
   if (slot,name) not in times:times[slot,name]=text[slot].count(name)
   score=(times[slot,name],len(name))
   old=self.rows[slot].get(code)
   if old is None or score<old[0]:self.rows[slot][code]=(score,r,False)
  known=catalog();mine=set()
  for slot,code,r in tidy(own):
   base=known.get((slot,code,r[3]))
   if base is None or r[0] in avoid or slot+':'+code in used or (slot,code) in mine:continue
   mine.add((slot,code));self.rows[slot][code]=((0,0),[r[5] or base[0],*base[1:5],r[0]],True)
 def take(self,slots):
  """One model for as many of these slots as possible, so a set stays a set."""
  left=set(slots);out={}
  while left:
   best=None
   for code in {c for s in left for c in self.rows[s]}:
    have=[s for s in left if code in self.rows[s]];own=[s for s in have if self.rows[s][code][2]]
    score=(-len(own),-len(have),max(self.rows[s][code][0] for s in have),code)
    if best is None or score<best[0]:best=(score,code,own or have)
   if best is None:break
   for s in best[2]:
    _,row,mine=self.rows[s].pop(best[1]);self.used.add(s+':'+best[1]);out[s]=(row,mine);left.discard(s)
  return out
def size(p):
 return sum(os.path.getsize(os.path.join(d,f)) for d,_,fs in os.walk(p) for f in fs)
def plan(q,root,allmods,report):
 allmods=dict(allmods);used={k for k,v in plus.occupied(allmods.items()).items() if v}
 taken=sorted(used);pool=Pool(used,q.get('own'),q.get('avoid') or []);rows=[]
 for i,k in enumerate(q['ids']):
  report(f'配装备  {i+1} / {len(q["ids"])}')
  if k not in allmods:continue
  md,m=allmods[k];row=dict(mod=k,name=md.name,why='',size=0,parts=[]);rows.append(row)
  try:
   old=sources(m)
   if not old:raise ValueError('里面没有能换的装备')
   if len(old)>LIMIT:raise ValueError(f'它一共替换了 {len(old)} 件装备，太多了，请到「装备」页单独换')
   row['size']=size(root/k);groups=defaultdict(list)
   for key,label in old.items():
    slot,code=key.split(':');bits=label.split('  ')
    part=dict(src=key,slot=slot,old=bits[-1].split(' / ')[0],why='',to=None);row['parts'].append(part)
    try:swap.check_compatibility(m,key);groups[code].append(part)
    except ValueError as e:part['why']=str(e)
   order=list(swap.CN);row['parts'].sort(key=lambda p:order.index(p['slot']))
   for parts in groups.values():
    found=pool.take([p['slot'] for p in parts])
    for p in parts:
     if p['slot'] not in found:p['why']='没有空着的'+swap.CN[p['slot']]+'装备了';continue
     r,mine=found[p['slot']];p['to']=dict(name=r[0],model=int(r[2][1:]),variant=r[3],mat=r[4],id=r[5],own=mine)
  except Exception as e:row['why']=str(e)[:160]
 return dict(rows=rows,used=taken,msg='')
def target(part,known):
 slot=part['src'].split(':')[0];to=part['to']
 _,code,r=next(x for x in tidy([[to['id'],slot,to['model'],to['variant'],to['mat'],str(to['name'])[:80]]]))
 base=known.get((slot,code,r[3]))
 mat=base[4] if base else r[4]
 if not mat:raise ValueError('「'+r[5]+'」的资料不全，请换一件')
 return [r[5],slot,code,r[3],mat,r[0]]
def apply(q,root,allmods,stop,report,data):
 allmods=dict(allmods);used={k for k,v in plus.occupied(allmods.items()).items() if v}
 known=catalog();halt=data/'停止批量换装';made=[];failed=[];items=q['items']
 for i,item in enumerate(items):
  if halt.exists():break
  k=item['mod'];name=k
  report(f'换装备  {i+1} / {len(items)}  {name[:40]}')
  try:
   md,m=allmods[k];name=md.name;pairs=[(p['src'],target(p,known)) for p in item['parts']]
   tags=[r[1]+':'+r[2] for _,r in pairs]
   if not pairs:raise ValueError('没有选部位')
   if len(set(tags))<len(tags) or used&set(tags):raise ValueError('选的装备已经有模组在用，请换一件')
   if shutil.disk_usage(root).free<size(root/k)+200*1024**2:raise ValueError('磁盘空间不够')
   stats={}
   out=hub.build(root,root/k,'moves',dict(pairs=pairs,stats=stats),stop,report)
   made.append(dict(mod=k,name=name,to=out,parts=len(pairs)-len(stats['skipped']),skipped=stats['skipped']))
   used|=set(tags)
  except KeyError:failed.append(dict(mod=k,name=name,why='模组已变化，请重新配一次'))
  except Exception as e:failed.append(dict(mod=k,name=name,why=str(e)[:200]))
 stopped=halt.exists()
 try:halt.unlink(missing_ok=True)
 except OSError:pass
 left=len(items)-len(made)-len(failed)
 return dict(added=[x['to'] for x in made],made=made,failed=failed,stopped=stopped,
  msg=f'换好 {len(made)} 件'+(f'，{len(failed)} 件没换成' if failed else '')+(f'，停下时还剩 {left} 件没做' if left else ''))
