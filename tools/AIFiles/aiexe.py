# Reads the game's AI files (.ainb) with the readers of the TotK 1.2.1 exe itself, and writes down what they say, as text.
#
#   python aiexe.py <image prefix> <romfs> --text <part of a path>      what the exe reads in the first file that fits
#   python aiexe.py <image prefix> <romfs> <reference file>             a hash of the text of every file
#
# Which names a file has to be asked for, and how many of everything there is, comes from the layout below. What they mean comes
# from the exe: ai::Extractor::initialize runs on the file, then the parse functions of ai::Element and ai::Attachment, the
# selectors, the transitions, the blackboard, the expressions and the module list. Around them stand stand-ins: nodes, storage
# and a blackboard which note down what they are asked, in ARM code, as Python hooks would be too slow for millions of calls.
import sys, os, struct, hashlib, multiprocessing, time
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
from ppexe import *

INITIALIZE, LOAD_MODULES, POINTER_INFO = 0x71009b6908, 0x71007a5cc4, 0x7100d395cc       # ai::Extractor
#            int           bool          float         string        vec3          pointer
PROPERTY   = 0x710076dd60, 0x710076e110, 0x7100805190, 0x71007bbff8, 0x7100f69420       # ai::Element
INPUT      = 0x7100788b1c, 0x71007a6c48, 0x71007e1170, 0x7100789514, 0x7100808218, 0x7100801b18
OUTPUT     = 0x71007c63d8, 0x7100752134, 0x71007c6130, 0x71007c6670, 0x710078aef8, 0x710078aca8
MULTI      = 0x7100dee7e0, 0x7100752998                                                  # parseInputMulti<s32>, parseMultiInput<bool>
ATTACHMENT = 0x7100dfa6ec, 0x7100dfaccc, 0x7100df7dc0, 0x7100dfa450, 0x7100dfa9a4       # ai::Attachment::parseProperty
CHILD, CHILD_BY_NAME = 0x7100fb00e8, 0x7100759d70                                       # getFlowLinkNode, parseInlineChildNode
TRANSITIONS, TRANSITION_BY_NAME = 0x71007d340c, 0x7100812c98                            # updateActiveNode_, getTransitionIndex
SELECT = {1: 0x71022d9cb0, 4: 0x7100d7cd20, 5: 0x7100d89a90, 6: 0x71022d9918}           # by node type: what the selectors choose with
ROOT_NODE, ADD_QUERY = 0x71007de810, 0x710077a8cc                                       # getRootNodeByCommand, Context::addQuery
EXPRESSION = 0x71022d2858                                                               # getExpressionInfo
#             string        int           float         bool          vec3          pointer        (the order of the blackboard)
BB_KEY      = 0x7102a71f08, 0x7102a71f38, 0x7102a71f68, 0x7102a71f98, 0x7102a71fc8, 0x7102a71ff8
BB_TEXT     = 0x7102a71d3c, 0x7102a71c60, 0x7102a71c8c, 0x7102a71cb8, 0x7102a71ce4, 0x7102a71d10
BB_DEFAULT  = 0x71022ced10, 0x71022ce840, 0x71022ce920, 0x71022ceaa0, 0x71022cec28
BB_FILE     = 0x71022cefbc, 0x71022cee04, 0x71022cee5c, 0x71022ceeb4, 0x71022cef0c, 0x71022cef64
# replaced: what the selectors take their input from, and what they and the transitions do with the result
SET_CHILD = 0x710093d138, 0x710093d098, 0x7100e48050, 0x7100f0b5c0                       # setChildNode, the trySetChildNode
FLOAT_INPUT_INFO, FLOAT_INPUT, STRING_INPUT = 0x7100a2c174, 0x7100d7d09c, 0x7100d89c78
RANDOM, ADD_ACTIVE = 0x71010f1c6c, 0x71022cc1e8                                         # sead::Random::getU32, Context::addActiveNode
AI_MGR, EXPRESSION_MGR = 0x7104630300, 0x710463e700                                     # -> sInstance; the second has the functions for expressions (none here)

LOG, STATE, AREA, OUTPUTS = 0x6000000000, 0x6100000000, 0x6200000000, 0x5000000000
LOG_SIZE, AREA_SIZE = 0x4000000, 0x10000000
NOT_FOUND = 0x7ffffff0          # what the blackboard gives an S32Selector
RET = 0xd65f03c0
PSIZE, ISIZE, OSIZE = [12, 12, 12, 12, 20, 12], [16, 16, 16, 16, 24, 20], [4, 4, 4, 4, 4, 8]
CALL = 0x70

def movz(r, v, s=0): return 0xd2800000 | (s // 16) << 21 | v << 5 | r
def movk(r, v, s=0): return 0xf2800000 | (s // 16) << 21 | v << 5 | r

class AIExe(P.Exe):
    def __init__(s):
        super().__init__(); u = s.u; e = s
        for a, n in ((LOG, LOG_SIZE), (STATE, 0x1000), (AREA, AREA_SIZE)): u.mem_map(a, n)
        def note(slot): return code(movz(9, 0x61, 32), 0xf940012a, 0x9100814b, 0xf900012b,  # x10 = next entry; next += 0x20
            0xa9007d5f, movz(12, slot), 0xf900094c,                                                  # entry+0 = 0, entry+0x10 = slot
            0xd350fc2d, 0xb400004d, 0xf9400021, 0xf9000d41,                                  # entry+0x18 = x1, or the name it points to
            0xaa0a03e0, RET)                                                                 # return the entry
        stub = lambda *w: s.keep(code(*w))
        # storage of a node: +8 its outputs, +0x10 expressions, +0x18 their results, +0x20 outputs of a multiple input, +0x28 names of them
        self_, zero = stub(RET), stub(movz(0, 0), RET)
        field = lambda o: stub(0xf9400000 | (o // 8) << 10, RET)
        t = {0x10: field(8), 0x58: field(0x10), 0x50: field(0x18), 0x68: field(0x20), 0x70: field(0x28)}
        s.v_storage = s.table(t, zero, 0x100)
        s.v_node = s.table({0x98: field(0x40), 0x78: stub(movz(0, 2), RET)}, self_, 0x200)
        s.v_board = s.table({k: s.keep(note(k)) for k in range(0, 0x300, 8)} | {0x168: s.keep(note(0x168)[:-8] + code(movz(0, NOT_FOUND & 0xffff), movk(0, NOT_FOUND >> 16, 16), RET))}, zero, 0x300)
        # list of modules: get(i): x0 + 0x20 + 0x18 * i; the capacity
        s.v_modules = s.table({0x10: stub(0x91008000, movz(9, 0x18), 0x9b090020, RET), 0x18: stub(movz(0, 0x200), RET)}, zero, 0x40)
        for a in SET_CHILD: u.mem_write(a, code(0xb9004801, RET))                            # node+0x48 = w1
        u.mem_write(FLOAT_INPUT_INFO, code(RET)); u.mem_write(FLOAT_INPUT, code(0xbd404c00, RET)); u.mem_write(STRING_INPUT, code(0xf9402800, RET))   # node+0x4c, node+0x50
        # a random number that is the same every time: state += 0x9e3779b9
        u.mem_write(RANDOM, code(movz(9, 0x61, 32), 0xb9400920, movz(10, 0x79b9), movk(10, 0x9e37, 16), 0x0b0a0000, 0xb9000920, RET))
        # addActiveNode(context, node, flag, index): an entry {node, index, 0xffff, flag}
        u.mem_write(ADD_ACTIVE, code(movz(9, 0x61, 32), 0xf940012a, 0x9100814b, 0xf900012b, 0xf9000141, 0xf9000543, movz(12, 0xffff), 0xf900094c, 0xf9000d42, RET))
        # the loop over the calls: x19 the call, x20 the end
        s.loop_ret = self_
        s.loop = stub(0xaa1e03f5, movz(22, 0x61, 32), 0xeb14027f, 0x54000202,                # b.hs end
            0xf9400269, 0xa9408660, 0xa9418e62, 0xa9429664, 0xa9439e66, 0xf9403668, 0xd63f0120,     # x9, x0-x7, x8; blr x9
            0xf9002660, 0xf94002c9, 0xf9002a69, 0xbd005a60, 0xbd005e61, 0xbd006262, 0x9101c273, 0x17fffff0,   # result, log, s0-s2; next; b
            0xaa1503fe, RET)
        # AIMgr with the flags of the game: 0x3c bit 1 replacements, bit 2 left root nodes
        m = s.keep(b'\0' * 0x100); u.mem_write(m + 0x3c, b'\6'); s.w(s.q(AI_MGR), m); s.w(s.q(EXPRESSION_MGR), s.keep(b'\0' * 0x20))
        u.ctl_flush_tb(); s.top = s.q(s.heap + 0x40)
    def keep(s, d): a = s.alloc(len(d) + 8); s.u.mem_write(a, d); return a
    def table(s, d, other, n): return s.keep(struct.pack('<%dQ' % (n // 8), *[d.get(8 * i, other) for i in range(n // 8)]))

def f32(b, o): return '%08x' % struct.unpack_from('<I', b, o)[0]

class Reading:
    """One file. ask(): adds a call; what it is about is written by the function given with it once all calls are done."""
    def __init__(s, e, data):
        s.e = e; u = e.u; s.log = LOG; e.w(e.heap + 0x40, e.top); s.at = AREA; s.calls = []; s.after = []; s.lines = []
        s.f = s.put(data + bytes(16)); s.size = len(data); x = s.x = s.put(bytes(0x80)); arg = s.put(struct.pack('<2Q', e.heap, s.f)); e.call(INITIALIZE, x, arg)
        s.b = b = bytes(u.mem_read(s.f, len(data) + 16)); s.h = h = struct.unpack_from('<29i', b, 0); s.strings = h[9]
        s.nodes = 0x74 + 0x18 * h[3]; s.count = h[4]
    @staticmethod
    def name_at(d): h = struct.unpack_from('<10i', d); return h[9] + h[2]
    def i(s, o): return struct.unpack_from('<i', s.b, o)[0]
    def put(s, d): a = s.at; s.at = a + len(d) + 15 & ~15; s.e.u.mem_write(a, d); return a
    def text_at(s, a):
        if s.f <= a < s.f + s.size: o = a - s.f; return s.b[o:s.b.index(b'\0', o)].decode('utf8')
        return s.e.cstr(a)
    def name(s, o): return s.put(struct.pack('<2Q', s.f + s.strings + o, 0))         # a string: a pointer to its characters
    def plain(s, o): return s.text_at(s.f + s.strings + o)
    def ask(s, then, f, *a, x8=0): s.calls.append(struct.pack('<14Q', f, *a, *[0] * (8 - len(a)), 0, 0, 0, 0, x8)); s.after.append(then)
    def go(s):
        e = s.e; u = e.u; t = s.put(b''.join(s.calls)); end = t + CALL * len(s.calls); u.mem_write(STATE, struct.pack('<2Q', LOG, 0))
        u.reg_write(X[19], t); u.reg_write(X[20], end); e.call(e.loop); s.m = bytes(u.mem_read(AREA, s.at - AREA)); n = e.q(STATE) - LOG
        assert n < LOG_SIZE and s.at < AREA + AREA_SIZE; s.l = bytes(u.mem_read(LOG, n)); before = 0
        for k, then in enumerate(s.after):
            o = t - AREA + CALL * k; r, log = struct.unpack_from('<2Q', s.m, o + 0x48); log -= LOG
            line = then(r, o + 0x58, [struct.unpack_from('<4Q', s.l, p) for p in range(before, log, 0x20)]); before = log
            if line is not None: s.lines.append(line)
        return '\n'.join(s.lines) + '\n'
    def q(s, a): return struct.unpack_from('<Q', s.m, a - AREA)[0]
    def mem(s, a, n): return s.m[a - AREA:a - AREA + n]

    def place(s, a, t):
        """An address: a value in the file, an output of a node, or an entry of the blackboard."""
        if t == 1 and a >= P.BASE: return str(s.e.b(a))         # one of the exe's two constants
        if a >= AREA + AREA_SIZE or a < OUTPUTS: return '?%x' % a
        if a >= AREA: return s.value(a, t)
        if a >= LOG: o = a - LOG; _, _, slot, key = struct.unpack_from('<4Q', s.l, o & ~0x1f); return 'board %x %s' % (slot, key if key < 0x10000 else s.text_at(key)) + (' +%d' % (o & 0x1f) if o & 0x1f else '')
        return 'node %d+%d' % ((a - OUTPUTS) >> 20, a & 0xfffff)
    def value(s, a, t):
        b = s.mem(a, 12); return str(struct.unpack_from('<i', b)[0]) if t == 0 else str(int(b[0] != 0)) if t == 1 else f32(b, 0) if t == 2 else s.text_at(s.q(a)) if t == 3 else ' '.join(f32(b, 4 * k) for k in range(3))
    def expression(s, a, records, t, kind=0):
        """The expression that writes to this address."""
        for k in range(records[1]):
            r = records[0] + 0x38 * k; b = s.mem(r, 0x38)
            if kind and struct.unpack_from('<Q', b, 8)[0] == a: return 'expression %d type %d' % struct.unpack_from('<2i', b, 0x20)
            if not kind and struct.unpack_from('<Q', b, 0x10)[0] == a:
                src, i, ty = struct.unpack_from('<Q', b, 8)[0], *struct.unpack_from('<2i', b, 0x28); return 'expression %d type %d%s' % (i, ty, ' of ' + s.place(src, t) if src else '')
    def records(s, n):
        """Room for expressions, and for what they give: (list, results)."""
        size = 0x38; a = s.put(b'\0' * size * n); s.e.u.mem_write(a, b''.join(struct.pack('<Q', a + size * (k + 1) if k + 1 < n else 0) + bytes(size - 8) for k in range(n)))
        l = s.put(struct.pack('<2iQQ', 0, n, s.put(bytes(8 * n)), a)); res = s.put(bytes(4 + 16 * n)); return (a, n), l, s.put(struct.pack('<2Q2i', res, 0, 4 * n, 0))

    def read(s):
        e = s.e; b = s.b; h = s.h; x = s.x; i = s.i; n = s.count; pair = lambda o: struct.unpack_from('<2i', b, o); u16 = lambda o: struct.unpack_from('<H', b, o)[0]
        props = struct.unpack_from('<6i', b, h[11]); io = struct.unpack_from('<12i', b, h[13]); par = [i(s.nodes + 0x3c * k + 0x14) for k in range(n)]
        # context: +8 owner, +0x10 file, +0x20 blackboard, +0x28 queries, +0x60 nodes; +0xdc = 1: do not look at the class of an input's node
        board = s.put(struct.pack('<2Q', e.v_board, 0)); NODE, STORE = 0x60, 0x30; ctx = s.put(bytes(0x200)); nodes = s.put(bytes(NODE * (n + 1))); stores = s.put(bytes(STORE * (n + 1)))
        queries = [k for k in range(n) if u16(s.nodes + 0x3c * k + 6) & 1]; query = s.put(b''.join(struct.pack('<QQQ', nodes + NODE * k, 0, k) for k in queries) or bytes(8))
        e.w(ctx + 8, s.put(bytes(0x200)), x); e.w(ctx + 0x20, board, len(queries), query); e.w(ctx + 0x60, n, s.put(struct.pack('<%dQ' % n, *[nodes + NODE * k for k in range(n)]) or bytes(8))); e.w(ctx + 0xd8, 1 << 32)
        calculated = lambda o: i(o) & 0xc2000000 == 0xc2000000
        made = []; stored = []; recs = []; empty = s.put(bytes(0x18))
        for k in range(n):
            p = par[k]; c = sum(1 for t in range(5) for j in range(pair(p + 8 * t)[1]) if calculated(props[t] + (pair(p + 8 * t)[0] + j) * PSIZE[t] + 4))
            c += sum(1 for t in range(5) for j in range(pair(p + 0x30 + 16 * t)[1]) if calculated(io[2 * t] + (pair(p + 0x30 + 16 * t)[0] + j) * ISIZE[t] + 8))
            for t in range(6):          # and one per output of an input that takes several
                for j in range(pair(p + 0x30 + 16 * t)[1]):
                    nd, ix = struct.unpack_from('<hH', b, io[2 * t] + (pair(p + 0x30 + 16 * t)[0] + j) * ISIZE[t] + (8 if t == 5 else 4))
                    if nd <= -100: c += sum(1 for z in range(ix & 0x7fff) if calculated(h[14] + (-100 - nd + z) * 8 + 4))
            r, l, res = s.records(c) if c else ((0, 0), empty, 0); recs.append(r)
            many = [j for t in range(6) for j in range(pair(p + 0x30 + 16 * t)[1]) if struct.unpack_from('<h', b, io[2 * t] + (pair(p + 0x30 + 16 * t)[0] + j) * ISIZE[t] + (8 if t == 5 else 4))[0] <= -100]
            m = names = 0
            if many: m = s.put(struct.pack('<2iQ', 0, 0x400, s.put(bytes(0x2000)))); names = s.put(struct.pack('<2iQ', 0, 0x400, s.put(bytes(0x2000))))
            stored.append(struct.pack('<6Q', e.v_storage, OUTPUTS + (k << 20), l, res, m, names))
            made.append(struct.pack('<3QI2H5Q', e.v_node, ctx, stores + STORE * k, 0, k, 0xff, 0, 0, 0, 0, s.f + p) + bytes(NODE - 0x48))
        e.u.mem_write(nodes, b''.join(made)); e.u.mem_write(stores, b''.join(stored))
        number = lambda a: (a - nodes) // NODE if a else -1

        s.lines.append('%d %s' % (i(4), s.plain(h[2])))
        control = s.put(bytes(0x40)); e.w(control + 0x20, s.put(struct.pack('<Q', ctx)))
        for k in range(h[3]):
            o = i(0x74 + 0x18 * k); s.ask(lambda r, o_, l, nm=s.plain(o): 'command %s %d' % (nm, number(r)), ROOT_NODE, control, s.name(o))
        for k in range(n):
            o = s.nodes + 0x3c * k; p = par[k]; me = nodes + NODE * k; ty = u16(o); limit = struct.unpack_from('<h', b, h[18] + 4)[0]
            s.ask(lambda r, o_, l, line='node %d type %d flags %x %s %08x %s%s' % (u16(o + 2), ty, u16(o + 6), s.plain(i(o + 8)), i(o + 0xc) & 0xffffffff, b[o + 0x2c:o + 0x3c].hex(), ' unused' if 0 <= limit <= k else ''): line, e.loop_ret)
            s.properties(p, props, lambda t, nm, out: s.ask(s.said('property', t, nm, out, recs[k]), PROPERTY[t], me, nm, out, 0, 0))
            for j in range(pair(p + 0x28)[1]):
                q = props[5] + (pair(p + 0x28)[0] + j) * 12; nm = s.name(i(q)); out = s.put(bytes(0x20))
                s.ask(lambda r, o_, l, nm=s.plain(i(q)), out=out: 'property 5 %s: %s %s' % (nm, 'board %d' % (s.q(out) & 0xffff) if r & 1 else 'value', s.text_at(s.q(out + 8))), POINTER_INFO, x, nm, s.f + p, out, 0, out + 0x10, out + 8)
            for t in range(6):
                first, c = pair(p + 0x30 + 16 * t)
                for j in range(first, first + c):
                    q = io[2 * t] + j * ISIZE[t]; nm = s.name(i(q)); out = s.put(bytes(0x20)); at = q + (8 if t == 5 else 4); nd, ix, fl = struct.unpack_from('<hHI', b, at)
                    if nd <= -100:      # for the types without a function of their own (float, pointer) that of bool shows node and number
                        def many(r, o_, l, t=t, nm=s.plain(i(q)), out=out, rec=recs[k]): a, k0, c0 = struct.unpack('<QiI', s.mem(out, 16)); v = s.q(a + 8); return 'inputs %d %s: %s' % (t, nm, ', '.join(s.expression(s.q(v + 8 * (k0 + z)), rec, t) or s.place(s.q(v + 8 * (k0 + z)), t) for z in range(c0)))
                        s.ask(many, MULTI[0 if t == 0 else 1], me, nm, out, 0, 0, nd & 0xffff, ix & 0x7fff, 0)
                    elif t == 5: s.ask(lambda r, o_, l, nm=s.plain(i(q)), out=out: 'input 5 %s: %s %s' % (nm, s.pointer(s.q(out)), s.text_at(s.q(out + 0x10))), INPUT[5], me, nm, out, 0, out + 0x10)
                    else: s.ask(s.said('input', t, nm, out, recs[k]), INPUT[t], me, nm, out, 0, 0)
            for t in range(6):
                first, c = pair(p + 0x38 + 16 * t)
                for j in range(first, first + c):
                    q = io[2 * t + 1] + j * OSIZE[t]; nm = i(q) & 0x7fffffff; out = s.put(bytes(0x20))
                    s.ask(lambda r, o_, l, t=t, nm=s.plain(nm), out=out: 'output %d %s: %s%s' % (t, nm, s.place(s.q(out) & ~1, t), ' %d %s' % (s.q(out) & 1, s.text_at(s.q(out + 0x10))) if t == 5 else ''), OUTPUT[t], me, s.name(nm), out, 0, out + 0x10 if t == 5 else 0)
            links = [i(p + 0xa4 + 4 * (b[p + 0x95] + j)) for j in range(b[p + 0x94])]
            for j, l in enumerate(links):
                s.ask(lambda r, o_, l, j=j: 'child %d %d' % (j, number(r)), CHILD, me, j)
                s.ask(lambda r, o_, l, nm=s.plain(i(l + 4)): 'child %s %d' % (nm, r & 0xff), CHILD_BY_NAME, me, s.name(i(l + 4)), 0)
            if ty in SELECT and links: s.selector(ty, links, SELECT[ty], lambda v, f, w, tx: s.put(struct.pack('<3QI2HQ', e.v_node, ctx, stores + STORE * k, f, k, 0xff, v) + bytes(0x18) + struct.pack('<Qi4sQ', s.f + p, -1, w, tx)))
            c = b[p + 0x96]
            if c: s.ask(lambda r, o_, l: 'to %s' % ', '.join('%d %d %d' % (struct.unpack('<i', struct.pack('<I', a & 0xffffffff))[0], f & 1, ix) for a, ix, _, f in l), TRANSITIONS, me, 1, 0)
            for j in range(c):
                rec = i(h[12] + 4 * i(i(p + 0xa4 + 4 * (b[p + 0x97] + j)) + 4))
                if b[rec] == 0: s.ask(lambda r, o_, l, nm=s.plain(i(rec + 4)): 'to %s %d' % (nm, r & 0xff), TRANSITION_BY_NAME, me, s.name(i(rec + 4)), 0)
            for j in range(u16(o + 4)):
                a = h[15] + 0x10 * i(h[16] + 4 * (i(o + 0x20) + j)); ap = i(a + 4); c = sum(1 for t in range(5) for z in range(pair(ap + 4 + 8 * t)[1]) if calculated(props[t] + (pair(ap + 4 + 8 * t)[0] + z) * PSIZE[t] + 4))
                r_, l_, res = s.records(c) if c else ((0, 0), 0, 0)
                s.ask(lambda r, o_, l, line='attachment %s %08x' % (s.plain(i(a)), i(a + 0xc) & 0xffffffff): line, e.loop_ret)
                at = s.put(struct.pack('<6Q', e.v_node, ctx, s.f + ap, 0, l_, res)); s.properties(ap + 4, props, lambda t, nm, out: s.ask(s.said('property', t, nm, out, r_, 1), ATTACHMENT[t], at, nm, out, 0, 0))
            for j in range(u16(o + 0x26)):
                v = struct.unpack_from('<h', b, h[19] + 4 * (u16(o + 0x24) + j))[0]; s.ask(lambda r, o_, l: 'query %d' % queries[(r - query) // 0x18], ADD_QUERY, ctx, v & 0xffffffffffffffff)
        s.board(); s.expressions(); s.modules(); return s.go()

    def properties(s, p, props, ask):
        for t in range(5):
            first, c = struct.unpack_from('<2i', s.b, p + 8 * t)
            for j in range(first, first + c): ask(t, s.name(s.i(props[t] + j * PSIZE[t])), s.put(bytes(0x20)))
    def said(s, what, t, nm, out, recs, kind=0):
        def then(r, o, l):
            a = s.q(out); x = s.expression(a, recs, t, kind)
            return '%s %d %s: %s' % (what, t, s.text_at(s.q(nm)), x or (s.place(a, t) if t == 1 else s.place(a & ~3, t) + (' bits %d' % (a & 3) if a & 3 else '') if what == 'input' else s.direct(a, t)))
        return then
    def direct(s, a, t):
        """A property: the address of its value; of a string, where its characters are."""
        if t == 3 and s.f <= a < s.f + s.size: return s.text_at(a)
        return s.place(a, t)
    def pointer(s, a):
        return ('value' if a & ~3 < 1 << 32 or a >> 32 == 0x71 else s.place(a & ~3, 5)) + (' bits %d' % (a & 3) if a & 3 else '')

    def selector(s, ty, links, f, make):
        """Lets the selector choose for every value its links compare with, for others, and notes which blackboard entries it looks at."""
        i, b = s.i, s.b; out = []
        def ask(m, names=False): s.ask(lambda r, o_, l: 'selects %d%s' % (struct.unpack('<i', s.mem(m + 0x48, 4))[0], ''.join(' ' + s.text_at(k) for _, _, _, k in l) if names else ''), f, m)
        if ty == 1:
            for v in [i(l + 0xc) for l in links if i(l + 8) >= 0] + [NOT_FOUND, NOT_FOUND + 1]: ask(make(s.put(struct.pack('<iiQ', v, 0, 0)), 0, bytes(4), 0), v == NOT_FOUND + 1)
        elif ty == 5:
            none = s.put(b'\x01none\0')
            for l in links:
                if i(l + 8) >= 0: ask(make(0, 0, bytes(4), s.f + s.strings + i(l + 0xc)))
            ask(make(0, 0, bytes(4), none), True)
        elif ty == 4:
            for l in links:
                for o in (8, 0x10):
                    if i(l + o) >= 0:
                        for judge in range(4): ask(make(0, judge << 23, b[l + o + 4:l + o + 8], 0))
            for judge in range(4): ask(make(0, judge << 23, bytes(4), 0))
            ask(make(0, 0, struct.pack('<I', 0x7fc00000), 0), True)
        else:
            for k in range(8): ask(make(0, 0, bytes(4), 0), True)

    def board(s):
        b = s.b; bb = s.h[8]; o = s.put(bytes(0x200)); e = s.e; e.w(o + 0xf0, s.x); e.w(o + 0x100, 1); types = [3, 0, 2, 1, 4, 5]
        for k, t in enumerate(types):
            c, first = struct.unpack_from('<2H', b, bb + 8 * k)
            for j in range(c):
                w, d = struct.unpack_from('<Ii', b, bb + 0x30 + 8 * (first + j)); name = s.name(w & 0x3fffff)
                s.ask(lambda r, o_, l, t=t, sh=w & 0x80c00000 == 0: 'board %d %s%s' % (t, s.text_at(r), ' shared' if sh else ''), BB_KEY[k], o, j)
                s.ask(lambda r, o_, l: 'text ' + s.text_at(r), BB_TEXT[k], o, j)
                s.ask(lambda r, o_, l: 'file ' + (s.text_at(r) if r else '-'), BB_FILE[k], o, j)
                if t == 5: continue
                def default(r, o_, l, t=t): return 'default ' + (s.text_at(r) if t == 3 else str(struct.unpack('<i', struct.pack('<I', r & 0xffffffff))[0]) if t == 0 else str(r & 1) if t == 1 else f32(s.m, o_) if t == 2 else s.value(r, 4))
                s.ask(default, BB_DEFAULT[k], o, name)
    def expressions(s):
        x = s.h[17]
        if not x: return
        c = s.i(x + s.i(x + 0x18)); e = s.e
        for k in range(c):
            out = s.put(bytes(0x40)); cut = lambda a, n: s.b[a - s.f:a - s.f + 8 * n].hex() if a else ''
            s.ask(lambda r, o_, l, out=out: 'expression %s | %s | %d %d' % (cut(s.q(out), struct.unpack('<i', s.mem(out + 8, 4))[0]), cut(s.q(out + 0x10), struct.unpack('<i', s.mem(out + 0x18, 4))[0]), *struct.unpack('<2H', s.mem(out + 0x20, 4))), EXPRESSION, s.f + x, k, out, out + 8, out + 0x10, out + 0x18, out + 0x20, out + 0x22)
        t = x + s.i(x + 0x20); names = ['calls ' + s.text_at(s.f + x + s.i(x + 0x28) + s.i(t + 4 + 4 * k)) for k in range(s.i(t))]
        for l in names: s.ask(lambda r, o_, l_, l=l: l, e.loop_ret)
    def modules(s):
        """What loadModules adds to a list that has only a file without a name in it."""
        e = s.e; m = s.put(bytes(0x20 + 0x18 * 0x201)); e.w(m, e.v_modules, 1)
        s.ask(lambda r, o_, l: '\n'.join('module %s %s' % (s.text_at(s.q(m + 0x20 + 0x18 * k + 8)), s.text_at(s.q(m + 0x20 + 0x18 * k + 0x10))) for k in range(1, s.q(m + 8))) or None, LOAD_MODULES, s.x, m)

def romfs_files(romfs, ext=('.ainb',)):
    """Every .ainb of the game, or with other endings: (path, its bytes). Those in packs have the pack's path before theirs."""
    import zstandard, glob
    ds = {}; z = zstandard.ZstdDecompressor()
    def sarc(d):
        head = struct.unpack_from('<H', d, 4)[0]; data = struct.unpack_from('<I', d, 12)[0]; n = struct.unpack_from('<H', d, head + 6)[0]; names = head + 12 + 16 * n + 8
        for k in range(n):
            _, a, x, y = struct.unpack_from('<4I', d, head + 12 + 16 * k); o = names + 4 * (a & 0xffffff); yield d[o:d.index(b'\0', o)].decode(), d[data + x:data + y]
    for n, d in sarc(z.decompress(open(os.path.join(romfs, 'Pack', 'ZsDic.pack.zs'), 'rb').read())): dd = zstandard.ZstdCompressionDict(d); ds[dd.dict_id()] = dd
    def open_zs(p):
        d = open(p, 'rb').read(); i = zstandard.get_frame_parameters(d).dict_id; return (zstandard.ZstdDecompressor(dict_data=ds[i]) if i else z).decompress(d)
    for p in sorted(glob.glob(romfs + '/**/*.pack.zs', recursive=True)):
        for n, d in sarc(open_zs(p)):
            if n.endswith(ext): yield os.path.relpath(p, romfs).replace('\\', '/') + '/' + n, d
    for p in sorted(q for x in ext for q in glob.glob(romfs + '/**/*' + x + '.zs', recursive=True)): yield os.path.relpath(p, romfs).replace('\\', '/'), open_zs(p)
    for p in sorted(q for x in ext for q in glob.glob(romfs + '/**/*' + x, recursive=True)): yield os.path.relpath(p, romfs).replace('\\', '/'), open(p, 'rb').read()

def text(d): return Reading(E, d).read()
def start(prefix): global E; load_image(prefix); E = AIExe()
def work(d):
    try: return hashlib.sha256(d).digest()[:8] + hashlib.sha256(text(d).encode('utf8')).digest()[:8], None
    except Exception as e: return b'', '%s: %s' % (d[Reading.name_at(d):].split(b'\0')[0].decode(), e)

if __name__ == '__main__':
    prefix, romfs = sys.argv[1:3]
    if sys.argv[3] == '--text':
        start(prefix); p, d = next((p, d) for p, d in romfs_files(romfs) if sys.argv[4] in p); sys.stdout.reconfigure(encoding='utf8'); print(p); print(text(d), end='')
    else:
        t = time.time(); files = {hashlib.sha256(d).digest(): d for _, d in romfs_files(romfs)}; print(len(files), 'files', round(time.time() - t), 's'); L = sorted(files.values(), key=len, reverse=True)
        with multiprocessing.Pool(12, start, (prefix,)) as pool: out = sorted(pool.imap_unordered(work, L, 8))
        bad = [w for _, w in out if w]; print(*bad[:20], len(bad), 'failed', sep='\n')
        if not bad: open(sys.argv[3], 'wb').write(b''.join(o for o, _ in out))
        print('done', round(time.time() - t), 's')
