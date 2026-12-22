# Differential fuzzer for .szs (Yaz0) files. TotK ships none, so every case is made up: valid files of both kinds (smaller
# and larger than one 0x80000-byte read), size limits, alignments, cut-off and overlong data, bad headers and back-references.
# Each goes through the exe's own sead::ParallelSZSDecompressor::tryDecompFromDevice (0x710225ba54) under Unicorn, from the
# point where the file is open, its own allocation of the output included. MSysROMSharp.Verify --szs-cases replays them.
#
# Usage: python szfuzz.py <image prefix> <out.txt.gz> [cases] [seed] [processes]
# Lines: base64(zlib(file)) maxSize alignment sizeHint result bufferSize sha256
#        result: ok, refused, or lost (the exe reads or writes outside its buffers, or aborts)
# Needs: pip install unicorn capstone
import sys, random, struct, time, hashlib, base64, zlib, gzip, multiprocessing, collections, json
import capstone
from unicorn import *
from unicorn.arm64_const import *
import mcref
from mcref import STACK, HEAP, RET, BASE

ENTRY, OK, FAIL = 0x710225bb3c, 0x710225bc5c, (0x710225bb6c, 0x710225bdf8, 0x710225bde8, 0x710225be0c)
READ, FILE_SIZE, NEW, CAST, HINT = 0x7100a68c80, 0x7100e7c404, 0x710115ccb0, 0x7100d69210, 0x7100880584
CALC = 0x710225bf34                 # ParallelSzsDecompressor::DecompThread::calc(this, message)
CHUNK, WORK = 0x80000, 0x200000     # ares::System::initializeDecompSystem (0x7101129c68)
CODE = [(0x710225b474, 0x710225b7c8), (0x710225b7cc, 0x710225b85c), (0x710225bb44, 0x710225bb6c), (0x710225bbe8, 0x710225bc5c), (0x710225bc9c, 0x710225bd84),
        (0x710225bdac, 0x710225bde8), (0x710225be9c, 0x710225bfac)]     # what lift.py translates
X = [UC_ARM64_REG_X0 + i for i in range(29)]
SP = STACK + 0xff000

class Exe(mcref.Emu):
    def __init__(s):
        super().__init__(); u = s.u; s.seen = set()
        for a in (OK, *FAIL): u.hook_add(UC_HOOK_CODE, s.exit, begin=a, end=a)
        for a, f in ((READ, s.read), (FILE_SIZE, lambda: len(s.data)), (NEW, s.new), (CAST, lambda: 0)): u.hook_add(UC_HOOK_CODE, s.replace, f, begin=a, end=a)
        s.OBJ = HEAP; s.ARGS = HEAP + 0x1000; s.BUF = HEAP + 0x100000; s.OUT = s.BUF + WORK + 0x100000
        # nothing is mapped right behind the work buffer and right before the output, so that stray reads end the run
        u.mem_unmap(s.BUF + WORK, 0x10000); u.mem_unmap(s.OUT - 0x10000, 0x10000)
        s.r = random.Random(5)
    def replace(s, u, a, z, f): u.reg_write(X[0], f()); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
    def outside(s): s.lost = True; s.u.emu_stop()
    def stub(s, u, addr, size, ud):
        n = s.names.get(addr, '')
        if 'LightEvent' in n: return
        if 'AbortImpl' in n: s.outside(); return
        super().stub(u, addr, size, ud)
    def read(s):
        u = s.u; at, buf, n = u.reg_read(X[1]), u.reg_read(X[2]), u.reg_read(X[3]) & 0xffffffff
        part = s.data[s.pos:s.pos + n]; s.pos += len(part)
        if part: u.mem_write(buf, part)
        u.mem_write(at, struct.pack('<I', len(part))); return 1
    def new(s):
        s.size = s.u.reg_read(X[0]) & 0xffffffff
        if s.size > 0x7fffffc7: return 0            # no heap has that much
        s.u.mem_write(s.OUT, bytes(min(s.size, 0x800000) + 0x1000)); return s.OUT
    def decode(s, d, max_size, align, cover):
        s.WRK = s.BUF + (WORK - len(d) if len(d) < CHUNK else 0)       # a file read whole ends where the mapping ends
        u = s.u; s.data = d; s.pos = 0; s.ended = None; s.lost = False; s.size = 0; sp = SP - 0x200
        u.mem_write(STACK + 0xfe000, s.r.randbytes(0x1000)); u.mem_write(s.OBJ, bytes(0x400))
        q = lambda a, *v: u.mem_write(a, struct.pack('<%dQ' % len(v), *v))
        q(s.OBJ + 0x70, CHUNK, s.WRK, s.OBJ + 0x300); q(s.OBJ + 0x318, CALC)
        u.mem_write(s.ARGS, bytes(0x60)); u.mem_write(s.ARGS + 0x28, struct.pack('<II', max_size, align))
        for i in range(29): u.reg_write(X[i], 0)
        u.reg_write(X[19], s.OBJ); u.reg_write(X[28], s.ARGS); u.reg_write(X[21], s.ARGS + 0x50); u.reg_write(X[22], s.ARGS + 0x54)
        u.reg_write(UC_ARM64_REG_X29, sp + 0x70); u.reg_write(UC_ARM64_REG_SP, sp); u.reg_write(UC_ARM64_REG_LR, RET)
        h = [u.hook_add(UC_HOOK_BLOCK, lambda u, a, z, ud: s.seen.update(range(a, a + z, 4)), begin=a, end=b) for a, b in CODE] if cover else []
        if cover: u.ctl_flush_tb()          # hooks do not reach blocks translated before them
        try: u.emu_start(ENTRY, RET)
        except UcError: s.lost = True
        for x in h: u.hook_del(x)
        if s.lost: return 'lost', 0, '-'
        if s.ended != OK: assert s.ended in FAIL; return 'refused', 0, '-'
        size, = struct.unpack('<I', u.mem_read(sp + 0xc, 4)); assert not any(u.mem_read(s.OUT + s.size, 0x400)), 'write behind the buffer'
        return 'ok', s.size, hashlib.sha256(bytes(u.mem_read(s.OUT, size)) if size else b'').hexdigest()
    def hint(s, d): s.u.mem_write(s.BUF, d[:0x20].ljust(0x20, b'\0')); return struct.unpack('<i', struct.pack('<I', s.call(HINT, [s.BUF]) & 0xffffffff))[0]

def encode(r, count, before=0, wild=0):
    """Yaz0 elements in whole groups: (data, bytes they decode to). before: output that already exists."""
    out = bytearray(); done = before; lit = r.choice([.2, .5, .9, 1]); alphabet = bytes(r.choices(range(256), k=r.choice([1, 3, 40])))
    for _ in range(max(1, count // 8)):
        flags = 0; body = bytearray()
        for bit in range(8):
            if r.random() < lit or not done and r.random() >= wild: flags |= 0x80 >> bit; body.append(r.choice(alphabet)); done += 1; continue
            far = min(done, 0x1000); dist = r.randint(1, 0x1000) if r.random() < wild else r.choice([1, 2, far, r.randint(1, max(far, 1))]); dist = max(1, min(dist, 0x1000))
            n = r.choice([3, 17, r.randint(3, 17), 18, 0x111, r.randint(18, 0x111)]); done += n
            body += struct.pack('>H', (0 if n > 17 else n - 2) << 12 | dist - 1) + (bytes([n - 18]) if n > 17 else b'')
        out.append(flags); out += body
    return bytes(out), done - before

def make(r):
    big = r.random() < .45; wild = r.choice([0, 0, 0, 0, .002, .05])
    d, n = encode(r, r.choice([8, 16, 80, 400]) if not big else r.choice([800, 3000]), wild=wild if not big else 0)
    if big:
        e, m = encode(r, r.choice([200, 1000, 3000]), before=n, wild=wild / 50); k = max(1, (r.choice([CHUNK, CHUNK, 2 * CHUNK, 3 * CHUNK]) + r.randrange(-3, 5000) - len(d)) // len(e) + 1)
        if n + m * k > 0x600000: return make(r)
        d += e * k; n += m * k
    size = n; k = r.random()
    if k < .15: size = max(0, n - r.choice([1, 2, 7, 100, n // 2]))
    elif k < .25: size = n + r.choice([1, 3, 200])
    elif k < .28: size = r.choice([0, 0x7ffffff0, 0x80000000, 0x80000001, 0xffffffe0, 0xffffffff]) if not big else r.choice([0, 0x80000001, 0xffffffff])
    f = bytearray(b'Yaz0' + struct.pack('>III', size, r.choice([0, 0, 0x20, 0x1000]), r.choice([0, 0, 0xffffffff])) + d)
    k = r.random()
    if k < .12: del f[r.randrange(len(f)) if r.random() < .5 else -r.randint(1, 40):]
    elif k < .24: f += r.randbytes(1) * r.choice([1, 0x1f, 0x20, 0x21, 0x22, 300])
    elif k < .28: f[r.randrange(4)] ^= r.randint(1, 255)
    elif k < .33:
        for _ in range(3): f[r.randrange(16, len(f)) if len(f) > 16 else 0] = r.randrange(256)
    elif k < .35: del f[r.randrange(18):]
    if big and r.random() < .1 and len(f) > CHUNK: del f[CHUNK + r.choice([-1, 0, 1]):]
    limit = r.choice([0, 0, 0, 1, n, n - 1, max(size, 1) & 0xffffffff, n // 2, n + 100, size - 1 & 0xffffffff, 0x700000])
    return bytes(f), max(limit, 0), r.choice([0, 0, 0, 0x20, 0x40, 0x60, 0x1000])

def init(prefix, every=1 << 30):
    global E, EVERY; EVERY = every; mcref.img = open(prefix + '.bin', 'rb').read(); mcref.imports = json.load(open(prefix + '.imports.json')); E = Exe()
def run(seed):
    r = random.Random(seed)
    while True:
        d, limit, align = make(r); z = zlib.compress(d, 9)
        if len(z) < 9000: break
    why, buf, sha = E.decode(d, limit, align, len(d) < CHUNK or seed % EVERY == 0)      # following every block of a large file takes seconds
    return '%s %d %d %d %s %d %s' % (base64.b64encode(z).decode() or '-', limit, align, E.hint(d), why, buf, sha), why, len(d) >= CHUNK, E.seen

if __name__ == '__main__':
    t = time.time(); prefix, out = sys.argv[1:3]; n, seed, procs = [int(sys.argv[i]) if len(sys.argv) > i else d for i, d in ((3, 300), (4, 1), (5, 8))]
    kinds = collections.Counter(); seen = set()
    with multiprocessing.Pool(procs, init, (prefix, max(6, n // 60))) as p, gzip.GzipFile(out, 'wb', 9, mtime=0) as f:
        for line, why, big, s in p.imap(run, [seed * 1000000 + i for i in range(n)], 4): f.write(line.encode() + b'\n'); kinds[why, 'chunked' if big else 'one read'] += 1; seen |= s
    img = open(prefix + '.bin', 'rb').read(); md = capstone.Cs(capstone.CS_ARCH_ARM64, capstone.CS_MODE_ARM)
    miss = [a for a, b in CODE for a in range(a, b, 4) if a not in seen]
    print(n, 'cases:', *['%d %s (%s)' % (v, *k) for k, v in sorted(kinds.items())], '; %d instructions not executed:' % len(miss), ' '.join('%x' % a for a in miss), '%.0fs' % (time.time() - t))
