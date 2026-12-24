# Changes effect files of the game in many ways and writes down what the exe makes of them: EffectCases-1.2.1.bin.gz for MSysROMSharp.Verify --effect-cases.
# effectcases.py <prefix of the exe> <romfs> <cases> [how many] [seed]      or: effectcases.py <prefix> <romfs> - "made up 12" (prints one)
import gzip, random
import effectexe as E
from effectexe import *

FILES = 45
ANIMATIONS = [b'EAES', b'EAER', b'EAET', b'EAC0', b'EAC1', b'EATR', b'EAPL', b'EAA0', b'EAA1', b'EAOV', b'EADV', b'EASL', b'EASS', b'EAGV']
SIZES = {n.encode(): (size, sets) for n, size, sets in FIELDS}
u32 = lambda d, a: struct.unpack_from('<I', d, a)[0]
def walk(d, a, parent=b''):
    """all blocks: kind, place, kind of the block that they are in"""
    while 1:
        k = bytes(d[a:a + 4]); yield k, a, parent; c, n, s = struct.unpack_from('<III', d, a + 8)
        if k in (b'GRSN', b'G3PR', b'ESTA', b'PRMA', b'TRMA', b'ESET', b'EMTR') and c != 0xffffffff: yield from walk(d, a + c, k)
        if k == b'EMTR' and s != 0xffffffff: yield from walk(d, a + s, b'section')
        if n in (0, 0xffffffff): return
        a += n
def blocks(d): p = d.find(b'VFXB    '); return list(walk(d, p + struct.unpack_from('<H', d, p + 0x16)[0]))
def number(R): return R.choice([0.0, 1.0, -1.0, .5, 2.0, 1e-40, .37, 10.0, R.uniform(-9, 9), R.uniform(0, 1), R.uniform(0, 90)])
def f(*v): return struct.pack('<%df' % len(v), *v)
def i(*v): return struct.pack('<%dI' % len(v), *[x & 0xffffffff for x in v])
def keys(R, n, end):
    t = sorted(R.uniform(0, end) for _ in range(n))
    if n and R.random() < .6: t[0] = 0.0
    if R.random() < .1: R.shuffle(t)
    return b''.join(f(number(R), number(R), number(R), x) for x in t)

def emitter(R, a, d):
    """a: the place of its numbers"""
    x = R.randrange(12); r = R.randrange
    if x == 0: j = r(6); yield a + 0x1028 + 16 * j, bytes([r(8), r(2), r(2), r(2), r(6), r(2), r(2), r(2)]); yield a + 0x148 + 0x90 * j, f(R.choice([0.0, 1.0, 3.0, 4.5, 16.0, 32.0]))
    elif x == 1: yield a + 0xf44, bytes(R.choice([0, 0, 2, 3]) for _ in range(4)); yield a + 0xf48, f(*[number(R) for _ in range(8)])
    elif x == 2: j = r(10); yield a + 0x80 + 4 * j, i(r(9)); yield a + (0x690 + 0x80 * j if j < 4 else 0x8d0 + 0x80 * (j - 4)), keys(R, 8, 1); yield a + 0xe40 + min(j, 4), bytes([R.choice([0, 1, 0, 1, 2])])
    elif x == 3: yield a + 0xe00, bytes(r(2) for _ in range(5)); yield a + 0xdfc, bytes(r(3) if j == 0 else r(2) for j in range(4)); yield a + 0xc10, f(*[number(R) for _ in range(36)])
    elif x == 4: yield a + 0xe28, bytes(r(2) for _ in range(10)); yield a + 0xe34, i(r(1 << 32), r(1 << 32), r(5000) - 100)
    elif x == 5: yield a + 0xd90, bytes([R.choice([2, 5, 6, 13, 15, r(20)]), r(2), r(2), r(8), r(256), r(6)]); yield a + 0xdcc, i(R.choice([0, 0, 1, 2, -1]))
    elif x == 6: yield a + 0xd48, bytes(r(2) for _ in range(4)); yield a + 0xd54, i(r(20)); yield a + 0xd60, i(r(20)); yield a + 0xdf8, bytes([r(2)])
    elif x == 7: yield a + 0xf8f, bytes([R.choice([0, 1, 0x10, 0x20, 0x30, 0x21])]); yield a + 0xe49, bytes(R.choice([0, 1, 0x20, 0x40, 0x10, 0x41]) for _ in range(3)); yield a + 0xca3, bytes([r(3)])
    elif x == 8: yield a + 0xe08, i(R.choice([0, 1, 5, 100, -1, r(1000)]))
    elif x == 9: yield a + 0xcc0, f(*[number(R) for _ in range(15)])
    elif x == 10: j = R.choice([0xdd0, 0xe20, 0xe18]); yield a + j, struct.pack('<Q', R.choice(IDS + [0xffffffffffffffff, 12345])); yield a + 0xdf9, bytes([r(2)])
    else: yield a + 0x10, R.choice([b'Smoke\0', b'\xe3\x83\x86\0', b'\0', b'A' * 60 + b'\0'])
def section(R, k, h, d):
    a = h + u32(d, h + 0x14); size = u32(d, h + 4); r = R.randrange
    if k in ANIMATIONS:
        if R.random() < .3: yield h, R.choice(ANIMATIONS)
        n = u32(d, a + 4); m = r(n + 1); yield a, bytes([r(2), r(2), R.choice([0, 1, 0, 1, 2])]); yield a + 4, i(m); yield a + 12, keys(R, m, R.choice([1, 10, 100]))
    elif k in SIZES and SIZES[k][1]:
        yield a, bytes(r(2) for _ in range(3 if k != b'FRN1' else 0))
        for c in SIZES[k][1]: yield a + c, i(r(2), r(2), r(2), r(9), r(200), r(3)) + keys(R, 8, 1)
    elif k[:2] == b'EP':
        if R.random() < .3: yield h, R.choice([b'EP01', b'EP02']) if size - 0x20 >= 0x28 else b'EP01'
        yield a + 4, f(number(R), R.choice([0, 1, 8, 100, 1e4, number(R)]), R.choice([0, 1, 8, 100, 1e4, number(R)]))
    elif k in SIZES and SIZES[k][0] > 4: yield a, i(r(1 << 32)); yield a + 4, f(*[number(R) for _ in range(SIZES[k][0] // 4 - 1)])
    if R.random() < .08: yield h, R.choice([b'none', b'CUDP', k])        # goes without the section
def make(R, d, B, kind):
    d = bytearray(d); out = []; p = d.find(b'VFXB    ')
    def put(at, b): d[at:at + len(b)] = b; out.append((at, bytes(b)))
    if kind == 'broken':
        for _ in range(R.choice([1, 1, 2])):
            k, h, up = R.choice([b for b in B if b[0] not in (b'GRSR', b'GRSC')]); x = R.random(); at = h + 4 * R.randrange(8)
            if x < .35: put(at, i(R.choice([0, 0xffffffff, 0x20, 0x7fffffff, u32(d, at) + 4, u32(d, at) - 16, R.randrange(1 << 32)])))
            elif x < .5: put(h, R.choice(B)[0])
            elif x < .9: a = h + u32(d, h + 0x14) if u32(d, h + 0x14) < 0x1000 else h; at = min(a + R.randrange(0x1100 if k == b'EMTR' else 0x100), p + u32(d, p - 8) - 8); put(at, R.choice([bytes([R.randrange(256)]), i(R.choice([0, -1, 9, 100000, R.randrange(1 << 32)]))]))
            else: put(p + R.choice([0, 8, 9, 10, 11, 0x16]), bytes([R.randrange(256)]))
        return out, d
    for _ in range(R.choice([2, 4, 8])):
        k, h, up = R.choice([b for b in B if b[0] == b'EMTR' or b[2] in (b'section', b'PRMA') or b[0] == b'ESET'])
        if k == b'EMTR': [put(*c) for c in emitter(R, h + u32(d, h + 0x14), d)]
        elif k == b'PRIM':
            a = h + u32(d, h + 0x14); n, m = u32(d, a + 8), u32(d, a + 0x38); x = R.random()
            if x < .4: put(a + 0x3c + 4 * R.randrange(5), i(0))
            elif x < .7: put(a + 8, i(R.randrange(n + 1)))
            else: put(a, struct.pack('<Q', R.choice(IDS)))
        elif k == b'ESET': put(h + u32(d, h + 0x14) + 0x10, R.choice([b'Fire\0', b'\0', b'\xe7\x82\x8e\0']))
        else: [put(*c) for c in section(R, k, h, d)]
    return out, d

def tried(d):
    try: return '\n'.join(text(bytes(d)))
    except (UcError, UnicodeDecodeError, AssertionError, KeyError): return 'stops'
    except Exception as e:
        if 'access' in str(e) or 'UC_ERR_EXCEPTION' in str(e) or 'for ever' in str(e): return 'stops'
        raise
IDS = []
def renew(): E.C.renew()
def begin(main, romfs):
    global D
    start(main); E.C.LIMIT = 30000000; E.C.saved = [E.C.raw(a, n) for a, n in E.C.parts]; D = []
    for n in chosen(romfs): d = unpacked(n); D.append((d, blocks(d)))
    IDS.extend(sorted({struct.unpack_from('<Q', d, h + u32(d, h + 0x14))[0] for d, B in D for k, h, _ in B if k in (b'PRIM', b'TRIM')}))
def chosen(romfs, _=[]):
    """small files that together have all kinds of blocks"""
    if _: return _
    L = [(os.path.getsize(f), f) for f in glob.glob(romfs + '/Effect/*.esetb.byml.zs')]; have = {}
    for s, f in sorted(L)[:900]:
        k = {b[0] for b in blocks(unpacked(f)) if b[0].strip(b'\0')}
        if any(have.get(x, 0) < 3 for x in k):
            _.append(f)
            for x in k: have[x] = have.get(x, 0) + 1
        if len(_) == FILES: break
    return _
def work_case(job):
    kind, seed = job; name = '%s %d' % job; R = random.Random(name); n = R.randrange(len(D)); d, B = D[n]
    try:
        changes, new = make(R, d, B, kind)
        try: out = tried(new)
        except (ValueError, OverflowError, MemoryError, RecursionError): renew(); return None         # not even the exe's result can be written down
        if out == 'stops': renew()        # it may have written anywhere
        return name, n, changes, out
    except Exception: import traceback; return name, traceback.format_exc()[-1200:]

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, out = sys.argv[1:4]; t0 = time.time()
    if out == '-': begin(main, romfs); a, b = sys.argv[4].rsplit(' ', 1); print(*work_case((a, int(b))), sep='\n'); sys.exit()
    n = int(sys.argv[4]) if len(sys.argv) > 4 else 1000; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1; J = [(k, seed * 1000000 + i) for k, m in (('made up', 2), ('broken', 1)) for i in range(n * m)]
    with ProcessPoolExecutor(12, initializer=begin, initargs=(main, romfs)) as e: L = [x for x in e.map(work_case, J, chunksize=8) if x]
    bad = [x for x in L if len(x) == 2]; [print(*x) for x in bad[:4]]; L = [x for x in L if len(x) > 2]; part = lambda b: struct.pack('<I', len(b)) + b; t = lambda s: part(s.encode('utf-8', 'replace')); files = [unpacked(f) for f in chosen(romfs)]
    with gzip.open(out, 'wb', 6) as z:
        z.write(struct.pack('<I', len(files)) + b''.join(part(f) for f in files) + struct.pack('<I', len(L)))
        for name, i, changes, o in L: z.write(t(name) + struct.pack('<II', i, len(changes)) + b''.join(struct.pack('<I', a) + part(c) for a, c in changes) + t(o))
    print('%d files, %d cases, %d refused, %d stop the exe, %d failed, %d s' % (len(files), len(L), sum(x[3] == 'refused' for x in L), sum(x[3] == 'stops' for x in L), len(bad), time.time() - t0))
