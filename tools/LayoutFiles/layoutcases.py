# Changes the menus of the game in many ways and writes down what the exe makes of them: LayoutCases-1.2.1.bin.gz for MSysROMSharp.Verify --layout-cases.
# layoutcases.py <prefix of the exe> <romfs> <cases> [how many] [seed]      or: layoutcases.py <prefix> <romfs> - "made up 12" (prints one)
import gzip, random
import layoutexe as E
from layoutexe import *

EXTRA = ('AlignOn VerticalAlignOn AlignExtendEdge AlignExtendMiddle AlignDefaultMargin AlignCapture ScissorOn CaptureOn DynamicCaptureOn DynamicCaptureUseName FrameBufferUse LocalizeReplaceTarget LocalizeReplaceOn OpenWithScreen PartsVariationFrame '
    'ResetAnimAtOpen StopRandomInitializeOnly').split()
PANES = (b'pan1', b'pic1', b'wnd1', b'bnd1', b'ali1', b'scr1', b'prt1', b'txt1')
u8 = lambda d, a: d[a]
u16 = lambda d, a: struct.unpack_from('<H', d, a)[0]
u32 = lambda d, a: struct.unpack_from('<I', d, a)[0]
def w32(d, a, v): struct.pack_into('<I', d, a, v & 0xffffffff)
def w16(d, a, v): struct.pack_into('<H', d, a, v & 0xffff)
def wf(d, a, *v): struct.pack_into('<%df' % len(v), d, a, *v)
def string(d, a): return bytes(d[a:d.index(0, a)])
def blocks(d):
    a = u16(d, 6); r = []
    for _ in range(u16(d, 0x10)): r.append((bytes(d[a:a + 4]), a)); a += u32(d, a + 4)
    return r
def widthless(d):
    try: return any(k == b'txt1' and u32(d, a + 0x70) & 0x7fffffff == 0 for k, a in blocks(d))
    except struct.error: return False
def names(d): return [bytes(d[a + 12:a + 36]) for k, a in blocks(d) if k in PANES]
def number(R): return R.choice([0.0, 1.0, -1.0, 0.5, 2.0, 0.37, 10.0, R.uniform(-300, 300), R.uniform(0, 4), R.uniform(0, 60)])

def extra(R, d, a, P):
    n = u16(d, a + 8)
    if not n: return
    e = a + 12 + 12 * R.randrange(n); no, do, c, t = struct.unpack_from('<IIHB', d, e)
    if t == 3:
        if not c: return
        q = e + do; j = u16(d, q + 2)
        if j: p = q + u32(d, q + 4 + 4 * R.randrange(j)); k = u32(d, p); wf(d, p + 4 * R.randrange(7, 30), number(R)) if k in (4, 6) else None
        return
    x = R.random()
    if x < .5 and no:                   # another name, one that the exe looks for
        old = len(string(d, e + no)); fit = [k for k in EXTRA if len(k) <= old]
        if fit: k = R.choice(fit).encode(); d[e + no:e + no + old] = k.ljust(old, b'\0')
    if x > .3 and c:
        if t == 0:
            v = R.choice([b'Center', b'Left', b'Right', b'Top', b'Bottom', b'US', b'EU', b'JPja', b'USen', b'KR\nUSen', b'EUen\r\nUS', b'\nJP', b'USenX', b'CN\r\nTW', b'', R.choice(P).rstrip(b'\0')])
            if len(v) < c: d[e + do:e + do + c] = v.ljust(c, b'\0')
        elif t == 1: w32(d, e + do, R.randrange(-2, 90))
        elif t == 2: wf(d, e + do, abs(number(R)) + .1)        # some of them say how much room a text gets

def material(R, d, a):
    """the materials of a file: colours, how textures repeat, and which parts there are"""
    n = u16(d, a + 8)
    if not n: return
    m = a + u32(d, a + 12 + 4 * R.randrange(n)); f = u32(d, m + 0x1c); x = R.random(); h = m + 0x20; size = 2 + d[h + 1] + sum(16 if d[h] >> i & 1 else 4 for i in range(d[h + 1])); t = h + size; tex = f & 3; s = t + 4 * tex + (4 * tex if f >> 21 & 1 else 0)
    if x < .15: w32(d, m + 0x1c, f ^ R.choice([1 << 11, 1 << 18]))
    elif x < .3 and tex: i = R.randrange(tex); d[t + 4 * i + 2] = R.randrange(256); d[t + 4 * i + 3] = R.randrange(256)
    elif x < .45 and f >> 2 & 3: wf(d, s + 4 * R.randrange(5 * (f >> 2 & 3)), number(R))
    elif x < .55 and f >> 4 & 3: d[s + 20 * (f >> 2 & 3) + 16 * R.randrange(f >> 4 & 3) + R.randrange(8)] = R.randrange(3)
    elif x < .75: d[h + d[h + 2 + R.randrange(2)] + R.randrange(4)] = R.randrange(256)
    elif x < .85: w32(d, m + 0x1c, f & ~(1 << R.choice([9, 10, 12, 14, 17, 19, 20])) if not f >> 12 & 1 else f)
    else: d[m:m + 28] = bytes(d[(q := a + u32(d, a + 12 + 4 * R.randrange(n))):q + 28])

def layout(R, d):
    """one change that a file could have"""
    B = blocks(d); P = names(d); pools = {}
    for k, a in B: pools.setdefault(k, []).append(a)
    k = R.choice([x for x in pools if x not in (b'spi1', b'txl1', b'fnl1', b'grs1', b'gre1', b'pas1', b'pae1')] + [b'prt1', b'prt1', b'txt1', b'usd1', b'wnd1', b'pan1']); a = R.choice(pools.get(k) or [None])
    if a is None: return
    x = R.random()
    if k == b'usd1': return extra(R, d, a, P)
    if k == b'mat1': return material(R, d, a)
    if k == b'lyt1': wf(d, a + R.choice([0xc, 0x10, 0x14, 0x18]), number(R)); return
    if k == b'grp1':
        n = u16(d, a + 0x2a)
        if n and x < .7: i = a + 0x2c + 24 * R.randrange(n); d[i:i + 24] = R.choice(P)
        elif n: w16(d, a + 0x2a, R.randrange(n))
        return
    if k == b'cnt1':
        n = u16(d, a + 0x10)
        if n and x < .5: i = a + u32(d, a + 0xc) + 24 * R.randrange(n); d[i:i + 24] = R.choice(P)
        return
    if k not in PANES: return
    if x < .45:
        y = R.randrange(9)
        if y == 0: d[a + 8] = R.randrange(256)
        elif y == 1: d[a + 9] = R.choice([0, 1, 2]) | R.choice([0, 4, 8]) | R.choice([0, 16, 32]) | R.choice([0, 64, 128])
        elif y == 2: d[a + 10] = R.randrange(256)
        elif y == 3: d[a + 11] = R.randrange(8)
        elif y == 4: d[a + 12:a + 36] = R.choice(P)
        elif y == 5: d[a + 0x24:a + 0x2c] = bytes(R.choice(b'abcXYZ') for _ in range(R.randrange(9))).ljust(8, b'\0')
        else: wf(d, a + 0x2c + 4 * R.randrange(10), number(R))
        return
    if k == b'pic1':
        if x < .7: d[a + 0x54 + R.randrange(16)] = R.randrange(256)
        elif x < .85: w16(d, a + 0x64, R.randrange(u16(d, pools[b'mat1'][0] + 8)))
        elif d[a + 0x66]: d[a + 0x66] = R.randrange(d[a + 0x66])
    elif k == b'wnd1':
        c = a + u32(d, a + 0x68)
        if x < .6: d[a + 0x65] = R.choice([0, 4, 8]) | R.randrange(4) | R.choice([0, 0x10])
        elif x < .8: w16(d, a + 0x54 + 2 * R.randrange(8), R.choice([0, 16, 40, R.randrange(300), -16]))
        elif x < .85: d[a + 0x64] = R.randrange(d[a + 0x64] + 1)
        elif x < .95: d[c + R.randrange(16)] = R.randrange(256)
        elif d[a + 0x64]: d[a + u32(d, a + u32(d, a + 0x6c) + 4 * R.randrange(d[a + 0x64])) + 2] = R.randrange(6)
    elif k == b'ali1': w32(d, a + 0x54, R.randrange(4)) if x < .6 else wf(d, a + 0x58, number(R)) if x < .7 else d.__setitem__(a + R.choice([0x5c, 0x5d]), R.randrange(2))
    elif k == b'txt1':
        f = u16(d, a + 0x5e); i = u32(d, a + 0x80); keep = 0x50 if u32(d, a + 0xa0) and u32(d, a + 0xa4) else 0x40 if u32(d, a + 0xa0) else 0x10 if u32(d, a + 0xa4) else 0
        if x < .6: w16(d, a + 0x5e, R.choice([0, f, 1 << R.choice([0, 2, 3, 5, 8, 9, 10, 11, 12, 13, 14])]) ^ R.choice([0, f & keep, 1, 1 << R.randrange(8, 14)]))
        elif x < .7: d[a + 0x5c] = R.choice([0, 1, 2]) | R.choice([0, 4, 8]); d[a + 0x5d] = R.randrange(8)
        elif x < .8: wf(d, a + R.choice([0x60, 0x70, 0x74, 0x78, 0x7c, 0x84, 0x88, 0x8c, 0x90, 0x9c]), abs(number(R)) + .1)
        elif x < .84: d[a + R.randrange(0x68, 0x70)] = R.randrange(256)
        elif x < .88 and u16(d, a + 0x56): w16(d, a + 0x56, R.randrange(u16(d, a + 0x56)))
        elif i:
            old = len(string(d, a + i)); q = [b'*', b'*x', b'%Label', b'%', b'=', b'=T_A', b'=../T_A', b'=../../A/B', b'=/A/B', b'=A/B/C', b'=..', b'=../../../../../../../A', b'@x', b'x', b'=A//B', b'=/', b'=A/', b'=//A']; q = [z for z in q if len(z) <= old]
            if q: d[a + i:a + i + old] = R.choice(q).ljust(old, b'\0')
    elif k == b'prt1':
        n = u32(d, a + 0x54)
        if x < .55 or not n: wf(d, a + R.choice([0x58, 0x5c]), R.choice([1, 1, .5, 2, 1.3, .25])); return
        e = a + 0x60 + 0x28 * R.randrange(n); block, ext, basic = struct.unpack_from('<3I', d, e + 0x1c)
        if x < .65: d[e + 0x18] = R.randrange(1, 8)
        elif x < .8 and basic: d[e + 0x19] = R.randrange(256)
        elif x < .9: d[e + 0x1a] = R.randrange(4)
        elif x < .95: v = R.choice([ext, ext, 0, 1]); d[e + 0x1b] = R.randrange(3) if v > 1 else 0; w32(d, e + 0x20, v)
        elif x < .97: w32(d, e + 0x1c, 0)
        else: d[e:e + 24] = bytes(d[(q := a + 0x60 + 0x28 * R.randrange(n)):q + 24])
        if block == 0 and basic == 0 and x >= .95: d[e + 0x19] = 0

def tracks(d):
    B = dict(blocks(d)); a = B.get(b'pai1')
    if a is None: return []
    t = a + u32(d, a + 0x10); r = []
    for i in range(u16(d, a + 0xe)):
        c = a + u32(d, t + 4 * i); kind = d[c + 0x1d]; q = c + (u32(d, c + 0x20) if kind in (2, 4) else 0x20)
        for j in range(d[c + 0x1c]):
            k = c + u32(d, q + 4 * j); r += [(a, c, bytes(d[k:k + 4]), k + u32(d, k + 8 + 4 * l)) for l in range(d[k + 4])]
    return r
def animation(R, d, P):
    T = tracks(d); x = R.random()
    if not T: return
    a, c, kind, k = R.choice(T); n = u16(d, k + 4); q = k + u32(d, k + 8); step = d[k + 2] == 1; each = 8 if step else 12
    if d[k + 2] == 3: return
    if x < .3 and n: i = q + each * R.randrange(n); wf(d, i, R.choice([0.0, 0.0005, 5.0, float(u16(d, a + 8)), u16(d, a + 8) * .37, R.uniform(0, 100)]))
    elif x < .5 and n: i = q + each * R.randrange(n) + 4; w16(d, i, R.randrange(max(u16(d, a + 0xc), 2))) if step else wf(d, i, number(R), number(R))
    elif x < .6 and n: w16(d, k + 4, R.randrange(1, n + 1))
    elif x < .72 and sum(t[3] + u32(d, t[3] + 8) == q for t in T) == 1 and not step and n >= 3 and kind not in (b'FLTP', b'FLVI', b'FLWN', b'FLEU'):            # curves with other ways from a value to the next. No file of the game has them
        m = min((12 * n - 4) // 28, R.randrange(1, 4)); d[k + 2] = 3; w16(d, k + 4, m); w16(d, q, m); w16(d, q + 2, 0); s = 0.0
        for j in range(m):
            e = 4 + 4 * m + 24 * j; w32(d, q + 4 + 4 * j, e); l = R.choice([1.0, 10.0, u16(d, a + 8) * R.random() + .1, float(u16(d, a + 8) or 1)]); w32(d, q + e, R.randrange(19 if R.random() < .1 else 16)); w32(d, q + e + 4, 0); wf(d, q + e + 8, number(R), number(R), s, l); s += l
    elif x < .8: d[k + 1] = R.randrange({b'FLPA': 10, b'FLVC': 17, b'FLTS': 5, b'FLMC': 0x20, b'FLWN': 4}.get(kind, d[k + 1] + 1))
    elif x < .85: w16(d, a + 8, R.randrange(1, 200)); d[a + 10] = R.randrange(2)
    elif x < .95 and d[c + 0x1d] == 0: d[c:c + 24] = R.choice(P)
    elif kind != b'FLEU': d[k] = R.randrange(3)

def spoil(R, d):
    """words that are something else"""
    for _ in range(R.choice([1, 1, 3])): i = R.randrange(0x14, len(d) - 4) & ~3; old = u32(d, i); w32(d, i, R.choice([0, 1, old + 4, old - 4, old ^ 1 << R.randrange(32), old + 0x100, R.randrange(64), 0x40000000]))

ENTRY = {}
def entry(archive, name):
    """where the archive says at what place a file is"""
    if archive not in ENTRY:
        d = archives(C.romfs)[archive]; n, data = u16(d, 0x1a), u32(d, 12); base = 0x20 + 16 * n + 8; ENTRY[archive] = data, {d[(q := base + 4 * (u32(d, 0x24 + 16 * i) & 0xffffff)):d.index(b'\0', q)].decode(): 0x20 + 16 * i + 8 for i in range(n)}
    return ENTRY[archive]
def parts(d): return {string(d, a + 0x60 + 0x28 * u32(d, a + 0x54)).decode() for k, a in blocks(d) if k == b'prt1'}

def make(R, archive, kind):
    F = FILES.setdefault(archive, files(archives(C.romfs)[archive])); L = sorted(f[5:-6] for f in F if f.endswith('.bflyt')); of = lambda l: [f for f in sorted(F) if f.startswith('anim/' + l + '_') and f.endswith('.bflan') and max((x for x in L if f[5:].startswith(x + '_')), key=len) == l]
    while True:
        l = R.choice(L)
        if len(F['blyt/%s.bflyt' % l]) < 60000: break
    all = [l]
    for x in all: all += [p for p in parts(F['blyt/%s.bflyt' % x]) if p not in all]
    A = of(l); play = R.sample(A, min(len(A), 2)); new = {}; pick = lambda: R.choice([l, l, R.choice(all)])
    for _ in range(R.choice([2, 5, 10]) if kind == 'made up' else 1):
        if R.random() < .35:
            f = R.choice(play) if play and R.random() < .8 else R.choice(of(pick()) or A or ['blyt/%s.bflyt' % l])
        else: f = 'blyt/%s.bflyt' % pick()
        d = new.setdefault(f, bytearray(F[f]))
        if kind == 'broken': spoil(R, d)
        elif f.startswith('blyt'): layout(R, d)
        else: animation(R, d, names(F['blyt/%s.bflyt' % next(x for x in sorted(all, key=len, reverse=True) if f.startswith('anim/' + x + '_'))]))
    return l, R.choice(['USen', R.choice(LANGUAGES)]), [f[6 + len(l):-6] for f in sorted(play)], {f: bytes(d) for f, d in new.items()}
FILES = {}

def tried(f):
    try: return '\n'.join(f())
    except (UcError, UnicodeDecodeError): return 'refused'
    except Exception as e:
        if 'access' in str(e) or 'UNMAPPED' in str(e) or 'UC_ERR_EXCEPTION' in str(e) or 'for ever' in str(e): return 'refused'
        raise
def read(archive, l, g, play, new, around):
    """the changed files stand somewhere else, with something behind them that is not always the same"""
    ready(archive); a = C.q(C.heap + 0x40); C.u.mem_write(C.top, bytes(max(a - C.top, 0))); C.w(C.heap + 0x40, C.top); data, where = entry(archive, ''); keep = C.top
    for f, d in new.items(): p = C.put(bytes(d) + around * 0x400) - C.at_ - data; C.word(C.at_ + where[f], p, p + len(d))
    C.top = C.q(C.heap + 0x40)
    try: return tried(lambda: text(archive, l, g, play))
    finally:
        C.top = keep
        for f in new: C.u.mem_write(C.at_ + where[f], C.archive_data[where[f]:where[f] + 8])
def work_case(job):
    kind, seed = job; name = '%s %d' % job; R = random.Random(name); C = E.C; globals()['C'] = C; archive = R.choice(['Common'] * 6 + ['Title', 'Boot'])
    try:
        c = make(R, archive, kind)
        if any(widthless(b) for f, b in c[3].items() if f.endswith('.bflyt')): return None        # a text of no width asks for endless memory
        out = read(archive, *c, b'\0\0\0\0')
        if kind == 'broken' and read(archive, *c, b'\x13\x57\x24\x01') != out: return None
        return None if 'system-' in out else (name, archive, *c, out)        # it has written into its own files
    except AssertionError: C.archive = None; return None         # vector graphics
    except UcError: C.archive = None; return None         # the exe has spoilt its memory
    except Exception: import traceback; C.archive = None; return name, traceback.format_exc()[-1200:]

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, out = sys.argv[1:4]; t0 = time.time()
    if out == '-': start(main, romfs); a, b = sys.argv[4].rsplit(' ', 1); r = work_case((a, int(b))); print(*(r or ['left out']), sep='\n'); sys.exit()
    n = int(sys.argv[4]) if len(sys.argv) > 4 else 1000; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1; J = [(k, seed * 1000000 + i) for k, m in (('made up', 2), ('broken', 1)) for i in range(n * m)]
    with ProcessPoolExecutor(12, initializer=start, initargs=(main, romfs)) as e: L = [x for x in e.map(work_case, J, chunksize=4) if x]
    bad = [x for x in L if len(x) == 2]; [print(*x) for x in bad[:4]]; L = [x for x in L if len(x) > 2]; part = lambda b: struct.pack('<I', len(b)) + b; t = lambda s: part(s.encode('utf-8', 'replace'))
    with gzip.open(out, 'wb', 6) as z:
        z.write(struct.pack('<I', len(L)))
        for name, archive, l, g, play, new, o in L: z.write(t(name) + t(archive) + t(l) + t(g) + t('\n'.join(play)) + struct.pack('<I', len(new)) + b''.join(t(f) + part(d) for f, d in new.items()) + t(o))
    print('%d cases, %d of them refused, %d failed, %d left out, %d s' % (len(L), sum(x[6] == 'refused' for x in L), len(bad), len(J) - len(L) - len(bad), time.time() - t0))
