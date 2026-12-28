"""Read-only equipment catalogue and classification for the 1.1 wardrobe."""
import re
from collections import defaultdict
import hub
import artisan
import swap

SLOTS = {'met':'头部', 'top':'上装', 'glv':'手套', 'dwn':'下装', 'sho':'鞋子',
         'ear':'耳饰', 'nek':'项链', 'wrs':'手镯', 'rir':'戒指', 'ril':'戒指'}
SLOT_IDS = {'met':3,'top':4,'glv':5,'dwn':7,'sho':8}
gear = defaultdict(list)
item_keys = {}
for name,slot,model,variant,material,item_id in swap.GEAR:
    key = slot + ':' + model
    gear[key].append((name,item_id,material,variant))
    item_keys[item_id] = key

def model_of(key, variant):
    return key.split(':')[1].lstrip('ea').lstrip('0') + '/' + str(variant)

def classify(m, detail=False):
    paths = artisan.resources(m)
    text = ' '.join(str(x) for x in [m.get('Name'),m.get('Description'),*[
        o.get('Name','') for o in (m.get('Groups') or [])+list(hub.maps(m))]])
    cat,bodies,races = artisan.info(m)
    slots,targets,sex = set(),set(),set()
    materials = defaultdict(set)
    for path in paths:
        match = re.search(r'/(equipment|accessory)/([ea]\d{4})/.*?_(met|top|glv|dwn|sho|ear|nek|wrs|rir|ril)(?:[._/]|$)',path)
        if match:
            group,model,slot = match.groups()
            slots.add(SLOTS[slot])
            if group == 'equipment' and slot in SLOT_IDS:
                key = slot + ':' + model
                targets.add(key)
                variant = re.search(r'/material/v(\d+)/',path)
                if variant:
                    materials[key].add(int(variant[1]))
            race = re.search(r'/model/c(\d{2})\d{2}',path)
            if race and 1 <= int(race[1]) <= 18:
                sex.add('男装' if int(race[1])%2 else '女装')
    if targets:
        cat='服装'
        if len({k.split(':')[0] for k in targets})>1:
            slots.add('成套')
        if re.search(r'连体|连衣裙|jumpsuit|one[- ]?piece',text,re.I):
            slots.add('连体')
    elif slots:
        cat='饰品'
    else:
        joined = '\n'.join(paths)
        for token,group,part in [('/tail/','外观','尾巴'),('/zear/','外观','耳朵'),('/mount/','坐骑与宠物','坐骑'),
                                 ('/minion/','坐骑与宠物','宠物'),('ui/','界面','界面'),('/dance','动作','舞蹈'),
                                 ('/idle','动作','待机'),('/walk','动作','行走'),('/run','动作','奔跑'),
                                 ('/iris','妆容','眼睛'),('/emote/','动作','其他动作')]:
            if token in joined:
                cat=group
                slots.add(part)
                break
        for pattern,part in [(r'纹身|tattoo','纹身'),(r'皮肤|\bskin\b','皮肤'),(r'眼睛|iris|eyes','眼睛')]:
            if cat in ('妆容','体型','其他') and re.search(pattern,text,re.I):
                slots.add(part)
    gender = '男女通用' if len(sex)==2 else next(iter(sex),'未识别')
    sizes = sorted(set(re.findall(r'(?<![A-Z0-9])(XS|S|M|L|XL|XXL)(?![A-Z0-9])',text.upper()))) if targets else []
    result=dict(cat=cat,parts=' '.join(sorted(slots)),gender=gender,sizes=' '.join(sizes),
                body=' '.join(bodies+races),models=sorted(targets))
    if detail:
        result['wear']=[]
        for key in sorted(targets):
            slot=key.split(':')[0]
            rows=sorted(gear[key],key=lambda row:row[2] not in materials[key])
            for name,item_id,material,variant in rows:
                result['wear'].append(dict(slot=SLOT_IDS[slot],id=item_id,name=name,part=SLOTS[slot],model=key,look=model_of(key,variant)))
    return result
