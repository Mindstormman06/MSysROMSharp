# Writes down what the TotK 1.2.1 exe makes of the light of the scenes (Env/*.genvb), for "MSysROMSharp.Verify --scenes".
#   python sceneexe.py <image prefix> <romfs> <reference file> <cases file>       hashes of the text of the file and of changed copies
#   python sceneexe.py <image prefix> <romfs> - <number of a case, or -1>         the text
# Run by the exe: the constructors of gsys::ModelSceneEnv and agl::env::CubeMapMgr, gsys::ModelSceneEnv::initialize, the registration of the sky files, and
# loadBinaryImpl with all behind it. Stood in for: the memory manager, the graphics driver, the relocation of model files (it is in the SDK).
import os, sys, struct, random, hashlib, gzip, re
from concurrent.futures import ProcessPoolExecutor
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, '..', x) for x in ('LinkFiles', 'ModelFiles', 'SmallFiles')]
from links import *
from modelexe import relocated
import smallexe
QUIET = [0x710096d5b8, 0x7100c282f8, 0x71008df5f4, 0x71008df88c, 0x7100fdf2a4, 0x71008dfc74, 0x7100c33230, 0x71007f202c, 0x710098c42c, 0x7100a5a014, 0x7100a5a190, 0x7100fdf050, 0x710121ea80,
         0x71021d44d4, 0x71007f91e0, 0x7100c823d8, 0x7100e327d0, 0x7100a3fa88, 0x7100c8b39c, 0x710109b83c]
ENV, CUBES, CUBES_INIT, INIT, ADD_KIND, LOAD = 0x7100e096ec, 0x7100e1fa60, 0x7100e210a0, 0x7100e12a78, 0x7100c7d22c, 0x7100e2faf8
COUNT = 400
key = lambda t: hashlib.sha256(t.encode()).digest()[:8]

class Scenes(Links):
    LIMIT = 0
    def __init__(s, sdk):
        super().__init__(sdk)
        for a in QUIET: s.hook(a, lambda *_: 0)
        g, g2, driver, pools = s.zero(0x3000), s.zero(0x1000), s.zero(0x10000), s.zero(0x100)
        for i in range(64): s.w(g + 8 * i, g2)
        s.w(s.q(0x7104634ae0), g); s.w(s.q(0x710462ef90), driver); s.w(driver + 0x538, s.put(struct.pack('<I', 1 << 24) + bytes(60))); s.w(pools + 8, s.heap); s.w(s.q(0x710462eed0), pools); s.hold()
    def load(s, d, cubes, sky):
        """The text of the file: its files by kind, the sets with what they get, and what is missing."""
        s.reset(); env, scene, maps = s.zero(0x1000), s.zero(0x8000), s.zero(0x4000); s.call(CUBES, maps); a = s.zero(0x40); s.word(a, cubes, 64, 15, 0x25, 1, 0, 1); s.call(CUBES_INIT, maps, a, s.heap)
        s.call(ENV, env); s.w(env + 0x18, scene); s.w(scene + 0x4150, maps - 0x848); a = s.zero(0x40); s.word(a, 1, 0x258, 0x40, 0x40, 0); c = s.zero(0x40); s.w(c + 8, s.heap); s.call(INIT, env, a, c)
        if sky: x, y = s.zero(8), s.zero(8); s.w(x, s.text('skybin')); s.w(y, s.text('x')); s.call(ADD_KIND, env, 0, x, 4, 0, y, 0)
        a = s.alloc(len(d) + 0x4000) + 0x1fff & ~0x1fff; s.u.mem_write(a, d)
        for magic in b'FRES    ', b'BNTX':
            for m in re.finditer(magic, d):
                o = m.start(); r, n = struct.unpack_from('<II', d, o + 0x18)
                if d[o + r:o + r + 4] == b'_RLT': s.u.mem_write(a + o, relocated(bytes(s.u.mem_read(a + o, n)), d[o + r:o + n], a + o))
        ds = s.q(env + 0x610); s.u.ctl_remove_cache(a, a + len(d)); s.call(LOAD, env, ds, a, len(d), s.heap); L = []; t = lambda p: s.cstr(s.q(p)); entry = lambda e: '%s|%s|%d' % (t(e + 8), t(e + 0x98), s.i(e + 0xfc))
        def walk(head, off):
            x = s.q(head + 8)
            while x != head: yield s.q(x - off + 0x10); x = s.q(x + 8)
        for i in range(s.i(ds + 0x90)):
            k = s.q(s.q(ds + 0x98) + 8 * i); L.append('kind %d' % s.i(k + 0x10)); L += [entry(e) for e in walk(k + 0x20, s.i(k + 0x34)) if s.b(e + 0xe8) & 2]
        for j in range(s.i(ds + 0x4e0)):
            o = s.q(ds + 0x4c8) + 0x228 * j; L.append('set %d %s' % (s.b(o), t(o + 8))); L += ['%d %s' % (k, entry(e)) for k in range(57) for e in [s.q(o + 0x60 + 8 * k)] if e]
        return L + ['missing %s|%s' % (t(e + 8), t(e + 0x98)) for e in walk(ds + 0x500, s.i(ds + 0x514))]

def change(d, n):
    """a copy of the archive with something changed in the .bgenv or a .baglcube"""
    if n < 0: return d
    R = random.Random(n); b = bytearray(d); at = [m.start() for m in re.finditer(b'AAMP', d)]; kinds = {x: d[x + 0x30:x + 0x38] for x in at}; f = next(x for x in at if kinds[x].startswith(b'genv'))
    end = f + struct.unpack_from('<I', d, f + 12)[0]; words = [m.start() for m in re.finditer(rb'(?<=\0)[ -~]{3,60}\0', d[f:end])]; words = [f + w for w in words]; text = lambda w: d[w:d.index(b'\0', w)]
    refs = [w for w in words if re.search(rb'\.b?\w+$', text(w)) and not text(w).startswith(b'./')]; other = [w for w in words if text(w) in (b'snap', b'prjshd', b'prjshd2', b'envmap', b'_probe0', b'_probe1', b'p_shadow_clouds', b'(continue)')]
    H = [struct.pack('<I', zlib.crc32(x)) for x in (b'file', b'name', b'signature', b'ext', b'refer', b'set_array')]
    cubes = [x for x in at if kinds[x].startswith(b'aglcube')]
    for _ in range(R.randint(1, 4)):
        k = R.randrange(8)
        def put(w, t): L = len(text(w)); b[w:w + L] = t[:L].ljust(L, b'\0')
        if k < 2: put(R.choice(refs), text(R.choice(refs)))
        elif k == 2: put(R.choice(refs), R.choice((b'***.baglcube', b'', b'collect.genvres', b'noname', b'A.BAGLSKY', b'x\\y.baglenv', b'_root.bofx')))
        elif k == 3 and other: put(R.choice(other), text(R.choice(other)))
        elif k == 4 and other: put(R.choice(other), R.choice((b'', b'snap', b'x')))
        elif k == 5: w = R.choice(refs); i = w + R.randrange(len(text(w))); b[i] ^= 0x20
        elif k == 6:
            h = R.choice(H[:3]); p = [m.start() + f for m in re.finditer(re.escape(h), d[f:end])]
            if p: w = R.choice(p); b[w:w + 4] = R.choice(H[:3])
        else:
            c = R.choice(cubes); e = c + struct.unpack_from('<I', d, c + 12)[0]; h = struct.pack('<I', zlib.crc32(b'enable')); p = [c + m.start() for m in re.finditer(re.escape(h), d[c:e])]
            if p: w = R.choice(p); q = w + (struct.unpack_from('<I', d, w + 4)[0] & 0xffffff) * 4; b[q:q + 4] = struct.pack('<I', R.randrange(2))
    return bytes(b)
import zlib
S = D = None
def open_romfs(romfs):
    import zstandard
    smallexe.ROMFS = romfs; dic = smallexe.files(zstandard.ZstdDecompressor().decompress(open(romfs + '/Pack/ZsDic.pack.zs', 'rb').read(), 1 << 28))
    smallexe.Z = [zstandard.ZstdDecompressor(), *[zstandard.ZstdDecompressor(dict_data=zstandard.ZstdCompressionDict(x)) for x in dic.values()]]
def start(main, romfs):
    global S, D
    open_romfs(romfs); P.load_image(main); S = Scenes(os.path.join(os.path.dirname(main), 'sdk121.bin')); D = smallexe.get('Env/GameScene.Nin_NX_NVN.genvb')
def one(n):
    cubes, sky = [(2, 1), (1, 0), (2, 1), (3, 1)][n % 4 if n >= 0 else 0]; d = change(D, n)
    try: return cubes, sky, '\n'.join(S.load(d, cubes, sky))
    except Exception as e: return cubes, sky, 'stop %s' % e
def job(n): c, s, t = one(n); return c, s, b'\0' * 8 if t.startswith('stop') else key(t), [(i, x) for i, (x, y) in enumerate(zip(change(D, n), D)) if x != y] if n >= 0 else []
if __name__ == '__main__':
    main, romfs, ref = sys.argv[1:4]
    if ref == '-': start(main, romfs); sys.stdout.reconfigure(encoding='utf-8'); print(one(int(sys.argv[4]))[2]); sys.exit()
    with ProcessPoolExecutor(8, initializer=start, initargs=(main, romfs)) as p: R = list(p.map(job, range(-1, COUNT), chunksize=8))
    open(ref, 'wb').write(b''.join(k for _, _, k, _ in R))
    with gzip.GzipFile(sys.argv[4], 'wb', mtime=0) as z:
        for c, s, _, e in R: z.write(struct.pack('<BBI', c, s, len(e)) + b''.join(struct.pack('<IB', *x) for x in e))
    print(len(R), sum(k == b'\0' * 8 for _, _, k, _ in R), 'stop the exe')
