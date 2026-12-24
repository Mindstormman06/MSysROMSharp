# Reads the game's smaller kinds of files with the code of the TotK 1.2.1 exe itself. Used by smallexe.py, see README.md there for what is run.
import os, sys, struct, hashlib
sys.dont_write_bytecode = True; HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(HERE, '..', 'LinkFiles'))
from links import *
import ppexe as P
P.HEAP_SIZE = 0x10000000

def key(t): return hashlib.sha256(t if isinstance(t, bytes) else t.encode()).digest()[:8]
def hx(b): return key(bytes(b)).hex()
fb = lambda v: struct.unpack('<I', struct.pack('<f', v))[0]
F = lambda b, o: struct.unpack_from('<f', b, o)[0]
hexes = lambda b: ' '.join('%08x' % v for v in struct.unpack('<%dI' % (len(b) // 4), b))

class Small(Links):
    def __init__(s, sdk=None):
        s.fac = {}; s.g = 0; super().__init__(sdk); s.stop = None; s.hold()
    def register(s): s.fac = super().register(); return s.fac
    def mem(s, a, n): return bytes(s.u.mem_read(a, n))
    def run(s, start, stops, regs, stack=()):
        """Goes from one place in the middle of a function to the first of others. Returns that one."""
        u = s.u; sp = STACK + 0x180000; u.mem_write(sp - 0x1000, bytes(0x4000)); u.reg_write(UC_ARM64_REG_SP, sp); u.reg_write(UC_ARM64_REG_FP, sp + 0x2000)
        for o, v in stack: s.w(sp + o, v)
        for r, v in regs.items(): u.reg_write(r, v)
        for a in stops:
            if a not in s.ends: s.ends[a] = u.hook_add(UC_HOOK_CODE, lambda u, a, z, d: u.emu_stop(), begin=a, end=a)
        u.emu_start(start, 0, count=100000); return u.reg_read(UC_ARM64_REG_PC)
    ends = {}
    def file(s, d): return s.put(d + bytes(64))

    # ---- UI/Map/HeightMap: the map screen (FUN_7100ec24f4)
    def heights(s, d, x, z):
        if not s.__dict__.get('screen'): s.screen = s.zero(0x2000); s.holder = s.zero(0x40)
        s.w(s.holder + 8, d); s.word(s.screen + 0x2d0, fb(x), fb(-z)); x19 = {X[0]: s.holder, X[19]: s.screen}
        at = s.run(0x7100ec53e8, (0x7100ec5a88, 0x7100ec54d8), x19, [(0x18, s.screen)]); return '-' if at == 0x7100ec5a88 else '%08x' % s.u.reg_read(UC_ARM64_REG_S2) if at == 0x7100ec54d8 else '?%x' % at

    # ---- Preload: game::resource::PreloadResource::initialize_
    def preload(s, d):
        o = s.zero(0x40); a = s.file(d); s.call(0x710194170c, o, a, len(d), s.heap); return [s.cstr(p) for p in s.addresses(s.q(o + 0x30), s.i(o + 0x28)) if p]

    # ---- DestructiblePiece: game::component::Destructible::loadDestructiblePieceInfo
    def pieces(s, d):
        if 'd_res' not in s.__dict__:
            s.d_res = s.zero(0x40); [s.hook(a, lambda *_: 1) for a in (0x710091edf8, 0x7101281f1c)]; s.hook(0x7101281e74, lambda *_: s.d_res); s.hook(0x71015ad96c, lambda *_: 0); s.hold()
        a = s.file(d); s.w(s.d_res + 8, a); o, p, q, r = s.zero(0x2300), s.zero(0x300), s.zero(0x300), s.zero(0x80); s.w(o + 0x18, p); s.w(p + 0x228, q); s.w(q + 0x1d8, r); n = struct.unpack_from('<I', d)[0]; s.word(o + 0x38, n)
        ok = s.call(0x71012819e8, o, s.heap) & 1; L = ['read %d, used %d' % (ok, s.b(o + 0x2114))]; t = s.q(o + 0x2228)
        ints = lambda a: ','.join(str(s.i(p) & 0xffffffff) for p in s.addresses(s.q(a + 8), s.i(a)))
        for i in range(s.i(o + 0x2220)): e = t + 0x48 * i; L.append('piece [%s] %d [%s]' % (ints(e), s.b(e + 0x40) & 1, ints(e + 0x20)))
        e = s.q(o + 0x50); L += ['mesh %d after %d' % struct.unpack('<2I', s.mem(e + 0x18 * i + 0x10, 8))[::-1] for i in range(s.i(o + 0x48))]; return L

    # ---- Ecosystem: game::wm::WorldMgrMainField
    def world(s, areas, heights):
        w = s.world_ = s.zero(0x400); e = s.eco = s.zero(0x500); s.w(w + 0x218, e)
        for i, d in enumerate(areas):
            a = s.file(d); s.w(e + 0x1b8 + 0x88 * i, a, a + 0x10, a + 0x10 + 4 * struct.unpack_from('<I', d, 4)[0])      # EcosystemResource::initialize 0x7100d6b42c
        h = s.zero(0x20); s.w(h + 8, s.file(heights)); s.call(0x7100d692a4, h, e + 0x3b8)
        s.margin = s.zero(16); s.hook(0x710079b7a4, lambda *_: s.margin); p = s.zero(0x200); s.w(w + 0x28, p); s.w(p + 0x150, p)
    def area(s, x, z, layer): return s.call(0x710287dcc4, s.world_, layer, floats=(fb(x), fb(z))) & 0xffffffff
    def sky(s, p, margin):
        s.word(s.margin, fb(margin)); a = s.put(struct.pack('<3f', *p)); s.call(0x710079b3c8, s.world_, a); r = s.u.reg_read(UC_ARM64_REG_S0) & 0xffffffff; s.call(0x710287dbf8, s.world_, a); return '%08x %08x' % (r, s.u.reg_read(UC_ARM64_REG_S0) & 0xffffffff)

    # ---- CombinedActorInfo
    def blueprint(s, d): return s.call(0x7100d5b90c, s.file(d)) & 1

    # ---- Forest: game::forest::Scene::initialize
    def forest(s, number, info, trees, models):
        if 'scene' not in s.__dict__:
            s.scene = 1; s.files = {}; s.models = []; s.hook(0x7101279fa0, lambda b, *_: s.files[b])
            for a in (0x7100eae2bc, 0x71012486ac, 0x71012ee044, 0x71007b9120): s.hook(a, lambda *_: 0)
            for a, shape in ((0x71013edec8, 0), (0x7101020c14, 1)): s.hook(a, lambda m, h, unit, d, n, *_, shape=shape: s.models.append((unit & 0xffffffff, d, n & 0xffffffff, shape)) or 0)
            s.hold()
        s.models = []; s.g = 0; o = s.zero(0x200); m = s.zero(0x400); s.w(o + 0x20, m); s.word(o + 0x18, number); s.word(o + 0x50 - 0x28, 0)
        def binders(L): a = s.zero(0x28 * len(L) + 8); [s.files.__setitem__(a + 0x28 * i, s.file(d)) for i, d in enumerate(L)]; return a
        s.w(o + 0xe0, binders([info])); s.w(o + 0xe8, len(trees), binders(trees)); s.w(o + 0xf8, len(models), binders(models)); ends = [(s.files[s.q(o + 0x100) + 0x28 * i], i) for i in range(len(models))]
        ok = s.call(0x71012795dc, o, s.heap) & 1; L = ['read %d' % ok]; t = s.q(o + 0x58); s.infos = o + 0x50
        for i in range(s.i(o + 0x50)):
            e = s.mem(t + 0xa0 * i, 0x10); L.append('kind %d %d %d %d number %d large %d distance %d %s' % (*struct.unpack_from('<5hB', e), struct.unpack_from('<h', e, 12)[0], s.cstr(s.q(t + 0xa0 * i + 0x10))))
        for k in range(s.i(o + 0x90)):
            n, a = s.i(s.q(o + 0x98) + 16 * k), s.q(s.q(o + 0x98) + 16 * k + 8); b = s.mem(a, 0x38 * n); L.append('trees %d' % n)
            for i in range(0, n, 256): L.append(hx(b''.join(b[0x38 * j:0x38 * j + 0x24] + struct.pack('<H2Bh', struct.unpack_from('<H', b, 0x38 * j + 0x24)[0] & 3, b[0x38 * j + 0x26], b[0x38 * j + 0x27], struct.unpack_from('<h', b, 0x38 * j + 0x28)[0]) for j in range(i, min(n, i + 256)))))
            c = s.q(o + 0xa8) + 0xa004 * k; L.append('cells %s %s' % (hx(s.mem(c, 0x5000)), hx(s.mem(c + 0x5000, 0x5000))))
            q = s.addresses(s.q(s.q(o + 0xd8) + 16 * k + 8), n); L.append('sorted ' + hx(struct.pack('<%dQ' % n, *[s.q(x) for x in q])))
        for unit, d, n, shape in s.models: a, i = max(e for e in ends if e[0] <= d); L.append('model %d file %d shape %d units %d at %x' % (unit, i, shape, n, d - a))
        return L
    def model(s, number, d):
        """The boxes of the trees of a model, and what goes to the shaders."""
        n = struct.unpack_from('<I', d, 4)[0]; kind = struct.unpack_from('<I', d, 8)[0]; o = s.zero(0xe000); five = number == 5 or number == 4; s.word(o + 0x358, n); b = s.zero(0x18 * n + 16); c = s.zero(0x20 * n + 16); s.w(o + 0x360, b); q = 0xd618 if five else 0xd610; s.word(o + q, n); s.w(o + q + 8, c)
        s.call({0: 0x71026adeac, 1: 0x71026adfd8, 2: 0x71026ae300, 3: 0x71026ae494, 4: 0x71026ae824, 5: 0x71026ae950}[number], o, s.file(d) + 0xc); s.boxes = o
        return ['shape %d' % kind] + ['tree %s | %s' % (hexes(s.mem(b + 0x18 * i, 0x18)), hexes(s.mem(c + 0x20 * i, 0x20))) for i in range(n)]
    def cell(s, number, p, scale):
        """Which cell a tree is counted to (0x71010d213c), and the box around it."""
        if not s.g:
            g = s.zero(0x10000); s.boxes_ = s.zero(0x18 * 5120); s.w(g + 0x3610, *[s.boxes_ + 0x18 * i for i in range(5120)])
            s.word(g + 0x358, 1); s.w(g + 0x360, s.put(struct.pack('<6f', -3, 0, -2.5, 3, 7.25, 2.5))); s.fresh = struct.pack('<6f', *[3e38] * 3, *[-3e38] * 3) * 5120; s.u.mem_write(s.boxes_, s.fresh); s.tree = s.zero(0x40); s.kind = s.zero(0xa0); s.kinds = s.zero(16); s.w(s.kinds, 1, s.kind); s.trees = s.zero(16); s.w(s.trees, 1, s.tree); s.g = g
        s.word(s.g + 0x380, number); s.u.mem_write(s.tree + 8, struct.pack('<3f', *p)); s.word(s.tree + 0x20, fb(scale)); s.call(0x71010d213c, s.g, s.trees, s.kinds, 0)
        b = s.mem(s.boxes_, len(s.fresh)); at = [i for i in range(5120) if b[0x18 * i:0x18 * i + 0x18] != s.fresh[:0x18]]; s.u.mem_write(s.boxes_, s.fresh); return '%d %s' % (at[0], hexes(b[0x18 * at[0]:0x18 * at[0] + 0x18]))

    # ---- Cull: game::cull::CullingModule::updateByPosition
    CULL = 0x710462f668
    def cull(s, param, exists):
        """The module as the exe itself makes it, with the parameters loaded by the exe."""
        s.exists = exists; s.asked = []; s.held = {}; f = s.zero(0x40); s.w(s.q(0x710462f758), f); s.w(f + 0x18, f)
        for a in (0x710076fd90,): s.hook(a, lambda *_: 0)
        def there(dev, out, path, *_): n = s.cstr(s.q(path)).removesuffix('.zs'); s.asked.append(n); s.u.mem_write(out, bytes([exists(n) is not None])); return 1
        s.hook(0x710108b858, there); s.hook(0x710076f8f0, lambda *_: 0); s.data = s.zero(0x20)
        def loaded(*_): n = s.asked[-1]; s.held[n] = s.held.get(n) or s.file(exists(n)); s.w(s.data + 8, s.held[n]); return s.data
        s.hook(0x7100d69210, loaded)
        # the parameters
        d = s.zero(0x200); name = s.text('Default.game__cull__ModuleParam.bgyml'); s.w(d + 0x38, name, 0x100); s.word(d + 0x164, 1 << 28); a = s.file(param); root = struct.unpack_from('<I', param, 12)[0]; o = s.call(s.fac[P.hash64(b'game__cull__ModuleParam')], s.heap)
        s.w(d + 0x150, o); s.vcall(o, P.V_LOAD, a, root | param[root] << 32, d, s.heap); s.vcall(o, P.V_RESOLVE, d, 0, s.none_())
        # the module: prepare_, with the document handed to it
        m = s.module_ = s.zero(0x400); top = s.zero(16); s.w(top, s.heap); [s.hook(a, lambda *_: 0) for a in (0x7100895a64, 0x71007a395c, 0x71008f323c)]; s.hook(0x7101182498, lambda *_: s.w(s.u.reg_read(X[8]), d) or 0)
        s.call(0x7101181e38, m, top); s.word(m + 0x170, 1); s.word(m + 0x160, 3); s.hold()
    def none_(s): a = s.zero(16); s.w(a, s.zero(16)); return a
    def seen(s, p, cave=0, types=0, forced=0):
        """What can be seen from a place: the file that is asked for, the cell and everything with its flags."""
        m = s.module_; s.asked = []; s.word(m + 0x174, forced); s.u.mem_write(m + 0x168, struct.pack('<H', types)); s.w(m + 0x1b8, cave or (1 << 64) - 1); s.word(m + 0x1c0, fb(1.0)); s.word(m + 0x268, 0); s.word(m + 0x164, 0)
        s.call(0x7101089354, m, s.put(struct.pack('<3f', *p)), s.zero(16)); st, cell, unit = s.q(m + 0x90), s.q(m + 0x80), s.q(m + 0x50); n = s.i(unit + 0x14); ids, flags = struct.unpack('<%dQ' % n, s.mem(s.q(unit), 8 * n)), s.mem(s.q(unit + 8), n)
        found = sorted((i, f) for i, f in zip(ids, flags) if i); count = s.i(s.q(m + 0x60)); found = found if count else []; assert len(found) == count      # without a file only the number is taken back
        return s.asked, struct.unpack('<h', s.mem(st + 0x52, 2))[0], struct.unpack('<4i', s.mem(cell, 16)), found
    def caves(s):
        """Number, corner and first instance of the caves."""
        a = s.call(0x710108b87c, s.q(s.q(s.module_ + 0xa8) + 0x150)); out = []
        for i, o in enumerate(s.addresses(s.q(a + 0x10), s.i(a + 8))): l = s.call(0x710108b8d0, o); n = s.i(l + 0x24); out.append((i, struct.unpack('<3f', s.mem(s.call(0x710108be8c, o), 12)), s.b(s.call(0x710108b7c0, o)), s.q(s.q(l + 0x18)) if n else 0))
        return out
