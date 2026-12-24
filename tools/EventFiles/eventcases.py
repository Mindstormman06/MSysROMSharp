# Makes up event flow files, cut infos, sets of flowcharts and values from the game that the game does not have, lets the TotK 1.2.1 exe read them (see event.py), and
# writes both down. They start as files of the game, in which types, names, links, calls and variables are changed, or bytes are spoiled.
# Usage: python eventcases.py <main121> <romfs> <EventCases-1.2.1.bin.gz> [how many of each kind] [seed]
# "refused": the exe stops, does not end, or takes bytes from after the end of the file.
import random, gzip, math, struct
import eventexe
from eventexe import *

LIMIT = 4.
pick = lambda R, *a: R.choice(a)
number = lambda R: pick(R, 0., 1., -1., .5, 100., 1e30, 1e-42, -0.) if R.random() < .3 else R.uniform(-1000, 1000)
WORDS = ['Value', 'ActorName', 'IsWaitEnd', 'x', '', 'n' * 130, 'ä/日本']

class Edit:
    "a file whose pointers are still offsets, to which things can be added"
    def __init__(s, d, R):
        s.R = R; s.d = bytearray(d); s.t = s.i(0x18); s.n = s.i(s.t + 8); s.entries = s.t + 0x10 + 0x18 * s.n; s.new = []; s.old = bytes(d); s.d = s.d[:s.t]; s.d += bytes(-len(s.d) % 8)
        s.flow = s.q(s.q(0x28)) if s.h(0x20) else 0; s.line = s.q(s.q(0x38)) if s.h(0x22) else 0
        s.broken = False; s.near = []; s.slots = set(); entries = (len(d) - s.entries) // 8
        for k in range(entries):
            p, m = struct.unpack_from('<iI', d, s.entries + 8 * k); s.slots.update(p + 8 * j for j in range(32) if m >> j & 1)
    def h(s, a): return struct.unpack_from('<H', s.d, a)[0]
    def i(s, a): return struct.unpack_from('<i', s.d, a)[0]
    def q(s, a): return struct.unpack_from('<q', s.d, a)[0]
    def put(s, a, f, *v): struct.pack_into('<' + f, s.d, a, *v)
    def add(s, b): s.d += bytes(-len(s.d) % 8); a = len(s.d); s.d += b; return a
    def text(s, t): b = t.encode(); return s.add(struct.pack('<H', len(b)) + b + b'\0')
    def point(s, slot, to):
        s.put(slot, 'q', to)
        if slot not in s.slots: s.slots.add(slot); s.new.append(slot)
    def name(s, a): return bytes(s.d[a + 2:a + 2 + s.h(a)]).decode('utf8', 'replace')
    def names(s, dic): return [s.name(s.q(dic + 0x20 + 16 * k)) for k in range(s.i(dic + 4))]
    def done(s):
        s.d += bytes(-len(s.d) % 8); t = len(s.d); head = bytearray(s.old[s.t:s.entries]); rest = s.old[s.entries:]; last = s.n - 1; first, count = struct.unpack_from('<ii', head, 0x10 + 0x18 * last + 0x10)
        struct.pack_into('<i', head, 4, t); struct.pack_into('<i', head, 0x10 + 0x18 * last + 0x14, count + len(s.new)); s.put(0x18, 'i', t); d = s.d + head + rest[:8 * (first + count)] + b''.join(struct.pack('<iI', a, 1) for a in s.new) + rest[8 * (first + count):]
        struct.pack_into('<i', d, 0x1c, len(d)); return bytes(d)

    # ---- what there is
    def actors(s): r = s.flow or s.line; a = s.q(r + 0x28); return [a + 0x38 * k for k in range(s.h(r + (0x10 if s.flow else 0x14)))]
    def events(s): return [s.q(s.flow + 0x30) + 0x28 * k for k in range(s.h(s.flow + 0x16))] if s.flow else []
    def entries_of(s): return [s.q(s.flow + 0x40) + 0x20 * k for k in range(s.h(s.flow + 0x18))] if s.flow else []
    def metas(s):
        L = [s.q(a + 0x28) for a in s.actors()] + [s.q(e + 0x10) for e in s.events() if s.d[e + 8] in (0, 1, 4)]
        if s.line: L += [s.q(s.q(s.line + 0x30) + 0x18 * k + 0x10) for k in range(s.h(s.line + 0x18))]
        return [m for m in L if m]
    def values(s): return [(s.q(m + 0x10 + 8 * k), s.name(s.q(s.q(m + 8) + 0x20 + 16 * k))) for m in s.metas() for k in range(s.h(m + 2))]

    def reached(s, name):
        "the events that the flow comes to from an entry point, or from any"
        E = s.events(); P = s.entries_of(); N = s.names(s.q(s.flow + 0x38)); L = [s.h(p + 0x1c) for p, n in zip(P, N) if n == name or name not in N]; seen = []
        while L:
            k = L.pop()
            if k >= len(E) or k in seen: continue
            seen.append(k); x = E[k]; t = s.d[x + 8]; n = s.h(x + 10)
            L += [n] if t in (0, 3, 4) else [s.h(s.q(x + 0x18) + 8 * i + 4) for i in range(n)] if t == 1 else [s.h(s.q(x + 0x10) + 2 * i) for i in range(n)] + [s.h(x + 12)] if t == 2 else []
        return [E[k] for k in sorted(seen)]
    def some(s): return s.near or s.events()

    # ---- changes
    def value(s, words):
        V = s.values()
        if not V: return
        R = s.R; v, n = R.choice(V); t = R.choice([1, 1, 1, 1, 2, 3, 4, 5, 9, 9, 12, 0, 6, 7, 10])
        if t in (0, 1, 5): s.d[v] = t; s.point(v + 0x10, s.text(R.choice(words + [n]) if t == 1 else R.choice(WORDS + words)))
        elif t in (2, 3, 4) and v + 0x10 not in s.slots: s.d[v] = t
        elif t == 9:
            k = R.choice([1, 1, 2, 3, 3, 4, 5]); new = s.add(struct.pack('<BBHI', 9, s.d[v + 1], k, 0) + bytes(8) + struct.pack('<%df' % k, *[number(R) for _ in range(k)]) + bytes(4)); m = R.choice([m for m in s.metas() if s.h(m + 2)]); s.point(m + 0x10 + 8 * R.randrange(s.h(m + 2)), new)
        elif t in (6, 7, 10) and R.random() < .3: s.d[v] = t
        elif t == 12:
            A = s.actors()
            if not A: return
            a = R.choice(A); new = s.add(struct.pack('<BBHI', 12, 0, 1, 0) + bytes(24)); s.point(new + 0x10, s.q(a)); s.point(new + 0x18, s.q(a + 8)); m = R.choice([m for m in s.metas() if s.h(m + 2)]); s.point(m + 0x10 + 8 * R.randrange(s.h(m + 2)), new)
    def variable(s, words):
        "an entry point gets variables, which have the names of some parameters"
        E = s.entries_of(); D = [s.q(m + 8) for m in s.metas() if 0 < s.h(m + 2) < 12]
        if not E or not D: return
        R = s.R; e = R.choice(E); d = R.choice(D); n = s.i(d + 4); a = s.add(bytes(16 * n))
        for k in range(n):
            t = R.choice([2, 2, 3, 4, 7, 9, 9]); c = R.randint(1, 4) if t in (7, 9) else 1; s.put(a + 16 * k + 8, 'HH', c, t)
            if t in (7, 9): s.point(a + 16 * k, s.add(b''.join(struct.pack('<f', number(R)) if t == 9 else struct.pack('<i', R.randint(-9, 9)) for _ in range(c))))
            elif t == 4: s.put(a + 16 * k, 'f', number(R))
            else: s.put(a + 16 * k, 'i', R.choice([0, 1, 1, -7, 1 << 20]))
        s.point(e + 8, d); s.point(e + 0x10, a); s.put(e + 0x1a, 'H', n)
    def link(s, words):
        E = s.events()
        if not E: return
        R = s.R; e = R.choice(s.some()); t = s.d[e + 8]; to = R.choice([0xffff, R.randrange(len(E)), R.randrange(len(E))]) if R.random() < (.85 if s.broken else .97) else len(E) + R.choice([0, 0, 1, 3, 10, 64, 500])
        if t == 1 and s.h(e + 10): s.put(s.q(e + 0x18) + 8 * R.randrange(s.h(e + 10)) + 4 * (R.random() < .8), 'H', to)
        elif t == 2 and R.random() < .6 and s.h(e + 10): s.put(s.q(e + 0x10) + 2 * R.randrange(s.h(e + 10)), 'H', to)
        elif t == 2: s.put(e + 12, 'H', to)
        elif t != 1: s.put(e + 10, 'H', to)
    def call(s, words):
        E = [e for e in s.some() if s.d[e + 8] == 4]
        if not E: return
        R = s.R; e = R.choice(E); r = R.random()
        if r < .6: s.point(e + 0x20, s.text(R.choice(s.names(s.q(s.flow + 0x38)) + ['Nowhere']))); r < .4 and s.point(e + 0x18, s.text(''))
        elif r < .7: s.point(e + 0x18, s.text('Nothing'))
        elif r < (.7 if s.broken else .8): s.put(e + 0x10, 'q', 0)                                                     # no parameters
        elif r < .87: s.unlist(R)
        else: s.put(e + 10, 'H', 0xffff)
    def unlist(s, R):
        "an entry point does not say what it calls any more"
        E = [e for e in s.entries_of() if s.h(e + 0x18)]
        if E: e = R.choice(E); s.put(e + 0x18, 'H', s.h(e + 0x18) - 1)
    def kind(s, words):
        E = s.some()
        if E and s.R.random() < .4: s.d[s.R.choice(E) + 8] = s.R.choice([5, 6, 255])
    def actor(s, words):
        A = s.actors()
        if not A: return
        R = s.R; a = R.choice(A); r = R.random()
        if r < .5: s.point(a + 0x10, s.text(R.choice(words + ['', 'Actor']))); s.put(a + 0x34, 'H', R.randrange(max(len(s.entries_of()), 1)))
        elif r < .7 and s.events(): e = R.choice(s.some()); s.d[e + 8] in (0, 1) and s.put(e + 12, 'H', R.randrange(len(A)) if R.random() < (.6 if s.broken else .95) else len(A) + R.choice([0, 1, 5]))
        elif r < .9: s.point(a + 8, s.text(R.choice(['', 'A', 'B'])))
        else: s.put(a + 0x36, 'H', R.getrandbits(16))
    def entry(s, words):
        E = s.entries_of()
        if E: s.put(s.R.choice(E) + 0x1c, 'H', s.R.choice([0xffff, s.R.randrange(len(s.events()))]))
    def time(s, words):
        if s.line: R = s.R; k, z, o = R.choice([(0x18, 0x18, 0x30), (0x1e, 0x18, 0x50)]); n = s.h(s.line + k); n and s.put(s.q(s.line + o) + z * R.randrange(n), 'f', number(R))

def changed(R, d, words, spoil, entry=None):
    e = Edit(d, R); any = [e.value, e.value, e.value, e.variable, e.link, e.call, e.actor, e.entry, e.time, e.kind]; flow = [e.link, e.link, e.call, e.actor, e.kind]; e.broken = R.random() < .4
    if e.broken and entry is not None: e.near = e.reached(entry); flow.append(lambda _: e.unlist(R))
    for _ in range(R.choice([0, 1, 3, 8, 20] if not e.broken else [1, 1, 2, 4])): R.choice(flow if e.broken else any)(words)
    d = e.done(); r = R.random()
    if r < spoil / 3: d = d[:R.randrange(0x40, len(d))]
    elif r < spoil:
        d = bytearray(d)
        for _ in range(R.choice([1, 1, 3])): d[R.randrange(0x10, len(d))] = R.choice([0, 1, 2, 3, 5, 9, 12, 255, R.getrandbits(8)])
        d = bytes(d)
    return d

def words_of(d, R):
    e = Edit(d, R); L = [n for v, n in e.values()]; return R.sample(L, min(len(L), 4)) + ['ActorName', 'Value', '']
def asked(f):
    "what the exe makes of it, or that it doesn't get through"
    C = eventexe.C; C.starts = False
    try: return '\n'.join(f())
    except MemoryError: return 'refused'                                                           # more points than there is memory
    except Outside: return 'outside'
    except Exception as e:
        if 'Invalid' in str(e) or 'not enough' in str(e): return 'refused'
        raise
def twice(f):
    "in another place, too: a spoiled text may have a pointer in it"
    C = eventexe.C; a = asked(f)
    C.clear(); C.reset(C.kept_mark); C.shift = 0x1234f000
    try: b = asked(f)
    finally: C.shift = 0
    return a if a == b else None
def cutinfo(R):
    n = R.choice([0, 1, 2, 5, 9]); names = b'\0'; at = []; N = ['Player', 'Npc_Zelda', 'A', '', 'ä']
    for t in N: at.append(len(names)); names += t.encode() + b'\0'
    cuts = []; time = R.choice([0., 10., -3.])
    for _ in range(n):
        A = b''
        k = R.choice([1, 1, 2, 4, 4, 18])
        for _ in range(k): m = R.choice([0, 0, 1, 1, 2, 3, 9]); more = R.choice([0, 0, 0, 4, 8]); A += struct.pack('<iii', R.choice(at), R.choice(at), 12 * m + more) + struct.pack('<%df' % (3 * m), *[number(R) for _ in range(3 * m)]) + bytes(more if R.random() < .97 else 0)
        cuts.append(struct.pack('<fi', time, k) + A); time += R.choice([0., .5, 1., 2., 3., 30.])
    fixed = 4 * n; body = b''; offs = []
    for c in cuts: offs.append(fixed + len(body)); body += c
    d = b'GECR' + struct.pack('<iii', 0x1002 if R.random() < .93 else R.choice([0, 0x1001, 0x1003]), n, fixed + len(body)) + struct.pack('<%di' % n, *offs) + body + names; r = R.random()
    if r < .12: d = d[:R.randrange(0x10, len(d) + 1)]
    times = [c for c in [struct.unpack_from('<f', c)[0] for c in cuts]]; T = [t + o for t in times for o in R.sample([0., 2., -2., 2.0001, -2.0001, 1., .5], 2)] + [0., -.5, 1e6, 1e-42, -1e-42, -0., math.nan]
    return d, [struct.unpack('<f', struct.pack('<f', t))[0] for t in T]

def work(job):
    kind, seed = job; R = random.Random('%s %d' % job); name = '%s %d' % job; C = eventexe.C; C.reset(); C.unmap_files(); C.given = 0; C.limit = LIMIT; C.next = None
    if kind in ('file', 'line'):
        d = eventexe.files[R.choice(small[kind])]; d = changed(R, d, words_of(d, R), .25); C.kept_mark = C.q(C.heap + 0x40); t = twice(lambda: file_text(C, C.load_alone(d), False)); return (name, '', d, t) if t is not None else None
    if kind == 'event':
        flow, entry, paths = R.choice(events); D = [eventexe.files[n] for n in paths]; words = words_of(R.choice(D), R); D = [changed(R, d, words, .04, entry) if i == 0 or R.random() < .4 else d for i, d in enumerate(D)]; r = R.random()
        if r < .08 and len(D) > 1: D.pop(R.randrange(len(D)))
        elif r < .12: D.append(D[0])
        elif r < .15: R.shuffle(D)
        if R.random() < .04: entry = R.choice(['Nowhere', '', entry + 'x'])
        elif R.random() < .3: e = Edit(eventexe.files[paths[0]], R); entry = R.choice(e.names(e.q(e.flow + 0x38)))
        if R.random() < .02: flow = R.choice(['', 'Nothing'])
        G = []
        if R.random() < .6:
            for w in R.choices(words + ['x'], k=R.randint(0, 6)):
                t = R.choice([0, 1, 2, 3, 4, 5]); v = {0: R.choice([0, 7, -3]), 1: R.choice([0, 1]), 2: struct.unpack('<I', struct.pack('<f', number(R)))[0], 3: R.choice(['Player', '', 'Anchor_1']), 4: R.choice(['Zelda', 'ä/日本']), 5: struct.pack('<%df' % (k := R.randint(1, 4)), *[number(R) for _ in range(k)])}[t]; G.append((w, t, v))
            C.give(G)
        given = ['%s\t%d\t%s' % (w, t, v.hex() if t == 5 else v) for w, t, v in G]; C.kept_mark = C.q(C.heap + 0x40); t = twice(lambda: event_text(C, [flowchart(C, C.load_alone(d)) for d in D], flow, entry, 60))
        return (name, '\n'.join([flow, entry, str(int(C.given != 0))] + given), b''.join(struct.pack('<I', len(d)) + d for d in D), t) if t is not None else None
    if kind == 'cut':
        d, T = cutinfo(R); t = asked(lambda: ['%s: %s' % (bits(x), ' '.join(C.cuts(d, x, i == 0))) for i, x in enumerate(T)]); C.clear(); C.cut_file = None; return name, ' '.join(map(bits, T)), d, t
    if kind == 'time':
        d = eventexe.files[R.choice(small['line'])]; e = Edit(d, R); [e.time([]) for _ in range(R.choice([0, 0, 3]))]; n = e.h(e.line + 0x1e); S = [struct.unpack_from('<f', e.d, e.q(e.line + 0x50) + 0x18 * k)[0] for k in range(n)]; d = e.done()
        T = [math.nan, -math.inf, math.inf, -0., 1e-42] + [x for c in R.sample(S, min(n, 6)) for x in (c, math.nextafter(c, 1e9), c - .001)] + [R.uniform(0, 2000) for _ in range(5)]; T = [struct.unpack('<f', struct.pack('<f', t))[0] for t in T]
        a = C.load_alone(d); t = C.q(C.q(a + 0x38)); return name, ' '.join(map(bits, T)), d, 'at ' + ' '.join(str(C.cut_index(t, x)) for x in T)
def safe(job):
    try: return work(job)
    except Exception: import traceback; return job, traceback.format_exc()[-900:]
def begin(main, romfs, s, e): global small, events; start(main, romfs); small, events = s, e

KINDS = {'file': 2, 'line': 1, 'event': 4, 'cut': 1.5, 'time': 1}
if __name__ == '__main__':
    main, romfs, out = sys.argv[1:4]; n = int(sys.argv[4]) if len(sys.argv) > 4 else 100; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1; t = time.time(); start(main, romfs); tables(eventexe.C); size = {}; small = {'file': [], 'line': []}
    for p in sorted(glob.glob(romfs + '/Event/EventFlow/*.bfevfl.zs')):
        k = os.path.basename(p)[:-10]; d = eventexe.files[k]; size[k] = len(d)
        if len(d) < 9000 or k.startswith('DmT') and len(d) < 14000: small['file' if d[0x20] else 'line'].append(k)
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, romfs)) as e: S = settings_of(e, len(eventexe.C.rows))
    E = {}
    for v in S.values():
        kind, flow, entry, _, _, _, paths, *_ = v.split('|')
        if kind == '0' and flow and paths != 'stops': P = tuple(p[16:-7] for p in paths.split(',')); sum(size.get(k, 1 << 30) for k in P) < 40000 and E.setdefault((flow, entry, P))
    J = [(k, seed * 1000000 + i) for k, m in KINDS.items() for i in range(int(n * m))]; events = list(E)
    with ProcessPoolExecutor(10, initializer=begin, initargs=(main, romfs, small, events)) as e: L = [x for x in e.map(safe, J, chunksize=4) if x]
    for x in [x for x in L if len(x) == 2][:5]: print(*x)
    bad = sum(len(x) == 2 for x in L); L = [x for x in L if len(x) == 4]; part = lambda b: struct.pack('<I', len(b)) + b
    with gzip.open(out, 'wb', 9) as z:
        z.write(struct.pack('<I', len(L)))
        for a, h, d, x in L: z.write(part(a.encode()) + part(h.encode()) + part(d) + part(x.encode()))
    print('%d cases, %d refused, %d failed, %d s' % (len(L), sum(x[3] == 'refused' for x in L), bad, time.time() - t))
