import json, os
base=r"D:\Project\ProfessionalGameProject\MiChengShuangTan3D\Assets\Resources\Cases\Chapter1"
def load(n): return json.load(open(os.path.join(base,n),encoding='utf-8-sig'))
cards=load('cards.json')
print('== CARDS',len(cards))
for c in cards: print(f"{c['Id']:6} {c['DisplayName']} | cat={c['Category']} | cross={c['CrossScene']} | clue={c['ClueId']} | desc={c['Description'][:60]!r}")
print('\n== DIALOGUES',len(load('dialogues.json')))
for d in load('dialogues.json'): print(d['Id'], d['Title'], 'lines=',len(d['Lines']), 'kinds=',sorted(set(l['Kind'] for l in d['Lines'])))
print('\n== RECIPES')
for r in load('recipes.json'):
    print(r['Id'], r['Note'], '|', r['Action'], r['PrimaryCardId'], '+', r['RequiredContextCardIds'], 'reqDet=',r['RequiredDetectiveId'],'reqScene=',r['RequiredSceneId'],'reqStage=',r['RequiredCaseStage'],'flags=',r['RequiredFlags'], '=> cards',r['OutputCardIds'],'clues',r['OutputClueIds'],'pages',r['OutputQuestionPageIds'],'scene',r['OutputSceneId'],'news',r['OutputNewspaperId'],'dlg',r['ShowDialogueIds'],'setflags',r['SetFlags'],'consume',r['ConsumedCardIds'],'time',r['TimeCost'])
print('\n== QUESTION PAGES')
for q in load('questionPages.json'):
    print(q['Id'],q['Title'],q['Description'][:50], 'reqclue',q['RequiredClueIds'],q['RequiredClueCount'])
    for s in q['Slots']: print('   ',s)
print('\n== FLOW')
for n in load('flow.json')['Nodes']: print(json.dumps(n,ensure_ascii=False))
print('\n== SCENES', load('scenes.json'))
print('\n== DETECTIVES', load('detectives.json'))
print('\n== NEWSPAPERS')
for n in load('newspapers.json'): print(n['Id'], n['Title'], 'sections',len(n['Sections']))
