# Reads the effect and sound links (ELink2/*.belnk, SLink2/*.bslnk) and the tables of their properties with the code of the TotK 1.2.1 exe itself.
# Shared by linkexe.py and linkcases.py.
# Run by the exe: the constructors of xlink2::SystemELink, SystemSLink and User, System::loadResource, the maker of the property tables and lists with the list of
# the program's own enums, setupGlobalPropertyDefinitions, setPropertyDefinition, UserResource::setupRomResourceParam_ with all behind it, the getters of parameters,
# the choice of all kinds of containers, and the triggers of properties. The triggers of actions are only set up.
# Stood in for: the memory manager, effects and sounds themselves (what is started is written down), and the instance of a user with its values.
import os, sys, struct, math
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
P.HEAP_SIZE = 0x10000000
from ppexe import *

ELINK, SLINK, G_ELINK, G_SLINK, LOAD, USER, MAKE_TABLE, SET_PROPERTY = 0x7100df35a8, 0x7100f2a574, 0x710462f2a8, 0x710462f2b0, 0x7100f29a64, 0x7100d77968, 0x7100d77a94, 0x71007b0eb4
SETUP_INSTANCE, INSTANCE, CALC, SEARCH, ENTRY, OVERWRITE, ASSET_PARAM = 0x7100d77bd4, 0x7100d773a0, 0x7100a3f288, 0x7100d1bd84, 0x7100afd150, 0x7102291030, 0x71022929c4
INSTANCE_VT = {'E': 0x710463dc50, 'S': 0x710463dcc0}
ASSET_NAME = {'E': 0x7102290b38, 'S': 0x7100ef8d10}
GET = {'int': 0x71008ef9ac, 'float': 0x71007af690, 'bool': 0x710087ae98, 'string': 0x7100ec7540}
# starts of the containers, by type and by whether they go by a property
START = {(0, 0): 0x71022996c0, (1, 0): 0x7102298314, (2, 0): 0x7100f25b5c, (3, 0): 0x7102297804, (3, 1): 0x7100b27278, (4, 0): 0x7102299628, (5, 0): 0x71011f5800, (6, 0): 0x7102297f70}
EMIT_SOUND, FIND_SOUND, G_SOUND = 0x7100ef7638, 0x71007c3428, 0x7104634d68
BONES = 0x7100c1933c, 0x7100dfcd40           # looks up the bones of the actor's model
EMITTER_SET = 0x7102291a94                   # looks for an effect among the particle files that are loaded
SDK, SDK_MATH = 0x7800000000, {'sinf': 0x5ab310, 'cosf': 0x5a58d0, 'powf': 0x5aac30, 'sqrtf': 0x5af0a0}      # the console's own library
QUIET = 0x7100ef8cc4, 0x7100ef8ce8, 0x7102299698, 0x7100f264f4         # messages
SETUP, IS_LOOP_S, GLOBALS = 0x7100d783ac, 0x71007cfce8, 0x7100ce61b4
CHOICES = 0x710110c7d4       # makes the memory of the sounds that were taken last, as game::sound::GameSoundModule::prepare_ does: 0x400
G_MODULE, ENUMS, TABLE, LIST = 0x7104634d28, 0x71012e0a8c, 0x710109d048, 0x710109ca58
FLOAT, SWITCH, GRID, BLEND, RANDOM, RANDOM2, CREATE, CREATE_CHILD, HISTORY, KEEP = 0x71007af848, 0x71007c6ae8, 0x7100bc4c44, 0x7100f41188, 0x7102298314, 0x7100f25b5c, 0x7100b27440, 0x7100b273c8, 0x7100f26424, 0x7100f265c8
CRC, PROPERTY_CTRL, EMIT, FADE = 0x71008e3cf8, 0x7100d799a8, 0x7100a3f778, 0x7100f26a28
f32 = lambda v: struct.unpack('<f', struct.pack('<I', v & 0xffffffff))[0]
bits = lambda v: struct.unpack('<I', struct.pack('<f', v if abs(v) < 3.4028235677973366e38 or v != v else math.copysign(math.inf, v)))[0]

class Links(Exe):
    LIMIT = 30000000
    def __init__(s, sdk=None):
        super().__init__(); s.log = []; s.hash = None; s.register()
        if sdk:
            d = open(sdk, 'rb').read(); s.u.mem_map(SDK, len(d) + 0xfff & ~0xfff); s.u.mem_write(SDK, d)
            for n, a in SDK_MATH.items():
                for o in P.imports.get(n, ()): s.w(BASE + o, SDK + a)
        def crc(u, a, z, d):
            if s.hash is not None: u.reg_write(X[0], s.hash); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        s.u.hook_add(UC_HOOK_CODE, crc, begin=CRC, end=CRC)
        for a in (IS_LOOP_S, FADE, EMITTER_SET) + BONES + QUIET: s.hook(a, lambda *_: 0)
        # what a container starts: its address and its share
        s.chosen = []; one = s.put(code(0x52800020, 0xd65f03c0)); vt = s.put(struct.pack('<16Q', *[one] * 16)); s.child = s.zero(0x80); s.w(s.child, vt)
        def create(event, entry, *_): s.chosen.append((entry, s.u.reg_read(UC_ARM64_REG_S0) & 0xffffffff)); return s.child
        s.hook(CREATE, create); s.hook(EMIT, lambda ctrl, kind, i, *_: s.log.append(i & 0xffffffff))
        s.sound = None
        def find(m, n, info, name, *_): s.sound = s.cstr(s.q(name)); return 0
        s.hook(FIND_SOUND, find); g = s.zero(0x100); s.w(s.q(G_SOUND), g); s.w(g + 0x40, g)
    def hook(s, at, f):
        def on(u, a, z, d): r = f(*[u.reg_read(x) for x in X[:6]]); u.reg_write(X[0], (r or 0) & 0xffffffffffffffff); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        s.u.hook_add(UC_HOOK_CODE, on, begin=at, end=at)
    def _stub(s, u, a, z, ud):
        n = s.names.get(a) or ''; x = [u.reg_read(X[i]) for i in range(3)]
        if n == 'strnlen': r = min(len(s.whole(x[0])), x[1])
        elif n == 'strncmp': p, q = [(s.whole(x[i]) + b'\0')[:x[2]] for i in (0, 1)]; r = (p > q) - (p < q)
        else: return Exe._stub(s, u, a, z, ud)
        u.reg_write(X[0], r & 0xffffffffffffffff)
    def whole(s, a):
        out = b''
        while b'\0' not in out: n = a + len(out); out += bytes(s.u.mem_read(n, min(64, 0x1000 - n % 0x1000)))
        return out[:out.index(b'\0')]
    def cstr(s, a): return s.whole(a).decode('utf-8', 'replace')
    def zero(s, n): a = s.alloc(n); s.u.mem_write(a, bytes(n)); return a
    def text(s, t): return s.put((t if isinstance(t, bytes) else t.encode()) + b'\0')
    def word(s, a, *v): s.u.mem_write(a, struct.pack('<%dI' % len(v), *[x & 0xffffffff for x in v]))
    def call(s, f, *a, floats=()):
        for i, v in enumerate(a): s.u.reg_write(X[i], v & 0xffffffffffffffff)
        for i, v in enumerate(floats): s.u.reg_write(UC_ARM64_REG_S0 + i, v)
        s.u.reg_write(UC_ARM64_REG_SP, STACK + 0x1ff000); s.u.reg_write(UC_ARM64_REG_LR, RET)
        try: s.u.emu_start(f, RET, count=s.LIMIT)
        except UcError as e: raise Exception('%s: %s, pc %x' % (e, s.why, s.u.reg_read(UC_ARM64_REG_PC)))
        if s.u.reg_read(UC_ARM64_REG_PC) != RET: raise Exception('goes on for ever')
        return s.u.reg_read(X[0])
    # ---- the module with property tables
    def module(s):
        m = s.zero(0x200); s.w(s.q(G_MODULE), m); n = 64; nodes = [s.zero(0x28) for _ in range(n)]
        for a, b in zip(nodes, nodes[1:] + [0]): s.w(a, b)
        s.word(m + 0x20, 0, n); s.w(m + 0x28, s.zero(8 * n), nodes[0]); s.m = m; s.call(ENUMS)
        return s.i(m + 0x20)
    def iter(s, d, o, t): a = s.zero(16); s.w(a, d); s.word(a + 8, o); s.u.mem_write(a + 12, bytes([t])); return a
    def rows(s, d):
        """The rows of a table (rstbl.byml) with one more list in each: name, bytes of the file in memory, where the list is, its type."""
        a = s.put(d); ks, ss, root = struct.unpack_from('<III', d, 4)
        def tab(o): n = struct.unpack_from('<I', d, o)[0] >> 8; return [a + o + struct.unpack_from('<I', d, o + 4 + 4 * i)[0] for i in range(n)], n
        K, S = tab(ks)[0], tab(ss)[0]; n = struct.unpack_from('<I', d, root)[0] >> 8; first = root + 4 + (n + 3 & ~3)
        for i in range(n):
            o = struct.unpack_from('<I', d, first + 4 * i)[0]; r = {}
            for k in range(struct.unpack_from('<I', d, o)[0] >> 8): x, v = struct.unpack_from('<II', d, o + 4 + 8 * k); r[s.cstr(K[x & 0xffffff])] = x >> 24, v
            t, v = r['__RowId']; yield S[v], a, *next((r[k][1], r[k][0]) for k in r if k != '__RowId')
    def tables(s, tables, lists):
        """tables, lists: the two files. s.lists: name -> list."""
        L = []; s.tab = {}
        for name, a, o, t in s.rows(tables):
            p = s.zero(0x20); n = s.zero(8); s.w(n, name); s.call(TABLE, p, n, s.iter(a, o, t), s.heap); L.append((s.i(p) & 0xffffffff, p)); s.tab[s.cstr(name)] = p
        L.sort(); s.word(s.m + 0x80, len(L), len(L)); s.w(s.m + 0x88, s.put(struct.pack('<%dQ' % len(L), *[p for _, p in L]))); s.lists = {}
        for name, a, o, t in s.rows(lists): p = s.zero(0x40); n = s.zero(8); s.w(n, name); s.call(LIST, p, n, s.iter(a, o, t), s.heap); s.lists[s.cstr(name)] = p
    def properties(s, l): return s.addresses(s.q(l + 0x20), s.i(l + 0x18)) if l else []
    def addresses(s, a, n): return list(struct.unpack('<%dQ' % n, s.u.mem_read(a, 8 * n))) if n > 0 else []
    def property(s, p):
        if not p: return '-'
        t = s.i(p + 0x58); a, b = struct.unpack('<II', s.u.mem_read(p + 0x60, 8)); o = '%s %d' % (s.cstr(s.q(p + 8)), t)
        if t: return o + ' %08x %08x' % (a, b)
        e = s.q(p + 0x68); return o + ' %d' % b + ''.join(' %s=%d' % (s.cstr(s.q(e + 16 * i)), s.i(e + 16 * i + 8)) if s.q(e + 16 * i) else ' -' for i in range(b))
    # ---- the systems and the files
    def systems(s):
        s.system = {}
        for kind, make, g in ('E', ELINK, G_ELINK), ('S', SLINK, G_SLINK):
            o = s.zero(0x1400); s.call(make, o); s.w(s.q(g), o); s.system[kind] = o; n = 8; s.hook(s.q(s.q(o) + 0x38), lambda *_: s.child)       # the lock: anything with functions that do nothing
            r = s.zero(0x700); L = [s.zero(0xa0) for _ in range(n)]
            for a, b in zip(L, L[1:] + [0]): s.w(a, b)
            s.word(r + 0x10, 0, n); s.w(r + 0x18, s.zero(8 * n), L[0]); s.w(o + 8, r)
        s.call(CHOICES, s.system['S'], s.heap, 0x400); assert s.i(s.q(s.system['S'] + 0x8f8) + 12) == 0x800
    def forget(s): "the last choices of sounds"; t = s.q(s.system['S'] + 0x8f8); s.u.mem_write(s.q(t), bytes(8 * s.i(t + 12))); s.word(t + 8, 0); s.word(t + 16, 0xffffff00)
    def set_globals(s, kind, l): L = s.properties(l); s.call(GLOBALS, s.system[kind], len(L), s.q(l + 0x20), s.heap)
    def load(s, kind, d): s.file = s.put(d); return s.call(LOAD, s.system[kind], s.file) & 1
    def built_in(s):
        """The names that the program itself has for the values of some properties: hash of the table, hash of the name, name, name=number."""
        for i in range(s.i(s.m + 0x20)):
            a = s.q(s.q(s.m + 0x28) + 8 * i); h = struct.unpack('<II', s.u.mem_read(a, 8)); d = s.call(s.q(s.q(a + 8)), a + 8, s.heap); w = s.property(d).split(' '); assert w[1] == '0'
            yield '\t'.join(['%08x' % h[0], '%08x' % h[1], w[0]] + w[3:])
    def hold(s): s.mark = s.q(s.heap + 0x40)
    def reset(s): a = s.q(s.heap + 0x40); s.u.mem_write(s.mark, bytes(max(a - s.mark, 0))); s.w(s.heap + 0x40, s.mark)
    def randoms(s, kind, *four): s.word(s.system[kind] + 0x8d8, *four)
    def definition(s, name, type): p = s.zero(0x70); t = s.text(name); s.w(p + 8, t); s.word(p + 0x10, len(name) + 1); s.word(p + 0x58, type); return p
    # ---- a user
    def user(s, kind, hash, definitions, slots):
        """A user with its definitions of properties and the names of its slots for actions: User, UserInstance::UserInstance and setupResource."""
        o = s.system[kind]; u = s.zero(0x200); s.call(USER, u, s.text('user'), s.heap, o, 0); s.call(MAKE_TABLE, u, len(definitions))
        for i, d in enumerate(definitions): s.call(SET_PROPERTY, u, i, d)
        s.u.mem_write(u + 0x46, struct.pack('<H', len(slots))); s.w(u + 0x58, s.put(struct.pack('<%dQ' % (len(slots) + 1), *[s.text(x) for x in slots], 0)))
        a = s.zero(0x100); i = s.zero(0x200); s.call(INSTANCE, i, a, o, u, s.heap); s.w(i, s.q(INSTANCE_VT[kind]) + 0x10); s.hash = hash
        node = i + s.i(u + 0x34); old = s.q(u + 0x20); s.w(u + 0x20, node); s.w(node, old, u + 0x20); s.w(old + 8, node); s.word(u + 0x30, 1)       # into its list of instances, as createUserInstance does
        try: s.call(SETUP_INSTANCE, i, s.heap)
        finally: s.hash = None
        s.instance = i; s.resource = s.q(u + 0x18); s.param = s.q(s.resource + 0x20); s.accessor = s.vcall(s.resource, 0x10); s.event = s.zero(0x100); s.w(s.event + 0x28, i); s.word(s.event + 0x60, -1); s.kind = kind; s.types = [s.i(d + 0x58) if d else -1 for d in definitions]; return s.param
    def set_values(s, values):
        """The bits of the values, by the places of the properties."""
        t = s.q(s.instance + 0x98); r = s.q(s.instance + 0xa0)
        for i, v in enumerate(values):
            if s.types[i] < 3: s.word(t + 4 * i, v)
            else: s.w(r + 8 * s.i(t + 4 * i), s.put(struct.pack('<I', v)))
    def set_globals_values(s, kind, values): s.word(s.q(s.system[kind] + 0x48), *values)
    def set_actions(s, hashes):
        c = s.q(s.instance + 0xb8); t = s.q(c + 0x38); assert s.i(c + 0x30) == len(hashes)
        for i, h in enumerate(hashes):
            if s.q(t + 8 * i): s.word(s.q(t + 8 * i) + 0x20, h or 0)
        return [bool(p) for p in s.addresses(t, len(hashes))]
    def choose(s, entry, start):
        s.chosen = []; c = s.zero(0x60); s.w(c + 8, entry, s.event); s.word(c + 0x2c, 0x3f800000); s.call(start, c); return s.chosen
    def triggered(s, values, global_values):
        """The numbers of the triggers of properties that start something: PropertyTriggerCtrl::calc after a change of the value."""
        c = s.q(s.instance + 0xb8); out = []; states = s.q(c + 0x18)
        for at, V in (c + 0x40, values), (c + 0x50, global_values):
            for i, p in enumerate(s.addresses(s.q(at + 8), s.i(at))):
                if not p: continue
                for k in range(s.i(c + 0x10)): s.u.mem_write(states + 0x20 * k + 0x1c, b'\0')
                s.word(p + 0x24, V[i] ^ 0x40000000); s.u.mem_write(p + 0x28, b'\0'); s.log = []; s.call(CALC, p); out += s.log
        return sorted(out)
    def get(s, what, entry, i, standard):
        r = s.call(GET[what], s.accessor, i - standard & 0xffffffff, entry, s.instance, s.event)
        return s.u.reg_read(UC_ARM64_REG_S0) & 0xffffffff if what == 'float' else s.cstr(r) if what == 'string' else r & (1 if what == 'bool' else 0xffffffff)
    def emit_sound(s, entry):
        e = s.zero(0x100); s.w(e + 0x18, s.event, s.instance, entry); s.sound = None; s.call(EMIT_SOUND, e); return s.sound
if __name__ == '__main__':      # links.py <prefix of the exe> <LinkEnums-1.2.1.txt>
    P.load_image(sys.argv[1]); C = Links(); C.module(); open(sys.argv[2], 'w', encoding='utf-8', newline='\n').write('\n'.join(C.built_in()) + '\n')
