# Model files made up by chance, for what the game's own files do not have: every kind of animation curve with every way to go on before its start and
# after its end, the second kind of camera track, buffers without the mesh codec, user data of all types,
# and numbers so small that the game takes them as 0. Part of modelexe.py, see there.
import struct, random, gzip, hashlib, multiprocessing, time, sys
PLAIN, COUNT = 360, 600
FORMATS = [s << 8 | k for s, kinds in ((2, '123489'), (9, '123489'), (10, '1234589'), (11, '123489'), (14, '1234'), (18, '1234589'), (20, '345'), (21, '1234589'), (23, '345'), (24, '345'), (25, '345')) for k in map(int, kinds)]

class Tiny(random.Random):
    """Numbers of all sizes, down to those that the game takes as 0."""
    def uniform(s, a, b): return super().uniform(a, b) * 10 ** s.choice([0, 0, -19, -22, -37, -38, -40, -43])

class File:
    """A .bfres with its relocation table."""
    def __init__(s): s.d = bytearray(0xf0); s.pointers = []; s.texts = {}
    def new(s, n, align=8):
        while len(s.d) % align: s.d.append(0)
        a = len(s.d); s.d.extend(bytes(n)); return a
    def put(s, fmt, a, *v): struct.pack_into('<' + fmt, s.d, a, *v)
    def data(s, b, align=8): a = s.new(len(b), align); s.d[a:a + len(b)] = b; return a
    def ptr(s, a, to): s.put('Q', a, to); s.pointers.append(a)
    def text(s, a, t):
        if t not in s.texts: b = t.encode(); s.texts[t] = s.data(struct.pack('<H', len(b)) + b + b'\0', 2)
        s.ptr(a, s.texts[t])
    def names(s, a, names):
        """A table to search names in, as nn::util::ResDic has it."""
        key = lambda n: int.from_bytes(n.encode(), 'big'); side = lambda k, b: k >> b & 1; V, bit, child = [0], [-1], [[0, 0]]
        for i, n in enumerate(names, 1):
            k = key(n)
            def walk(end):
                cur, way, node = 0, 0, child[0][0]
                while bit[cur] < bit[node] and bit[node] < end: cur, way = node, side(k, bit[node]); node = child[cur][way]
                return cur, way, node
            x = V[walk(1 << 30)[2]] ^ k; b = (x & -x).bit_length() - 1; cur, way, node = walk(b); V.append(k); bit.append(b); child.append([node, node]); child[i][side(k, b)] = i; child[cur][way] = i
        d = s.new(8 + 16 * len(bit)); s.put('Ii', d, 0, len(names)); s.ptr(a, d)
        for i, (b, c) in enumerate(zip(bit, child)): s.put('i2H', d + 8 + 16 * i, b, *c); s.text(d + 16 + 16 * i, ([''] + names)[i])
    def finish(s):
        table = s.new(0x28); s.d[table:table + 4] = b'_RLT'; s.put('4I', table + 4, table, 1, 0, 0); s.put('QIIII', table + 0x10, 0, 0, table, 0, len(s.pointers))
        for a in s.pointers: s.data(struct.pack('<IHBB', a, 1, 1, 0))
        s.put('II', 0x18, table, len(s.d)); s.d[:4] = b'FRES'; return bytes(s.d), table

def curve(f, r, a, target, whole):
    kind = r.choice([4, 5, 6, 7]) if whole else r.choice([0, 0, 1, 1, 2]); n = r.randint(1, 12); ft, kt = r.randrange(3), r.randrange(3) if kind < 6 else 0; first = r.choice([0, 0, 0, 3, 17])
    step = {0: .25, 1: 1 / 32, 2: 1}[ft]; T = [first]
    for _ in range(n - 1): T.append(T[-1] + step * r.randint(1, 40 if ft != 2 else 9))
    end = T[-1] + r.choice([0, 0, 1, 2.5]); end = max(end, first + 1)
    if kind in (2, 5, 7): n = int(end) - first + 2
    else: f.ptr(a, f.data(struct.pack('<%d%s' % (n, 'fhB'[ft]), *[t if ft == 0 else round(t / step) for t in T])))
    if kind > 5: b = struct.pack('<%dI' % (n // 32 + 1), *[r.getrandbits(32) for _ in range(n // 32 + 1)])
    else:
        k = n * {0: 4, 1: 2}.get(kind, 1); b = struct.pack('<%d%s' % (k, 'fhb'[kt] if kind < 4 or kt else 'i'), *[r.uniform(-9, 9) if kt == 0 and kind < 4 else r.randint(*[(-2 ** 31, 2 ** 31 - 1), (-32768, 32767), (-128, 127)][kt]) for _ in range(k)])
    f.ptr(a + 8, f.data(b)); f.put('HHI2f', a + 0x10, ft | kt << 2 | kind << 4 | r.randrange(4) << 8 | r.randrange(4) << 12, n, target, first, end); f.put('f', a + 0x20, r.uniform(-2, 2))
    if whole: x = r.random() < .3; f.put('2i', a + 0x24, *([0, 0] if x else [r.randint(-99, 99), r.randint(-9, 9)]))
    else: f.put('2f', a + 0x24, r.uniform(-9, 9), r.uniform(-9, 9))

def curves(f, r, at, targets, whole=None):
    if targets:
        a = f.new(0x30 * len(targets)); f.ptr(at, a)
        for i, t in enumerate(targets): curve(f, r, a + 0x30 * i, t, whole(i) if callable(whole) else whole)

def user(f, r, at, count_at):
    n = r.randrange(5); f.put('H', count_at, n)
    if not n: return
    a = f.new(0x40 * n); f.ptr(at, a); f.names(at + 8, ['User%d' % i for i in range(n)])
    for i in range(n):
        t, k, b = r.randrange(4), r.randint(1, 5), a + 0x40 * i; f.text(b, 'User%d' % i); f.put('iB', b + 0x10, k, t)
        if t == 2: p = f.new(8 * k); f.ptr(b + 8, p); [f.text(p + 8 * j, 'Text%d' % r.randrange(9)) for j in range(k)]
        else: f.ptr(b + 8, f.data([struct.pack('<%di' % k, *[r.randint(-999, 999) for _ in range(k)]), struct.pack('<%df' % k, *[r.uniform(-9, 9) for _ in range(k)]), 0, bytes(r.randrange(256) for _ in range(k))][t]))

def make(seed):
    r = (random.Random if seed < PLAIN else Tiny)(seed); f = File(); name = r.choice(['Made.Up.%d', 'MadeUp%d', 'Made.%d.x']) % seed; f.text(0x20, name); some = lambda w, n: [w + str(x) for x in r.sample(range(1000), n)]; F = lambda n, a=9: [r.uniform(-a, a) for _ in range(n)]
    # a model with a bone, or not
    if r.random() < .8:
        m = f.new(0x78); f.ptr(0x28, m); f.names(0x30, [name]); f.put('H', 0xdc, 1); f.text(m + 8, name); f.text(m + 0x10, ''); user(f, r, m + 0x50, m + 0x70)
        k = f.new(0x40); f.ptr(m + 0x18, k); f.put('I', k + 4, r.choice([0x100, 0x1100, 0x1200])); bones = some('Bone', r.randint(1, 9)); b = f.new(0x58 * len(bones)); f.ptr(k + 0x10, b); f.names(k + 8, bones)
        for i, n in enumerate(bones): f.text(b, n); f.put('H3hhH', b + 0x20, i, i - 1, r.randint(-1, 5), r.randint(-1, 5), -1, 0); f.put('I10f', b + 0x2c, r.getrandbits(32), *F(10)); b += 0x58
        smooth, rigid = r.randrange(5), r.randrange(5); f.put('3H', k + 0x38, len(bones), smooth, rigid); f.ptr(k + 0x18, f.data(struct.pack('<%dh' % (smooth + rigid + 1), *range(smooth + rigid + 1)))); f.ptr(k + 0x20, f.data(struct.pack('<%df' % (12 * smooth + 1), *F(12 * smooth + 1))))
        # buffers that count from the file's own memory pool, or have none
        f.ptr(0xa8, f.new(0x100)); info = f.new(0x20); f.ptr(0xb0, info); f.ptr(info + 8, f.new(0x400, 0x100)); nv = r.randint(1, 4); v = f.new(0x58 * nv); f.ptr(m + 0x20, v); f.put('H', m + 0x68, nv); at = 0
        for i in range(nv):
            a = v + 0x58 * i; names = r.sample(['_p0', '_n0', '_u0', '_t0', '_c0', '_i0', '_w0'], 3); x = f.new(0x30); f.ptr(a + 8, x); f.names(a + 0x10, names); n = r.randint(1, 3); align = r.choice([0, 8, 16, 64])
            for j, w in enumerate(names): f.text(x + 16 * j, w); f.put('IHB', x + 16 * j + 8, r.choice(FORMATS), 4 * j, j % n)
            if r.random() < .8: f.ptr(a + 0x18, 0xa8 and struct.unpack_from('<Q', f.d, 0xa8)[0])
            f.ptr(a + 0x20, f.new(0x48 * n)); f.ptr(a + 0x28, f.new(8 * n)); z = f.new(16 * n); s = f.new(16 * n); f.ptr(a + 0x30, z); f.ptr(a + 0x38, s); f.put('I2BHI2H', a + 0x48, at, 3, n, i, r.randrange(9), r.randrange(5), align)
            for j in range(n): q = r.randint(1, 40); f.put('I', z + 16 * j, q); f.put('I', s + 16 * j, r.randint(1, 40)); at += (q + (align or 8) - 1) & -(align or 8)
        ns = r.randint(1, 4); s = f.new(0x60 * ns); f.ptr(m + 0x28, s); names = some('Shape', ns); f.names(m + 0x30, names); f.put('H', m + 0x6a, ns)
        for i in range(ns):
            a = s + 0x60 * i; f.put('I', a + 4, r.choice([2, 6, 10])); f.text(a + 8, names[i]); w = r.randrange(nv); f.ptr(a + 0x10, v + 0x58 * w); nm, skin = r.randint(1, 3), r.randrange(4); f.put('5H4B', a + 0x50, i, 0, 0, w, skin, r.randrange(5), nm, 0, 0)
            f.ptr(a + 0x20, f.data(struct.pack('<%dH' % (skin + 1), *range(skin + 1)))); f.ptr(a + 0x40, f.data(struct.pack('<16f', *F(16)))); share = i and r.random() < .4; x, nm, boxes = (x, last, boxes) if share else (f.new(0x38 * nm), nm, 0); last = nm; f.put('B', a + 0x5b, nm); f.ptr(a + 0x18, x)       # the meshes of the shape before
            for j in range(0 if share else nm):
                e = x + 0x38 * j; c = r.randrange(4); boxes += c + 1; f.ptr(e, f.data(struct.pack('<%dI' % (2 * c + 1), *[r.randrange(99) for _ in range(2 * c + 1)])))
                if r.random() < .8: f.ptr(e + 8, struct.unpack_from('<Q', f.d, 0xa8)[0])
                f.ptr(e + 0x10, f.new(0x48)); z = f.new(16); f.ptr(e + 0x18, z); f.put('I', z, r.randint(1, 60)); f.put('5IH', e + 0x20, r.randrange(300), 3, r.randrange(3), 3 * r.randrange(9), r.randrange(9), c)
            f.ptr(a + 0x38, f.data(struct.pack('<%df' % (6 * boxes), *F(6 * boxes))))
        # materials without a shader
        nm = r.randrange(4); names = some('Mat', nm); f.put('H', m + 0x6c, nm); f.names(m + 0x40, names); x = f.new(0xb0 * nm + 8); f.ptr(m + 0x38, x)
        for i in range(nm):
            a = x + 0xb0 * i; f.put('I', a + 4, r.randrange(4)); f.text(a + 8, names[i]); f.put('H', a + 0xa0, i); user(f, r, a + 0x70, a + 0xa6); n = r.randrange(4); f.put('2B', a + 0xa2, n, n); keys = some('_a', n); f.names(a + 0x38, keys); t = f.new(8 * n + 8); f.ptr(a + 0x20, t); q = f.new(0x20 * n + 8); f.ptr(a + 0x30, q)
            f.ptr(a + 0x28, f.new(0x78 * n + 8)); f.ptr(a + 0x90, f.new(8 * n + 8))
            for j in range(n): f.text(t + 8 * j, 'Tex%d' % r.randrange(9)); f.put('6BH3f', q + 0x20 * j, r.randrange(5), r.randrange(5), r.randrange(5), r.randrange(8), r.randrange(3), r.choice([1, 2, 4, 8, 16]), r.randrange(3) | r.randint(1, 2) << 2 | r.randint(1, 2) << 4 | r.randrange(4) << 6 | r.randrange(3) << 8, *F(3))
    # animations of bones
    n = r.randint(0, 2); a = f.new(0x50 * n + 8); f.put('H', 0xe2, n); f.ptr(0x58, a); f.names(0x60, some('Skel', n))
    for i in range(n):
        s = a + 0x50 * i; f.put('I', s + 4, r.randrange(8)); f.text(s + 8, 'Skel%d' % i); user(f, r, s + 0x30, s + 0x4e); k = r.randint(1, 6); f.put('I', s + 0x40, r.randint(0, 60)); f.put('H', s + 0x4c, k); b = f.new(0x38 * k); f.ptr(s + 0x28, b)
        for j in range(k):
            c = r.sample([4, 8, 12, 16, 20, 24, 32, 36, 40, 44], r.randrange(5)); fl = r.getrandbits(32); f.text(b, 'Bone%d' % j); curves(f, r, b + 8, c, False); f.ptr(b + 0x10, f.data(struct.pack('<10f', *F(10)))); f.put('I2B', b + 0x28, fl, 0, 0); f.put('B', b + 0x2e, len(c)); b += 0x38
    # animations of materials
    n = r.randint(0, 2); a = f.new(0x70 * n + 8); f.put('H', 0xe4, n); f.ptr(0x68, a); f.names(0x70, some('Mats', n))
    for i in range(n):
        s = a + 0x70 * i; f.put('I', s + 4, r.randrange(8)); f.text(s + 8, r.choice(['Anim%d' % i, 'x', 'fts']) + r.choice(['', '_', '.', 'q']) + r.choice(['fsp', 'fcl', 'fts', 'ftp', 'fvb', 'fvm', 'fxx', 'fst'])); nt = r.randrange(4); t = f.new(8 * nt + 8); f.ptr(s + 0x38, t); [f.text(t + 8 * j, 'Tex%d' % j) for j in range(nt)]
        k = r.randint(1, 3); f.put('I', s + 0x58, r.randint(0, 60)); f.put('H', s + 0x62, k); f.put('H', s + 0x6c, nt); b = f.new(0x40 * k); f.ptr(s + 0x28, b)
        for j in range(k):
            f.text(b, 'Mat%d' % j); whole, targets, infos, np, consts = [], [], [], r.randrange(4), []
            for p in range(np): it, fl, z = r.randrange(3), r.randrange(4), r.randrange(3); infos.append((len(whole), fl, it, len(consts), z)); whole += [True] * it + [False] * fl; targets += [4 * r.randrange(16) for _ in range(it + fl)]; consts += [(4 * r.randrange(16), r.getrandbits(32)) for _ in range(z)]
            tp = []
            for p in range(r.randrange(4) if nt else 0):
                if r.random() < .6: tp.append((len(whole), 0xffff)); whole.append(True); targets.append(0)
                else: tp.append((0xffff, len(consts))); consts.append((0, r.randrange(nt)))
            see = r.randrange(3); vc, vk = 0xffff, 0xffff
            if see == 1: vc = len(whole); whole.append(True); targets.append(0)
            if see == 2: vk = len(consts); consts.append((0, r.randrange(2)))
            curves(f, r, b + 0x18, targets, lambda i: whole[i]); f.put('6H', b + 0x2e, vc, vk, np, len(tp), len(consts), len(whole)); c = f.new(8 * len(consts) + 8); f.ptr(b + 0x20, c); [f.put('2I', c + 8 * x, *y) for x, y in enumerate(consts)]
            q = f.new(0x18 * np + 8); f.ptr(b + 8, q); [(f.text(q + 0x18 * x, 'param%d' % x), f.put('5H', q + 0x18 * x + 8, *y)) for x, y in enumerate(infos)]; q = f.new(0x10 * len(tp) + 8); f.ptr(b + 0x10, q); [(f.text(q + 16 * x, '_a%d' % x), f.put('2H', q + 16 * x + 8, *y)) for x, y in enumerate(tp)]; b += 0x40
    # bones that are seen or not
    n = r.randint(0, 2); a = f.new(0x60 * n + 8); f.put('H', 0xe6, n); f.ptr(0x78, a); f.names(0x80, some('Vis', n))
    for i in range(n):
        s = a + 0x60 * i; k = r.randint(1, 70); f.put('I', s + 4, r.randrange(8)); f.text(s + 8, 'Vis%d' % i); c = r.sample(range(k), min(k, r.randrange(6))); curves(f, r, s + 0x28, c, True); f.ptr(s + 0x30, f.data(struct.pack('<3I', *[r.getrandbits(32) for _ in range(3)]))); t = f.new(8 * k); f.ptr(s + 0x38, t); [f.text(t + 8 * j, 'B%d' % j) for j in range(k)]; f.put('I', s + 0x50, r.randint(0, 60)); f.put('2H', s + 0x58, k, len(c))
    # cameras
    n = r.randint(0, 2); a = f.new(0x60 * n + 8); f.put('H', 0xea, n); f.ptr(0x98, a); f.names(0xa0, some('Scene', n))
    for i in range(n):
        s = a + 0x60 * i; f.text(s + 8, 'Scene%d' % i); k = r.randrange(3); f.put('H', s + 0x5a, k); b = f.new(0x40 * k + 8); f.ptr(s + 0x18, b)
        for j in range(k): c = r.sample(range(0, 44, 4), r.randrange(6)); f.put('I', b + 4, r.choice([0x400, 0x500, 0x404, 0x504])); f.text(b + 8, 'Cam%d' % j); curves(f, r, b + 0x10, c, False); f.ptr(b + 0x18, f.data(struct.pack('<11f', *F(11)))); f.put('I', b + 0x30, r.randint(0, 60)); f.put('B', b + 0x3a, len(c)); b += 0x40
    # files in it
    files = [(x, bytes(r.randrange(9))) for x in ('LoadAnimEventSet.flag', 'LoadAttachAnim.flag') if r.random() < .5]
    for i in range(r.randrange(4)):
        way = r.randrange(2); k = r.randrange(9) if way == 0 else r.choice([0, 1, 3, 4, 5, 8]); t = -r.choice([0, 0, 3]) if k > 4 else 0; b = bytearray(0x4c); struct.pack_into('<i', b, 0x40, k); struct.pack_into('<H', b, 0x4a, way)
        for _ in range(k): b += struct.pack('<10f', 0, t, *F(8)); t += r.choice([1, 2.5, 10, 30])
        files.append(('Track%d.recb' % i, bytes(b)))
    r.shuffle(files); a = f.new(16 * len(files) + 8); f.ptr(0xb8, a); f.names(0xc0, [x for x, _ in files]); f.put('H', 0xec, len(files)); [(f.ptr(a + 16 * i, f.data(b or b'\0')), f.put('I', a + 16 * i + 8, len(b))) for i, (_, b) in enumerate(files)]
    return f.finish()

def start(prefix): global E; import modelexe as X; X.load_image(prefix); E = X.Models(None); E.strings = 1
def text(seed): d, table = make(seed); return d, E.read(len(d), [(0, d[:table]), (table, d[table:])], True)
def work(seed): d, t = text(seed); return struct.pack('<I', len(d)) + d + hashlib.sha256(t.encode()).digest()[:8]
def main(a):
    if a[3] == '--text': start(a[1]); print(text(int(a[4]))[1], end=''); return
    t = time.time()
    with multiprocessing.Pool(12, start, (a[1],)) as p: L = p.map(work, range(COUNT), 4)
    gzip.GzipFile(a[3], 'wb', mtime=0).write(struct.pack('<I', len(L)) + b''.join(L)); print(len(L), 'files', round(time.time() - t), 's')
