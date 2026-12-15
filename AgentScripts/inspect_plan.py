# -*- coding: utf-8 -*-
import sys, io
sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding='utf-8')
import openpyxl
path = sys.argv[1]
mode = sys.argv[2] if len(sys.argv) > 2 else 'outline'
wb = openpyxl.load_workbook(path, data_only=True, read_only=True)
if mode == 'outline':
    for ws in wb.worksheets:
        print('===', ws.title, ws.max_row, ws.max_column)
        for row in ws.iter_rows(min_row=1, max_row=min(ws.max_row, 15), values_only=True):
            cells = [str(c).replace('\n', ' / ') for c in row if c is not None]
            if cells:
                print(' | '.join(cells)[:500])
elif mode == 'search':
    kw = sys.argv[3]
    for ws in wb.worksheets:
        for r_idx, row in enumerate(ws.iter_rows(values_only=True), 1):
            for c_idx, c in enumerate(row, 1):
                if c is not None and kw in str(c):
                    print(f'[{ws.title}] R{r_idx}C{c_idx}: {str(c)[:1000]}')
elif mode == 'sheet':
    name = sys.argv[3]
    ws = wb[name]
    lo = int(sys.argv[4]) if len(sys.argv) > 4 else 1
    hi = int(sys.argv[5]) if len(sys.argv) > 5 else ws.max_row
    for r_idx, row in enumerate(ws.iter_rows(min_row=lo, max_row=hi, values_only=True), lo):
        cells = [str(c).replace('\n', ' / ') for c in row if c is not None]
        if cells:
            print(f'R{r_idx}: ' + ' || '.join(cells)[:2000])
