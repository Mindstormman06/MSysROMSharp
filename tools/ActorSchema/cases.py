# Made-up actors, put together by the TotK 1.2.1 exe (actorexe.py), for "MSysROMSharp.Verify --actor-cases": odd paths, files that are
# missing or of another class, components that want the same slot, parents of parents, blackboard tables past the limit, components
# added at the end. Each line of the output is JSON: a path with what FormatRuntimePath makes of it, or an actor with its files.
# The text form of an actor is written as a hash; with "text" at the end of the command in full, which shows what differs.
# Usage: python cases.py <image prefix> <romfs> <out.txt.gz> [actors] [processes] [text]
import sys, os, random, json, base64, gzip, hashlib, multiprocessing, time
import reference as F
from actorexe import *
from ppexe import byml
CONTROLLERS = ['Default', 'Area', 'Character', 'Arrow', 'ForbidAutoPlacementArea', 'Other', '', 'default']

def path_text(r):
    """Something like a path."""
    part = lambda: r.choice(['Work', 'work', 'Banc', 'Scene', 'Logic', 'AI', 'AS', 'a', 'b.c', '', 'Dir', 'x' * r.choice([5, 60, 120]), '日本', 'logic', '..', 'é'])
    ext = r.choice(['gyml', 'bgyml', 'ain', 'root.ain', 'logic.root.ain', 'logic.module.ain', 'as', 'root.as', 'json', 'phlik', 'phive', 'byml', '', 'g', 'gyml.x', 'GYML'])
    p = r.choice(['', '', '', '?', '/', 'Work/', 'Work/', '/Work/', '?Work/', 'Work/Work/', 'Banc/Scene/', 'Work/Banc/Scene/', 'Logic/', 'Work/Logic/', 'WorkX/', 'LogicX', '\\'])
    return p + r.choice(['/', '/', '/', '/', '\\', '//']).join(part() for _ in range(r.randint(0, 4))) + r.choice(['.', '.', '.', '.', '', '/.', '..']) + ext

class Maker:
    def __init__(s, k, e):
        s.r = random.Random(k); s.name = 'Case_%d' % k; s.files = {}; s.e = e; s.n = 0
    def file(s, cls, data, name=None):
        """Adds a document; returns a path that names it, in one of the forms the game takes."""
        s.n += 1; base = name or 'Case/%s/%d.%s' % (s.name, s.n, cls); s.files[base + '.bgyml'] = byml(data)[0]; return s.name_of(base)
    def name_of(s, base): return s.r.choice(['?%s.bgyml', '?%s.bgyml', 'Work/%s.gyml', 'Work/%s.gyml', '/Work/%s.gyml', '%s.gyml', 'Work/%s.bgyml', '%s.bgyml', '?Work/%s.gyml']) % base
    def child(s, cls, make, depth=0, name=None):
        """A document that may have parents."""
        d = make()
        if s.r.random() < (0.45 if depth < 4 else 0): s.n += 1; p = 'Case/%s/p%d.%s' % (s.name, s.n, cls); s.child(cls, make, depth + 1, p); d['$parent'] = 'Work/%s.gyml' % p
        elif s.r.random() < 0.04: d['$parent'] = 'Work/Case/%s/none.%s.gyml' % (s.name, s.r.choice([cls, cls, 'NoSuchClass']))        # a parent that is not there
        return s.file(cls, d, name)
    def table(s):
        r = s.r; return r.choice(['', '', path_text(r), path_text(r), 'Work/T/%d.engine__component__BlackboardParamTable.gyml' % r.randint(0, 9), 'Work/T/%s.engine__component__BlackboardParamTable.gyml' % ('t' * r.choice([1, 180, 240]))])
    def some(s, **k): return {n: v() for n, v in k.items() if s.r.random() < 0.6}
    def blackboard(s):
        n = s.r.choice([0, 1, 1, 2, 3, 5, 30, 66, 70]); return s.some(BlackboardParamTables=lambda: s.r.choice([[s.table() for _ in range(n)]] * 6 + [[], ['a', (0xd1, 5), 'b'], 'x', None]))
    def physics(s):
        r = s.r; ary = lambda: r.choice([['x'], ['x', 'y'], [], ['x']])
        controllers = lambda: s.child('phive__ControllerSetParam', lambda: s.some(InitializerName=lambda: r.choice(CONTROLLERS), LookIKControllerNamePathAry=lambda: [{'Name': 'n', 'FilePath': 'f'} for _ in ary()])) if r.random() < 0.85 else path_text(r)
        return s.some(IsUseBlackboard=lambda: r.random() < 0.7, BlackboardTablePath=s.table, ControllerSetPath=controllers)
    def as_info(s): return s.some(**{'AutoPlay' + k: lambda: s.r.choice([[], [{}], [{}, {}]]) for k in ('Skeletals', 'Materials', 'BoneVisibilities', 'Shapes')})
    def parameters(s):
        r = s.r; d = {}
        for i in range(r.choice([0, 1, 3, 8, 20])):
            q = r.random(); c = r.choice(GAME_PARAMS)
            d['P%d' % r.randint(0, 40)] = s.file(c, {}) if q < 0.8 else s.file(r.choice(CLASSES), {}) if q < 0.87 else path_text(r) if q < 0.94 else r.choice(['', None, (0xd1, 3), '?Case/none.%s.bgyml' % c])
        return {'Components': d}
    def document(s, i):
        """What the component of slot i gets."""
        r = s.r; cls = CLASS[i]; q = r.random()
        if q < 0.03: return path_text(r)
        if q < 0.05: return '?Case/%s/none.%s.bgyml' % (s.name, cls or r.choice(CLASSES))
        if q < 0.07: return '?Case/' + 'z' * r.randint(90, 250) + '.%s.bgyml' % (cls or r.choice(CLASSES))
        if q < 0.10 or not cls: return s.file(r.choice(CLASSES), {})
        make = {'engine__component__BlackboardInfo': s.blackboard, 'engine__component__PhysicsParam': s.physics, 'engine__component__ASInfo': s.as_info, 'engine__actor__GameParameterTable': s.parameters}.get(cls)
        return s.child(cls, make or (lambda: s.some(BlackboardTableRef=s.table) if cls in WITH_TABLE else {}))
    def components(s, some):
        r = s.r; d = {}
        for i in some:
            q = r.random(); v = s.document(i) if q < 0.94 else r.choice(['', '', '?', None, (0xd1, 7), 'none'])
            d[s.e.refs[i]] = v
        for _ in range(r.choice([0, 0, 1])): d[r.choice(['NoSuchRef', '', 'ASRef ', 'actorNameRef'])] = 'x'
        return d
    def make(s):
        r = s.r; pool = [i for i in range(len(s.e.refs)) if s.e.refs[i]]
        # Components that want the same slot stop the game; most actors have at most one of each group.
        clean = r.random() < 0.8; special = [0, 2, 4, 6, 8, 10, 12, 13, 21, 83, 99, 117, 142]
        def pick():
            n = r.choice([0, 2, 5, 12, 25, 45]); p = {i for i in special if r.random() < 0.45} | set(r.sample(pool, n))
            if clean:
                for g in GROUPS:
                    have = [i for i in g if i in p]
                    if have: p -= set(have) - {s.keep.setdefault(g, r.choice(have))}
            return p
        s.keep = {}
        s.child('engine__actor__ActorParam', lambda: {'Components': s.components(sorted(pick(), key=lambda _: r.random()))} if r.random() < 0.95 else {}, 0, 'Actor/%s.engine__actor__ActorParam' % s.name)
        return s.name, s.files

def init(prefix, romfs, full=False):
    global FULL, CLASS, CLASSES, GAME_PARAMS, WITH_TABLE, GROUPS
    FULL = full; F.init(prefix, romfs, {}); e = F.E; here = os.path.dirname(os.path.abspath(__file__))
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(here, '..', '..', 'src', 'MSysROMSharp', 'Actor', 'ActorComponents-1.2.1.txt'), encoding='utf8') if l.startswith('C\t')]
    CLASS = {int(r[1]): None if r[8] == '-' else r[8] for r in rows}; users = {}; cls = None; CLASSES = []; GAME_PARAMS = []; WITH_TABLE = set()
    for l in open(os.path.join(here, '..', 'ParamSchema', '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt'), encoding='utf8'):
        f = l.rstrip('\n').split('\t')
        if f[0] == 'T': cls = f[1]; CLASSES.append(cls); 'engine__actor__GameParameterBase' in f[2] and GAME_PARAMS.append(cls)
        elif f[1:2] == ['BlackboardTableRef']: WITH_TABLE.add(cls)
    for r in rows:
        for b in ([] if r[12] == '-' else r[12].split()): users.setdefault(int(b), {int(b)}).add(int(r[1]))
    groups = []
    for g in users.values():
        same = [h for h in groups if h & g]; groups = [h for h in groups if not h & g] + [set().union(g, *same)]
    GROUPS = [tuple(sorted(g)) for g in groups]
def run(k):
    e = F.E; name, files = Maker(k, e).make(); allowed = F.Files(files); e.allowed = allowed
    try: t = e.text(e.assemble(name, allowed.get))
    except Exception as x: t = 'crash %s' % x; e.reset(); e.loading = []; e.on = None
    kind = t.split()[0]; t = t if FULL or kind != 'made' else 'made ' + hashlib.sha256(t.encode()).hexdigest()[:16]
    return json.dumps(dict(name=name, files={p: d.hex() for p, d in files.items()}, text=t), ensure_ascii=False, sort_keys=True), kind
def formats(k):
    r = random.Random(-k - 1); out = []
    for i in range(250):
        p = path_text(r); n = r.choice([128, 256]); out.append(json.dumps(dict(path=p, size=n, out=base64.b64encode(raw(p, n)).decode()), ensure_ascii=False)); F.E.room() or F.E.reset()
        if i % 5 == 0:
            p = r.choice([p, 'Work/' + p, 'Work/GameData/%s.gyml?%s' % (p, r.choice(['', 'a', 'Flag.x', 'a?b'])), 'Work/GameData/Flag/' + 'n' * r.randrange(40) + '.game__gamedata__Bool.gyml', 'IsGet.Item', ''])
            out.append(json.dumps(dict(gamedata=p, size=256, out=base64.b64encode(raw(p, 256, GAME_DATA_NAME)).decode()), ensure_ascii=False))
    return out
GAME_DATA_NAME = 0x71007dab98
def raw(p, n, f=FORMAT_PATH):
    """format() of actorexe, or another function like it, as bytes: a cut can go through a character."""
    e = F.E; o = e.alloc(n + 16); e.w(o, o + 12); e.u.mem_write(o + 8, struct.pack('<i', n)); e.u.mem_write(o + 12, b'\0' * n); a = e.alloc(16); e.w(a, e.put(p.encode() + b'\0'))
    e.call(f, o, a); return e.u_bytes(o + 12)

if __name__ == '__main__':
    prefix, romfs, out = sys.argv[1:4]; n = int(sys.argv[4]) if len(sys.argv) > 4 else 2600; t = time.time(); lines = []; kinds = {}
    with multiprocessing.Pool(int(sys.argv[5]) if len(sys.argv) > 5 else 12, init, (prefix, romfs, sys.argv[-1] == 'text')) as pool:
        for l in pool.imap(formats, range(12)): lines += l
        for l, k in pool.imap(run, range(n), 25): lines.append(l); kinds[k] = kinds.get(k, 0) + 1
    with open(out, 'wb') as f, gzip.GzipFile('', 'wb', 9, f, 0) as z: z.write('\n'.join(lines).encode())
    print(len(lines), 'cases', kinds, '%.0fs' % (time.time() - t))
