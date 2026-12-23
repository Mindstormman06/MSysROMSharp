# Runs the TotK 1.2.1 exe's own map loading (engine::banc::BancEntity) on the map files of the game, and writes down what it makes of them.
# See README.md. Needs: pip install unicorn zstandard
import sys, os, struct, pickle, hashlib, multiprocessing, time
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [HERE, os.path.join(HERE, '..', 'ParamSchema')]
import ppexe as P, ppref
from ppexe import *
from romfs import Romfs
import banccases
P.HEAP_SIZE = 0x18000000

GROUPS, UNITS = 0x7100b85974, 0x7100b85d98      # BancEntity::initializePlacementGroups, initializeMapUnits: engine::banc::BancModule::threadMain_ calls them in this order
G_PREACTOR, G_PLACEMENT, G_ACTOR, G_RAIL, G_GAMEDATA, G_RSDB, G_TRANSCEIVER, G_PHIVE, G_BANC, G_PLG = 0x710462e3c8, 0x710462f748, 0x710462e3f8, 0x7104631648, 0x710462e3d8, 0x710462e3d0, 0x710462e1b0, 0x710462e038, 0x710462fce0, 0x710462f2b8
PREACTOR_MGR, GROUP_ARRAY, PREACTOR, LINK_MGR, LINK_INIT = 0x710116e748, 0x710116fd30, 0x7100abc550, 0x710116f480, 0x710116f598
AI_MGR, AI_INIT, AI_CREATE_LOGIC = 0x710116ff20, 0x71011701e8, 0x71045fd638 + 0x38
SETUP, MAP_DATA, PLG = 0x71024618fc, 0x7100770cf0, 0x7100fa5260             # the delegate for the map data and the function behind it, CreatePlgGdTable
DISABLE, ENABLE, REGISTER, BOOL_EXP, BOOL_EXP2, LOAD_DOCUMENT, META, TRANSCEIVER_ID = 0x7100936ebc, 0x7100b22298, 0x7100b92220, 0x71007aab98, 0x71008773c8, 0x71007a395c, 0x71007a3b80, 0x71007df91c
GROUP_INIT, FAR_DELETE = 0x7100b89dec, 0x7100b88288                              # BancGroup::initialize; calls from after FAR_DELETE are for FarDeleteGroups
LOGIC_FILES_DONE, LOAD_RAW = 0x7100b8d21c, 0x71007b7070                    # in AIGroup::initialize; ares::System::tryLoadAsyncImpl
RIGID_BODY = 0x710071d8cc                                                   # phive::CreateRigidBodyEntity: every placement group gets a body
TAG_TABLE, TAG_LOAD, TAG_MAP = 0x71022a4088, 0x7101213844, 0x71007d678c
FORMATTER, FIX_RESOURCE_PATH = 0x71047275c0, 0x7104638cc8                   # as in ActorSchema/files.py
SDK, SINF, COSF = 0x7600000000, 0x5ab310, 0x5a58d0                          # the console's own library: where the rotations come from
MAX_ACTORS, MAX_LINKS, MAX_RAILS, MAX_AI, MAX_PLACEMENT, INFO, UNIT = 8192, 65536, 4000, 1024, 1021, 0xd8, 0x100
NULLS = 0x10000                                                             # address 0 is readable and full of zeros: the parts of the game that are not here
NONE, NO_LINK = 0x80000000, 0x7fffffff
INFO_INIT, SPARE = 0x7100abbb84, 4000      # ActorInfo::initialize
HARMLESS = {'_ZN2nn2os%sLockEPNS0_20ReaderWriterLockTypeE' % n for n in ('15AcquireRead', '16ReleaseWrite', '15ReleaseRead', '16AcquireWrite')}      # one thread only
U64_TEXT, MOVING = STUB + 0x12000, 0x7104600580
AT_STOP = 0x7100b90ea8                                                      # asks the save data where a moving placement group is
# what text() writes of a pre-actor (offset, size). All else must be as in one that was just made
KNOWN = ((8, 4), (0xc, 4), (0x10, 4), (0x14, 4), (0x18, 8), (0x28, 8), (0x40, 0x3c), (0x88, 12), (0x94, 2), (0x98, 4), (0x9c, 2), (0xac, 2), (0xb0, 13), (0xc0, 13), (0xd8, 0x18), (0xf0, 8), (0xf8, 8))
RENDER, SAVE = 0x202802, 0xf9       # flags of +0x98 for drawing (from ActorInfo alone, and from what the renderer has room for) and +0x14 for what the save data says
F = lambda b: b.hex()
def schema(): return ppref.read_schema(os.path.join(HERE, '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt'))

def murmur3(b):
    rot = lambda k: (k * 0xcc9e2d51 & 0xffffffff) << 15 & 0xffffffff | (k * 0xcc9e2d51 & 0xffffffff) >> 17
    h = 0; n = len(b); m = n & ~3
    for k in struct.unpack('<%dI' % (m // 4), b[:m]): h ^= rot(k) * 0x1b873593 & 0xffffffff; h = ((h << 13 | h >> 19) & 0xffffffff) * 5 + 0xe6546b64 & 0xffffffff
    h ^= (rot(int.from_bytes(b[m:], 'little')) * 0x1b873593 & 0xffffffff) ^ n; h = (h ^ h >> 16) * 0x85ebca6b & 0xffffffff; h = (h ^ h >> 13) * 0xc2b2ae35 & 0xffffffff; return h ^ h >> 16

class Banc(ppref.Reader):
    def __init__(s, infos, tag, read, sdk):
        super().__init__(schema(), False); s.files = read; u = s.u; h = s.heap; s.infos = infos
        u.mem_map(SDK, len(sdk) + 0xfff & ~0xfff); u.mem_write(SDK, sdk)
        for n, a in (('sinf', SINF), ('cosf', COSF)):
            for o in P.imports[n]: s.w(BASE + o, SDK + a)
        u.mem_write(U64_TEXT, code(0xd65f03c0)); [s.w(BASE + o, U64_TEXT) for o in P.imports['_ZNSt3__16__itoa8__u64toaEmPc']]
        s.nulls(); s.w(FORMATTER, FIX_RESOURCE_PATH); s.log = []
        ret = lambda a, v=0: u.mem_write(a, code(0xd2800000 | v << 5, 0xd65f03c0))
        for a in (REGISTER, TRANSCEIVER_ID, DISABLE, ENABLE): ret(a)
        for a in (BOOL_EXP, BOOL_EXP2): u.mem_write(a, code(0x3900003f, 0x52800020, 0xd65f03c0))      # strb wzr, [x1]: every entry of the save data is there, and false
        u.mem_write(LOAD_DOCUMENT, code(0xd65f03c0)); s.hook(LOAD_DOCUMENT, s._document)
        ret(META); s.hook(META, lambda x0, x1, x2, *a: (s.metas.__setitem__(x2, s.cstr(s.q(x1))), s.w(x0, 0, 0, 0)))
        s.hook(GROUP_INIT, s._group); s.hook(LOGIC_FILES_DONE, s._binders); u.mem_write(LOAD_RAW, code(0x52800080, 0xd65f03c0)); s.hook(LOAD_RAW, s._raw)
        s.hook(U64_TEXT, s._u64)
        # the controller of a group's logic: accepts everything, has no members
        s.one = s.put(code(0xd2800020, 0xd65f03c0)); s.none = s.put(code(0xd2800000, 0xd65f03c0))
        vt = s.put(struct.pack('<32Q', *[s.one if i == 4 else s.none for i in range(32)])); s.logic = s.zero(0x400); s.w(s.logic, vt)
        u.mem_write(RIGID_BODY, s.address(s.object(0x100, {0x60: s.zero(0x200)})))
        make = s.put(s.address(s.logic)); s.w(AI_CREATE_LOGIC, make)
        # the rest of the game, as far as the loading looks at it
        s.w(s.q(G_GAMEDATA), s.zero(0x2000)); s.w(s.q(G_PLACEMENT), s.zero(0x1000)); s.w(s.q(G_ACTOR), s.zero(0x1000)); s.w(s.q(G_BANC), s.zero(0x1000)); s.w(s.q(G_TRANSCEIVER), s.zero(0x200))
        t = s.call(TAG_TABLE, h); s.call(TAG_LOAD, t, s.put(tag), h); e = s.zero(0x200); s.w(e + 0x30, t); s.w(s.q(G_RSDB), e); s.call(TAG_MAP)
        s.actors = list(infos); n = len(s.actors); size = 2
        while size < n * 2: size *= 2
        blob = bytearray(INFO * n); hashes = [0] * size; index = [0xffff] * size
        rows = {}
        for i, k in enumerate(s.actors):
            name, actor, crc, calc, flags, tags, create, _, flags2, _, _ = infos[k]; o = INFO * i; blob[o + 0x14:o + 0x14 + len(name)] = name.encode(); blob[o + 0x54:o + 0x54 + len(actor)] = actor.encode()
            struct.pack_into('<I', blob, o + 0x10, i)
            if create not in rows: rows[create] = s.zero(0xa0); u.mem_write(rows[create] + 0x4c, struct.pack('<b', create if create is not None else 2))
            struct.pack_into('<Q', blob, o, rows[create]); struct.pack_into('<Ii', blob, o + 0x94, crc, calc); struct.pack_into('<II', blob, o + 0xbc, flags, flags2); struct.pack_into('<i', blob, o + 0xd0, tags); struct.pack_into('<QQ', blob, o + 0xa0, s.empty, s.empty)
            x = murmur3(k.encode()); j = x % size
            while hashes[j]: j = (j + 1) % size
            hashes[j] = x; index[j] = i
        s.info = s.put(bytes(blob) + bytes(INFO * SPARE)); m = s.mgr = s.zero(0x400); s.call(PREACTOR_MGR, m)
        s.w(m + 0x38, s.put(struct.pack('<%dI' % size, *hashes)), s.put(struct.pack('<%dH' % size, *index))); s.word(m + 0x48, n, size); s.word(m + 0x70, n + SPARE); s.w(m + 0x78, s.info); s.word(m + 0x80, n + SPARE); s.w(m + 0x88, s.zero(0x40 * (n + SPARE))); s.word(m + 0xa0, n)
        u.mem_write(INFO_INIT, code(0xd65f03c0)); s.hook(INFO_INIT, s._no_row)
        s.call(GROUP_ARRAY, m + 0xa8, 1, h); g = s.group = s.q(m + 0xb0); s.units = s.alloc(UNIT * MAX_ACTORS)
        s.call(PREACTOR, s.units)
        u.mem_write(s.units, bytes(u.mem_read(s.units, UNIT)) * MAX_ACTORS); s.word(g, MAX_ACTORS); s.w(g + 8, s.units); s.blank_rest = bytearray(u.mem_read(s.units, UNIT))
        for o, z in KNOWN: s.blank_rest[o:o + z] = bytes(z)
        l = s.alloc(0x40); s.call(LINK_MGR, l); s.call(LINK_INIT, l, h, MAX_LINKS); s.w(m + 0x240, l); s.links = s.q(l + 0x28);
        a = s.alloc(0x200); s.call(AI_MGR, a); s.call(AI_INIT, a, s.put(struct.pack('<QiIQQQ', h, 1, 0, 0, 0, 0))); s.w(s.q(a + 8) + 8, s.alloc(8 * MAX_AI)); s.word(s.q(a + 8), 0, MAX_AI); s.w(m + 0x238, a); s.ai = a
        s.w(s.q(G_PREACTOR), m)
        # rails
        r = s.zero(0x100); g = s.zero(0x60); x = s.zero(0x100); s.word(r + 8, 1); s.w(r + 0x10, g); s.w(r + 0x18, x); s.w(x, r); s.word(g, MAX_RAILS); s.w(g + 8, s.zero(0x48 * MAX_RAILS)); s.word(g + 0x10, MAX_RAILS); s.w(g + 0x18, s.put(struct.pack('<Qi4x', 2 ** 64 - 1, -1) * MAX_RAILS)); s.word(g + 0x28, NONE)
        nodes = s.nodes = s.zero(0x28 * MAX_ACTORS); u.mem_write(nodes, b''.join(struct.pack('<5Q', nodes + 0x28 * (i + 1) if i + 1 < MAX_ACTORS else 0, 0, 0, 0, 0) for i in range(MAX_ACTORS))); s.w(x + 0x10, nodes); s.word(x + 0x20, 0, MAX_ACTORS); s.w(s.q(G_RAIL), r); s.rails, s.actor_rails = g, x
        # placement groups
        p = s.zero(0x200); s.word(p + 0xfc, 0x1f0); s.word(p + 0x28, MAX_PLACEMENT); s.w(p + 0x30, s.zero(0x20 * MAX_PLACEMENT)); s.word(p + 0x70, MAX_PLACEMENT); s.w(p + 0x78, s.zero(8 * MAX_PLACEMENT)); q = s.zero(0x400); s.w(q + 0x120, p); s.w(q + 0xd0, s.zero(0x200))
        y = s.zero(0x400); s.w(y + 200, q); s.w(s.q(G_PHIVE), y); s.placement = p
        m2 = s.plg_mgr = s.zero(0x400); s.w(m2 + 0x358, s.zero(0x18 * MAX_PLACEMENT)); s.word(m2 + 0x360, 0, MAX_PLACEMENT); s.w(s.q(G_PLG), m2)
        # one map: the file as a loaded resource, and where it is
        s.resource = s.zero(0x40); s.w(s.resource, s.put(struct.pack('<4Q', *[s.put(s.address(s.resource))] * 4))); unit = s.zero(0x40); s.word(unit + 0xc, 0xe); s.w(unit + 0x28, s.resource)
        s.entity = s.zero(0x2e0); s.u.mem_write(s.entity, b'\x0a'); s.w(s.entity + 8, unit); s.path = s.zero(0x200); s.w(s.entity + 0x28, s.path); s.word(s.entity + 0x30, 0x100)
        s.name = s.zero(0x200); s.w(s.entity + 0x138, s.name); s.word(s.entity + 0x140, 0x100); u.mem_write(s.entity + 0x288, b'\xff' * 8)
        s.identity = struct.pack('<12f', 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0); u.mem_write(s.entity + 0x248, s.identity)
        s.no_filter = s.object(0x20); s.map_data, s.plg = s.delegate(MAP_DATA), s.delegate(PLG)
        u.ctl_flush_tb()
        s.state = [(a, bytes(u.mem_read(a, n))) for a, n in ((m, 0x400), (s.group, 0x68), (l, 0x40), (a, 0x200), (s.q(a + 8), 0x20), (r, 0x100), (s.rails, 0x60), (s.q(s.rails + 0x18), 0x10 * MAX_RAILS), (s.q(s.rails + 8), 0x48 * MAX_RAILS), (s.path, 0x200), (s.name, 0x200), (x, 0x100), (p, 0x200), (s.entity, 0x2e0),
            (s.q(p + 0x30), 0x20 * MAX_PLACEMENT), (s.q(p + 0x78), 8 * MAX_PLACEMENT), (s.q(s.q(G_TRANSCEIVER)), 0x200), (s.q(s.q(G_GAMEDATA)), 0x2000), (s.q(s.q(G_BANC)), 0x1000), (s.q(s.q(G_ACTOR)), 0x1000), (m2, 0x400), (s.q(m2 + 0x358), 0x18 * MAX_PLACEMENT), (s.links, 0x20 * MAX_LINKS), (nodes, 0x28 * MAX_ACTORS))]; s.end = s.q(s.heap + 0x40)
    def nulls(s):
        u = s.u; u.mem_map(0, NULLS)
        def null(u, a, z, ud):
            if u.reg_read(UC_ARM64_REG_LR) != AT_STOP: s.log.append('null call %x from %x' % (a, u.reg_read(UC_ARM64_REG_LR)))
            u.reg_write(X[0], 0); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        u.hook_add(UC_HOOK_CODE, null, begin=0, end=NULLS - 1)
    def _u64(s, x0, x1, *a): d = b'%d' % x0; s.u.mem_write(x1, d); s.u.reg_write(X[0], x1 + len(d))     # std::__itoa::__u64toa(value, buffer)
    def hook(s, a, f): s.u.hook_add(UC_HOOK_CODE, lambda u, pc, z, ud: f(*[u.reg_read(X[i]) for i in range(9)]), begin=a, end=a)
    def zero(s, n): a = s.alloc(n); s.u.mem_write(a, bytes(n)); return a
    def word(s, a, *v): s.u.mem_write(a, struct.pack('<%dI' % len(v), *[x & 0xffffffff for x in v]))
    def address(s, a): return code(0x58000040, 0xd65f03c0) + struct.pack('<Q', a)         # ldr x0, [pc, 8]; ret
    def object(s, n, at={}):
        """Something whose virtual functions all return 0."""
        f = s.put(code(0xd2800000, 0xd65f03c0)); o = s.zero(n); s.w(o, s.put(struct.pack('<64Q', *[f] * 64))); [s.w(o + k, v) for k, v in at.items()]; return o
    def delegate(s, f):
        """A sead delegate that calls f with its arguments."""
        a = s.put(code(0xaa0103e0, 0xaa0203e1, 0xaa0303e2, 0x58000050, 0xd61f0200, 0, 0) + struct.pack('<Q', f)); s.u.mem_write(a + 20, struct.pack('<Q', f))
        d = s.zero(0x40); s.w(d, s.put(struct.pack('<32Q', a, s.one, *[s.none] * 30))); return d
    def _document(s, x0, x1, *a): s.w(s.u.reg_read(X[8]), s.find(s.cstr(s.q(x1))))
    def find(s, p):
        p = ppref.resource_path(p); d = s.docs.get(p, 0) if p else 0
        if p and not d and p not in s.absent: s.want.add(p)
        return d
    def document(s, p):
        try: return open('%s/%s' % (s.files.root, p), 'rb').read()
        except OSError: return None
    def _no_row(s, x0, x1, x2, *a):
        """An actor that no table has. The game looks for its pack then. There is none for those the cases name, which leaves an info without anything."""
        n = s.cstr(s.q(x2))[:63]; assert not os.path.exists('%s/Pack/Actor/%s.pack.zs' % (s.files.root, n)); s.u.mem_write(x0 + 0x14, n.encode() + b'\0')
    def _raw(s, x0, x1, x2, *a): s.raw_bytes = s.u_bytes(s.q(x2)); s.raw.append(s.cstr(s.q(x2)))
    def _group(s, x0, *a): s.groups.append((x0, 'S' if s.u.reg_read(UC_ARM64_REG_LR) < FAR_DELETE else 'F'))
    def _binders(s, x0, *a):
        """After ActorLogic::initializeLogicFiles: the files of the group just made."""
        n = s.i(s.logic + 0x18); L = []; o = lambda p: s.cstr(s.q(p))
        for i in range(n):
            b = s.q(s.q(s.logic + 0x20) + 0x158 * i); L.append('|'.join([o(b + 0x10), o(b + 0x20), o(b + 0xb0), o(b + 0xf0), o(b + 0x180), '%x' % s.q(b + 0x210)]))
        s.files_of[s.u.reg_read(X[19])] = L; s.w(s.logic + 0x18, 0, 0)

    # ---- one map
    def run(s, data, matrix=None):
        while True:
            s.want = set(); s.attempt(data, matrix)
            if not s.want: return
            s.w(s.heap + 0x40, s.end)
            for p in s.want:
                if not s.load(p, s.document): s.absent.add(p)
            s.end = s.q(s.heap + 0x40)
    def attempt(s, data, matrix):
        u = s.u; s.w(s.heap + 0x40, s.end); s.log = []; s.groups = []; s.metas = {}; s.files_of = {}; s.raw = []; [u.mem_write(a, d) for a, d in s.state]; u.mem_write(0, bytes(0x1000)); s.data = s.put(data + bytes(16)); s.w(s.resource + 8, s.data)
        if matrix: u.mem_write(s.entity + 0x248, matrix)
        s.w(s.entity + 0x278, 0xffffffff00000000)
        s.call(GROUPS, s.entity, s.heap, s.plg); s.results = []
        while True:       # with groups that have an AI, the first time is only for those
            s.w(STACK + 0x1ff000, 1); r = s.call(UNITS, s.entity, s.mgr, s.q(s.q(G_PLACEMENT)), 5, s.no_filter, s.map_data, s.heap, 0); s.results.append(r & 0xffffffff)
            if r & 0xffffffff != 1 or len(s.results) > 2: break
        assert s.i(s.heap + 0x44) == HEAP >> 32 and s.q(s.heap + 0x40) < HEAP + P.HEAP_SIZE
    def text(s):
        """Everything the loading left behind."""
        u = s.u; read = lambda a, n: bytes(u.mem_read(a, n)); out = ['results ' + ' '.join(map(str, s.results)), 'path ' + s.cstr(s.name)]
        fl = lambda b: ' '.join('%08x' % (x if x & 0x7fffffff <= 0x7f800000 else 0x7fc00000) for x in struct.unpack('<%dI' % (len(b) // 4), b)); off = lambda p: '-' if not p[0] else '%x:%x' % (p[1] & 0xffffffff, p[2])
        # placement groups
        P0 = s.q(s.entity + 0x2c0); T = s.q(s.entity + 0x2c8)
        if T:
            for i in range(s.i(T + 8)): out.append('plg %x %08x %d' % struct.unpack('<QIi', read(s.q(T + 0x10) + 16 * i, 16)))
        if P0:
            G = struct.unpack('<%dQ' % s.i(P0 + 0x38), read(s.q(P0 + 0x40), 8 * s.i(P0 + 0x38))); at = {g: i for i, g in enumerate(G)}
            for g in G:
                L = ['place %x %d' % (s.q(g + 0x10), at.get(s.q(g + 0x20), -1)), fl(read(g + 0x178, 0x30)), fl(read(g + 0x1a8, 0x30))]
                if s.q(g) == MOVING: L.append('moving %d %s' % (s.b(g + 0x220), fl(read(g + 0x224, 4)))); L += [fl(read(s.q(g + 0x218) + 0x30 * i, 0x30)) for i in range(s.i(g + 0x210))]
                out.append(' | '.join(L))
        # actors
        n = s.i(s.group + 0x10); B = read(s.units, UNIT * n); U = [B[UNIT * i:UNIT * i + UNIT] for i in range(n)]; pool = read(s.links, 0x20 * MAX_LINKS); idx = lambda a: (a - s.units) // UNIT if a else -1; sets = s.groups
        live = {g: i for i, (g, _) in enumerate(sets)}; ai = [s.q(s.q(s.q(s.ai + 8) + 8) + 8 * i) for i in range(s.i(s.q(s.ai + 8)))]; ais = {a: i for i, a in enumerate(ai)}
        for i, b in enumerate(U):
            w = lambda o: struct.unpack_from('<I', b, o)[0]; q = lambda o: struct.unpack_from('<Q', b, o)[0]; it = lambda o: '-' if not q(o) else '%x:%x' % (w(o + 8), b[o + 12])
            rest = bytearray(b)
            for o, m in KNOWN: rest[o:o + m] = bytes(m)
            assert rest == s.blank_rest, (i, rest.hex(' ', 4))
            L = ['actor %d' % i, s.actors[(q(0x18) - s.info) // INFO], s.cstr(q(0xf8)) if q(0xf8) else '', '%x %x %08x %08x' % (q(0x88), w(0x90), w(8), w(0xc)), fl(b[0x10:0x14]), fl(b[0x40:0x4c]), fl(b[0x4c:0x70]), fl(b[0x70:0x7c]),
                 'flags %x %x %x %x' % (w(0x14) & ~SAVE, w(0x94) & 0xffff, w(0x98) & ~RENDER, w(0x9c) & 0xffff), 'place %x' % s.q(s.q(s.placement + 0x78) + 8 * p) if (p := struct.unpack_from('<h', b, 0xac)[0]) >= 0 else 'place -', it(0xb0), it(0xc0),
                 'in %d %d %d' % (ais[q(0xd8)] if q(0xd8) else -1, live[q(0xe0)] if q(0xe0) else -1, live[q(0xe8)] if q(0xe8) else -1)]
            # links lie in one chain; an actor's end where the next one's begin
            k = w(0xf0); C = []
            while k != NO_LINK:
                k, _, a, c, name = struct.unpack_from('<IIQQQ', pool, 0x20 * k)
                if idx(a) != i: break
                C.append('%d %s' % (idx(c), s.cstr(name)))
            if C: L.append('to ' + ', '.join(C))
            k = w(0xf4); C = []
            while k != NO_LINK: _, k, a, _, name = struct.unpack_from('<IIQQQ', pool, 0x20 * k); k &= NO_LINK; C.append('%d %s' % (idx(a), s.cstr(name)))
            if C: L.append('from ' + ', '.join(C))
            out.append(' | '.join(L))
        T = s.q(s.entity + 0x298)
        if T: out.append('table ' + ' '.join('%x:%d' % struct.unpack('<Qi4x', read(T + 16 * i, 16)) for i in range(s.i(s.entity + 0x2a8))))
        # groups: those that were taken back are no longer in the list of the manager
        k = s.q(s.group + 0x20); kept = set()
        while k and k != s.group + 0x20: kept.add(k - 0x18); k = s.q(k)
        for i, (g, kind) in enumerate(sets):
            if g in kept: out.append('%s %d %d %d %d' % (kind, i, s.b(g + 0x2c) & 4, struct.unpack('<b', read(g + 0x2d, 1))[0], s.i(g + 8)))
        # rails
        R = s.rails; n = s.i(R + 0x20)
        for i in range(n):
            r = s.q(R + 8) + 0x48 * i
            if not s.b(r + 0x41): out.append('rail %x refused' % s.q(r)); continue
            out.append('rail %x %s %d %s %s' % (s.q(r), s.cstr(s.q(r + 8)), s.b(r + 0x40), off((s.q(r + 0x20), s.i(r + 0x28), s.b(r + 0x2c))), off((s.q(r + 0x30), s.i(r + 0x38), s.b(r + 0x3c)))))
            for j in range(s.i(r + 0x10)):
                p = s.q(r + 0x18) + 0x50 * j; out.append(' %x %s %s %s %s %s' % (s.q(p), s.cstr(s.q(p + 8)) if s.q(p + 8) else '', fl(read(p + 0x10, 12)), fl(read(p + 0x1c, 12)) if s.i(p + 0x1c) != 0x7fc00000 else ' '.join(['7fc00000'] * 3), off((s.q(p + 0x28), s.i(p + 0x30), s.b(p + 0x34))), off((s.q(p + 0x38), s.i(p + 0x40), s.b(p + 0x44)))))
        if n: out.append('rails ' + ' '.join('%x:%d' % struct.unpack('<Qi4x', read(s.q(R + 0x18) + 16 * i, 16)) for i in range(n)))
        todo = [s.q(s.actor_rails + 8)]; L = []
        while todo:
            a = todo.pop()
            if a: v = s.q(a + 32); L.append((s.q(a + 24), [(x - s.q(R + 8)) // 0x48 if x else -1 for x in struct.unpack('<%dQ' % s.i(v), read(s.q(v + 8), 8 * s.i(v)))])); todo += [s.q(a), s.q(a + 8)]
        out += ['on rails %x %s' % (h, ' '.join(map(str, v))) for h, v in sorted(L)]
        # groups with an AI
        for i, g in enumerate(ai):
            d = lambda a: s.cstr(s.q(a + 0x38)); out.append('ai %d %x %s | %s' % (i, s.q(g + 8), s.metas.get(g, '-'), d(s.q(g + 0x98)) if s.q(g + 0x98) else '-') + ''.join(' ' + d(s.q(s.q(g + 0xa8) + 8 * k)) for k in range(s.i(g + 0xa0))))
            out += [' ' + x for x in s.files_of.get(g, [])]
            if s.i(g + 0x10): out.append(' refs ' + ' '.join('%x:%d' % (s.q(a), idx(s.q(a + 8))) for a in (s.q(g + 0x18) + 0x18 * k for k in range(s.i(g + 0x10)))))
        return out + ['load ' + x for x in s.raw] + s.log
E = R = None
def start(prefix, sdk, infos, root): global E, R; P.load_image(prefix); R = Romfs(root); E = Banc(pickle.load(open(infos, 'rb')), R.tables()[0], R, open(sdk, 'rb').read())
def text(data, matrix=None): E.run(data, matrix); return '\n'.join(E.text())
def checked(data, matrix=None):
    x = text(data, matrix)
    if E.unknown - HARMLESS: raise Exception('calls the runner does not know: %s' % (E.unknown - HARMLESS))
    return x
def digest(t): return hashlib.sha256(t.encode()).digest()[:4]
def case(seed):
    global NAMES
    if NAMES is None: NAMES = banccases.names(E.infos)
    c = banccases.Case(seed, NAMES); d = P.byml(c.file())[0]; m = c.matrix()
    try: x = checked(d, m)
    except Exception as e: return '%d: %r' % (seed, e)
    return m, d, digest(x), x
NAMES = None
def work(L):
    out = []
    for i, m in L:
        try: out.append((i, digest(checked(R(m))), None))
        except Exception as x: out.append((i, bytes(4), '%s: %s' % (m, str(x)[:300])))
    return out

if __name__ == '__main__':
    # python bancexe.py <main121> <sdk121.bin> <infos.pickle> <romfs> <reference.bin> [every nth part]
    # python bancexe.py <main121> <sdk121.bin> <infos.pickle> <romfs> --text <folder> <map>...
    # python bancexe.py <main121> <sdk121.bin> <infos.pickle> <romfs> --cases <cases.gz> [folder for the text of each]
    a = sys.argv[1:5]; t = time.time()
    if sys.argv[5] == '--cases':
        with multiprocessing.Pool(8, start, a) as pool: res = pool.map(case, range(banccases.COUNT), 25)
        bad = [x for x in res if isinstance(x, str)]; banccases.write(sys.argv[6], [x[:3] for x in res if not isinstance(x, str)]) 
        if len(sys.argv) > 7: [open('%s/%d.txt' % (sys.argv[7], i), 'w', encoding='utf8', newline='\n').write(x[3]) for i, x in enumerate(x for x in res if not isinstance(x, str))]
        print(len(res), 'cases, %d the exe stops at' % len(bad), *sorted(bad)[:12], '%.0f s' % (time.time() - t), sep='\n')
    elif sys.argv[5] == '--text':
        start(*a)
        for m in sys.argv[7:]: x = checked(R(m)); open('%s/%s.txt' % (sys.argv[6], m.replace('/', '_')), 'w', encoding='utf8', newline='\n').write(x); print(m, digest(x).hex())
    else:
        M = Romfs(a[3]).maps(); size = {m: os.path.getsize('%s/%s.zs' % (a[3], m)) for m in M}; L = sorted(enumerate(M), key=lambda x: -size[x[1]])
        big = [x for x in L if size[x[1]] > 20000]; small = L[len(big):]; parts = [[x] for x in big] + [small[i::400] for i in range(400)]; every = int(sys.argv[6]) if len(sys.argv) > 6 else 1; parts = parts[::every]
        out = [bytes(4)] * len(M); bad = []
        with multiprocessing.Pool(12, start, a) as pool:
            for l in pool.imap_unordered(work, parts):
                for i, d, x in l:
                    out[i] = d
                    if x: bad.append(x)
        print(sum(map(len, parts)), 'maps,', len(bad), 'failed,', round(time.time() - t), 's'); print(*bad[:20], sep='\n')
        if every == 1 and not bad: open(sys.argv[5], 'wb').write(b''.join(out))
