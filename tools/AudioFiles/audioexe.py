# Reads the game's sound archives (.bars) with the functions of the TotK 1.2.1 exe itself, and writes down what they say, as text.
#
#   python audioexe.py <image prefix> <romfs> --text <file name>       what the exe reads in one archive
#   python audioexe.py <image prefix> <romfs> <reference file> [n]     a hash of the text of every archive, by n processes (12)
#   python audioexe.py <image prefix> --cases <out.gz>                 archives with wrong or unusual values, and the text for each
#
# aal::AudioResource::create runs on the file, then readAssetInfo_ with every name (from the metadata; the archive has only hashes),
# and on what comes out the getters of aal::AssetInfo, aal::MarkerArray and aal::ResMusicInfo.
import sys, os, struct, hashlib, multiprocessing, time, gzip, json, random
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
from ppexe import *

CREATE, READ, EXISTS = 0x7100e61278, 0x710121b3f8, 0x7102a5c400                       # aal::AudioResource
SAMPLE_RATE, SAMPLES, NON_TAIL, TRACK, CHANNELS = 0x7100d80460, 0x7100e600e0, 0x7100e6006c, 0x7100d805a8, 0x7101a1da08      # aal::AssetInfo
LOOP, MARKERS, MARKER_NAME, MARKER_START, HAS_SAMPLES = 0x71022633a4, 0x710226316c, 0x7102262fc4, 0x7102262fe8, 0x7100ec772c
MUSIC_VALID, TEMPO_COUNT, TEMPO_START, TEMPO_METER, TEMPO_LOOP, FIND_TEMPO = 0x71019f8488, 0x71022b9af8, 0x71022b9b74, 0x71022b9b44, 0x71022b9ba4, 0x710228713c      # aal::ResMusicInfo
BEAT_COUNT, BEAT_NUMBER, BEAT_LOOP, FIND_BEAT = 0x71022b9c54, 0x71022b9d10, 0x71022b9ca4, 0x71022871cc
MEASURE_COUNT, MEASURE_START, MEASURE_LOOP, FIND_MEASURE = 0x71022b9fec, 0x71022ba00c, 0x71022ba03c, 0x71022b9f78
U = 0xffffffff

class Audio(P.Exe):
    def text(s, d):
        u = s.u; s.w(s.heap + 0x40, HEAP + 0x10000); s.unknown = set()
        f = s.put(bytes(d) + bytes(0x100)); empty = s.put(bytes(16)); s.f = f
        r = s.call(CREATE, f, len(d), 0, s.put(struct.pack('<Q', empty)))
        if s.unknown: raise Exception(s.unknown)
        if not r: return 'refused\n'
        L = []; n, = struct.unpack_from('<I', d, 12); names = []
        for i in range(n):
            a, = struct.unpack_from('<I', d, 0x10 + 4 * n + 8 * i); k = a + 0x24 + struct.unpack_from('<I', d, a + 0x24)[0]; names.append(bytes(d[k:d.index(b'\0', k)]))
        for name in names + ['no such sound'.encode(), b'', b'x' * 0x40, b'x' * 0x41]:
            keep = s.q(s.heap + 0x40); t = s.put(name + b'\0'); p = s.put(struct.pack('<Q', t)); info = s.put(struct.pack('<4Q', 0, 0, 0xff, 0) + bytes(0x20))
            L.append('sound %s %d %d' % (name.decode(), s.call(READ, r, info, p) & 1, s.call(EXISTS, r, p) & 1)); s.asset(L, info); s.w(s.heap + 0x40, keep)
        return '\n'.join(L) + '\n'
    def asset(s, L, info):
        wave, meta = s.q(info), s.q(info + 8); C = s.call; out = s.put(bytes(0x200))
        if not meta: L.append(' empty %d' % (wave != 0)); return
        L.append(' flags %d %d%s' % (s.b(info + 0x10), s.b(info + 0x11) & 1, '' if wave else ' no waveform'))
        for t in range(s.b(meta + 0x30) + 1):
            n = C(CHANNELS, info, t) & 0xff; x = C(TRACK, info + 8, out, t) & 1; ch = [s.b(out + 8 + c) for c in range(s.i(out))] if x else []
            if len(ch) != n: raise Exception('channels')
            L.append(' track %d %s | %s' % (x, ' '.join(map(str, ch)), ' '.join('%d %d' % (C(SAMPLE_RATE, info, t, c) & U, C(SAMPLES, info, t, c) & U) for c in range(n + 1))))
        C(LOOP, info, out); L.append(' loop %d %d %d samples %d %d' % (s.b(out), s.i(out + 4) & U, s.i(out + 8) & U, C(NON_TAIL, info) & U, C(HAS_SAMPLES, wave) & 1))
        C(MARKERS, info, out)
        for i in range(s.i(out)): L.append(' marker %s %d' % (s.cstr(C(MARKER_NAME, out, i)), C(MARKER_START, out, i) & U))
        m = s.i(meta + 0x18)
        if not m: return
        m += meta; p = s.put(struct.pack('<Q', s.q(m)))
        if not C(MUSIC_VALID, m) & 1: L.append(' no music'); return
        ends = struct.unpack('<2I', s.u.mem_read(m + 0x18, 8)); n = C(TEMPO_COUNT, m) & U
        L.append(' music %d %d' % (C(TEMPO_LOOP, m) & 0xffff, C(BEAT_LOOP, m) & U)); at = [0, *ends, U]
        for i in range(n):
            q = C(TEMPO_METER, m, i); at.append(C(TEMPO_START, m, i) & U); L.append(' tempo %d %s %d %d' % (at[-1], bytes(s.u.mem_read(q, 4)).hex(), *struct.unpack('<2H', s.u.mem_read(q + 4, 4))))
        L.append(' beats ' + ' '.join('%d' % (C(BEAT_NUMBER, m, i) & U) for i in range(C(BEAT_COUNT, m) & U)))
        z = [C(MEASURE_START, m, i) & U for i in range(C(MEASURE_COUNT, m) & U)]; L.append(' measures %d %s' % (C(MEASURE_LOOP, m) & U, ' '.join(map(str, z))))
        for a in at + [v + k & U for v in z for k in (-1, 0, 1, 20000)]: L.append(' at %d %d %d %d' % (a, C(FIND_TEMPO, m, a) & U, C(FIND_BEAT, m, a) & U, C(FIND_MEASURE, m, a) & U))

def files(romfs): d = os.path.join(romfs, 'Sound', 'Resource'); return [os.path.join(d, f) for f in sorted(os.listdir(d)) if f.endswith('.bars.zs')]
def load(p):
    import zstandard
    return zstandard.ZstdDecompressor().decompress(open(p, 'rb').read(), max_output_size=1 << 30)
def start(prefix): global E; load_image(prefix); E = Audio()
def work(p):
    try: d = load(p); return hashlib.sha256(d).digest()[:8] + hashlib.sha256(E.text(d).encode('utf8')).digest()[:8], None
    except Exception as e: return b'', '%s: %s' % (os.path.basename(p), e)

def cases():
    """A small archive with everything in it, and copies of it with one or two values changed."""
    r = random.Random(1); C = []
    def meta(name, flags, tracks, marks, music, tail):
        head = bytearray(0x30); head[:8] = b'AMTA\xff\xfe\0\5'; b = bytes([len(tracks)]) + b''.join(bytes([len(t)]) + b''.join(bytes([c, 1]) for c in t) for t in tracks); d = head + b; d += bytes(-len(d) % 4)
        struct.pack_into('<I', d, 0x10, len(d)); bits = r.choice([0xf, 0x4f, 0]) | (0x10 if tail is not None else 0); v = [r.getrandbits(32) for _ in range(bin(bits & 0xf).count('1'))] + ([tail] if tail is not None else []) + [7] * (bits >> 6); d += struct.pack('<%dI' % (1 + len(v)), bits, *v)
        strings = []
        if marks is not None:
            struct.pack_into('<I', d, 0x14, len(d)); d += struct.pack('<I', len(marks))
            for i, (n, a) in enumerate(marks): strings.append((len(d) + 4, n)); d += struct.pack('<4I', i, 0, a, 0)
        if music is not None:
            struct.pack_into('<I', d, 0x18, len(d)); m = bytearray(0x40); m[:8] = b'MINF\xff\xfe\1\1'; struct.pack_into('<2I', m, 0x18, *music[3])
            for o, L in ((0x2c, music[0]), (0x38, music[1]), (0x3c, music[2])):
                if L is not None: struct.pack_into('<I', m, o, len(m) - o); m += struct.pack('<2H', len(L), r.randrange(4)) + b''.join(L)
            d += m
        strings.append((0x24, name))
        for a, n in strings: struct.pack_into('<I', d, a, len(d) - a); d += n.encode() + b'\0'
        struct.pack_into('<2I', d, 0x28, zcrc(name.encode()), flags); d += bytes(-len(d) % 4); return bytes(d)
    def wave(ch, loops):
        d = struct.pack('<4sHHIHH', b'BWAV', 0xfeff, 1, 0, r.randrange(2), ch)
        for c in range(ch): d += struct.pack('<HHIII32xIIHHI', 1, c, r.choice([48000, 32000, 24000]), r.choice([0, 1000, 1 << 30, r.randrange(1 << 20)]), r.randrange(1 << 20), 0x100, 0x100, loops, r.randrange(loops + 2) if r.random() < .5 else 0, r.randrange(1 << 20)) + b''.join(struct.pack('<III', r.randrange(1 << 20), 0, 0) for _ in range(loops))
        return d + bytes(0x40)
    from zlib import crc32 as zcrc
    def archive():
        n = r.choice([1, 1, 2, 3, 5, 8, 13]); names = sorted({'S%d_%s' % (r.randrange(10000), 'a' * r.choice([0, 3, 30, 58, 59, 60])) for _ in range(n)}, key=lambda x: zcrc(x.encode())); n = len(names)
        if r.random() < .1: r.shuffle(names)
        ex = sorted(zcrc(x.encode()) for x in names if r.random() < .5); ex += [r.getrandbits(32)] if r.random() < .1 else []; ver = r.choice([0x102] * 9 + [0x101])
        head = 0x10 + 12 * n + (4 + 4 * len(ex) if ver == 0x102 else 0); body = b''; pairs = []
        for x in names:
            tracks = [[r.randrange(6) for _ in range(r.choice([1, 2, 2, 6]))] for _ in range(r.choice([1, 1, 2, 3]))]; up = lambda k, top: sorted(r.randrange(top) for _ in range(k))
            music = None if r.random() < .5 else [None if r.random() < .1 else [struct.pack('<IfHH', a, r.uniform(60, 200), r.randrange(1, 13), 4) for a in up(r.randrange(5), 1 << 20)], None if r.random() < .1 else [struct.pack('<II', a, r.randrange(1, 9)) for a in up(r.randrange(20), 1 << 20)], None if r.random() < .1 else [struct.pack('<I', a) for a in up(r.randrange(9), 1 << 20)], (r.randrange(1 << 20), r.randrange(1 << 20))]
            m = meta(x, r.getrandbits(8) & ~0x20, tracks, None if r.random() < .5 else [('m%d' % i * r.randrange(1, 9), r.randrange(1 << 20)) for i in range(r.randrange(4))], music, None if r.random() < .5 else r.randrange(3000))
            a = head + len(body); body += m; w = head + len(body); body += wave(r.choice([sum(map(len, tracks))] * 4 + [1, 2]), r.choice([0, 1, 1, 1, 2, 3])); pairs.append((a, w if r.random() < .9 else U))
        d = bytearray(struct.pack('<4sIHHI', b'BARS', 0, 0xfeff, ver, n) + b''.join(struct.pack('<I', zcrc(x.encode())) for x in names) + b''.join(struct.pack('<2I', *p) for p in pairs) + (struct.pack('<I%dI' % len(ex), len(ex), *ex) if ver == 0x102 else b'') + body)
        struct.pack_into('<I', d, 4, len(d) + r.randrange(2)); return d, pairs
    for k in range(2000):
        d, pairs = archive(); a, w = r.choice(pairs); o = r.random()
        if o < .05: struct.pack_into('<H', d, 8, r.choice([0xfffe, 0, 0x1234, 0xfeff]))
        elif o < .1: struct.pack_into('<H', d, 10, r.choice([0x100, 0x103, 0, 0x201, 0x101]))
        elif o < .2: at = r.choice([4, 5, 6, 7]); d[a + at] = r.choice([0xfe, 0xff, 0, 4, 5, 1])
        elif o < .35 and w != U: at = r.choice([0, 4, 5, 6, 7, 14]); d[w + at] = r.choice([0xfe, 0xff, 0, 1, 2]) if at != 14 else r.choice([0, 1, 2])
        elif o < .4 and w != U: d[w + 4:w + 6] = b'\xfe\xff'
        elif o < .45 and struct.unpack_from('<I', d, a + 0x18)[0]: d[a + struct.unpack_from('<I', d, a + 0x18)[0] + r.randrange(8)] ^= 1
        C.append(bytes(d) + bytes(0x200))         # room for channels that a changed number of them adds
    return C
def run_case(d): return json.dumps(dict(file=d.hex(), text=E.text(d)))

if __name__ == '__main__':
    prefix, romfs, out = sys.argv[1:4]; t = time.time()
    if romfs == '--cases':
        with multiprocessing.Pool(12, start, (prefix,)) as pool: L = pool.map(run_case, cases(), 20)
        with open(out, 'wb') as f, gzip.GzipFile('', 'wb', 9, f, 0) as z: z.write('\n'.join(L).encode())
        print(len(L), 'cases,', sum('"refused' in l for l in L), 'refused, %.0fs' % (time.time() - t)); sys.exit()
    if out == '--text': start(prefix); sys.stdout.reconfigure(encoding='utf8', newline='\n'); print(E.text(load(next(p for p in files(romfs) if sys.argv[4] in p))), end=''); sys.exit()
    L = sorted(files(romfs), key=os.path.getsize, reverse=True)
    with multiprocessing.Pool(int(sys.argv[4]) if len(sys.argv) > 4 else 12, start, (prefix,)) as pool: R = list(pool.imap_unordered(work, L, 4))
    bad = [w for _, w in R if w]; print(*bad[:20], len(bad), 'failed', sep='\n')
    if not bad: open(out, 'wb').write(b''.join(sorted({o for o, _ in R})))
    print(len(R), 'archives, %.0fs' % (time.time() - t))
