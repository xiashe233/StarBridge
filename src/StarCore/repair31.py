"""Restore a matching original package's missing FF14 assets. No replacements."""
from pathlib import Path
import tempfile,os,re,uuid
import hub,library,bundle31
from bundle31 import check
# Config, scripts, plug-ins and archives can never be restoration targets.
ASSETS={'.tex','.mdl','.mtrl','.atex','.avfx','.pap','.tmb','.scd','.sklb','.skp',
        '.pbd','.phyb','.eid','.imc','.vfx','.skeleton','.shpk','.shcd','.eqdp',
        '.eqp','.cmp','.gmp','.est','.lgb','.sgb','.uld','.phy','.mcb','.mbin',
        '.tlg','.tlt','.fdt','.exd','.exh','.svb','.lmp','.wtd','.stb','.dic'}
def references(m):
 out={}
 for o in hub.maps(m):
  for game,rel in (o.get('Files') or {}).items():
   game,rel=hub.safe(game),hub.safe(rel)
   first,second=Path(game).suffix.lower(),Path(rel).suffix.lower()
   if first in ASSETS and second in (first,'','.bin','.dat'):
    key=rel.casefold()
    if key not in out:out[key]=(rel,set())
    out[key][1].add(game.casefold())
 return out
def dest(base,rel,create=False):
 path=base
 for part in hub.safe(rel).split('/')[:-1]:
  path=path/part
  check(not library.linked(path) and path.resolve().is_relative_to(base.resolve()),'恢复路径中有链接，已停止')
  if create:path.mkdir(exist_ok=True)
  check(not path.exists() or path.is_dir(),'恢复路径被文件占用')
 f=base/rel
 check(not library.linked(f) and f.resolve().is_relative_to(base.resolve()),'恢复目标越界或包含链接')
 return f
def installed_pack(md):
 # An in-place update keeps the folder name of the first package. The digest
 # of the package that is really installed is recorded in updated.json.
 try:
  value=hub.read((library.ticket(md.p)/'updated.json').read_bytes())['pack']
  return value if re.fullmatch('[0-9a-f]{64}',value) else ''
 except Exception:return ''
def process(md,m,pack,q,report):
 check(pack.suffix.lower()=='.pmp','请选择同一模组同一版本的原始 PMP 文件')
 base=md.p.parent
 key=base.name
 report('校验原始包、模组标识和资源对应关系')
 with tempfile.TemporaryDirectory(prefix='.star-repair-',dir=base.parent) as tmp:
  stage=Path(tmp)/'mod';stage.mkdir()
  initial=bundle31.stamp(pack)
  real=bundle31.normal(pack,Path(tmp),'',report)
  digest=bundle31.signature(real)
  original=hub.unpack(real,stage)
  check(bundle31.stamp(pack)==initial,'原始包有变化，请重试')
  saved=re.match(r'^Star_([0-9a-f]{12})_',key)
  if saved:
   current=installed_pack(md)
   check(digest==current if current else saved[1]==digest[:12],'与星匣安装时的包不一致，请重新选择当时的原始 PMP')
  else:
   check(uuid.UUID(m['Identifier'])==uuid.UUID(original['Identifier']) and all((m.get(field) or '')==(original.get(field) or '') for field in ['Author','Version']),'作者、标识或版本不匹配，无法确认这是原始 PMP')
  orig=references(original)
  plan=[]
  for idx,(rel,(name,uses)) in enumerate(sorted(references(m).items())):
   if rel not in orig or orig[rel][1]!=uses:continue
   if dest(base,name).exists():continue
   src=dest(stage,orig[rel][0])
   if src.is_file() and src.stat().st_size>0:plan.append((name,src))
  check(plan,'此原包中没有可安全补回的缺失资源，请核对版本或重新体检')
  paths=[entry[0] for entry in plan]
  tag=library.digest(hub.encode([str(base),str(pack),digest,md.hash,paths]))
  check(library.current(md.p)==md.hash,'模组配置已修改，请重新体检')
  if q['op']=='repairPreview':
   return dict(paths=paths,tag=tag,msg=f'已核对原包，可补回 {len(plan)} 个缺失资源。保留现有文件、译文和选项。')
  check(q.get('tag')==tag,'文件或资源清单已变更，请重新预览')
  backup=library.DATA/'修复记录'/uuid.uuid4().hex
  raw=md.p.read_bytes()
  check(library.digest(raw)==md.hash,'配置已变化，请重新体检')
  library.atom(backup/'meta.json.bak',raw)
  library.atom(backup/'plan.json',hub.encode(dict(time=hub.stamp(),folder=key,paths=paths,source=digest)))
  count=0
  try:
   for name,src in plan:
    report('恢复资源  '+name[:70])
    target=dest(base,name,True)
    check(not target.exists(),'文件已存在，请重新体检')
    # The staging folder is on the same filesystem. Windows rename
    # fails if the destination appeared between the check and this call.
    if os.name=='nt':src.rename(target)
    else:os.link(src,target)
    count+=1
  except (OSError,ValueError) as ex:
   if not count:raise
   return dict(reload=[key],paths=paths[:count],refresh=True,failed=True,msg=f'补回 {count} 个资源后停止，请重新体检。{str(ex)[:95]}')
  return dict(reload=[key],paths=paths,refresh=True,msg=f'已补回 {count} 个缺失资源，未覆盖现有文件。')
