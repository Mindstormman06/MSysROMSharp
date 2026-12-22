# Reads parameter documents the way the TotK 1.2.1 exe does, by running it: T::create, loadBgyml, resolveParent (with the
# exe's own "$parent" path handling), then its getters. Writes, for each document, a hash of the text form that
# ParamCheck.cs also makes: every member, in the exe's order; "=" after a name if some file sets it, "~" if it is a default.
#   - Whether a member is set, and by which object, is read from the presence bytes along the parent links.
#   - What it reads as comes from the exe's getters (formatProps, formatComposites); both must agree, and a member nobody
#     sets must read as in an empty object of the class.
#   - Defaults of fixed-size value lists and enum-keyed value maps are replaced by marker values first, so that an entry the
#     exe did not take from the file is recognizable. In the text it is the default that was there, after "~" if the file lacks
#     the entry and "!" if the exe refused it. --unmarked leaves the defaults alone and those signs out.
# Usage: python ppref.py <image prefix> <documents.pkl from collect.py> <out.bin> [processes] [every nth chunk]
#        python ppref.py <image prefix> <documents.pkl> --text <resource path>...
#        python ppref.py <image prefix> <documents.pkl> --unmarked [processes] [every nth chunk]    compares both ways of reading
import sys, struct, hashlib, pickle, multiprocessing, collections, os, time
import ppexe as P
from ppexe import *
P.HEAP_SIZE = 0x10000000

GF_MGR, LOAD_DOC = 0x710462e548, 0x71008958c0    # pp::GeneralFormatMgr::sInstance, loadAndInitializeDocument(this, path)
HANDLES, FREE_HANDLE, HANDLE_COUNT = 0x710471a700, 0x710471a708, 0x60000
MAP_AT = 0x71006d5c30
MARK = 0x7fbadbad; MARK_STR = '\1'; MARK_BOOL = 0xee

def read_schema(path):
    cls = {}; enums = {}
    for l in open(path, encoding='utf8'):
        f = l.rstrip('\n').split('\t')
        if f[0] == 'E': enums['e' + f[1]] = [p.split('=') for p in f[2].split(' ')]
        elif f[0] == 'T': cls[f[1]] = cur = {}
        elif f[0][0] != '#': cur[f[1]] = [f[0]] + f[2:3 if f[0] == 'prop' else 5]   # without the defaults: those come from the exe
    return cls, enums

def resource_path(p):
    """The document a path names (GeneralFormatLoadUnit::prepareImpl_ 0x710249c074), or None."""
    p = p[5:] if p.startswith('Work/') else p[1:] if p[:1] in ('/', '?') else p
    a = p.split('/')[-1].split('.')
    return p[:p.rindex('.') + 1] + 'bgyml' if p.count('.') >= 2 else None

class Reader(Exe):
    def __init__(s, schema, marked=True):
        super().__init__(); s.marking = s.signs = marked; s.old = {}; s.cls, s.enums = schema; s.fac = s.register(); s.recs = {}; s.defaults = {}; s.docs = {}; s.miss = None; s.loading = []; s.problems = []
        for a in LOG: s.u.mem_write(a, code(0xd65f03c0))
        mgr = s.alloc(0x100); cb = s.alloc(0x100); vt = s.alloc(0x100); one = s.alloc(16); s.u.mem_write(one, code(0xd2800020, 0xd65f03c0)); zero = s.alloc(16); s.u.mem_write(zero, code(0xd2800000, 0xd65f03c0))
        s.w(cb, vt); [s.w(vt + 8 * i, one if i == 7 else zero) for i in range(32)]   # may load: yes; drop a document: never
        s.w(s.q(GF_MGR), mgr); s.w(mgr + 0x18, cb); s.u.mem_write(LOAD_DOC, code(0xd65f03c0)); s.warned = 0
        def load_doc(u, a, z, ud):
            p = resource_path(s.cstr(s.q(u.reg_read(X[1])))); d = s.docs.get(p, 0)
            if not d and p not in s.absent: s.miss = p
            u.reg_write(X[0], d)
        def warn(u, a, z, ud): s.warned += 1
        s.u.hook_add(UC_HOOK_CODE, load_doc, begin=LOAD_DOC, end=LOAD_DOC); s.u.hook_add(UC_HOOK_CODE, warn, begin=WARN, end=WARN); s.u.ctl_flush_tb()
        s.empty = s.put(b'\0' * 16); s.empty_str = s.alloc(16); s.w(s.empty_str, s.empty); s.mark_str = s.put(MARK_STR.encode() + b'\0')
        s.handles = s.alloc(16 * HANDLE_COUNT); s.handle_init = b''.join(struct.pack('<QII', 0, i + 1, 1) for i in range(HANDLE_COUNT)); s.absent = set(); s.top = 0
        s.reset(); known = set()
        for f in s.fac.values(): known.add(s.rec(s.call(f, s.heap))[0])     # also marks the defaults, before any document is loaded
        assert known == set(s.cls)
        s.top = s.q(s.heap + 0x40)
    def reset(s):
        if s.top: s.w(s.heap + 0x40, s.top)
        s.docs = {}; s.texts = {}; s.u.mem_write(s.handles, s.handle_init); s.w(HANDLES, s.handles, s.handles)
    def room(s):
        used = s.q(s.heap + 0x40) - HEAP; h = (s.q(FREE_HANDLE) - s.handles) // 16
        return used < P.HEAP_SIZE * 3 // 4 and h < HANDLE_COUNT * 3 // 4

    # ---- objects
    def rec(s, o):
        """Where the class of an object keeps its members: offsets, from the exe's own visitors."""
        vt = s.q(o); r = s.recs.get(vt)
        if r: return r
        name = s.cstr(s.vcall(o, V_CLASSNAME)); sch = s.cls[name]; slots = {g[0]: g[7] - o for g in s.members(o, V_EMBEDS)}
        props = [(s.cstr(g[0]), g[2] - o, g[8][1] - o) for g in s.members(o, V_PROPS)]; comps = []
        for g in s.members(o, V_COMPOSITES):
            k = s.cstr(g[0]); sl = slots.get(g[0]); m = sch[k]
            if m[0] == 'struct': assert s.q(o + sl) == g[5]
            else: s.mark(g[5], m)
            comps.append((k, g[2] - o, sl if m[0] == 'struct' else g[5] - o, m))
        assert [p[0] for p in props] + [c[0] for c in comps] == list(sch), name
        r = s.recs[vt] = (name, [(k, a, b, sch[k][1]) for k, a, b in props], comps, {k: (a, b) for k, a, b in props}, {k: (a, b, m) for k, a, b, m in comps}); return r
    def mark(s, c, m):
        """Puts marker values in place of a container's defaults."""
        cfg = s.settings(c, m)
        if not cfg or cfg in s.old: return
        t = m[3]; s.old[cfg] = s.val(t, cfg + (8 if m[0] == 'proplist' or t == 'str' else 4))
        if not s.marking: return
        if m[0] == 'proplist':
            s.u.mem_write(cfg + 8, {'str': struct.pack('<Q', s.mark_str), 'bool': bytes([MARK_BOOL])}.get(t, struct.pack('<I', MARK) * (s.unit(t) // 4)))
        else:
            if t == 'str': s.w(cfg + 8, s.mark_str)
            else: s.u.mem_write(cfg + 4, struct.pack('<I', MARK) if t != 'bool' else bytes([MARK_BOOL]))
    def settings(s, c, m):
        """Address of the settings, with the default in them, of a container that has one."""
        return s.q(c + 8) if m[0] == 'proplist' and int(m[2]) > 0 else s.q(c + s.enum_layout(m)[2]) if m[0] == 'propenummap' else 0
    def unit(s, t): return SIZE.get(t, 4)
    def enum_layout(s, m):
        t = m[3]; n = len(s.enums[m[2]]); st = {'str': 16, 'bool': 2}.get(t, 8); return st, s.unit(t), 8 + st * n + -(st * n) % 8
    def parent(s, o):
        d, h, g = struct.unpack('<QQI', s.u.mem_read(o + 0x10, 20))
        return s.q(h) if d and h and s.i(h + 0xc) == g else 0

    # ---- text
    def val(s, t, a):
        if t == 'bool': return str(s.b(a))
        if t == 'str': return '"%s"' % s.cstr(s.q(a))
        if t in ('s32',) or t[0] == 'e': return str(s.i(a))
        if t == 'u32': return str(s.i(a) & 0xffffffff)
        if t == 'u64': return str(s.q(a))
        if t == 'f32': return '%08x' % (s.i(a) & 0xffffffff)
        if t[0] == 'i': return '/'.join(map(str, struct.unpack('<%di' % (SIZE[t] // 4), s.u.mem_read(a, SIZE[t]))))
        if t in SIZE: return '/'.join('%08x' % x for x in struct.unpack('<%dI' % (SIZE[t] // 4), s.u.mem_read(a, SIZE[t])))
        ty, mx, d = s.curve(a); return '/'.join([ty, '%08x' % mx] + ['%08x' % x for x in d])
    def entry(s, t, a, sign, c, m):
        """An entry of a container with a default."""
        return (sign if s.signs else '') + s.old[s.settings(c, m)] if s.marking and s.marked(t, a) else s.val(t, a)
    def marked(s, t, a): return s.cstr(s.q(a)) == MARK_STR if t == 'str' else s.b(a) == MARK_BOOL if t == 'bool' else s.i(a) == MARK
    def tree(s, c):
        """Entries of a map's own tree: {hash: node}."""
        out = {}; todo = [s.q(c + 8)]
        while todo:
            n = todo.pop()
            if n: l, r, _, h = struct.unpack('<4Q', s.u.mem_read(n, 32)); out[h] = n; todo += [l, r]
        return out
    def text(s, o):
        name, props, comps, _, _ = s.rec(o); chain = [o]
        while True:
            p = s.parent(chain[-1])
            if not p: break
            chain.append(p)
        recs = [s.rec(p) for p in chain]; out = [name, '(']; g = s.getters(o, V_FORMAT_PROPS)
        assert [s.cstr(x[0]) for x in g] == [p[0] for p in props], name
        for (k, _, _, t), x in zip(props, g):
            for p, r in zip(chain, recs):
                if k not in r[3]: p = 0; break
                if s.b(p + r[3][k][0]) & 1: break
            else: p = 0
            v = s.val(t, x[1])
            if p:
                if x[1] != p + r[3][k][1]: raise Exception('%s.%s: getter address %x, stored %x' % (name, k, x[1], p + r[3][k][1]))
            elif s.default(name, k) != v: raise Exception('%s.%s: unset, reads %s, default %s' % (name, k, v, s.default(name, k)))
            out.append('%s%s%s;' % (k, '=' if p else '~', v))
        g = s.getters(o, V_FORMAT_COMPOSITES); assert [s.cstr(x[0]) for x in g] == [c[0] for c in comps], name
        for (k, _, _, m), x in zip(comps, g):
            for p, r in zip(chain, recs):
                if k not in r[4]: p = 0; break
                a, b, _ = r[4][k]
                if s.b(p + a) & 1: break
            else: p = 0
            if p:
                c = s.q(p + b) if m[0] == 'struct' else p + b
                if c != x[1]: raise Exception('%s.%s: getter object %x, stored %x' % (name, k, x[1], c))
            out.append('%s%s%s;' % (k, '=' if p else '~', s.composite(x[1], m)))
        out.append(')'); return ''.join(out)
    def default(s, cls, k):
        d = s.defaults.get(cls)
        if d is None:
            o = s.call(s.fac[hash64(cls.encode())], s.heap); s.call(INIT_DEFAULTS, o, s.heap, 1)
            d = s.defaults[cls] = {p[0]: s.val(p[3], x[1]) for p, x in zip(s.rec(o)[1], s.getters(o, V_FORMAT_PROPS))}
        return d[k]
    def composite(s, c, m):
        kind = m[0]
        if kind == 'struct': return s.text(c)
        if kind == 'list':
            n = s.i(c + 8); return '[%s]' % ','.join(s.text(x) for x in struct.unpack('<%dQ' % n, s.u.mem_read(s.q(c + 0x10), 8 * n)))
        if kind in ('map', 'propmap'):
            all = {}; p = c; levels = 0
            while p: all = {**s.tree(p), **all}; p = s.q(p + 0x30) if int(m[1]) else 0; levels += 1
            if kind == 'map':
                if levels > 1:
                    for n in all.values():
                        if s.call(MAP_AT, c, n + 0x20) != s.q(n + 0x28): raise Exception('map lookup of %s' % s.cstr(s.q(n + 0x20)))
                return '{%s}' % ','.join('%s:%s' % (s.cstr(s.q(all[h] + 0x20)), s.text(s.q(all[h] + 0x28))) for h in sorted(all))
            return '{%s}' % ','.join('%s:%s' % (s.cstr(s.q(all[h] + 0x20)), s.val(m[2], all[h] + 0x28)) for h in sorted(all))
        if kind == 'enummap':
            out = []
            for j in range(s.i(c + 0x2c)):
                p = c
                while True:
                    e = s.q(p + 0x10) + 16 * j; nxt = s.q(p + 0x20) if int(m[1]) else 0
                    if s.b(e + 8) or not nxt: break
                    p = nxt
                out.append(s.text(s.q(e)))
            return '<%s>' % ','.join(out)
        if kind == 'proplist':
            n = s.call(0x71009fb520, c); t = m[3]; out = []   # getCount, getValue: with the parent's values
            for j in range(n):
                a = s.call(0x71009fb56c, c, j) if int(m[1]) else s.q(c + 0x18) + j * s.unit(t); out.append(s.entry(t, a, '~', c, m) if int(m[2]) else s.val(t, a))
            return '[%s]' % ','.join(out)
        st, w, cfg = s.enum_layout(m); t = m[3]; out = []
        for j, (key, _) in enumerate(s.enums[m[2]]):
            p = c
            while not s.b(p + 8 + st * j + w):
                nxt = s.q(p + cfg + 8) if int(m[1]) else 0
                if not nxt: break
                p = nxt
            a = p + 8 + st * j; ks = s.put(key.encode() + b'\0'); sv = s.alloc(16); s.w(sv, ks)
            if s.vcall(c, V_GETPROP, sv) != a: raise Exception('getProp %s' % key)
            out.append(s.entry(t, a, '!' if s.b(a + w) else '~', c, m))
        return '<%s>' % ','.join(out)

    # ---- documents
    def load(s, path, data):
        """data: path -> bytes or None. The Document object, or 0."""
        if path in s.docs: return s.docs[path]
        b = data(path); cls = path.split('/')[-1].split('.')[-2]; f = s.fac.get(hash64(cls.encode()))
        if b is None or not f or path in s.loading: s.absent.add(path); s.problems.append(path); return 0
        s.loading.append(path); d = s.alloc(0x200); s.u.mem_write(d, b'\0' * 0x200); p = path.encode(); buf = s.alloc(0x100); s.u.mem_write(buf, p + b'\0')
        s.w(d + 0x38, buf, 0x100); s.u.mem_write(d + 0x164, struct.pack('<i', 1 << 28))
        a = s.put(b); root = struct.unpack_from(('>I' if b[:2] == b'BY' else '<I'), b, 12)[0]; o = s.call(f, s.heap); s.w(d + 0x150, o)
        s.vcall(o, V_LOAD, a, root | (b[root] if root else 0) << 32, d, s.heap)
        while True:
            s.miss = None; s.vcall(o, V_RESOLVE, d, 0, s.empty_str)
            if not s.miss: break
            s.load(s.miss, data)
        s.loading.pop(); s.docs[path] = d; return d
    def document(s, path, data):
        if not s.room(): s.reset()
        d = s.load(path, data); return s.text(s.q(d + 0x150))

def init(prefix, schema, docs):
    global E, DOCS, NAMES
    load_image(prefix); E = Reader(read_schema(schema)); DOCS = pickle.load(open(docs, 'rb')); NAMES = sorted(DOCS)
def run(r):
    out = []; bad = []
    for n in NAMES[r[0]:r[1]]:
        try: out.append(hashlib.sha256(E.document(n, DOCS.get).encode()).digest()[:8])
        except Exception as e: out.append(bytes(8)); bad.append((n, str(e))); E.reset(); E.loading = []; E.on = None
    p = E.problems; E.problems = []; return r[0], b''.join(out), bad, p, E.unknown

def init_unmarked(prefix, schema, docs):
    global E2
    init(prefix, schema, docs); E.signs = False; E2 = Reader(read_schema(schema), False)
def run_unmarked(r):
    bad = [n for n in NAMES[r[0]:r[1]] if E.document(n, DOCS.get) != E2.document(n, DOCS.get)]; return r[1] - r[0], bad, E.unknown | E2.unknown

if __name__ == '__main__':
    prefix, docs = sys.argv[1:3]; schema = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt')
    if sys.argv[3] == '--text':
        init(prefix, schema, docs); sys.stdout.reconfigure(encoding='utf8')
        for n in sys.argv[4:]: print(E.document(n, DOCS.get))
        sys.exit('calls the runner does not know: %s' % E.unknown if E.unknown else 0)
    t = time.time(); procs = int(sys.argv[4]) if len(sys.argv) > 4 else 10; step = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    names = sorted(pickle.load(open(docs, 'rb'))); C = 250; todo = [(k, min(k + C, len(names))) for k in range(0, len(names), C)][::step]
    if sys.argv[3] == '--unmarked':
        with multiprocessing.Pool(procs, init_unmarked, (prefix, schema, docs)) as pool: res = list(pool.imap_unordered(run_unmarked, todo))
        unk = set().union(*(r[2] for r in res)); bad = [n for r in res for n in r[1]]
        print(sum(r[0] for r in res), 'documents,', len(bad), 'differ', bad[:10], '%.0fs' % (time.time() - t)); sys.exit('calls the runner does not know: %s' % unk if unk else len(bad) > 0)
    out = bytearray(8 * len(names)); bad = []; probs = set(); unk = set()
    with multiprocessing.Pool(procs, init, (prefix, schema, docs)) as pool:
        for k, b, e, p, u in pool.imap_unordered(run, todo): out[8 * k:8 * k + len(b)] = b; bad += e; probs |= set(p); unk |= u
    if unk: sys.exit('calls the runner does not know: %s' % unk)
    open(sys.argv[3], 'wb').write(hashlib.sha256('\n'.join(names).encode()).digest() + out)
    for n, e in sorted(bad)[:30]: print('FAIL', n, e)
    print(sum(b - a for a, b in todo), 'documents,', len(bad), 'failed,', len(probs), 'parents not loaded', sorted(probs)[:5], unk or '', '%.0fs' % (time.time() - t))
