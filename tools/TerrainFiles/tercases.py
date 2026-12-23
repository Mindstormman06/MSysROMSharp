# Makes up terrain scenes and image archives that the game does not have, lets the TotK 1.2.1 exe load them (see terrain.py), and writes both down.
# Usage: python tercases.py <main121> <sdk121.bin> <TerrainCases-1.2.1.bin.gz> <scenes> <image files> [seed]
# "refused": the exe turns the file down, stops, or takes bytes from outside of the file. The last is found by loading twice with other bytes around it.
import random, gzip, time, zstandard
from concurrent.futures import ProcessPoolExecutor
from terrain import *

KINDS = [(0x0000, b'height', b'hght', 5, b'HeightMapResource'), (0x0100, b'normal', b'norm', 10, b'NormalMapResource'), (0x2000, b'material', b'mate', 29, b'MaterialMapResource'),
    (0x4000, b'grass', b'grass.extm', 29, None), (0x4100, b'water', b'water.extm', 39, b'WaterMapResource'), (0x5000, b'bake', b'bake.extm', 1, None)]
CLASSES = [None, b'Basis', b'HierarchicalHeightBounding', b'HeightMapResource', b'NormalMapResource', b'MaterialMapResource', b'WaterMapResource', b'Else', b'waterMapResource', b'0']

class Out:
    "a .tscb: words, and pointers counted from themselves"
    def __init__(s, n): s.d = bytearray(n)
    def u(s, at, *v): struct.pack_into('<%dI' % len(v), s.d, at, *[x & 0xffffffff for x in v])
    def f(s, at, *v): struct.pack_into('<%df' % len(v), s.d, at, *v)
    def new(s, n): s.d += bytes(-len(s.d) % 4); a = len(s.d); s.d += bytes(n); return a
    def to(s, at, a): s.u(at, a - at)
    def text(s, at, b):
        if b is None: return
        a = s.new(0); s.d += b; s.d += bytes(4 - len(b) % 4); s.to(at, a)

def infos(R, images):
    L = []
    for t, name, ext, fmt, cls in R.sample(KINDS, R.randint(1, 6)) if R.random() < .5 else KINDS:
        w, m, mip = (R.choice([256, 256, 64, 128]), 2, 1) if R.random() < .5 and not images else (R.choice([0, 1, 2, 3, 4, 5, 7, 8, 16, 30, 32, 33, 64]), R.randint(0, 3), R.choice([1, 1, 1, 0, -1, 2, 3, 9, 20]))
        f = R.choice([975, 1007, 1119, 1136, 1359, 1391, 1293, 1965, 1933, 1037, R.getrandbits(11)])
        if images: f = f & ~0x10 | (R.random() < .1) << 4 | 4; mip = 1 if R.random() < .8 else mip
        if images and cls and R.random() < .7: f |= 2
        if R.random() < .15: fmt = R.choice([x for x in range(1, 93) if x not in (27, 28)])
        if R.random() < .1: cls = R.choice(CLASSES)
        if not images and R.random() < .1: t = R.randrange(8) << 13 | R.randrange(32) << 8 | R.getrandbits(8)
        if not images and R.random() < .1: name, ext = R.choice([None, b'', b'aNameThatIsMuchTooLong', b'x']), R.choice([None, b'', b'an.extension.that.is.too.long'])
        L.append([t, w, m, mip, fmt, R.choice([1, 1, 1, 1, 2, 3, 0]) if images else R.choice([1, 1, 0, 2, 3, 5]), R.randrange(4), [R.choice(KINDS)[0] for _ in range(R.choice([0, 0, 0, 1, 2, 3]))], [R.choice([0, .5, 1, R.uniform(-2, 2)]) for _ in range(4)], f, name, ext, cls])
    if not images and R.random() < .1: L.append(list(R.choice(L)))
    if not images and R.random() < .03: L += [[i << 8 | 0x6000] + L[0][1:] for i in range(3)]
    return L

def areas(R, L, images, old=False):
    size = R.choice([1000., 5000., 1024., 1., 0.5, 700., 16.]) if R.random() < .9 else R.uniform(.1, 9000); cx, cz = R.choice([0, 0, size / 2, R.uniform(-size, size)]), R.choice([0, 0, size / 2, R.uniform(-size, size)])
    out = []; n = R.choice([1, 2, 5, 12, 30]) if not images else R.choice([5, 9, 21, 40]); wide = R.random()
    for i in range(n):
        if i == 0: d, x, z = 0, cx, cz
        elif R.random() < (.6 if not images else .9):                                      # a child of one there is
            _, px, pz, d = R.choice(out)[:4]; d = min(d + (1 if R.random() < .9 else 2), 12); q = size / 2 ** (d + 1); x, z = px + R.choice([-q, q]), pz + R.choice([-q, q])
        else: d = R.randint(0, 5) if wide < .5 else R.randint(-2, 6); k = 1 if wide < .7 else 4; x, z = cx + R.uniform(-k, k) * size / 2, cz + R.uniform(-k, k) * size / 2
        out.append((size / 2 ** d * (1 if R.random() < .97 else R.uniform(.6, 1.7)), x, z, d))
    A = []
    for i, (s, x, z, d) in enumerate(out):
        r = R.random(); name = b'%X%09X' % (max(d, 0), i) if r < .8 or images else None if r < .83 else b'' if r < .86 else b'0123456789AB'[:R.randint(1, 12)]
        if images and R.random() < .05: name = b'500000000%d' % R.randrange(3)
        if images and R.random() < .05: name = b'%08x' % R.getrandbits(32)
        have = [k for k in L if R.random() < .85 and (not old or k[0] >> 8 != 0xe0)]                       # an old scene can't have images of unknown kinds
        if not images and R.random() < .1: R.shuffle(have)
        P = [(k[0] if images or old or R.random() < .98 else R.randrange(8) << 13, R.random() < .1, R.choice([0, .5, R.uniform(-3, 3), R.uniform(-.2, .2), 1 / 16384]), R.choice([0, 1, .75, R.uniform(-3, 3), 2, 1.99999])) for k in have]
        A.append((x, z, s, R.random() < .9, name, P))
    return A, size, cx, cz

def scene(R, images=False):
    minor = 7 if images or R.random() < .6 else R.randrange(9); L = infos(R, images); A, size, cx, cz = areas(R, L, images, minor < 7); o = Out(0x7c)
    o.d[0:4] = b'TSCB'; o.u(4, 0xc | minor << 8 | R.getrandbits(16) << 16, 1); near = R.random() < .8
    o.f(0x10, *R.choice([(1., 1.), (1., 1100.), (2., 500.), (.5, 1.), (R.uniform(.1, 3), R.uniform(1, 2000))])); o.f(0x50, *(cx, cz, size) if near else (R.uniform(-size, size), R.uniform(-size, size), R.uniform(1, 9000)))
    M = R.choice([0, 1, 7, 100, 128]) if not images else 0; o.u(0x30, len(L), M, len(A), R.choice([0, 1, 5, 300]))
    p = o.new(4 * len(L)); o.to(0x70, p)
    for i, (t, w, m, mip, fmt, lv, filt, dep, col, f, name, ext, cls) in enumerate(L):
        e = o.new(0x70); o.to(p + 4 * i, e); o.u(e, t); o.u(e + 0x10, w, m, mip, fmt, lv, filt); o.u(e + 0x30, len(dep), *dep); o.f(e + 0x40, *col); o.u(e + 0x50, f); o.text(e + 0x60, name); o.text(e + 0x64, ext)
        if R.random() < .8: o.text(e + 0x68, R.choice(['法線', 'bake', 'a longer name than there is room', '']).encode('utf-16le') + b'\0\0')
        o.text(e + 0x6c, cls)
    if M or R.random() < .5:
        p = o.new(4 * M); o.to(0x74, p)
        for i in range(M): e = o.new(0x40); o.to(p + 4 * i, e); o.u(e, R.randrange(200)); o.f(e + 0x10, *[R.uniform(0, 1) for _ in range(12)])
    p = o.new(4 * len(A)); o.to(0x78, p)
    for i, (x, z, s, vis, name, P) in enumerate(A):
        e = o.new(0x68); o.to(p + 4 * i, e); o.f(e, x - (cx if near else 0), z - (cz if near else 0), s); o.u(e + 0x20, len(P)); o.u(e + 0x40, vis | R.getrandbits(3) << 1); o.text(e + 0x60, name)
        q = o.new(4 * len(P)); o.to(e + 0x64, q)
        for k, (t, ed, lo, hi) in enumerate(P): g = o.new(0x28); o.to(q + 4 * k, g); o.u(g, t); o.d[g + 6] = ed | R.getrandbits(2) << 1; o.f(g + 0x20, lo, hi)
    d = o.d; d += bytes(-len(d) % 4); o.u(0xc, len(d) - 0x10); r = R.random() if not images else 1
    if r < .1:                                                                                                                  # the other byte order
        for i in range(8, len(d), 4): d[i:i + 4] = d[i:i + 4][::-1]
    if r < .13: d = d[:R.randrange(len(d))]
    elif r < .16: d[R.choice((0, 1, 2, 3, 4, 6, 7))] ^= 1 << R.randrange(8)
    d = bytes(d)
    if .16 < r < .3: d = b'TSCZ' + bytes(12) + zstandard.ZstdCompressor().compress(d)
    return d

def hashed(n):
    h = 0
    for c in n: h = (h * 0x65 + c) & 0xffffffff
    return h
def archive(files, R):
    files = sorted(files, key=lambda f: hashed(f[0])); names = b''; nodes = b''; data = b''; seen = {}
    for n, d in files:
        data += bytes(-len(data) % R.choice([4, 4, 64])); h = hashed(n); seen[h] = seen.get(h, 0) + 1; m = n.split(b'.')[0]; bare = len(m) == 8 and R.random() < .7                                  # without a name: the hash is the name
        nodes += struct.pack('<4I', int(m, 16) if bare else h, 0 if bare else 1 << 24 | len(names) // 4, len(data), len(data) + len(d)); data += d; names += n + bytes(4 - len(n) % 4)
    head = 0x20 + len(nodes) + 8 + len(names); start = head + 63 & ~63
    return b'SARC' + struct.pack('<HHIIHH', 0x14, 0xfeff, start + len(data), start, 0x100, 0) + b'SFAT' + struct.pack('<HHI', 0xc, len(files), 0x65) + nodes + b'SFNT' + struct.pack('<HH', 8, 0) + names + bytes(start - head) + data

def start(main, library):
    global T; P.load_image(main); nvn.load_sdk(library); T = Terrain(); T.limit = 3; T.blank = b'\0'               # what a file leaves of an image is as it was in memory
def twice(f):
    "refused if the exe stops, or takes what is not in the file"
    out = []
    for fill in (b'\0', b'\xff'):
        T.fill = fill; T.u.mem_write(WORK, fill * 0x40000)
        try: out.append(f())
        except Exception as e:
            if 'nvalid' not in str(e) and 'size ' not in str(e): raise
            return 'refused'
    return out[0] if out[0] == out[1] else 'refused'
def work(seed):
    R = random.Random(seed[1]); name = '%s %s' % seed
    if seed[0] == 'scene':
        d = scene(R); size = int.from_bytes(d[12:16], 'big')
        if d[:4] == b'TSCB' and d[8:12] == b'\0\0\0\1' and size + 16 > len(d): return name, d, -1, b'', 'refused'          # the exe turns the bytes of the memory after it too
        return name, d, -1, b'', twice(lambda: '\n'.join(T.scene_text()) if T.load_scene('TerrainArc/Case', d) else 'refused')
    while True:
        d = scene(R, True)
        try: ok = T.load_scene('TerrainArc/Case', d); Q = list(requests(T)) if ok else []
        except Exception: continue
        if Q: break
    k = R.randrange(len(Q)); a, i = Q[k]; w = struct.unpack('<8I', T.bytes(i + 0x10, 32)); n = (w[5] + 3 & ~3) + w[7]; ext = T.cstr(T.q(i + 0x68)).encode(); near = [x for x in T.areas() if T.b(x) & 15 == T.b(a) & 15]; flags = struct.unpack('<I', T.bytes(i + 6, 4))[0]
    def data():
        k = max(0, n if R.random() < .8 else n + R.randint(-9, 99)); return R.randbytes(k) if k < 0x2000 else (R.randbytes(997) * (k // 997 + 1))[:k]          # those can be packed
    if flags >> 13 & 3 == 0: f = data()
    else:
        F = {}
        for x in near:
            if R.random() < .9: F[T.cstr(x + 0x40).encode() + b'.' + ext] = data()
            r = R.random(); m = T.cstr(x + 0x40).encode()
            if r < .1: F[R.choice([m, m + b'.other', m + b'A.' + ext, m[:-1] + b'.' + ext, b'x/' + m, m.lower() + b'.hght', b'.' + ext])] = data()
        f = archive(list(F.items()), R)
        if R.random() < .06: at = R.randrange(min(len(f), 0x20 + 16 * len(F) + 12)); f = bytearray(f); f[at] ^= 1 << R.randrange(8) if at not in (14, 15) and (at < 0x20 or at & 15 not in (10, 11)) else 0; f = bytes(f)     # not where the data are, by much: twice does not fill that far
    if flags >> 16 & 1: f = zstandard.ZstdCompressor(level=1).compress(f)
    elif R.random() < .02: f = f[:R.randrange(len(f) + 1)]
    if R.random() < .02: f = b'nothing useful' + f[14:]
    def run(): T.load_scene('TerrainArc/Case', d); Q = list(requests(T)); L = image_text(T, *Q[k]); return 'refused' if L[0].split()[3] != '1' or T.lost and flags >> 16 & 1 else '\n'.join(L)
    class All(dict):
        def get(s, k): return f
    T.files = All(); T.used = n; x = twice(run); T.used = 0; return name, d, k, f, x

if __name__ == '__main__':
    from terexe import requests, image_text
    main, library, out = sys.argv[1:4]; t = time.time(); seed = int(sys.argv[6]) if len(sys.argv) > 6 else 1; jobs = [('scene', seed * 1000000 + i) for i in range(int(sys.argv[4]))] + [('images', seed * 1000000 + i) for i in range(int(sys.argv[5]))]
    with ProcessPoolExecutor(6, initializer=start, initargs=(main, library)) as e: L = list(e.map(work, jobs, chunksize=8))
    part = lambda b: struct.pack('<I', len(b)) + b
    with gzip.open(out, 'wb', 9) as z:
        z.write(struct.pack('<I', len(L)))
        for n, d, k, f, x in L: z.write(part(n.encode()) + part(d) + struct.pack('<i', k) + part(f) + part(x.encode()))
    print('%d cases, %d refused, %d s' % (len(L), sum(x == 'refused' for *_, x in L), time.time() - t))
else: from terexe import requests, image_text
