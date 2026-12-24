# Writes down what the TotK 1.2.1 exe makes of the files of the sound system, for "MSysROMSharp.Verify --sound".
#   python soundexe.py <image prefix> <romfs> <reference file>       the sound groups with changed copies, and the attenuation
#   python soundexe.py <image prefix> <romfs> -                      the text of the groups of the game's file
# Run by the exe: aal::GroupMgr's constructor, setup with all behind it (the reader, the makers of groups, limiters, duckers and their targets), aal::ManualDuckingMgr::initialize,
# and the lookup and the curves of the attenuation. Stood in for: the memory manager, and the buses, which are a tree with the names of Sound/Bus/BusSetting.byml.
import random, zlib, gzip, glob, hashlib
import os, sys, struct
HERE = os.path.dirname(os.path.abspath(__file__)); sys.dont_write_bytecode = True
sys.path[:0] = [os.path.join(HERE, '..', 'LinkFiles'), os.path.join(HERE, '..', 'SmallFiles')]
from links import *

GROUP_MGR, SETUP_GROUPS, G_MGR, DUCKING_MGR, DUCKING_INIT, FIND_GROUP = 0x7100f2d604, 0x7100f2dac8, 0x7104634d68, 0x7102262bac, 0x7100fa33e0, 0x71008ef830
NAME_LIST, IN_LIST = 0x7100f2a8f4, 0x71007d00c0
FACTORY, PAUSE_MGR, PAUSE_SETUP = 0x7100f2d384, 0x71022631c0, 0x710126b880
READER, DUCKING_BYML, PAUSE_BYML, ITER = 0x7100f2e1c4, 0x7102265fc4, 0x7102265fe8, 0x7100dd5a20
FIND_ATTENUATION, CURVES, CURVE, BEYOND = 0x7101a059b8, 0x71045cd2b0, 0x7101a1cb2c, 0x7102a5ce38
BUSES = ['BgmEndReverb', 'BgmForMeasure', 'Direct', 'FieldDepth', 'Room', 'Slow_LowGravity', 'SpatialDoubler', 'WetMix']
i32 = lambda v: struct.unpack('<i', struct.pack('<I', v))[0]

class Sound(Links):
    LIMIT = 3000000
    def __init__(s, sdk):
        super().__init__(sdk); s.w(BASE + P.imports['expf'][0], SDK + 0x5a67d0); s.sys = s.zero(0x400); s.w(s.q(G_MGR), s.sys); bus = s.zero(0x400); s.u.mem_write(bus, b'\1'); s.word(bus + 4, len(BUSES)); s.w(s.sys + 0x50, bus)
        def tree(names):
            if not names: return 0
            m = len(names) // 2; n = s.zero(0x28); s.w(n, tree(names[:m])); s.w(n + 8, tree(names[m + 1:])); s.w(n + 0x18, s.text(names[m])); s.word(n + 0x20, BUSES.index(names[m])); return n
        s.w(bus + 0x1a0, tree(sorted(BUSES))); s.hold()
    def d(s, a): return struct.unpack('<I', s.u.mem_read(a, 4))[0]
    def name(s, g): return s.cstr(s.q(s.call(s.q(s.q(g) + 0x18), g))) if g else '-'
    def many(s, a, k): return ' '.join('%08x' % s.d(a + 4 * i) for i in range(k))
    def targets(s, k):
        """the targets of a ducker, in their order"""
        T = []; n = s.q(k + 0x30)
        while n != k + 0x28: o = n - s.d(k + 0x3c); T.append('%s %s %d %d' % (s.name(s.q(o)), s.many(o + 8, 3), s.d(o + 0x14), s.u.mem_read(o + 0x18, 1)[0])); n = s.q(n + 8)
        return T
    def group(s, g):
        b = lambda a: s.u.mem_read(a, 1)[0]; up = s.q(g + 0x48); sound = s.call(s.q(s.q(g) + 0x78), g) & 1; bus = s.q(g + 0x90 + 0x28)
        t = '%s of %s, sound %d: %s, to %s, bus %04x %d, %s %d %x %08x' % (s.name(g), s.name(s.q(up + 0x20)) if up else '-', sound, s.many(g + 0x90, 10), s.many(bus, 1) + ' ' + s.many(bus + 8, s.d(bus + 4)), s.d(g + 0xc0) & 0xffff, i32(s.d(g + 0xc0)) >> 16,
            s.many(g + 0x160, 1), s.d(g + 0x164) == 1, s.d(g + 0x16c), s.d(g + 0x158)); k = s.q(g + 0x150); L = [t + ', ' + s.many(k + 0xc, 3) + ' %d' % b(k + 0x18)] + ['  ' + x for x in s.targets(k)]
        l = s.q(g + 0x170); a, r, i = s.q(l + 0x18), s.q(l + 0x20), s.q(l + 0x28); L.append('  active %d' % i32(s.d(l + 0x58)) + (' %d %d %d' % (i32(s.d(a + 8)), b(a + 0xc) != 0, b(a + 0xd) != 0) if a else ''))
        if b(l + 0x5c): L.append('  request %d %s' % (i32(s.d(r + 8)), s.many(r + 0xc, 4)))
        if b(l + 0x5d): L.append('  interval ' + s.many(i + 0x18, 1))
        if sound: L.append('  last ' + s.many(g + 0x1b0, 1))
        return '\n'.join(L)
    def groups(s, d):
        s.reset(); at = s.put(d); m = s.zero(0x900); s.call(GROUP_MGR, m); s.call(FACTORY, m, 0, 0); s.w(s.sys + 0x18, m)
        if not s.call(SETUP_GROUPS, m, at, 0) & 1: return ['refused']
        all = [s.q(s.q(m + 0x28) + 8 * i) for i in range(s.d(m + 0x20))]; L = sorted(map(s.group, all)); L.append('default ' + s.name(s.q(m + 0x18)))
        r = s.zero(0x40); s.call(READER, r, at)
        p = s.call(DUCKING_BYML, r)
        if p:
            it = s.zero(0x20); s.call(ITER, it, p); k = s.zero(0x70); s.call(DUCKING_MGR, k); s.call(DUCKING_INIT, k, it, 0)
            for i in range(s.d(k + 8)):
                o = s.q(s.q(k + 0x10) + 8 * i); L.append('ducking %s %s %d' % (s.cstr(s.q(o + 8)), s.many(o + 0xa4, 3), s.u.mem_read(o + 0xb0, 1)[0])); L += ['  ' + x for x in s.targets(o + 0x98)]
        p = s.call(PAUSE_BYML, r)
        if p:
            it = s.zero(0x20); s.call(ITER, it, p); k = s.zero(0xa8); s.call(PAUSE_MGR, k); s.call(PAUSE_SETUP, k, it, 0)
            for i in range(s.d(k + 0x38)):
                o = s.q(s.q(k + 0x40) + 8 * i); L.append('pause ' + s.cstr(s.q(o)) + ' %08x' % s.d(o + 0x50)); n = s.d(o + 0x58); L += ['  ' + s.cstr(s.q(s.q(o + 0x60) + 0x50 * j)) for j in range(n)]
        return L
    # the attenuation
    def load(s, d): s.reset(); s.at = s.zero(0x200); s.w(s.at + 0x1e0, s.put(d)); s.u.mem_write(s.at + 0x1d8, b'\1'); s.u.mem_write(s.at + 0x1e8, b'\1'); s.o = s.zero(16); s.w(s.o, CURVES); s.hold()
    def curves(s, hash, rnd):
        p = s.call(FIND_ATTENUATION, s.at, hash); out = struct.pack('<I', hash)
        if not p: return out + b'\0'
        s.w(s.o + 8, p); f = lambda v: struct.unpack('<I', struct.pack('<f', v))[0]; far = f32(s.d(p + 4 * (s.d(p) & 0xffffff) + 4)); D = [0, 1, far] + [rnd.random() ** 3 * far * 1.2 for _ in range(5)]; out += b'\1' + struct.pack('<B', len(D))
        for d in D:
            out += struct.pack('<fB', d, s.call(BEYOND, s.o, floats=(f(d),)) & 1)
            for i in range(8): s.call(CURVE, s.o, i, floats=(f(d),)); out += struct.pack('<I', s.u.reg_read(UC_ARM64_REG_S0) & 0xffffffff)
        return out

def start(main, attenuation=None):
    global C; P.load_image(main); C = Sound(os.path.join(os.path.dirname(main), 'sdk121.bin'))
    if attenuation: C.load(attenuation)
def cases(d):
    """the file as it is, in the form of each version, and with one to four words of it changed"""
    out = [d]; w = struct.unpack_from('<9I', d)
    for v in range(1, 11):
        h = list(w); h[1] = w[1] & 0xffff | v << 16
        if v < 8: h[{1: 5, 2: 5, 3: 5, 4: 6}.get(v, 7)] = w[8]
        out.append(struct.pack('<9I', *h) + d[36:])
    for b in (0xfffe, 0xfeff, 0): out.append(d[:4] + struct.pack('<H', b) + d[6:])
    r = random.Random(5); n = struct.unpack_from('<i', d, w[4] + 8)[0]; R = struct.unpack_from('<%di' % n, d, w[4] + 12); names = [struct.unpack_from('<i', d, o)[0] for o in R]; first = struct.unpack_from('<ii', d, w[3] + 8)
    F = [struct.unpack('<i', struct.pack('<f', x))[0] for x in (0.0, -0.0, 0.25, 0.5, 1.0, 1.5, -0.5, -1.0, 7.0)] + [0, 1, 2, 3, 4, 5, -1, 45, 0x100, 0x10000, 0x1000000, 0x7fc00000]
    for i in range(1500):
        b = bytearray(d)
        for _ in range(r.randint(1, 4)):
            o = r.choice(R); k = struct.unpack_from('<i', d, o + 0x9c)[0]; t = r.random()
            if t < .7: at, v = o + 4 * r.choice([*range(1, 39)]), r.choice(F)
            elif t < .8: at, v = o, r.choice(names)
            elif t < .85: at, v = w[3] + 8, r.choice(names)
            elif t < .95 and k: at, v = o + 0xa0 + 20 * r.randrange(k) + 4 * r.randrange(1, 5), r.choice(F)
            else: at, v = o + 0xa0 + 20 * k + r.choice((0, 4)), r.choice([0, 1] + names)
            struct.pack_into('<i', b, at, v)
        out.append(bytes(b))
    return out
def group_case(d):
    try: return '\n'.join(C.groups(d))
    except Exception as e: return 'stop'
def curve_case(job): r = random.Random(job[0]); return b''.join(C.curves(h, r) for h in job)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, ref = sys.argv[1:4]
    import smallexe as S; S.ROMFS = romfs; import zstandard; start(main); S.Z = [zstandard.ZstdDecompressor()]; d = open(romfs + '/Pack/ZsDic.pack.zs', 'rb').read()
    S.Z += [zstandard.ZstdDecompressor(dict_data=zstandard.ZstdCompressionDict(x)) for x in S.files(S.Z[0].decompress(d, 1 << 28)).values()]
    d = S.get('Sound/Group/GroupSetting.Product.110.bagst')
    if ref == '-': print('\n'.join(C.groups(d))); sys.exit()
    from concurrent.futures import ProcessPoolExecutor; at = S.get('Sound/Attenuation/Attenuation.Product.110.baatarc'); n = struct.unpack_from('<I', at, 12)[0]
    H = [h for h in struct.unpack_from('<%dI' % (2 * n), at, 0x10)[1::2] if h]; H = random.Random(1).sample(H, 6000) + [1, 2, 12345, 0xffffffff, 0]
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, at)) as e: A = b''.join(e.map(curve_case, [H[i:i + 100] for i in range(0, len(H), 100)]))
    with ProcessPoolExecutor(10, initializer=start, initargs=(main,)) as e: K = cases(d); T = list(e.map(group_case, K, chunksize=8))
    out = struct.pack('<I', len(K))
    for c, t in zip(K, T):
        p = [i for i in range(0, len(d) & ~3, 4) if c[i:i + 4] != d[i:i + 4]]; t = t.encode(); out += struct.pack('<I', len(p)) + b''.join(struct.pack('<I', i) + c[i:i + 4] for i in p) + struct.pack('<I', len(t)) + t
    start(main); C.reset(); l = C.put(S.files(S.get('Pack/Bootup.Nin_NX_NVN.pack'))['Sound/Debug/SendPlayReportAssetList.blal']); C.w(C.zero(0x10), 0); o = C.zero(0x10); C.call(NAME_LIST, o, l); N = sorted(os.listdir(romfs + '/Sound/Resource/Stream'))[::20]; L = b''
    for x in N: x = x[:-5]; a = C.zero(0x10); C.w(a, C.text(x)); L += struct.pack('<BB', len(x), C.call(IN_LIST, o, a) & 1) + x.encode()
    open(ref, 'wb').write(gzip.compress(out + struct.pack('<I', len(H)) + A + struct.pack('<I', len(N)) + L, 9, mtime=0)); print(len(K), 'copies,', T.count('refused'), 'refused,', T.count('stop'), 'stop;', len(H), 'sounds')
