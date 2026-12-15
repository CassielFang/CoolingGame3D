# -*- coding: utf-8 -*-
import json, sys, io, os
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
base = r'Assets/Resources/Cases/Chapter1'
def load(n):
    with open(os.path.join(base, n), encoding='utf-8') as f:
        return json.load(f)
qp = load('questionPages.json')
print('questionPages type', type(qp).__name__)
if isinstance(qp, dict):
    print('keys', list(qp.keys()))
    pages = qp.get('pages') or qp.get('Pages') or qp.get('questionPages') or qp.get('QuestionPages') or []
else:
    pages = qp
for p in pages:
    print('--- PAGE', p.get('Id') or p.get('id'), p.get('Title') or p.get('title'))
    print('   desc:', p.get('Description') or p.get('description'))
    print('   requiredClues:', p.get('RequiredClueIds') or p.get('requiredClueIds'), 'count:', p.get('RequiredClueCount') or p.get('requiredClueCount'))
    for s in (p.get('Slots') or p.get('slots') or []):
        print('   slot', s.get('Id') or s.get('id'), '|', s.get('Label') or s.get('label'), '| hint:', s.get('Hint') or s.get('hint'),
              '| clueIds:', s.get('AcceptedClueIds') or s.get('acceptedClueIds'),
              '| cardIds:', s.get('AcceptedCardIds') or s.get('acceptedCardIds'),
              '| anyClue:', s.get('AcceptAnyClue') or s.get('acceptAnyClue'), '| anyCard:', s.get('AcceptAnyCard') or s.get('acceptAnyCard'),
              '| auto:', s.get('AutoFilledCardId') or s.get('autoFilledCardId'))
cl = load('clues.json')
print('clues type', type(cl).__name__)
if isinstance(cl, dict):
    print('clue keys', list(cl.keys()))
    entries = cl.get('clues') or cl.get('Clues') or []
else:
    entries = cl
print('clue count', len(entries))
for c in entries:
    print('CLUE', c.get('Id') or c.get('id'), '|', (c.get('Text') or c.get('text') or '')[:80], '| kw:', c.get('Keywords') or c.get('keywords'))
