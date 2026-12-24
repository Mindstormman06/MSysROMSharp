# Changes shader files of the game in many ways and writes down what the exe makes of them: ShaderCases-1.2.1.bin.gz for MSysROMSharp.Verify --shader-cases.
# shadercases.py <prefix of the exe> <romfs> <cases> [how many] [seed] [full: with the whole texts]      or: shadercases.py <prefix> <romfs> - "made up 12" (prints one)
import gzip, random
import shaderexe as E
from shaderexe import *

u16 = lambda d, a: struct.unpack_from('<H', d, a)[0]
u32 = lambda d, a: struct.unpack_from('<I', d, a)[0]
u64 = lambda d, a: struct.unpack_from('<Q', d, a)[0]
i = lambda *v: struct.pack('<%dI' % len(v), *[x & 0xffffffff for x in v])
h = lambda *v: struct.pack('<%dH' % len(v), *[x & 0xffff for x in v])
def mask(R): n = R.randrange(1, 9); s = R.randrange(33 - n); return ((1 << n) - 1) << s, s

def bnsh(R, d, g):
    """a container with programs, which begins at g"""
    f = lambda a: u64(d, a) and BASE_OF(d, g) + u64(d, a); r = R.randrange; c = g + u16(d, g + 0x16); n = u32(d, c + 0x1c); p = f(f(c + 0x20) + 0x40 * r(n) + 0x10); x = r(6)
    if x == 0: yield c + 0x10, h(R.choice([1, 4, 2]))
    elif x == 1: yield p, bytes([R.choice([0, 1, 2, 3])])
    elif x == 2: yield f(c + 0x20) + 0x40 * r(n) + 0x10, bytes(8)
    else:
        S = [f(p + 8 + 8 * k) for k in range(6)]; T = f(p + 0x78); T = [f(T + 8 * k) for k in range(6)] if T else []; s = R.choice([a for a in S if a]); t = [a for a in T if a]
        if x == 3: yield s + 0x28, i(r(1 << 20), r(1 << 20)); yield s + 0x18, i(r(u32(d, s + 0x18) + 1))
        elif x == 4 and t: q = R.choice(t); yield q + R.choice([0x28, 0x2c, 0x30, 0x34, 0x4c]), i(r(4))
        elif t:
            q = R.choice(t); D = [f(q + o) for o in (0, 8, 0x10, 0x18, 0x20, 0x50)]; D = [a for a in D if a and u32(d, a + 4)]; at = f(q + 0x38)
            if at and r(2): yield at + 4 * r(4), i(r(9) - 1)
            elif D: yield from tree(R, d, R.choice(D), f)
def BASE_OF(d, g): return 0 if d[:4] != b'FSHA' else g
def tree(R, d, a, f):
    """names, and the tree that finds them"""
    n = u32(d, a + 4); e = a + 8 + 16 * R.randrange(n + 1)
    if R.randrange(2): t = f(a + 0x20 + 16 * R.randrange(n)); k = u16(d, t); yield t + 2 + R.randrange(max(k, 1)), bytes([R.randrange(97, 123)]) if k else b'\0'
    else: yield e + 4 * R.randrange(1), i(R.randrange(64)); yield e + 4 + 2 * R.randrange(2), h(R.randrange(n + 1))
def fsha(R, d):
    r = R.randrange; q = lambda a: u64(d, a); a = q(0x20); m = q(a + 0x10) + 0x100 * r(u16(d, a + 0x40)); x = r(16); w = d[m + 0xea], d[m + 0xeb]; total = 4 * sum(w); n = u16(d, m + 0xe8); keys = q(m + 0x90); stages = d[m + 0xff]
    dyn = r(3) == 0; no = u16(d, m + (0xe6 if dyn else 0xe4)); o = q(m + (0x18 if dyn else 8)) + 0x28 * r(no) if no else 0
    if x <= 1 and o: k, s = mask(R); yield o + 0x20, i(k); yield o + 0x24, bytes([(d[o + 0x1f] if dyn else 0) + r(max(w[dyn], 1)), s])
    elif x == 2 and o: yield o + 0x1a, h(R.choice([r(u16(d, o + 0x18) + 1), 0xffff, r(9)]))
    elif x == 3 and o: yield o + 0x1e, bytes([r(2)]); yield o + 0x1c, h(r(200))
    elif x <= 6 and n:
        row = keys + total * r(n)
        if r(3): yield row + 4 * r(sum(w)), i(r(1 << 32))
        else: yield row, bytes(d[keys + total * r(n):][:total])
    elif x == 7: yield m + 0xf9 + r(6), bytes([R.choice([255, 0, 1, r(max(stages, 1))])]); yield m + 0xe0, i(r(n + 1) - 1)
    elif x == 8 and n: p = q(m + 0x88) + 0x40 * r(n); yield p + 0x30, i(r(1 << 32))
    elif x == 9 and n: p = q(m + 0x88) + 0x40 * r(n); j = r(4); z = stages * d[m + (0xed, 0xee, 0xef, 0xf4)[j]]; t = q(p + 8 * j); yield from [(t + 4 * r(z), i(r(20) - 1))] if t and z else []
    elif x == 10 and d[m + 0xec]: yield q(m + 0x28) + 2 * r(d[m + 0xec]), bytes([r(d[m + 0xec]), r(32)])
    elif x == 11 and d[m + 0xef]:
        p = q(m + 0x58) + 0x20 * r(d[m + 0xef]); yield p + 0x19, bytes([r(6)]); yield p + 0x1a, h(r(u16(d, p + 0x1a) + 1))
        if u16(d, p + 0x1c): yield q(p) + 16 * r(u16(d, p + 0x1c)) + 12, h(r(1 << 16))
    elif x == 12: T = [q(m + y) for y in (0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x78)]; T = [t for t in T if t and u32(d, t + 4)]; yield from tree(R, d, R.choice(T), q)
    elif x == 13 and o: t = q(o + 8); yield from tree(R, d, t, q) if t and u32(d, t + 4) else ()
    elif x == 14: t = q(R.choice([m, a, a + 8])); k = u16(d, t); yield t + 2 + r(max(k, 1)), b'z' if k else b'\0'
    else: yield from bnsh(R, d, q(m + 0xa8))
def bahs(R, d):
    r = R.randrange; a = 0x150 + u32(d, 0x14); p = a + 8; S = []
    for _ in range(u32(d, a + 4)): S.append(p); p += u32(d, p)
    a += u32(d, a); p = a + 8; G = []
    for _ in range(u32(d, a + 4)): G.append(p); p += u32(d, p)
    x = r(10); s = R.choice(S); b = s + 16; g = R.choice(G); m = g + 16 + u32(d, g + 4); M = [m + 8]
    for _ in range(u32(d, m + 4) - 1): M.append(M[-1] + u32(d, M[-1]))
    M = M if u32(d, m + 4) else []; T = [(b + y, z) for y, z in ((0x14, 16), (0x20, 16), (0x2c, 12), (0x38, 12), (0x44, 12), (0x50, 12)) if u32(d, b + y)]
    if x == 0: yield s + 4, i(r(4))
    elif x == 1 and T: y, z = R.choice(T); q = b + u32(d, y + 4) + z * r(u32(d, y)); yield q + 8, i(R.choice([r(300) - 2, r(1 << 32)]))
    elif x == 2 and T: y, z = R.choice(T); yield y, i(r(u32(d, y) + 1))
    elif x == 3 and T: y, z = R.choice(T); q = b + u32(d, y + 4) + z * r(u32(d, y)); yield q, d[b + u32(d, y + 4):][:4]
    elif x == 4: yield g + 8, i(r(16))
    elif x == 5: yield g + 12, i(R.choice([-1, r(len(S)), r(len(S))]))
    elif x == 6 and M:
        t = R.choice(M); q = t + 16 + u32(d, t + 4); n = u32(d, t) - 16 - u32(d, t + 4)
        if r(2): yield q + r(n), R.choice([b'\0', b'7', b'x'])
        else: yield t + 8, i(1 + r(u32(d, t + 8)))
    elif x == 7: yield 0x150 + r(4), b'q'
    elif x == 8: yield b, struct.pack('<Q', r(u32(d, 0x18)))
    else: yield b + 8, i(r(u32(d, b + 8) + 1))
def table(R, d):
    r = R.randrange; a = 4; L = []
    for _ in range(u32(d, 0)): L.append(a); a += 8 + 4 * u32(d, a + 4)
    e = R.choice(L); n = u32(d, e + 4); x = r(4)
    if x == 0: yield 0, i(r(len(L) + 1))
    elif x == 1: yield e, i(R.choice([u32(d, R.choice(L)), r(1 << 32), u32(d, e) - 1]))
    elif x == 2 and n: yield e + 8 + 4 * r(n), i(R.choice([0, r(1 << 32), 0x77]))
    else: k = R.choice(L); m = 8 + 4 * n; yield e, d[k:k + m] if u32(d, k + 4) == n else b''
def kind_of(d): return {b'FSHA': fsha, b'BNSH': lambda R, d: bnsh(R, d, 0), b'BAHS': bahs}.get(bytes(d[:4]), table)
def make(R, d, kind):
    d = bytearray(d); out = []
    def put(at, b):
        assert 0 <= at and at + len(b) <= len(d); d[at:at + len(b)] = b; out.append((at, bytes(b)))
    if kind == 'made up':
        for _ in range(R.choice([1, 2, 4])):
            try: [put(*c) for c in kind_of(d)(R, d) if c[1]]
            except (struct.error, IndexError, ValueError): pass         # an earlier change took away what this one would change
        return out, d
    end = u32(d, 0x18) if d[:4] in (b'FSHA', b'BNSH') else u32(d, 0x1c) if d[:4] == b'BAHS' else len(d)
    for _ in range(R.choice([1, 1, 2])):
        # the numbers that stand in front are the ones that matter most
        at = R.randrange(0x20 if len(d) > 0x1000 else 0, R.choice([0x100, 0x400, 0x4000, end]) if len(d) > 0x4000 else len(d)) & ~3; x = R.random()
        if x < .3: put(at, i(R.choice([0, 0xffffffff, 0x7fffffff, 0x20, u32(d, at) + 4, u32(d, at) - 16, 100000])))
        elif x < .8: put(at + R.randrange(4), bytes([R.randrange(256)]))
        else: put(at, i(R.randrange(1 << 32)))
    return out, d

def tried(d):
    C = E.C
    try: t = '\n'.join({b'FSHA': C.everything, b'BNSH': C.shader_file, b'BAHS': C.agl}.get(bytes(d[:4]), C.table)(bytes(d))); t.encode()
    except (UcError, UnicodeError, AssertionError, KeyError, IndexError, struct.error, ZeroDivisionError): return 'stops'
    except Exception as e:
        if any(x in str(e) for x in ('access', 'UC_ERR', 'for ever', 'repetition', 'reshape', 'cast', 'buffer')): return 'stops'
        raise
    if any(x == '\ufffd' or x < ' ' and x != '\n' for x in t): raise ValueError      # a name points to something that is no text
    return t
def files(romfs):
    """small files of each kind"""
    L = [unpacked(glob.glob(romfs + '/Shader/%s.*.bfsha.zs' % n)[0]) for n in ('merge_tar', 'cave_variations')]
    p = dict(sarc(unpacked(glob.glob(romfs + '/Shader/Appl*.sarc.zs')[0]))); L.append(p['GrassShader.sharcb'])
    B = [dict(sarc(unpacked(f))) for f in sorted(glob.glob(romfs + '/UI/LayoutArchive/*.blarc.zs'))]; T = sorted((d for b in B for n, d in b.items() if n.endswith('.bushvt')), key=len); L += [T[len(T) // 2]]
    S = sorted((d for e in sorted(glob.glob(romfs + '/Effect/*.esetb.byml.zs'), key=os.path.getsize)[-300:] for d in particles(unpacked(e))), key=len); L += [S[0], S[len(S) // 4], S[len(S) // 2]]
    return L
def begin(main, romfs):
    global D
    start(main); E.C.LIMIT = 100000000; E.C.saved = [E.C.raw(a, n) for a, n in E.C.parts]; D = files(romfs)
def work_case(job):
    kind, seed = job; name = '%s %d' % job; R = random.Random(name); n = seed % len(D)
    try:
        for _ in range(20):
            changes, new = make(R, D[n], kind)
            if changes: break
        try:
            E.C.place = 0; out = tried(new)
            if kind == 'broken' and out != 'stops':
                E.C.place = 0x123000
                if tried(new) != out: raise ValueError        # it takes addresses for numbers, so it depends on where the file lies
        except (ValueError, OverflowError, MemoryError, RecursionError): E.C.renew(); return None
        if out == 'stops': E.C.renew()
        return name, n, changes, out
    except Exception: import traceback; E.C.renew(); return name, traceback.format_exc()[-1200:]

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, out = sys.argv[1:4]; t0 = time.time()
    if out == '-': begin(main, romfs); a, b = sys.argv[4].rsplit(' ', 1); print(*work_case((a, int(b))), sep='\n'); sys.exit()
    n = int(sys.argv[4]) if len(sys.argv) > 4 else 1000; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1; J = [(k, seed * 1000000 + x) for k, m in (('made up', 2), ('broken', 1)) for x in range(n * m)]
    with ProcessPoolExecutor(12, initializer=begin, initargs=(main, romfs)) as e: L = [x for x in e.map(work_case, J, chunksize=8) if x]
    bad = [x for x in L if len(x) == 2]; [print(*x) for x in bad[:4]]; L = [x for x in L if len(x) > 2]; part = lambda b: struct.pack('<I', len(b)) + b; t = lambda s: part(s.encode()); F = files(romfs)
    if sys.argv[6:] != ['full']: L = [(n, k, c, o if len(o) < 60 else '#%016x' % struct.unpack('<Q', key(o))) for n, k, c, o in L]
    with gzip.open(out, 'wb', 6) as z:
        z.write(struct.pack('<I', len(F)) + b''.join(part(f) for f in F) + struct.pack('<I', len(L)))
        for name, k, changes, o in L: z.write(t(name) + struct.pack('<II', k, len(changes)) + b''.join(struct.pack('<I', a) + part(c) for a, c in changes) + t(o))
    print('%d files, %d cases, %d stop the exe, %d failed, %d s' % (len(F), len(L), sum(x[3] == 'stops' for x in L), len(bad), time.time() - t0))
