# Lets the exe look for the shader of every material of every model: MaterialReference-1.2.1.bin for MSysROMSharp.Verify --materials.
# materialexe.py <prefix of the exe> <romfs> <dump of all models> <reference>      or: ... <dump> - <part of a path> (prints them)
# <dump>: written by "MSysROMSharp.Verify --model-dump <romfs> <dump>".
# Run by the exe: the loading of models, gsys::ModelRenderState::update and gsys::ModelShader::calcShaderOption with all behind it (the options of the material, those that the game adds, the key, and
# the search for the programs of that key).
import os, sys, time, hashlib, multiprocessing
sys.dont_write_bytecode = True; HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
from shaderexe import *
import modelexe as X_
from modelexe import relocated, dump, cut, Models
from ppexe import X
UPDATE, OPTION_BLOCK = 0x710076540c, 0x7100765020
E = M = None

class Materials(Models):
    def calls(s, a): return []         # nothing of calcShaderOption is left out here
    def __init__(s, strings, archives):
        s.archives = {}; super().__init__(strings); s.stub(OPTION_BLOCK, None)
        for n, d in archives.items():
            f = (s.alloc(len(d) + 0x2000) + 0xfff) & ~0xfff; t = struct.unpack_from('<I', d, 0x18)[0]; s.u.mem_write(f, relocated(d[:t], d[t:], f)); a = s.q(f + 0x20); L = {}
            for i in range(struct.unpack('<H', s.u.mem_read(a + 0x40, 2))[0]): m = s.q(a + 0x10) + 0x100 * i; L[s.name_at(s.q(m))] = m
            s.archives[n] = L
        s.shader2, s.material2 = s.put(bytes(0x200)), s.put(bytes(0x300)); s.w(s.shader2 + 0x18, s.put(bytes(0x400)), s.put(bytes(0x400))); s.w(s.shader2 + 0x60, s.put(bytes(0x1000))); s.top = s.q(s.heap + 0x40)
    def name_at(s, p): n = struct.unpack('<H', s.u.mem_read(p, 2))[0]; return bytes(s.u.mem_read(p + 2, n)).decode()
    def lines(s, size, parts):
        s.w(s.heap + 0x40, s.top); s.load(size, parts); o = []; a = s.at(0x28)
        for i in range(s.H(0xdc)):
            m = a + 0x78 * i
            for j in range(s.H(m + 0x6c)):
                r = s.at(m + 0x38) + 0xb0 * j; q = s.material2; s.u.mem_write(q, bytes(0x300)); s.w(q + 0x18, s.file + r); s.call(UPDATE, q + 0xe0, q, 0)
                b = bytes(s.u.mem_read(q + 0xe0, 0xa8)); w = lambda x: struct.unpack_from('<I', b, x)[0]; mixed = [b[0x38 + 6 * k:0x3e + 6 * k] for k in range(8)]; assert len(set(mixed)) == 1 and w(0x14) in (0, 0xffffffff)
                t = '%s mode %d faces %d hint %d priority %d pass %d kind %d flags %x depth %d %d %d alpha %d %d %08x blend %d %s %s' % (s.name_at(s.q(s.file + r + 8)), b[0x99] & 7, b[0x9a] & 3, b[0x9b], struct.unpack_from('<b', b, 0x9c)[0], b[0x9d], b[0x98], w(0xa0), b[0x10], b[0x11], b[0x74], b[0x12], b[0x76], w(0x28), w(0x14) & 1, mixed[0].hex(), b[0x18:0x28].hex())
                p = s.q(s.q(s.file + r + 0x10)); archive, model = s.name_at(s.q(p)), s.name_at(s.q(p + 8)); g = s.archives.get(archive, {}).get(model); t += ' shader %s/%s' % (archive, model)
                if g:
                    z = s.shader2; s.w(z + 8, g)
                    for y in 0x18, 0x20: s.u.mem_write(s.q(z + y), bytes(0x400)); s.call(DEFAULT_STATIC, g, s.q(z + y))       # as ShadingModelObj::Initialize 0x71007646b4 does
                    s.call(OPTIONS_, z, 0, q, 0); words, d = s.u.mem_read(g + 0xea, 2); keys = s.q(g + 0x90); total = 4 * (words + d); first, end = [(v - keys - 4 * words) // total for v in struct.unpack('<2Q', s.u.mem_read(z + 0x28, 16))]
                    t += ' %s %d %d' % (bytes(s.u.mem_read(s.q(z + 0x18), 4 * words)).hex(), first, end)
                o.append(t)
        return o
OPTIONS_ = X_.OPTIONS
def start(prefix, romfs, path):
    global E, M
    P.load_image(prefix); M, L = dump(path); x = next(x for x in L if 'ExternalBinaryString' in x[0]); E = Materials((x[2], cut(M, x[3])), {short(f): unpacked(f) for f in glob.glob(romfs + '/Shader/*.bfsha.zs')})
def work(x):
    try: t = E.lines(x[2], cut(M, x[3])); return x[0], '\n'.join(t), len(t), None
    except Exception: import traceback; return x[0], '', 0, x[0] + traceback.format_exc()[-900:]

if __name__ == '__main__':
    t0 = time.time(); sys.stdout.reconfigure(encoding='utf-8'); main, romfs, path, ref = sys.argv[1:5]; L = [x for x in dump(path)[1] if 'ExternalBinaryString' not in x[0]]
    if ref == '-':
        start(main, romfs, path)
        for x in L:
            if sys.argv[5] in x[0]: r = work(x); print(r[0], r[1], r[3] or '', sep='\n')
        sys.exit()
    L.sort(key=lambda x: -x[2])
    with multiprocessing.Pool(8, start, (main, romfs, path)) as pool: out = sorted(pool.imap_unordered(work, L, 8))
    bad = [x[3] for x in out if x[3]]; print(*bad[:3], sep='\n'); open(ref, 'wb').write(b''.join(key(n) + key(t) for n, t, _, w in out if not w)); print('%d failed, %d files, %d materials, %d s' % (len(bad), len(out), sum(x[2] for x in out), time.time() - t0))
