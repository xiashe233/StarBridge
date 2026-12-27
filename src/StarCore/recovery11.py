"""Only propose packages that pass the same validation used by manual repair."""
import shutil
import tempfile
import zipfile
from pathlib import Path
from collections import defaultdict
import library
import hub
import bundle31
import repair31
import firstuse

def remember(folder,source,keep):
    if source.suffix.lower()!='.pmp':
        return
    if keep:
        target=library.DATA/'原包归档'
        target.mkdir(exist_ok=True)
        dest=target/(bundle31.signature(source)+'.pmp')
        if not dest.exists():
            with tempfile.TemporaryDirectory(dir=target) as tmp:
                copy=Path(tmp)/'original.pmp'
                shutil.copyfile(source,copy)
                if bundle31.signature(copy)!=dest.stem:
                    raise ValueError('归档时源文件变化')
                copy.rename(dest)
        source=dest
    library.atom(library.ticket(folder/'meta.json')/'source.json',hub.encode(str(source)))

def candidates(mods,missing,q,report):
    if not missing:
        return
    folders=[library.DATA/f for f in ('原包归档','撤销备份','模组备份','导出','升级副本')]
    files=set()
    for row in missing:
        md,_=mods[row['folder']]
        record=library.ticket(md.p)/'source.json'
        try:
            value=firstuse.clean(hub.read(record.read_bytes()))
            if value:
                files.add(Path(value))
        except (OSError,ValueError):
            pass
    for field in ('drop','searchDir'):
        value=firstuse.clean(q.get(field))
        if value:
            folders.extend([Path(value),Path(value)/'星匣已安装'])
    for folder in folders:
        try:
            if folder!=folder.parent and not library.linked(folder):
                files.update(folder.glob('*.pmp'))
        except OSError:
            continue
    hits=defaultdict(list)
    identifiers=defaultdict(list)
    for row in missing:
        key=row['folder']
        identifiers[mods[key][1]['Identifier']].append(key)
    for path in sorted(files):
        try:
            if path.suffix.lower()!='.pmp' or not path.is_file() or library.linked(path) or path.stat().st_size>hub.LIMIT:
                continue
            report('核对原包  '+path.name[:52])
            with tempfile.TemporaryDirectory() as tmp:
                real=bundle31.normal(path,Path(tmp),'',report)
                with zipfile.ZipFile(real) as z:
                    entries=hub.entries(z)
                    meta=next(v for k,v in entries.items() if k=='meta.json' or k.endswith('/meta.json'))
                    m=hub.read(z.read(meta))
                    keys=identifiers.get(m.get('Identifier'),[])
                    if m.get('FileVersion') in (1,2,3):
                        prefix='Star_'+bundle31.signature(real)[:12]+'_'
                        keys=[row['folder'] for row in missing if row['folder'].startswith(prefix)]
                    for key in keys:
                        hits[key].append(path)
        except Exception:
            continue
    for row in missing:
        key=row['folder']
        md,m=mods[key]
        valid=[]
        for path in hits[key]:
            try:
                review=repair31.process(md,m,path,{'op':'repairPreview'},report)
                valid.append((path,review))
                if key.startswith('Star_'):
                    break
            except Exception:
                continue
        if len(valid)==1:
            path,review=valid[0]
            row.update(file=str(path),tag=review['tag'],count=len(review['paths']))
        elif valid:
            row['reason']='匹配到多个包，请手选安装时的版本。'

def batch(root,plans,load,report):
    if not 1<=len(plans)<=250:
        raise ValueError('每批可修复 1 到 250 个模组')
    reload=[]
    details=[]
    total=0
    for row in plans:
        k=row['folder']
        try:
            md,m=load(root,k)
            pack=Path(row['file'])
            if not pack.is_file() or library.linked(pack):
                raise ValueError('原包已移动，请重新体检')
            result=repair31.process(md,m,pack,dict(op='repair',tag=row['tag']),report)
            reload.extend(result['reload'])
            total+=len(result['paths'])
            details.append(md.name+'   '+result['msg'])
        except Exception as exc:
            details.append(k+'   跳过 · '+str(exc)[:96])
    return dict(reload=reload,details=details,refresh=True,
                msg=f'已补回 {total} 个文件，跳过 {len(plans)-len(reload)} 个模组。')
