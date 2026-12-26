"""Use the verified upstream portable archive without running an installer."""
from pathlib import Path
import hashlib
import tempfile
import urllib.request
import shutil
import zipfile
import hub
import library
import artisan

URL='https://github.com/TexTools/FFXIV_TexTools_UI/releases/download/v3.1.0.0/FFXIV_TexTools_v3.1.0.0.zip'
HASH='6228279efb2a0ee4a6330a32dc65a42d31883988b626a22626ea7a03d9941910'
SIZE=35173703

def cache():
    return library.DATA/'组件'/'TexTools-3.1.0.0.zip'

def verify(stream):
    if hashlib.file_digest(stream,'sha256').hexdigest()!=HASH:
        raise ValueError('转换组件校验失败，请重新下载官方 3.1.0.0 便携 ZIP')
    stream.seek(0)

def setup(source,report):
    target=cache()
    target.parent.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=target.parent) as tmp:
        stage=Path(tmp)/'component.zip'
        with (source.open('rb') if source else urllib.request.urlopen(URL,timeout=40)) as src,stage.open('xb') as dst:
            while block:=src.read(262144):
                dst.write(block)
                if dst.tell()>SIZE:
                    raise ValueError('文件大小不符，请选择官方便携包')
                report(f'准备转换组件  {dst.tell()*100//SIZE}%')
        with stage.open('rb') as stream:
            verify(stream)
        stage.replace(target)
    return dict(msg='转换组件已通过校验，可直接升级旧包。')

def prepare(run):
    if not cache().is_file():
        raise ValueError('请在「模组工坊 → 升级旧包」下载转换组件，或在设置中指定 TexTools 目录')
    with cache().open('rb') as stream:
        verify(stream)
        with zipfile.ZipFile(stream) as archive:
            for item in archive.infolist():
                if item.is_dir():
                    continue
                rel=hub.safe(item.filename)
                if rel=='ConsoleTools.exe.config':
                    rel='StarConvert.exe.config'
                elif rel.split('/')[0] not in ('lib','Resources','runtimes','x64','zh','en','converters'):
                    continue
                dest=run/rel
                dest.parent.mkdir(exist_ok=True,parents=True)
                with archive.open(item) as src,dest.open('xb') as dst:
                    shutil.copyfileobj(src,dst)

def upgrade_installed(md,m,game,tt,report):
    groups=m.get('Groups') or []
    if any(g.get('Type') not in ('Single','Multi') or g.get('Containers') for g in groups):
        raise ValueError('包含特殊分组，请改用工坊升级作者提供的原包')
    if any(o.get('Manipulations') or o.get('FileSwaps') for o in hub.maps(m)):
        raise ValueError('包含元数据或文件交换，请用作者原包升级，避免选项丢失')
    hub.verify(m,md.p.parent)
    output=library.DATA/'升级副本'
    output.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as tmp:
        tmp=Path(tmp)
        backup=tmp/'backup.pmp'
        report('备份并核对当前模组')
        artisan.pack([(md,m)],backup)
        with zipfile.ZipFile(backup) as original,zipfile.ZipFile(tmp/'source.pmp','x',zipfile.ZIP_DEFLATED) as old:
            files=hub.entries(original)
            meta=hub.read(original.read(files['meta.json']))
            default=meta.pop('DefaultData',{})
            parts=meta.pop('Groups',[])
            meta.update(FileVersion=3,Name=md.name+' · DT')
            meta.pop('Identifier',None)
            old.writestr('meta.json',hub.encode(meta))
            old.writestr('default_mod.json',hub.encode(default))
            for index,group in enumerate(parts):
                old.writestr(f'group_{index+1:03}.json',hub.encode(group))
            for key,info in files.items():
                if key=='meta.json':
                    continue
                with original.open(info) as src,old.open(info.filename,'w') as dst:
                    shutil.copyfileobj(src,dst)
        name=hub.short(md.name)+'-'+hub.ident()[:8]
        backups=library.DATA/'模组备份'
        backups.mkdir(exist_ok=True)
        backup.rename(backups/(name+'.pmp'))
        report('正在升级副本，原模组保持可用')
        converted=hub.convert(tmp/'source.pmp',tmp,True,tt,game)
        stage=tmp/'review'
        stage.mkdir()
        result=hub.unpack(converted,stage)
        def layout(meta):
            return [(g.get('Name'),g.get('Type'),[o.get('Name') for o in g.get('Options',[])]) for g in meta.get('Groups') or []]
        if layout(result)!=layout(m) or not artisan.resources(m).issubset(artisan.resources(result)):
            raise ValueError('升级后分组或资源路径发生变化，请用作者原包核对')
        if library.current(md.p)!=md.hash:
            raise ValueError('模组已变化，请重新体检')
        result.update(Name=md.name+' · DT',Identifier=hub.ident())
        library.atom(stage/'meta.json',hub.encode(result))
        final=output/(name+'-DT.pmp')
        candidate=tmp/'final.pmp'
        artisan.pack([(library.load(stage/'meta.json'),result)],candidate)
        with zipfile.ZipFile(candidate) as archive:
            hub.entries(archive)
            if archive.testzip():
                raise ValueError('输出文件校验失败，请改用原包升级')
        candidate.rename(final)
        return dict(file=str(final),msg='已备份并生成升级副本。安装后请先停用旧版，再启用副本。')
