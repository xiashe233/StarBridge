from engine import DATA,ENG,CJK
from pathlib import Path
from dataclasses import dataclass
import json,re,os,tempfile,hashlib,uuid,codecs,datetime,stat
def digest(raw):return hashlib.sha256(raw).hexdigest()
def linked(p):return p.is_symlink() or (hasattr(p,'is_junction') and p.is_junction())
def check(p):
 if p.name!='meta.json' or linked(p) or linked(p.parent) or not p.is_file() or p.stat().st_nlink!=1:raise ValueError('不是普通的模组配置文件')
 if p.stat().st_size>64*1024*1024:raise ValueError('配置文件超过 64 MB')
def unique(items):
 obj=dict(items)
 if len(obj)!=len(items):raise ValueError('配置含有重复键')
 return obj
def slots(text):
 # Collect raw JSON spans solely for the permitted UI fields.
 decoder=json.JSONDecoder()
 ws=re.compile(r'\s*')
 def skip(i):return ws.match(text,i).end()
 def walk(i,loc,kind):
  i=skip(i);ch=text[i]
  if kind=='value':
   v,end=decoder.raw_decode(text,i)
   if isinstance(v,str):spans[loc]=(i,end,v)
   return end
  if ch=='[' and kind in ('Groups','Options'):
   i=skip(i+1);index=0
   while text[i]!=']':
    i=skip(walk(i,loc+(index,),'item'));index+=1
    if text[i]==',':i=skip(i+1)
   return i+1
  if ch=='{' and kind in ('root','item','PageNames'):
   i=skip(i+1)
   while text[i]!='}':
    k,i=decoder.raw_decode(text,i);i=skip(skip(i)+1)
    sub=None
    if kind=='PageNames' or k in ('Name','Description'):sub='value'
    elif kind=='root' and k in ('Groups','PageNames'):sub=k
    elif kind=='item' and k=='Options':sub=k
    i=skip(walk(i,loc+(k,),sub) if sub else decoder.raw_decode(text,i)[1])
    if text[i]==',':i=skip(i+1)
   return i+1
  return decoder.raw_decode(text,i)[1]
 spans={}
 walk(0,(),'root')
 return spans
def label(k):
 if k[0]=='PageNames':return '页签'
 return ('模组' if len(k)==1 else '分组' if len(k)==3 else '选项')+('说明' if k[-1]=='Description' else '名称')
def eligible(s):
 return any(ENG.search(line) and not CJK.search(line) for line in s.splitlines())
def ticket(p):
 return DATA/'备份'/digest(str(p.resolve()).casefold().encode())[:24]
def current(p):
 raw=p.read_bytes();return digest(raw)
def latest(p):
 index=ticket(p)/'状态.json'
 return json.loads(index.read_text(encoding='utf-8')) if index.is_file() else {}
@dataclass
class Mod:
 p:Path
 name:str
 hash:str
 fields:dict
 saved:bool
 def select(self,flags):
  return {k:s for k,s in self.fields.items() if eligible(s) and (flags[0] if k==('Name',) else flags[1] if k[-1]=='Description' else flags[2])}
def load(p):
 check(p);raw=p.read_bytes();text=raw.decode('utf-8-sig');obj=json.loads(text,object_pairs_hook=unique)
 if not isinstance(obj,dict) or obj.get('FileVersion')!=4 or not obj.get('Name') or not obj.get('Identifier'):raise ValueError('只支持已安装的 Penumbra v4 模组')
 fields={k:s for k,(_,_,s) in slots(text).items()}
 h=digest(raw)
 return Mod(p,obj['Name'],h,fields,latest(p).get('after')==h)
def scan(root):
 if not str(root).strip() or not Path(root).is_dir():raise ValueError('请先选择 Penumbra 模组根目录。')
 out=[];errors=[]
 for d in Path(root).resolve().iterdir():
  try:
   if d.is_dir() and not linked(d) and (d/'meta.json').is_file():out.append(load(d/'meta.json'))
  except Exception as e:errors.append(d.name+'  '+str(e))
 return sorted(out,key=lambda m:m.name.casefold()),errors
def changes(mod,flags,values):
 result={k:values[s] for k,s in mod.select(flags).items() if values.get(s,s)!=s and values.get(s,'').strip()}
 return dedup(mod,result)
def dedup(mod,result):
 # Keep identifiers and avoid introducing duplicate labels in the same group.
 seen={}
 for k,s in mod.fields.items():
  if k[-1]=='Name' and len(k)>1 and k not in result:seen.setdefault(k[:-2],set()).add(s.casefold())
 for k,s in list(result.items()):
  if s==mod.fields[k] or not s.strip():del result[k];continue
  if k[-1]=='Name' and len(k)>1:
   labels=seen.setdefault(k[:-2],set());v=s;i=2
   while v.casefold() in labels:v=s+'（'+str(i)+'）';i+=1
   labels.add(v.casefold());result[k]=v
 return result
def render(raw,updates):
 text=raw.decode('utf-8-sig')
 before=json.loads(text,object_pairs_hook=unique)
 spans=slots(text)
 segments=[];pos=0
 for k,(a,b,s) in spans.items():
  if k in updates:
   if not isinstance(updates[k],str) or not updates[k].strip():raise ValueError('译文不能为空')
   segments.extend((text[pos:a],json.dumps(updates[k],ensure_ascii=False)));pos=b
   item=before
   for part in k[:-1]:item=item[part]
   item[k[-1]]=updates[k]
 segments.append(text[pos:]);new=''.join(segments)
 if before!=json.loads(new,object_pairs_hook=unique) or not set(updates)<=set(spans):raise ValueError('结构校验失败')
 return (codecs.BOM_UTF8 if raw.startswith(codecs.BOM_UTF8) else b'')+new.encode()
def atom(p,b,expected=None):
 p.parent.mkdir(exist_ok=True,parents=True)
 fd,tmp=tempfile.mkstemp(prefix='.mtranslate-',suffix='.tmp',dir=p.parent)
 try:
  with os.fdopen(fd,'wb') as f:f.write(b);f.flush();os.fsync(f.fileno())
  if expected:
   check(p)
   if current(p)!=expected:raise ValueError('文件已被其他程序更改，请重新扫描')
  os.replace(tmp,p)
 finally:
  Path(tmp).unlink(missing_ok=True)
def apply(mod,updates):
 p=mod.p;check(p);raw=p.read_bytes()
 if digest(raw)!=mod.hash:raise ValueError('扫描后文件已变化，请重新扫描')
 out=render(raw,dedup(mod,dict(updates)))
 if out==raw:return False
 prev=latest(p);folder=ticket(p)
 base=prev.get('original') if prev.get('after')==mod.hash else mod.hash
 bak=folder/(mod.hash+'.bak')
 if not bak.exists():atom(bak,raw)
 if digest(bak.read_bytes())!=mod.hash:raise ValueError('备份校验失败')
 state={'file':str(p),'original':base,'before':mod.hash,'after':digest(out),'time':datetime.datetime.now().isoformat()}
 if not re.fullmatch('[a-f0-9]{64}',base) or digest((folder/(base+'.bak')).read_bytes())!=base:raise ValueError('原始备份丢失')
 index=folder/'状态.json'
 atom(index,json.dumps(state,ensure_ascii=False).encode())
 try:atom(p,out,mod.hash)
 except Exception:
  atom(index,json.dumps(prev,ensure_ascii=False).encode());raise
 return True
def renames(before,after):
 # Penumbra stores choices by name, so saved outfits must follow renamed labels.
 out=[]
 for k,old in before.items():
  if len(k)!=3 or k[0]!='Groups' or k[2]!='Name':continue
  opts={s:after[j] for j,s in before.items() if len(j)==5 and j[:2]==k[:2] and j[2]=='Options' and j[4]=='Name' and after.get(j,s)!=s}
  new=after.get(k,old)
  if new!=old or opts:out.append(dict(old=old,new=new,options=opts))
 return out
def restore(mod):
 p=mod.p;check(p);state=latest(p)
 if not state:return False
 if state['after']!=mod.hash or current(p)!=mod.hash:raise ValueError('模组已更新或被编辑，已跳过还原以保留你的更改')
 base=state['original']
 if not re.fullmatch('[a-f0-9]{64}',base):raise ValueError('备份索引无效')
 raw=(ticket(p)/(base+'.bak')).read_bytes()
 if digest(raw)!=base:raise ValueError('备份校验失败')
 atom(p,raw,mod.hash)
 return True

