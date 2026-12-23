# Loads the files of the caves, and the .vsts files, with the code of the TotK 1.2.1 exe itself. Shared by caveexe.py and cavecases.py.
# Run by the exe: ResourceHandle::setResource (0x7101376ab4), the check of a .crbin (0x7101376c70), the reading of pages inside of it (0x7101376b60),
# ChunkedMeshMgr and QuadMeshMgr::preparePageFiles (the folder), tera::ImageResourceMgr::loadResource (0x7100c235a4) with the three ways to unpack a page in it,
# CaveEnvironment::postInitialize (0x71015911a4), the grass numbers around a place (0x7100b82f08 and the two that read a cell of them), and game::vstats'
# worlds and units with their queries. Stood in for: the file system (the file is given), and the memory managers.
import os, sys
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'TerrainFiles'))
from terrain import *
import terrain

SET_RESOURCE, VALIDATE, EMBEDDED, FIX_PATH, CREATE_CAVE, CHUNK_FILES, QUAD_FILES, LOAD_PAGE = 0x7101376ab4, 0x7101376c70, 0x7101376b60, 0x71008104e0, 0x7100fd2bb8, 0x7101216204, 0x7101216a0c, 0x7100c235a4
CHUNK_UNPACK = {5: 0x7100f8c1e0, 2: 0x71026963f8, 3: 0x7101382e84}; QUAD_UNPACK = {3: 0x71013864e0, 2: 0x7102696978}
BOUNDING, G_GFX = 0x71015911a4, 0x710462e188
GRASS_SCENE, GRASS, GRASS_FLAGS, GRASS_MATERIAL = 0x7100a7a470, 0x7100b82f08, 0x7100a80ff4, 0x7100a80c8c
UNLOAD, COMPOSE, IS_LOADED, IS_READY, GET, GET_DIRECT, TRY_LOAD_BINDER, TRY_LOAD = 0x710076fd90, 0x71009905c0, 0x71010a0668, 0x710091edf8, 0x7100b51804, 0x71011c2d9c, 0x71007b6f38, 0x71007b7070
V_SINGLE, V_MAIN = 0x71043eb9e0 - 0x50, 0x71043eb958 - 0x50          # the classes' tables: getUnitSize is at 0x50
LOAD_CONTEXT, UPDATE_WORLD, INIT_UNIT, LOAD_UNIT, AREA_QUERY, UNIT_QUERY, AREA_INDEX = 0x7101b2ce2c, 0x7101b2d044, 0x7100d75358, 0x7100bdd0f8, 0x7100a32ec4, 0x7100a32d1c, 0x71007a807c
PARTIALS, GAME_DATA, DEFAULT_ONLY, AREA_MIN, AREA_MAX = 0x71007af468, 0x71007af05c, 0x71010a9854, 0x71010a98a8, 0x71010a98fc
REPLACE = 0x7100fd3378

class Caves(Terrain):
    def __init__(s):
        super().__init__(); u = s.u; z = lambda n: s.alloc(n + 32)
        s.none = STUB + 0xfff8                                              # returns, x0 as it was
        # agl's and tera's part of an image that is not terrain is done by the exe: only the memory is given
        thunk = s.put(code(0xf9400810, 0xf9400400, 0xd61f0200))             # ldr x16, [x0, 0x10]; ldr x0, [x0, 8]; br x16
        s.chunk_mgr, s.quad_mgr = z(0xc00), z(0xb00); slots = s.slots = z(0x40); s.w(s.chunk_mgr + 0xb70, slots); u.mem_write(slots + 0x20, struct.pack('<I', 1)); s.w(slots + 0x28, WORK)
        s.w(s.quad_mgr + 0xa78, WORK)
        s.unpack = {}
        for kind, mgr, table in (0, s.chunk_mgr, CHUNK_UNPACK), (1, s.quad_mgr, QUAD_UNPACK):
            for c, f in table.items(): s.unpack[kind, c] = s.put(struct.pack('<3Q', s.put(struct.pack('<Q', thunk)), mgr, f))
        # the resource system: a file is loaded at once, or is not there
        s.hook(TRY_LOAD, lambda sys, b, path, *_: s._bind(b, path)); s.hook(TRY_LOAD_BINDER, lambda b, path, *_: s._bind(b, path))
        s.hook(UNLOAD, lambda b, *_: u.mem_write(b, b'\0') or s.bound.pop(b, None) and 0); s.hook(COMPOSE, lambda b, *_: u.mem_write(b, bytes([s.b(b) | 8])))
        s.hook(IS_LOADED, lambda *a: 1); s.hook(IS_READY, lambda b, *_: int(s.bound.get(b) is not None)); s.hook(GET, lambda b, *_: s.bound[b]); s.hook(GET_DIRECT, lambda b, *_: s.bound[b])
        s.resource_class = s.put(struct.pack('<8Q', *[s.none] * 8)); s.bound = {}
        gfx = z(0x200); g2 = z(0xb00); s.w(s.q(G_GFX), gfx); s.w(gfx + 0x128, g2); s.w(g2 + 0xa00, z(0x200))
        s.driver = s.put(code(0xaa1e03f9, 0xaa0103f5, 0xaa0003f6, 0xaa0203f7, 0xaa0303f3, 0xaa0403f4,             # x25 = lr, x21 = f, x22 = self, x23 = arguments, x19 = results, x20 = count
                              0xa8c10ae1, 0xaa1603e0, 0x52800023, 0xd63f02a0, 0xf8008660, 0xf1000694, 0x54ffff41, 0xaa1903fe, 0xd65f03c0))     # ldp x1, x2, [x23], 16; f(x22, x1, x2, 1); str x0, [x19], 8
        # the partial units of the world: made up here, read by their own functions in the exe otherwise
        s.partials = []; at = lambda f: lambda o, *_: f(s.partials[o])
        s.hook(PARTIALS, lambda *a: s.partial_list); s.hook(GAME_DATA, at(lambda p: p[0])); s.hook(DEFAULT_ONLY, at(lambda p: p[1])); s.hook(AREA_MIN, at(lambda p: p[2])); s.hook(AREA_MAX, at(lambda p: p[3]))
        s.mark = s.q(s.heap + 0x40); s.state = s.bytes(HEAP, s.mark - HEAP); s.globals = s.bytes(DATA, DATA_END - DATA)
    def _bind(s, b, path):
        n = s.cstr(s.q(path)); s.asked.append(n); d = s.files.get(n) or s.files.get(n + '.zs')
        if d is not None and d[:4] == b'\x28\xb5\x2f\xfd': import zstandard; d = zstandard.ZstdDecompressor().decompress(d, max_output_size=1 << 28)
        s.bind(b, d); return 1
    def bind(s, b, d):
        unit = s.alloc(0x2f0); s.w(unit + 0x2d8, s.alloc(0x20)); s.u.mem_write(unit + 0x2e0, struct.pack('<I', 0x10)); s.u.mem_write(unit + 0xd2, b'\1'); s.u.mem_write(unit + 0xc, struct.pack('<I', 8))
        s.u.mem_write(b, bytes([s.b(b) & 0xf0 | 2])); s.w(b + 8, unit); s.bound[b] = None
        if d is not None:
            a = s.alloc(len(d) + 0x5010) + 0xfff & ~0xfff; s.u.mem_write(a, d + s.fill * 0x4000); s.data = a; s.size = len(d); r = s.put(struct.pack('<3Q', s.resource_class, a, len(d))); s.w(unit + 0x28, r); s.u.mem_write(unit + 0xc, struct.pack('<I', 0xe)); s.bound[b] = r
    def fresh(s):
        a = s.q(s.heap + 0x40); s.u.mem_write(s.mark, bytes(max(a - s.mark, 0))); s.u.mem_write(HEAP, s.state); s.u.mem_write(DATA, s.globals); s.asked = []; s.bound = {}
    def stack(s, more): s.more = struct.pack('<%dQ' % len(more), *more)       # what does not fit into the registers, for the next call
    def stack_hook(s):
        s.more = None
        def put(uc, a, z, d): uc.mem_write(uc.reg_read(UC_ARM64_REG_SP), s.more)
        s.u.hook_add(UC_HOOK_CODE, put, begin=0x7100900120, end=0x7100900120)      # SetupQuadStreams
    def string(s, t, n=0x100): b = t if isinstance(t, bytes) else t.encode(); return s.put(struct.pack('<Q', s.put(b + b'\0' * max(n - len(b), 1))) + struct.pack('<Q', n))
    def buffer(s, n=0x100): a = s.alloc(n); return s.put(struct.pack('<QQ', a, n))
    def many(s, f, self, arguments):
        "f(self, x1, x2, 1) for each pair of arguments"
        n = len(arguments); a = s.put(b''.join(struct.pack('<QQ', *p) for p in arguments)); o = s.alloc(8 * n + 8)
        if n: s.call(s.driver, self, f, a, o, n)
        return struct.unpack('<%dQ' % n, s.bytes(o, 8 * n))

    # ---- .crbin
    def fix_path(s, t, n=0x100): b = s.buffer(n); s.call(FIX_PATH, b, s.string(t)); return s.cstr(s.q(b))
    def cave_path(s, t):
        "createCave: what it does with the path before the loader has it"
        b = t.encode()[:255]; n = s.put(b + bytes(0x101 - len(b))); s.call(REPLACE, n, 0, 0x100, n, len(b), s.put(b'MinusField_\0'), s.put(b'MinusField/\0'), s.alloc(16)); return s.fix_path(s.cstr(n))
    def cave(s, path, d):
        "(set, valid, folder of the pages, for each table of pages [(size, number)])"
        s.fresh(); f = s.alloc(len(d) + 0x20000) + 15 & ~15; s.u.mem_write(f, d + s.fill * 0x10000); h = s.handle = s.alloc(0x40)
        s.folder = None
        if not s.call(SET_RESOURCE, h, f, len(d)) & 1: return 0, 0, None
        if not s.q(h + 8): return 1, 0, None
        v = s.call(VALIDATE, h) & 1
        for f, at, units, names, count, words, size in (CHUNK_FILES, 0x8f8, 0x908, 0x918, 0xac, 0x928, 0x18), (QUAD_FILES, 0x840, 0x850, 0x860, 0x138, 0x870, 0x10):
            m = s.alloc(0xc00); one = struct.pack('<Q', 1); s.u.mem_write(m + units, one); s.w(m + units + 8, s.alloc(0x40)); s.u.mem_write(m + names, one); s.w(m + at, s.alloc(0x40)); name = s.alloc(0x110); s.w(name, s.alloc(0x120), 0x100); s.w(m + names + 8, name)
            if s.i(s.q(h + 8) + (0x6c if f == CHUNK_FILES else 0xf8)) > 0 and s.i(s.q(h + 8) + count) < 0x10000:
                s.call(f, m, s.alloc(0x100), s.heap, h, s.put(struct.pack('<3Q', 0, s.put(path.encode() + bytes(0x100)), 0x100))); s.folder = s.cstr(s.q(name))
        return 1, v, s.folder
    def page(s, kind, compression, path):
        "(result, memory, size)"
        s.fresh(); s.at = IMAGE; s.last = None; s.first = None; s.asked = []; s.u.mem_write(s.slots + 0x20, struct.pack('<I', 1))
        r = s.alloc(0x100); s.u.mem_write(r, struct.pack('<HHI', 4, 0x1000 if kind else 0x10, 0x1234)); s.w(r + 0x30, s.put(path.encode() + b'\0')); s.u.mem_write(r + 0x38, b'\1')
        s.w(s.mgr + 0x7c98, s.alloc(0xd0))                                  # room for the name of a file
        s.w(r + 0x50, s.unpack.get((kind, compression), 0)); x = s.call(LOAD_PAGE, s.mgr, r) & 0xff
        return (x, *s.last) if s.last else (x, 0, 0)

    # ---- "CSTS"
    def bounding(s, d, number=0x123456789abcdef):
        s.fresh(); c = s.alloc(0x100); z = s.alloc
        s.bind(c + 0x30, d); s.u.mem_write(c + 0x30, b'\x0a'); doc = z(0x160); s.w(doc + 0x150, doc); s.w(c + 0x10, doc); a = z(0x400); info = z(0x100); s.w(a + 0x370, info); s.w(info + 0x88, number)
        s.u.mem_write(c + 0xa8, struct.pack('<6I', *[0x7f7fffff] * 3, *[0xff7fffff] * 3)); r = s.call(BOUNDING, c, s.put(struct.pack('<QQ', a, s.heap)))
        L = [(s.i(c + k), s.q(c + k + 8)) for k in (0x58, 0x68, 0x78, 0x88, 0x98)]
        return [s.bytes(p, n * 0x30) if n > 0 else b'' for n, p in L], s.bytes(c + 0xa8, 0x18), s.b(c + 0xc8)

    # ---- "GSTS"
    def grass(s, name, size):
        "the grass numbers of a scene: the object the exe keeps them in"
        s.fresh(); g = s.g = s.alloc(0x260); c = g + 0x10; z = s.alloc
        s.w(c + 8, z(0x30)); s.w(c + 0x10, z(0x80), 0x80); s.w(c + 0xa0, z(0x100), 0x100)
        units = z(9 * 0x58 + 16); s.u.mem_write(g + 0x210, struct.pack('<I', 9)); s.w(g + 0x218, units); s.u.mem_write(g + 0x220, struct.pack('<II', 3, 3)); s.w(g + 0x228, z(0x60))
        for i in range(9): p = units + i * 0x58; s.u.mem_write(p + 0x18, b'\xff' * 24); s.w(p + 0x10, c); s.w(p + 0x30, z(0x30))
        n = s.string(name); s.u.reg_write(UC_ARM64_REG_S0, struct.unpack('<I', struct.pack('<f', size))[0]); s.call(GRASS_SCENE, c, n); return g
    def grass_at(s, x, y, z, turns=24):
        p = s.put(struct.pack('<3f', x, y, z))
        for i in range(turns): s.call(GRASS, s.g, p, 0)
        t = s.q(s.g + 0x218); L = []
        for i in range(9):
            p = t + i * 0x58; b = s.bytes(p, 0x58); f, state = struct.unpack('<II', b[8:16]); at = struct.unpack('<6i', b[0x18:0x30]); data, n, _, cells = struct.unpack('<QqQQ', b[0x38:])
            L.append((p, f, state, at[:3], at[3:], data, n & 0xffffffff, cells))       # where; 1: usable, 2: refused; 0: at rest; the unit it has, and wants
        return L
    def grass_cells(s, unit, x, z):
        "the flags and the material of each cell, row by row"
        ox, oz = s.i(s.g + 0x1ec), s.i(s.g + 0x1f4); P = [((ox + x * 128 + i & 0xffff) | (oz + z * 128 + j & 0xffff) << 16, 0) for j in range(128) for i in range(128)]
        return struct.pack('<16384H', *[v & 0xffff for v in s.many(GRASS_FLAGS, s.g, P)]), struct.pack('<16384I', *[v & 0xffffffff for v in s.many(GRASS_MATERIAL, unit, P)])

    # ---- "VSTS"
    def world(s, scene=None, mask=0, partials=()):
        "game::vstats::SingleSceneWorld for the path of a scene's parameters, or MainFieldWorld"
        s.fresh(); w = s.wd = s.alloc(0x200); z = s.alloc
        if scene is None:
            s.w(w, V_MAIN); doc = z(0x200); s.w(doc + 0x150, doc); s.u.mem_write(doc + 0x164, struct.pack('<I', 5)); s.w(w + 8, doc); s.u.mem_write(w + 0x14, struct.pack('<I', mask)); s.partials = {}
            L = []
            for data, only, lo, hi in partials: o = z(16); s.partials[o] = [s.string(data), s.put(bytes([only])), s.put(struct.pack('<3i', *lo)), s.put(struct.pack('<3i', *hi))]; L.append(o)
            s.partial_list = z(0x40); s.u.mem_write(s.partial_list + 8, struct.pack('<I', len(L))); s.w(s.partial_list + 0x10, s.put(struct.pack('<%dQ' % len(L), *L)))
        else:
            s.w(w, V_SINGLE); s.w(w + 0x10, z(0x30)); s.w(w + 0x18, z(0x80), 0x80); s.w(w + 0xa8, z(0x100), 0x100); s.call(LOAD_CONTEXT, w, s.string(scene)); s.call(UPDATE_WORLD, w)
        u = s.unit = z(0x60); s.call(INIT_UNIT, u, s.heap); s.w(u + 0x20, w); s.u.mem_write(u + 0x28, b'\xff' * 24); return w
    def world_text(s):
        vt = s.q(s.wd); out = []
        for k in (0x50, 0x58, 0x60, 0x68, 0x70): a = s.call(s.q(vt + k), s.wd); b = s.u.reg_read(X[1]); out += [a & 0xffffffff, a >> 32, b & 0xffffffff] if k != 0x68 else [a & 0xffffffff]
        return ' '.join(str(v - (1 << 32) if v >> 31 else v) for v in out)
    def valid(s): return s.call(s.q(s.q(s.wd) + 0x18), s.wd) & 1
    def unit_path(s, x, z): b = s.buffer(); r = s.call(s.q(s.q(s.wd) + 0x48), s.wd, b, x & 0xffffffff, z & 0xffffffff); return s.cstr(s.q(b)), r & 0xffffffff
    def load_unit(s, x, z):
        "the state of the unit's flags"
        s.data = s.size = 0
        s.u.mem_write(s.unit + 0x34, struct.pack('<3i', x, 0, z)); s.call(LOAD_UNIT, s.unit); s.call(LOAD_UNIT, s.unit); return s.i(s.unit + 0x18), s.i(s.unit + 0x1c)
    def areas(s): p = s.q(s.unit + 0x10); return [p + 0xd0 * i for i in range(s.i(s.unit + 8))]
    def area_text(s, a):
        b = s.bytes(a, 0xd0); q = struct.unpack('<11Q', b[0x78:]); p = struct.unpack('<3i3I', b[0x20:0x38])
        return ' '.join(['%x' % (x - s.data) if x else '-' for x in q] + [str(x) for x in p[:3]] + ['%08x' % x for x in p[3:]])
