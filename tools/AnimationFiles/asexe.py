# Reads the game's animation sequences (.asb) with the readers of the TotK 1.2.1 exe itself, and writes down what they say, as text.
#
#   python asexe.py <image prefix> <romfs> --text <part of a path>      what the exe reads in the first file that fits
#   python asexe.py <image prefix> <romfs> --layout                     checks LAYOUT below against the exe
#   python asexe.py <image prefix> <romfs> <reference file>             a hash of the text of every file
#   python asexe.py <image prefix> <romfs> --cases <case file>          the same for 3,000 small files with a few words changed
#
# as::Extractor::initialize runs on the file and makes the nodes; the rest comes from their functions, those of as::Handle, and
# as::Context::parseParameter. Around them stand stand-ins: a blackboard, command data, a model and listeners which note down what
# they are asked. Every value of the blackboard is the same: "board", 7, 4.5, true, (1.5, 2.5, 3.5); of the command data: 5.5.
import sys, os, struct, hashlib, multiprocessing, time, random, gzip
sys.dont_write_bytecode = True
sys.path[:0] = [os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', d) for d in ('ParamSchema', 'AIFiles')]
import ppexe as P, aiexe
from ppexe import *

INITIALIZE, HANDLE_VTABLE, AS_MGR = 0x710105fbb0, 0x71045db628, 0x7104639530
PARSE = {'F': 0x710087e444, 'B': 0x710076a978, 'S': 0x7100be5248, 'I': 0x7100f17ac8}      # as::Context::parseParameter
COMMAND_FLOAT, COMMAND_TEXT = 0x7100d091e0, 0x7100be539c                                  # as::CommandData::getValue
FIND_COMMAND, COMMAND_BY_GUID = 0x7100d0d634, 0x71022e296c
STATE_LINK, NEXT_STATE, FINISHED, VALID_NEXT = 0x7100d29ecc, 0x7100644cc8, 0x71022e3100, 0x71022e2f68
EVENT_LINKS, FRAME_LINKS, HAS_TAG = 0x7100c698cc, 0x71022e6268, 0x7100813da4
MORPH, SYNC_DATA, HAS_SYNC = 0x71022e6d48, 0x71022e6780, 0x71011c0038
EVENT_PARAM = {0x10: 0x710063d7fc, 0x20: 0x71022e1b44, 0x30: 0x71022e1b7c}                # as::Extractor::getEventParam
TRANSITION, SET_COMMAND_DATA = 0x7100dd5aac, 0x7100dd6290
SLOT, PARTIAL_NAME, PARTIAL = 0x7100f3fe4c, 0x7101f76574, 0x710090c1dc                    # getSlotIndex, getPartialName, as::Partial::reset
BONE = 0x710090fbd0                                                                       # getBoneUnkFloatIndex
BLEND_COUNT, BLEND_NAME, BLEND = 0x7102a79ca0, 0x71022e2c18, 0x7102a79cb0
XLINK_COUNT, XLINK_NAMES, XLINK_OF, REGISTER_XLINK = 0x7102a79b64, 0x7102a79bc0, 0x7102a79b84, 0x220
ADD_EXPRESSION = 0x7100eb9278

# What the nodes read: where their connections are, what goes with a child, and the offset of each value's flags.
LAYOUT = {1: (0x14, 'F', '0F 8B 10u'), 2: (0x14, 'S', '0S 8B 10u'), 8: (0x14, 'I', '0I 8B 10u'), 21: (0x14, '-', '0B 8B 10u'), 14: (0x18, 'W', '0u 4B cI 14u'), 16: (4, 'T', '0u'),
    17: (0x20, 'F', '0S 8S 10u 14u 18B'), 6: (0xc, 'F', '0F 8u'), 7: (0x18, '-', '0B 8I 10I'), 9: (4, '-', '0u'), 10: (4, '-', '0u'), 3: (0x20, '-', '0S 8u cu 10B 18F'), 11: (0x14, '-', '0u 4S cB'),
    18: (0x20, '-', '0S 8B 10B 18F'), 24: (8, '-', '0S'), 13: (0x10, '-', '0F 8B'), 12: (0x78, '-', '0F 8F 10F 18u 1cB 24B 2cI 34I 3cB 44F 4cF 54F 5cu 60F 68B 70B'), 19: (0x34, '-', '0u 4t 8B 10S 18S 20u 24B 2cB'),
    20: (0x1c, '-', '0S 8u cF 14u 18u'), 22: (8, '-', '0S'), 4: (0, '-', ''), 23: (0, '-', ''), 25: (0, '-', '')}
LAYOUT = {t: (c, k, [(int(p[:-1], 16), p[-1]) for p in v.split()]) for t, (c, k, v) in LAYOUT.items()}
NAN = 0x7fc0babe            # what every expression gives
S = [UC_ARM64_REG_S0 + i for i in range(3)]
RET = 0xd65f03c0
STATE = 0x6100000000        # +0 how much is noted, from +0x100 on: entries of 0x20 bytes
def movz(r, v, s=0): return 0xd2800000 | (s // 16) << 21 | v << 5 | r
f32 = lambda x: '%08x' % struct.unpack('<I', struct.pack('<f', x))
bits = lambda x: struct.unpack('<f', struct.pack('<I', x))[0]

class ASExe(P.Exe):
    def __init__(s):
        super().__init__(); u = s.u; u.mem_map(STATE, 0x400000)
        # note: an entry {number, x1, x2, w3} and s0 in the upper half of the last; then the code after it
        def note(n, *then, first=()): return s.keep(code(*first, movz(9, 0x61, 32), 0xf940012a, 0x8b0a012b, 0x9100814a, 0xf900012a, movz(12, n), 0xf900816c, 0xf9008561, 0xf9008962, 0xb9011963, 0xbd011d60, *then))
        cell = lambda d: s.keep(d)
        cells = [cell(struct.pack('<Q', cell(b'board\0'))), cell(struct.pack('<i', 7)), cell(struct.pack('<f', 4.5)), cell(b'\1' + bytes(7)), cell(struct.pack('<3f', 1.5, 2.5, 3.5))]
        give = lambda a: [movz(0, a & 0xffff), 0xf2a00000 | (a >> 16 & 0xffff) << 5, 0xf2c00000 | (a >> 32) << 5, RET]
        zero = s.keep(code(movz(0, 0), RET)); table = lambda d, n: s.keep(struct.pack('<%dQ' % (n // 8), *[d.get(8 * i, zero) for i in range(n // 8)]))
        s.board = s.keep(struct.pack('<2Q', table({0x130 + 8 * i: note(0x130 + 8 * i, *give(a)) for i, a in enumerate(cells)}, 0x300), 0))
        s.listener = s.keep(struct.pack('<Q', table({o: note(o, RET, first=[0xf9400021] * (o >= 0x28) + [0xb9400843, 0xf9400042] * (o == 0x48) + [0xf9400823, 0xf9400422, 0xf9400021] * (o == 0x18)) for o in range(0, 0x60, 8)}, 0x80)))     # the name, and a vector, as they are now
        # model: +8 the names of its bones, +0x10 their parents
        s.v_model = table({0x120: s.keep(code(0xf9400409, 0xf8627929, 0xeb03013f, 0x1a9f17e0, RET)), 0x128: s.keep(code(0xf9400809, 0xb8627920, RET))}, 0x200)
        jump = lambda at, to: u.mem_write(at, code(movz(16, to & 0xffff), 0xf2a00000 | (to >> 16 & 0xffff) << 5 | 16, 0xf2c00000 | (to >> 32) << 5 | 16, 0xd61f0200))
        jump(COMMAND_FLOAT, note(1, 0x1e22d000, RET)); jump(COMMAND_TEXT, note(2, *give(cell(b'command\0'))))
        jump(SET_COMMAND_DATA, note(3, RET, first=(0xaa0403e2,))); jump(VALID_NEXT, s.keep(code(movz(0, 1), RET)))
        mgr = s.keep(struct.pack('<I', 0) + bytes(0x100)); s.w(s.q(AS_MGR), mgr); u.mem_write(mgr + 0x50, struct.pack('<i', 2))
        s.ex_mgr = s.keep(bytes(0x40)); s.w(s.q(aiexe.EXPRESSION_MGR), s.ex_mgr)
        u.ctl_flush_tb(); s.top = s.q(s.heap + 0x40)
    def keep(s, d): a = s.alloc(len(d) + 8); s.u.mem_write(a, d); return a
    def notes(s):
        n = s.q(STATE)
        if not n: return []
        b = bytes(s.u.mem_read(STATE + 0x100, n)); s.w(STATE, 0); return [struct.unpack_from('<3QIf', b, o) for o in range(0, n, 0x20)]

class Reading:
    def __init__(s, e, data):
        s.e = e; u = e.u; e.w(e.heap + 0x40, e.top); s.b = b = data + bytes(16); s.f = e.put(b); s.size = len(data); s.lines = []; e.notes()
        x = s.x = e.put(bytes(0x100)); e.call(INITIALIZE, x, e.put(struct.pack('<2Q', e.heap, s.f)))
        s.h = struct.unpack_from('<27i', b, 0); s.handle = e.put(struct.pack('<3Q', HANDLE_VTABLE, 0, x) + bytes(0xe8))
        s.count = s.h[4]; s.nodes = 0x6c + 0x30 * s.h[3]; assert s.count + 1 == e.i(x + 0x38), 'nodes'
        n = s.count; s.elements = struct.unpack('<%dQ' % n, u.mem_read(e.q(x + 0x40), 8 * n)) if n else ()
        s.controller = e.put(bytes(0x300)); s.map = e.put(bytes(0x40)); s.states = e.put(bytes(8)); s.tags = e.put(bytes(0x10)); s.ctx = e.put(bytes(0x400))
        e.w(s.ctx + 0x20, s.handle, e.board); e.w(s.ctx + 0x68, s.states); e.w(s.ctx + 0x90, s.controller); e.w(s.ctx + 0x70, e.put(b'\xff' * 0x40)); e.w(s.ctx + 0x1a0, s.tags)
        # what goes with an active node: +0 the node, +0x60 its expressions: a list with one, for the address that is asked for
        s.node = e.put(bytes(0x200)); s.expr = e.put(bytes(0x80)); l = e.put(bytes(0x40)); e.w(l + 0x10, 0, s.expr, 1); e.w(s.expr, 0, l + 0x10); e.w(s.node + 0x60, l); e.w(s.node + 0xa0, 1)
        s.key = s.h_(0x18, x) << 16 & 0xffffffff
        s.lone = e.put(struct.pack('<QHHIQ', 0, 0, 0xffff, 0, x)); s.out = e.put(bytes(0x100))
    def i(s, o): return struct.unpack_from('<i', s.b, o)[0]
    def u16(s, o): return struct.unpack_from('<H', s.b, o)[0]
    def at(s, o): return s.b[o:s.b.index(b'\0', o)].decode('utf8')
    def name(s, o): return s.at(s.h[9] + o)
    def text(s, a): return s.at(a - s.f) if s.f <= a < s.f + s.size else s.e.cstr(a)
    def names(s, o): return [s.name(s.i(o + 4 + 4 * k)) for k in range(s.i(o))] if o else []
    def pointer(s, a): return s.e.put(struct.pack('<Q', a))
    def h_(s, slot, *a): return s.e.vcall(s.handle, slot, *a)
    def say(s, *a): s.lines.append(' '.join(map(str, a)))
    def s0(s): return s.e.u.reg_read(S[0])

    def value(s, kind, o, el=None, states=None):
        """What parseParameter gives for the value whose flags are at this offset of the file."""
        e = s.e; u = e.u; a = s.f + o + 4; el = el or s.lone; mark = lambda v: e.w(s.expr + 0x18, a) or u.mem_write(s.expr + 0x30, v)
        mark(struct.pack('<Q', s.f if kind == 'S' else NAN)); u.reg_write(S[0], 0x3f800000)
        r = e.call(PARSE[kind], *((s.ctx, a, el, s.node, 0, 0, 0) if kind == 'F' else (s.ctx, a, el, s.node, 0, 0)))
        said = ''.join('%x:%d ' % (n[0], n[1] & 0xffffffff) for n in e.notes())
        if kind == 'F':
            r = s.s0(); v = 'expression' if r == NAN else '%08x' % r
            if states:      # how the node's own controllers go on: from nothing, and from 3
                for start in 0x7f800000, 0x40400000:
                    u.mem_write(states, struct.pack('<I', start)); u.reg_write(S[0], 0x3f800000); e.call(PARSE[kind], s.ctx, a, el, s.node, 0, 0, 0); e.notes(); v += ' %08x>%08x' % (s.s0(), e.i(states) & 0xffffffff)
        elif kind == 'S': v = 'expression' if r == s.f else s.text(r)
        elif kind == 'I': r &= 0xffffffff; v = 'expression' if r == NAN else str(struct.unpack('<i', struct.pack('<I', r))[0])
        else:
            v = str(r & 1)
            if r & 1 and not said: mark(bytes(8)); v = '1' if e.call(PARSE[kind], s.ctx, a, el, s.node, 0, 0) & 1 else 'expression'
        return said + v
    def plain(s, kind, o): return str(s.i(o)) if kind == 'u' else ','.join(s.names(s.i(o)))

    def read(s):
        e = s.e; u = e.u; h = s.h; i = s.i
        s.say('%x' % h[1], s.text(s.h_(0x218, 0)), s.h_(0x198) & 0xffffffff)
        for k in range(s.h_(0x38) & 0xffffffff):
            a = s.h_(0x1c8, k) - s.f; n = s.h_(0x40, k); found = e.call(FIND_COMMAND, s.handle, s.pointer(n), s.out, s.out + 8, 0, s.out + 0x10); assert found and e.q(s.out) == a + s.f, 'command'
            none = e.call(FIND_COMMAND, s.handle, s.pointer(e.put(s.text(n).encode() + b'!\0')), s.out, s.out + 8, 0, s.out + 0x18)
            s.say('command', s.text(n), e.i(s.out + 0x10) & 0xffff, none, s.b[a + 0x1c:a + 0x2c].hex(), struct.unpack('<H', u.mem_read(found + 0xa, 2))[0], i(a + 0x18), s.value('F', a + 8), s.value('B', a + 0x10), *s.names(i(a + 4)))
        for k in range(s.count): s.read_node(k)
        for k in range(s.h_(0x1f0) & 0xffffffff): s.event(k, s.h_(0x1d8, k) - s.f)
        s.transitions(); s.partials(); s.bones(); s.board()
        for k in range(s.h_(0x28) & 0xffffffff): s.say('tag', s.text(s.h_(0x30, k)))
        e.vcall(s.handle, REGISTER_XLINK, e.listener); L = e.notes(); assert len(L) == e.call(XLINK_COUNT, s.handle) & 0xffffffff
        for k, (_, a, b, c, _) in enumerate(L): e.call(XLINK_NAMES, s.handle, k, s.out, s.out + 8); assert (e.q(s.out), e.q(s.out + 8)) == (a, b); s.say('xlink', s.text(a), s.text(b), s.text(a >> 32 << 32 | c))
        for k in range(e.call(BLEND_COUNT, s.handle) & 0xffffffff if h[26] else 0): n = s.text(e.call(BLEND_NAME, s.handle, k)); e.call(BLEND, s.handle, k); s.say('blend', n, '%08x' % s.s0())
        x = h[24]
        if x:
            for k in range(i(x + i(x + 0x18))):
                o = s.out; e.call(aiexe.EXPRESSION, s.f + x, k, o, o + 8, o + 0x10, o + 0x18, o + 0x20, o + 0x22); cut = lambda p: s.b[e.q(p) - s.f:e.q(p) - s.f + 8 * e.i(p + 8)].hex() if e.q(p) else ''
                s.say('expression', cut(o), '|', cut(o + 0x10), '|', *struct.unpack('<2H', u.mem_read(o + 0x20, 4)))
        assert not e.unknown, e.unknown
        return '\n'.join(s.lines) + '\n'

    def read_node(s, k):
        e = s.e; u = e.u; i = s.i; o = s.nodes + 0x24 * k; el = s.elements[k]; t, n = struct.unpack('<2H', u.mem_read(el + 8, 4)); assert n == k
        tags = s.names(i(o + 4)); body = i(o + 8); con, child, params = LAYOUT[t]; first, c = struct.unpack_from('<2H', s.b, o + 0xc); e.w(s.node, el)
        for g in tags: assert e.call(HAS_TAG, el, e.put(struct.pack('<2Q', 1, s.pointer(e.put(g.encode() + b'\0'))))) & 1
        guid = struct.unpack('<H', u.mem_read(s.h_(0x48, s.f + o + 0x14) + 0xa, 2))[0]
        s.say('node', k, 'type', t, s.b[o + 0x14:o + 0x24].hex(), guid, struct.unpack('<i', struct.pack('<I', e.call(XLINK_OF, s.handle, k, s.x) & 0xffffffff))[0], first, c, *tags)
        states = None
        if c:
            states = e.put(struct.pack('<%dI' % c, *[0x7f800000] * c)); e.u.mem_write(s.map, struct.pack('<3QIIQQHH', 0, 0, 0, s.key | k, 0, c, states, first, c))
        for j, kind in params:
            if kind in 'ut': s.say(' %x' % j, s.plain(kind, body + j)); continue
            f = i(body + j) & 0xffffffff; mine = kind == 'F' and c and f >> 30 == 3 and not f >> 24 & 1 and first <= (f & 0xffff) < first + c
            if mine: e.w(s.states, 0)
            v = s.value(kind, body + j, el)
            if mine: e.w(s.states, s.map); v = v + s.value(kind, body + j, el, states + 4 * ((f & 0xffff) - first))[len(v):]; e.w(s.states, 0)
            s.say(' %x' % j, v)
        conn = e.vcall(el, 0xd8); assert conn == s.f + body + con, 'connections'; conn -= s.f; pair = lambda p: s.b[conn + 2 * p:conn + 2 * p + 2]
        ring = e.put(struct.pack('<Q3i', e.put(bytes(0x200)), 0x100, 0, 0)); count = e.put(bytes(8)); places = []
        for j in range(pair(2)[0]):
            p = i(conn + 0xc + 4 * (pair(2)[1] + j)); places.append(p); v = []
            if child in 'FSIW': v.append(s.value({'W': 'F'}.get(child, child), p, el))
            if child == 'F': v.append(s.value('F', p + 8, el))
            if child == 'T' and j + 1 < pair(2)[0]: v.append(','.join(s.names(i(p))))
            s.say(' child', e.vcall(el, 0xe0, j) & 0xffffffff, *v)
        if t in (1, 2, 8, 21, 16) and places: s.selects(t, el, body, places)
        links = [struct.unpack('<i', struct.pack('<I', e.i(e.call(STATE_LINK, el, j)) & 0xffffffff))[0] for j in range(pair(3)[0])]
        for l in links:
            if l < 0: continue
            p = s.h[11] + 4 + 0x60 * l; v = []
            for q in range(4):
                z = p + 0x10 + 0x14 * q; kind = s.u16(z)
                if not kind: break
                kind = {1: 'F', 2: 'I', 3: 'B'}.get(kind, 'S'); v.append('(%s %d %s %s)' % (kind, s.u16(z + 2), s.value(kind, z + 4, el), s.value(kind, z + 12, el)))
            r = []
            for over in 0, 1: e.w(s.node + 0xa0, over); r.append(e.call(FINISHED, s.f + p, el, s.ctx, s.node) & 1); e.notes()
            s.say(' link', s.u16(p + 2), i(p + 4), s.b[p + 8], *r, *v)
        if links or not s.b[o + 3] & 1:
            for asked in 0, 1:
                if asked and any(l >= 0 and i(s.h[11] + 8 + 0x60 * l) == 2 for l in links): continue
                r = e.call(NEXT_STATE, s.x, el, s.ctx, s.node, asked, 1); e.notes(); s.say(' next', '-' if r == 0 else 'stay' if r == 1 else struct.unpack('<H', u.mem_read(r + 0xa, 2))[0])
        else: s.say(' closed') if e.call(NEXT_STATE, s.x, el, s.ctx, s.node, 1, 1) == 0 else None
        e.call(EVENT_LINKS, el, s.ctx, s.node, ring, count); q, _, _, m = struct.unpack('<Q3i', u.mem_read(ring, 20)); u.mem_write(s.node + 0xa0, struct.pack('<Q', 1))
        if m: s.say(' events', *struct.unpack('<%dh' % m, u.mem_read(q, 2 * m)))
        out = e.put(b'\xff' * 0x80); e.call(FRAME_LINKS, el, out, s.ctx); a, b = struct.unpack('<2h', u.mem_read(out + 0x58, 4))
        if pair(5)[0]: s.say(' frames', a, b)
        sync = [s.h[14] + 0x18 * i(s.h[15] + 4 * (s.u16(o + 0x10) + j)) for j in range(s.b[o + 2])]
        for p in sync: s.say(' sync', s.u16(p), s.b[p + 8:p + 0x18].hex())
        if sync:
            u.mem_write(s.ctx + 0xd8, struct.pack('<f', 9))
            if e.call(MORPH, el, s.ctx, s.out) & 1: e.notes(); kind, x, y = struct.unpack('<3I', u.mem_read(s.out, 12)); s.say(' morph', '%08x' % x, y)
            r = e.call(SYNC_DATA, el)
            if r: s.say(' step', s.value('F', r - s.f, el), s.value('F', r - s.f + 8, el))
            s.say(' missing', e.call(HAS_SYNC, el, 3) & 1)

    def selects(s, t, el, body, places):
        """Which child the node takes for each value that its children name (its own value is replaced for that)."""
        e = s.e; u = e.u; r = []; at = s.f + body
        def go(): v = e.vcall(el, 0xf0, s.ctx, s.node, 0) & 0xffff; e.notes(); r.append(v)
        if t == 16:
            u.mem_write(s.ctx + 0xe0, struct.pack('<2i', 0, 0))
            for p in places[:-1]:
                for g in s.names(s.i(p)): u.mem_write(s.ctx + 0x198, struct.pack('<i', 1)); e.w(s.tags, e.put(g.encode() + b'\0')); go()
            u.mem_write(s.ctx + 0x198, bytes(4)); go(); s.say(' selects', *r); return
        old = bytes(u.mem_read(at, 8))
        if t == 21: L = [struct.pack('<2I', 0, x) for x in (0, 1)]
        elif t == 2: L = [struct.pack('<Ii', 0, s.i(p + 4)) for p in places if s.i(p) >= 0]
        else: L = [struct.pack('<Ii', 0, s.i(p + o)) for p in places for o in ((4,) if t == 8 else (4, 12)) if s.i(p + o - 4) >= 0]
        for v in L: u.mem_write(at, v); go()
        u.mem_write(at, old); s.say(' selects', *r)

    def event(s, k, o):
        e = s.e; i = s.i; n, m = i(o), i(o + 4); s.say('event', k, n, m)
        for j in range(n + m):
            a = o + 8 + 0x18 * j if j < n else o + 8 + 0x18 * n + 0x1c * (j - n); w = struct.unpack_from('<6i', s.b, a); p = w[2]; v = []
            for q in range(i(p)):
                x = i(p + 4 + 4 * q); kind = x >> 24 & 0xff; z = x & 0xfffffff
                if kind == 0x40: v.append(s.name(i(z + 4))); continue
                r = e.call(EVENT_PARAM[kind], s.x, s.f + a, q); v.append(str(r & 1) if kind == 0x10 else str(struct.unpack('<i', struct.pack('<I', r & 0xffffffff))[0]) if kind == 0x20 else '%08x' % s.s0())
            s.say(' ' + s.name(w[0]), '%08x %08x' % (w[3] & 0xffffffff, w[4] & 0xffffffff), '%08x' % (w[5] & 0xffffffff), *(['%08x' % (i(a + 0x18) & 0xffffffff)] if j >= n else []), '|', *v)

    def transitions(s):
        """What the exe sets between any two commands that a transition names, and a third that none does."""
        e = s.e; u = e.u; i = s.i; o = s.h[21]; done = set()
        for g in range(i(o)):
            c, mask, first = struct.unpack_from('<iIi', s.b, o + 8 + 12 * g); slot = (mask & -mask).bit_length() - 1
            if not mask or c < 1: continue
            for k in range(c):
                t = first + 0x20 * k; x = struct.unpack_from('<h', s.b, t + 10)[0]; more = [i(i(s.h[25] + 4 * x) + 4)] if x > 0 and i(i(s.h[25] + 4 * x)) > 0 else []
                for a in {i(t), None}:
                    for b in [i(t + 4), None] + more:
                        A, B = [s.name(z) if z is not None and s.name(z) else '?' for z in (a, b)]
                        if (slot, A, B) in done: continue
                        done.add((slot, A, B))
        for slot, A, B in sorted(done):
            u.mem_write(s.ctx + 0xb8, bytes([slot])); z = [s.pointer(e.put(n.encode() + b'\0')) for n in (A, B)]; e.call(TRANSITION, s.handle, e.listener, *z, s.ctx); v = []
            for n, x1, x2, x3, f in e.notes():
                if n == 3: v.append('data %d' % x1 + (' ' + s.value('F' if x1 == 4 else 'I', x2 - s.f - 4) if x1 in (4, 5, 7) else '')); continue
                if n not in (0x28, 0x30, 0x38, 0x40, 0x48): v.append('%x:%d' % (n, x1 & 0xffffffff)); continue
                v.append(s.text(x1) + '=' + (s.text(x2) if n == 0x28 else str(struct.unpack('<i', struct.pack('<I', x2 & 0xffffffff))[0]) if n == 0x30 else f32(f) if n == 0x38 else str(x2 & 1) if n == 0x40 else ' '.join('%08x' % z for z in (x2 & 0xffffffff, x2 >> 32, x3))))
            u.mem_write(s.ctx + 0xb8, b'\0'); s.say('from', slot, A, 'to', B, *v)

    def partials(s):
        e = s.e; o = s.h[13]; part = e.put(bytes(0x80)); e.w(part + 0x18, e.listener, s.handle)
        for k in range(s.h[6]):
            n, w, a, b = struct.unpack_from('<hHii', s.b, o); name = e.call(PARTIAL_NAME, s.handle, k); e.call(PARTIAL, part, k, 0, 1)
            L = [x for x in e.notes() if x[0] == 0x10]; assert len(L) == max(n, 0)
            s.say('partial', s.text(name), e.call(SLOT, s.handle, s.pointer(name)) & 0xff, s.name(b), w & 1, *['%s %d %d' % (s.name(s.i(o + 12 + 8 * j)), struct.unpack('<h', struct.pack('<H', x[2] & 0xffff))[0], x[3] & 1) for j, x in enumerate(L)]); o += 12 + 8 * n

    def bones(s):
        """The weights that a model gets which has every named bone alone, with a child and a grandchild, and all of them in one row."""
        e = s.e; u = e.u
        for k in range(s.h[19]):
            g = s.h[18] + 16 * k; first, name, n, _ = struct.unpack_from('<4i', s.b, g); n = min(n, 400); N = [s.f + s.h[9] + s.i(first + 8 * j) for j in range(n)]; total = 4 * n
            parents = [0xffff] * n + list(range(2 * n)) + [3 * n + j - 1 if j else 0xffff for j in range(n)]; model = e.put(struct.pack('<3Q', e.v_model, e.put(struct.pack('<%dQ' % (total + 1), *N, *[0] * (2 * n), *N, 0)), e.put(struct.pack('<%dI' % (total + 1), *parents, 0))))
            own = e.put(struct.pack('<2Q', total, e.put(b'\xff' * (total + 8)))); below = e.put(b'\xff' * 0x808); cap = 0x100
            free = [e.put(bytes(8)) for _ in range(cap)]; [e.w(a, b) for a, b in zip(free, free[1:] + [0])]; one = e.put(struct.pack('<f', 1)); L = e.put(struct.pack('<2iQQ', 1, cap, e.put(struct.pack('<Q', one) + bytes(8 * cap)), free[0])); r = []
            for j in range(total):
                e.w(STACK + 0x1ff000, L, 0); e.call(BONE, s.x, s.f + g, s.f + first, model, 0, j, own, below)
            idx = bytes(u.mem_read(e.q(own + 8), total)); m = e.i(L); at = struct.unpack('<%dQ' % m, u.mem_read(e.q(L + 8), 8 * m)); v = ['%08x' % (e.i(a) & 0xffffffff) for a in at]
            s.say('bones', s.name(name), *[v[j] for j in idx])

    def board(s):
        e = s.e; o = s.h[8]
        for t in range(5):
            for k in range(s.h_(0x50 + 8 * t) & 0xffff):
                n = s.h_(0xc8 + 8 * t, k); r = s.h_(0x78 + 8 * t, k); f = s.s0()
                v = s.text(r) if t == 0 else str(struct.unpack('<i', struct.pack('<I', r & 0xffffffff))[0]) if t == 1 else '%08x' % f if t == 2 else str(r & 1) if t == 3 else ' '.join('%08x' % x for x in struct.unpack('<3I', e.u.mem_read(r, 12)))
                info = s.h_(0x168 + 8 * t, k); from_ = s.h_(0x140 + 8 * t, k)
                s.say('board', t, s.text(n), v, s.h_(0xf0 + 8 * t, s.pointer(n)) & 0xffff, *([s.text(from_), *struct.unpack('<3I', e.u.mem_read(info + 4, 12))] if info else []))

def layout(e):
    """as::Element::registerExpressionParams names every value of a node that can be an expression: it has to be in LAYOUT, and all of LAYOUT there."""
    said = []; h = e.u.hook_add(UC_HOOK_CODE, lambda u, a, z, d: said.append(u.reg_read(X[1])), begin=ADD_EXPRESSION, end=ADD_EXPRESSION); bad = 0
    for t, (con, child, params) in LAYOUT.items():
        e.w(e.heap + 0x40, e.top); head = struct.pack('<4s26i', b'ASB ', 0x417, 0, 0, 1, *[0] * 3, 0x200, 0x100, 0x180, 0x180, 0x180, 0x180, 0x180, 0x180, 0x180, 0, 0x180, 0, 1, 0x180, 0x180, 0, 0, 0, 0x180)
        b = bytearray(head.ljust(0x6c, b'\0') + struct.pack('<HBBii', t, 0, 0, 0, 0x240) + bytes(0x40)); b = b.ljust(0x240, b'\0') + b'\0' * 0x200
        for j in range(0, con, 4): struct.pack_into('<I', b, 0x240 + j, 0x81000000)
        c = 0x240 + con; b[c:c + 12] = bytes(12); b[c + 4:c + 6] = bytes([2, 0]); struct.pack_into('<2i', b, c + 12, 0x340, 0x360)
        for j in range(0x340, 0x380, 4): struct.pack_into('<I', b, j, 0x81000000)
        f = e.put(bytes(b)); x = e.put(bytes(0x100)); e.call(INITIALIZE, x, e.put(struct.pack('<2Q', e.heap, f))); el = e.q(e.q(x + 0x40)); said.clear(); cx = e.put(bytes(0x200)); e.w(cx + 0xa0, e.put(bytes(0x20)))
        e.vcall(el, 0x98, e.put(bytes(0x40)), cx); got = [a - f - 0x240 - 4 for a in said]; own = {g for g in got if g < con}; want = {j for j, k in params if k not in 'ut'}; kids = sorted(g + 0x240 - 0x340 for g in got if g >= 0x100)
        ok = own <= want and kids in ([0],) if t == 14 else own <= want and kids == {'F': [0, 8, 0x20, 0x28], '-': [], 'T': []}.get(child, [0, 0x20]); bad += not ok; print('type', t, ('ok' + (', never an expression: %s' % ' '.join(sorted(map(hex, want - own))) if want - own else '')) if ok else 'exe %s %s, here %s' % (sorted(map(hex, own)), kids, sorted(map(hex, want))))
    e.u.hook_del(h); return bad

def change(d, rng):
    """A few other words in a file: what no file of the game has, but the exe knows how to read."""
    w = {}; i = lambda o: w[o] if o in w else struct.unpack_from('<i', d, o)[0]
    def put(o, v): w[o] = struct.unpack('<i', struct.pack('<f', v))[0] if isinstance(v, float) else struct.unpack('<i', struct.pack('<I', v & 0xffffffff))[0]
    number = lambda: rng.choice([0.0, 1.0, -1.0, 0.5, 3.0, 5.5, 90.0, -170.0, 179.0, 200.0, 370.0, -400.0, round(rng.uniform(-8, 8), 3), round(rng.uniform(-400, 400), 2)])
    def source(o, kind):
        L = [0, 0x80000000 | rng.randrange(6)]
        if kind == 'F': L += [0x80000000 | rng.randrange(1, 4) << 26 | rng.randrange(3), 0x82000000 | rng.randrange(8)]
        if kind == 'S': L += [0x82000000 | rng.randrange(8)]
        v = rng.choice(L); put(o, v)
        if not v: put(o + 4, number() if kind == 'F' else i(o + 4) if i(o) >= 0 and kind == 'S' else 0 if kind == 'S' else rng.randrange(2) if kind == 'B' else rng.randrange(-2, 9))
    nodes = 0x6c + 0x30 * i(0xc); controllers, links = i(0x40), i(0x2c)
    for _ in range(rng.randrange(1, 5)):
        what = rng.randrange(5); k = rng.randrange(i(0x10)) if i(0x10) else 0; o = nodes + 0x24 * k; t, n = d[o], struct.unpack_from('<H', d, o + 0xe)[0]
        if what < 2 and n:
            c = controllers + 0x20 * (struct.unpack_from('<H', d, o + 0xc)[0] + rng.randrange(n)); put(c, rng.choice([0x80000000 | rng.randrange(8), rng.randrange(6)]))
            put(c + 4, rng.choice([0.0, -1.0, 0.25, 1.0, 3.0, 30.0, 500.0])); put(c + 8, rng.randrange(6)); [put(c + q, number()) for q in (12, 16, 20)]; a, b = number(), number(); put(c + 24, a); put(c + 28, b)
        elif what == 2 and i(links):
            l = links + 4 + 0x60 * rng.randrange(i(links)); put(l + 4, rng.randrange(3)); put(l + 8, rng.randrange(2)); kinds = [rng.randrange(1, 4) for _ in range(rng.randrange(5))] + [0] * 4
            for q in range(4):
                z = l + 0x10 + 0x14 * q; put(z, kinds[q] | rng.randrange(7) << 16)
                if kinds[q]: source(z + 4, ' FIB'[kinds[q]]); source(z + 12, ' FIB'[kinds[q]])
        elif what == 3 and i(0x4c):
            g = i(0x48) + 16 * rng.randrange(i(0x4c)); put(g + 12, rng.randrange(2)); m = i(g + 8)
            for q in range(min(m, 6)): put(i(g) + 8 * rng.randrange(m) + 4, rng.choice([-1.0, -2.0, -1.33333, 0.0, 0.123456, 0.99999, 1.0, 2.5]))
        elif what == 4 and i(0x10) and LAYOUT[t][2]:
            j, kind = rng.choice(LAYOUT[t][2])
            if kind in 'FIB': source(i(o + 8) + j, kind)
    b = bytearray(d); [struct.pack_into('<i', b, o, v) for o, v in w.items()]; return bytes(b), w

def text(d): return Reading(E, d).read()
def start(prefix): global E; load_image(prefix); E = ASExe()
def work(d):
    try: return hashlib.sha256(d).digest()[:8] + hashlib.sha256(text(d).encode('utf8')).digest()[:8], None
    except Exception as e: return b'', '%s: %r' % (d[struct.unpack_from('<i', d, 0x24)[0] + struct.unpack_from('<i', d, 8)[0]:].split(b'\0')[0].decode(), e)

def case(a):
    d, seed = a; rng = random.Random(seed); b, w = next(x for x in (change(d, rng) for _ in iter(int, 1)) if x[1]); return '%s %s %s' % (hashlib.sha256(d).digest()[:8].hex(), ','.join('%x:%x' % (o, v & 0xffffffff) for o, v in sorted(w.items())), hashlib.sha256(text(b).encode('utf8')).digest()[:8].hex())

if __name__ == '__main__':
    prefix, romfs = sys.argv[1:3]
    if sys.argv[3] == '--layout': start(prefix); sys.exit(layout(E))
    elif sys.argv[3] == '--text':
        start(prefix); sys.stdout.reconfigure(encoding='utf8')
        if os.path.exists(sys.argv[4]): print(); print(text(open(sys.argv[4], 'rb').read()), end='')
        else: p, d = next((p, d) for p, d in aiexe.romfs_files(romfs, ('.asb',)) if sys.argv[4] in p); print(p); print(text(d), end='')
    elif sys.argv[3] == '--cases':
        files = {hashlib.sha256(d).digest(): d for _, d in aiexe.romfs_files(romfs, ('.asb',))}; L = sorted((d for d in files.values() if len(d) < 60000 and any(change(d, random.Random(k))[1] for k in range(20))), key=lambda d: hashlib.sha256(d).digest())
        with multiprocessing.Pool(12, start, (prefix,)) as pool: out = pool.map(case, [(L[k % len(L)], k) for k in range(3000)], 20)
        print(len(out), 'cases from', len(L), 'files'); gzip.GzipFile(sys.argv[4], 'wb', mtime=0).write('\n'.join(out).encode())
    else:
        t = time.time(); files = {hashlib.sha256(d).digest(): d for _, d in aiexe.romfs_files(romfs, ('.asb',))}; print(len(files), 'files', round(time.time() - t), 's'); L = sorted(files.values(), key=len, reverse=True)
        with multiprocessing.Pool(12, start, (prefix,)) as pool: out = sorted(pool.imap_unordered(work, L, 2))
        bad = [w for _, w in out if w]; print(*bad[:20], len(bad), 'failed', sep='\n')
        if not bad: open(sys.argv[3], 'wb').write(b''.join(o for o, _ in out))
        print('done', round(time.time() - t), 's')
