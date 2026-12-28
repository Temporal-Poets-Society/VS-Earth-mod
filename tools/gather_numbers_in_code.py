"""SU-0013 (D78 point 4): gathers the phase 1 audit's classified numbers, the tables of section 4 of each code area file
(A01-A30), into docs/architecture/numbers-in-code.tsv, with an action per row from the auditor's proposal.

    .venv/Scripts/python.exe -I tools/gather_numbers_in_code.py docs/architecture/numbers-in-code.tsv [--audit <folder>]

The audit files are in the suite hub (C:/VS mods/overview/verification/su-0013/audit by default). A | inside a code span
or after a backslash belongs to its cell; a row that does not match its table's header fails the run, except the one
shape that is repaired and reported (a row one cell short of number and meaning). Rerun only to rebuild the file from
the audit: a row's status set in an area's review would be lost.
"""
import re, glob, os, collections, sys
args = sys.argv[1:]
A = 'C:/VS mods/overview/verification/su-0013/audit/'
if '--audit' in args:
    i = args.index('--audit'); A = args[i + 1].replace(chr(92), '/').rstrip('/') + '/'; del args[i:i + 2]
out = args[0] if args else None
rows = []
bad = []
repaired = []

def cells_of(line):
    """A markdown table row's cells: a | inside a code span (backticks) or after a backslash is part of the cell
    (gate G3 round 2, Codex 5: code such as `a | b` or `|Top - f.Top|` was split into cells)."""
    text = line.strip()
    if text.startswith('|'): text = text[1:]
    if text.endswith('|') and not text.endswith('\\|'): text = text[:-1]
    cells, cur, code, i = [], [], False, 0
    while i < len(text):
        ch = text[i]
        if ch == '\\' and i + 1 < len(text) and text[i + 1] == '|': cur.append('|'); i += 2; continue
        if ch == '`': code = not code
        if ch == '|' and not code: cells.append(''.join(cur).strip()); cur = []
        else: cur.append(ch)
        i += 1
    cells.append(''.join(cur).strip())
    return cells
for f in sorted(glob.glob(A + 'A[0-3][0-9]-*.md')):
    area = os.path.basename(f)[:3]
    text = open(f, encoding='utf-8').read().splitlines()
    inside = False; header = None
    for line in text:
        if line.startswith('## '):
            inside = line.startswith('## 4')
            header = None
            continue
        if not inside or not line.startswith('|'): continue
        cells = cells_of(line)
        if header is None: header = [c.lower() for c in cells]; continue
        if set(''.join(cells)) <= set('-: '): continue
        if len(cells) == len(header) - 1 and header[:2] == ['number', 'meaning']:
            # the auditor left out the meaning cell (A07: the number and its note in one cell): number, empty meaning
            cells = [cells[0], ''] + cells[1:]
            repaired.append((area, line[:120]))
        if len(cells) != len(header):
            bad.append((area, line[:120])); continue
        r = dict(zip(header, cells))
        cls = r.get('class', '')
        rows.append((area, r.get('number', ''), r.get('meaning', ''), cls, r.get('proposal (keep / name it / move to <file>)', r.get('proposal', '')), r.get('file:line', '')))
norm = lambda c: re.sub(r'\s*\(.*', '', c.lower().replace('*', '').strip())
print('rows repaired (one cell short):', len(repaired))
for b in repaired: print('  ', *b)
print('rows not matching their header:', len(bad))
for b in bad: print('  ', *b)
if bad: sys.exit(1)
print(len(rows), collections.Counter(norm(r[3]) for r in rows).most_common(12))
KEEP = ('keep', 'not', 'stays', 'already')

def Action(proposal):
    """What happens to the number, from the auditor's proposal (gate G3 round 2, condition B)."""
    p = proposal.lower().strip('* `')
    m = re.match(r'[a-z]+', p)
    word = m.group(0) if m else ''
    asks_name = re.search(r'\bnamed?\b', p) is not None and 'name stays' not in p
    if word == 'move': return 'move'
    if word == 'name' or (word in KEEP and asks_name): return 'name'
    if word in KEEP: return 'keep'
    return 'decide'

print('actions:', collections.Counter(Action(r[4]) for r in rows).most_common())
if out:
    with open(out, 'w', encoding='utf-8', newline='\n') as w:
        w.write('# SU-0013: the world-shaping numbers in Earth\'s code as the phase 1 audit classified them (section 4 of audit/A01-A30),\n')
        w.write('# gathered by tools/gather_numbers_in_code.py from those files (overview/verification/su-0013/audit/ in the hub).\n')
        w.write('# action (D78 point 4), from the auditor\'s proposal: move = it begins "move": to the current version\'s rules file or a\n')
        w.write('# data file; name = it begins "name", or keeps the value and asks for a name ("keep; name `X`"): a named constant of its\n')
        w.write('# rules record; keep = it begins keep, not, stays or already and asks for no name: stays as it is (status kept);\n')
        w.write('# decide = anything else: the area\'s review sets move, name or keep with its reason.\n')
        w.write('# status: open, done <commit> (moved or named), kept. Only open rows change, in the review of the area that owns them.\n')
        w.write('area\tnumber\tmeaning\tclass\tproposal\tplace\taction\tstatus\n')
        for r in rows:
            w.write('\t'.join(x.replace('\t', ' ') for x in r) + '\t' + Action(r[4]) + '\t' + ('kept' if Action(r[4]) == 'keep' else 'open') + '\n')
