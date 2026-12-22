# Puts actors together the way the TotK 1.2.1 exe does, by running its own code: GameActor's initializeActor_ makes the
# components, fills their slots, collects the blackboard tables and orders the initialization; its FormatRuntimePath and
# GameParameterTableComponent::loadComponents run too. Documents are loaded and linked by the exe as well (ppref.Reader).
# Not run: the initialize steps and postInitialize of the components, apart from the first step of those that ask for their
# document there. They need the rest of the game. They are recorded, and answered with "succeeded".
import sys, os, struct
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P, ppref
from ppexe import *

V_GAMEACTOR = 0x71042eba20                       # vtable of game::actor::GameActor
V_COMPONENT_NAME, V_STEPS = 0xc8, 0x40           # component vtable: getComponentName, number of initialize steps
INIT_ACTOR = 0x7100e58ce0                        # ActorBase::initializeActor_; GameActor's (0x7100e584fc) calls it, then keeps pointers to some components
INIT_ADDITIONAL = 0x7100d5e7bc                   # ActorBase::initializeAdditionalComponents_, which GameActor's calls first
LOAD_DOCUMENT = 0x71008942d8                     # pp::GeneralFormatMgr::loadDocumentImpl_(out x8, this, path, class name, ...)
BIND, BIND_WAIT = 0x7100787540, 0x71007bc5c4     # pp::GeneralFormatBinder::loadDocument(this, {kind, path, class name}), complete
LOAD_RAW = 0x71007b7070                          # ares::System::tryLoadAsyncImpl(this, binder, path, arg)
FORMAT_PATH = 0x7100810a6c                       # engine::util::FormatRuntimePath(out, path)
GPT_LOAD = 0x7100e89018                          # engine::component::GameParameterTableComponent::loadComponents
G_ACTOR_MGR = 0x710462e3f8                       # engine::actor::ActorMgr::sInstance; its resource heap at +0x40
G_ARES = 0x710462eeb8                            # ares::System::sInstance; its size tables from +0x5f0 on (none here)
G_CHEMICAL = 0x710462e038                        # chemical system, read while an emitter is made; tables (count, entries) at +0x40 and +0x60 of the object at +0x18
G_PHYSICS_HEAP = 0x71046186d8                    # table of the physics library's memory functions; the first is allocate(kind, size*, 0)
FACTORIES = (0x71045fe190, 0x71042eb9d8)         # component tables: engine, game (slots in this order)
ORDER_LIST = 0x7101409848                        # GameActor::getComponentOrderList
TABLES_DONE = 0x7100e598a8                       # in initializeActor_, after every getBlackboardTables; the list is at sp+0x1060
# the virtual calls to a component's initialize and postInitialize
C_INIT = (0x7100e59bf0, 0x7100d5f04c); C_POST = (0x7100e59bb8, 0x7100d5ee34)
AS, AS_INFO, PHYSICS, GPT = 8, 4, 10, 21
# components that ask for their document in the first initialize step, and do no more in it
NATIVE = {0, 2, 4, 5, 6, 7, 8, 11, 12, 13, 16, 17, 18, 20, 21, 22, 59, 67, 78, 158}
LOOK_IK_INITIALIZERS = ('Default', 'Area', 'Character', 'Arrow', 'ForbidAutoPlacementArea')     # phive::CreateGraphicsControllerSet 0x7100718520

class ActorExe(ppref.Reader):
    def __init__(s, schema):
        super().__init__(schema, False); u = s.u
        s.entries = []
        for f in FACTORIES:
            n, a = s.i(f), s.q(f + 8); s.entries += [struct.unpack('<3Q', u.mem_read(a + 24 * i, 24)) for i in range(n)]
        s.refs = [s.cstr(e[2]) for e in s.entries]; s.one = s.put(code(0x52800020, 0xd65f03c0)); ret = code(0xd65f03c0)
        for a in (LOAD_DOCUMENT, BIND, BIND_WAIT, LOAD_RAW): u.mem_write(a, ret)
        zero = lambda n: (a := s.alloc(n), u.mem_write(a, b'\0' * n))[0]
        s.sys = zero(0x1000); s.w(s.sys + 0x40, s.heap); s.w(s.q(G_ACTOR_MGR), s.sys); s.w(s.q(G_ARES), s.sys); s.w(s.sys + 0x600, s.sys + 0x5f8); s.w(s.sys + 0x648, s.sys + 0x640)
        c = zero(0x1000); t = zero(0x100); s.w(s.q(G_CHEMICAL), c); s.w(c + 0x18, t); s.w(t + 0x40, 64, zero(0x4000)); s.w(t + 0x60, 64, zero(0x4000))
        f = s.put(ret); s.w(s.q(G_PHYSICS_HEAP), f, f, 0); s.hook(f, s._allocate)
        s.hook(LOAD_DOCUMENT, s._load); s.hook(BIND, s._bind); s.hook(LOAD_RAW, s._raw); s.hook(INIT_ADDITIONAL, s._additional)
        s.hook(TABLES_DONE, s._tables)
        for a in C_INIT: s.hook(a, s._init)
        for a in C_POST: s.hook(a, s._post)
        u.ctl_flush_tb(); s.top = s.q(s.heap + 0x40); s.allowed = None
    def alloc(s, n): a = s.q(s.heap + 0x40) + 15 & ~15; s.w(s.heap + 0x40, a + n); return a     # the exe leaves the heap's end unaligned
    def hook(s, a, f): s.u.hook_add(UC_HOOK_CODE, lambda u, pc, z, ud: f(*[u.reg_read(X[i]) for i in range(9)]), begin=a, end=a)
    def find(s, path):
        if s.allowed is not None and path not in s.allowed: return 0
        d = s.docs.get(path, 0)
        if not d and path not in s.absent: s.want.append(path)
        return d
    # ---- the exe asks for something
    def _allocate(s, x0, x1, *a): s.u.reg_write(X[0], s.alloc(s.q(x1)))
    def _load(s, x0, x1, x2, x3, x4, x5, x6, x7, x8): s.w(x8, s.find(s.cstr(s.q(x1)) + '.' + s.cstr(s.q(x2)) + '.bgyml'))
    def _bind(s, x0, x1, *a):
        p = s.cstr(s.q(x1 + 8)); p += '.%s.bgyml' % s.cstr(s.q(x1 + 16)) if s.b(x1) == 2 else ''
        s.asked.append(p); p = ppref.resource_path(p); s.w(x0 + 0x18, s.find(p) if p else 0)
    def _raw(s, x0, x1, x2, *a): s.raw.append(s.cstr(s.q(x2)))
    def _tables(s, *a):
        l = s.u.reg_read(UC_ARM64_REG_SP) + 0x1060; s.tables = [s.cstr(s.q(s.q(l) + 0x110 * i)) for i in range(s.i(l + 0x10))]
    def owner(s, i): return s.b(s.q(s.actor + 0x238) + i)
    def slot(s, c):
        """The slot that owns a component."""
        at = [i for i, x in enumerate(s.slots()) if x == c]; return next((i for i in at if s.owner(i) == i), at[0])
    def slots(s): return struct.unpack('<%dQ' % len(s.entries), s.u.mem_read(s.q(s.actor + 0x228), 8 * len(s.entries)))
    def _init(s, x0, x1, x2, *a):
        k = s.slot(x0); s.steps.append((k, x2 & 0xffffffff))
        if k not in NATIVE or x2 & 0xffffffff and k != GPT: s.u.reg_write(X[8], s.one)
    def _post(s, x0, *a):
        k = s.slot(x0); s.steps.append((k, 'post'))
        if k != GPT: s.u.reg_write(X[8], s.one)
    def _additional(s, *a):
        """What the skipped initialization would have left in the components that the rest looks at."""
        c = s.slots()
        if c[AS]: x = s.alloc(0x40); s.w(x + 0x18, 1); s.w(c[AS] + 0x18, x)
        if c[AS_INFO]: s.w(c[AS_INFO] + 0x10, s.as_info)
        if c[PHYSICS]:
            x = s.alloc(0x200); s.u.mem_write(x, b'\0' * 0x200); s.w(c[PHYSICS] + 0x20, x)
            if s.look_ik is not None: y = s.alloc(0x40); s.u.mem_write(y, b'\0' * 0x40); s.w(x + 0x158, y); s.u.mem_write(y + 0x30, struct.pack('<i', s.look_ik))
    # ---- running it
    def attempt(s, name):
        """One run. s.want: the documents it asked for that are not loaded yet."""
        s.want = []; s.asked = []; s.raw = []; s.steps = []; s.tables = []; u = s.u
        a = s.actor = s.alloc(0x700); u.mem_write(a, b'\0' * 0x700); pre = s.alloc(0x200); u.mem_write(pre, b'\0' * 0x200)
        s.w(a, V_GAMEACTOR); s.w(a + 0x218, s.put(name.encode() + b'\0')); s.w(a + 0x370, pre); s.w(pre + 0x18, s.sys)
        return s.call(INIT_ACTOR, a, s.heap) & 1
    def assemble(s, name, data):
        """data: path -> bytes or None, for the paths in s.allowed (None: any). True if the exe made the actor."""
        if not s.room(): s.reset()
        s.absent = set(); s.as_info = 0; s.look_ik = None
        while True:
            r = s.attempt(name); want = set(s.want)
            for p in want:
                if not s.load(p, data): s.absent.add(p)
            if not want and not s.settle(data): return bool(r)
    def settle(s, data):
        """Fills in what _additional needs from this actor's documents. True if that calls for another run."""
        c = s.slots() if s.q(s.actor + 0x228) else [0] * len(s.entries); info = 0; n = None
        if c[AS_INFO]: info = s.docs.get(ppref.resource_path(s.path(c[AS_INFO])) or '', 0)
        if info and s.rec(s.q(info + 0x150))[0] != 'engine__component__ASInfo': info = 0     # its first step refuses those
        if c[PHYSICS]:
            d = s.docs.get(ppref.resource_path(s.path(c[PHYSICS])) or '', 0)
            p = ppref.resource_path(s.format(s.merged(d, 'engine__component__PhysicsParam', 'ControllerSetPath'))) if d else None
            if p and p not in s.absent and (s.allowed is None or p in s.allowed):
                d = s.docs.get(p, 0) or s.load(p, data)
                if not d: s.absent.add(p)
                elif s.merged(d, 'phive__ControllerSetParam', 'InitializerName') in LOOK_IK_INITIALIZERS: n = s.count(d, 'LookIKControllerNamePathAry')
        r = (info, n) != (s.as_info, s.look_ik); s.as_info, s.look_ik = info, n; return r
    def merged(s, doc, cls, name):
        o = s.q(doc + 0x150)
        if s.rec(o)[0] != cls: return ''
        return next(s.cstr(s.q(x[1])) for x in s.getters(o, V_FORMAT_PROPS) if s.cstr(x[0]) == name)
    def count(s, doc, name): return next(s.i(x[1] + 8) for x in s.getters(s.q(doc + 0x150), V_FORMAT_COMPOSITES) if s.cstr(x[0]) == name)
    def format(s, path, size=256):
        o = s.alloc(size + 16); s.w(o, o + 12); s.u.mem_write(o + 8, struct.pack('<i', size)); s.u.mem_write(o + 12, b'\0' * size)
        a = s.alloc(16); s.w(a, s.put(path.encode() + b'\0')); s.call(FORMAT_PATH, o, a); return s.cstr(o + 12)
    def reference(s, c): return s.cstr(s.q(c + 8))
    def path(s, c): return s.format(s.reference(c))

    # ---- text, the same as ActorCheck.cs makes
    def text(s, ok):
        if not s.q(s.actor + 0x228): return 'none'
        c = s.slots(); n = s.b(s.actor + 0x250); out = ['made' if ok else 'refused']
        out += ['%d=%d %s %s' % (i, s.owner(i), s.name(x), s.reference(x)) for i, x in enumerate(c) if x]
        out.append('order ' + ' '.join(map(str, s.u.mem_read(s.q(s.actor + 0x248), n))))
        out.append('steps ' + ' '.join('%d.%s' % x for x in s.steps))
        out += ['table ' + t for t in s.tables]
        out += ['load ' + p for p in sorted({ppref.resource_path(p) for p in s.asked} - {None})]     # a name that is not one of a document loads nothing
        out += ['raw ' + p for p in sorted(set(s.raw))]
        if c[GPT]:
            for i in range(s.i(c[GPT] + 0x30)):
                e = s.q(s.q(c[GPT] + 0x38) + 8 * i); d = s.q(e + 8); out.append('param %08x %s' % (s.i(e) & 0xffffffff, s.cstr(s.q(d + 0x38)) if d else '-'))
        return '\n'.join(out)
    def name(s, c): return s.cstr(s.vcall(c, V_COMPONENT_NAME))
