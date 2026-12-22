# Reference oracle: runs the TotK 1.2.1 exe's own .mc decoding under Unicorn on every .bfres.mc of a romfs and writes
# "path sha256" lines of the resulting buffers. MSysROMSharp.Verify --meshcodec <romfs> <that file> then checks the C#
# port byte for byte. Nothing here decodes anything itself: the file goes in, the exe's code runs, the buffer comes out.
#
# The exe has two paths, and both are run:
#   read    ares::ParallelMcDecompressor::tryDecompFromDevice (0x7100da3054) from the point where the first read has
#           returned (0x7100da31c4) to its success exit. The exe uses it when the whole file fits in one read chunk.
#   worker  the thread entry 0x71010caa2c, which takes the file from a ring of read chunks. Used for larger files.
# Every file goes through "read" and files larger than a chunk also through "worker"; the two must agree.
#
# Usage: python mcref.py <image prefix from nso2bin.py> <romfs> <out.txt> [processes] [every nth file]
# Needs: pip install unicorn
import struct, json, sys, os, glob, hashlib, multiprocessing
from unicorn import *
from unicorn.arm64_const import *

BASE = 0x7100000000
STUB, STACK, HEAP, RET = 0x7200000000, 0x7300000000, 0x7400000000, 0x7500000000
HEAP_SIZE = 0x10000000
WORK_SIZE = 0x280000
img = imports = None

# tryDecompFromDevice
READ_ENTRY, READ_OK = 0x7100da31c4, 0x7100da3698
READ_FAIL = {0x7100da3654: 'header', 0x7100da37a8: 'header', 0x7100da3590: 'mesh', 0x7100da37b0: 'zstd', 0x7100da38a8: 'dctx'}
WORKER = 0x71010caa2c
# The read ring, as its constructor (0x710112a7f0, called with a 0x200000 buffer) lays it out
RING_BUFFER, RING_LEAD, RING_CHUNKS = 0x200000, 0x40020, 4
CHUNK = (RING_BUFFER - RING_LEAD) // RING_CHUNKS
G_WORK_POOL = 0x710462eeb8   # GOT slot -> pointer -> object; +0x750 is the pool of per-core work slots
G_INIT_GUARD = 0x710462ee98  # GOT slot -> guard byte of a static
G_HEAP_MGR = 0x710462deb0    # GOT slot -> pointer the allocation needs to be non-null

class Emu:
    def __init__(s):
        u = s.u = Uc(UC_ARCH_ARM64, UC_MODE_ARM)
        u.mem_map(BASE, (len(img) + 0xfff) & ~0xfff); u.mem_write(BASE, img)
        s.names = {}
        u.mem_map(STUB, 0x10000)
        for i, (n, offs) in enumerate(sorted(imports.items())):
            a = STUB + i * 4; s.names[a] = n
            for o in offs: u.mem_write(BASE + o, struct.pack('<Q', a))
        s.alloc = STUB + 0xfff0; s.names[s.alloc] = '#alloc'
        u.mem_write(STUB, b'\xc0\x03\x5f\xd6' * (0x10000 // 4))  # every import stub is "ret"
        u.mem_map(STACK, 0x100000); u.mem_map(HEAP, HEAP_SIZE); u.mem_map(RET, 0x1000)
        u.hook_add(UC_HOOK_CODE, s.stub, begin=STUB, end=STUB + 0xffff)
        for a in [READ_OK, *READ_FAIL]: u.hook_add(UC_HOOK_CODE, s.exit, begin=a, end=a)
        u.reg_write(UC_ARM64_REG_CPACR_EL1, 0x300000)  # enable FP/SIMD
        s.sems = {}; s.ended = None
    def exit(s, u, addr, size, ud): s.ended = addr; u.emu_stop()
    def stub(s, u, addr, size, ud):
        n = s.names.get(addr, '?')
        x0, x1, x2 = [u.reg_read(r) for r in (UC_ARM64_REG_X0, UC_ARM64_REG_X1, UC_ARM64_REG_X2)]
        if n in ('memcpy', 'memmove'): u.mem_write(x0, bytes(u.mem_read(x1, x2)))
        elif n == 'memset': u.mem_write(x0, bytes([x1 & 0xff]) * x2)
        elif 'ReferSymbol' in n: pass
        elif 'BinaryFileHeader11GetFileSizeEv' in n: u.reg_write(UC_ARM64_REG_X0, struct.unpack('<I', u.mem_read(x0 + 0x1c, 4))[0])
        # ResFile::ResCast relocates the BFRES unless it already is; the reference keeps file offsets
        elif 'BinaryFileHeader11IsRelocatedEv' in n: u.reg_write(UC_ARM64_REG_X0, 1)
        elif 'BinaryFileHeader15IsEndianReverseEv' in n: u.reg_write(UC_ARM64_REG_X0, 0)
        elif 'AcquireLightSemaphore' in n:
            if x0 in s.sems: s.sems[x0](-1)
        elif 'ReleaseLightSemaphore' in n:
            if x0 in s.sems: s.sems[x0](+1)
        elif 'SignalLightEvent' in n: pass
        elif n == '#alloc': u.reg_write(UC_ARM64_REG_X0, s.OUT)
        else: raise Exception('unhandled import ' + n)
    def call(s, fn, args):
        u = s.u
        for i, v in enumerate(args): u.reg_write(UC_ARM64_REG_X0 + i, v)
        u.reg_write(UC_ARM64_REG_SP, STACK + 0xff000)
        u.reg_write(UC_ARM64_REG_LR, RET)
        u.emu_start(fn, RET)
        return u.reg_read(UC_ARM64_REG_X0)

    def ptr(s, a): return struct.unpack('<Q', s.u.mem_read(a, 8))[0]
    def layout(s, total, n):
        """[objects | ring buffer | work slot | output | file]"""
        up = lambda v: (v + 0xffff) & ~0xffff
        s.OBJ = HEAP; s.RING = HEAP + 0x10000; s.WORK = s.RING + RING_BUFFER; s.OUT = s.WORK + WORK_SIZE; s.SRC = up(s.OUT + total + 0x1000)
        assert s.SRC + n + 0x1000 < HEAP + HEAP_SIZE
        u = s.u; q = lambda a, *v: u.mem_write(a, struct.pack('<%dQ' % len(v), *v))
        u.mem_write(s.OBJ, bytes(0x10000)); u.mem_write(s.OUT, bytes(total + 0x1000))
        pool = s.OBJ + 0x1000; holder = s.OBJ + 0x2000
        u.mem_write(pool + 0x20, struct.pack('<I', 1)); q(pool + 0x28, s.WORK)        # one free slot
        q(holder + 0x750, pool); q(s.ptr(G_WORK_POOL), holder)
        u.mem_write(s.ptr(G_INIT_GUARD), b'\1'); q(s.ptr(G_HEAP_MGR), holder)
        s.sems = {}; s.ended = None
    def ring(s, at, chunk):
        u = s.u
        u.mem_write(at, struct.pack('<IIQ', RING_CHUNKS, chunk, s.RING + RING_LEAD))

    def read_path(s, d, total):
        """-> (exit name or None, x0 at the exit)"""
        s.layout(total, len(d)); u = s.u
        u.mem_write(s.SRC, d + bytes(0x100))
        ring = s.OBJ + 0x3000; s.ring(ring, CHUNK)
        heap = s.OBJ + 0x4000; vt = s.OBJ + 0x4100
        u.mem_write(heap, struct.pack('<Q', vt)); u.mem_write(vt + 0x30, struct.pack('<Q', s.alloc))
        sp = STACK + 0xff000 - 0x140; fp = sp + 0xe0
        u.mem_write(sp, bytes(0x140))
        u.mem_write(fp - 0x68, struct.pack('<II', len(d), len(d)))      # bytes read, file size
        u.mem_write(fp - 0x50, struct.pack('<Q', ring))
        for r in range(29): u.reg_write(UC_ARM64_REG_X0 + r, 0)
        for r, v in ((UC_ARM64_REG_X22, s.OBJ + 0x5000), (UC_ARM64_REG_X23, s.SRC), (UC_ARM64_REG_X24, heap),
                     (UC_ARM64_REG_X25, s.OBJ + 0x6000), (UC_ARM64_REG_X29, fp), (UC_ARM64_REG_SP, sp), (UC_ARM64_REG_LR, RET)):
            u.reg_write(r, v)
        u.emu_start(READ_ENTRY, RET)
        return READ_FAIL.get(s.ended), u.reg_read(UC_ARM64_REG_X0)

    def worker_path(s, d, total, chunk=CHUNK):
        """The thread body, with a reader that refills each chunk the moment it is released. -> ok"""
        s.layout(total, 0); u = s.u
        ring = s.OBJ + 0x3000; s.ring(ring, chunk)
        u.mem_write(s.RING, bytes(RING_BUFFER))
        ctx = s.OBJ + 0x4000; u.mem_write(ctx, struct.pack('<QQQ', s.OUT, total, ring))
        obj = s.OBJ + 0x5000; u.mem_write(obj + 0xd8, struct.pack('<Q', ctx))
        st = {'next': 0, 'filled': 0}
        def fill():
            i = st['next']; part = d[i * chunk:(i + 1) * chunk]
            if part:
                u.mem_write(s.RING + RING_LEAD + (i % RING_CHUNKS) * chunk, part)
                st['filled'] += 1; st['next'] += 1
        def filled(n):
            assert n < 0 and st['filled'] > 0, 'worker waits for data past the end of the file'
            st['filled'] -= 1
        def free(n): fill()
        s.sems = {ring + 0x30: filled, ring + 0x70: free}
        # the first chunk was read (and its semaphore released) before the worker starts
        for _ in range(RING_CHUNKS): fill()
        s.call(WORKER, [obj, 1])
        return u.mem_read(ring + 0xb8, 1)[0] == 0

def decode(e, path):
    d = open(path, 'rb').read()
    fl = struct.unpack_from('<I', d, 8)[0]; total = (fl >> 5) << (fl & 15)
    why, r = e.read_path(d, total)
    if why: return None, 'read path: %s error 0x%x' % (why, r)
    assert e.ended == READ_OK
    out = bytes(e.u.mem_read(e.OUT, total))
    if len(d) <= CHUNK: return out, None
    if not e.worker_path(d, total): return None, 'worker path failed'
    if bytes(e.u.mem_read(e.OUT, total)) != out: return None, 'worker path output differs from the read path'
    return out, 'worker'

def init(prefix):
    global img, imports, EMU
    img = open(prefix + '.bin', 'rb').read()
    imports = json.load(open(prefix + '.imports.json'))
    EMU = Emu()

def work(args):
    romfs, path = args
    rel = os.path.relpath(path, romfs).replace('\\', '/')
    try: out, note = decode(EMU, path)
    except Exception as x: out, note = None, '%s: %s' % (type(x).__name__, x)
    return rel, note, out and hashlib.sha256(out).hexdigest()

if __name__ == '__main__':
    prefix, romfs, outp = sys.argv[1], sys.argv[2], sys.argv[3]
    n = int(sys.argv[4]) if len(sys.argv) > 4 else os.cpu_count()
    step = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    files = sorted(glob.glob(os.path.join(romfs, '**', '*.bfres.mc'), recursive=True))[::step]
    files.sort(key=os.path.getsize, reverse=True)       # large ones first, so no process is left with one at the end
    lines = []; both = failed = 0
    with multiprocessing.Pool(n, init, (prefix,)) as pool:
        for i, (rel, note, h) in enumerate(pool.imap_unordered(work, [(romfs, f) for f in files], 4)):
            if h is None: print('FAIL', rel, note, flush=True); failed += 1; continue
            both += note == 'worker'
            lines.append('%s %s' % (rel, h))
            if i % 1000 == 0: print(i, len(files), flush=True)
    open(outp, 'w', newline='\n').write('\n'.join(sorted(lines)) + '\n')
    print('wrote %d, %d of them through both paths; %d failed' % (len(lines), both, failed))
