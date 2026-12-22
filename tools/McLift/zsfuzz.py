# Differential fuzzer for .zs files: frames with and without a dictionary, several frames, skippable frames, size limits and
# alignments, files long enough to be read in chunks, broken frames, and broken dictionaries. Each file goes through the exe's own
# code under Unicorn (zsref.py); a small set that executes everything the whole set does is written.
# MSysROMSharp.Verify --zs-cases <romfs> replays it through the C# port.
#
# Usage: python zsfuzz.py <image prefix> <romfs> <out.txt> [seconds] [seed] [processes] [--all=every_case.txt]
# Lines: T dictionary ids given to a new decompressor, its tree afterwards
#        H base64(zlib(start of a file)) size hint
#        D base64(zlib(dictionary file)) created    C base64(zlib(file)) maxSize alignment result sha256
#        result: ok, refused (before decoding), failed (while decoding), missing (the id is not registered: the exe reads through null)
# Needs: pip install unicorn capstone zstandard
import sys, os, glob, random, struct, time, hashlib, base64, zlib, multiprocessing, collections, json
import zstandard as Z
from unicorn import *
from unicorn.arm64_const import *
import mcref, zsref, mcframes
from mcframes import content, block

CHUNK = zsref.CHUNK
MAX_FILE = 14000            # after zlib, for what is written

EXTRA_IDS = [random.Random(k).getrandbits(32) >> k % 3 * 9 for k in range(40)]

def dictionaries():
    """The same list in every process: trained, hand-broken and raw ones, on top of the romfs's own."""
    r = random.Random(77); out = []
    for k in range(4):
        samples = [content(r)[:3000] for _ in range(150)] if k < 2 else [bytes(r.choices(b'{"name":12,}xyz ', k=r.randrange(40, 900))) for _ in range(200)]
        out.append(Z.train_dictionary([4096, 2048, 8000, 1500][k], samples, dict_id=0x100 + k, level=[3, 19, 9, 1][k]).as_bytes())
    for k in range(30):
        b = bytearray(out[k % 4]); b[4:8] = struct.pack('<I', r.getrandbits(r.choice([12, 24, 32])))      # any order, so that the tree has to rebalance
        for _ in range(r.choice([1, 1, 2])): b[r.randrange(8, 160)] = r.randrange(256)
        out.append(bytes(b) if k % 5 else bytes(b[:r.choice([8, 9, 30, 90])]))
    out.append(r.randbytes(700)); out.append(b'abc')                       # raw content: id 0, never used
    b = bytearray(out[1]); b[4:8] = struct.pack('<I', 0x100); out.append(bytes(b))      # replaces the first one
    for i in EXTRA_IDS: b = bytearray(out[3]); b[4:8] = struct.pack('<I', i); out.append(bytes(b))   # more than the tree holds
    b = bytearray(out[0]); b[4:8] = struct.pack('<I', EXTRA_IDS[2]); out.append(bytes(b))                # replaces one now that it is full
    return out

class Exe(zsref.Exe):
    def __init__(s, prefix, romfs):
        super().__init__()
        argv = sys.argv; sys.argv = ['lift.py', prefix + '.bin', os.devnull]
        import lift
        sys.argv = argv; roots = lift.ROOTS[:]
        lift.ROOTS[:] = [a for a in roots if a not in (0x7100da31c4, 0x7100da33a4, 0x7100da3958)]; done = lift.discover_all(); lift.ROOTS[:] = roots
        s.funcs = {f: v[0] for f, v in done.items()}; s.valid = set().union(*s.funcs.values()); s.cov = set(); s.missing = False
        s.u.hook_add(UC_HOOK_BLOCK, s.block); s.u.hook_add(UC_HOOK_CODE, s.at_node, begin=0x7100a687c0, end=0x7100a687c0)
        s.load_dictionaries(romfs)
        s.created = [s.add_dictionary(d) for d in dictionaries()]; s.dict_cov = frozenset(s.cov)
    def block(s, u, a, size, ud):
        if a in s.valid: s.cov.add((a, size))
    def at_node(s, u, a, size, ud):
        if u.reg_read(UC_ARM64_REG_X9) == 0: s.missing = True; u.emu_stop()
    def tree(s, ids):
        """addZsDic on a new decompressor with these ids in turn -> its tree in preorder, each node as id:index of the dictionary:colour"""
        u = s.u; o = s.OBJ + 0x8000; base = o + 0x1000; u.mem_write(o, bytes(0x730))
        u.mem_write(o + 0x78, struct.pack('<Q', o + 0x90)); u.mem_write(o + 0x8c, struct.pack('<I', 0x20))
        for i in range(31): u.mem_write(o + 0x90 + 0x28 * i, struct.pack('<Q', o + 0x90 + 0x28 * (i + 1)))
        for i, n in enumerate(ids):     # as much of a ZSTD_DDict as addZsDic reads: the content's address and size
            d = base + 0x40 * i; u.mem_write(d, struct.pack('<QQQQII', 0, d + 0x20, 8, 0, 0xec30a437, n)); s.call(zsref.ADD, [o, d])
        def walk(n):
            if not n: return []
            l, r, c, k, d = struct.unpack('<QQQQQ', u.mem_read(n, 0x28)); return ['%d:%d:%d' % (k & 0xffffffff, (d - base) // 0x40, c & 1)] + walk(l) + walk(r)
        return ','.join(walk(s.ptr(o + 0x70)))
    def once(s, d, m, al, seed):
        s.u.mem_write(s.WRK, random.Random(seed).randbytes(0x8000) * (zsref.WORK // 0x8000)); s.missing = False
        why, o = s.decode(d, m, al)
        if s.missing: return 'missing', '-'
        return (why, '-') if why else ('ok', hashlib.sha256(o).hexdigest())
    def run(s, d, m, al):
        s.cov = set()
        try: a = s.once(d, m, al, 1); b = s.once(d, m, al, 2)
        except UcError: return None, 'exe crashed'
        return (a, None) if a == b else (None, 'depends on the work buffer')

def frame(r, d, dic, **kw):
    p = dict(compression_level=r.choice([1, 2, 3, 5, 9, 13, 19, 22]), write_checksum=r.random() < .4, write_content_size=r.random() < .94, window_log=r.choice([10, 12, 15, 17, 19, 21]))
    if r.random() < .3: p['strategy'] = r.randrange(1, 10); p['min_match'] = r.choice([3, 4, 5, 6])
    p.update(kw)
    if dic: p['write_dict_id'] = r.random() < .97
    c = Z.ZstdCompressor(compression_params=Z.ZstdCompressionParameters(**p), dict_data=dic)
    if r.random() < .5: return c.compress(d)
    o = c.compressobj(size=len(d) if p['write_content_size'] else -1); out = b''; i = 0
    while i < len(d):
        n = r.choice([len(d), 60, 700, 5000, 40000]); out += o.compress(d[i:i + n]); i += n
        if r.random() < .5 and len(out) < 4000: out += o.flush(Z.COMPRESSOBJ_FLUSH_BLOCK)
    return out + o.flush()

def based_on(r, raw):
    """Data that leans on a dictionary: pieces of it, some reaching across its end into the new data."""
    t = raw[-6000:]; out = t[-r.randrange(3, 40):] * r.choice([0, 1, 2])
    for _ in range(r.choice([1, 5, 60, 600])):
        q = r.randrange(len(t)); out += t[q:q + r.choice([4, 9, 30, 200])] + r.randbytes(r.choice([0, 0, 1, 5])) + (bytes(r.choices(b'abcd', k=40)) if r.random() < .3 else b'')
    return out

def long_file(r, dic, raw):
    """At least one read chunk of compressed data that zlib still packs small: stored blocks of one repeated pattern, real blocks between."""
    seed = r.randbytes(64); n = CHUNK // 131072 + r.choice([1, 2, 7, 14]); f = None; out = b''; total = 0
    if dic: d = based_on(r, raw)[:9000]; total = len(d); f = Z.ZstdCompressor(level=r.choice([3, 19]), dict_data=dic, write_checksum=False, write_content_size=False).compress(d)
    elif r.random() < .8:
        if r.random() < .6: g, total = mcframes.skewed(r)
        else: d = content(r); total = len(d); g = mcframes.encode(r, d, write_checksum=False)
        f = b'\x28\xb5\x2f\xfd' + g
    if f:       # its blocks without the frame around them, none marked as the last
        i = Z.frame_header_size(f)
        while True:
            h = int.from_bytes(f[i:i + 3], 'little'); z = 1 if h >> 1 & 3 == 1 else h >> 3; out += bytes([f[i] & ~1]) + f[i + 1:i + 3 + z]; i += 3 + z
            if h & 1: break
    for i in range(n):
        z = r.choice([131072, 131072, 131072, 100001, 5]); d = (seed * 2049)[i:i + z]; last = i == n - 1
        out += block(0, last, z, d); total += z
        if r.random() < .2 and not last: out += block(1, 0, 5000, b'q'); total += 5000
    did = dic.dict_id() & 0xffffffff if dic else 0; fhd = 0xa0 | (3 if dic else 0)
    return b'\x28\xb5\x2f\xfd' + bytes([fhd]) + (struct.pack('<I', did) if dic else b'') + struct.pack('<I', max(0, total + r.choice([0, 0, 0, 0, 1, -1]))) + out

def make(r):
    k = r.random(); pick = r.choice(USABLE) if r.random() < .6 else None; dic = pick and pick[1]; m = al = 0
    if k < .12:
        d = long_file(r, dic, pick and pick[0])
        q = r.random()
        if q < .15: d += r.choice([b'\0', r.randbytes(9), frame(r, b'more', None)])
        elif q < .3: d = d[:-r.choice([1, 4, 1000, 140000])]
        elif q < .5: b = bytearray(d); b[r.choice([r.randrange(60), r.randrange(len(b))])] ^= 1 << r.randrange(8); d = bytes(b)
        return 'long', d, 0, 0
    if k < .145:        # another dictionary with the same content, or one that no longer fitted: the id field alone decides
        pick = next(p for p in USABLE if p[1].dict_id() == 0x103); d = frame(r, based_on(r, pick[0])[:3000], pick[1], window_log=10)
        f = d[4]; n = [0, 1, 2, 4][f & 3]; q = 5 + (not f & 0x20); return 'tree', d[:4] + bytes([f | 3]) + d[5:q] + struct.pack('<I', r.choice(EXTRA_IDS)) + d[q + n:], 0, 0
    c = based_on(r, pick[0]) if dic and r.random() < .75 else content(r); d = frame(r, c, dic)
    if k < .42: tag = 'valid'
    elif k < .47: tag = 'limit'; m = max(1, len(c) + r.choice([0, 1, -1, 32, -32, 5000, -200])); al = r.choice([0, 0x20, 0x40, 0x1000])
    elif k < .52: tag = 'align'; al = r.choice([0x20, 0x40, 0x60, 0x400, 0x2000])
    elif k < .62:
        tag = 'frames'; x = [d]
        for _ in range(r.choice([1, 1, 2])): x.append(r.choice([frame(r, r.randbytes(r.randrange(40)), None), struct.pack('<II', 0x184d2a50 + r.randrange(16), 5) + b'hello', frame(r, c[:20], dic), r.randbytes(3), r.randbytes(12)]))
        if r.random() < .3: r.shuffle(x)
        d = b''.join(x); al = r.choice([0, 0, 0x1000])
    elif k < .66: tag = 'id'; d = b'\x28\xb5\x2f\xfd' + mcframes.frame_header(r, len(c)) + d[Z.frame_header_size(d):]
    elif k < .70: tag = 'cut'; d = d[:r.randrange(len(d))]
    elif k < .73: tag = 'hand'; f, _ = mcframes.hand_made(r); d = b'\x28\xb5\x2f\xfd' + f
    elif k < .74: tag = 'other'; d = r.choice([b'', b'\x28', r.randbytes(40), b'Yaz0' + bytes(30), struct.pack('<II', 0x184d2a50, 4) + b'abcd'])
    elif k < .8: tag = 'skewed'; f, n = mcframes.skewed(r); d = b'\x28\xb5\x2f\xfd' + bytes([0xa0]) + struct.pack('<I', n) + f[Z.frame_header_size(b'\x28\xb5\x2f\xfd' + f) - 4:]
    else: tag = 'corrupt'; d = d[:4] + mcframes.broken(r, d[4:])
    return tag, d, m, al

def init(prefix, romfs):
    global EXE, USABLE
    mcref.img = open(prefix + '.bin', 'rb').read(); mcref.imports = json.load(open(prefix + '.imports.json')); zsref.ROMFS = romfs
    EXE = Exe(prefix, romfs); USABLE = []
    for d, ok in list(zip(dictionaries(), EXE.created))[:40]:
        if ok and d[:4] == b'\x37\xa4\x30\xec':
            try: z = Z.ZstdCompressionDict(d, Z.DICT_TYPE_FULLDICT); Z.ZstdCompressor(dict_data=z).compress(b'test'); USABLE.append((d, z))
            except Z.ZstdError: pass

def line_of(t): return 'C %s %d %d %s %s' % (base64.b64encode(zlib.compress(t[1], 9)).decode(), t[2], t[3], *t[4])

def worker(a):
    seed, budget, keep_all = a; r = random.Random(seed); end = time.time() + budget; found = []; seen = collections.Counter(); drops = collections.Counter()
    while time.time() < end:
        try: tag, d, m, al = make(r)
        except Z.ZstdError as e: drops['encoder: ' + str(e)[:40]] += 1; continue
        if len(zlib.compress(d, 9)) > MAX_FILE: drops['too long'] += 1; continue
        res, why = EXE.run(d, m, al)
        if res is None: drops[why] += 1; continue
        seen[tag, res[0]] += 1; found.append((tag, d, m, al, res, frozenset(EXE.cov), seen[tag, res[0]]))
    have = set(); out = []
    for t in sorted(found, key=lambda t: (-len(t[5]), len(t[1]))):
        if not t[5] <= have or t[6] <= 2: have |= t[5]; out.append(t)
    return out, len(found), drops, collections.Counter((t[0], t[4][0]) for t in found), [line_of(t) for t in found] if keep_all else []

if __name__ == '__main__':
    all_path = next((a[6:] for a in sys.argv if a.startswith('--all=')), None); sys.argv = [a for a in sys.argv if not a.startswith('--')]
    prefix, romfs, outp = sys.argv[1:4]; budget = float(sys.argv[4]) if len(sys.argv) > 4 else 40; seed = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    n = int(sys.argv[6]) if len(sys.argv) > 6 else max(1, (os.cpu_count() or 2) * 3 // 4)
    init(prefix, romfs)     # here first: an error in a pool's initializer would only make it start over
    with multiprocessing.Pool(n, init, (prefix, romfs)) as pool: parts = pool.map(worker, [(seed * 1000 + i, budget, all_path is not None) for i in range(n)], 1)
    drops = sum((p[2] for p in parts), collections.Counter()); kinds = sum((p[3] for p in parts), collections.Counter())
    cases = [t for p in parts for t in p[0]]; left = set().union(*(t[5] for t in cases)); every = left | EXE.dict_cov; keep = []; count = collections.Counter()
    for t in sorted(cases, key=lambda t: (-len(t[5]), len(t[1]))):
        if len(t[5] & left) > 8: keep.append(t); left -= t[5]
    for t in sorted(cases, key=lambda t: len(t[1])):
        k = (t[0], t[4][0])
        if t[5] & left or count[k] < 4: keep.append(t); left -= t[5]; count[k] += 1
    r = random.Random(seed); EXE.cov = set(); trees = []
    for _ in range(200):
        bits = r.choice([4, 6, 16, 32]); ids = [r.getrandbits(bits) for _ in range(r.choice([1, 3, 8, 20, 33, 60]))]
        if r.random() < .3: ids.sort(reverse=r.random() < .5)
        trees.append('T %s %s' % (','.join(map(str, ids)), EXE.tree(ids)))
    for _ in range(600):        # what ares::System::readDecompressedSize makes of a file's first 0x20 bytes
        d = b'\x28\xb5\x2f\xfd' + mcframes.frame_header(r, r.choice([0, 5, 255, 256, 700, 65791, 65792, 1 << 20, 0xfffffff0])) + r.randbytes(20)
        k = r.random()
        if k < .2: d = struct.pack('<II', 0x184d2a50 + r.randrange(16), r.randrange(100)) + d
        elif k < .3: d = d[:4] + r.randbytes(28)
        elif k < .35: d = r.randbytes(32)
        d = d[:32] if r.random() < .5 else d[:r.randrange(33)]
        EXE.u.mem_write(EXE.WRK, d + r.randbytes(0x20)); EXE.call(0x7100880e70, [EXE.WRK, len(d)]); n = EXE.u.reg_read(zsref.X[0]) & 0xffffffff
        trees.append('H %s %d' % (base64.b64encode(zlib.compress(d, 9)).decode(), n - (n >> 31 << 32)))
    every |= EXE.cov; left -= EXE.cov
    dics = trees + ['D %s %d' % (base64.b64encode(zlib.compress(d, 9)).decode(), ok) for d, ok in zip(dictionaries(), EXE.created)]
    lines = sorted({line_of(t) for t in keep}); open(outp, 'w', newline='\n').write('\n'.join(dics + lines) + '\n')
    if all_path: open(all_path, 'w', newline='\n').write('\n'.join(dics + sorted({l for p in parts for l in p[4]})) + '\n')
    print('%d cases run, %d written; %d dictionaries, %d of them refused; dropped %s' % (sum(p[1] for p in parts), len(lines), len(dics) - len(trees), EXE.created.count(False), dict(drops)))
    print('kinds', dict(sorted(kinds.items())))
    done = {a + 4 * i for a, z in every for i in range(z // 4)} & EXE.valid
    print('instructions executed: %d of %d' % (len(done), len(EXE.valid)))
    for f, ins in sorted(EXE.funcs.items()):
        miss = sorted(ins - done)
        if miss: print('  %x: %d of %d not executed (%s)' % (f, len(miss), len(ins), ' '.join('%x' % a for a in miss[:8])))
