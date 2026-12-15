# -*- coding: utf-8 -*-
import sys, io, re
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
path = sys.argv[1]
text = open(path, encoding='utf-8').read()
docs = re.split(r'\n--- !u!', text)
objs = {}
for d in docs:
    m = re.match(r'(\d+) &(\d+)', d)
    if not m:
        continue
    cls, fid = m.group(1), m.group(2)
    objs[fid] = (cls, d)
name = {}
rt = {}
tr = {}
for fid, (cls, d) in objs.items():
    if cls == '1':
        mm = re.search(r'm_Name: (.*)', d)
        name[fid] = mm.group(1).strip() if mm else '?'
for fid, (cls, d) in objs.items():
    if cls == '224':  # RectTransform
        go = re.search(r'm_GameObject: \{fileID: (\d+)\}', d)
        father = re.search(r'm_Father: \{fileID: (\d+)\}', d)
        anchor = re.search(r'm_AnchorMin: (\{.*\})', d)
        anchor2 = re.search(r'm_AnchorMax: (\{.*\})', d)
        size = re.search(r'm_SizeDelta: (\{.*\})', d)
        pos = re.search(r'm_AnchoredPosition: (\{.*\})', d)
        if go:
            rt[fid] = (go.group(1), father.group(1) if father else '0',
                       anchor.group(1) if anchor else '', anchor2.group(1) if anchor2 else '',
                       size.group(1) if size else '', pos.group(1) if pos else '',
                       go.group(1))
# Map transform id -> goid via m_GameObject; parent transform ids are fileIDs of RectTransform/Transform
# simply print all rects
for fid, (goid, father, a1, a2, size, pos, _) in rt.items():
    nm = name.get(goid, '?')
    print(fid, '|', nm, '| parentT=', father, '| amin', a1, '| amax', a2, '| size', size, '| pos', pos)
