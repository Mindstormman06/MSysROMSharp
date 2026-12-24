# python linkcases.py <prefix of the exe> <the console's library (nnSdk), unpacked> <romfs> <output .bin.gz> [cases] [seed]        or with "- <name of a case>" for the output: prints one
# Link files that the game does not have, made up and broken, and what the exe makes of them. "refused": it stops, because it reads something that is not there.
import gzip, random
import linkexe
from linkexe import *
END, OTHER_END = 0x7900000000, 0x5a13570000

class Cases(Dump):
    """Each case from the same start; the file at the end of the memory that there is, so that the exe can't read on."""
    def begin(s, *a):
        super().begin(*a); s.top = s.q(s.heap + 0x40); s.start = bytes(s.u.mem_read(HEAP, s.top - HEAP)); s.end = 0; s.place = END
    def fresh(s): t = s.q(s.heap + 0x40); s.u.mem_write(HEAP, s.start); s.u.mem_write(s.top, bytes(min(max(t - s.top, 0x100000), HEAP + P.HEAP_SIZE - s.top))); s.log.clear()
    def load(s, kind, d):
        n = len(d) + 0xfff & ~0xfff
        if s.end: s.u.mem_unmap(s.mapped, s.end)
        s.u.mem_map(s.place, n); s.end = n; s.mapped = s.place; s.file = s.place + n - len(d); s.u.mem_write(s.file, d); return s.call(LOAD, s.system[kind], s.file) & 1
    def entries_of(s, p): e = s.q(p + 0x68); return [s.cstr(s.q(e + 16 * i)) for i in range(s.i(p + 0x64))] if s.i(p + 0x58) == 0 else []
def begin(*a): linkexe.Dump = Cases; start(*a)

class Names:
    def __init__(s): s.at = {}; s.data = b''
    def __call__(s, n):
        if n not in s.at: s.at[n] = len(s.data); s.data += n.encode() + b'\0'
        return s.at[n]
class Table:
    """equal rows only once"""
    def __init__(s): s.rows = []
    def __call__(s, row):
        if row not in s.rows: s.rows.append(row)
        return s.rows.index(row)
f32b = lambda x: struct.pack('<f', x)
NUMBERS = [0., 1., -1., .5, .25, 2., 3.7, 10., -20.5, 100., 200., 1e-42, 1e30, -0.]
def define(d):
    "the table of the parameters, as it is in the game's file, and the kinds of them"
    u = struct.unpack_from('<I', d, 0x48)[0]; a = 0x60 + 12 * u + 7 & ~7; size, *n = struct.unpack_from('<5I', d, a); o = a + 0x1b & ~7; T = []
    for k in (n[0], n[1], n[3]): T.append([struct.unpack_from('<I', d, o + 24 * i + 8)[0] for i in range(k)]); o += 24 * k
    return d[a:a + size], T, a

def make(R, kind, real, C):
    body, (tu, ta, tt), _ = define(real); N = Names(); N(''); direct = Table(); randoms = Table(); curves = Table(); points = []; conditions = b''; assets = b''; overs = b''; groups = b''; num = lambda: R.choice(NUMBERS) if R.random() < .7 else R.uniform(-300, 300)
    G = [(i, C.cstr(C.q(p + 8)), C.i(p + 0x58), C.entries_of(p)) for i, p in enumerate(C.properties(C.globals)) if p]; L = []
    for n in R.sample(sorted(C.by_name), R.randrange(1, 9)): p = R.choice(C.by_name[n]); L.append((n, C.i(p + 0x58), C.entries_of(p)))
    L += [(n, 4, []) for n in R.sample(['Own', 'Another', 'own', 'カメラとの距離'], R.randrange(4)) if n not in [l[0] for l in L]]; values = Table(); hidden = R.choice([0., .02, .1])
    def prop():
        if G and R.random() < .3: i, n, t, e = R.choice(G); return n, t, e, R.choice([-1, i]) if R.random() < .1 else -1, 1
        i = R.randrange(len(L)); n, t, e = L[i]; return n, t, e, i if R.random() > hidden else R.choice([-1, len(L), len(L) + 3]), 0
    def condition(b): nonlocal conditions; o = len(conditions); conditions += b; return o
    def switch(p, action=0):
        n, t, e, i, g = p; t = t if R.random() < .95 else R.choice([0, 1, 2, 4]); name = R.choice(e) if e and R.random() < .95 else R.choice(['Nothing', '']); c = R.choice([0, 0, 0, 5] if t == 0 else range(6)) if R.random() < .97 else R.choice([6, 9])
        v = struct.pack('<f', num()) if t in (2, 5) else struct.pack('<i', R.randrange(-3, 40)); w = R.randrange(1 << 32) if action else R.choice([0, 0, 0xffffffff])
        if not action and not g: w = values(name)
        return condition(struct.pack('<IBBBBI', 0, t, c, R.random() < .02, g and R.random() > .03, w) + v + (struct.pack('<Q', N(name)) if t == 0 else b''))
    def value(t, trigger=False):
        if t == 4: return N(R.choice(['', 'SE_A', 'SE_[%s]_x' % R.choice(L)[0], 'SE_[%s]' % R.choice(sorted(C.by_name)), '[', 'a]b[c', '@BlankSound', 'Zelda_おと', 'Root', ']x[Own]y', '[]'])) | 1 << 24
        if t == 1 and R.random() < .5:
            k = R.choice([2, 2, 3, *range(6, 18)])
            if k != 2: a, b = num(), num(); return randoms(f32b(a) + f32b(b)) | k << 24
            n, ty, e, i, g = prop(); m = R.choice([1, 2, 2, 3, 5]); xs = sorted(num() for _ in range(m)); first = len(points); points.extend(f32b(x) + f32b(num()) for x in xs)
            return curves(struct.pack('<HHHhQihH', first, m, R.choice([0, 0, 0, 1, 2]), g, N(n), R.choice([0, 0, 0, 1, -1]), i, 0)) | k << 24
        return direct(f32b(num()) if t == 1 else struct.pack('<I', R.choice([0, 1, 1, 2, 7, 0xffffffff, 0x80000001]) if t != 2 else R.choice([0, 1, 1, 0x100]))) | R.choice([0, 0, 5 if t != 1 else 0]) << 24
    def params(types, p, narrow=False):
        m = sum((R.random() < p) << i for i in range(len(types))); return struct.pack('<I' if narrow else '<Q', m) + b''.join(struct.pack('<I', value(t) if not narrow or t != 1 else value(t)) for i, t in enumerate(types) if m >> i & 1)
    def user():
        nonlocal assets, overs, groups; E = []; boxes = b''; asset = rnr = 0; own = R.sample(range(len(L)), R.randrange(len(L) + 1)); gl = R.sample([g[1] for g in G], min(len(G), R.choice([0, 0, 1, 2]))); slots = R.sample(['ActionSlot', 'AS[0]', 'ばしょ'], R.randrange(3))
        def entry(name, parent, cond, depth):
            nonlocal boxes, asset, assets, rnr; i = len(E); E.append(None); E[i] = [name, parent, cond]; return i
        todo = [entry('Top%d' % k if R.random() < .9 else R.choice(['Top0', '', 'トップ', 'x' * 300]), -1, -1, 0) for k in range(R.choice([0, 1, 2, 4]))]; total = R.choice([3, 8, 20])
        while todo:
            i = todo.pop(0); name, parent, cond = E[i]
            if R.random() < (.75 if parent < 0 else .3) and len(E) < total:
                t = R.choice([0, 0, 1, 2, 3, 3, 4, 5, 6]); at = len(boxes); n = R.choice([1, 2, 2, 3, 4]) if t != 6 else 0; first = len(E); by = prop(); action = t == 0 and slots and R.random() < .3; flag = t == 3 and R.random() < .75; two = prop(), prop()
                for k in range(n):
                    if R.random() < .04: c = -1
                    elif t == 0: c = switch(by, action)
                    elif t in (1, 2): c = condition(struct.pack('<I', t) + f32b(R.choice([1., .5, .3, 0., 2., -1.] if R.random() < .3 else [1., .5, .25])))
                    elif t == 3: a = num(); c = condition(struct.pack('<I', 3) + f32b(a) + f32b(a + R.choice([50., 100., 0., 400.])) + bytes([R.randrange(6), R.randrange(6), 0, 0]))
                    elif t == 4: c = condition(struct.pack('<II', 4, R.randrange(2)))
                    else: c = -1
                    todo.append(entry(R.choice(['Child%d_%d' % (i, k), 'Same']), i, c, 1))
                last = first + n - 1
                if t == 6: first = last = R.choice([-1, R.randrange(len(E)), R.randrange(len(E))])
                if t == 0 or flag: q = struct.pack('<QihBB', N(R.choice(slots) if action else by[0]), -1, by[3], by[4], 1 if action else 0)
                elif t == 5:
                    size = [len(p[2]) for p in two]; ns = [R.choice([1, 2, 3]) for _ in two]; q = struct.pack('<QQhhHBB', N(two[0][0]), N(two[1][0]), two[0][3], two[1][3], two[0][4] | two[1][4] << 1, *ns)
                    for p, k in zip(two, ns): q += b''.join(struct.pack('<I', N(R.choice(p[2]) if p[2] and R.random() < .95 else 'Nothing')) for _ in range(k))
                    q += b''.join(struct.pack('<i', R.randrange(first, last + 1) if R.random() < .9 else R.choice([-1, 0, 500])) for _ in range(ns[0] * ns[1]))
                else: q = b''
                boxes += struct.pack('<BBBBii', t, 1 if flag else 0, R.random() < .05, 0, first, last) + bytes(4) + q; boxes += bytes(-len(boxes) % 8); rnr += t == 2; where = at; flags = 1; number = -1
            else: where = len(assets); assets += params(ta, R.choice([.05, .2, .5])); flags = 0 if R.random() < .95 else 2; number = asset; asset += 1
            E[i] = (N(name), number, flags, R.choice([1, 1, 1, 0, -1, 3]), parent, R.randrange(1 << 32), 0, 0, where, cond if cond >= 0 else 0xffffffff, name)
        n = len(E); order = sorted(range(n), key=lambda i: (E[i][-1].encode(), i)); R.shuffle(order) if R.random() < .05 else 0; names = [L[i][0] for i in own] + gl; R.shuffle(names) if R.random() < .1 else 0
        def over():
            nonlocal overs
            if R.random() < .5: return 0xffffffff
            o = len(overs); overs += params(tt, R.choice([.1, .5]), True); return o
        target = lambda: 0x30 * R.randrange(n); trig = lambda f: struct.pack('<IHH', R.randrange(1 << 32), f, R.randrange(65536)); S = A = T = P = PT = AL = b''; na = nt = npt = 0
        if n:
            for s in slots:
                k = R.randrange(3); S += struct.pack('<Qhhi', N(s), na, na + k - 1, 0)
                for j in range(k):
                    m = R.randrange(4); A += struct.pack('<QhBBi', N(R.choice(['Walk', '走る', 'Act%d' % j, 'Wa'])), nt, R.random() < .3, 0, nt + m - 1); na += 1; nt += m
                    for _ in range(m): f = R.choice([1, 2, 0x81f, 0x10, 0x11, 4, 8, 0x14, 0]); T += struct.pack('<IIQqiHHQ', R.randrange(1 << 32), 0, target(), N('Walk') if f & 0x1c == 0x10 else R.randrange(-5, 50), R.choice([0x7fffffff, 3, -1]), f, R.randrange(65536), over())
            for p in [prop() for _ in range(R.randrange(3))]:
                m = R.randrange(4); P += struct.pack('<QIiii', N(p[0]), p[4], npt, npt + m - 1, 0); npt += m
                for _ in range(m): PT += trig(R.choice([0, 1, 0x20])) + struct.pack('<QQQ', target(), 0xffffffff if R.random() < .05 else switch(p), over())
            for _ in range(R.choice([0, 0, 1, 2])): AL += trig(R.choice([0, 1])) + struct.pack('<QQ', target(), over())
        up = []
        for t in tu:
            if t == 5:
                k = R.choice([0, 0, 1, 3]); up.append(len(groups) | 4 << 24); groups += struct.pack('<I', k) + b''.join(struct.pack('<QbbBxI', N('Group%d' % j), R.randrange(-1, 9), R.randrange(3), R.randrange(2), 0) for j in range(k))
            else: up.append(value(t) if t != 1 else direct(f32b(num())))
        o = b''.join(struct.pack('<Q', N(x)) for x in names) + struct.pack('<%dI' % len(up), *up) + struct.pack('<%dH' % n, *order) + bytes(2 * (n & 1)) + b''.join(struct.pack('<QhHiiIIIQQ', *e[:7], *e[7:10]) for e in E) + boxes
        return struct.pack('<IHH10IQ', 0, len(names), len(gl), n, asset, rnr, len(slots) if n else 0, na, nt, len(P) // 0x18, npt, len(AL) // 0x18, 0, 0x38 + len(o))[:0x38] + o + S + A + T + P + PT + AL
    H = sorted(R.sample([1, 5, 0x1234, 0x80000000, 0xffffffff, 0xabcdef01, 77, 0x77777777], R.choice([1, 1, 2, 3]))); U = [user() for _ in H]
    for _ in range(3): value(1), switch(prop())
    u = len(H); first = 0x60 + 4 * u + 7 & ~7; pad = lambda b: b + bytes(-len(b) % 8); out = struct.pack('<%dI' % u, *H); out += bytes(-len(out) % 8); at = first + 8 * u; assets = pad(assets); overs = pad(overs); body = pad(body); triggers = at + len(body) + len(assets); tables = triggers + len(overs)
    P = b''.join(struct.pack('<Q', N(l[0])) for l in L) + b''.join(struct.pack('<Q', N(v)) for v in values.rows) + b''.join(direct.rows) + b''.join(randoms.rows) + b''.join(curves.rows) + b''.join(points); P += bytes(-len(P) % 8); region = tables + len(P); groups = pad(groups); o = region + len(groups); O = []; B = b''
    for x in U: O.append(o + len(B)); B += pad(x)
    cond = o + len(B); names = cond + len(conditions); d = body + assets + overs + P + groups + B + conditions + pad(N.data)
    head = struct.pack('<4s7I', b'XLNK', 0x60 + len(out) + 8 * u + len(d), 36 if kind == 'E' else 33, len(assets) // 4, max(len(assets) // 8, 1), max(len(overs) // 4, 1), triggers, 0) + struct.pack('<Q6IQIIQQ', tables, len(L), len(values.rows), len(direct.rows), len(randoms.rows), len(curves.rows), len(points), region, u, 0, cond, names)
    return head + out + struct.pack('<%dQ' % u, *O) + d, H

def broken(R, d):
    """a word that is something else, or the end missing. The exe writes into the tables of the file when it loads it: with a wrong place or too large a number in the header it spoils other parts, so these stay"""
    r = R.random()
    if r < .25: return d[:R.randrange(0x60, len(d)) & ~7]
    start = define(d)[2] + len(define(d)[0])        # behind the table of what parameters there are
    end = struct.unpack_from('<Q', d, 0x58)[0]        # the names: a character that is only half there is not worth a look
    for _ in range(R.choice([1, 1, 3])): i = R.choice([R.randrange(0x60), R.randrange(start, end), R.randrange(start, end)]) & ~3; i = R.choice([0x28, 0x2c, 0x30, 0x34, 0x38, 0x3c, 0x48, 8, 0]) if 0x14 <= i < 0x60 else i; old = struct.unpack_from('<I', d, i)[0]; v = R.choice([0, 1, 0xffffffff, R.randrange(200), len(d), old + 1 & 0xffffffff]); d = d[:i] + struct.pack('<I', min(v, old) if 0x14 <= i < 0x60 else v) + d[i + 4:]
    return d

def tried(f):
    try: return '\n'.join(f())
    except (UcError, UnicodeDecodeError): return 'refused'
    except KeyError: return 'unknown'        # a parameter of a kind that there is not, or one that the exe has written over
    except Exception as e:
        if 'access' in str(e) or 'UNMAPPED' in str(e) or 'for ever' in str(e): return 'refused'
        raise
def read(C, k, d, H):
    ok = tried(lambda: [str(C.open(k, d))])
    if ok != '1': return ['refused'] if ok == 'refused' else ['nothing']
    C.hold(); out = [tried(C.file_text), tried(C.finds)]
    for h in H: C.reset(); out.append(tried(lambda: C.dump(h, 3)))
    return out
def work_case(job):
    kind, seed = job; R = random.Random('%s %d' % job); C = linkexe.C; name = '%s %d' % job
    try:
        k = kind[0]
        if k not in REAL: REAL[k] = unpacked(C.romfs + FILES[k])
        C.fresh(); d, H = make(R, k, REAL[k], C); d = broken(R, d) if len(kind) > 1 else d; C.place = END; out = read(C, k, d, H)
        if len(kind) > 1: C.place = OTHER_END; C.fresh(); other = read(C, k, d, H)
        # the exe writes into the file; what comes out differently at another place in the memory was read from there
        return None if 'unknown' in out or len(kind) > 1 and other != out else (name, H, d, out)
    except Exception: import traceback; return name, traceback.format_exc()[-1500:]
REAL = {}

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, sdk, romfs, out = sys.argv[1:5]; t0 = time.time()
    if out == '-':
        begin(main, sdk, romfs); a, b = sys.argv[5].split(); r = work_case((a, int(b))); print(*(r[3] if len(r) == 4 else r), sep='\n----\n'); open(sys.argv[6], 'wb').write(r[2]) if len(sys.argv) > 6 else 0; sys.exit()
    n = int(sys.argv[5]) if len(sys.argv) > 5 else 400; seed = int(sys.argv[6]) if len(sys.argv) > 6 else 1; J = [(k, seed * 1000000 + i) for k, m in (('E', 2), ('S', 3), ('Ebroken', 1), ('Sbroken', 2)) for i in range(n * m)]
    with ProcessPoolExecutor(10, initializer=begin, initargs=(main, sdk, romfs)) as e: L = [x for x in e.map(work_case, J, chunksize=4) if x]
    bad = [x for x in L if len(x) == 2]; [print(*x) for x in bad[:3]]; L = [x for x in L if len(x) == 4]; part = lambda b: struct.pack('<I', len(b)) + b
    with gzip.open(out, 'wb', 6) as z:
        z.write(struct.pack('<I', len(L)))
        for a, h, d, x in L: z.write(part(a.encode()) + part(struct.pack('<%dI' % len(h), *h)) + part(d) + struct.pack('<I', len(x)) + b''.join(part(t.encode('utf-8', 'replace')) for t in x))
    print('%d cases, %d of them refused somewhere, %d failed, %d s' % (len(L), sum('refused' in x[3] for x in L), len(bad), time.time() - t0))
