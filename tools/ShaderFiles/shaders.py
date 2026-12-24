# Reads shader files with the code of the TotK 1.2.1 exe itself. Shared by shaderexe.py and shadercases.py.
# Run by the exe: nn::g3d2::ResShaderFile::ResCast, the search for a shading model, all that has to do with keys (defaults, options by name, FindProgramRange, FindProgramIndex),
# ResShaderProgram::UpdateTable and what makes a program ready (0x71000786b0), ResShaderContainerImpl::Initialize, ShaderImpl::Initialize and GetInterfaceSlot; for .sharcb agl::ResBinaryShaderArchive::setUp,
# ShaderProgramArchive::createWithOption, ShaderProgram::forceValidate_, VariationBuffer::getMacroAndValueArray and the searches of all kinds of names; for menus SearchShaderVariationIndexFromTable.
# Stood in for: the graphics driver, and nn::util::BinaryFileHeader and RelocationTable, which are in the console's own library.
# Other values are plain fields, which are read here a second time by the offsets seen in the exe.
import os, sys, struct, hashlib
sys.dont_write_bytecode = True; HERE = os.path.dirname(os.path.abspath(__file__))
for n in 'LinkFiles', 'ModelFiles': sys.path.insert(0, os.path.join(HERE, '..', n))
from links import *
import ppexe as P
from modelexe import relocated
P.HEAP_SIZE = 0x10000000

CAST, CAST_BNSH, SEARCH_MODEL = 0x7100769e78, 0x71022b080c, 0x7100769f94
DEFAULT_STATIC, DEFAULT_DYNAMIC, WRITE_DYNAMIC, UPDATE_KEY, RANGE, INDEX, TABLE, USE = 0x7100078404, 0x71000784cc, 0x7100769760, 0x7100764d70, 0x71007651dc, 0x71000785c8, 0x7100077b74, 0x71000786b0
CONTAINER, IMPL, SLOT, POOL = 0x7100030d28, 0x710247c0e0, 0x7100031014, 0x710075d2e0
AGL_SETUP, AGL_CREATE, AGL_VALUES, AGL_FIND = 0x7100aa20c0, 0x7100aa1598, 0x71021df3d0, 0x7100f8d6f4
AGL_SEARCH = {'uniform': 0x7100e7242c, 'sampler': 0x7100e72a38, 'storage': 0x7100e73398, 'attribute': 0x7100e73948, 'image': 0x7100e73fd8, 'block': 0x7100f19e38}
UPDATE_LOCATIONS, VALIDATE, VARIATION = 0x7100e722f0, 0x7100e73074, 0x7100789ea0
# the driver's functions, by the places that point to them
DRIVER = 0x7104617350, 0x7104617358, 0x7104617368, 0x7104617370, 0x7104617388, 0x7104617098, 0x7104617398, 0x7104617390, 0x71046170a0, 0x7104616ed0, 0x7104616ec8, 0x7104616ed8, 0x7104616ee0
POOL_ADDRESS, BUFFER_ADDRESS, G_DEVICE, G_AGL = 0x71046173d0, 0x7104616f10, 0x710462ef88, 0x710462eed0
CODE = 0x123400000000
PART = 2048
KINDS = 'samplers', 'images', 'uniform blocks', 'storage blocks'
def key(t): return hashlib.sha256(t if isinstance(t, bytes) else t.encode()).digest()[:8]
def hx(b): return key(bytes(b)).hex()

class Shaders(Links):
    LIMIT = 1000000000
    place = 0
    def __init__(s):
        Exe.__init__(s); s.log = []; s.hash = None; one = STUB + 0xf600; s.hook(one, lambda *_: 1); s.hook(POOL, lambda *_: 0); s.hook(STUB + 0xf700, lambda *_: CODE); s.hook(UPDATE_LOCATIONS, lambda *_: 0)
        for a in DRIVER: s.w(s.q(a), one)
        for a in (POOL_ADDRESS, BUFFER_ADDRESS): s.w(s.q(a), STUB + 0xf700)
        d = s.device = s.zero(0x100); s.w(s.q(G_DEVICE), d); s.w(s.q(G_AGL), s.zero(0x100)); s.keep = s.q(s.heap + 0x40); s.parts = [(BASE, len(P.img)), (STUB, 0x20000), (HEAP, s.keep - HEAP)]; s.saved = None; s.moved = []
    def _stub(s, u, a, z, ud):
        n = s.names.get(a) or ''; x = u.reg_read(X[0])
        if 'BinaryFileHeader' in n or 'RelocationTable' in n:
            if 'IsRelocated' in n: r = x in s.moved
            elif 'GetRelocationTable' in n: s.header = x; r = x + s.i(x + 0x18)
            elif 'Relocate' in n:
                h = s.header; size, t = s.i(h + 0x1c), s.i(h + 0x18); data = s.raw(h, t); s.u.mem_write(h, relocated(data, s.raw(x, size - t), h)); s.moved.append(h); r = 0
            elif 'GetFirstBlock' in n: r = x + s.at(x + 0x16, 'H')[0]
            else: r = 0                       # IsEndianReverse
            u.reg_write(X[0], int(r)); return
        return Links._stub(s, u, a, z, ud)
    def raw(s, a, n): return bytes(s.u.mem_read(a, n)) if n else b''
    def at(s, a, f): return struct.unpack('<' + f, s.raw(a, struct.calcsize('<' + f)))
    def b(s, a): return s.raw(a, 1)[0]
    def h(s, a): return s.at(a, 'H')[0]
    def res(s, p): return s.raw(p + 2, s.h(p)).decode('utf-8', 'replace') if p else ''
    def res_names(s, d): return [s.res(s.q(d + 0x20 + 16 * i)) for i in range(s.i(d + 4))] if d else []
    def clean(s): a = min(s.q(s.heap + 0x40), HEAP + P.HEAP_SIZE); s.u.mem_write(s.keep, bytes(max(a - s.keep, 0))); s.w(s.heap + 0x40, s.keep); s.moved = []
    def renew(s):
        for (a, n), b in zip(s.parts, s.saved): s.u.mem_write(a, b)
        s.u.mem_write(s.keep, bytes(HEAP + P.HEAP_SIZE - s.keep)); s.u.mem_write(STACK, bytes(0x200000)); s.moved = []
    def put_file(s, d): a = (s.zero(len(d) + 0x3000 + s.place) + 0xfff & ~0xfff) + s.place; s.u.mem_write(a, d); return a
    def hold_here(s): return s.q(s.heap + 0x40)
    def back(s, a): b = s.q(s.heap + 0x40); s.u.mem_write(a, bytes(b - a)); s.w(s.heap + 0x40, a)
    def string(s, t): b = t.encode(); return s.put(struct.pack('<2Q', s.text(b), len(b)) + b'')
    # ---- BNSH
    def bnsh(s, f): s.call(CAST_BNSH, f); g = f + s.h(f + 0x16); s.call(CONTAINER, g, s.device, 0, 0, 0); return g
    def program(s, g, i, slots):
        """a program of a file: its code, and where the exe finds each name"""
        p = s.q(s.q(g + 0x20) + 0x40 * i + 0x10)
        if not p: return 'none', 0
        assert s.b(p + 1) == 0; o = ['separable %d' % (s.b(p) >> 1 & 1)]; pool = s.q(s.q(g + 0x28) + 8)
        for k in range(6):
            c = s.q(p + 8 + 8 * k)
            if c: n, m, _, _, a, b = s.at(c + 0x18, '6I'); o.append('%d: %d %s %d %s %d %d' % (k, n, hx(s.raw(s.q(c) - CODE + pool, n)), m, hx(s.raw(s.q(c + 8), m)), a, b))
        if slots:
            impl = s.q(p + 0x68); r = s.call(IMPL, impl, s.device, p); assert r == 0; t = s.q(p + 0x78)
            for k in range(6):
                q = s.q(t + 8 * k) if t and s.b(p) & 2 else 0
                for j, off in enumerate((0, 8, 0x10, 0x18, 0x20, 0x50) if q else ()):
                    for n in s.res_names(s.q(q + off)): o.append('%d %d %s %d' % (k, j, n, s.slot(impl, k, j, n)))
                o.append(str(s.slot(impl, k, k, 'uNothing')))
        return ', '.join(o), p
    def slot(s, impl, stage, kind, name): m = s.hold_here(); r = s.call(SLOT, impl, stage, kind, s.text(name)); s.back(m); return struct.unpack('<i', struct.pack('<I', r & 0xffffffff))[0]
    def shader_file(s, d):
        s.clean(); g = s.bnsh(s.put_file(d)); n = s.i(g + 0x1c); return ['shaders %d for %d' % (n, s.h(g + 0x10))] + ['program %d %s' % (i, s.program(g, i, True)[0]) for i in range(n)]
    # ---- .bfsha
    def load(s, d): s.clean(); f = s.put_file(d); s.call(CAST, f); s.archive = s.q(f + 0x20); s.models = [s.q(s.archive + 0x10) + 0x100 * i for i in range(s.h(s.archive + 0x40))]; s.programs = [s.h(m + 0xe8) for m in s.models]
    def head(s):
        a = s.archive; o = ['archive %s path %s models %d' % (s.res(s.q(a)), s.res(s.q(a + 8)), len(s.models))]; h = s.zero(0x40); s.w(h + 0x10, a)
        for n in [s.res(s.q(m)) for m in s.models] + ['nothing', '']:
            for t in (n, n[:-1], n + 'x'): r = s.call(SEARCH_MODEL, h, s.put(struct.pack('<Q', s.text(t)))); o.append('find %s %d' % (t, (r - s.models[0]) // 0x100 if r else -1))
        return o
    def model(s, k):
        m = s.models[k]; q = lambda o: s.q(m + o); b = lambda o: s.b(m + o); c = lambda o: s.at(m + o, 'b')[0]; stages = [c(x) for x in range(0xf9, 0xff)]; count = c(0xff); o = []
        words = b(0xea), b(0xeb); n = s.programs[k]; o.append('model %s default %d programs %d words %d %d stages %d places %s' % (s.res(q(0)), s.i(m + 0xe0), n, *words, count, ' '.join(map(str, stages))))
        options = []
        for kind, first, size in ('static', 8, 0xe4), ('dynamic', 0x18, 0xe6):
            L = []; options.append(L)
            for i in range(s.h(m + size)):
                p = q(first) + 0x28 * i; N = s.res_names(s.q(p + 8)); L.append((p, s.res(s.q(p)), N)); d, off = s.at(p + 0x1a, '2H'); flag, w0 = s.at(p + 0x1e, '2B'); mask, w, sh = s.at(p + 0x20, 'I2B'); v = s.q(p + 0x10)
                o.append('%s %s [%s] values %s default %d block %d branch %d word %d shift %d mask %x' % (kind, L[-1][1], ','.join(N), ' '.join(map(str, s.at(v, '%dI' % s.h(p + 0x18)))) if v else '-', d, off - 1, flag & 1, w, sh, mask))
        L = s.res_names(q(0x30)); o.append('attributes ' + ' '.join('%s:%d' % (L[x], y) for x, y in (s.at(q(0x28) + 2 * i, '2B') for i in range(b(0xec)))))
        N = [s.res_names(q(x)) for x in (0x40, 0x50, 0x60, 0x78)]
        for j in range(4):
            t = s.q(q(0xa0) + 8 * j); o.append('%s %s' % (KINDS[j], ' '.join('%s=%s' % (x, '/'.join(s.res(s.q(t + 8 * (i * count + e))) or '-' for e in range(count))) for i, x in enumerate(N[j]))))
        for j, first in (2, 0x58), (3, 0x70):
            for i in range(len(N[j])):
                p = q(first) + 0x20 * i; size = s.h(p + 0x1a); U = s.res_names(s.q(p + 8)) if j == 2 else []; d = s.q(p + 0x10) if j == 2 else 0
                o.append('block %s type %d size %d [%s] %s' % (N[j][i], s.b(p + 0x19), size, ','.join('%s:%d' % (x, s.h(s.q(p) + 16 * e + 12) - 1) for e, x in enumerate(U)), hx(s.raw(d, size)) if d and size else '-'))
        total = 4 * sum(words); keys = q(0x90); o.append('keys ' + hx(s.raw(keys, total * n)))
        A, B, D = s.zero(0x400), s.zero(0x400), s.zero(0x400); s.call(DEFAULT_STATIC, m, A); s.call(DEFAULT_DYNAMIC, m, D); o.append('defaults %s %s' % (s.raw(A, 4 * words[0]).hex(), s.raw(D, 4 * words[1]).hex())); here = s.hold_here()
        for t in range(300 if n else 0):
            if t % 5 == 0: s.call(DEFAULT_STATIC, m, A); s.call(DEFAULT_DYNAMIC, m, D)
            else: row = keys + total * (t * 7919 % n); s.u.mem_write(A, s.raw(row, 4 * words[0])); s.u.mem_write(D, s.raw(row + 4 * words[0], 4 * words[1]))
            s.u.mem_write(B, s.raw(A, 4 * words[0])); obj = s.zero(0x100); s.w(obj, m); s.w(obj + 0x10, A, B); s.w(obj + 0x58, s.zero(0x200))
            for j in range(t % 7):
                if j == 3: s.call(UPDATE_KEY, obj, s.string('o_nothing'), s.string('1'), m); continue
                if not options[0]: break
                p, name, C = options[0][(t * 31 + j * 17) % len(options[0])]; x = (t + 3 * j) % (len(C) + (t % 3 == 0)) if C else 0; s.call(UPDATE_KEY, obj, s.string(name), s.string(C[x] if x < len(C) else 'nope'), m)
            for j in range(t % 3):
                k = (t + j) % len(options[1]); sel = s.zero(0x20); s.w(sel, obj, D, s.zero(0x200)); s.call(WRITE_DYNAMIC, sel, k, (t * 5 + j) % len(options[1][k][2]))
            first, end, i = s.pick(m, keys, total, words, A, D); o.append('pick %d %s %s %d %d %s %d' % (t, s.raw(A, 4 * words[0]).hex(), hx(s.raw(B, 4 * words[0])), first, end, s.raw(D, 4 * words[1]).hex(), i)); s.back(here)
        return o
    def pick(s, m, keys, total, words, A, D):
        r = s.zero(16); s.call(RANGE, m, r, A); x, y = s.at(r, '2Q'); i = s.call(INDEX, m, r, D) & 0xffffffff; i -= (i >> 31) << 32; x, y = [(v - keys - 4 * words[0]) // total for v in (x, y)]; return x, y, i
    def part(s, k, first):
        """PART programs of a model, as hashes"""
        m = s.models[k]; words = s.b(m + 0xea), s.b(m + 0xeb); total = 4 * sum(words); keys = s.q(m + 0x90); n = s.programs[k]; end = min(n, first + PART); every = 16 if n > PART else 1; count = s.at(m + 0xff, 'b')[0]
        g = s.bnsh(s.q(m + 0xa8)); base = s.q(g + 0x20); here = s.hold_here(); rows, plain, made, code = [], [], [], []; sizes = [count * s.b(m + x) for x in (0xed, 0xee, 0xef, 0xf4)]
        for i in range(first, end) if s.h(g + 0x10) == 1 else (): s.call(USE, s.device, m, i)
        for i in range(first, end):
            row = keys + total * i; rows.append('%d %d %d' % s.pick(m, keys, total, words, row, row + 4 * words[0])); s.back(here)
            p = s.q(m + 0x88) + 0x40 * i; assert s.q(p + 0x28) == m; T = [s.q(p + 8 * j) for j in range(4)]; tables = lambda: ' '.join(','.join(map(str, s.at(t, '%di' % z))) if t and z else '-' for t, z in zip(T, sizes)); assert (s.q(p + 0x20) - base) % 0x40 == 0
            v = (s.q(p + 0x20) - base) // 0x40; plain.append('%d %d %s' % (v, s.i(p + 0x30) & 0xffffffff, tables()))
            if i % every == 0:
                s.u.mem_write(p + 0x34, b'\6\0'); t, q = s.program(g, v, True); s.call(TABLE, p); made.append(tables())
        for i in range(first, min(s.i(g + 0x1c), first + PART) if n > PART else s.i(g + 0x1c)): code.append(s.program(g, i, i % every == 0)[0]); s.back(here)
        s.detail = rows, plain, made, code; return 'programs %d of %d from %d: rows %s, places %s, by name %s, code %s' % (len(rows), n, first, *[hx('\n'.join(x).encode()) for x in s.detail])
    def everything(s, d): s.load(d); return s.head() + [x for k in range(len(s.models)) for x in s.model(k) + [s.part(k, i) for i in range(0, s.programs[k], PART)]]
    # ---- .sharcb
    def agl(s, d):
        s.clean(); f = s.put_file(d); r = s.zero(0x100); s.zero(0x100); m = s.zero(0x88); s.call(AGL_CREATE, m, f, 0, 4, 0); a = f + 0x150 + s.i(f + 0x14); n = s.i(a + 4); p = a + 8; o = ['archive %s shaders %d' % (s.cstr(f + 0x150), n)]; B = {}
        tables = ('block', 0x14, 16), ('storage', 0x20, 16), ('attribute', 0x2c, 12), ('uniform', 0x38, 12), ('sampler', 0x44, 12), ('image', 0x50, 12)
        fake = s.zero(0x200); loc = s.zero(0x20)
        for i in range(n):
            b = p + 16; B[b] = i; stage = s.i(p + 4); j = (0, 1, 2, 3)[stage]; s.u.mem_write(fake, bytes(0x200)); s.w(fake + 0x88 + 16 * j, b); s.word(fake + 0x150, (1, 2, 4, 0x20)[stage]); z = s.i(b + 8); L = []
            for kind, x, stride in tables:
                t = s.q(b + x + 4); N = [s.cstr(s.q(t + stride * e)) for e in range(s.i(b + x))] if t else []; V = [s.i(t + stride * e + 8) for e in range(len(N))]
                found = []
                if i % 8 == 0 or n < 300:
                    for name in N + ['uNothing']: s.w(loc, 0, s.text(name)); s.call(AGL_SEARCH[kind], loc, fake); found.append(s.at(loc, 'i')[0] if kind == 'uniform' else s.at(loc + j, 'b')[0])
                L.append('%s [%s] %s' % (kind, ','.join('%s:%d' % e + (':%d' % s.i(t + 16 * i2 + 12) if stride == 16 else '') for i2, e in enumerate(zip(N, V))), ' '.join(map(str, found))))
            o.append('shader %d stage %d code %x control %s: %s' % (i, stage, s.q(b), hx(s.raw(s.q(b + 0xc), z)), ' '.join(L))); p += s.i(p)
        count = s.i(m + 0x30); o.append('programs %d' % count)
        for i in range(count):
            q = s.q(m + 0x38) + 0x158 * i; v = s.q(q + 8); name = s.cstr(s.q(v)); all_ = s.i(v + 0x18) + 1; macros = s.i(v + 0x28); k = s.call(AGL_FIND, m, s.put(struct.pack('<Q', s.text(name)))) & 0xffffffff; o.append('program %s variations %d found %d' % (name, all_, k)); L = []
            for x in range(all_):
                e = q if x == 0 else s.q(v + 0x20) + 0x158 * (x - 1); A, C = s.zero(0x200), s.zero(0x200); y = s.call(AGL_VALUES, v + 8, x, A, C) & 0xffffffff; T = [s.q(e + w) for w in (0x88, 0x98, 0xa8, 0xb8)]; U = ''
                if x < 8:
                    names = sorted({s.cstr(s.q(s.q(t + 0x3c) + 12 * w)) for t in T if t for w in range(s.i(t + 0x38))}) + ['uNothing']; here = s.hold_here(); s.call(VALIDATE, e)
                    for n in names: s.w(loc, 0, s.text(n)); s.call(AGL_SEARCH['uniform'], loc, e); U += ' %d' % s.at(loc, 'i')[0]
                    s.back(here)
                L.append(' '.join('%s=%s' % (s.cstr(s.q(A + 8 * w)), s.cstr(s.q(C + 8 * w))) for w in range(y)) + ' ' + ' '.join(str(B[t]) if t else '-' for t in T) + U)
            o.append('values ' + (' | '.join(L) if len(L) < 30 else hx('\n'.join(L).encode())))
        return o
    # ---- .bushvt
    def table(s, d):
        s.clean(); f = s.put_file(d); n = s.i(f); a = f + 4; o = ['table %d' % n]
        for i in range(n):
            k, m = s.at(a, '2I'); v = s.at(a + 8, '%dI' % m); r = [s.call(VARIATION, f, k + e, m, s.put(struct.pack('<%dI' % (m + 1), *v[:-1], (v or (0,))[-1] + g, 0))) & 0xffffffff for e, g in ((0, 0), (1, 0), (0, 77))]
            o.append('%x %s: %s' % (k, ' '.join('%x' % x for x in v), ' '.join(str(x - ((x >> 31) << 32)) for x in r))); a += 8 + 4 * m
        return o
