# Differential fuzzer for the outside of a .mc file: the MCPK header and the zstd frame that holds the BFRES.
# Builds files with every kind of frame a zstd encoder can write, broken frames and broken headers, runs each through the
# exe's own code under Unicorn (mcref.py), and writes a small set of them that executes everything the whole set does.
# MSysROMSharp.Verify --package-cases replays them through the C# port.
#
# Usage: python mcframes.py <image prefix> <romfs> <out.txt> [seconds] [seed] [processes] [--all=every_case.txt]
# Line: base64(zlib(file)) result value sha256   (result: ok, header, zstd, mesh, refused; value: x0 there; sha of the output if ok)
# "refused": the exe would read past the end of the file, where the library throws instead.
# Needs: pip install unicorn capstone zstandard
import sys, os, glob, struct, random, time, hashlib, base64, zlib, multiprocessing, collections
import zstandard as Z
from unicorn import *
from unicorn.arm64_const import *
import mcref

X = [UC_ARM64_REG_X0 + i for i in range(29)]
MAX_FILE = 14000

class Exe(mcref.Emu):
    def __init__(s, prefix):
        super().__init__()
        argv = sys.argv; sys.argv = ['lift.py', prefix + '.bin', os.devnull]
        import lift
        sys.argv = argv
        roots = lift.ROOTS[:]; lift.ROOTS[:] = [0x7100da31c4, 0x7100da33a4]; every = lift.discover_all()
        lift.ROOTS[:] = [0x7100da3958]; mesh = lift.discover_all(); lift.ROOTS[:] = [0x7100a157f0]; zstd = lift.discover_all(); lift.ROOTS[:] = roots
        # what this fuzzer has to cover: the two stretches of tryDecompFromDevice and all of the zstd decoder
        s.funcs = {f: v[0] for f, v in every.items() if f not in mesh or f in zstd}
        s.valid = set().union(*s.funcs.values()); s.cov = set(); s.refused = False; s.mesh = False
        s.u.hook_add(UC_HOOK_BLOCK, s.block)
        s.u.hook_add(UC_HOOK_CODE, s.at_block, begin=0x7100da34c0, end=0x7100da34c0)
        s.u.hook_add(UC_HOOK_CODE, s.at_fmsh, begin=0x7100da3520, end=0x7100da3520)
    def block(s, u, a, size, ud):
        if a in s.valid: s.cov.add((a, size))
    def at_block(s, u, a, size, ud):
        if u.reg_read(X[27]) > u.reg_read(X[22]): s.refused = True; u.emu_stop()
    def at_fmsh(s, u, a, size, ud):
        s.mesh = True
        n = u.reg_read(X[23]); n -= (n >> 63) << 64
        if n < 0x22: s.refused = True; u.emu_stop()
    def once(s, d, total, seed):
        s.refused = s.mesh = False
        s.layout(total, len(d)); s.u.mem_write(s.WORK, random.Random(seed).randbytes(0x8000) * (mcref.WORK_SIZE // 0x8000))
        why, x0 = s.read_path(d, total)
        if s.refused: return 'refused', 0, '-'
        if why: return why, x0 if why == 'zstd' else x0 & 0xffffffff if why == 'mesh' else 0, '-'
        assert s.ended == mcref.READ_OK
        return 'ok', 0, hashlib.sha256(bytes(s.u.mem_read(s.OUT, total))).hexdigest()
    def run(s, d, keep_mesh):
        """The result, or None when the exe crashes or depends on what the work slot held before."""
        fl = struct.unpack_from('<I', d, 8)[0] if len(d) >= 12 else 0; total = (fl >> 5) << (fl & 15) & 0xffffffff
        if total > 0x4000000: return None, 'size'
        s.cov = set()
        try: a = s.once(d, total, 1); b = s.once(d, total, 2)
        except UcError as e: return None, 'exe crashed'
        if a != b: return None, 'depends on the work slot'
        if s.mesh and not keep_mesh and a[0] != 'refused': return None, 'became a mesh file'
        return a, None

def package(frame, total, tail=b'', exact=False):
    """MCPK header + magicless frame; the size is rounded up to what the header can hold."""
    k = 0
    while total >> k >= 1 << 27: k += 1
    if not exact: k = max(k, 2)
    n = (total + (1 << k) - 1) >> k
    return b'MCPK\0\0\0\0' + struct.pack('<I', n << 5 | k) + frame + tail

def content(r):
    """Data that makes an encoder use its different block, literal and sequence modes."""
    k = r.randrange(9); n = r.choice([0xf0, 300, 1000, 5000, 20000, 140000, 300000])
    if k == 0: d = r.randbytes(min(n, 3000))
    elif k == 1: d = bytes([r.randrange(256)]) * n
    elif k == 2: d = bytes(r.choices(range(r.choice([2, 4, 30, 200])), k=min(n, 12000)))
    elif k == 3: d = bytes(min(255, int(r.expovariate(r.choice([.02, .1, .5])))) for _ in range(min(n, 9000)))
    elif k == 4: t = r.randbytes(r.choice([3, 7, 40, 500])); d = (t * (n // len(t) + 1))[:n]
    elif k == 5:
        words = [bytes(r.choices(b'abcdefghij_', k=r.randrange(2, 9))) for _ in range(60)]; d = b' '.join(r.choices(words, k=min(n // 6, 3000)))
    elif k == 6: d = b''.join(struct.pack('<HH', i * r.choice([1, 1, 2]) & 0xffff, 7) for i in range(min(n // 4, 4000)))
    elif k == 7:
        t = r.randbytes(400); d = b''.join(t[(q := r.randrange(390)):q + r.randrange(3, 60)] + bytes(r.randrange(3)) for _ in range(n // 40))
    else: d = r.randbytes(200) + bytes(n) + r.randbytes(900) + b'\1' * (n // 2) + bytes(r.choices(b'xyz', k=500))
    d = bytearray(d + bytes(max(0, 0xf0 - len(d)))); d[0xee] &= ~8
    return bytes(d)

def encode(r, d, **force):
    p = dict(compression_level=r.choice([1, 1, 2, 3, 5, 7, 9, 12, 16, 19, 22]), format=Z.FORMAT_ZSTD1_MAGICLESS, write_checksum=r.random() < .4,
             write_content_size=r.random() < .5, window_log=r.choice([10, 11, 14, 17, 18, 20]))
    if r.random() < .4: p['strategy'] = r.randrange(1, 10); p['min_match'] = r.choice([3, 4, 5, 6])
    p.update(force)
    c = Z.ZstdCompressor(compression_params=Z.ZstdCompressionParameters(**p))
    if p['write_content_size'] and r.random() < .7: return c.compress(d)
    o = c.compressobj(); out = b''; i = 0
    while i < len(d):
        n = r.choice([len(d), len(d), 60, 700, 5000]); out += o.compress(d[i:i + n]); i += n
        if r.random() < .5 and len(out) < 4000: out += o.flush(Z.COMPRESSOBJ_FLUSH_BLOCK)
    return out + o.flush()

def skewed(r):
    """Literals of one lopsided distribution, in large and then small blocks: both Huffman table kinds, 1 and 4 streams, reused tables."""
    m = r.choice([3, 5, 12, 40, 120]); w = [r.choice([1, 4, 9, 40]) * r.choice([.02, .3, 1, 1]) for _ in range(m)]; w[0] = r.choice([10, 200, 2000])
    top = r.choice([0, 0, 60, 135]); sizes = [r.choice([3000, 12000, 50000, 131072])] + [r.choice([70, 200, 600, 900, 1100, 3000]) for _ in range(r.randrange(1, 7))]
    while sizes[0] > 3000 and w[0] < 200: sizes[0] //= 2
    parts = [bytes(top + v for v in r.choices(range(m), w, k=n)) for n in sizes]
    if r.random() < .4: r.shuffle(parts)
    c = Z.ZstdCompressor(compression_params=Z.ZstdCompressionParameters(compression_level=r.choice([1, 3, 6, 13, 19]), format=Z.FORMAT_ZSTD1_MAGICLESS, write_checksum=r.random() < .3,
        window_log=r.choice([10, 17, 18]), target_length=r.choice([1, 8, 64, 999]), min_match=r.choice([3, 5, 6, 7]), strategy=r.choice([1, 1, 2, 3, 5, 7, 9]))).compressobj()
    return b''.join(c.compress(p) + c.flush(Z.COMPRESSOBJ_FLUSH_BLOCK) for p in parts) + c.flush(), sum(sizes)

def broken(r, f):
    b = bytearray(f)
    for _ in range(r.choice([1, 1, 1, 2, 5])):
        i = r.choice([r.randrange(len(b)), r.randrange(min(len(b), 90))]); b[i] = r.choice([b[i] ^ 1 << r.randrange(8), r.randrange(256), 0, 255])
    return bytes(b)

def frame_header(r, size):
    """A header with any descriptor bits, window, dictionary id and content size field."""
    fhd = r.choice([r.randrange(256), r.choice([0, 0x20, 0x40, 0x60, 0x80, 0xa0, 0xc0, 0xe0]) | r.choice([0, 0, 4])])
    h = bytes([fhd]) + (b'' if fhd & 0x20 else bytes([r.choice([0, 0x38, 0x50, 0x80, 0x88, 0x89, 0xff, r.randrange(256)])]))
    k = fhd & 3; h += (bytes(4) if r.random() < .7 else r.randbytes(4))[:[0, 1, 2, 4][k]]
    f = [1 if fhd & 0x20 else 0, 2, 4, 8][fhd >> 6]; v = size - 256 if f == 2 else size
    return h + ((v if r.random() < .8 else r.getrandbits(64)) & (1 << 64) - 1).to_bytes(8, 'little')[:f]

def block(kind, last, size, body): return (size << 3 | kind << 1 | last).to_bytes(3, 'little') + body

def hand_made(r):
    """Raw, RLE, reserved and empty blocks under any frame header."""
    out = b''; total = 0; n = r.randrange(1, 6)
    for i in range(n):
        k = r.choice([0, 0, 1, 1, 0, 1, 2, 3] if r.random() < .3 else [0, 1]); size = r.choice([0, 1, 2, 60, 250, 700, 131072 if k else 900, 131073 if k else 5])
        last = i == n - 1 and r.random() < .95
        out += block(k, last, size, bytes([r.randrange(8)]) if k == 1 else bytes(r.choices(range(7), k=size)) if k == 0 else r.randbytes(min(size, 50)))
        total += size
    return frame_header(r, total) + out + (r.randbytes(4) if r.random() < .3 else b''), max(total, 0xf0)

def far(r):
    """Matches more than 16 MiB back: the decoder's separate long-offset loop."""
    a = r.randbytes(2500); d = a + bytes(17 << 20) + b''.join(a[(q := r.randrange(2400)):q + r.randrange(20, 90)] + r.randbytes(1) for _ in range(500))
    return encode(r, d, compression_level=r.choice([5, 9, 12]), window_log=25, enable_ldm=True), len(d)

def make(r, real):
    """-> (tag, file, keep a mesh file)"""
    k = r.random()
    if k < .012: f, n = far(r); return 'far', package(f, n), False
    if k < .05:
        d = package(encode(r, content(r)), 5000)[:r.choice([0, 3, 8, 11, 12, 13, 14, 15, 17, 20])]
        return 'short', d, False
    if k < .1:
        d = bytearray(package(encode(r, content(r)), 5000)); d[r.randrange(12)] = r.randrange(256); return 'header', bytes(d), False
    if k < .3: f, n = hand_made(r); return 'hand', package(f, n + r.choice([0, 0, 0, 1, 900])), False
    if k < .4 and real:
        # a real file with its BFRES compressed again another way; the mesh block stays as it is
        bfres, tail, total = r.choice(real); f = encode(r, bfres); f += bytes(-(12 + len(f)) % 4)
        if r.random() < .15: tail = tail[:r.randrange(0x22)]
        return 'mesh', package(f, total, tail, True), True
    if k < .58:
        f, n = skewed(r); n = max(n, 0xf0)
        return ('skewed', package(f, n), False) if r.random() < .6 else ('corrupt', package(broken(r, f), n), False)
    c = content(r); f = encode(r, c); n = len(c)
    if k < .74: return 'valid', package(f, n + r.choice([0, 0, 5000]), r.choice([b'', b'', bytes(40)])), False
    if k < .77: return 'small', package(f, max(0xf0, n - r.choice([1, 4, 8, 300, 5000]))), False
    if k < .8: return 'cut', package(f, n)[:12 + r.randrange(len(f) + 1)], False
    if k < .81:
        z = Z.ZstdCompressor(dict_data=Z.ZstdCompressionDict(r.randbytes(500) + c[:500], Z.DICT_TYPE_RAWCONTENT), level=3).compress(c)
        return 'dict', package(z[4:], n), False
    return 'corrupt', package(broken(r, f), n), False

def real_files(romfs):
    out = []
    for p in sorted(glob.glob(os.path.join(romfs, 'Model', '*.bfres.mc'))):
        if os.path.getsize(p) > 5000: continue
        d = open(p, 'rb').read(); o = Z.ZstdDecompressor(format=Z.FORMAT_ZSTD1_MAGICLESS).decompressobj(); b = o.decompress(d[12:]); fl = struct.unpack_from('<I', d, 8)[0]
        if b[0xee] & 8: out.append((b, d[(len(d) - len(o.unused_data) + 3) & ~3:], (fl >> 5) << (fl & 15)))
    return out[::7]

def init(prefix, romfs):
    global EXE, REAL
    mcref.img = open(prefix + '.bin', 'rb').read(); import json; mcref.imports = json.load(open(prefix + '.imports.json'))
    EXE = Exe(prefix); REAL = real_files(romfs)

def line_of(t): return '%s %s %x %s' % (base64.b64encode(zlib.compress(t[1], 9)).decode(), *t[2])

def worker(a):
    seed, budget, keep_all = a; r = random.Random(seed); end = time.time() + budget; found = []; seen = {}; drops = collections.Counter()
    while time.time() < end:
        tag, d, mesh = make(r, REAL)
        if len(d) > MAX_FILE: drops['too long'] += 1; continue
        res, why = EXE.run(d, mesh)
        if res is None: drops[why] += 1; continue
        key = (tag, res[0], res[1]); seen[key] = seen.get(key, 0) + 1
        found.append((tag, d, res, frozenset(EXE.cov), seen[key]))
    # keep what adds coverage here, and a few of each kind of result
    have = set(); out = []
    for t in sorted(found, key=lambda t: (-len(t[3]), len(t[1]))):
        if not t[3] <= have or t[4] <= 2: have |= t[3]; out.append(t)
    return out, len(found), drops, collections.Counter((t[0], t[2][0]) for t in found), [line_of(t) for t in found] if keep_all else []

if __name__ == '__main__':
    all_path = next((a[6:] for a in sys.argv if a.startswith('--all=')), None); sys.argv = [a for a in sys.argv if not a.startswith('--')]
    prefix, romfs, outp = sys.argv[1:4]; budget = float(sys.argv[4]) if len(sys.argv) > 4 else 40; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    n = int(sys.argv[6]) if len(sys.argv) > 6 else max(1, (os.cpu_count() or 2) * 3 // 4)
    with multiprocessing.Pool(n, init, (prefix, romfs)) as pool: parts = pool.map(worker, [(seed * 1000 + i, budget, all_path is not None) for i in range(n)], 1)
    drops = sum((p[2] for p in parts), collections.Counter()); kinds = sum((p[3] for p in parts), collections.Counter())
    cases = [t for p in parts for t in p[0]]; left = set().union(*(t[3] for t in cases)); every = set(left); keep = []; count = collections.Counter()
    for t in sorted(cases, key=lambda t: (-len(t[3]), len(t[1]))):
        if len(t[3] & left) > 8: keep.append(t); left -= t[3]
    for t in sorted(cases, key=lambda t: len(t[1])):
        k = (t[0], t[2][0], t[2][1])
        if t[3] & left or count[k] < 3: keep.append(t); left -= t[3]; count[k] += 1
    lines = sorted({line_of(t) for t in keep})
    open(outp, 'w', newline='\n').write('\n'.join(lines) + '\n')
    if all_path: open(all_path, 'w', newline='\n').write('\n'.join(sorted({l for p in parts for l in p[4]})) + '\n')
    print('%d cases run, %d written; dropped %s' % (sum(p[1] for p in parts), len(lines), dict(drops)))
    print('kinds', dict(sorted(kinds.items())))
    init(prefix, romfs); done = {a + 4 * i for a, z in every for i in range(z // 4)} & EXE.valid
    print('instructions executed: %d of %d' % (len(done), len(EXE.valid)))
    for f, ins in sorted(EXE.funcs.items()):
        miss = sorted(ins - done)
        if miss: print('  %x: %d of %d not executed (%s)' % (f, len(miss), len(ins), ' '.join('%x' % a for a in miss[:8])))
