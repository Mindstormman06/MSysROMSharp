# python textcases.py <main.bin without .bin> <console library (nnSdk), unpacked> <romfs> <output .bin.gz> [cases per kind] [seed]
# Files that the game does not have: texts, tags, archives, fonts and language lists, changed and broken, and what the exe makes of them. "refused": it stops,
# because it reads something that is not there. Cases in which the exe reads on into what happens to lie behind a file are left out.
import gzip, random, time
from concurrent.futures import ProcessPoolExecutor
import textexe
from textexe import *

pad = lambda b, n=16: b + b'\xab' * (-len(b) % n)
hashed = lambda l, n: __import__('functools').reduce(lambda h, c: h * 0x492 + c & 0xffffffff, l, 0) % n if n else 0
def tag(R, group=None):
    g = R.choice([0, 1, 1, 2, 2, 2, 3, 4, 5, 7, 201, 201, 201, 9]) if group is None else group; k = R.choice({0: range(6), 1: range(6), 2: [*range(40)] + [23] * 6, 3: [0, 0, 1], 4: [0, 0, 1], 5: range(4), 7: [0], 201: range(12), 9: [0]}[g])
    word = lambda: (lambda t: struct.pack('<H', len(t)) + t)(u16(R.choice(['', 'a', 'PlayerName', 'Some.Thing[3]', 'x' * R.choice([1, 63, 64, 126, 127, 128, 140]), 'ä\u3042', 'ab\0cd', '\U0001f600'])))
    if R.random() < .1: return struct.pack('<3H', 15, g, 23 if g == 2 else k)      # others of group 2 take what comes after for their parameters
    if g == 201: p = bytes(R.choice([0, 1, 2, 3, 255, 128]) for _ in range(4)) if k == 0 else b''.join(word() for _ in range(R.choice([3, 3, 4, 6]))) if k in (5, 6, 7, 8, 10) else bytes([R.randrange(256), 0xcd])
    elif g == 2: p = word() + struct.pack('<hBB', R.choice([-1, -1, 0, 3, -2, 32767, -32768]), R.choice([0, 1, 2]), R.choice([0, 1, 7]))
    elif g == 4: p = word()
    elif g == 0: p = struct.pack('<HH', R.randrange(9), 4) + u16('ab') if k == 0 else struct.pack('<H', R.randrange(65536))
    else: p = bytes(R.choice([R.randrange(16), R.randrange(50), R.randrange(256)]) for _ in range(R.choice([2, 4])))
    return struct.pack('<4H', 14, g, k, len(p)) + p
def body(R):
    b = b''
    for _ in range(R.choice([0, 1, 1, 2, 3, 6])): b += u16(R.choice(['a', 'Link', '\n', ' ', '\u3000', '\u3042\u3044', '\uac01', '\ud55c\uae00', '\ub85c', '7', '\r\n', '\t', '\x01', '\U0001f600', '3 '])) if R.random() < .6 else tag(R)
    return b
def msbt(R):
    "a file of texts; mostly right"
    n = R.choice([0, 1, 2, 5, 12]); names = R.sample([b'A', b'Talk01', b'talk01', b'', b'x' * 200, b'Name\xc3\xa4', b'0', b'1', b'aa', b'B_00', b'C', b'\xff', b'z z'], min(n, 12)); T = [body(R) + (b'\0\0' if R.random() < .93 else b'') for _ in range(n)]
    k = R.choice([1, 1, 3, 101]) if R.random() < .97 else 0; B = [[] for _ in range(max(k, 1))]
    for i, l in enumerate(names): B[hashed(l, k)].append((l, i if R.random() < .95 else R.choice([-1, n, n + 5, -2, 0])))
    head = 4 + 8 * k; o = b''; L = b''
    for b in B[:k]:
        o += struct.pack('<II', len(b), head + len(L))
        for l, i in b: L += bytes([len(l)]) + l + struct.pack('<i', i)
    lbl = struct.pack('<I', k) + o + L; at = 4 + 4 * n; O = []
    for t in T: O.append(at); at += len(t)
    if n and R.random() < .1: O[R.randrange(n)] = R.choice([4 + 4 * n, at])
    c = n if R.random() < .96 else R.choice([-1, max(n - 1, 0), 0]); txt = struct.pack('<i', c) + struct.pack('<%dI' % n, *O) + b''.join(T); S = [(b'LBL1', lbl), (b'TXT2', txt)]
    if R.random() < .2: S.insert(R.randrange(3), R.choice([(b'ATR1', struct.pack('<II', n, 0)), (b'TSY1', struct.pack('<%dI' % n, *[0] * n)), (b'XXXX', b'12345')]))
    if R.random() < .1: R.shuffle(S)
    if R.random() < .05: S.pop(R.randrange(len(S)))
    if R.random() < .05: S.append(R.choice(S)) if S else 0
    b = b''.join(pad(m + struct.pack('<I8x', len(d)) + d) for m, d in S); count = len(S) if R.random() < .97 else max(len(S) - 1, 0); e = 1 if R.random() < .9 else R.choice([0, 2, 3, 255, 128])
    return (b'MsgStdBn' if R.random() < .97 else b'MsgStdXX') + struct.pack('<HHBBHHI', R.choice([0xfeff, 0xfffe]), 0, e, 3, count, 0, 32 + len(b)) + bytes(10) + b, [l for l in names] + [b'Nowhere', b'']
def make_sarc(F, last=False):
    "last: the one file ends at a multiple of 0x80, where the memory can end"
    H = lambda n: __import__('functools').reduce(lambda h, c: h * 0x65 + (c - 256 if c > 127 else c) & 0xffffffff, n, 0); F = sorted(F, key=lambda f: H(f[0])); names = nodes = b''; data = bytes(-len(F[0][1]) % 0x80) if last else b''; same = {}
    for n, d in F:
        data = data if last else data + bytes(-len(data) % 0x80); h = H(n); same[h] = same.get(h, 0) + 1; nodes += struct.pack('<4I', h, same[h] << 24 | len(names) // 4, len(data), len(data) + len(d)); names += n + b'\0' * (4 - len(n) % 4); data += d
    head = 0x14 + 0xc + len(nodes) + 8 + len(names); start = head + 0x7f & ~0x7f
    return b'SARC' + struct.pack('<HHIII', 0x14, 0xfeff, start + len(data), start, 0x100) + b'SFAT' + struct.pack('<HHI', 0xc, len(F), 0x65) + nodes + b'SFNT' + struct.pack('<HH', 8, 0) + names + bytes(start - head) + data
def fcpx(R):
    old = R.random() < .2; version = R.choice([0x8000000, 0x7000000]) if old else R.choice([0x9000000, 0x9030000, 0x8000001, 0x9000001]); kind = 1 if R.random() < .9 else R.choice([0, 2]); n = R.choice([1, 1, 2, 5, 16]); E = []; tail = b''
    size = 0x18 if old else 0x28; head = 0x10 if old else 0x18; base = head + size * n
    for _ in range(n):
        name = base + len(tail); tail += R.choice(FONT_FILES) + b'\0'; tail += bytes(-len(tail) % 4); k = R.choice([0, 0, 1, 2, 16, 17, -1]); r = base + len(tail); f = lambda: R.choice([0., 1., 1.25, -.5, 1e-42])
        for _ in range(max(k, 0)): a = R.randrange(0x3000); tail += struct.pack('<II', a | (0x80000000 if R.random() < .2 else 0), a + R.randrange(100))
        if old: E.append(struct.pack('<fIIB3xiI', f(), R.randrange(3), name, R.randrange(4), k, r))
        else: E.append(struct.pack('<ffIIBBhfhHHHiI', f(), f(), R.randrange(3), name, R.randrange(4), R.randrange(256), R.randrange(-99, 99), f(), R.randrange(-99, 99), R.randrange(65536), R.randrange(65536), R.randrange(65536), k, r))
    node = (struct.pack('<IfII', kind, R.choice([20.5, 0., -3.7, 45.]), n, 0x10) if old else struct.pack('<IfiIIHH', kind, R.choice([20.5, 0., -3.7, 45.]), R.randrange(-9, 9), n, 0x18, R.choice([0, 63, 0x25a1]), 0)) + b''.join(E) + tail
    if old: node += bytes(16)
    gap = R.choice([0, 0, 4, 8]); return b'FCPX' + struct.pack('<HHIIII', 0xfeff, 0x14, version, 0x18 + gap + len(node), 1, 4 + gap) + bytes(gap) + node
FONT_FILES = [b'One.bfotf', b'Two.bfttf', b'Plain.bfotf', b'Three.otf', b'Four.ttf', b'nintendo_ext_003.bfttf', b'nintendo_udsg-r_ko_003.bfttf', b'nintendo_udsg-r_std_003.bfttf', b'a.bfttf.bfotf', b'b.otf.x', b'.bfotf']
def scramble(R, n=None):
    k, m = R.choice([(0xa6018502, 0xd99b871a), (0x49621806, 0x7f9a0218 ^ 0x49621806)]); n = R.choice([0, 1, 3, 4, 7, 64, 129]) if n is None else n; d = bytes(R.randrange(256) for _ in range(n)) + bytes(-n % 4)
    d = struct.pack('>II', m, n ^ k) + b''.join(struct.pack('>I', w ^ k) for w in struct.unpack('>%dI' % (len(d) // 4), d)); r = R.random()
    if r < .1: return struct.pack('>II', 0x7f9a0218, n) + d[8:]
    if r < .2: return bytes([d[0] ^ R.randrange(256)]) + d[1:]
    if r < .3: return d[:4] + struct.pack('>I', k ^ R.choice([0, 1, n + 8, n + 9, n + 12, 1 << 30])) + d[8:]
    return d

def asked(C, f):
    "what the exe says; None if it depends on what lies behind the file"
    try: return f()
    except Exception as e:
        if 'access' in str(e) or 'for ever' in str(e): return 'refused'
        raise
def characters(C, at, n):
    "a text that is longer than its file: the exe would show what lies behind"
    try: return C.characters(at, n).hex()
    except UcError: raise Exception('access behind the file')
def work(job):
    kind, seed = job; R = random.Random('%s %d' % job); C = textexe.C; name = '%s %d' % job; textexe.drop(); C.speaks = 1
    if kind == 'tag':
        t = tag(R); return name, '', t, '\n'.join(C.tag(t))
    if kind == 'mask':
        N = ['JPja', 'USen', 'USes', 'USfr', 'USpt', 'EUen', 'EUes', 'EUfr', 'EUde', 'EUit', 'EUpt', 'EUnl', 'EUru', 'KRko', 'CNzh', 'TWzh']; line = ' '.join(R.choice(N) for _ in range(R.choice([1, 2, 5, 14, 17]))); r = R.random()
        if r < .3: line = R.choice([line + ' ', ' ' + line, line.replace(' ', '  '), line + ' XXxx', line.lower(), line + ' USe', '', line.replace(' ', '\t'), line + ' USen2'])
        L = [line, R.choice(['Normal', '', 'x' * 300, 'a b']), '121', 'abc', 'more']; L = L[:R.choice([1, 3, 4, 5])]
        for _ in range(R.choice([0, 0, 1, 2])): L.insert(R.randrange(len(L) + 1), R.choice(['# JPja', '#', '']))
        d = R.choice(['\r\n', '\r\n', '\n', '\r']).join(L).encode() + R.choice([b'', b'\r\n', b'\n', b'\0x']); q = [(R.randrange(6), R.randrange(11)) for _ in range(6)]; out = []
        for r, l in q: C.reset(); out.append('%s %s %d' % C.languages(d, BUILT_IN, r, l))
        return name, ' '.join('%d %d' % x for x in q), d, '\n'.join(out)
    if kind == 'key':
        d = scramble(R); size = R.choice([len(d)] * 6 + [0, 7, 8, len(d) + 4, max(len(d) - 4, 0)]); d = d[:R.choice([len(d)] * 5 + [max(len(d) - 4, 8)])]
        return name, str(size), d, asked(C, lambda: scrambled(C, d, size))
    if kind == 'font':
        F = [(b'fcpx/%s' % n, fcpx(R)) for n in R.sample([b'B_00.bfcpx', b'a_00.bfcpx', b'A.bfcpx', b'.bfcpx', b'xy', b'Zeta_00.bfcpx', b'Z.x.bfcpx', b'\xc3\xa4.bfcpx'], R.randrange(1, 5))]
        F += [(b'scft/' + n, b'OTTO12345678' if n.startswith(b'Plain') else scramble(R, R.choice([8, 20]))) for n in FONT_FILES if not n.startswith(b'nin') and (R.random() < .97 or n in (b'Three.otf', b'Four.ttf', b'b.otf.x'))] + [(b'fcp/x', b'12')]; d = make_sarc(F)
        return name, '', d, asked(C, lambda: '\n'.join(C.fonts(d) + C.font_names(d)))
    if kind == 'file':
        d, L = msbt(R); r = R.random()
        if r < .1: d = d[:R.randrange(0x20, len(d) + 1) & ~1]
        elif r < .25: i = R.randrange(0xc, len(d)) & ~1; d = d[:i] + R.choice([b'\0\0', b'\xff\xff', b'\1\0', b'\x0e\0', struct.pack('<H', R.randrange(64))]) + d[i + 2:]
        A = b'M/f.msbt'; C.manager(); C.ready(); d = make_sarc([(A, d)], True); at = C.on_end(d); a = asked(C, lambda: C.load(d, at))
        if a == 'refused': return name, '\n'.join(l.hex() for l in L), d, a
        p = C.ref(A[:-5]); out = []
        for l in L:
            def one():
                r, at, n, i, number = C.find(p, C.ref(l))
                if n > 0x10000: return 'long'
                return '%d|%d|%08x|%s|%s' % (r, i, number, characters(C, at, n), C.about(C.out, n))
            out.append(asked(C, one))
        if 'long' in out: return None
        return name, '\n'.join(l.hex() for l in L), d, '\n'.join(out)
    if kind == 'library':
        "several archives, taken away again, and what is found in which"
        P = [b'M/az.msbt', b'M/a.msbt', b'M/b.msbt', b'LayoutMsg/Q_00.msbt', b'LayoutMsg/' + b'n' * 245 + b'.msbt', b'M/' + b'k' * 248 + b'.msbt', b'M/' + b'k' * 243 + b'.msbt', b'M/c.msbtx', b'M/d.msbt.bak', b'M/e.txt', b'x.msbt']; H = []; S = []; B = []
        for _ in range(R.randrange(1, 5)):
            F = [(n, msbt_plain(R)) for n in R.sample(P, R.randrange(1, 6)) if n != b'M/e.txt' or R.random() < .1]; F = F or [(P[0], msbt_plain(R))]; B.append(make_sarc(F))
        C.manager(); C.ready(); H = [C.load(d) for d in B]; steps = []
        for _ in range(min(R.randrange(0, 3), len(H))): i = R.randrange(len(H)); steps.append(i); C.unload(H.pop(i))
        ask = [b'M/az', b'M/b\x15', b'M/a', b'M/b', b'M/c', b'M/d', b'x', b'', b'M/' + b'k' * 248, b'M/' + b'k' * 243, b'M/' + b'k' * 300, b'LayoutMsg/Q_00', b'M/a.msbt']; low = [b'Q_00', b'n' * 245, b'n' * 300, b'', b'Zz']; out = []
        for n in ask: out.append(asked(C, lambda: '%d|%08x|%s' % (lambda r: (r[0], r[4], C.characters(r[1], r[2]).hex()))(C.find(C.ref(n), C.ref(b'A'))))); r = C.call(FIND_SET, C.m, C.ref(n)); out.append('%08x' % (C.i(r + 12) & 0xffffffff) if r else '-')
        for n in low: r = C.call(FIND_LAYOUT, C.m, C.ref(n)); out.append('%08x' % (C.i(r + 12) & 0xffffffff) if r else '-')
        return name, ' '.join(map(str, steps)) + '\n' + '\n'.join(n.hex() for n in ask) + '\n-\n' + '\n'.join(n.hex() for n in low), b''.join(struct.pack('<I', len(d)) + d for d in B), '\n'.join(out)
def msbt_plain(R): t = u16('t%d' % R.randrange(1000)) + b'\0\0'; b = b''.join(pad(m + struct.pack('<I8x', len(d)) + d) for m, d in ((b'LBL1', struct.pack('<IIIB', 1, 1, 12, 1) + b'A' + struct.pack('<i', 0)), (b'TXT2', struct.pack('<iI', 1, 8) + t))); return b'MsgStdBn' + struct.pack('<HHBBHHI', 0xfeff, 0, 1, 3, 2, 0, 32 + len(b)) + bytes(10) + b
def safe(job):
    try: return work(job)
    except Exception: import traceback; return job, traceback.format_exc()[-900:]

KINDS = {'file': 5, 'library': 1, 'tag': 4, 'font': 2, 'key': 1, 'mask': 1}
if __name__ == '__main__':
    main, library, romfs, out = sys.argv[1:5]; n = int(sys.argv[5]) if len(sys.argv) > 5 else 100; seed = int(sys.argv[6]) if len(sys.argv) > 6 else 1; t = time.time(); J = [(k, seed * 1000000 + i) for k, m in KINDS.items() for i in range(int(n * m))]
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, library, romfs)) as e: L = [x for x in e.map(safe, J, chunksize=8) if x]
    for x in [x for x in L if len(x) == 2][:5]: print(*x)
    bad = sum(len(x) == 2 for x in L); L = [x for x in L if len(x) == 4]; part = lambda b: struct.pack('<I', len(b)) + b
    with gzip.open(out, 'wb', 9) as z:
        z.write(struct.pack('<I', len(L)))
        for a, h, d, x in L: z.write(part(a.encode()) + part(h.encode()) + part(d) + part(x.encode()))
    print('%d cases, %d refused, %d failed, %d s' % (len(L), sum('refused' in x[3] for x in L), bad, time.time() - t))
