"""腾讯混元翻译模型 Hy-MT2 1.8B，在本机用 llama.cpp 运行。只在翻译时启动，用完即关。"""
import json,os,re,secrets,socket,subprocess,sys,time,urllib.request
from pathlib import Path
FOLDER='hy-mt2-1.8b'
FILE='Hy-MT2-1.8B-Q4_K_M.gguf'
SIZE=1133080448
# Set by core for one job. NOTE is shown to the user with the result.
ON=False
NOTE=''
OPENER=urllib.request.build_opener(urllib.request.ProxyHandler({}))
def ready(data):
 f=data/FOLDER/FILE
 try:return not f.is_symlink() and f.stat().st_size==SIZE
 except OSError:return False
def program(res):return res/'llama'/('llama-server.exe' if os.name=='nt' else 'llama-server')
def threads():
 # Half of the logical cores, so the game keeps the rest.
 return max(2,min(6,(os.cpu_count() or 4)//2))
class Server:
 def __init__(self,data,res,stop):
  if not ready(data):raise RuntimeError('腾讯模型缺失或不完整，请在「系统设置 → 翻译方式」重新下载。')
  exe=program(res)
  if not exe.is_file():raise RuntimeError('缺少 '+exe.name+'，请完整解压插件。')
  with socket.socket() as s:s.bind(('127.0.0.1',0));self.port=s.getsockname()[1]
  self.key=secrets.token_hex(16);self.log=data/'腾讯模型日志.txt'
  n=str(threads())
  # The model is given by file name only. A user name with Chinese letters in the path does no harm this way.
  args=[str(exe),'-m',FILE,'--host','127.0.0.1','--port',str(self.port),'-c','4096','-np','1','-t',n,'-tb',n,'--prio','-1','--jinja','--offline','--no-slots','--no-webui','--no-warmup']
  flags=dict(creationflags=0x08000000|0x00004000) if os.name=='nt' else {}
  env={**os.environ,'LLAMA_API_KEY':self.key}
  self.out=self.log.open('wb')
  try:self.proc=subprocess.Popen(args,cwd=data/FOLDER,stdin=subprocess.DEVNULL,stdout=self.out,stderr=self.out,env=env,**flags)
  except OSError as ex:self.out.close();raise RuntimeError('腾讯模型启动失败  '+str(ex)[:120]) from None
  try:
   end=time.monotonic()+90
   while True:
    if stop.is_set():raise RuntimeError('已取消')
    if self.proc.poll() is not None:raise RuntimeError('腾讯模型没能启动（代码 '+hex(self.proc.returncode&0xffffffff)+'）。电脑可能内存不足，或处理器不支持 AVX2。')
    try:
     with OPENER.open(f'http://127.0.0.1:{self.port}/health',timeout=2) as r:
      if r.status==200:break
    except OSError:pass
    if time.monotonic()>end:raise RuntimeError('腾讯模型启动太久，已放弃。')
    time.sleep(.2)
  except BaseException:self.close();raise
 def ask(self,text,glossary):
  head='参考下面的翻译：\n'+''.join(f'{a} 翻译成 {b}\n' for a,b in glossary.items())+'\n' if glossary else ''
  prompt=head+'将以下文本翻译为中文，注意只需要输出翻译后的结果，不要额外解释：\n\n'+text
  body=dict(messages=[dict(role='user',content=prompt)],temperature=0,repeat_penalty=1.05,max_tokens=min(1500,len(text)+80),cache_prompt=True)
  req=urllib.request.Request(f'http://127.0.0.1:{self.port}/v1/chat/completions',json.dumps(body,ensure_ascii=False).encode(),{'Content-Type':'application/json','Authorization':'Bearer '+self.key})
  try:
   with OPENER.open(req,timeout=240) as r:choice=json.loads(r.read())['choices'][0]
  except (OSError,ValueError,KeyError,IndexError) as ex:
   if self.proc.poll() is not None:raise RuntimeError('腾讯模型中途退出，可能是内存不足。') from None
   raise RuntimeError('腾讯模型没有正常回答  '+type(ex).__name__) from None
  return '' if choice.get('finish_reason')=='length' else str(choice['message']['content'] or '').strip()
 def close(self):
  try:
   if self.proc.poll() is None:self.proc.kill()
   self.proc.wait(10)
  except (OSError,subprocess.SubprocessError):pass
  self.out.close()
