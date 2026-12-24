# Reads event flow files (.bfevfl) and cut infos (.cutinfo) with the code of the TotK 1.2.1 exe itself. Shared by eventexe.py and eventcases.py.
# Run by the exe: ResEventFlowFile::ResCast (0x7100cd12b4), SetEntryPoint and Build of FlowchartContext::Builder with all that they call, Start and
# ProcessContextNode (0x710267d570) for every event, ParamAccessor and EventArg::parseArguments (0x7100f55350), VariablePack::Init, TimelineObj's Build and
# CalcImpl (0x7102680b30), getCutIndexByCurrentTime (0x7100ea6254), CutInfoResource::setResource, onCutEnd (0x710124a3c8) and applyToActor, the readers of the
# tables EventSetting and GameAnalyzedEventInfo, and loadResources of flowcharts, timelines and cut infos.
# Stood in for: the memory manager, the loader (which files it is asked for is written down), and what an actor does or answers.
import os, sys, struct, hashlib
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
P.HEAP_SIZE = 0x8000000
from ppexe import *

RES_CAST, CONTEXT, SET_ENTRY, BUILD, START, NODE, NEXT = 0x7100cd12b4, 0x7100d01b98, 0x710267e594, 0x7100d020b0, 0x71011df2f8, 0x710267d570, 0x710267d5f0
ACCESSOR, ACCESSOR_NODE, PARSE, WAIT_END, PACK, PACK_INIT = 0x710267bd6c, 0x710267bd7c, 0x7100f55350, 0x7100f557ec, 0x710267c5f0, 0x710267c6e8
TIMELINE, TIMELINE_BUILD, REGISTER, CALC, CUT_INDEX = 0x7101135d0c, 0x7100d04d00, 0x7100d04fc8, 0x7102680b30, 0x7100ea6254
SET_CUTINFO, CUT_END, ANALYZED_ROW, GET_ACTOR, WRITER, PHYSICS, CLOTH, PLACE, G_CONTAINER, G_GAME = 0x71013e7a04, 0x710124a3c8, 0x71007e0dc0, 0x7100fafda8, 0x7100ff40e4, 0x7100de4690, 0x7101086378, 0x71013e4cac, 0x710462fe48, 0x710462e818
SETTING_ROWS, ANALYZED_ROWS, BASE_NAME = 0x71008f3810, 0x710075a380, 0x71007787b0
FLOW_FILES, TIMELINE_FILES, CUTINFO_FILE, LOAD_SYNC, LOAD, LOAD_ASYNC, ENTRY_MGR, ITER, ITER_KEY = 0x7100d00b74, 0x7100d04474, 0x710127c9b4, 0x710076f8f0, 0x71007b6f38, 0x71007b7070, 0x7104640ab8, 0x7100dd5a20, 0x710075aa4c
SEEN, BINDING, HAND_ON, REGISTER_ACTION, REGISTER_QUERY = 0x71026803a0, (0x7102680410, 0x71026804d8), 0x7102680560, 0x7100d05140, 0x710267f600
G_ALLOC, FILES, ROOM = 0x71046409e0, 0x7600000000, 0x100000000
NONE = 0xffff
sha = lambda d: hashlib.sha256(d).hexdigest()[:16]
bits = lambda f: '%08x' % struct.unpack('<I', struct.pack('<f', f))[0]
text = lambda b: b.decode('utf8', 'replace')

class Outside(Exception): "the exe reads and writes next to its own lists: what comes out is chance"
class Events(Exe):
    def __init__(s):
        super().__init__(); s.register(); u = s.u; z = s.alloc                       # register: the exe's startup code, which makes some of its objects
        # evflAlloc(size, align, heap) and evflFree
        s.w(s.halloc + 0x80, 0); u.mem_write(s.halloc + 0x80, code(0xf9402043, 0x91003c63, 0x927cec63, 0x8b000064, 0xf9002044, 0xaa0303e0, 0xd65f03c0)); s.none = STUB + 0xfff8
        s.w(G_ALLOC, s.halloc + 0x80, s.none); s.allocator = s.put(struct.pack('<4Q', s.halloc + 0x80, s.none, s.heap, s.heap))
        s.act, s.ask = STUB + 0xfe00, STUB + 0xfe10; s.hook(s.act, s._act); s.hook(s.ask, s._ask); s.did = None; s.answer = 0; s.next = None; s.waits = None
        def to(uc, a, n, d): s.next = uc.reg_read(X[21]) & 0xffff; uc.emu_stop()
        u.hook_add(UC_HOOK_CODE, to, begin=NEXT, end=NEXT)
        def wait(uc, a, n, d): s.waits = uc.mem_read(uc.reg_read(UC_ARM64_REG_SP) + 0x20, 1)[0]
        u.hook_add(UC_HOOK_CODE, wait, begin=WAIT_END, end=WAIT_END)
        # Build goes outside of its own lists: the number of an event for which its bits have no room, or of an actor without a binding
        def far(what):
            def on(uc, a, n, d):
                if what(): s.outside = True; uc.emu_stop()
            return on
        r = lambda k: u.reg_read(X[k]); w8 = lambda: r(8) & 0xffffffff
        u.hook_add(UC_HOOK_CODE, far(lambda: (r(2) & 0xffffffff) >= (s.i(r(19) + 8) + 63 & ~63)), begin=SEEN, end=SEEN)
        for at in BINDING: u.hook_add(UC_HOOK_CODE, far(lambda: w8() >= s.i(r(20) + 0x20)), begin=at, end=at)
        def handed(uc, a, n, d): s.last = s.q(r(0) + 0x10) + 0x48 * s.i(r(0) + 0x18) if (r(1) & 0xffffffff) >= s.i(r(0) + 0x18) else 0       # x0: 8 behind its start
        u.hook_add(UC_HOOK_CODE, handed, begin=HAND_ON, end=HAND_ON)
        for at in REGISTER_ACTION, REGISTER_QUERY: u.hook_add(UC_HOOK_CODE, far(lambda: s.last and r(0) in (s.last, s.last + 0x18)), begin=at, end=at)
        def first(uc, a, n, d):
            if s.starts: uc.emu_stop()
        u.hook_add(UC_HOOK_CODE, first, begin=NODE, end=NODE)
        s.places = {}; s.lent = []; s.top = FILES; s.asked = []
        ask = lambda p: s.asked.append(s.cstr(s.q(p))) or 1; s.hook(LOAD_SYNC, lambda b, p, *_: ask(p)); s.hook(LOAD, lambda b, p, *_: ask(p)); s.hook(LOAD_ASYNC, lambda system, b, p, *_: ask(p))
        s.info_row = s.setting_row = 0; vt = z(0x100); s.components = s.put(struct.pack('<Q', vt)); a, b = STUB + 0xfe20, STUB + 0xfe30; s.w(vt + 0x40, a); s.w(vt + 0x30, b); s.hook(a, lambda *_: s.info_row); s.hook(b, lambda *_: s.setting_row)
        s._cuts(); s.unmapped = []
        s.mark = s.q(s.heap + 0x40)
    def hook(s, at, f):
        def on(u, a, z, d): r = f(*[u.reg_read(x) for x in X[:6]]); u.reg_write(X[0], (r or 0) & 0xffffffffffffffff); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        s.u.hook_add(UC_HOOK_CODE, on, begin=at, end=at)
    def cstr(s, a):
        b = b''
        while b'\0' not in b: n = 0x1000 - (a & 0xfff); b += s.bytes(a, n); a += n
        return text(b[:b.index(b'\0')])
    def bytes(s, a, n): return bytes(s.u.mem_read(a, n)) if n > 0 else b''
    def h(s, a): return struct.unpack('<H', s.u.mem_read(a, 2))[0]
    def f(s, a): return struct.unpack('<f', s.u.mem_read(a, 4))[0]
    def reset(s, to=None):
        "forget what was made since; files that are loaded stay"
        to = to or s.mark; a = s.q(s.heap + 0x40); s.u.mem_write(to, bytes(max(a - to, 0))); s.w(s.heap + 0x40, to)
    def call(s, f, *a):
        for i, v in enumerate(a): s.u.reg_write(X[i], v & 0xffffffffffffffff)
        s.u.reg_write(UC_ARM64_REG_SP, STACK + 0x1ff000); s.u.reg_write(UC_ARM64_REG_LR, RET); s.why = None; s.outside = False; s.last = 0
        try: s.u.emu_start(f, RET, timeout=int(s.limit * 1e6))
        except UcError as e: raise Exception('%s: %s, pc %x' % (e, s.why, s.u.reg_read(UC_ARM64_REG_PC)))
        if s.outside: raise Outside()
        if s.limit and s.next is None and not s.starts and s.u.reg_read(UC_ARM64_REG_PC) != RET: raise Exception('Invalid: it does not end')
        return s.u.reg_read(X[0])

    # ---- files
    def load(s, name, d):
        "a file of the game: it stays where it is. Between two of them there is nothing"
        if name not in s.places: n = len(d) + 0xfff & ~0xfff; s.u.mem_map(s.top, n); s.u.mem_write(s.top, d); s.places[name] = s.top; s.lent.append((s.top, n)); s.top += n + 0x1000; s.call(RES_CAST, s.places[name])
        return s.places[name]
    def unmap_files(s):
        for a, n in s.lent: s.u.mem_unmap(a, n)
        s.lent = []; s.places = {}; s.top = FILES; s.clear(); s.cut_file = None
    def clear(s):
        for a, n in s.unmapped: s.u.mem_unmap(a, n)
        s.unmapped = []
    def load_alone(s, d):
        "a made-up file: after its end there is nothing"
        m = FILES + ROOM * (len(s.unmapped) + 1) + s.shift; d = bytes(d) + bytes(0x358 if s.shift else 0); n = len(d) + 0xfff & ~0xfff or 0x1000; a = m + n - len(d); s.u.mem_map(m, n); s.u.mem_write(a, d); s.unmapped.append((m, n)); s.call(RES_CAST, a); return a

    # ---- reading what the exe has made of a file; where things lie is what its functions show
    def str(s, a): return s.bytes(a + 2, s.h(a))
    def name(s, p): return text(s.str(s.q(p)))
    def dic(s, a, n=None): return [text(s.str(s.q(a + 0x20 + 16 * i))) for i in range(max(s.i(a + 4), 0) if n is None else n)]
    def meta(s, m):
        "parameters, as they are in the file"
        if not m: return '-'
        n = s.h(m + 2); d = s.q(m + 8); out = ['%d' % n]
        for i in range(n):
            v = s.q(m + 0x10 + 8 * i); t = s.b(v); k = text(s.str(s.q(d + 0x20 + 16 * i)))
            out.append('%s:%d:%s' % (k, t, s.name(v + 0x10) if t in (0, 5) else s.i(v + 0x10) if t == 2 else int(s.i(v + 0x10) != 0) if t == 3 else '%08x' % (s.i(v + 0x10) & 0xffffffff) if t == 4 else
                s.bytes(v + 0x10, 4 * s.h(v + 2)).hex() if t == 9 else s.name(v + 0x10) + '/' + s.name(v + 0x18) if t == 12 else '?'))
        return ';'.join(out)
    def args(s, m=None, ctx=0, node=0):
        "what parseArguments gives an action"
        a = s.alloc(0x20); s.call(ACCESSOR, a, m) if m is not None else s.call(ACCESSOR_NODE, a, ctx, node); e = s.alloc(0xc0); s.w(e + 0x68, s.heap); s.waits = None; s.w(STACK + 0x1ff000 - 0x7c, s.leftover); s.call(PARSE, e, a); out = ['-' if s.waits is None else str(s.waits)]
        for i in range(s.i(e + 0x60)):
            p = s.q(e + 0x58) + 200 * i; t = s.i(p); v = p + 0x98
            out.append('%s:%d:%s' % (s.cstr(s.q(p + 8)), t, s.cstr(s.q(v)) if t == 1 else s.i(v) if t == 2 else '%08x' % (s.i(v) & 0xffffffff) if t == 3 else s.b(v) if t == 4 else s.bytes(v, 12).hex()))
        return ';'.join(out)
    def variables(s, entry):
        p = s.alloc(0x40); s.call(PACK, p); s.call(PACK_INIT, p, s.allocator, entry); d = s.q(p); v = s.q(p + 8); out = []; names = s.dic(d)
        for i in range(s.i(p + 0x10)):
            t = s.i(v + 16 * i + 8); a = v + 16 * i; out.append('%s:%d:%s' % (names[i], t, s.i(a) if t == 2 else int(s.i(a) != 0) if t == 3 else '%08x' % (s.i(a) & 0xffffffff) if t == 4 else s.bytes(s.q(s.q(a)), 4 * s.i(s.q(a) + 8)).hex() if t in (7, 9) else '?'))
        return ';'.join(out)

    # ---- flowcharts
    def _act(s, arg, *_): s.did = (s.q(arg + 0x18), s.q(arg + 0x20), s.q(arg + 0x38) if s.timeline else 0, s.i(arg + 0x44) if s.timeline else 0); s.done.append(s.did); return 0
    def _ask(s, arg, *_): s.did = (s.q(arg), s.q(arg + 8), 0, 0); return s.answer
    # The type of a parameter that PARSE looks up is a local that it does not set: if the first ones come from a caller that has none, the exe uses what is on the
    # stack there. No value of it is right, so it is one that stands for no type, and such a parameter is left out.
    leftover = int(os.environ.get('LEFTOVER', 0))
    walked = 0; timeline = False; done = []; limit = 0                                  # limit: seconds that the exe may take for one call; 0: any
    def bind(s, bindings, count, number):
        "stands in for all actions and queries of these actors; what each is, by number"
        for i in range(count):
            b = bindings + 0x48 * i; s.w(b + 0x30, number << 16 | i)
            for at, f in (0, s.act), (0x18, s.ask):
                p, n = s.q(b + at), s.i(b + at + 8)
                for k in range(n): s.w(p + 0x18 * k, f, s.q(p + 0x18 * k + 0x10))
    def build(s, flows, name, entry):
        "(result, context) with the actors of every flowchart bound"
        F = s.put(struct.pack('<%dQ' % len(flows), *flows) + bytes(8)); b = s.put(struct.pack('<QQq', F, F + 8 * len(flows), -1 << 32)); r = s.alloc(0x40); s.ctx = c = s.alloc(0x100); s.call(CONTEXT, c)
        view = lambda t: s.put(struct.pack('<QQ', s.put(t + b'\0'), len(t))); name, entry = view(name.encode()), view(entry.encode())
        ok = s.call(SET_ENTRY, b, r, name, entry) & 1
        if ok: ok = s.call(BUILD, b, r, c, s.allocator) & 1
        if not ok: v = lambda o: text(s.bytes(s.q(r + o), s.i(r + o + 8))); return 'result %d %s|%s' % (s.i(r), v(8), v(0x18)), 0
        objs = s.q(c + 0x28)
        for i in range(s.i(c + 0x30)): s.bind(s.q(objs + 0x30 * i + 0x18), s.i(objs + 0x30 * i + 0x20), i)
        return 'result 0 |', c
    def bindings(s, c):
        out = []; objs = s.q(c + 0x28)
        for i in range(s.i(c + 0x30)):
            o = objs + 0x30 * i; out.append('flow %s %d' % (s.name(s.q(o) + 0x20), s.b(o + 0x28)))
            for k in range(s.i(o + 0x20)):
                b = s.q(o + 0x18) + 0x48 * k; L = [','.join(s.name(s.q(s.q(b + at) + 0x18 * j + 0x10)) for j in range(s.i(b + at + 8))) for at in (0, 0x18)]
                if L != ['', ''] or s.b(b + 0x41): out.append('actor %d %d|%s|%s' % (k, s.b(b + 0x41), *L))
        return out
    def snap(s): c = s.ctx; return s.bytes(c, 0x98), s.bytes(s.q(c + 0x38), 0x20 * s.i(c + 0x40))
    def back(s, p): s.u.mem_write(s.ctx, p[0]); s.u.mem_write(s.q(s.ctx + 0x38), p[1])
    def at(s, slot): return s.q(s.ctx + 0x38) + 0x20 * slot
    def state(s, p, slot, state=2, event=None):
        s.back(p); n = s.at(slot); s.u.mem_write(n + 0x1a, bytes([state, 0]))               # its variables are not its own, so that the exe does not take them away
        if event is not None: s.u.mem_write(n + 0x14, struct.pack('<H', event))
        return n
    def step(s, slot): s.next = None; s.did = None; r = s.call(NODE, s.ctx, slot); return r & 1
    def walk(s, most=400, deep=10):
        "every event that can come up, one by one, with those that led there: what the exe does with it"
        c = s.ctx; objs = s.q(c + 0x28); number = lambda o: (o - objs) // 0x30; out = []; left = [most]; name = s.name; s.walked = 0
        # Start goes on right away: only its first node is wanted
        first = s.first(); s.walked = 0
        if first is None: return ['nothing']
        def frame(p, slot, depth):
            queue = [(p, slot)]; seen = set(); calls = []
            while queue and left[0] > 0:
                p, slot = queue.pop(0); s.back(p); n = s.at(slot); e = s.h(n + 0x14)
                if e in seen: continue
                seen.add(e); left[0] -= 1; o = s.q(n); a = s.q(s.q(o) + 0x30) + 0x28 * e; t = s.b(a + 8); line = '%d %d %d' % (number(o), e, t); s.walked += 1
                go = lambda to, q=p, k=slot: queue.append((s.change(q, k, to), k)) if to != NONE else None
                def turn(state):
                    s.state(p, slot, state); s.step(slot); return NONE if s.next is None else s.next
                if t in (0, 1):
                    if not s.h(s.q(s.q(s.q(o) + 0x28) + 0x38 * s.h(a + 0xc) + 0x10)) and s.h(a + 0xc) >= s.i(o + 0x20): out.append(line + ' outside'); continue
                    values = [] if t == 0 else list(dict.fromkeys(s.i(s.q(a + 0x18) + 8 * i) for i in range(s.h(a + 0xa)))); s.answer = 0
                    if t: s.answer = next(v for v in range(1 << 20) if v not in values)
                    try: end = turn(2)
                    except Exception as e:
                        if 'access 0 from 0, pc 0' not in str(e): raise
                        out.append(line + ' stops'); continue                                   # the entry point has not announced it: the exe jumps to 0
                    line += ' %d:%d.%s' % (s.did[0] >> 16, s.did[0] & 0xffff, name(s.did[1])) if s.did else ' nobody'; s.state(p, slot); line += ' ' + s.args(None, c, slot)
                    if t == 0: to = [turn(4)]
                    else:
                        to = []
                        for v in values if s.did else []: s.answer = v; to.append(turn(2))
                        if s.did: assert end == NONE
                    line += ' >' + ','.join(map(str, to)); [go(x) for x in to]
                elif t == 2:
                    s.state(p, slot); s.step(slot); q = s.snap(); L = sorted(s.fresh(p, q, slot), key=lambda k: s.i(s.at(k) + 0x10)); join = s.h(s.at(slot) + 0x14); line += ' >%s+%d' % (','.join(str(s.h(s.at(k) + 0x14)) for k in L), join)
                    queue += [(q, k) for k in L]; go(join, q)
                elif t == 3: x = turn(4); line += ' >%d' % x; go(x)
                elif t > 4: assert turn(2) == NONE; line += ' lost'                             # it goes on to an event with the number 65535
                else:
                    n = s.state(p, slot); s.step(slot); now = s.b(n + 0x1a)
                    if now == 4: line += ' empty'
                    elif now == 2 and s.next is None: line += ' tail %d %d' % (number(s.q(n)), s.h(n + 0x14)); calls.append((s.snap(), slot))
                    else:
                        q = s.snap(); new = s.fresh(p, q, slot)
                        if not new: out.append(line + ' stuck'); continue                       # no such flowchart or entry point
                        assert len(new) == 1 and now == 3; line += ' call %d %d' % (number(s.q(s.at(new[0]))), s.h(s.at(new[0]) + 0x14)); calls.append((q, new[0]))
                    x = turn(4); line += ' >%d' % x; go(x)
                out.append(line)
            for q, k in calls:
                if depth < deep and left[0] > 0: s.back(q); v = s.q(s.at(k) + 8); out.append('into %d' % (v != 0)); frame(q, k, depth + 1)
        frame(*first, 0); return out
    def fresh(s, p, q, slot):
        "the nodes that were not there before, and come from this one"
        return [k for k in range(len(q[1]) // 0x20) if q[1][k * 0x20 + 0x1a] == 2 and s.h(s.at(k) + 0x16) == slot and (k * 0x20 >= len(p[1]) or p[1][k * 0x20 + 0x1a] != 2)]
    def change(s, p, slot, event): b = bytearray(p[1]); b[slot * 0x20 + 0x14:slot * 0x20 + 0x16] = struct.pack('<H', event); return p[0], bytes(b)
    def first(s):
        "the node that Start makes"
        s.u.mem_write(s.ctx + 0x90, b'\1'); s.starts = True; s.call(START, s.ctx, s.given); s.starts = False; s.u.mem_write(s.ctx + 0x90, b'\0\0'); L = [k for k in range(s.i(s.ctx + 0x40)) if s.b(s.at(k) + 0x1a) == 2]
        return (s.snap(), L[0]) if L else None
    given = 0; starts = False
    def give(s, pairs):
        "what the game gives an event as it starts it: (name, type, value). Types: 0 int, 1 bool, 2 float (both of its bits), 3 text, 4 wide text, 5 floats as bytes"
        put = lambda t, v: s.put(v.encode() + b'\0') if t == 3 else s.put(v.encode('utf-16le') + bytes(2)) if t == 4 else s.put(struct.pack('<Qi', s.put(v), len(v) // 4)) if t == 5 else int(v) & 0xffffffff
        E = b''.join([struct.pack('<QQq', s.put(k.encode() + b'\0'), put(t, v), t) for k, t, v in pairs]); s.given = s.put(struct.pack('<4Q', 0, 0, s.put(E + bytes(8)), len(pairs)))

    # ---- timelines
    def run_timeline(s, t):
        "every clip that starts or ends, in the order in which the exe tells the actors"
        o = s.alloc(0x100); s.call(TIMELINE, o); assert s.call(TIMELINE_BUILD, s.put(struct.pack('<4Q', t, 0, 0, 0)), o, s.allocator) & 1; s.call(REGISTER, o); s.bind(s.q(o + 0x50), s.i(o + 0x58), 0); s.timeline = True; s.done = []
        s.u.mem_write(o + 0x68, struct.pack('<ffii', -1., 1e9, -1, -1)); s.u.mem_write(o + 0x7d, b'\0'); s.call(CALC, o); s.timeline = False; clips = s.q(t + 0x30)
        return ['%d.%d %d.%s' % ((c - clips) // 0x18, k, a & 0xffff, s.name(n)) for a, n, c, k in s.done]
    def cut_index(s, t, time):
        vt = s.alloc(0x100); s.w(vt + 0x78, s.put(code(0xbd400800, 0xd65f03c0))); o = s.alloc(0x400); s.w(o, vt); s.u.mem_write(o + 8, struct.pack('<f', time)); f = s.alloc(0x100); s.w(o + 0x3e0, f); s.w(f + 0x38, t); return s.call(CUT_INDEX, o) & 0xffffffff

    # ---- cut infos
    def _cuts(s):
        "what onCutEnd asks of the game, of which only the time counts"
        z = s.alloc; vt = z(0x100); same = s.put(code(0xd65f03c0)); s.w(vt, same); s.w(vt + 0x78, s.put(code(0xbd400800, 0xd65f03c0)))      # is it such an object? yes. What time is it? the number after the table
        s.event, s.controller, s.info, s.cut_res = z(0x40), z(0x400), z(0x100), z(0x200); a, d = z(0x100), z(0x100)
        s.w(a, vt); s.w(a + 0x68, z(0x40)); s.u.mem_write(a + 0x70, b'\x40'); s.w(s.event + 0x10, s.controller); s.w(s.event + 0x18, a); s.w(s.controller, vt); s.u.mem_write(s.controller + 0x254, b'\1')
        s.w(s.controller + 0x228, d); s.w(d, vt); s.w(d + 0xe8, s.cut_res); s.w(s.controller + 0x230, z(0x40))
        for g in (G_CONTAINER, G_GAME): p = s.q(g); s.w(p, z(0x400)) if s.q(p) == 0 else None
        row, actor, physics = z(0x100), z(0x400), z(0x40); s.w(physics + 0x20, 1); s.hook(ANALYZED_ROW, lambda *_: row)
        def who(c, n, i, *_): s.who = s.cstr(s.q(n)), s.cstr(s.q(i)); return actor * (s.who != ('A', 'A'))      # there is no actor A/A
        def link(*_): o = s.u.reg_read(X[8]); s.w(o, 0, 1); s.u.mem_write(o + 0x10, b'\0'); return 0
        def place(c, e, *_): n = s.i(e); s.placed.append('%s/%s %d %s' % (*s.who, n, s.bytes(s.q(e + 8), 12 * n).hex()))
        s.hook(GET_ACTOR, who); s.hook(WRITER, link); s.hook(PHYSICS, lambda *_: physics); s.hook(CLOTH, lambda *_: 1); s.hook(PLACE, place)
    def cuts(s, d, time, fresh=True):
        "the actors whose cloth is put in place at a time. fresh: there was no cut before"
        a = s.places.get('cut') if s.cut_file == d else None
        if a is None: s.clear(); a = s.places['cut'] = s.load_cut(d); s.cut_file = d
        s.placed = []; fresh and s.u.mem_write(s.cut_res, bytes(0x200)); s.call(SET_CUTINFO, s.cut_res, a); s.u.mem_write(s.controller + 8, struct.pack('<f', time)); s.call(CUT_END, s.event); return s.placed
    cut_file = next = None; shift = 0                                          # shift: made-up files go somewhere else, all of whose bits are other ones
    def load_cut(s, d):
        r = s.call; s.call = lambda *a: 0
        try: return s.load_alone(d)
        finally: del s.call
    def cut_times(s, d):
        n = struct.unpack_from('<i', d, 8)[0]; return [struct.unpack_from('<f', d, 0x10 + struct.unpack_from('<i', d, 0x10 + 4 * i)[0])[0] for i in range(n)]

    # ---- settings
    def tables(s, setting, analyzed, entries):
        "the rows, as the exe reads them"
        put = lambda d: s.put(bytes(-s.q(s.heap + 0x40) % 16) + d + bytes(16)); a, b, e = s.alloc(16), s.alloc(16), put(entries); A, B = put(setting), put(analyzed)
        s.call(SETTING_ROWS, a, A, 0, s.heap); s.call(ANALYZED_ROWS, b, B, 0, s.heap); r = s.alloc(0x20); s.call(ITER, r, e); m = s.alloc(0x40); assert s.call(ITER_KEY, r, m + 8, s.put(b'Versions\0')) & 1; s.u.mem_write(m + 0x18, b'\1'); s.w(s.q(ENTRY_MGR), m)
        s.rows = [s.q(a + 8) + 0x98 * i for i in range(s.i(a))]; s.infos = {s.cstr(s.q(p)): p for p in [s.q(b + 8) + 0xb0 * i for i in range(s.i(b))][::-1]}
        s.kept = s.q(s.heap + 0x40)
    def base(s, p): o = s.alloc(0x40); b = s.put(struct.pack('<QQ', o, 0x40)); s.call(BASE_NAME, b, p); return b, s.cstr(o)
    def setting(s, p):
        t = lambda o: s.cstr(s.q(p + o)); s.setting_row = p; s.info_row = s.infos.get(t(0), 0); kind = s.i(p + 0x90); f, flow = s.base(p + 0x60); l, line = s.base(p + 0x80); m, movie = s.base(p + 0x88); out = [str(kind), flow, t(0x18), line, movie, t(0x68)]
        for name, load, at in (f, FLOW_FILES, 0xe8), (l, TIMELINE_FILES, 0x58):
            o = s.alloc(0x200); s.w(o + 8, s.q(name), 0x40); s.asked = []
            try: s.call(load, o, s.heap, s.components, 0, 1)
            except Exception as e:
                if s.info_row or 'access 24 from' not in str(e): raise
                out.append('stops'); continue                                                       # one event has no row in GameAnalyzedEventInfo, from which the exe reads all the same
            out.append(','.join(s.asked))
        s.asked = []; s.call(CUTINFO_FILE, s.alloc(0x200), s.heap, 0, s.components); out.append(','.join(s.asked)); name = t(0); s.reset(s.kept); return name, '|'.join(out)
