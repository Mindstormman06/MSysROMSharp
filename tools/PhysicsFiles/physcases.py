# Physics files made up by chance, for what the game's own files do not have: parameters that are missing, twice there or of other types, meshes with
# points that are not packed, static compounds of the older version, with sensors, or with several external meshes, and files that are damaged.
# Usage: python physcases.py <main121> <sdk121.bin> <dump> <PhysicsCases-1.2.1.bin.gz> [first number] [count]       (the dump is that of physexe.py)
# A case is left out if the exe crashes on it, or if what comes out depends on what else is in memory: where it reads or writes past the end of the file, or
# of the Havok data in it, and see nonsense() below.
import sys, os, struct, random, gzip, zlib, time, collections
sys.dont_write_bytecode = True
from concurrent.futures import ProcessPoolExecutor
import physexe
from havok import section
COUNT = 2400
crc = lambda s: s if isinstance(s, int) else zlib.crc32(s.encode())

def aamp(root, name=b'phhb', r=None):
    "root = (name, [(object, [(parameter, type, bytes)])], [lists like root])"
    lists = [root]; i = 0
    while i < len(lists): lists += lists[i][2]; i += 1
    objs = [o for l in lists for o in l[1]]; pars = [p for o in objs for p in o[1]]; nm = name + bytes(4 - len(name) % 4)
    oo = 12 * len(lists); po = oo + 8 * len(objs); do = po + 8 * len(pars); data = strs = b''; where = []
    for _, t, v in pars:
        if t in (7, 8, 15, 20): where.append((1, len(strs))); strs += v + bytes(4 - len(v) % 4)
        else:
            if t in (13, 14, 18, 19): data += struct.pack('<I', len(v) // (1 if t == 19 else 4))
            where.append((0, len(data))); data += v + bytes(-len(v) % 4)
    L = O = Q = b''; ci = 1; oi = pi = 0
    for k, l in enumerate(lists): L += struct.pack('<I4H', crc(l[0]), 3 * (ci - k) if l[2] else 0, len(l[2]), (oo + 8 * oi - 12 * k) // 4 if l[1] else 0, len(l[1])); ci += len(l[2]); oi += len(l[1])
    for k, o in enumerate(objs): O += struct.pack('<IHH', crc(o[0]), (po + 8 * pi - oo - 8 * k) // 4, len(o[1])); pi += len(o[1])
    for k, p in enumerate(pars): Q += struct.pack('<II', crc(p[0]), (do + where[k][0] * len(data) + where[k][1] - po - 8 * k) // 4 | p[1] << 24)
    b = nm + L + O + Q + data + strs; return b'AAMP' + struct.pack('<11I', 2, 3, 0x30 + len(b), 0, len(nm), len(lists), len(objs), len(pars), len(data), len(strs), 0) + b

SIZES = {0: 4, 1: 4, 2: 4, 17: 4, 3: 8, 4: 12, 5: 16, 6: 16, 16: 16, 9: 0x80, 10: 0x100, 11: 0x180, 12: 0x200}
def number(r):
    return r.choice([lambda: struct.pack('<f', r.uniform(-4, 4)), lambda: struct.pack('<f', r.choice([0, -0., 1, -1, 1e-15, 1e-20, 1e20, 3e38, -3e38, float('inf'), float('nan'), 1e-40])), lambda: struct.pack('<i', r.randint(-3, 9)), lambda: r.randbytes(4)])()
def value(r, t):
    "a parameter for a field of a type: mostly of that type"
    text = lambda: r.choice([b'', b'Root', b'Skl_Root', 'リンク'.encode(), r.randbytes(r.randrange(20)).replace(b'\0', b'x')])
    if r.random() < .12: t = r.randrange(21)
    if t in (7, 8, 15, 20): return t, text()
    if t in (13, 14, 18, 19): return t, b''.join(number(r) for _ in range(r.randrange(6)))
    f = r.random() < .7 and t in (4, 5, 16); return t, b''.join(struct.pack('<f', r.uniform(-1, 1)) if f else number(r) for _ in range(SIZES[t] // 4))
def fields(r, l):
    "parameters for the fields of an object: some are missing, some there twice, some have names that nobody asks for"
    o = [(n, *value(r, t)) for n, t in l if r.random() < .85]
    if r.random() < .15 and o: o.append((r.choice(o)[0], *value(r, r.randrange(21))))
    if r.random() < .1: o.append(('nothing', *value(r, r.randrange(21))))
    if r.random() < .3: r.shuffle(o)
    return o
def objects(r, kind, n, l):
    o = [('%s_%d' % (kind, i), fields(r, l(i) if callable(l) else l)) for i in range(n) if r.random() < .9]
    if r.random() < .15: o.append(('%s_%d' % (kind, r.randrange(n + 2)), fields(r, l(0) if callable(l) else l)))
    if r.random() < .3: r.shuffle(o)
    return o

FRAME = [('base_translate', 4), ('base_rotate', 16), ('aim_axis', 4), ('up_axis', 4), ('base_bone_id', 2)]
def helper(r, S):
    kinds = {'connection_curve': lambda i: [('driver_bone_id', 2), ('attr', 2)] + [('key_%d' % k, 5) for k in range(4)], 'bone': [('name', 20)], 'output': [('connection_0_id', 2), ('connection_1_id', 2), ('clamp_min', 1), ('clamp_max', 1)],
             'driver_bone': [('bone_id', 2)] + FRAME, 'driven_bone': [('bone_id', 2), ('translate_driven_type', 2), ('translate_driven_id', 2), ('rotate_driven_type', 2), ('rotate_driven_id', 2)],
             'pose_driven': FRAME + [(n, 1) for n in ('roll', 'bendH', 'bendV', 'translateX', 'translateY', 'translateZ')] + [(n + '_id', 2) for n in ('roll', 'bendH', 'bendV', 'translateX', 'translateY', 'translateZ')], 'position_driven': [], 'rotate_driven': [], 'aim_driven': []}
    n = {k: r.choice([0, 1, 1, 2, 3, 5]) if r.random() < .5 else r.randint(1, 5) for k in kinds}; lists = []
    for k, l in kinds.items():
        o = objects(r, k, n[k], l)
        if k == 'connection_curve': o = [(a, [('key_num', 2, struct.pack('<i', r.choice([0, 1, 2, 3, 4]) if r.random() < .3 else r.randint(1, 4)))] * (r.random() < .97) + b) for a, b in o]
        if r.random() < .95: lists.append((k + '_list', o, []))
        if r.random() < .05: lists.append((k + '_list', objects(r, k, n[k], l), []))
    if r.random() < .2: r.shuffle(lists)
    head = [(k + '_num', 2 if r.random() < .9 else 17, struct.pack('<i', v if r.random() < .95 else r.choice([0, -1, v + 1]))) for k, v in n.items() if r.random() < .98]
    return '.bphhb', aamp(('param_root', [('header' if r.random() < .97 else 'other', head)], [(0x5b362b9b if r.random() < .9 else 'other', [], lists)] if r.random() < .98 else []))

MESH = [('Name', 20), ('Preset', 20), ('BaseBone', 20), ('WindPreset', 20), ('BoneCorrection', 0), ('BoneCorrectionAxisOrder', 20), ('Twist', 0), ('TwistSwingAxis', 20), ('TwistAngleCoef', 1), ('TwistMaxAngle', 1)]
def cloth(r, S):
    d = r.choice(S['.bphcl']); at, par, size = struct.unpack_from('<3I', d, 0xc); t = d[at:at + size]
    if r.random() < .35: t = damage(r, t)
    if r.random() < .15: return '.bphcl', t      # without a header
    lists = [(k + '_list', objects(r, k, r.randrange(5), l), []) for k, l in (('cloth_mesh', MESH), ('collidable', [('Name', 20), ('ForReplace', 0)])) if r.random() < .9]
    if r.random() < .3: r.shuffle(lists)
    if r.random() < .1 and lists: lists.append((lists[0][0], objects(r, 'cloth_mesh', 2, MESH), []))
    a = aamp(('param_root', [], lists)); t += bytes(-len(t) % 16); h = bytearray(d[:at]); struct.pack_into('<4I', h, 0xc, at, at + len(t), len(t), len(a)); return '.bphcl', bytes(h) + t + a

def sections(t):
    "[(name, where its contents are, their size)], those inside others too"
    L = []; todo = [(0, len(t))]
    while todo:
        a, e = todo.pop(0)
        while a + 8 <= e:
            z = struct.unpack_from('>I', t, a)[0]; n = z & 0x3fffffff
            if n < 8 or a + n > e: break
            L.append((t[a + 4:a + 8].decode('latin'), a + 8, n - 8)); todo += [] if z >> 30 else [(a + 8, a + n)]; a += n
    return L
def damage(r, t):
    t = bytearray(t); L = sections(t)
    for _ in range(r.choice([1, 1, 1, 2, 4])):
        n, a, z = r.choice(L); k = r.random()
        if n == 'DATA' or not z: k = 0 if k < .3 else 1
        if k < .15: struct.pack_into('>I', t, a - 8, struct.unpack_from('>I', t, a - 8)[0] + r.choice([-8, -4, -1, 1, 4, 8, 1 << 30, -1 << 30]) & 0xffffffff)
        elif k < .25: t[a - 4:a] = r.choice([b'TSHA', b'TNA1', b'TBDY', b'FST1', b'XXXX', b'ITEM', b'PTCH', b'TYPE', b'TPAD', b'TPTR', b'THSH'])
        elif n == 'DATA': continue
        elif n in ('ITEM', 'PTCH') and k < .9 and z >= 4: struct.pack_into('<I', t, a + 4 * r.randrange(z // 4), r.choice([0, 1, r.randrange(64), r.randrange(1 << 16), 0x10000001, 0x20000001, r.getrandbits(32)]))
        elif z: t[a + r.randrange(z)] = r.choice([0, 1, 0xff, r.randrange(256)])
    return bytes(t)

def mesh(r, S):
    "a .bphsh with a mesh that is put together anew"
    d = r.choice(S['.bphsh']); at, mat, hit, size = struct.unpack_from('<4I', d, 0xc); t = d[at:at + size]
    if r.random() < .25: t = damage(r, t)
    else:
        L = {n: (a, z) for n, a, z in sections(t)}; a, z = L['DATA']; o = bytearray(t[a:a + 0xa0]); first = struct.unpack_from('<i', o, 0x90)[0] + 0x90; bvh = t[a + first:a + first + 8]; bo, bn = struct.unpack('<2i', bvh); bvh = t[a + first + bo:][:64]
        def new(b, align=16):
            while len(o) % align: o.append(0)
            x = len(o); o.extend(b); return x
        def view(at, x, n): struct.pack_into('<2i', o, at, x - at, n)
        n = r.choice([1, 1, 2, 3, 5]); P = [r.randint(1, 30) for _ in range(n)]; keys = sorted({0} | {i << 9 | r.randrange(P[i]) << 1 | r.randrange(2) for i in (r.randrange(n) for _ in range(r.choice([0, 1, 2, 5, 9])))}); end = n << 9
        table = b''.join(struct.pack('<IHH', k, r.randrange(6), 0) for k in keys + [r.choice([end, 0xffffffff])]); struct.pack_into('<4f', o, 0x60, *[r.choice([1 / 64, .001, r.uniform(0, 2)]) for _ in range(3)], 0)
        view(0x70, new(table), len(keys) + 1); S0 = new(bytes(0x40 * n)); view(0x90, S0, n)
        for i in range(n):
            s = S0 + 0x40 * i; raw = r.random() < .5; v = r.randint(3, 40); q = b''
            for _ in range(P[i]): c = [r.randrange(v) for _ in range(4)]; q += bytes(c[:3] + [c[2] if r.random() < .3 else c[3]])
            view(s, new(bvh), len(bvh) // 64); view(s + 8, new(q), P[i])
            b = b''.join(struct.pack('<3f', *[r.choice([0, -0., r.uniform(-9, 9), r.uniform(-1e5, 1e5)]) for _ in range(3)]) for _ in range(v)) if raw else r.randbytes(6 * v)
            view(s + 0x10, new(b), len(b)); view(s + 0x18, new(bytes(P[i] // 8 + 9)), P[i] // 8 + 1)
            struct.pack_into('<3i', o, s + 0x20, *([0x7fffffff] * 3 if raw else [r.choice([0, r.randint(-1000, 1000), r.randint(-1 << 24, 1 << 24)]) for _ in range(3)]))
        t = section('TAG0', t[8:a - 8] + section('DATA', bytes(o) + bytes(-len(o) % 16)) + t[a + z:(struct.unpack_from('>I', t)[0] & 0x3fffffff)], 0)
    k = r.randint(1, 6); t += bytes(-len(t) % 16); h = bytearray(d[:at]); m, l = k * 16 + r.choice([0, 0, 0, 16, 8]), k * 8 + r.choice([0, 0, 0, 8, 4])
    struct.pack_into('<7I', h, 0xc, at, at + len(t), at + len(t) + m, len(t), 0, m, l) if len(h) >= 0x28 else None; return '.bphsh', bytes(h) + t + r.randbytes(m) + r.randbytes(l)

def nav(r, S):
    d = bytearray(r.choice(S['.bphnm'])); at, two, three, size, a, b = struct.unpack_from('<6I', d, 0xc); k = r.random()
    if k < .1: d[r.randrange(10)] ^= r.choice([1, 2, 255])
    elif k < .6: t = damage(r, d[at:at + size]); d[at:at + size] = t
    if r.random() < .4: n = r.randrange(6); three = len(d) + -len(d) % 8; d += bytes(-len(d) % 8) + r.randbytes(8 * n + 8); struct.pack_into('<I', d, 0x14, three); struct.pack_into('<I', d, 0x20, 8 * n + r.randrange(8))
    if r.random() < .3: struct.pack_into('<I', d, 0x1c, r.choice([0, 8, 0x33, 0x34, len(d) - two, len(d) - two + 1, 0xffffffff, -two & 0xffffffff]))
    if r.random() < .3: d[two:two + 0x34] = r.randbytes(0x34)
    return '.bphnm', bytes(d)

def odd(r): return r.choice([0., -0., 1e-40, 0.0005, 0.001, 0.1, -1., 1e9, float('inf'), float('nan'), struct.unpack('<f', r.randbytes(4))[0]])
def place(r): return r.uniform(-5000, 5000) if r.random() < .97 else odd(r)
def angle(r): return r.choice([0, 0, r.uniform(-3.2, 3.2), r.uniform(-3.2, 3.2), r.uniform(-20, 20), 1.5707963705062866]) if r.random() < .97 else odd(r)
def size(r, most=60): return r.choice([r.uniform(0, 1), r.uniform(0, most), r.uniform(0, most), r.randrange(int(most))]) if r.random() < .94 else odd(r)
def body(r): return r.randbytes(2) + bytes([r.choice([0, 0, 0, 1, 2, 63, 64, 200]), r.choice([r.randrange(33), r.randrange(256)])])
def water_entry(r, kind, group):
    "a box, a cylinder or a fall of water"
    speed = lambda: r.choice([0, 0, r.uniform(-12, 12), r.uniform(-1, 1)]) if r.random() < .95 else odd(r); material = r.choice([r.randrange(0x3a), r.choice([3, 4, 5, 0x26, 0x27, 0x29, 0x29, 0x2b, 0x34]), 0x26]) if r.random() < .97 else r.getrandbits(32)
    b = struct.pack('<2H11f2I2Q', group, r.choice([0, 0, 1, 2, 3, 0xffff]), speed(), speed(), size(r), size(r), size(r), *(angle(r) for _ in range(3)), *(place(r) for _ in range(3)), material, r.choice([0, r.getrandbits(32)]),
        r.choice([0, r.getrandbits(64)]), r.choice([0, 0, r.getrandbits(64)]))
    if kind == 'C': b += struct.pack('<3fI', r.choice([0, -size(r, 20), -size(r, 20), size(r, 20)]), speed(), speed(), 0)
    if kind == 'F': b += struct.pack('<4f', size(r, 200), size(r, 30), size(r, 15), angle(r))
    return b
def compound(r, S):
    d = r.choice(S['.bphsc']); u = lambda i: struct.unpack_from('<I', d, 0xc + 4 * i)[0]; z = lambda i: struct.unpack_from('<I', d, 0x18c + 4 * i)[0]; H = bytearray(d[u(0):u(0) + 0x4ab0]); new = r.random() < .75
    n = r.choice([0, 1, 1, 3, 8, 30]); hashes = [r.getrandbits(64) | 1 for _ in range(n)]; actors = b''.join(struct.pack('<iiQIiHBBI', r.randrange(-1, 5), r.randrange(-1, 6), h, r.getrandbits(32), r.getrandbits(31), r.choice([0, 0, 0, 1, 2, 63, 64]), 0, r.choice([0, 1, 1]), 0) for h in hashes)
    keys = [0] * (2 * n); vals = [0xffff] * (2 * n)
    for i, h in enumerate(hashes):
        j = h % (2 * n)
        while keys[j]: j = (j + 1) % (2 * n)
        keys[j] = h; vals[j] = i if r.random() < .95 else r.choice([0xffff, n, n + 5])
    if r.random() < .1 and n: keys = [k or 7 for k in keys]      # no free place
    groups = [r.choice([0, 1, 2, 5, 0xffff, 0x1234]) for _ in range(64)]; count = lambda: r.choice([0, 0, 1, 2, 6]); B, C, F = count(), count(), count(); M = r.choice([0, 0, 1, 2, 4]) if new or r.random() < .3 else 0
    # how much water a group says it has: what there is, or, as the exe takes the first place for the rest, any number but 0
    rows = [(k, r.choice([g for g in groups if r.random() < .3] + [9])) for k in 'B' * B + 'C' * C + 'F' * F]; there = collections.Counter(rows)
    for i in range(64):
        n3 = [there[k, groups[i]] if r.random() < .8 else r.randrange(1, 4) for k in 'BFC'] if groups.index(groups[i]) == i or r.random() < .5 else [r.randrange(3) for _ in range(3)]
        H[0x4020 + 0x28 * i:0x4048 + 0x28 * i] = struct.pack('<6f4HQ', *(place(r) for _ in range(3)), *(angle(r) for _ in range(3)), groups[i], *n3, r.choice([0, r.getrandbits(64)]))
    E, N = r.randrange(4), r.randrange(3)
    for i in range(6): H[4 * i:4 * i + 4] = body(r); H[0x2000 + 4 * i:0x2004 + 4 * i] = body(r)
    I, T = r.randrange(5), r.randrange(5); struct.pack_into('<6i', H, 0x4008, E, N, n, I, T, T); struct.pack_into('<4i', H, 0x4aa0, B, C, F, M); H[0x4a20:0x4aa0] = r.choice([b'Test', b'', 'マップ'.encode(), b'MainField_A-1_X0_Z1']).ljust(0x80, b'\0')
    w, l = r.choice([(0, 0), (2, 3), (4, 4), (1, 0)]); f = [w * l * r.choice([0, 1, 2]) + r.choice([0, 0, 0, 1]), r.choice([0, 12]), r.choice([0, 7])]
    water = struct.pack('<6f2i3Q', *[r.choice([0, 250, -4875.5, 800]) for _ in range(6)], w, l, *f) + bytes(0x18)
    def instance(): return struct.pack('<iBbBBHHii', r.randrange(99), *(lambda s: (s, min(max(struct.unpack_from('b', H, 0x2000 * s + 4 * r.randrange(max(N if s else E, 1)) + 3)[0], 0), 0x1f if s else 0x19)))(r.randrange(2)), r.randrange(9), r.randrange(6), r.randrange(9), r.randrange(300), r.randrange(9), r.randrange(9))
    def table(kind): return b''.join(water_entry(r, kind, g) for k, g in rows if k == kind)
    shapes = []
    for _ in range(E + N):
        x = r.choice(S['.bphsc']); m = struct.unpack_from('<2i', x, struct.unpack_from('<I', x, 0xc)[0] + 0x4008)
        if sum(m) < 1: x = next(y for y in S['.bphsc'] if struct.unpack_from('<i', y, struct.unpack_from('<I', y, 0xc)[0] + 0x4008)[0] > 0)
        o, k = struct.unpack_from('<I', x, 0xc + 44)[0], struct.unpack_from('<I', x, 0x18c + 44)[0]; t = x[o:o + k]; shapes.append(damage(r, t) if r.random() < .07 else t)
    parts = [bytes(H), actors] + ([struct.pack('<%dQ' % len(keys), *keys), struct.pack('<%dH' % len(vals), *vals)] if new else []) + [b''.join(instance() for _ in range(I)), r.randbytes(16 * T), r.randbytes(8 * T), water] + [r.randbytes(x) for x in f] + shapes
    parts += [table(k) for k, n in (('B', B), ('C', C), ('F', F)) if n]
    if M: parts += [b''.join(struct.pack('<9fiI', *(size(r) for _ in range(3)), *(angle(r) for _ in range(3)), *(place(r) for _ in range(3)), r.randrange(26), r.choice([0, 1, r.getrandbits(32)])) for _ in range(M))] + [mesh(r, S)[1] if r.random() < .8 else b'' for _ in range(M)]
    if r.random() < .02: parts += [b''] * 60; 
    where = 0x18c if new else 0x13c; h = bytearray(0x310); h[:12] = d[:12]; h[6] = r.choice([2, 2, 2, 3]) if new else r.choice([0, 1]); b = b''
    for i, p in enumerate(parts[:0x60 if new else 0x4c]): b += bytes(-len(b) % 16); struct.pack_into('<I', h, 0xc + 4 * i, len(h) + len(b)); struct.pack_into('<I', h, where + 4 * i, len(p)); b += p
    return '.bphsc', bytes(h) + b

KINDS = [helper, cloth, mesh, nav, compound]
def start(image, library, dump):
    global S
    physexe.start(image, library, dump); L = physexe.files(dump); S = {}
    for k, n in (('.bphsh', 60), ('.bphnm', 40), ('.bphsc', 40), ('.bphcl', 25)):
        S[k] = []
        for p, _, o, z in sorted((x for x in L if x[0].endswith(k)), key=lambda x: (x[3], x[1])):
            physexe.F.seek(o); d = physexe.F.read(z)
            # compounds with a shape of their own, and not a big one, as the cases are kept with the library
            if k == '.bphsc' and (struct.unpack_from('<i', d, struct.unpack_from('<I', d, 0xc)[0] + 0x4008)[0] < 1 or struct.unpack_from('<I', d, 0x18c + 44)[0] > 12000): continue
            S[k].append(d)
            if len(S[k]) == n: break
def make(i): r = random.Random('physics %d' % i); return KINDS[i % len(KINDS)](r, S)
def tagfiles(d):
    "where the Havok files are"
    L = []; i = d.find(b'TAG0')
    while i >= 0: L.append((i - 4, i - 4 + (struct.unpack_from('>I', d, i - 4)[0] & 0x3fffffff))); i = d.find(b'TAG0', i + 4)
    return L
def arrays(names, ids):
    "the numbers of the types that are a hkArray"
    names = names.split(b'\0'); at = 0; R = set()
    def number():
        nonlocal at
        b = ids[at]; n = 1 if b < 0x80 else 2 if b < 0xc0 else 3 if b < 0xe0 else 4; at += n; return int.from_bytes(bytes([b & [0, 0x7f, 0x3f, 0x1f, 7][n]]) + ids[at - n + 1:at], 'big')
    try:
        for i in range(1, number()):
            if names[number()] == b'hkArray': R.add(i)
            for _ in range(2 * number()): number()
    except IndexError: pass
    return R
def nonsense(d):
    "an item of a type that the file does not have (the exe takes what is behind its list of types), or links that lie over each other (the exe takes a part of an address for a number)"
    for a, e in tagfiles(d):
        L = sections(d[a:e]); part = {n: d[a + o:a + o + z] for n, o, z in L}; types = len(part.get('TPTR', b'')) // 8; many = arrays(part.get('TST1', b''), part.get('TNA1', b''))
        for n, o, z in L:
            w = struct.unpack_from('<%dI' % (z // 4), d, a + o)
            if n == 'ITEM' and types and any(x & 0xffffff >= types for x in w[::3]): return True
            if n == 'PTCH':
                i = 0; P = []
                while i + 2 < len(w) and w[i]: P += [(x, x + (16 if w[i] in many else 8)) for x in w[i + 2:i + 2 + w[i + 1]]]; i += 2 + w[i + 1]
                P.sort()
                if any(x[1] > y[0] for x, y in zip(P, P[1:])): return True
    return False
def work(i):
    kind, d = make(i); t, why = physexe.run(kind, d); E = physexe.E
    if t is None: return i, kind, None, 'crash ' + why[:60]
    m = bytearray(E.bytes(physexe.DATA, len(d) + 0x100))
    for a, e in tagfiles(d): m[a:e] = d[a:e]
    objects = [(physexe.DATA + a + o, physexe.DATA + a + o + z) for a, e in tagfiles(d) for n, o, z in sections(d[a:e]) if n == 'DATA']      # addresses of virtual tables belong there
    why = 'reads outside' if E.outside else 'writes outside' if m != d + bytes(0x100) or any(not any(b <= x and x + z <= e for b, e in objects) for x, z in E.undo) else 'nonsense' if nonsense(d) else None
    return (i, kind, None, why) if why else (i, kind, (d, t), None)

if __name__ == '__main__':
    image, library, dump, out = sys.argv[1:5]; first = int(sys.argv[5]) if len(sys.argv) > 5 else 0; n = int(sys.argv[6]) if len(sys.argv) > 6 else COUNT; t0 = time.time(); R = []; why = collections.Counter(); kinds = collections.Counter()
    with ProcessPoolExecutor(11, initializer=start, initargs=(image, library, dump)) as e:
        for i, k, x, w in e.map(work, range(first, first + n), chunksize=8):
            if x: R.append((k, *x)); kinds[k, len(x[1].split('\n')) > 3] += 1
            else: why[k, w[:12]] += 1
    with open(out, 'wb') as o, gzip.GzipFile('', 'wb', fileobj=o, mtime=0) as f:
        f.write(struct.pack('<i', len(R)))
        for k, d, t in R: f.write(bytes([len(k)]) + k.encode() + struct.pack('<i', len(d)) + d + struct.pack('<Q', physexe.key(t.encode())))
    print(len(R), 'cases', dict(kinds), 'left out', dict(why), '%d s' % (time.time() - t0))
