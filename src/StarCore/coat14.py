"""Keep accessories visible that other gear would hide. Reversible, and only for the ids the mod itself replaces."""
import re
import hub, library as lib
from hub import read, encode, maps
KINDS={'ear':('DoNotHideEarrings','耳饰'),'nek':('DoNotHideNecklace','项链'),'wrs':('DoNotHideBracelets','手镯'),
       'rir':('DoNotHideRingR','右戒指'),'ril':('DoNotHideRingL','左戒指')}
def wanted(m):
 found={}
 for obj in maps(m):
  for path in obj.get('Files') or {}:
   a=re.fullmatch(r'chara/accessory/a(\d{4})/model/c\d{4}a\d{4}_(ear|nek|wrs|rir|ril)\.mdl',path.replace('\\','/').lower())
   if a and int(a[1]):
    kind,part=KINDS[a[2]];found[kind,int(a[1])]=part
 return found
def shown(m):
 result=set()
 for obj in maps(m):
  for row in obj.get('Manipulations') or []:
   x=row.get('Manipulation') or {}
   if row.get('Type')=='GlobalEqp' and x.get('Type') and x.get('Condition'):result.add((x['Type'],int(x['Condition'])))
 return result
def record(p):
 try:return {(a,int(b)) for a,b in read((lib.ticket(p)/'coat.json').read_bytes())['added']}
 except Exception:return set()
def state(md,m):
 need=wanted(m)
 if not need:return {}
 have=shown(m);mine=record(md.p)&have
 return dict(parts=sorted(set(need.values())),on=set(need)<=have,mine=bool(mine))
def add(m,rows):
 data=m.setdefault('DefaultData',{})
 data['Manipulations']=list(data.get('Manipulations') or [])+[dict(Type='GlobalEqp',Manipulation=dict(Type=a,Condition=b)) for a,b in rows]
def drop(m,rows):
 data=m.get('DefaultData') or {}
 def hit(row):
  x=row.get('Manipulation') or {}
  return row.get('Type')=='GlobalEqp' and (x.get('Type'),x.get('Condition')) in rows
 data['Manipulations']=[row for row in data.get('Manipulations') or [] if not hit(row)]
def switch(md,on):
 p=md.p;lib.check(p);raw=p.read_bytes()
 if lib.digest(raw)!=md.hash:raise ValueError('模组刚被改动过，请重新打开详情再试')
 m=read(raw)
 if on:
  rows=sorted(set(wanted(m))-shown(m))
  if not wanted(m):raise ValueError('这个模组没有改耳环、项链、手镯或戒指，用不上这个功能')
  if not rows:return dict(msg='这个模组已经带了一直显示的设置，不用再加')
  change=lambda x:add(x,rows)
 else:
  rows=record(p)&shown(m)
  if not rows:raise ValueError('没有星匣加过的设置')
  change=lambda x:drop(x,rows)
 change(m);out=encode(m);area=lib.ticket(p)
 lib.atom(area/('coat-'+md.hash[:24]+'.bak'),raw)
 # The translation backup compares hashes. Move it along so restoring the text still works.
 state=lib.latest(p);fresh=None
 if state.get('after')==md.hash and re.fullmatch('[0-9a-f]{64}',str(state.get('original'))):
  source=area/(state['original']+'.bak')
  if source.is_file() and lib.digest(source.read_bytes())==state['original']:
   old=read(source.read_bytes());change(old);first=encode(old)
   lib.atom(area/(lib.digest(first)+'.bak'),first)
   fresh={**state,'original':lib.digest(first),'before':lib.digest(first),'after':lib.digest(out)}
 lib.atom(p,out,md.hash)
 if fresh:lib.atom(area/'状态.json',encode(fresh))
 try:
  ref=read((area/'updated.json').read_bytes())
  if ref['meta']==md.hash:lib.atom(area/'updated.json',encode({**ref,'meta':lib.digest(out)}))
 except (OSError,ValueError,KeyError):pass
 lib.atom(area/'coat.json',encode(dict(added=[list(x) for x in sorted(record(p)|set(rows))] if on else [])))
 return dict(msg='已设为一直显示，穿手套或外衣也不会再藏起来' if on else '已取消一直显示，恢复成原来的样子')
