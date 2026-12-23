# Reads the game's physics files with the code of the TotK 1.2.1 exe itself, and writes down what it makes of them, as text.
# Usage: MSysROMSharp.Verify --physics-dump <romfs> <dump>          (all physics files, unpacked; about 5 GB)
#        python physexe.py <main121> <sdk121.bin> <dump> <PhysicsReference-1.2.1.bin> [every nth file]
#        python physexe.py <main121> <sdk121.bin> <dump> - <part of a path>       (prints the text)
# Run by the exe: phive's doCreate_ of shapes, nav meshes, static compounds and cloth, and the loading of helper bones, with all of Havok's
# loading; the triangles of meshes (hknpMeshShape::getGeometry); the search for actors in static compounds; the shapes that are made of their water, and
# phive::CreateStaticCompoundBody, which makes the bodies of the ground and the water.
# Not run: what is behind a body in the running world. Of a body, the rig notes down what the exe asks for (CreateRigidBodyEntity, CreateRigidBodySensor).
import sys, os, gc, struct, hashlib, time, zlib
sys.dont_write_bytecode = True
from concurrent.futures import ProcessPoolExecutor
from havok import *

SHAPE, NAV, COMPOUND, CLOTH, HELPER, HELPER_NEW, CLOTH_NEW = 0x7100d742b0, 0x71024a72ec, 0x7100fbb374, 0x7101038610, 0x71009cfc0c, 0x71022f4340, 0x71023a62d8
GEOMETRY, FIND_BODY, VARIANT, NEW_SHAPE = 0x71002a1f60, 0x710063d3b0, 0x7100731c30, 0x7100fbd0ec      # NEW_SHAPE: phive::CreateBphshResource
MAKE_BODIES, ENTITY, SENSOR, SUB_LAYER, SWITCH = 0x7100990b64, 0x710071d8cc, 0x7100d13bc0, 0x7100994b54, 0x7100751960      # phive::CreateStaticCompoundBody, CreateRigidBodyEntity, CreateRigidBodySensor, the number of a sub-layer by its name, SdkShapeStaticCompound::requestSetInstanceEnable
CONFIG_NEW, CONFIG_TABLES = 0x71010f7fb4, (0x71023450b8, 0x7102345218, 0x7102345310)      # phive::PhiveConfig, its initializeTerrainHeightFieldSphere, -Quadrant, -Cylinder
FIELD_BOX, FIELD_QUADRANT, FIELD_CYLINDER, FIELD, BOX, SPHERE = 0x71045e1c48, 0x71045e1d28, 0x71045e1e08, 0x71045e1918, 0x71045e0e98, 0x71045e1758      # virtual tables of the shapes
SDK, SDK_MATH = 0x7800000000, {'sinf': 0x5ab310, 'cosf': 0x5a58d0, 'powf': 0x5aac30, 'sqrtf': 0x5af0a0}      # the console's own library
G_PHIVE, STREAMING_SET = 0x710462e038, 0x71005f2fb4

sha = lambda d: '%016x' % struct.unpack('<Q', hashlib.sha256(d).digest()[:8])
key = lambda d: struct.unpack('<Q', hashlib.sha256(d).digest()[:8])[0]

AXES = {zlib.crc32(x) for x in (b'base_rotate', b'aim_axis', b'up_axis')}
def numbers(b):
    "floats; of one that is no number (NaN) only that, not which one"
    return ''.join('0000c07f' if x != x else struct.pack('<f', x).hex() for x in struct.unpack('<%df' % (len(b) // 4), b))

class Physics(Havok):
    def __init__(s):
        super().__init__(); u = s.u; s.undo = []; phive = s.alloc(0x400); s.w(s.q(G_PHIVE), phive)
        u.mem_map(SDK, len(sdk) + 0xfff & ~0xfff); u.mem_write(SDK, sdk)
        for n, a in SDK_MATH.items():
            for o in P.imports.get(n, ()): s.w(BASE + o, SDK + a)
        # the config with the tables for the surfaces of water (the material of all: none, as PhiveConfig::initialize 0x71010fad80 sets it), and a world,
        # of which the convex radius counts (0.05: game::module::ModuleMgr::getModuleCreateArg)
        c = s.alloc(0x53c8); s.call(CONFIG_NEW, c); [s.call(f, c) for f in CONFIG_TABLES]; s.w(c + 0x500, *[0xffff] * 4); s.w(phive + 0x18, c)
        w = s.alloc(0x500); s.w(phive + 200, w); u.mem_write(w + 0x1e0, struct.pack('<f', .05)); s.w(w + 0x220, *[w + 0x220] * 3)
        s.body_table = s.put(struct.pack('<128Q', *[STUB + 0xfff8] * 128)); s.bodies = []; ret = lambda v: (u.reg_write(X[0], v), u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR)))
        def on_body(uu, a, z, d):
            i = s.bytes(u.reg_read(X[0]), 0xd8); b = s.put(bytes(0x228)); s.w(b, s.body_table); u.mem_write(b + 0x98, i[0x18:0x48]); s.w(b + 0x28, struct.unpack_from('<Q', i, 0x10)[0]); l = s.alloc(16); s.w(b + (0x148 if a == SENSOR else 0x140), l); u.mem_write(l + 8, i[0x84:0x88] if a == SENSOR else i[0x88:0x8c]); s.bodies.append((a == SENSOR, s.cstr(struct.unpack_from('<Q', i, 8)[0]), i, b)); ret(b)
        def on_sub_layer(*_): assert s.cstr(u.reg_read(X[1])) == 'Waterfall'; ret(77)
        def on_switch(*_): s.switches.append(tuple(u.reg_read(x) for x in X[:3])); ret(0)
        u.hook_add(UC_HOOK_CODE, on_switch, begin=SWITCH, end=SWITCH); u.hook_add(UC_HOOK_CODE, on_body, begin=ENTITY, end=ENTITY); u.hook_add(UC_HOOK_CODE, on_body, begin=SENSOR, end=SENSOR); u.hook_add(UC_HOOK_CODE, on_sub_layer, begin=SUB_LAYER, end=SUB_LAYER)
        u.hook_add(UC_HOOK_CODE, s._virtual, begin=VTABLE_INIT, end=VTABLE_INIT); u.hook_add(UC_HOOK_CODE, s._streaming, begin=STREAMING_SET, end=STREAMING_SET)
        def on_variant(*_): s.loaded = True
        def on_shape(*_): s.meshes.append(u.reg_read(X[0]))
        u.hook_add(UC_HOOK_CODE, on_variant, begin=VARIANT, end=VARIANT); u.hook_add(UC_HOOK_CODE, on_shape, begin=NEW_SHAPE, end=NEW_SHAPE)
        s.d = b''; s.outside = False; s.after = None
        s.config = s.put(struct.pack('<Q', 0) + bytes(8) + struct.pack('<4f', 0, 0, 0, 1) + struct.pack('<4f', 1, 1, 1, 1) + bytes(0x60))      # no transformation: scale +0x20, translation +0x40
    # the addresses of virtual tables and of a hash map are only for the running game: noted, to put the bytes of the file back
    def _virtual(s, u, a, z, d):
        k = s.i(u.reg_read(X[1])); p, n = u.reg_read(X[2]), u.reg_read(X[3]) & 0xffffffff
        if k < 0 or n >> 31: return
        size = s.i(u.reg_read(X[1]) + 4); n = min(n, (len(s.d) >> 3) + 1)       # of a broken number of objects, enough to see that they are not in the file
        e = s.q(s.q(u.reg_read(X[0])) + 0x18) + k * 0x18; l = s.q(e + 8)
        s.undo += [(p + i * size + s.q(l + 16 * j), 8) for j in range(s.i(e + 16)) for i in range(n)]
    def _streaming(s, u, a, z, d): s.undo.append((u.reg_read(X[0]) + 0x10, 0x10))
    def _read(s, *_): s.outside = True      # behind the end of the file
    def bytes(s, a, n): return bytes(s.u.mem_read(a, n)) if n > 0 else b''
    def table(s, a, n, size): return '%d %s' % (max(n, 0), sha(s.bytes(a, max(n, 0) * size)))
    def memory(s, tag):
        "the objects of the Havok file that starts at an address"
        x = tag + 8
        while s.bytes(x + 4, 4) != b'DATA': x += struct.unpack('>I', s.bytes(x, 4))[0] & 0x3fffffff
        n = (struct.unpack('>I', s.bytes(x, 4))[0] & 0x3fffffff) - 8; s.data = x + 8; m = bytearray(s.bytes(x + 8, n))
        for a, z in s.undo:
            if 0 <= a - s.data < n: m[a - s.data:a - s.data + z] = s.d[a - DATA:a - DATA + z]
        return '%d %s' % (n, sha(m))
    def at(s, p): return '%x' % (p - s.data) if p else 'none'

    def shape(s, r, base, say):
        say('materials', s.table(s.q(r + 0x30), s.i(r + 0x28), 16), s.table(s.q(r + 0x40), s.i(r + 0x38), 8)); p = s.q(r + 0x70)
        if not p: return say('no shape')
        s.undo.append((p + 0x28, 8)); m = s.memory(base + s.i(base + 0xc)); say('shape', s.at(p), m)
        g = s.put(bytes(0x18) + struct.pack('<Q2iQ2i', 0, 0, -2 ** 31, 0, 0, -2 ** 31)); s.call(GEOMETRY, p, s.config, g, 0)
        import numpy as np
        v = np.frombuffer(s.bytes(s.q(g + 0x18), 16 * s.i(g + 0x20)), '<f4').reshape(-1, 4); t = np.frombuffer(s.bytes(s.q(g + 0x28), 16 * s.i(g + 0x30)), '<i4').reshape(-1, 4)
        say('triangles', len(t) * 9, sha(v[t[:, :3].ravel(), :3].tobytes()), len(t), sha(t[:, 3].tobytes()))
    def nav(s, r, say):
        base = DATA
        if not s.loaded: return say('nothing')
        m = s.memory(base + s.i(base + 0xc)); say('nav mesh', s.at(s.q(r + 0x20)), s.at(s.q(r + 0x28)), m); p = s.q(r + 0x30)
        if p: say('place %x' % (s.i(p) & 0xffffffff), s.bytes(p + 4, 0x30).hex())
        n = s.i(r + 0x38); say('actors', s.table(s.q(r + 0x40), n, 8))
    def cloth(s, r, say):
        c = s.q(r + 0xd0); head = s.d[:8] == b'Phive\0\1\0'
        if not c: say('no cloth')
        else:
            n, l = s.i(c), s.q(c + 8); m = s.memory(DATA + (s.i(DATA + 0xc) if head else 0)); box = s.call(VARIANT, s.q(c + 0x10), s.put(b'hclClothContainer\0'), 0); say('cloth', s.at(box), ' '.join(s.at(s.q(l + 0x20 * i)) for i in range(n)), m)
        s.params(r + 0x30, say, name=b'cloth_mesh_list'); s.params(r + 0x88, say, name=b'collidable_list')
    # agl::utl::ParameterBase: getParameterType +0x38, ptr +0x48, size +0x60
    def param(s, p):
        t = s.vcall(p, 0x38) & 0xffffffff; h = s.i(p + 8) & 0xffffffff
        if t == 20: a = s.q(p + 0x18); return "%08x='%s" % (h, s.u_bytes(a).hex() if a else '')      # a reference to text: only the address is kept
        b = s.bytes(s.vcall(p, 0x48), s.vcall(p, 0x60) & 0xffffffff); return '%08x=%s' % (h, numbers(b) if h in AXES else b.hex())
    def object(s, o):
        l = []; p = s.q(o + 8)
        while p: l.append(s.param(p)); p = s.q(p + 0x10)
        return ' '.join(['%08x' % (s.i(o + 0x1c) & 0xffffffff)] + l)
    def params(s, l, say, more={}, name=None):
        o = s.q(l + 8); L = []; k = zlib.crc32(name) if name else s.i(l + 0x28) & 0xffffffff
        while o: L.append(s.object(o) + (' ' + numbers(s.bytes(o + more[k][0], 16) + s.bytes(o + more[k][1], 12)) if k in more else '')); o = s.q(o + 0x20)
        if L or more: say('list %08x %d' % (k, len(L)), *['\n' + x for x in L], sep='')
    def helper(s, r, say):
        say('list 00000000 1'); say(s.object(r + 0x20)); c = s.q(r + 0x50 + 0x18)
        while c: s.params(c, say, {0xee0ad2cd: (0x110, 0x120), 0x52a7291d: (0x270, 0x280)}); c = s.q(c + 0x30)
    def compound(s, r, say):
        h = s.q(r + 0x20); u = lambda a: s.i(a) & 0xffffffff
        say('compound', s.cstr(h + 0x4a20)); say('groups', s.table(h + 0x4020, 0x40, 0x28)); say('actors', s.table(s.q(r + 0x30), s.i(r + 0x28), 0x20)); say('instances', s.table(s.q(r + 0x68), s.i(r + 0x60), 0x14))
        say('materials', s.table(s.q(r + 0x78), s.i(r + 0x70), 16), s.table(s.q(r + 0x88), s.i(r + 0x80), 8))
        if s.q(r + 0x778):
            f = r + 0x740; z = struct.unpack('<3Q', s.bytes(f + 0x20, 24)); say('field', s.bytes(f, 24).hex(), s.i(f + 0x18), s.i(f + 0x1c), *[sha(s.bytes(s.q(r + 0x778 + 8 * i), z[i])) if z[i] else '0' * 16 for i in range(3)])
        entities = s.i(h + 0x4008)
        for i in range(s.i(r + 0x90)):
            b = s.q(s.q(r + 0x98) + 8 * i); x = s.q(s.q(r + 0xa8) + 8 * i)
            if not b or not x: break
            # the layer as StaticCompoundBody::initialize (0x7100991438) takes it
            e = h + (0x2000 + 4 * (i - entities) if i >= entities else 4 * i); l = struct.unpack('b', s.bytes(e + 3, 1))[0]; m = s.memory(s.q(b + 0x18)); say('body', s.i(x + 0x88), s.b(e + 2), min(max(l, 0), 0x1f if i >= entities else 0x19), s.at(s.q(b + 8)), m)
        say('water', s.table(s.q(r + 0xd8), s.i(r + 0xd0), 0x48), s.table(s.q(r + 0xe8), s.i(r + 0xe0), 0x58), s.table(s.q(r + 0xf8), s.i(r + 0xf0), 0x58), s.table(s.q(r + 0x710), s.i(r + 0x718), 8))
        k = s.i(r + 0x900)
        for i in range(k):
            say('mesh', s.table(s.q(r + 0x108) + 0x2c * i, 1, 0x2c)); m = s.q(s.q(r + 0x908) + 0x18 * i + 0x10)
            if m: s.shape(m, s.meshes.pop(0), say)
        s.water(r, say)
        # phive::DynamicsFramework with one body
        n = s.i(r + 0x28); w = [x for i in range(min(n, 20)) for x in (s.q(s.q(r + 0x30) + 0x20 * i + 8),) for x in (x, x + 1)] + [0]; f = s.alloc(0x300); b = s.alloc(0x100)
        s.w(f + 0x210, b + 0x10); s.u.mem_write(f + 0x21c, struct.pack('<i', 0x10)); s.w(b + 0x18, f + 0x208); s.w(b + 0x30, r); o = s.alloc(16); res = []
        for x in w:
            s.u.reg_write(UC_ARM64_REG_X8, o); s.call(FIND_BODY, f, x & 0xffffffffffffffff); j = struct.unpack('<H', s.bytes(o + 6, 2))[0]; res.append('none' if j == 0xffff else '%x' % s.q(s.q(r + 0x30) + 0x20 * (j if j < n else 0) + 8))
        say('find', *res)

    def surface(s, p, r):
        "a shape that the exe made of water"
        t = s.q(p); f = lambda *o: ' '.join(numbers(s.bytes(p + x, 4)) for x in o); i = lambda o: '%x' % (s.i(p + o) & 0xffffffff)
        if t == BOX: return 'solid %s radius %s material %s %s' % (f(0x98, 0x9c, 0xa0), f(0xa4), '%x' % (s.i(s.q(p + 8)) & 0xffffffff), '%x' % s.i(s.q(p + 8) + 4))
        if t == SPHERE: return 'sphere radius ' + f(0xa4)
        h = s.q(s.q(p + 0x78) + 8); x, z = s.i(h + 0x54), s.i(h + 0x58); low = s.q(h + 0x68)
        if t == FIELD: assert (s.q(h + 0x60), low) == (s.q(r + 0x778), s.q(r + 0x780)); return 'field size %s places %d %d' % (numbers(s.bytes(h + 0x44, 16)), x, z)
        own = {FIELD_BOX: lambda: 'box material %s %s flow %s speed %s factor %s' % (i(0x80), i(0x84), i(0x90), f(0x94), f(0x98)), FIELD_QUADRANT: lambda: 'edge material %s speed %s' % (i(0x88), f(0x80)),
            FIELD_CYLINDER: lambda: 'cylinder material %s %s radial %s %s swirl %s %s' % (i(0xb0), i(0xb4), f(0x88), f(0x8c), f(0x90), f(0x94))}[t]()
        return '%s size %s places %d %d %s bottoms %s' % (own, numbers(s.bytes(h + 0x44, 16)), x, z, sha(s.bytes(s.q(h + 0x60), 8 * x * z)), sha(s.bytes(low, 2 * x * z)) if low else 'none')
    def water(s, r, say):
        "the shapes made of the water, and phive::CreateStaticCompoundBody"
        names = {0: 'none'}
        for n, a, kinds in (('fall', 0x8d0, ('fall', 'edge', 'top', 'lava')), ('box', 0x8e0, ('box',)), ('cylinder', 0x8f0, ('cylinder',))):
            for i in range(s.i(r + a)):
                for j, k in enumerate(kinds):
                    p = s.q(s.q(r + a + 8) + 0x10 * (len(kinds) * i + j) + 8)
                    if p: names[p] = '%s %d' % (k, i); say('surface', names[p], s.surface(p, r))
        ground = {s.q(s.q(r + 0xa8) + 8 * i): i for i in range(s.i(r + 0x90))}; ground.pop(0, None)      # after a shape that is broken there are none
        for p, i in ground.items(): names[p] = 'ground %d' % i
        for i in range(s.i(r + 0x900)): names.setdefault(s.q(s.q(r + 0x908) + 0x18 * i + 8), 'mesh %d' % i)
        s.bodies.clear(); s.switches = []; assert s.call(MAKE_BODIES, r, s.heap); made = {0: 'none'}
        for sensor, name, i, b in s.bodies:
            u = lambda o: struct.unpack_from('<i', i, o)[0]; made[b] = name
            say('made', name, 'sensor %d' % u(0x84) if sensor else 'entity %d %d' % (u(0x88), u(0x8c)), 'keyframed' if u(0x80) == 1 else 'static' if u(0x80) == 0 else '?', numbers(i[0x18:0x48]), names.get(struct.unpack_from('<Q', i, 0x10)[0]) or s.surface(struct.unpack_from('<Q', i, 0x10)[0], r),
                *([] if sensor else ['fixed' if i[0xd5] else 'moving', 'ignores' if i[0xd7] or s.q(b + 0x68) >> 33 & 1 else 'feels', numbers(i[0xac:0xc0]), i[0xc0:0xd0].hex()]))
            assert not any(i[0x48:0x60]) and s.q(b + 0x68) in (0, 1 << 33)
        shapes = {s.q(p + 0x78): i for p, i in ground.items()}
        if s.switches: say('switch', *['%d:%d%s' % (shapes[a], i & 0xffff, '+' if on & 1 else '-') for a, i, on in s.switches])
        for g in range(64):
            n, l = s.i(r + 0x110 + 0x18 * g), s.q(r + 0x118 + 0x18 * g)
            for i in range(n): e = l + 0x48 * i; say('link', g, '%x' % s.q(e), made[s.q(e + 8)], s.b(e + 0x10), numbers(s.bytes(e + 0x14, 0x30)))

    def text(s, kind, d):
        "what the exe makes of a file"
        if s.after: s.u.hook_del(s.after)
        s.after = s.u.hook_add(UC_HOOK_MEM_READ, s._read, begin=DATA + len(d), end=DATA + (1 << 32)); s.d = d; s.outside = False; s.undo = []; s.log.clear(); s.meshes = []; s.loaded = False; s.room(len(d) + 0x100); s.u.mem_write(DATA, d + bytes(0x100)); out = []
        say = lambda *a, sep=' ': out.append(sep.join(map(str, a)))
        r = s.alloc(0xa00)
        if kind == '.bphsh': s.call(SHAPE, r, DATA, len(d), s.heap); s.shape(r, DATA, say)
        elif kind == '.bphnm': s.call(NAV, r, DATA, len(d), s.heap); s.nav(r, say)
        elif kind == '.bphsc': s.call(COMPOUND, r, DATA, len(d), s.heap); s.compound(r, say)
        elif kind == '.bphcl': r = s.call(CLOTH_NEW, 0, s.heap, 8); s.call(CLOTH, r, DATA, len(d), s.heap); s.cloth(r, say)
        elif kind == '.bphhb': r = s.call(HELPER_NEW, 0, 0, 0); s.call(HELPER, r, DATA, len(d), 0); s.helper(r, say)
        return '\n'.join(out) + '\n'

def files(path):
    "[(path, key, where, size)] of a dump"
    L = []; f = open(path, 'rb'); end = os.path.getsize(path)
    while f.tell() < end:
        n = sh = 0
        while True:
            b = f.read(1)[0]; n |= (b & 127) << sh; sh += 7
            if b < 128: break
        p = f.read(n).decode(); k, z = struct.unpack('<Qi', f.read(12)); L.append((p, k, f.tell(), z)); f.seek(z, 1)
    return L

def start(image, library, dump): global E, F, sdk; P.load_image(image); sdk = open(library, 'rb').read(); E = Physics(); F = open(dump, 'rb')
def run(kind, d):
    "(text, None), or (None, why not). After a crash the exe is started anew, once the memory of the old one (1.2 GB) is free."
    global E
    try: return E.text(kind, d), None
    except Exception as e: why = str(e)
    E = None; gc.collect(); E = Physics(); return None, why
def work(x):
    p, k, o, z = x; F.seek(o); t, why = run(p[p.rindex('.'):], F.read(z)); return p, k, t and key(t.encode()), why

if __name__ == '__main__':
    image, library, dump, out = sys.argv[1:5]; L = files(dump); t0 = time.time()
    if out == '-':
        start(image, library, dump); sys.stdout.reconfigure(encoding='utf8')
        for p, k, o, z in [x for x in L if sys.argv[5] in x[0]][:3]: F.seek(o); print(p); print(E.text(p[p.rindex('.'):], F.read(z)), end=''); print('unknown', E.unknown, 'outside', E.outside, file=sys.stderr)
        sys.exit()
    L = L[::int(sys.argv[5]) if len(sys.argv) > 5 else 1]; L.sort(key=lambda x: -x[3]); bad = 0; b = b''
    with ProcessPoolExecutor(11, initializer=start, initargs=(image, library, dump)) as e:
        for p, k, h, why in e.map(work, L, chunksize=4):
            if why: bad += 1; print(p, why) if bad < 20 else None
            else: b += struct.pack('<QQ', k, h)
    open(out, 'wb').write(b); print('%d files, %d not read, %d s' % (len(L), bad, time.time() - t0))
