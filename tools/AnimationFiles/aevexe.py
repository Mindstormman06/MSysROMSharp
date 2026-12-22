# Reads the game's animation events (.baev) with the readers of the TotK 1.2.1 exe itself (nn::aev), and writes down what they say, as text.
#
#   python aevexe.py <image prefix> <romfs> --text <part of a path>      what the exe reads in the first file that fits
#   python aevexe.py <image prefix> <romfs> <reference file>             a hash of the text of every file
#
# The files only have hashes of their keys. The keys that are tried are the names of all animations and the ids of all event nodes in the
# game's .asb files.
import sys, os, struct, hashlib, multiprocessing, time
sys.dont_write_bytecode = True
sys.path[:0] = [os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', d) for d in ('ParamSchema', 'AIFiles')]
import ppexe as P, aiexe
from ppexe import *

VALID, SETUP, INDEX, EVENTS = 0x7100db8690, 0x7100db86e8, 0x710091289c, 0x710009aed0
COUNT, TYPE, INT, FLOAT, VECTOR, STRING = 0x710063b794, 0x710075b290, 0x710063b79c, 0x710075b304, 0x71009ffe28, 0x710063b914
# from, to, length, starts, ends
TIMES = [(-1.0, 0.0, 40.0, 1, 0), (0.0, 10.0, 40.0, 0, 0), (9.5, 30.0, 30.0, 0, 0), (12.0, 200.0, 60.0, 0, 1), (-5.0, 5000.0, 90.0, 0, 0)]

def fnv(b):
    h = 0x811c9dc5
    for c in b: h = ((h ^ c) * 0x1000193) & 0xffffffff
    return h

def keys(d):
    """The names of the animations and the ids of the event nodes of an .asb."""
    i = lambda o: struct.unpack_from('<i', d, o)[0]; found = set()
    for k in range(i(0x10)):
        o = 0x6c + 0x30 * i(0xc) + 0x24 * k; t = struct.unpack_from('<H', d, o)[0]
        if t == 10: a, b, c = struct.unpack_from('<I2H', d, o + 0x14); e = d[o + 0x1c:o + 0x24].hex(); found.add(('%08x-%04x-%04x-%s-%s' % (a, b, c, e[:4], e[4:])).encode())
        if t in (3, 11, 18, 24):
            z = i(o + 8) + 4 * (t == 11)
            if i(z) >= 0: s = i(0x24) + i(z + 4); found.add(d[s:d.index(b'\0', s)])
    return found

def text(d):
    e = E; u = e.u; e.w(e.heap + 0x40, TOP); L = []; f = e.put(d); assert not f & 7; say = lambda *a: L.append(' '.join(map(str, a)))
    if not e.call(VALID, f) & 1: return 'refused\n'
    r = e.call(SETUP, f); q, i = e.q, e.i; name = e.cstr(q(r + 0x10)) if q(r + 0x10) else ''; say('name', name); holder = e.put(struct.pack('<3Q', 0, 0, r)); out = e.put(bytes(0x30 * 0x400)); ask = e.put(bytes(0x40))
    def index(k): v = e.call(INDEX, holder, e.put(k + b'\0'), len(k)) & 0xffffffff; return -1 if v == 0xffffffff else v
    for k in range(i(r + 0x20)):
        o = q(r + 0x18) + k * i(r + 0x24); h = i(o) & 0xffffffff; key = KEYS.get(h) if not name else None
        say('index', '%08x' % h, *([key.decode(), index(key)] if key is not None else ['?']), *[i(q(o + 8) + i(o + 0x14) * j) for j in range(i(o + 0x10))])
    for k in (b'', b'Wait', b'no such animation'): say('find', k.decode(), index(k))
    for k in range(i(r + 0x30)):
        n = q(r + 0x28) + k * i(r + 0x34); say('list', k); events = [q(n) + i(n + 0xc) * j for j in range(i(n + 8))]
        def happen(*a):
            u.mem_write(ask, struct.pack('<3f2i7B', *a[:3], 0, -1, a[3], a[4], 1, 1, *a[5:])); c = e.call(EVENTS, out, 0x400, n, ask); b = bytes(u.mem_read(out, 0x30 * c)); assert c < 0x400
            return [struct.unpack_from('<4QiiBB', b, 0x30 * j) for j in range(c)]
        now = [{x[3]: x for x in happen(*t, 1, 1, 0)} for t in TIMES]; hold = [{x[3] for x in happen(*t, 1, 0, 0)} for t in TIMES]; last = 0
        for p, s, size, t, kind, ident, _, _ in happen(0.0, 0.0, 0.0, 0, 0, 0, 0, 1):
            if p != last: assert p in events; say(' event', events.index(p), e.cstr(s) if s else '', ident, kind); last = p
            v = []
            for j in range(e.call(COUNT, t) & 0xffffffff):
                T = e.call(TYPE, t, j) & 0xffffffff; x = e.call({0: INT, 1: FLOAT, 3: VECTOR, 5: STRING}[T], t, j)
                v.append(str(struct.unpack('<i', struct.pack('<I', x & 0xffffffff))[0]) if T == 0 else '%08x' % u.reg_read(UC_ARM64_REG_S0) if T == 1 else ' '.join('%08x' % (i(x + 4 * z) & 0xffffffff) for z in range(3)) if T == 3 else e.cstr(x))
            say('  at', '%08x' % (i(t + 0x10) & 0xffffffff), *(['%08x' % (i(t + 0x14) & 0xffffffff)] if kind else []), ''.join('1' if t in h else '0' for h in hold), ''.join('1' if t in h and kind and h[t][6] else '0' for h in now), '|', *v)
    assert not e.unknown, e.unknown
    return '\n'.join(L) + '\n'

def start(prefix, known): global E, TOP, KEYS; load_image(prefix); E = P.Exe(); TOP = E.q(E.heap + 0x40); KEYS = known
def work(d):
    try: return hashlib.sha256(d).digest()[:8] + hashlib.sha256(text(d).encode('utf8')).digest()[:8], None
    except Exception as e: return b'', '%s: %r' % (hashlib.sha256(d).hexdigest()[:16], e)

if __name__ == '__main__':
    t = time.time(); prefix, romfs = sys.argv[1:3]; files = {hashlib.sha256(d).digest(): (p, d) for p, d in aiexe.romfs_files(romfs, ('.asb', '.baev'))}
    known = {}
    for k in sorted(set().union(*(keys(d) for p, d in files.values() if d[:4] == b'ASB '))): known.setdefault(fnv(k), k)
    files = {h: x for h, x in files.items() if x[1][:4] != b'ASB '}
    if sys.argv[3] == '--text':
        start(prefix, known); sys.stdout.reconfigure(encoding='utf8'); p, d = min((p, d) for p, d in files.values() if sys.argv[4] in p)
        print(p); print(text(d), end='')
    else:
        print(len(files), 'files,', len(known), 'keys', round(time.time() - t), 's'); L = sorted((d for _, d in files.values()), key=len, reverse=True)
        with multiprocessing.Pool(12, start, (prefix, known)) as pool: out = sorted(pool.imap_unordered(work, L, 2))
        bad = [w for _, w in out if w]; print(*bad[:20], len(bad), 'failed', sep='\n')
        if not bad: open(sys.argv[3], 'wb').write(b''.join(o for o, _ in out))
        print('done', round(time.time() - t), 's')
