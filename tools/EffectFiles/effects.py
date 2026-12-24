# Reads the particle effects (Effect/*.esetb.byml) with the code of the TotK 1.2.1 exe itself. Shared by effectexe.py and effectcases.py.
# Run by the exe: nn::vfx2::Resource::Verify and Trace with all behind them (emitter sets, emitters with UpdateParams and ShaderFlag, shapes, shader lists), IsNeedFade,
# the values of curves, and EsetbResource::getTextureNameByGuid.
# Stood in for: the graphics chip (memory for it is plain memory; samplers, shaders, vertex states and render states are not made), models (what is asked for is written down), and
# the look at the first eight bytes of a file, which is in the console's own library.
import os, sys, struct, hashlib
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'LinkFiles'))
from links import *
import ppexe as P
P.HEAP_SIZE = 0x18000000

CONSTRUCT, VERIFY, TRACE, NEEDS_FADE, HAS_CHILD = 0x710001c39c, 0x710001c660, 0x710001cccc, 0x7100d0d440, 0x710001f494
KEYS8, CURVE, PRIMITIVE, TEXTURE_NAME = 0x7100016120, 0x7100016250, 0x710001feac, 0x71009d32e0
NOTHING = (0x710000ab78, 0x710000ab94, 0x710002f534, 0x710002f768, 0x7100030658, 0x7100071ab0, 0x710074bed8, 0x710074bedc, 0x710074e8e0, 0x7100769790, 0x7100769798, 0x71021ff000, 0x710075d3e4)
ALIGNMENT, SIZE_OF_STATE, MAP, BUFFER, SHADERS, COMPUTE = (0x710002f63c, 0x710002f650), 0x7100769928, 0x710093f32c, 0x710001fc2c, 0x710001eb10, 0x710001f7e4
CAST_MODEL, CAST_SHADERS, MODEL = 0x710075ceb4, 0x71022b080c, 0x7100020444
FIELDS = [('FRND', 0xd4, [0x3c]), ('FRN1', 0xa8, [0x10]), ('FMAG', 0xb4, [0x14]), ('FSPN', 0x13c, [0xc, 0xa4]), ('FCOL', 0x14, []), ('FCOV', 0xac, [0x14]), ('FPAD', 0xa8, [0x10]), ('FCLN', 0x24, []), ('FGWD', 0, []), ('FCSF', 0x44, [])]       # in the order of the exe, with their curves
TIMES = 0.0, 0.13, 0.47, 0.81, 1.0
PLUGIN_SIZE = {1: 0x1c, 2: 0x28, 3: 0x60, 4: 0x4c}
def key(t): return hashlib.sha256(t if isinstance(t, bytes) else t.encode()).digest()[:8]
def hx(b): return key(bytes(b)).hex()

class Effects(Links):
    LIMIT = 1000000000
    def __init__(s):
        Exe.__init__(s); s.log = []; s.hash = None; s.first = s.q(s.heap + 0x40)
        for a in NOTHING: s.hook(a, lambda *_: 0)
        for a in ALIGNMENT: s.hook(a, lambda *_: 0x100)
        s.hook(SIZE_OF_STATE, lambda *_: 0x40)
        def buffer(o, device, pool, align, flags, size): s.size[o] = size; return 1
        s.said = []
        for a in (0x7100016440, 0x7100016470, 0x71000164b0): s.hook(a, lambda t, *_: s.said.append(s.cstr(t)) or 0)
        s.hook(BUFFER, buffer); s.hook(MAP, lambda b, *_: s.zero(max([v for k, v in s.size.items() if 0 <= b - k < 0x20] + [0x1000]) + 0x1000))
        s.hook(SHADERS, lambda o, *_: s.u.mem_write(o + 0x39, b'\1') or 1); s.hook(COMPUTE, lambda o, *_: s.u.mem_write(o + 0x39, b'\1') or 1)
        s.hook(CAST_MODEL, lambda p, *_: s.models.append(p) or p); s.hook(CAST_SHADERS, lambda p, *_: s.shaders.append(p) or p)
        s.hook(MODEL, lambda o, m, t, *_: s.ids.append((m, t)) or 1)
        s.allocator = s.zero(0x40); vt = s.zero(0x80); s.w(s.allocator, vt); s.w(vt + 0x10, STUB + 0xf800); s.w(vt + 0x18, STUB + 0xf900)
        s.hook(STUB + 0xf800, lambda o, n, align, *_: s.aligned(n, max(align, 16)))
        s.hook(STUB + 0xf900, lambda *_: 0)
        s.samplers = s.zero(0x40); vt = s.zero(0x80); s.w(s.samplers, vt); s.w(vt + 0x20, STUB + 0xfa00); s.hook(STUB + 0xfa00, lambda *_: 0)
        s.keep = s.q(s.heap + 0x40); s.parts = [(BASE, len(P.img)), (STUB, 0x20000), (HEAP, s.keep - HEAP)]; s.saved = None
    def _stub(s, u, a, z, ud):
        n = s.names.get(a) or ''
        if 'IsSignatureValid' in n: x = u.reg_read(X[0]), u.reg_read(X[1]); u.reg_write(X[0], int(s.q(x[0]) == x[1])); return
        if 'IsAlignmentValid' in n: u.reg_write(X[0], 1); return
        if 'MutexType' in n: u.reg_write(X[0], 0); return
        if n == 'fmodf':
            f = lambda r: struct.unpack('<f', struct.pack('<I', u.reg_read(r) & 0xffffffff))[0]; p, q = f(UC_ARM64_REG_S0), f(UC_ARM64_REG_S1)
            u.reg_write(UC_ARM64_REG_S0, bits(math.fmod(p, q) if q and abs(p) != math.inf and p == p and q == q else math.nan)); return
        return Links._stub(s, u, a, z, ud)
    def aligned(s, n, align):
        if not 0 <= n < 0x8000000: raise Exception('access to too much memory')
        a = s.zero(n + align); return a + align - 1 & -align
    def raw(s, a, n): return bytes(s.u.mem_read(a, n))
    def at(s, a, f): return struct.unpack('<' + f, s.raw(a, struct.calcsize('<' + f)))
    def clean(s): a = min(s.q(s.heap + 0x40), HEAP + P.HEAP_SIZE); s.u.mem_write(s.keep, bytes(max(a - s.keep, 0))); s.w(s.heap + 0x40, s.keep)
    def renew(s):
        """back to the start, whatever the exe has written to"""
        for (a, n), b in zip(s.parts, s.saved): s.u.mem_write(a, b)
        s.u.mem_write(s.keep, bytes(HEAP + P.HEAP_SIZE - s.keep)); s.u.mem_write(STACK, bytes(0x200000))
    # ---- a file
    def load(s, d, particles):
        """d: the whole file, particles: where the particles are in it. Puts the resource into s.r. False: the exe refuses."""
        s.clean(); s.size = {}; s.models = []; s.shaders = []; s.ids = []; a = s.aligned(len(d) + 0x2000, 0x1000); s.pad = (0x1000 - particles % 0x1000) % 0x1000; s.file = a + s.pad; s.u.mem_write(s.file, d); s.data = d; s.p = s.file + particles
        r = s.r = s.zero(0x600); s.call(CONSTRUCT, r); s.w(r + 0x420, s.zero(0x100)); s.w(r + 0x388, s.allocator); s.w(r + 0x440, s.p); s.w(r + 0x4b8, s.zero(0x4100)); s.w(r + 0x4b0, s.samplers)
        s.u.mem_write(r + 0x570, b'\1\1')          # do not make the shaders of the emitters
        return bool(s.call(VERIFY, r, s.p) & 1 and s.call(TRACE, r, s.p + s.at(s.p + 0x16, 'H')[0], 1, 0) & 1)
    # ---- what became of it
    def floats(s, a, n): return ' '.join('%08x' % (0x7fc00000 if i & 0x7fffffff > 0x7f800000 else i) for i in s.at(a, '%dI' % n))
    def keys8(s, a, n, how, times):
        o = []
        for t in times:
            v = s.zero(16); s.word(v, 1, 2, 3); e = s.zero(16); s.call(KEYS8, v, e, a, n, how, floats=[bits(t)]); o.append(s.floats(v, 3) + ' %d' % s.b(e))
        return ' / '.join(o)
    def b(s, a): return s.raw(a, 1)[0]
    def lines(s):
        s.blocks = {'shape': [], 'trimming': []}; s.find(s.p + s.at(s.p + 0x16, 'H')[0]); r = s.r; out = []; n = s.i(r + 0x558); sets = s.q(r + 0x430)
        for i in range(n):
            e = sets + 0x28 * i; d, all_, _, path = s.at(e, '4Q'); count = s.at(e + 0x20, 'H')[0]
            out.append('set %s endless %d fade %d children %d emitters %d path %s' % (s.cstr(d + 0x10), s.b(e + 0x25), s.call(NEEDS_FADE, r, i) & 1, s.call(HAS_CHILD, r, i) & 1, count, s.cstr(path) if path else '-'))
            for k in range(count): out += s.emitter(all_ + 0x400 * k, k)
        for name, a, c in ('shape', 0x450, 0x560), ('trimming', 0x460, 0x564):
            for i in range(s.i(r + c) if s.q(r + a) else 0): out.append('%s %s' % (name, s.shape(s.q(r + a) + 0xa0 * i, s.blocks[name][i])))
        for (m, t) in s.ids: m += s.models[-1]; q = s.models[-1] + s.q(m + 8); l = s.at(q, 'H')[0]; out.append('model %x %s %d %d' % (s.q(t), s.raw(q + 2, l).decode(), s.b(t + 0x14), s.b(t + 0x15)) if t else 'model without id')
        out.append('shaders ' + ' '.join('%d:%s' % (s.i(p + 0x1c), hx(s.was(p, s.i(p + 0x1c)))) for p in s.shaders if s.valid(p)))
        for a in 0x3c0, 0x3c8, 0x400, 0x408:
            p = s.q(r + a); out.append('list ' + ('none' if not p else '%d of %d: %s' % (*s.at(p, '2i'), hx(s.raw(p + 8, s.i(p) * s.i(p + 4))))))
        return out
    def find(s, a, child=False):
        """the blocks of the shapes: the last list of each kind, from its first shape on"""
        while 1:
            k = s.raw(a, 4); c, n = s.at(a + 8, '2I')
            if child and k in (b'PRIM', b'TRIM'): s.blocks['shape' if k == b'PRIM' else 'trimming'].append(a)
            if not child and c != 0xffffffff and k in (b'PRMA', b'TRMA'): s.blocks['shape' if k == b'PRMA' else 'trimming'] = []; s.find(a + c, True)
            if n in (0, 0xffffffff): return
            a += n
    def was(s, a, n):
        """bytes of the file before the exe changed something"""
        a -= s.file; return s.data[a:a + n] if 0 <= a <= len(s.data) - n else s.raw(a + s.file, n)
    def valid(s, p): return p and s.raw(p, 4) == b'BNSH'
    def shape(s, p, block):
        n, m, stride = s.i(p + 0x94), s.i(p + 0x98), s.q(p + 0x48); index = s.q(p + 0x40)
        # once more, into memory for the graphics chip
        b = s.zero(0x200); size = s.q(p + 0x78) + s.q(p + 0x80); s.w(b + 0x168, 0x100); s.w(b + 0x170, size + 0x100); to = s.zero(size + 0x100); s.w(b + 0x1a0, to); o = s.zero(0xa0); assert s.call(PRIMITIVE, o, b, block) & 1
        return '%x %d vertices %s %d indices %s offsets %s' % (s.q(p + 0x88), n, hx(s.raw(to, stride * n)), m, hx(s.raw(index, 4 * m)), ' '.join('%x' % v for v in s.at(p + 0x48, '6Q')))
    def emitter(s, e, k):
        d = s.q(e); o = ['emitter %d %s child %d number %d children %d life %d rate %s data %s' % (k, s.cstr(d + 0x10), s.b(e + 0xbf), s.at(e + 0xba, 'H')[0], sum(1 for i in range(16) if s.q(e + 0x270 + 8 * i)), s.i(e + 0xc0), s.floats(e + 0xc4, 1), hx(s.raw(d, 0x1080)))]
        g, t = s.q(e + 0x268), s.q(e + 8); o[0] += ' shape %s trimming %s' % ('%x' % s.q(g + 0x88) if g else '-', '%x' % s.q(t + 0x88) if t else '-')
        c = s.b(e + 0xb6); o.append('plugin ' + ('%d %s' % (c, hx(s.raw(s.q(e + 0x128), PLUGIN_SIZE[c]))) if c else 'none'))
        fields = []
        for i, (n, size, sets) in enumerate(FIELDS):
            f = s.q(e + 0x2f8 + 8 * i)
            if f: fields.append('%s %s' % (n, hx(s.was(f, size)))); [fields.append(' of life ' + s.keys8(f + c + 0x18, s.i(f + c + 0xc), s.i(f + c + 0x14), TIMES)) for c in sets if 0 <= s.i(f + c + 0xc) <= 8]
        o += fields or ['no fields']
        for i in range(14):
            a = s.q(e + 0x348 + 8 * i)
            if a: n = s.i(a + 4); last = s.at(a + 12 + 16 * (n - 1) + 12, 'f')[0] if n > 0 else 0; o.append('curve %d %s %s' % (i, hx(s.was(a, 12 + 16 * n)), s.curve(a, (0.0, last * .3, last * .61, last, last * 1.7))))
        for i in range(10): c, t = s.i(d + 0x80 + 4 * i), 0x690 + 0x80 * i if i < 4 else 0x8d0 + 0x80 * (i - 4); o.append('table %d %s' % (i, s.keys8(d + t, c, s.b(d + 0xe40 + i) if i < 5 else 0, TIMES))) if 1 < c <= 8 else 0
        return o
    def curve(s, a, times):
        o = []
        for t in times: v = s.zero(16); s.word(v, 1, 2, 3); e = s.zero(16); s.call(CURVE, v, e, a, floats=[bits(struct.unpack('<f', struct.pack('<f', t))[0])]); o.append(s.floats(v, 3) + ' %d' % s.b(e))
        return ' / '.join(o)
    def texture(s, i):
        """the name of a texture"""
        o = s.zero(0x200); s.w(o + 0xf0, s.file); s.word(o + 0xf8, struct.unpack('<I', s.raw(s.file + 12, 4))[0]); s.u.mem_write(o + 0xfc, s.raw(s.file + s.i(s.file + 12), 1)); n = s.zero(16)
        return s.cstr(s.q(n)) if s.call(TEXTURE_NAME, n, o, i) & 1 and s.q(n) else None
