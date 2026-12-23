# Makes up caves, pages of them and .vsts files that the game does not have, lets the TotK 1.2.1 exe read them (see cave.py), and writes both down.
# Usage: python cavecases.py <main121> <sdk121.bin> <romfs> <CaveCases-1.2.1.bin.gz> [how many of each kind] [seed]
# "refused": the exe turns the file down, stops, or takes bytes from outside of the file. The last is found by reading twice with other bytes around it.
import random, gzip, time, zstandard
from concurrent.futures import ProcessPoolExecutor
from cave import *
import caveexe
from caveexe import cave_text, bounding_text, unit_text

class Every(dict):
    "one file, whatever is asked for"
    def __init__(s, d): s.d = d
    def get(s, k, *_): return s.d

pick = lambda R, *a: R.choice(a)
def number(R): return pick(R, 0., 1., -1., .5, 100., 1e-3) if R.random() < .3 else R.uniform(-5000, 5000) if R.random() < .9 else pick(R, 1e30, -1e30, 1e-30, 1e-42, -0.)                     # nothing that ends in "not a number", whose sign depends on the processor

class Lists:
    "a .crbin: the header, and lists after it"
    def __init__(s): s.d = bytearray(0x1dc)
    def put(s, at, fmt, *v): struct.pack_into('<' + fmt, s.d, at, *v)
    def list(s, at, items, count=None): b = b''.join(items); s.d += bytes(-len(s.d) % 8); s.put(at, 'I', len(s.d)); s.d += b; s.put(at + 4, 'i', len(items) if count is None else count)

def pages(R, sizes, n):
    L = list(range(n)); R.shuffle(L); return [struct.pack('<ii', R.choice(sizes), i) for i in L]
def tree(R, n):
    "children, one after the other"
    at = R.randint(1, max(1, n // 2)); C = []; roots = at
    for i in range(n): k = min(R.choice([0, 0, 1, 3, 8]), n - at) if i < at else 0; C.append((at, at + k)); at += k
    return roots, C
def crbin(R):
    o = Lists(); o.d[:8] = b'cave017\0'; o.put(0xc, 'iI12f', pick(R, 5, 3, 2), R.getrandbits(32), *[number(R) for _ in range(12)]); what = R.random()
    if what < .25:                                                          # the third kind of mesh, which only has to hold together
        nv, ns, np = R.randint(1, 9), R.randint(1, 6), R.randint(1, 5); P = pages(R, [0x10000], np); S = []
        for i in range(ns):
            a, b = R.randint(0, 8), R.randint(0, 8)
            if R.random() < .1: a, b = pick(R, (255, 0), (3, 255), (9, 2), (0, 12))
            S.append(struct.pack('<8H4B', *[R.randrange(nv) for _ in range(4)], *[R.randrange(ns) for _ in range(4)], a, b, 1, 2) + b''.join(struct.pack('<HH', R.randrange(np), R.choice([0, 0x3ff, 0xffff])) for _ in range(9)) + bytes(0x50 - 20 - 36))
        E = [struct.pack('<4H', R.getrandbits(16), *[R.randrange(ns) for _ in range(3)]) for _ in range(R.randint(0, 4))]
        if R.random() < .3: P[-1] = struct.pack('<ii', pick(R, 0x400, 0x401, 0), R.choice([0, 1]))
        if R.random() < .3: k = R.randrange(ns); s = bytearray(S[k]); j = R.randrange(0, 0x38); s[j] = R.choice([0, 1, 2, 5, 255]); S[k] = bytes(s)
        o.list(0x44, [bytes(0x18)] * nv); o.list(0x4c, S); o.list(0x54, E); o.list(0x5c, P)
    if R.random() < .8:
        n = R.randint(1, 60); np = R.randint(1, 12); most = R.randint(0, 9); roots, C = tree(R, n); m = 0; D = []; M = []
        for i in range(n):
            b = [0]
            for _ in range(8): b.append(b[-1] + R.choice([0, 0, 1, 2]))
            b[0] = R.randint(0, b[8]) if R.random() < .8 else 0; c = b[8]
            # the first byte is how many the whole node has, and where the first eighth begins
            for k in range(1, 9): b[k] = max(b[k], b[0])
            D.append(struct.pack('<IH9Bx', m | (R.random() < .1) << 31, R.getrandbits(16), *b)); c = max(b)
            M += [struct.pack('<iiHH', R.randrange(1 << 20), R.randrange(1 << 16), R.getrandbits(16), R.randrange(np)) for _ in range(c)]; m += c
        o.list(0x68, [struct.pack('<4H', *[R.getrandbits(R.choice([1, 5, 12])) for _ in range(3)], R.randint(0, most)) for _ in range(n)]); o.list(0x70, [struct.pack('<ii', *c) for c in C]); o.list(0x78, [struct.pack('<HH', 0, np)] * n)
        o.list(0x80, [bytes(24)] * n); o.list(0x88, D); o.list(0x90, [bytes(4)] * n); o.list(0x98, M); o.list(0xa0, [bytes(32)]); P = pages(R, [0x100000, 0x10000], np)
        if R.random() < .15: P[R.randrange(np)] = struct.pack('<ii', pick(R, 0x10000, 0x100000, 0x8000, 0x10001), R.choice([0, 1, np, np + 1, 300, -1]))
        o.list(0xa8, P); o.put(0xb0, 'iHH4fi6f', roots, 0, 1, *[number(R) for _ in range(3)], R.choice([1., 4., 32., .1, 1e-20, 1e10, R.uniform(.01, 100)]), most, *[number(R) for _ in range(6)])
    if R.random() < .4:
        n = R.randint(1, 80); np = R.randint(1, 30); A, B = R.randint(1, 9), R.randint(1, 3); roots, C = tree(R, n); Q = []; G = []
        for i in range(n): k = R.choice([0, 1, 1, 4]); G.append(struct.pack('<II', len(Q) | R.getrandbits(4) << 28, len(Q) + k)); Q += [struct.pack('<3H', R.randrange(np) | R.randrange(8) << 13, R.getrandbits(16), R.getrandbits(12)) for _ in range(k)]
        o.put(0xe4, '3iHH', A, B, roots, 0, 1); o.list(0xf4, [struct.pack('<4H', *[R.getrandbits(R.choice([2, 9, 16])) for _ in range(3)], R.randrange(A + B - 1)) for _ in range(n)]); o.list(0xfc, [struct.pack('<ii', *c) for c in C]); o.list(0x104, G)
        o.list(0x10c, [bytes([R.getrandbits(8)]) for _ in range(n)]); o.list(0x114, [bytes(4)] * n); o.list(0x11c, [bytes(4)] * n); o.list(0x124, [bytes(24)] * n); o.list(0x12c, Q); o.list(0x134, pages(R, [0x48000, 0x76000], np)); o.put(0x13c, '12f', *[number(R) for _ in range(12)])
    o.put(8, 'i', len(o.d)); r = R.random(); d = o.d
    if r < .03: d = d[:R.randrange(len(d))]
    elif r < .05: d[R.randrange(8)] ^= 1 << R.randrange(8)
    elif r < .07: struct.pack_into('<i', d, 8, pick(R, 0, -1, len(d) - 1, len(d) + 1, 1))
    return bytes(d)

def csts(R):
    v = pick(R, (0, 0, 0, 1), (0, 0, 0, 2), (0, 0, 0, 3), (0, 0, 0, 0), (1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0)); n = lambda: R.choice([0, 0, 1, 2, 7, 30]); k = n(); d = b'CSTS' + bytes(v)
    turn = lambda: R.uniform(-3.2, 3.2) if R.random() < .7 else pick(R, 0., 1.5707964, -3.1415927, 100., 12345.67)
    d += struct.pack('<i', k) + b''.join(struct.pack('<9f', *[number(R) for _ in range(3)], *[turn() for _ in range(3)], *[number(R) for _ in range(3)]) for _ in range(k))
    for i in range(4 if v > (0, 0, 0, 2) else 1 if v == (0, 0, 0, 2) else 0): k = n(); d += struct.pack('<i', k) + b''.join(struct.pack('<12f4I', *[number(R) for _ in range(12)], *[R.getrandbits(32) for _ in range(4)]) for _ in range(k))
    if R.random() < .1: d = d[:R.randrange(len(d))]
    return d

def bits(R, d): return d[:R.randrange(len(d))] if R.random() < .5 else d
def gsts(R):
    f = pick(R, 4, 4, 4, 3, 3, 2, 0, 5, 255); n = 0xc000 if f >= 4 else 0x8000 if f == 3 else 16; d = pick(R, b'GSTS', b'xxxx') + bytes([0 if R.random() < .9 else R.randint(1, 255), R.getrandbits(8), f, R.getrandbits(8)]) + struct.pack('<I', R.choice([n, n, 0, 7, 0xffffffff])) + R.randbytes(n)
    return d[:R.randrange(12, len(d))] if R.random() < .15 else d + bytes(R.choice([0, 5]))

def area(R, surfaces):
    L = [[]]; n = 1
    for k in range(8):
        L[k] = []; at = 0
        for i in range(n):
            m = R.getrandbits(8) & R.getrandbits(8) if n < 40 else 1 << R.randrange(8)
            if k == 0 and R.random() < .1: m = 0
            L[k].append(at << 8 | m); at += bin(m).count('1')
        n = at; L.append([])
    count = lambda k: len(L[k]) if k < 8 else n; pad = R.choice([0, 0, 4, 12]); body = b''.join(struct.pack('<I%dI' % len(L[k]), len(L[k]), *L[k]) for k in range(8)) + bytes(pad)
    part = lambda b: struct.pack('<I', len(b)) + b; d = part(body) + part(R.randbytes((count(8) * 10 + 7) // 8 + 4 & ~3))
    if surfaces: e = len(L[6]); d += part(R.randbytes((len(L[7]) * 6 + 7) // 8 + 4 & ~3)) + struct.pack('<I', e) + R.randbytes(20 * e)
    return d
def vsts(R):
    n = R.choice([1, 2, 5, 40, 128, 0, 129, 255]); s = R.random() < .8; k = 128 if n == 0 else min(n, 128); d = b'VSTS' + bytes([n, 0 if s else R.randint(1, 255), R.getrandbits(8), 10 if R.random() < .95 else R.randrange(20)]) + b''.join(area(R, s) for _ in range(k))
    return (d[:R.randrange(8, len(d))], True) if R.random() < .15 else (d, False)

WORDS = ['Work/', 'Cave/', 'Data/', '/', '//', 'MinusField_', 'MinusField/', 'MinusField', 'Cave_Akkala_0010', 'C', '.game__cave__CaveResource.gyml', '.crb', '.crbin', '.gyml', '?', 'cave017/', 'x', 'work/', 'A.B', 'Cave/Data/', 'Work/Cave/Data/', '.', 'aFolderWithALongName' * 6]
def word(R):
    if R.random() < .6: return pick(R, '', '/', 'Work/', 'Work/Cave/Data/', 'Cave/Data/', '/Cave/Data/', '/Work/Cave/Data/') + ''.join(R.choice(WORDS) for _ in range(R.randint(0, 6)))
    return ''.join(R.choice(WORDS) for _ in range(R.randint(0, 12)))

def start(main, library, romfs):
    global C, chunks; caveexe.start(main, library, romfs); C = caveexe.C; C.limit = 20; C.blank = b'\0'
    chunks = [p for p in sorted(glob.glob(romfs + '/Cave/cave017/**/*.chunk', recursive=True)) if os.path.getsize(p) < 40000]
import glob
def twice(f):
    out = []
    for fill in (b'\0', b'\xff'):
        C.fill = fill; C.u.mem_write(WORK, fill * 0x40000)
        try: out.append(f())
        except Exception as e:
            if 'nvalid' not in str(e) and 'size ' not in str(e) and 'nhandled' not in str(e): raise
            return 'refused'
    C.fill = b'\0'; return out[0] if out[0] == out[1] else 'refused'

def places(R, w, units, side):
    "units, and places in them"
    P = [(R.randint(-1, 21), R.randint(-1, 17)) for _ in range(6)]
    for _ in range(12):
        x, z = R.randint(0, 3), R.randint(0, 3); P.append((x, z, *[R.randint(-50, u + 50) + b for u, b in zip(units, (w[0] + units[0] * x, w[1], w[2] + units[2] * z))]))
    return P
def answers(P):
    out = ['world %d %s' % (C.valid(), C.world_text())]
    for p in P:
        if len(p) == 2: path, part = C.unit_path(*p); out.append('%s %d' % (path, part if part < 1 << 31 else -1))
        else:
            C.u.mem_write(C.unit + 0x28, struct.pack('<3i', p[0], 0, p[1])); r = C.call(AREA_INDEX, C.unit, p[2] & 0xffffffff | (p[3] & 0xffffffff) << 32, p[4] & 0xffffffff) & 0xffffffff; out.append(str(r if r < 1 << 31 else r - (1 << 32)))
    return '\n'.join(out)

def work(job):
    kind, seed = job; R = random.Random('%s %d' % job); name = '%s %d' % job; d = b''
    if kind == 'path': t = word(R); n = R.choice([255, 255, 255, 63, 31, 15]); C.fresh(); return name, '%s\n%d' % (t, n), d, C.fix_path(t, n + 1)
    if kind == 'actor': t = word(R); C.fresh(); return name, t, d, C.cave_path(t)
    if kind == 'cave':
        d = crbin(R); x = twice(lambda: cave_text(C, 'Cave/cave017/Case/C.crbin', d)); return name, '', d, x if x.startswith('cave 1 1') else 'refused'
    if kind == 'page':
        c = R.choice([2, 3, 3, 5, 5]); quad = c != 5 and R.random() < .5; head = R.randbytes(4)
        if c == 5:
            d = bytearray(open(chunks[R.randrange(len(chunks))], 'rb').read()); d[:4] = head; r = R.random()
            if r < .2: d = d[:R.randrange(0x14, len(d))]
            elif r < .4: struct.pack_into('<I', d, 0xc, struct.unpack_from('<I', d, 0xc)[0] + R.choice([4, 0x1000, 0x10000]))
            elif r < .5: struct.pack_into('<I', d, 0xc, pick(R, 0, 0x10000001, 0xffffffff))
            elif r < .6: struct.pack_into('<I', d, 0x10, struct.unpack_from('<I', d, 0x10)[0] + 0x1000)
            d = bytes(d)
        else:
            b = R.choice([b'', R.randbytes(R.randint(1, 5000)), R.randbytes(50) * R.randint(1, 900), bytes(R.randint(1, 99999))])
            if c == 3:
                b = bytearray(zstandard.ZstdCompressor(level=R.choice([1, 3, 19]), write_checksum=R.random() < .3, write_content_size=R.random() < .9).compress(b)); r = R.random()
                if r < .15: b = b[:R.randrange(len(b))]
                elif r < .4: b[R.randrange(len(b))] ^= 1 << R.randrange(8)
                elif r < .5: b += R.randbytes(9)
            d = head + bytes(b)
        path = 'x.quad' if quad else 'x.chunk'; C.files = Every(d)
        def run(): ok, m, n = C.page(quad, c, path); return 'page %d %d %s' % (ok, n, sha(C.bytes(m, n))) if ok == 1 else 'refused'
        return name, str(c), d, twice(run)
    if kind == 'bounds': d = csts(R); return name, '', d, twice(lambda: bounding_text(C, d))
    if kind == 'grid':
        n = pick(R, 'Dungeon', 'StartIsland', 'MainField', 'MinusField', 'MainField2', 'X'); size = R.choice([10000., 10000., 0., 1000., R.uniform(1, 20000)]); d = b'GSTX' + R.randbytes(4) + struct.pack('<fff4xiiif', *[number(R) for _ in range(3)], R.randint(0, 30), 1, R.randint(0, 30), 0)
        if R.random() < .1: d = d[:R.randrange(len(d))]
        C.files = Every(d)
        def run(): C.grass(n, size); C.grass_at(0, 0, 0, 1); return 'grid %s' % hexes(C.bytes(C.g + 0x1c8, 0x30))
        return name, '%s\n%08x' % (n, struct.unpack('<I', struct.pack('<f', size))[0]), d, twice(run)
    if kind == 'grass':
        d = gsts(R); C.files = {'GrassStats/MinusField/X0_Z0__0_0.vsts': d}
        def run():
            C.grass('MinusField', 10000.); f, on, state, now, *_, n, _ = next(u for u in C.grass_at(-4600, 0, -3600) if u[3][0] == 0 and u[3][2] == 0)
            if not on & 1: return 'refused'
            a, b = C.grass_cells(f, 0, 0); return 'grass %d %d %x %s %s' % (on, state, n, sha(a), sha(b))
        return name, '', d, twice(run)
    if kind == 'world':
        n = pick(R, 'Dungeon012', 'a/b', 'MainField', 'y' * 100, 'z' * 140); side = R.choice([250, 250, 100, 0, 7]); unit = [R.choice([500, 250, 1000, 8000, 777]) for _ in range(3)]; base = [R.randint(-5000, 5000) for _ in range(3)]
        d = b'VSTX' + R.randbytes(4) + struct.pack('<3i4x3i4x3i4x3ii', *unit, *base, *[R.randint(0, 20) for _ in range(3)], *[R.randint(0, 9) for _ in range(3)], side); P = places(R, base, unit, side)
        if R.random() < .1: d = d[:R.randrange(len(d))]
        C.files = Every(d)
        def run(): C.world('Banc/GameBancParam/' + n); return answers(P) if C.valid() else 'refused'
        return name, '%s\n%s' % (n, ' '.join(','.join(map(str, p)) for p in P)), d, twice(run)
    if kind == 'surface':
        P = places(R, (-5000, -4000, -4000), (500, 8000, 500), 250); L = []; mask = R.getrandbits(32); text = ''
        for i in range(R.choice([0, 1, 3, 8, 32, 40])):
            a, b = R.randint(0, 19), R.randint(0, 15); n = pick(R, 'Flag%d' % i, 'Work/A/Flag%d.game__gamedata__Flag.gyml' % i, 'x/y.z.w', '', 'n' * 300, '.gyml'); L.append((n, int(R.random() < .2), (a, 0, b), (a + R.randint(-1, 9), 0, b + R.randint(-1, 9))))
        text = ';'.join('p,%s,%d,%d,%d,%d,%d' % (n, o, lo[0], lo[2], hi[0], hi[2]) if i < 32 and mask >> i & 1 else ',' for i, (n, o, lo, hi) in enumerate(L)); C.files = {}; C.world(None, mask, L)
        return name, '\n%s\n%s' % (' '.join(','.join(map(str, p)) for p in P), text), d, answers(P)
    if kind == 'volume':
        d, cut = vsts(R); x, z = R.randint(0, 19), R.randint(0, 15); C.files = Every(d)
        def run(): C.world(None); t = unit_text(C, x, z, name); return t if t.startswith('unit 1 ') else 'refused'
        t = twice(run)
        return (name, '%d\n%d\n%s' % (x, z, name), d, t) if t == 'refused' or not cut else work((kind, seed + 500000))                     # not asked for anything that is cut off
def safe(job):
    try: return work(job)
    except Exception: import traceback; return job, traceback.format_exc()[-700:]

KINDS = {'path': 4, 'actor': 2, 'cave': 3, 'page': 1, 'bounds': 3, 'grid': 2, 'grass': .4, 'world': 1, 'surface': 1, 'volume': .8}
if __name__ == '__main__':
    main, library, romfs, out = sys.argv[1:5]; n = int(sys.argv[5]) if len(sys.argv) > 5 else 100; seed = int(sys.argv[6]) if len(sys.argv) > 6 else 1; t = time.time(); J = [(k, seed * 1000000 + i) for k, m in KINDS.items() for i in range(int(n * m))]
    with ProcessPoolExecutor(6, initializer=start, initargs=(main, library, romfs)) as e: L = list(e.map(safe, J, chunksize=4))
    for x in [x for x in L if len(x) == 2][:5]: print(*x)
    bad = sum(len(x) == 2 for x in L); L = [x for x in L if len(x) == 4]; part = lambda b: struct.pack('<I', len(b)) + b
    with gzip.open(out, 'wb', 9) as z:
        z.write(struct.pack('<I', len(L)))
        for a, h, d, x in L: z.write(part(a.encode()) + part(h.encode()) + part(d) + part(x.encode()))
    print('%d cases, %d refused, %d failed, %d s' % (len(L), sum(x[3] == 'refused' for x in L), bad, time.time() - t))
