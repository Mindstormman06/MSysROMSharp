# Runs the TotK 1.2.1 exe's typed-parameter code (pp::TypedParam and friends) under Unicorn. Shared by extract.py and
# ppref.py. Nothing here knows a parameter type: the exe registers and creates them, and lists their members itself.
# Needs: pip install unicorn
import math, struct, json, re
from unicorn import *
from unicorn.arm64_const import *

BASE = 0x7100000000
STUB, STACK, HEAP, RET = 0x7200000000, 0x7300000000, 0x7400000000, 0x7500000000
HEAP_SIZE = 0x40000000
X = [UC_ARM64_REG_X0 + i for i in range(29)]
INIT_ARRAY = (0x7104641418, 0x71046561a0)   # DT_INIT_ARRAY, DT_INIT_ARRAYSZ
FACTORY_INSERT = 0x710088505c     # inserts a factory node: +0x20 class-name hash, +0x28 T::create
INIT_DEFAULTS, RESOLVE_PARENT = 0x71008ecf4c, 0x7100894860
WARN = 0x71008b4b34               # sead::PrintFormatter::flush: every "value ignored" path of the loaders formats one message
G_HEAP_MGR, G_TLS_MGR = 0x710462deb0, 0x710462dee0
# TypedParam vtable
V_TYPEINFO, V_LOAD, V_RESOLVE, V_CLASSNAME, V_COMPOSITES, V_EMBEDS, V_PROPS = 8, 0x20, 0x30, 0x60, 0x80, 0x88, 0x90
V_FORMAT_PROPS, V_FORMAT_COMPOSITES, V_GETPROP = 0x98, 0xa0, 0x60
# container kinds by their loadBgyml
STRUCT, LIST, MAP, ENUMMAP, PROPLIST = 0x710229f330, 0x71008ec380, 0x7100a0f5ec, 0x71022a0fc0, 0x710229dce0
# notice / print-formatter code, only reached to log a warning
LOG = [0x7100874bc4, 0x7100874b8c, 0x710074f04c, 0x71008f3558, 0x7100e97e0c, 0x71012583a8, 0x71013f3540, 0x71013f35b4, 0x71008f35cc,
       0x7100c54888, 0x7100874b88, 0x7100874b90, 0x710108bdc4, 0x7100874b84, 0x7100750b3c, WARN]
img = imports = None
SIZE = {'vec2': 8, 'vec3': 12, 'ivec2': 8, 'ivec3': 12, 'rgba': 16, 'u64': 8, 'str': 8, 'bool': 1}   # value types; 4 for all others
CURVES = ['Linear', 'Hermit', 'Step', 'Sin', 'Cos', 'SinPow2', 'Linear2D', 'Hermit2D', 'Step2D', 'NonuniformSpline', 'Hermit2DSmooth', 'Hermit2DSplit']

def load_image(prefix):
    global img, imports
    img = open(prefix + '.bin', 'rb').read(); imports = json.load(open(prefix + '.imports.json'))

def hash64(s):  # sead::Murmur2::calcStringHash64
    m, M, n = 0xc6a4a7935bd1e995, (1 << 64) - 1, len(s); h = (0xa9f63e6017234875 ^ (n * m)) & M
    for i in range(n // 8): k = struct.unpack_from('<Q', s, 8 * i)[0] * m & M; k ^= k >> 47; h = (h ^ (k * m & M)) * m & M
    t = s[n // 8 * 8:]
    if t: h = (h ^ int.from_bytes(t, 'little')) * m & M
    h ^= h >> 47; h = h * m & M; return h ^ h >> 47

code = lambda *w: struct.pack('<%dI' % len(w), *w)
NATIVE = {  # C library calls the exe makes all the time, as machine code (a Python hook per call would be far slower)
    'strcmp': code(0x38401402, 0x38401423, 0x6b03005f, 0x54000041, 0x35ffff82, 0x4b030040, 0xd65f03c0),
    'memcpy': code(0xaa0003e4, 0xb40000a2, 0x38401423, 0x38001483, 0xf1000442, 0x54ffffa1, 0xd65f03c0),
    'memset': code(0xaa0003e4, 0xb4000082, 0x38001481, 0xf1000442, 0x54ffffc1, 0xd65f03c0),
}
# sead::Heap::tryAlloc(this, size, align): a bump allocator, next address at heap+0x40
HEAP_ALLOC = code(0xf9402003, 0x91003c63, 0x927cec63, 0x8b010064, 0xf9002004, 0xaa0303e0, 0xd65f03c0)

STARTUP = {'_ZN2nn2os' + n for n in (   # only startup code of other systems calls these; they return 0
    '13GetSystemTickEv', '22GetSystemTickFrequencyEv', '15AllocateTlsSlotEPNS0_7TlsSlotEPFvmE', '19InitializeSemaphoreEPNS0_13SemaphoreTypeEii',
    '26InitializeReaderWriterLockEPNS0_20ReaderWriterLockTypeE')}

class Exe:
    def __init__(s):
        u = s.u = Uc(UC_ARCH_ARM64, UC_MODE_ARM)
        u.mem_map(BASE, (len(img) + 0xfff) & ~0xfff); u.mem_write(BASE, img)
        u.mem_map(STUB, 0x20000); u.mem_map(STACK, 0x200000); u.mem_map(HEAP, HEAP_SIZE); u.mem_map(RET, 0x1000)
        u.mem_write(STUB, b'\xc0\x03\x5f\xd6' * 0x8000)
        u.reg_write(UC_ARM64_REG_CPACR_EL1, 0x300000); u.reg_write(UC_ARM64_REG_FPCR, 1 << 24)      # AppMain (0x7100e7ac68) has numbers under 2^-126 taken as 0
        native = {}; a = STUB + 0x10000
        for n, c in NATIVE.items(): u.mem_write(a, c); native[n] = a; a += 0x40
        s.halloc, s.callback = STUB + 0x11000, STUB + 0xff00; u.mem_write(s.halloc, HEAP_ALLOC)
        s.names = {}
        for i, (n, offs) in enumerate(sorted(imports.items())):
            a = native.get(n) or STUB + 4 * i; s.names[a] = n
            for o in offs: u.mem_write(BASE + o, struct.pack('<Q', a))
        u.hook_add(UC_HOOK_CODE, s._stub, begin=STUB, end=STUB + 0xffff)
        u.hook_add(UC_HOOK_MEM_INVALID, s._bad)
        s.on = None; s.why = None; s.unknown = set()
        # heap object, heap manager with a current heap, thread manager
        H = s.heap = HEAP + 0x1000
        s.w(H, H + 0x100); s.w(H + 0x40, HEAP + 0x10000)
        for i in range(32): s.w(H + 0x100 + 8 * i, s.halloc if i == 6 else STUB + 0xfffc)
        s.w(H + 0x208, H); s.w(s.q(G_HEAP_MGR), H + 0x200)
        s.tls = H + 0x300; s.w(s.tls + 0x88, H); s.w(s.q(G_TLS_MGR), H + 0x400)
        # functor for the member visitors: calls back into Python and returns 0 (= go on)
        s.functor = H + 0x500; s.w(s.functor, H + 0x520); s.w(H + 0x520, *[s.callback] * 5)
    def _bad(s, u, t, a, z, v, ud): s.why = 'access %x from %x' % (a, u.reg_read(UC_ARM64_REG_PC)); return False
    def _stub(s, u, a, z, ud):
        x = [u.reg_read(X[i]) for i in range(2)]
        if a == s.callback:
            if s.on: s.on(x[1])
            u.reg_write(X[0], 0); return
        n = s.names.get(a); r = 0
        if n is None: return
        if n == '__cxa_guard_acquire': r = int(u.mem_read(x[0], 1)[0] == 0)
        elif n == '__cxa_guard_release': u.mem_write(x[0], b'\1'); return
        elif 'GetTlsValue' in n: r = s.tls
        elif 'VSNPrintf' in n: r = s._vsnprintf()
        elif n == 'strlen': r = len(s.u_bytes(x[0]))
        elif n == 'memcmp': k = u.reg_read(X[2]); p, q = (bytes(u.mem_read(v, k)) for v in x); r = (p > q) - (p < q) & 0xffffffffffffffff
        elif n == 'sqrtf': v = struct.unpack('<f', struct.pack('<I', u.reg_read(UC_ARM64_REG_S0)))[0]; u.reg_write(UC_ARM64_REG_S0, struct.unpack('<I', struct.pack('<f', math.sqrt(v)))[0] if v >= 0 else 0x7fc00000); return
        elif n == 'memmove': k = u.reg_read(X[2]); u.mem_write(x[0], bytes(u.mem_read(x[1], k))); r = x[0]
        elif n == '__cxa_atexit' or 'Mutex' in n: pass
        else: s.unknown.add(n)
        u.reg_write(X[0], r)
    def _vsnprintf(s):
        """nn::util::VSNPrintf(buffer, size, format, va_list), for strings, characters and whole numbers."""
        buf, size, fmt, va = [s.u.reg_read(X[i]) for i in range(4)]; f = s.u_bytes(fmt); out = b''; i = 0
        stack, gr_top, _, gr_offs, _ = struct.unpack('<3Q2i', s.u.mem_read(va, 32))
        while i < len(f):
            if f[i:i + 1] != b'%': out += f[i:i + 1]; i += 1; continue
            if gr_offs < 0: a = gr_top + gr_offs; gr_offs += 8
            else: a = stack; stack += 8
            m = re.match(rb'%(0?\d*)(l*)([sduxc])', f[i:])
            if not m: raise Exception('format %r' % f)
            i += m.end(); c = m[3]; v = s.u_bytes(s.q(a)) if c == b's' else s.q(a) if m[2] else s.i(a) & 0xffffffff
            if c == b'd' and v >> (63 if m[2] else 31): v -= 1 << (64 if m[2] else 32)
            out += (b'%' + m[1] + (b'd' if c == b'u' else c)) % v
        if size: s.u.mem_write(buf, out[:size - 1] + b'\0')
        return len(out)
    def w(s, a, *v): s.u.mem_write(a, struct.pack('<%dQ' % len(v), *v))
    def q(s, a): return struct.unpack('<Q', s.u.mem_read(a, 8))[0]
    def i(s, a): return struct.unpack('<i', s.u.mem_read(a, 4))[0]
    def b(s, a): return s.u.mem_read(a, 1)[0]
    def u_bytes(s, a):
        o = b''
        while b'\0' not in o: o += bytes(s.u.mem_read(a + len(o), 32))
        return o[:o.index(b'\0')]
    def cstr(s, a): return s.u_bytes(a).decode('utf8', 'replace')     # a cut can go through a character; the library reads that the same way
    def alloc(s, n): a = s.q(s.heap + 0x40); s.w(s.heap + 0x40, (a + n + 31) & ~15); return a
    def put(s, data): a = s.alloc(len(data)); s.u.mem_write(a, data); return a
    def call(s, f, *a):
        for i, v in enumerate(a): s.u.reg_write(X[i], v)
        s.u.reg_write(UC_ARM64_REG_SP, STACK + 0x1ff000); s.u.reg_write(UC_ARM64_REG_LR, RET)
        try: s.u.emu_start(f, RET)
        except UcError as e: raise Exception('%s: %s, pc %x' % (e, s.why, s.u.reg_read(UC_ARM64_REG_PC)))
        return s.u.reg_read(X[0])
    def vcall(s, o, slot, *a): return s.call(s.q(s.q(o) + slot), o, *a)
    def members(s, o, slot):
        """The exe's own member visitor. Each: name, type info, presence byte, index, owner, object, static info, embed slot, + accessor copy."""
        got = []
        def on(p):
            g = struct.unpack('<8Q', s.u.mem_read(p, 64))
            got.append(g + (struct.unpack('<4Q', s.u.mem_read(g[5], 32)) if slot == V_PROPS else None,))  # accessors live on the stack
        s.on = on; s.vcall(o, slot, s.functor); s.on = None; return got
    def getters(s, o, slot):
        """What each member's getter returns: (name, address of the value or object)."""
        got = []
        def on(p):
            k, v = struct.unpack('<QQ', s.u.mem_read(p, 16)); got.append((k, s.q(v + 8) if slot == V_FORMAT_PROPS else v))
        s.on = on
        s.vcall(o, slot, s.functor); s.on = None; return got
    def curve(s, a):
        """sead::hostio::Curve: type name, MaxX, data (floats as their bits)."""
        ty, mx, n, _, d = struct.unpack('<iIIIQ', s.u.mem_read(a + 8, 24)); return CURVES[ty] if 0 <= ty < 12 else str(ty), mx, struct.unpack('<%dI' % n, s.u.mem_read(d, 4 * n))
    def register(s):
        """Runs all startup code (.init_array), as the loader does before main; returns {class-name hash: T::create} of pp::TypedParamFactory."""
        fac = {}
        def on(u, a, z, ud): n = u.reg_read(X[1]); fac[s.q(n + 0x20)] = s.q(n + 0x28)
        h = s.u.hook_add(UC_HOOK_CODE, on, begin=FACTORY_INSERT, end=FACTORY_INSERT)
        for p in range(*INIT_ARRAY, 8): s.call(struct.unpack_from('<Q', img, p - BASE)[0])
        s.u.hook_del(h); assert s.unknown <= STARTUP, s.unknown; s.unknown = set(); return fac

class Remapped(dict): """A 0xC4 dictionary: sorted entries plus the order to walk them in. order: positions in the sorted keys."""
class Mono(list): """A 0xC8 array: one type for all elements."""
class Hashed(dict): """A 0x20 dictionary: 4-byte keys that are not strings."""

def byml(root, big=False):
    """BYML from dict/list/str/bool/None, (type, u32), (type, 8 bytes) and the classes above. Returns (bytes, root type, root offset)."""
    keys, strs, out = set(), set(), bytearray(16); end = 'big' if big else 'little'; u32 = lambda *v: struct.pack('<>'[big] + '%dI' % len(v), *v); hdr = lambda t, n: bytes([t]) + n.to_bytes(3, end)
    def scan(v):
        if isinstance(v, dict): [(isinstance(v, Hashed) or keys.add(k), scan(x)) for k, x in v.items()]
        elif isinstance(v, list): [scan(x) for x in v]
        elif isinstance(v, str): strs.add(v)
    scan(root); K, S = [sorted(t, key=str.encode) for t in (keys, strs)]
    def table(L):
        if not L: return 0
        o, p, offs, d = len(out), 4 + 4 * (len(L) + 1), [], b''
        for x in L: offs.append(p + len(d)); d += x.encode() + b'\0'
        out.extend(hdr(0xc2, len(L)) + u32(*offs, p + len(d)) + d); pad(); return o
    def pad(n=4):
        while len(out) % n: out.append(0)
    ko, so = table(K), table(S)
    def node(v):
        if isinstance(v, Hashed):
            e = [(k.encode().ljust(4, b'_')[:4], *node(v[k])) for k in sorted(v)]; o = len(out); out.extend(hdr(0x20, len(e)) + b''.join(k + u32(x) for k, t, x in e) + bytes(t for _, t, _ in e)); pad(); return 0x20, o
        if isinstance(v, dict):
            e = [(K.index(k), *node(v[k])) for k in sorted(v, key=str.encode)]; o = len(out); t0 = 0xc4 if isinstance(v, Remapped) else 0xc1
            out.extend(hdr(t0, len(e)) + b''.join(k.to_bytes(3, end) + bytes([t]) + u32(x) for k, t, x in e))
            if t0 == 0xc4: out.extend(bytes(v.order)); pad()
            return t0, o
        if isinstance(v, list):
            e = [node(x) for x in v]; o = len(out)
            if isinstance(v, Mono): out.extend(hdr(0xc8, len(e)) + bytes([e[0][0], 0, 0, 0]) + b''.join(u32(x) for _, x in e)); return 0xc8, o
            out.extend(hdr(0xc0, len(e)) + bytes(t for t, _ in e)); pad()
            out.extend(b''.join(u32(x) for _, x in e)); return 0xc0, o
        if isinstance(v, str): return 0xa0, S.index(v)
        if isinstance(v, bool): return 0xd0, int(v)
        if v is None: return 0xff, 0
        if isinstance(v[1], bytes): pad(8); out.extend(v[1][::-1] if big else v[1]); return v[0], len(out) - 8
        return v
    t, o = node(root); out[:16] = (b'BY' if big else b'YB') + (7).to_bytes(2, end) + u32(ko, so, o); return bytes(out), t, o
