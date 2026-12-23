# The Havok part of the TotK 1.2.1 exe, running in an emulator: its own list of types, and its loading of a file in place.
# The other scripts here build on it. Needs: pip install unicorn
import sys, os, struct
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
from ppexe import *

LOAD, TO_VAR = 0x7100d744ec, 0x7100d74510                    # hkSerialize::Load: constructor, toVarInplace
VTABLE_INIT, AFTER_INIT = 0x71000ab570, 0x71000ab670         # hkReflect::Detail::VtableInitializer::init, AfterInitializer::init
SET_TEXT = 0x71000e51d4                                      # hkLog::Message::setText
MALLOC, BASE_SYSTEM, BASE_SYSTEM_INIT = 0x71010c54b0, 0x71011fdf44, 0x71011fe310
TYPE_REGISTRY, ALL_TYPES, DATA_CACHE, TYPE_HASH = 0x71046189c8, 0x71000c0c20, 0x7104618978, 0x71000b9258
DATA = 0x7600000000                                          # files are put here

def vle(v):
    "hkSerialize's packed numbers, as readUintVle64 (0x710010e884) reads them"
    if v < 0x80: return bytes([v])
    if v < 0x4000: return bytes([0x80 | v >> 8, v & 255])
    if v < 0x200000: return bytes([0xc0 | v >> 16, v >> 8 & 255, v & 255])
    if v < 1 << 27: return bytes([0xe0 | v >> 24]) + v.to_bytes(4, 'big')[1:]
    return b'\xf9' + v.to_bytes(8, 'big')

class Havok(Exe):
    def __init__(s):
        super().__init__(); u = s.u; u.reg_write(UC_ARM64_REG_TPIDR_EL0, s.alloc(0x100)); s.log = []
        # Havok's allocator (its size is behind a pointer) and malloc: both take from the heap of the rig
        take, none = STUB + 0x12000, STUB + 0x12100; heap = struct.pack('<Q', s.heap)
        u.mem_write(take, code(0xb9400021, 0x580000e9, 0xf9402120, 0x91003c00, 0x927cec00, 0x8b01000a, 0xf900212a, 0xd65f03c0) + heap)
        u.mem_write(none, code(0xd65f03c0))
        u.mem_write(MALLOC, code(0x58000109, 0xf940212a, 0x91003d4a, 0x927ced4a, 0x8b00014b, 0xf900212b, 0xaa0a03e0, 0xd65f03c0) + heap)
        s.register(); r = s.put(bytes(0x80)); s.call(BASE_SYSTEM, r, 0); s.w(r, take, none, none); s.call(BASE_SYSTEM_INIT, r)
        u.hook_add(UC_HOOK_CODE, s._log, begin=SET_TEXT, end=SET_TEXT)
        s.mapped = 0; s.room(1 << 25)

    def _log(s, u, a, z, d):
        "the text of a message is only noted down; putting in its arguments needs parts of the game that are not running here"
        s.log.append(s.cstr(u.reg_read(X[1]))); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
    def room(s, n):
        n = n + 0x1fffff & ~0xfffff
        if n > s.mapped: s.u.mem_map(DATA + s.mapped, n - s.mapped); s.mapped = n
    def load(s, d, wanted=0):
        "hkSerialize::Load::toVarInplace: address, type (0 if it is not loaded)"
        s.room(len(d) + 64); s.u.mem_write(DATA, d + bytes(64)); l = s.put(bytes(0x40)); v = s.put(bytes(0x20)); s.call(LOAD, l)
        s.u.reg_write(UC_ARM64_REG_X8, v); s.call(TO_VAR, l, DATA, len(d), wanted); return struct.unpack('<2Q', s.u.mem_read(v, 16))
    # hkReflect::Type: a word of flags, the parent, and one word for every flag that is set
    def opt(s, t, bit):
        f = s.q(t) & 0xffffffff; return s.q(t + 16 + 8 * bin(f & bit - 1).count('1')) if f & bit else None
    def types(s):
        "every type that the exe registers, and all that they refer to: {address: dict}"
        a = s.put(struct.pack('<Q2I', 0, 0, 0x80000000)); s.call(ALL_TYPES, s.q(s.q(TYPE_REGISTRY)), a)
        roots = list(struct.unpack('<%dQ' % s.i(a + 8), s.u.mem_read(s.q(a), 8 * s.i(a + 8)))); T = {}; todo = roots[::-1]
        while todo:
            t = todo.pop()
            if not t or t in T: continue
            d = T[t] = dict(opts=s.q(t) & 0xffffffff, parent=s.q(t + 8), format=s.opt(t, 1), sub=s.opt(t, 2), size=s.opt(t, 0x100000), flags=s.opt(t, 0x200000), fields=[], registered=t in roots)
            n = s.opt(t, 8); d['name'] = s.cstr(n) if n else None
            p = s.opt(t, 0x8000); d['template'] = [(s.cstr(s.q(p + 0x18 + 16 * i)), s.q(p + 0x10 + 16 * i)) for i in range(s.q(p + 8) & 0xffff)] if p else None
            p = s.opt(t, 0x800000)
            if p:
                c = struct.unpack('<2h', s.u.mem_read(p, 4))
                for i in range(c[0] + c[1] if 0 < c[1] < 1000 else max(c[0], 0)):
                    f = s.q(p + 8 + 8 * i); o = s.opt(f, 0x20000); n = s.opt(f, 0x10000)
                    if o is not None: d['fields'].append((s.cstr(n) if n else '', o & 0xffff, o >> 16, s.q(f + 8)))
            todo += [x[3] for x in d['fields']] + [d['parent'], d['sub']] + [v for k, v in d['template'] or [] if k[0] == 't']
        c = s.q(s.q(DATA_CACHE)) + 0x58
        for t, d in T.items(): d['hash'] = s.call(TYPE_HASH, c, t) & 0xffffffff
        for t, d in T.items():
            # what a type does not say itself, its parents do
            a = t
            while T[a]['name'] is None: a = T[a]['parent']
            d['full'] = T[a]['name']; a = t; d['args'] = []
            while a:      # hkReflect::Type::compareName (0x71000aa520)
                if T[a]['template'] is not None: d['args'] = T[a]['template']; break
                if T[a]['opts'] & 9: break
                a = T[a]['parent']
            for k in ('format', 'sub', 'size', 'flags'):
                a = t
                while a and T[a][k] is None: a = T[a]['parent']
                d[k + '_'] = T[a][k] if a else None
        return T
    def file(s, T, data, items, patches=None):
        "a file made up of data, items (type, kind, offset, count) and patches (type, [offsets])"
        order = []
        def add(x):
            if x and x not in order:
                order.append(x)
                for k, v in T[x]['args']:
                    if k[0] == 't': add(v)
        for x in [i[0] for i in items] + [p[0] for p in patches or []]: add(x)
        num = {x: i + 1 for i, x in enumerate(order)}; names = {}; st = lambda x: names.setdefault(x, len(names)); ids = vle(len(order) + 1)
        for x in order:
            ids += vle(st(T[x]['full'])) + vle(len(T[x]['args']))
            for k, v in T[x]['args']: ids += vle(st(k)) + vle(num.get(v, 0) if k[0] == 't' else v)
        pad = lambda b, c=b'\0': b + c * (-len(b) % 4)
        hashes = vle(len(order)) + b''.join(vle(num[x]) + struct.pack('<I', T[x]['hash']) for x in order)
        types = section('TPTR', bytes(8 * len(order) + 8)) + section('TST1', pad(b''.join(x.encode() + b'\0' for x in names), b'\xff')) + section('TNA1', pad(ids)) + section('THSH', pad(hashes)) + section('TPAD', b'')
        index = section('ITEM', bytes(12) + b''.join(struct.pack('<3I', k << 28 | num[t], o, c) for t, k, o, c in items))
        if patches is not None: index += section('PTCH', b''.join(struct.pack('<%dI' % (len(l) + 2), num[t], len(l), *l) for t, l in patches))
        return section('TAG0', section('SDKV', b'20220100') + section('DATA', data) + section('TYPE', types, 0) + section('INDX', index, 0), 0)

def section(name, data, leaf=1): return struct.pack('>I', leaf << 30 | len(data) + 8) + name.encode() + data
