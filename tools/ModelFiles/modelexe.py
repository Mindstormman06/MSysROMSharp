# Reads the game's model files (.bfres) with the code of the TotK 1.2.1 exe itself, and writes down what it makes of them, as text.
#
#   python modelexe.py <image prefix> <dump> --text <part of a path>     what the exe reads in the first file that fits
#   python modelexe.py <image prefix> <dump> <reference file>            a hash of the text of every file
#   python modelexe.py <image prefix> --cases <case file>                files made up here, with a hash of the text of each
#   python modelexe.py <image prefix> --cases --text <number>
#
# <dump>: written by "MSysROMSharp.Verify --model-dump <romfs> <dump>".
# Run by the exe: loading (engine::resource::ModelResource), the external strings, where the buffers are, samplers, the search for names, shader
# options, shader parameters, and all values of animations. The other values are plain fields, which the exe reads in the middle of large functions:
# they are read here a second time, by the offsets seen there.
import sys, os, struct, hashlib, multiprocessing, time, gzip, random, mmap
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import numpy as np
import ppexe as P
from ppexe import *

INIT, POST, SETUP, STRINGS_RELOCATE, RESCAST = 0x710075ba6c, 0x7100d97b5c, 0x710075cef0, 0x710075c474, 0x710075ceb4
FIND, FIND_FILE, OPTIONS, CONVERT, SIZE_OF, SAMPLER, FORMAT = 0x7101258738, 0x7100d98474, 0x7100764814, 0x710007207c, 0x710075ad90, 0x7100030af4, 0x71000306cc
BONE_INIT, BONE, PARAMS, PATTERN, VISIBLE, KIND = 0x7100c01a40, 0x7100c019b8, 0x7100072b44, 0x7100072d20, 0x7100072e2c, 0x71007600d4
VIS_CLEAR, VIS, CAMERA, TRACK, FLOAT, INT = 0x710007f008, 0x710007f338, 0x7100f28434, 0x7102461f2c, 0x7100073d90, 0x71009b774c
# what is not run: the graphics library, the loading of further files
BUFFER, POOL, CREATE, LOAD, EXTERNAL = 0x7100fe0d7c, 0x710075d2e0, 0x710075c140, 0x710076f8f0, 0x710075c01c
NOTHING = [0x7100fcd780, 0x7100763a70, 0x7100071ad0, 0x7100071ab0, 0x7100071af0, 0x7100030f18, 0x710075d174, 0x71007f91e0, 0x71006ec2e0]
SDK = {'_ZN2nn4util' + n for n in ('11ReferSymbolEPKv', '15RelocationTable8RelocateEv', '16BinaryFileHeader18GetRelocationTableEv')} | {'_ZNK2nn4util16BinaryFileHeader' + n for n in ('11IsRelocatedEv', '15IsEndianReverseEv')}
NVN, G_DEVICE, G_GRAPHICS, G_FILES = 0x7104617720, 0x710462ef90, 0x710462f3a0, 0x710462f758
f32 = lambda x: struct.unpack('<f', struct.pack('<f', x))[0]
bits = lambda x: struct.unpack('<I', struct.pack('<f', x))[0]
frame = lambda j, n: (j * 37 + 11) % (4 * n + 8) / 4 - 1

def relocated(d, table, base):
    """What nn::util::RelocationTable::Relocate does, which is not in the exe but in the SDK next to it: pointers get the address of the file."""
    n = struct.unpack_from('<I', table, 8)[0]; assert table[:4] == b'_RLT'; first = 0x10 + 0x18 * n; count = max(sum(struct.unpack_from('<2I', table, 0x20 + 0x18 * i)) for i in range(n)); assert not any(struct.unpack_from('<Q', table, 0x10 + 0x18 * i)[0] for i in range(n))
    e = np.frombuffer(table, np.dtype([('at', '<u4'), ('structs', '<u2'), ('n', 'u1'), ('gap', 'u1')]), count, first); v = np.frombuffer(bytearray(d + bytes(-len(d) % 8)), '<u8')
    e = np.repeat(e, e['structs'] * e['n'].astype(np.int64)); k = np.arange(len(e)); new = np.ones(len(e), bool); new[1:] = e['at'][1:] != e['at'][:-1]; k = k - np.maximum.accumulate(np.where(new, k, 0)); n = e['n'].astype(np.int64)
    at = e['at'].astype(np.int64) + 8 * (k // np.maximum(n, 1) * (n + e['gap']) + k % np.maximum(n, 1)); assert not (at & 7).any(); at >>= 3; v[at] += np.where(v[at] != 0, np.uint64(base), np.uint64(0)); return v.tobytes()[:len(d)]

class Models(P.Exe):
    def __init__(s, strings):
        super().__init__(); s.stubs = {}; s.dicts = {}; s.samplers = {}; s.converted = {}; s.sizes = {}; s.formats = {}; s.end = STUB + 0xf000; r = s.u.reg_read
        for a in NOTHING + [0x71007645d8]: s.stub(a, None)
        def buffer(): s.buffers[r(X[2])] = r(X[3]), r(X[4]), r(X[5]) & 0xffffffff
        def pool(): s.pools[r(X[0])] = s.q(r(X[2]) + 8)
        s.stub(BUFFER, buffer); s.stub(POOL, pool)
        s.stub(CREATE, lambda: s.holder); s.stub(EXTERNAL, lambda: s.strings); s.stub(LOAD, lambda: s.loads.append(s.cstr(s.q(r(X[1])))) or 0)
        # the shading model that options are set in, and what is told of each
        for a in s.calls(OPTIONS): s.stub(a, None)
        def option():
            k, v = s.q(r(X[1])), s.q(r(X[2])); s.options.append((s.text(k - 2), s.text(v - 2) if s.file <= v < s.file + s.size else s.cstr(v)))
        zero = lambda n: s.put(bytes(n))
        s.teller = zero(16); s.w(s.teller, s.teller + 8); s.w(s.teller + 8, s.callback_at(option))
        # NVN: a function for each setting of a sampler
        def nvn(i):
            x = lambda k: r(X[k]) & 0xffffffff; f = lambda k: '%08x' % r(UC_ARM64_REG_S0 + k)
            s.told[i] = [lambda: '', lambda: '%d %d' % (x(1), x(2)), lambda: '%d %d %d' % (x(1), x(2), x(3)), lambda: f(0) + ' ' + f(1), lambda: f(0), lambda: '%d %d' % (x(1), x(2)), lambda: '%d' % ((r(X[1]) - 0x71038027c8) // 16), None, None, lambda: f(0), lambda: '%d' % x(1)][i]()
        for i in (0, 1, 2, 3, 4, 5, 6, 9, 10): s.w(NVN + 8 * i, s.put(struct.pack('<Q', s.callback_at(lambda i=i: nvn(i)))))
        # the globals: a graphics device, the graphics module, a file device that has every file
        graphics = zero(0x100); s.w(s.q(G_DEVICE), zero(0x100)); s.w(s.q(G_GRAPHICS), graphics)
        files, device = zero(0x40), zero(0x60); s.w(s.q(G_FILES), files); s.w(files + 0x18, device); table = zero(0x100); s.w(device, table); s.u.mem_write(device + 0x58, b'\1'); s.w(table + 0xc0, s.callback_at(lambda: 1))
        s.this, s.holder, s.shader, s.material, s.model, s.key = zero(0x700), zero(0x40), zero(0x100), zero(0x200), zero(0x100), zero(0x10)
        for i in range(16): s.w(s.this + 0x80 + 0x50 * i, zero(16), 1)   # the resource's strings, all empty
        s.array = zero(0x28 * 0x400); s.w(s.material + 0x18, s.material + 0x180); s.w(s.shader + 8, s.model); s.w(s.model + 8, s.array)
        s.out, s.cache, s.none, s.found, s.name, s.anim = zero(0x4000), zero(0x10), zero(0x4000), zero(0x10), zero(0x1000), zero(0x100)
        s.bone = s.put(struct.pack('<11I10f', *[0] * 11, 0x801f7001, 2, 3, 4, .5, .25, .125, 6, 7, 8)[:0x58].ljust(0x60, b'\0')); s.u.mem_write(s.bone + 0x4c, struct.pack('<3f', 9, 10, 11))
        s.strings = 0; s.file = s.size = 0
        if strings:
            s.load(*strings); s.strings, s.string_data, s.string_size = s.file, s.d, s.size
        else: s.string_data, s.string_size = b'', 0
        s.top = s.q(s.heap + 0x40)
    def calls(s, a):
        """What a function calls that is not the C library."""
        import capstone; c = capstone.Cs(capstone.CS_ARCH_ARM64, capstone.CS_MODE_ARM); L = []
        for i in c.disasm(P.img[a - BASE:a - BASE + 0x700], a):
            if i.mnemonic == 'bl' and int(i.op_str[1:], 16) < 0x7102b00000: L.append(int(i.op_str[1:], 16))
            if i.mnemonic == 'ret': break
        return sorted(set(L))
    def stub(s, a, f): s.u.mem_write(a, b'\xc0\x03\x5f\xd6'); s.on_stub(a, f)
    def on_stub(s, a, f):
        def hook(u, a, z, ud):
            v = f() if f else 0
            if v is not None: u.reg_write(X[0], v)
        s.u.hook_add(UC_HOOK_CODE, hook, begin=a, end=a)
    def callback_at(s, f): a = s.end; s.end += 4; s.on_stub(a, f); return a
    def _stub(s, u, a, z, ud):
        if s.names.get(a, '').endswith('GetFileSizeEv'): u.reg_write(X[0], s.i(u.reg_read(X[0]) + 0x1c)); return
        super()._stub(u, a, z, ud)

    def load(s, size, parts):
        s.file, s.size, s.buffers, s.pools, s.loads = (s.alloc(size + 0x1000) + 0xfff) & ~0xfff, size, {}, {}, []
        for o, d in parts: s.u.mem_write(s.file + o, relocated(d, parts[1][1], s.file) if o == 0 else d)
        s.w(s.this + 0x28, 0); s.w(s.this + 0x5f8, 1); s.w(s.holder + 0x10, s.file)
        if s.strings:
            assert s.call(INIT, s.this, s.file, size, s.heap) & 1; events = s.loads; s.loads = []; s.call(POST, s.this); s.events, s.attached = events, s.loads
            s.call(SETUP, s.file)
        else: s.call(RESCAST, s.file)
        s.d = bytes(s.u.mem_read(s.file, len(parts[0][1])))
    # fields: a place in the file
    def U(s, o): return struct.unpack_from('<I', s.d, o)[0]
    def I(s, o): return struct.unpack_from('<i', s.d, o)[0]
    def H(s, o): return struct.unpack_from('<H', s.d, o)[0]
    def h(s, o): return struct.unpack_from('<h', s.d, o)[0]
    def Q(s, o): return struct.unpack_from('<Q', s.d, o)[0]
    def at(s, o):
        p = s.Q(o)
        if p == 0: return 0
        assert s.file < p < s.file + s.size, hex(p); return p - s.file
    def X(s, o, n): return ' '.join('%08x' % v for v in struct.unpack_from('<%dI' % n, s.d, o))
    def text(s, p):
        if p == 0: return ''
        d, o = (s.d, p - s.file) if s.file <= p < s.file + s.size else (s.string_data, p - s.strings); assert o >= 0
        return d[o + 2:o + 2 + struct.unpack_from('<H', d, o)[0]].decode()
    def T(s, o): return s.text(s.Q(o))
    def find(s, o, names):
        """1 for each name that the exe finds at its place in a table, else 0."""
        if not names: return []
        d = s.at(o); key = s.d[d + 8:d + 8 + 0x10 * (len(names) + 1)], tuple(names); key = tuple(key[0][i:i + 8] for i in range(0, len(key[0]), 16)), key[1]
        if key not in s.dicts:
            def one(n): b = n.encode(); s.u.mem_write(s.name, b + b'\0'); s.w(s.key, s.name, len(b)); return s.call(FIND, s.file + d, s.key) & 0xffffffff
            s.dicts[key] = [int(one(n) == i) for i, n in enumerate(names)]
        return s.dicts[key]
    def user(s, o, n, say):
        a = s.at(o)
        for b in range(a, a + 0x40 * n, 0x40):
            t, k, p = s.d[b + 0x14], s.I(b + 0x10), s.at(b + 8)
            say(' user data', s.T(b), t, ' '.join(map(str, struct.unpack_from('<%di' % k, s.d, p))) if t == 0 else s.X(p, k) if t == 1 else ' '.join(s.T(p + 8 * i) for i in range(k)) if t == 2 else s.d[p:p + k].hex())
    def curve(s, f, a, t):
        s.u.mem_write(s.cache, b'\0\0\x80\x7f'); s.u.reg_write(UC_ARM64_REG_S0, bits(t)); v = s.call(f, s.file + a, s.cache)
        return s.u.reg_read(UC_ARM64_REG_S0) if f == FLOAT else v & 0xffffffff
    def curves(s, a, n, say):
        for c in range(a, a + 0x30 * n, 0x30):
            fl = s.H(c + 0x10); t = fl >> 4 & 7; b, e = struct.unpack_from('<2f', s.d, c + 0x18); L = []
            for i in range(-28, 37): L.append('%08x' % s.curve(FLOAT if t < 3 else INT, c, f32(b + f32(f32(e - b) * (i * 0.09375)))))
            say('  curve', t, fl >> 8 & 3, fl >> 12 & 3, s.H(c + 0x12), *L)
    def at_frame(s, f, t, *a): s.u.reg_write(UC_ARM64_REG_S0, bits(t)); s.call(f, *a)

    def read(s, size, parts, every):
        s.w(s.heap + 0x40, s.top); s.load(size, parts); L = []; say = lambda *a: L.append(' '.join(map(str, a))); u, d = s.u, s.d; H, h, U, I, T, at, XX = s.H, s.h, s.U, s.I, s.T, s.at, s.X; o_ = s.out
        say('file', T(0x20)); say('events', *s.events or '-'); say('attached', *s.attached or '-')
        a = at(0xb8); n = H(0xec); names = [T(at(0xc0) + 0x20 + 16 * i) for i in range(n)]
        for i, x in enumerate(names):
            p, z = at(a + 16 * i), I(a + 16 * i + 8); u.mem_write(s.name, x.encode() + b'\0'); say('embedded', x, p, z, int(s.call(FIND_FILE, s.file, s.name) == s.file + a + 16 * i))
            if '.recb' not in x: continue
            keys = I(p + 0x40); last = 10.0 if keys == 0 else struct.unpack_from('<f', d, p + 0x4c + 0x28 * (keys - 1) + 4)[0]; z = s.anim
            for k in range(-1, 13):
                u.mem_write(z, bytes(0x100)); s.w(z, s.file + p); s.at_frame(TRACK, f32(f32(last * k) * 0.09375), z); v = ['%08x' % x for x in struct.unpack('<8I', u.mem_read(z + 0x3c, 32))]; say('', k, *v)
        u.mem_write(s.name, b'no such file\0'); say('no such file', -1 if s.call(FIND_FILE, s.file, s.name) == 0 else 0)
        def place(info):
            if s.file + info not in s.buffers: return '-'
            p, o, z = s.buffers[s.file + info]; return '%d %d' % (s.pools[p] - s.file + o, z)
        for m in range(at(0x28), at(0x28) + 0x78 * H(0xdc), 0x78):
            say('model', T(m + 8)); s.user(m + 0x50, H(m + 0x70), say); k = at(m + 0x18); smooth = H(k + 0x3a)
            say(' skeleton', '%x' % U(k + 4), int(d[k + 5] & 0x70 != 0), '|', ' '.join(map(str, struct.unpack_from('<%dh' % (smooth + H(k + 0x3c)), d, at(k + 0x18)))))
            for i in range(smooth): say(' ', XX(at(k + 0x20) + 0x30 * i, 12))
            B = [at(k + 0x10) + 0x58 * i for i in range(H(k + 0x38))]; ok = s.find(k + 8, [T(b) for b in B])
            for b, y in zip(B, ok): say(' ', T(b), H(b + 0x20), *struct.unpack_from('<3h', d, b + 0x22), '%x' % U(b + 0x2c), XX(b + 0x30, 10), y)
            V = at(m + 0x20)
            for v in range(V, V + 0x58 * H(m + 0x68), 0x58):
                say(' vertices', I(v + 0x50), d[v + 0x54]); A = [at(v + 8) + 16 * i for i in range(d[v + 0x4c])]
                for x, y in zip(A, s.find(v + 0x10, [T(x) for x in A])): say(' ', T(x), '%x' % I(x + 8), H(x + 12), d[x + 14], s.parts(I(x + 8)), y)
                for i in range(d[v + 0x4d]): say('  buffer', I(at(v + 0x38) + 16 * i), place(at(v + 0x30) + 16 * i))
            S = [at(m + 0x28) + 0x60 * i for i in range(H(m + 0x6a))]
            for x, y in zip(S, s.find(m + 0x30, [T(x + 8) for x in S])):
                w = struct.unpack_from('<4H', d, x + 0x50); skin = H(x + 0x58); say(' shape', T(x + 8), w[3], w[1], w[2], d[x + 0x5a], '|', ' '.join(map(str, struct.unpack_from('<%dH' % skin, d, at(x + 0x20)))), y); assert at(x + 0x10) == V + 0x58 * w[3]; box = at(x + 0x38)
                for e in range(at(x + 0x18), at(x + 0x18) + 0x38 * d[x + 0x5b], 0x38):
                    c = H(e + 0x34); say('  mesh', I(e + 0x24), 1 << I(e + 0x28), I(e + 0x2c), I(e + 0x30), place(at(e + 0x18)), XX(box + 0x18 * c, 6))
                    for i in range(c): say('  ', I(at(e) + 8 * i), I(at(e) + 8 * i + 4), XX(box + 0x18 * i, 6))
                    box += 0x18 * (c + 1)
                for i in range(max(1, skin)): say('  sphere', XX(at(x + 0x40) + 16 * i, 4))
            M = [at(m + 0x38) + 0xb0 * i for i in range(H(m + 0x6c))]
            for x, y in zip(M, s.find(m + 0x40, [T(x + 8) for x in M])): s.shade(x, y, say)
        for a in range(at(0x58), at(0x58) + 0x50 * H(0xe2), 0x50):
            frames = I(a + 0x40); say('skeletal', T(a + 8), '%x' % U(a + 4), U(a + 4) >> 2 & 1, frames); s.user(a + 0x30, H(a + 0x4e), say)
            own = s.file + at(at(at(0x28) + 0x18) + 0x10) if H(0xdc) else 0
            for j in range(H(a + 0x4c)):
                b = at(a + 0x28) + 0x38 * j; s.call(BONE_INIT, s.file + b, o_, own if j & 1 else 0); s.at_frame(BONE, frame(j, frames), s.file + b, o_)
                v = ['%08x' % w for w in struct.unpack('<12I', u.mem_read(o_, 48))]; say('', T(b), '%x' % int(v[0], 16), *v[1:7], *v[8:])
                if every: s.curves(at(b + 8), d[b + 0x2e], say)
        for a in range(at(0x68), at(0x68) + 0x70 * H(0xe4), 0x70):
            frames = I(a + 0x58); u.mem_write(s.name, T(a + 8).encode() + b'\0'); s.w(s.key, s.name); rest = s.put(bytes(0x200)); s.w(rest, rest + 0x20, 0x100); textures = [T(at(a + 0x38) + 8 * i) for i in range(H(a + 0x6c))]
            u.mem_write(s.found, b'\xff' * 4); ok = s.kind(rest); say('material', T(a + 8), '%x' % U(a + 4), U(a + 4) >> 2 & 1, frames, ok, '|', ' '.join(textures))
            for j in range(H(a + 0x62)):
                b = at(a + 0x28) + 0x40 * j; t = frame(j, frames); say('', T(b)); c = at(b + 0x18); k = at(b + 0x20); n = H(b + 0x38); target = lambda i: U(c + 0x30 * i + 0x14); fixed = lambda i: struct.unpack_from('<2I', d, k + 8 * i)
                u.mem_write(o_, b'\xcd' * (4 * n)); s.at_frame(PARAMS, t, s.file + b, o_, s.none); v = struct.unpack('<%dI' % n, u.mem_read(o_, 4 * n))
                for p in range(at(b + 8), at(b + 8) + 0x18 * H(b + 0x32), 0x18):
                    f, fl, it, z, zn = struct.unpack_from('<5H', d, p + 8); g = lambda r: ''.join(' %d %08x' % (target(i), v[i]) for i in r)
                    say(' ', T(p), '|' + g(range(f, f + it)), '|' + g(range(f + it, f + it + fl)), '|' + ''.join(' %d %08x' % fixed(z + i) for i in range(zn)))
                    if every: s.curves(c + 0x30 * f, it + fl, say)
                s.at_frame(PATTERN, t, s.file + b, o_, s.none); v = iter(struct.unpack('<%di' % n, u.mem_read(o_, 4 * n)))
                for p in range(at(b + 0x10), at(b + 0x10) + 0x10 * H(b + 0x34), 0x10):
                    i = next(v) if H(p + 8) != 0xffff else None; w = struct.unpack('<i', struct.pack('<I', fixed(H(p + 10))[1]))[0] if i is None else max(0, min(i, len(textures) - 1))
                    say('  texture', T(p), i if i is not None else '= %d' % w, textures[w] if 0 <= w < len(textures) else '-')
                if H(b + 0x2e) != 0xffff: s.at_frame(VISIBLE, t, s.file + b, o_); i = s.i(o_); say('  visible', i, int(i != 0))
                else: say('  visible -', '-' if H(b + 0x30) == 0xffff else int(fixed(H(b + 0x30))[1] != 0))
        for a in range(at(0x78), at(0x78) + 0x60 * H(0xe6), 0x60):
            frames, n, c = I(a + 0x50), H(a + 0x58), H(a + 0x5a); say('visibility', T(a + 8), '%x' % U(a + 4), U(a + 4) >> 2 & 1, frames, '|', ' '.join(T(at(a + 0x38) + 8 * i) for i in range(n))); z = s.anim
            for j in range(12):   # an animation object that is bound to all bones
                u.mem_write(z, bytes(0x100)); u.mem_write(z + 0x100 - 0x10, struct.pack('<f', frame(j, frames))); s.w(z + 8, z + 0xf0); s.w(z + 0x48, o_, 0, s.none); s.w(z + 0x68, s.file + a); s.w(z + 0x78, s.file + at(a + 0x28) if c else 0)
                u.mem_write(z + 0x40, b'\0\0\x80\x7f'); u.mem_write(z + 0x64, struct.pack('<H', n)); u.mem_write(z + 0x74, struct.pack('<i', c)); s.call(VIS_CLEAR, z); s.call(VIS, z)
                v = int.from_bytes(u.mem_read(o_, n // 32 * 4 + 4), 'little'); say('', ''.join(str(v >> i & 1) for i in range(n)))
            if every: s.curves(at(a + 0x28), c, say)
        say('shape animations', H(0xe8))
        for a in range(at(0x98), at(0x98) + 0x60 * H(0xea), 0x60):
            say('scene', T(a + 8))
            for b in range(at(a + 0x18), at(a + 0x18) + 0x40 * H(a + 0x5a), 0x40):
                frames = I(b + 0x30); say(' camera', T(b + 8), '%x' % U(b + 4), d[b + 5] & 1, frames)
                for j in range(12): u.mem_write(o_, d[at(b + 0x18):at(b + 0x18) + 0x2c]); s.at_frame(CAMERA, frame(j, frames), s.file + b, o_); say(' ', *['%08x' % x for x in struct.unpack('<11I', u.mem_read(o_, 44))])
                if every: s.curves(at(b + 0x10), d[b + 0x3a], say)
        assert not s.unknown - SDK, s.unknown
        return '\n'.join(L) + '\n'
    def kind(s, rest):
        """The kind of an animation by its name; what is left of the name goes into a string of its own."""
        s.call(KIND, s.key, s.found, rest); k = s.i(s.found); return '-' if k == -1 else '%d %s' % (k, s.cstr(s.q(rest)))
    def parts(s, f):
        if f not in s.formats: n = P.img[0x71041aac00 - BASE:]; s.formats[f] = {2: 1, 9: 2, 10: 1, 11: 4, 14: 4, 18: 2, 20: 1, 21: 4, 23: 2, 24: 3, 25: 4}[f >> 8] if any(struct.unpack_from('<I', n, 8 * i)[0] == f for i in range(56)) else '?'
        return s.formats[f]
    def sampler(s, o):
        k = s.d[o:o + 0x14]
        if k not in s.samplers:
            s.told = {}; s.call(SAMPLER, s.out, s.file + o); s.samplers[k] = ' '.join(s.told.get(i, '-') for i in (1, 2, 3, 4, 5, 6, 9, 10))
        return s.samplers[k]
    def shade(s, x, y, say):
        """A material and its shader."""
        d, H, h, U, I, T, at = s.d, s.H, s.h, s.U, s.I, s.T, s.at; a = at(x + 0x10); r = at(a) if a else 0
        say(' material', T(x + 8), H(x + 0xa0), U(x + 4) & 1, T(r) if r else '', T(r + 8) if r else '', y); s.user(x + 0x70, H(x + 0xa6), say)
        n = d[x + 0xa3]; names = [T(at(x + 0x38) + 0x20 + 16 * i) for i in range(n)]
        for i, (k, ok) in enumerate(zip(names, s.find(x + 0x38, names))): say('  texture', k, T(at(x + 0x20) + 8 * i), s.sampler(at(x + 0x30) + 0x20 * i), ok)
        if not r: return
        table = lambda o: [T(at(r + o) + 0x20 + 16 * i) for i in range(I(at(r + o) + 4))] if at(r + o) else []
        s.options = []; s.w(s.material + 0x190, s.file + a)
        if at(r + 0x40): assert I(at(r + 0x40) + 4) <= 0x400
        s.w(s.model + 0x10, s.file + at(r + 0x40) if at(r + 0x40) else 0); s.call(OPTIONS, s.shader, 0, s.material, s.teller)
        for k, v in sorted(s.options): say('  option', k, v)
        for word, names, to, by, count in (('attribute', table(0x30), 8, 0x10, 0x44), ('sampler', table(0x38), 0x18, 0x20, 0x45)):
            to, by = at(a + to), at(a + by)
            for i, k in enumerate(names):
                j = i if not by else d[by + d[a + count] + i]
                if to and (not by or j != 0xff): say(' ', word, k, T(to + 8 * j))
        R = [at(r + 0x10) + 16 * i for i in range(H(r + 0x48))]; data, counts, offsets = at(x + 0x40), at(x + 0x48), at(x + 0x50)
        for i, (k, ok) in enumerate(zip(R, s.find(r + 0x18, [T(k) for k in R]))):
            t, n, o = d[k + 8], H(counts + 2 * i), data + H(offsets + 2 * i)
            say('  info', T(k), t, ' '.join(map(str, struct.unpack_from('<%di' % n, d, o))) if t == 0 else s.X(o, n) if t == 1 else ' '.join(T(o + 8 * j) for j in range(n)), ok)
        R = [at(r + 0x20) + 0x18 * i for i in range(H(r + 0x4a))]; values = at(x + 0x58)
        for k, ok in zip(R, s.find(r + 0x28, [T(k + 8) for k in R])):
            t = d[k + 0x12]
            if t not in s.sizes: s.sizes[t] = s.call(SIZE_OF, t)
            z, o = s.sizes[t], values + H(k + 0x10); b = d[o:o + z]
            if t < 0x1c:
                b = t, d[o:o + (z if t < 16 else z // 16 * ((t & 3) * 4 + 4))]
                if b not in s.converted: s.u.mem_write(s.out, bytes(0x80)); s.call(CONVERT, s.file + k, s.out, s.file + o); s.converted[b] = bytes(s.u.mem_read(s.out, z))
                b = s.converted[b]
            say('  param', T(k + 8), t, b.hex(), ok)

def dump(path):
    """(path, key, size, parts), parts: (place, data)"""
    f = open(path, 'rb'); m = mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ); p = 0; L = []
    while p < len(m):
        n = z = 0
        while True:
            b = m[p]; p += 1; n |= (b & 127) << z; z += 7
            if b < 128: break
        name = m[p:p + n].decode(); p += n; key = m[p:p + 8]; size, table, note, a, b, c = struct.unpack_from('<6i', m, p + 8); p += 32
        L.append((name, key, size, ((0, p, a), (table, p + a, b), (note, p + a + b, c)))); p += a + b + c
    return m, L
cut = lambda m, parts: [(o, m[p:p + n]) for o, p, n in parts if n]

def start(prefix, path): global E, M; load_image(prefix); M, L = dump(path); x = next(x for x in L if 'ExternalBinaryString' in x[0]); E = Models((x[2], cut(M, x[3])))
def work(x):
    try: return x[1] + hashlib.sha256(E.read(x[2], cut(M, x[3]), False).encode()).digest()[:8], None
    except Exception as e: return b'', '%s: %r' % (x[0], e)

if __name__ == '__main__':
    t = time.time(); sys.stdout.reconfigure(encoding='utf8'); prefix = sys.argv[1]
    if sys.argv[2] == '--cases': import modelcases; modelcases.main(sys.argv); sys.exit()
    if sys.argv[3] == '--text':
        start(prefix, sys.argv[2]); x = min(x for x in dump(sys.argv[2])[1] if sys.argv[4] in x[0]); print(x[0]); print(E.read(x[2], cut(M, x[3]), False), end='')
    else:
        L = sorted(dump(sys.argv[2])[1], key=lambda x: -sum(p[2] for p in x[3])); print(len(L), 'files')
        with multiprocessing.Pool(12, start, (prefix, sys.argv[2])) as pool: out = sorted(pool.imap_unordered(work, L, 4), key=lambda x: x[0])
        bad = [w for _, w in out if w]; print(*bad[:20], len(bad), 'failed', sep='\n')
        if not bad: open(sys.argv[3], 'wb').write(b''.join(o for o, _ in out))
        print('done', round(time.time() - t), 's')
