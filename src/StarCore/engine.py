import os, sys, re, json, sqlite3, urllib.request,urllib.error,urllib.parse, threading,time
from pathlib import Path
import socket,ssl,http.client
from terms import TERMS
import names,wear15,hymt
APP=Path(sys.executable if getattr(sys,'frozen',False) else __file__).resolve().parent
RES=Path(getattr(sys,'_MEIPASS',APP))
DATA=APP/'汉化数据'
SMART=False
def analogues(memory,queue):
 colors={'black':'黑','white':'白','red':'红','gold':'金','silver':'银','blue':'蓝','green':'绿','pink':'粉','purple':'紫','yellow':'黄'}
 pattern=re.compile(r'\b('+'|'.join(colors)+r')\b',re.I)
 templates={}
 for s,t in memory.items():
  matches=pattern.findall(s)
  if len(matches)!=1 or len(s.split())<2:continue
  a=colors[matches[0].lower()]+'色'
  if t.count(a)!=1:continue
  k=pattern.sub('{}',s.lower())
  templates.setdefault(k,set()).add(t.replace(a,'\u0000'))
 result={}
 for s in queue:
  matches=pattern.findall(s)
  if len(matches)!=1:continue
  opts=templates.get(pattern.sub('{}',s.lower()),set())
  if len(opts)==1:result[s]=next(iter(opts)).replace('\u0000',colors[matches[0].lower()]+'色')
 return result
def init():
 DATA.mkdir(exist_ok=True)
 p=DATA/'自定义术语.json'
 if not p.exists():p.write_text(json.dumps({'Hide Horns':'隐藏龙角','Breast Size':'胸部大小','Bibo+':'Bibo+'},ensure_ascii=False,indent=2),encoding='utf-8')
 return p
CJK=re.compile(r'[\u3400-\u9fff\u3040-\u30ff\uac00-\ud7af]')
ENG=re.compile('[A-Za-z]{2}')
PROTECTED=re.compile(r"""https?://[^\s<>\[\]（）]+|www\.[^\s]+|[\w.+-]+@[\w.-]+\.[a-z]+|\b[A-Z]:[\\/][^\r\n]*|(?:[\w.+-]+[\\/]){2,}[\w.+/-]+|[\w.-]+\.(?:tex|mdl|mtrl|pmp|ttmp2?|zip|rar|png|dds|json|tmb|pap|exe)\b|\{[^{}\n]*\}|<[^<>\n]*>|%[a-zA-Z0-9$]+|`[^`\n]+`|\b(?:Bibo\s*\+?|YAB\+?|Yet Another Body\+?|LavaBod\+?|Rue\+?|LaRue\+?|Gen\s*[23]|TBSE\w*|Lithe\+?|Nymph\+?|Glamourer|Penumbra|Dalamud|TexTools|Anamnesis|Customize\+?|Mare Synchronos|FFXIV|FF14|XIVLauncher|SFW|NSFW|NPCs?|Yiggle|Yanilla|Omoi|Tre\+?|B[n&]W|IVCS|DT|EW|Dawntrail|Endwalker|ReShade|Discord|Gumroad|Ko-fi|Patreon|XMA|LTM|STN|OBS|XXL|XL|XS|[vx]?\d+\.\d+(?:\.\d+)*)(?![\w+])|\b(?:[A-Z]\d+\w*)\b|(?<![\w])(?:"""+wear15.KEEP+r""")(?![\w+])""",re.I)
def clean(x):
 x=x.replace('▁','').replace('\u200b','').strip()
 x=re.sub(r'(?<=[\u3400-\u9fff])\s+(?=[\u3400-\u9fff，。、！？：；])','',x)
 x=re.sub(r'(?<=[\u3400-\u9fff])\s*([.,!?;:])(?=\s|$)',lambda m:dict(zip('.,!?;:','。，！？；：'))[m[1]],x)
 for a,b in [('喇叭','龙角'),('模具','模组'),('头部齿轮','头部装备'),('光光环','光环'),('尾巴巴','尾巴')]:x=x.replace(a,b)
 x=re.sub(r'(?<=[，。！？]) +(?=[\u3400-\u9fff])','',x)
 x=re.sub(r'(?<=[\u3400-\u9fff])mod(?=[\u3400-\u9fff])','模组',x,flags=re.I)
 return x
class Cancelled(Exception):pass
def guard(stop):
 if stop.is_set():raise Cancelled()
def offline_path():
 import hashlib
 path=DATA/'offline-en-zh-1.9'
 checks={
  'model.bin':'1a039114d9456b6528fabb65b455b6f156319634a0f984b1f6018f7737d67598',
  'config.json':'3a8660f12559a223969532ff191e5e6f50d4ff24164517edbd6a5090dc5144c6',
  'sentencepiece.model':'872224b85a11edc9d769a94949fd387b67ea85b50708db9f91f32f5b497a9af3',
  'shared_vocabulary.json':'c0b6e24705ec0489d5b810de365959c1013aecd644cfeca161b54ea1df6a7dc0'}
 try:
  if path.is_symlink() or path.is_junction():raise ValueError('模型目录不可用')
  for k,h in checks.items():
   f=path/k
   if f.is_symlink() or not f.is_file():raise OSError()
   with f.open('rb') as stream:
    if hashlib.file_digest(stream,'sha256').hexdigest()!=h:raise OSError()
 except OSError:raise ValueError('请在「系统设置 → 翻译方式」下载或重新导入离线模型，或改用 API。') from None
 return path
class Local:
 def __init__(self):
  import ctranslate2,sentencepiece
  path=offline_path()
  self.tok=sentencepiece.SentencePieceProcessor(model_proto=(path/'sentencepiece.model').read_bytes())
  self.tr=ctranslate2.Translator(str(path),device='cpu',compute_type='int8',intra_threads=min(5,os.cpu_count() or 2))
 def run(self,ls):
  toks=self.tok.encode(ls,out_type=str)
  out=self.tr.translate_batch(toks,beam_size=3,max_input_length=512,max_decoding_length=300,repetition_penalty=1.05,no_repeat_ngram_size=5)
  return [clean(self.tok.decode(r.hypotheses[0])) for r in out]
class NoRedirect(urllib.request.HTTPRedirectHandler):
 def redirect_request(self,*args,**kwargs):return None
def validate_api(cfg):
 url,model,key=cfg
 p=urllib.parse.urlsplit(url)
 if p.username or p.password or p.query or p.fragment or not p.hostname:raise ValueError('请输入完整的接口地址，密钥请填在单独的输入框。')
 local=p.hostname in {'localhost','127.0.0.1','::1'}
 if p.scheme!='https' and not (local and p.scheme=='http'):raise ValueError('外部接口须使用 HTTPS。本机接口可用 HTTP。')
 if not model:raise ValueError('请填写模型名。')
 if not local and not key:raise ValueError('请填写 API 密钥。密钥仅在本次运行期间使用。')
 if key and (not key.isascii() or not key.isprintable() or ' ' in key):raise ValueError('密钥中含空格或特殊字符。请只粘贴 API Key，不要加 Bearer。')
 if not p.path.endswith('/chat/completions'):raise ValueError('接口地址应以 /chat/completions 结尾。')
 return p.hostname
def network_error(ex):
 if isinstance(ex,urllib.error.HTTPError):
  code=ex.code
  notes={400:'请求格式错误，请核对模型及接口兼容性。',401:'认证失败，请核对所选服务的 API Key。',402:'账户余额不足，请查看 API 平台余额。',403:'请求被拒绝，请检查接口权限和网络限制。',404:'找不到接口或模型，请核对地址和模型名。',407:'代理服务器要求认证，请检查系统代理。',408:'服务端等待超时，请稍后重试。',413:'发送的内容过长。',422:'接口参数不兼容，请核对模型名。',429:'请求过于频繁，请稍后重试。',500:'服务端异常，请稍后重试。',502:'网关异常，请稍后重试。',503:'接口繁忙，请稍后重试。',504:'网关超时，请稍后重试。'}
  return f'HTTP {code}  '+notes.get(code,'服务要求重定向，已停止发送。请填写最终地址。' if 300<=code<400 else '请检查接口服务状态。')
 err=getattr(ex,'reason',ex)
 code=getattr(err,'winerror',None) or getattr(err,'errno',None)
 if isinstance(err,ssl.SSLCertVerificationError):
  return f'HTTPS 证书校验失败（{err.verify_code}）。请核对电脑时间、系统证书及代理设置。'
 if isinstance(err,ssl.SSLError):return 'TLS 加密连接失败，请检查代理和 HTTPS 连接。'
 if isinstance(err,socket.gaierror):return 'DNS 域名解析失败，请检查网络和 DNS 设置。'
 if isinstance(err,TimeoutError) or code==10060:return '连接或等待响应超时。请先测试连接，再用一个模组重试。'
 if 'tunnel connection failed' in str(err).lower():return '无法通过代理建立 HTTPS 连接，请检查系统代理设置。'
 if isinstance(err,PermissionError) or code==10013:return '系统拒绝网络访问，请检查星译的联网权限。'
 if isinstance(err,ConnectionRefusedError):return '连接被拒绝，请检查服务是否启动，以及接口和代理端口。'
 if isinstance(err,(ConnectionError,http.client.IncompleteRead)) or code in (10053,10054):return '连接中途断开，请检查网络或代理后重试。'
 return '无法连接接口（'+type(err).__name__+(f' {code}' if isinstance(code,int) else '')+'）。请检查网络或代理。'
def request_json(req,timeout):
 try:
  with urllib.request.build_opener(NoRedirect()).open(req,timeout=timeout) as response:
   return json.loads(response.read(2_000_000))
 except (OSError,http.client.HTTPException) as ex:raise RuntimeError(network_error(ex)) from None
 except (UnicodeError,ValueError):raise RuntimeError('服务响应不是有效的 JSON，请核对 API 地址和代理。') from None
def check_models(cfg):
 validate_api(cfg)
 url,model,key=cfg
 headers={'Authorization':'Bearer '+key} if key else {}
 req=urllib.request.Request(url.removesuffix('/chat/completions')+'/models',headers=headers)
 obj=request_json(req,15)
 if not isinstance(obj,dict) or not isinstance(obj.get('data'),list):raise RuntimeError('已连接，但模型列表格式不兼容。')
 if not any(isinstance(m,dict) and m.get('id')==model for m in obj['data']):
  raise RuntimeError('已连通，但模型列表中没有当前模型名。请核对模型名或别名。')
 return '已连通，模型列表包含所选模型。尚未测试翻译或余额。'
class Mismatch(RuntimeError):pass
def cloud(cfg,ls,user=None,note=''):
 url,model,key=cfg
 host=validate_api(cfg)
 payload={'glossary':names.glossary(ls,user or {}),'texts':ls}
 data={'model':model,'messages':[{'role':'system','content':names.PROMPT+note},{'role':'user','content':json.dumps(payload,ensure_ascii=False)}],'stream':False}
 if host=='api.deepseek.com' and model.startswith('deepseek-'):data['thinking']={'type':'disabled'}
 headers={'Content-Type':'application/json'}
 if key:headers['Authorization']='Bearer '+key
 req=urllib.request.Request(url,data=json.dumps(data,ensure_ascii=False).encode(),headers=headers)
 obj=request_json(req,120)
 if isinstance(obj,dict) and isinstance(obj.get('usage'),dict):
  u=obj['usage']
  try:
   with (DATA/'用量.jsonl').open('a',encoding='utf8') as f:f.write(json.dumps([int(time.time()),model,int(u.get('prompt_tokens',0)),int(u.get('completion_tokens',0))])+'\n')
  except (OSError,TypeError,ValueError):pass
 try:
  answer=obj['choices'][0]['message']['content'].strip()
  answer=re.sub(r'^```(?:json)?\s*|\s*```$','',answer,flags=re.I)
  out=json.loads(answer)
  if isinstance(out,dict):out=out['translations']
  if not isinstance(out,list) or len(out)!=len(ls):raise ValueError()
  for a,b in zip(ls,out):
   if not isinstance(b,str) or not b.strip() or len(b)>len(a)*4+40 or re.search(r'[\x00-\x1f]|https?://',b):raise ValueError()
  if key and len(key)>=8 and any(key in x for x in out):raise ValueError()
  return [clean(x) for x in out]
 except Exception:raise Mismatch('接口没有按要求返回等长译文数组。本轮未写入模组。') from None
def cloud_batch(cfg,ls,user,stop):
 # One odd line must not cost the whole batch. Ask again in halves before giving up.
 try:out=cloud(cfg,ls,user)
 except Mismatch:
  if len(ls)==1:raise
  guard(stop);half=len(ls)//2
  return cloud_batch(cfg,ls[:half],user,stop)+cloud_batch(cfg,ls[half:],user,stop)
 for i,(a,b) in enumerate(zip(ls,out)):
  if not names.intact(a,b):
   guard(stop)
   try:out[i]=around(a,lambda x:cloud(cfg,[x],user)[0])
   except RuntimeError:out[i]=a
 bad=[]
 for i,(a,b) in enumerate(zip(ls,out)):
  out[i],ok=names.repair(a,b)
  if not ok:bad.append(i)
 if bad:
  guard(stop)
  try:again=cloud(cfg,[ls[i] for i in bad],user,'\n\n上一次的译文漏掉了 glossary 里的种族名。这次每条都必须写出对应的官方译名。')
  except RuntimeError:again=[]
  for i,b in zip(bad,again):
   fixed,ok=names.repair(ls[i],b)
   if ok:out[i]=fixed
 return out

def splitlong(s,limit=300):
 while len(s)>limit:
  i=max(s.rfind(a,0,limit-5) for a in ['. ','! ','? ','; '])
  if i<limit*.3:i=s.rfind(' ',0,limit-5)
  if i<1:i=limit-6
  yield s[:i+1]
  s=s[i+1:]
 if s:yield s
def memories():
 path=DATA/'缓存.sqlite'
 if not path.exists():return {}
 db=sqlite3.connect(path,timeout=3)
 try:
  if not db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='cache'").fetchone():return {}
  return dict(db.execute("SELECT src,dst FROM cache WHERE k LIKE 'api2:%' ORDER BY rowid"))
 finally:db.close()
LINK={'with':'（带','without':'（不带','for':'（适用于','and':'和','&':'和','or':'或'}
NUMBERS={'one':'1','two':'2','three':'3','four':'4','five':'5','six':'6','seven':'7','eight':'8','nine':'9','ten':'10'}
def same_numbers(src,dst):
 """Every number survives. A Chinese numeral or an English number word is fine."""
 a=re.findall(r'\d+',src);b=re.findall(r'\d+',dst)
 for x in list(b):
  if x in a:a.remove(x);b.remove(x)
 words=[NUMBERS[w] for w in re.findall('[a-z]+',src.casefold()) if w in NUMBERS]
 return all(x in '1 2 3 4 5 6 7 8 9 10'.split() and '一二三四五六七八九十'[int(x)-1] in dst.replace('两','二') for x in a) and all(x in words for x in b)
def sound(src,dst):
 """A whole translated line may be used only if names, links and numbers came through."""
 if not dst or not CJK.search(dst) or len(dst)>len(src)*3+12 or '\n' in dst or re.search(r'(.{2,})\1\1\1',dst):return False
 flat=re.sub(r'\s','',names.norm(dst)).casefold()
 return names.intact(src,dst) and all(re.sub(r'\s','',names.norm(m[0])).casefold() in flat for m in PROTECTED.finditer(src)) and same_numbers(src,dst)
def around(src,run):
 """Last resort. The names stay where they are and only the text between them is translated."""
 cuts=[(a,b,src[a:b]) for a,b in names.locks(src)]+[(*m.span(),m[0]) for m in PROTECTED.finditer(src)]+list(names.spans(src))
 out='';pos=0
 for a,b,text in sorted(cuts,key=lambda c:(c[0],-c[1]))+[(len(src),len(src),'')]:
  if a<pos:continue
  gap=src[pos:a];core=gap.strip()
  if ENG.search(core):
   zh=run(core)
   if not zh or not CJK.search(zh) or '\n' in zh or len(zh)>len(core)*3+12 or not same_numbers(core,zh):return src
   gap=gap.replace(core,zh)
  out+=gap+text;pos=b
 return out
class Engine:
 def __init__(self):
  self.local=None
  self.server=None
 def load(self):
  terms=json.loads(init().read_text(encoding='utf-8-sig'))
  if not isinstance(terms,dict) or any(not isinstance(k,str) or not isinstance(v,str) or not k.strip() or not v.strip() for k,v in terms.items()):raise ValueError('自定义术语.json 应为英文到中文的一一对应表。')
  names.load(RES/'ffnames.json')
  self.user={k.strip():v.strip() for k,v in terms.items()}
  names.FREE={names.norm(k).casefold() for k,v in self.user.items() if k!=v};names.locks.cache_clear()
  self.terms={**names.EXACT,**TERMS,**wear15.BOTH,**names.RACE,**{k.casefold():v for k,v in self.user.items()}}
 def hunyuan(self,s,stop):
  """One line through the Tencent model, with the known words as a glossary."""
  def run(x):return clean(self.server.ask(x,names.glossary([x],self.user)))
  dst,ok=names.repair(s,run(s))
  if ok and sound(s,dst):return dst
  guard(stop)
  return around(s,run)
 def short(self,s):
  """Names made only of known words need no model."""
  if '\n' in s or len(s.split())>6 or re.search(r"[.!?]\s*$",s):return None
  parts=self.plan(s)
  return parts if not any(use for use,_ in parts) else None
 def whole(self,s):
  """API plan. Keep each line in one piece, because the model needs the context."""
  parts=[]
  for line in s.splitlines(keepends=True):
   body=line.rstrip('\r\n');tail=line[len(body):];core=body.strip()
   k=names.norm(core).casefold()
   if not core or CJK.search(core) or not ENG.search(core) or PROTECTED.fullmatch(core):parts.append((False,body))
   elif k in self.terms and k!='aura':parts.append((False,body.replace(core,self.terms[k])))
   else:
    pos=0;parts.append((False,body[:len(body)-len(body.lstrip())]));body=body.strip()
    for m in [*re.finditer(r'https?://[^\s<>\[\]（）]+|www\.[^\s]+',body),None]:
     text=body[pos:m.start()] if m else body[pos:]
     for piece in splitlong(text,900):
      part=piece.strip()
      if not ENG.search(part):parts.append((False,piece));continue
      lead=len(piece)-len(piece.lstrip());parts+=[(False,piece[:lead]),(True,part),(False,piece[lead+len(part):])]
     if m:parts.append((False,m[0]));pos=m.end()
   parts.append((False,tail))
  return [p for p in parts if p[1]]
 def plan(self,s):
  parts=[]
  def literal(x):
   if x:parts.append((False,x))
  def word(x):
   if not x:return
   if x.strip()!=x:
    if not x.strip():literal(x);return
    literal(x[:len(x)-len(x.lstrip())]);word(x.strip());literal(x[len(x.rstrip()):]);return
   k=names.norm(x).casefold()
   if k in self.terms:literal(self.terms[k]);return
   if not ENG.search(x) or re.fullmatch(r'(?:[IVX]+|[A-Z]{2,5}\+?|[a-zA-Z]\d+)',x):literal(x);return
   m=re.fullmatch(r'([^a-zA-Z]*)([a-zA-Z].*?[a-zA-Z+])([^a-zA-Z]*)',x,re.S)
   if m and (m[1] or m[3]):literal(m[1]);word(m[2]);literal('。' if m[3]=='.' else m[3]);return
   for start,t in [('requires ','需要 '),('require ','需要 '),('replaces ','替换 '),('hide ','隐藏'),('show ','显示'),('remove ','移除'),('without ','不带'),('with ','带'),('no ','无'),('enable ','启用'),('disable ','禁用'),('only ','仅')]:
    if k.startswith(start) and k[len(start):] in self.terms:literal(t+self.terms[k[len(start):]]);return
   for end,t in [(' only','限定'),(' options','选项'),(' toggles','开关'),(' size','大小'),(' sizes','大小'),(' color','颜色'),(' texture','贴图')]:
    if k.endswith(end) and k[:-len(end)] in self.terms:literal(self.terms[k[:-len(end)]]+t);return
   made=compose(x)
   if made:literal(made);return
   if k in {'requires','require','required for','requires the'}:literal('需要');return
   if k in {'and','or','for','first','and the','only for','please install','works with','compatible with','based on','to','by','using','plus','for the','from','the','not','please use','please install the'}:
    literal({'and':'和','or':'或','for':'适用于','first':'优先','and the':'和','only for':'仅适用于','please install':'请安装','works with':'兼容','compatible with':'兼容','based on':'基于','to':'至','by':'作者','using':'使用','plus':'加','for the':'适用于','from':'来自','the':'','not':'不','please use':'请使用','please install the':'请安装'}[k]);return
   if k=='replaces':literal('替换');return
   if k in {'with','without'}:literal('带' if k=='with' else '不带');return
   parts.append((True,x))
  def compose(x):
   """Short names made only of known words are put together here, the model has nothing to add."""
   raw=names.norm(x).split();low=[w.casefold() for w in raw]
   if not 1<len(raw)<=8:return None
   out=[];i=0
   while i<len(raw):
    if low[i]=='no' and i<len(raw)-1:out.append('无');i+=1;continue
    if low[i] in LINK and 0<i<len(raw)-1:out.append(LINK[low[i]]);i+=1;continue
    if re.fullmatch(r'\d+|[B-HJ-Z]|[A-Z]{2,3}\+?',raw[i]) and low[i] not in self.terms:out.append(' '+raw[i]+' ');i+=1;continue
    for n in range(min(5,len(raw)-i),0,-1):
     zh=self.terms.get(' '.join(low[i:i+n]))
     if zh:out.append(zh);i+=n;break
    else:return None
   side='（' in ''.join(out)
   return re.sub(r' +',' ',''.join(out)+('）' if side else '')).strip() if ''.join(out).count('（')<=1 else None
  def segment(x):
   if not x:return
   pos=0;held=names.locks(x)
   if held:
    for a,b in held:
     segment2(x[pos:a]);literal(x[a:b]);pos=b
     owned=re.match(r"['’]s\b\s*",x[b:])
     if owned:literal('的');pos=b+owned.end()
    segment2(x[pos:]);return
   segment2(x)
  def segment2(x):
   if not x:return
   if CJK.search(x) or not ENG.search(x):literal(x);return
   if x.strip().casefold() in self.terms:word(x);return
   pos=0
   for m in PROTECTED.finditer(x):
    phrase(x[pos:m.start()]);literal(m[0]);pos=m.end()
   phrase(x[pos:])
  def phrase(s):
   made=compose(s.strip()) if s.strip() else None
   if made:literal(s[:len(s)-len(s.lstrip())]+made+s[len(s.rstrip()):]);return
   # The offline model cannot be told a glossary, so official names are put in directly.
   pos=0
   for a,b,zh in names.spans(s):
    pieces(s[pos:a]);literal(zh);pos=b
   pieces(s[pos:])
  def pieces(s):
   for item in re.split(r'(\s+[-–—|•·+]+\s+|[\[\]()|/\\]+|:\s+|[ \t]{2,})',s):
    for part in splitlong(item):word(part)
  for line in s.splitlines(keepends=True):
   segment(line.rstrip('\r\n'));literal(line[len(line.rstrip('\r\n')):])
  return parts
 def translate(self,strings,cfg,stop,progress,dictionary_only=False):
  self.load()
  fine=cfg is None and hymt.ON and not dictionary_only
  if fine and not hymt.ready(DATA):fine=False;hymt.NOTE='没有找到腾讯模型，这次用的是小模型。'
  make=(lambda s:self.short(s) or self.whole(s)) if fine else self.plan if cfg is None else self.whole
  plans={s:[(False,self.terms[names.norm(s).casefold()])] if s==s.strip() and names.norm(s).casefold() in self.terms and (cfg is None or s.casefold()!='aura') else make(s) for s in dict.fromkeys(strings)}
  namespace='hy-mt2-1.8b-1' if fine else 'local-1.9-3' if cfg is None else 'api2:'+cfg[0]+'|'+cfg[1]
  db=sqlite3.connect(DATA/'缓存.sqlite',timeout=10)
  try:
   db.execute('CREATE TABLE IF NOT EXISTS cache(k TEXT,src TEXT,dst TEXT,PRIMARY KEY(k,src))')
   lookup=dict(db.execute('SELECT src,dst FROM cache WHERE k=?',(namespace,)))
   self.hits=0
   if cfg is None:
    memory=memories()
    if SMART and not fine:memory={**analogues(memory,{x for p in plans.values() for use,x in p if use}),**memory}
    self.hits=len({x for p in plans.values() for use,x in p if use and x in memory})
    lookup.update(memory)
   # Older translations with a wrong race name are corrected, or translated again.
   for k in [x for p in plans.values() for use,x in p if use and x in lookup]:
    if k in lookup:
     fixed,ok=names.repair(k,lookup[k])
     if ok and names.intact(k,fixed):lookup[k]=fixed
     else:del lookup[k]
   queue=list(dict.fromkeys(x for p in plans.values() for use,x in p if use and x not in lookup))
   if dictionary_only and cfg is None:queue=[]
   total=len(queue);progress(0,total)
   i=0
   while i<total:
    guard(stop);batch=[];size=0
    while i+len(batch)<total and len(batch)<12 and not (fine and batch) and (not batch or size+len(queue[i+len(batch)])<=3000):batch.append(queue[i+len(batch)]);size+=len(batch[-1])
    if fine:
     if self.server is None:
      try:self.server=hymt.Server(DATA,RES,stop)
      except RuntimeError as ex:
       guard(stop)
       # The small model can still do the job, but the user has to know about it.
       if not (DATA/'offline-en-zh-1.9'/'model.bin').is_file():raise
       hymt.ON=False;hymt.NOTE=str(ex)+' 这次改用了小模型。'
       return self.translate(strings,cfg,stop,progress,dictionary_only)
     vals=[self.hunyuan(batch[0],stop)]
    elif cfg is None:
     if self.local is None:self.local=Local()
     vals=self.local.run(batch)
    else:vals=cloud_batch(cfg,batch,self.user,stop)
    guard(stop)
    for src,dst in zip(batch,vals):
     if not dst or not CJK.search(dst) or (len(dst)>len(src)*3+12) or re.search(r'(.{2,})\1\1\1',dst):dst=src
     if not (same_numbers(src,dst) if fine else sorted(re.findall(r'\d+',src))==sorted(re.findall(r'\d+',dst))) or not names.intact(src,dst):dst=src
     lookup[src]=dst
     if dst!=src:db.execute('INSERT OR REPLACE INTO cache VALUES(?,?,?)',(namespace,src,dst))
    db.commit();i+=len(batch);progress(i,total)
   guard(stop)
   def join(s,p):
    text=''.join(lookup[x] if u else x for u,x in p)
    # Pieces were joined with the English spacing. Chinese needs none between words.
    return text if CJK.search(s) else re.sub(r'(?<=[\u3400-\u9fff]) +(?=[\u3400-\u9fff])','',text)
   return {s:join(s,p) for s,p in plans.items()}
  finally:
   if self.server:self.server.close();self.server=None
   db.close()

