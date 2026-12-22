# Reference oracle for .zs files: runs the TotK 1.2.1 exe's own code under Unicorn on every .zs of a romfs and writes a hash
# per file for MSysROMSharp.Verify --zs. Nothing here decodes anything itself.
#
#   dictionaries   Pack/ZsDic.pack.zs is decoded by the exe, then each member goes through sead::ZstdResource's dictionary
#                  setup (0x71024a0220) and ParallelZstdDecompressor::addZsDic (0x7101126c84)
#   files          sead::ParallelZstdDecompressor::tryDecompFromDevice (0x7100a6863c), in one run from the point where the file
#                  is open (0x7100a686f8) to its success exit. The thread's vtable slot points straight at the thread's own
#                  code (0x7100a15220), so a chunk is decoded when it is handed over instead of in parallel.
#
# Output: sha256 of the '\n'-joined sorted paths, then for each path the first 8 bytes of the sha256 of its content.
# Usage: python zsref.py <image prefix from nso2bin.py> <romfs> <out.bin> [processes] [every nth file]
# Needs: pip install unicorn
import struct, sys, os, hashlib, json, multiprocessing, time
from unicorn import *
from unicorn.arm64_const import *
import mcref
from mcref import STACK, HEAP, HEAP_SIZE, RET

ENTRY, OK = 0x7100a686f8, 0x7100a688d0
FAIL = {0x7100a68b04: 'refused', 0x7100a68ab8: 'failed', 0x7100a688f8: 'refused', 0x7100a68ba4: 'work'}
CREATE, CREATED, ADD = 0x71024a0220, 0x71024a02b4, 0x7101126c84
READ, THREAD, FREE = 0x7100a68c80, 0x7100a15220, 0x710121b030
CHUNK, WORK = 0xd0000, 0x200000
X = [UC_ARM64_REG_X0 + i for i in range(29)]
SP = STACK + 0xff000

class Exe(mcref.Emu):
    def __init__(s):
        super().__init__()
        u = s.u
        for a in [OK, CREATED, *FAIL]: u.hook_add(UC_HOOK_CODE, s.exit, begin=a, end=a)
        u.hook_add(UC_HOOK_CODE, s.read, begin=READ, end=READ)
        u.hook_add(UC_HOOK_CODE, lambda u, *_: u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR)), begin=FREE, end=FREE)   # ZSTD_freeDDict
        # [objects | dictionaries | work buffer | output]
        s.OBJ = HEAP; s.DIC = HEAP + 0x10000; s.WRK = HEAP + 0x800000; s.OUT = s.WRK + WORK; s.dic_next = s.DIC
        q = lambda a, *v: u.mem_write(a, struct.pack('<%dQ' % len(v), *v))
        s.args = s.OBJ + 0x2000; heap = s.OBJ + 0x3000; s.heap = heap; holder = s.OBJ + 0x4000; thread = s.OBJ + 0x5000; s.res = s.OBJ + 0x6000
        q(heap, heap + 0x100); q(heap + 0x130, s.alloc)
        u.mem_write(s.ptr(mcref.G_INIT_GUARD), b'\1'); q(s.ptr(mcref.G_HEAP_MGR), holder)
        q(thread + 0x18, THREAD)
        # the decompressor as its constructor (0x7101129fb8, 0x710112a250) leaves it
        o = s.OBJ
        q(o + 0x78, o + 0x90); u.mem_write(o + 0x8c, struct.pack('<I', 0x20))
        for i in range(31): q(o + 0x90 + 0x28 * i, o + 0x90 + 0x28 * (i + 1))
        u.mem_write(o + 0x590, struct.pack('<I', CHUNK)); q(o + 0x598, s.WRK); q(o + 0x5a0, thread)
        s.sems = {}
    def stub(s, u, addr, size, ud):
        if 'LightEvent' in s.names.get(addr, ''): return
        if addr == s.alloc and u.reg_read(X[1]) > 0x7fffffc7: u.reg_write(X[0], 0); return        # no heap has that much; the exe then gives up
        super().stub(u, addr, size, ud)
    def read(s, u, addr, size, ud):
        at, buf, n = u.reg_read(X[1]), u.reg_read(X[2]), u.reg_read(X[3]) & 0xffffffff
        part = s.data[s.pos:s.pos + n]; s.pos += len(part)
        if part: u.mem_write(buf, part)
        u.mem_write(at, struct.pack('<I', len(part))); u.reg_write(X[0], 1); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
    def add_dictionary(s, d):
        u = s.u; a = s.dic_next; s.dic_next = (a + 0x6860 + len(d) + 0x3f) & ~0x1f; assert s.dic_next < s.WRK
        u.mem_write(a + 0x6860, d); u.mem_write(s.res, bytes(0x20))
        for r, v in ((0, a), (19, s.res), (21, len(d)), (22, a + 0x6860)): u.reg_write(X[r], v)
        u.reg_write(UC_ARM64_REG_SP, SP); s.ended = None; u.emu_start(CREATE, RET); assert s.ended == CREATED
        p = s.ptr(s.res + 0x10); s.call(ADD, [s.OBJ, p]); return p != 0
    def decode(s, d, max_size=0, align=0):
        """-> (exit name or None, content or None)"""
        u = s.u; s.data = d; s.pos = 0; s.ended = None; sp = SP - 0x100
        u.mem_write(s.args, bytes(0x60)); u.mem_write(s.args + 0x28, struct.pack('<II', max_size, align))
        for r, v in ((19, s.OBJ), (20, s.args), (21, 0), (24, 0), (25, 0), (27, s.heap)): u.reg_write(X[r], v)
        u.reg_write(UC_ARM64_REG_X29, sp + 0xa0); u.reg_write(UC_ARM64_REG_SP, sp); u.reg_write(UC_ARM64_REG_LR, RET)
        u.emu_start(ENTRY, RET)
        if s.ended != OK: return FAIL.get(s.ended, 'exit %x' % (s.ended or 0)), None
        n = u.reg_read(X[24]) & 0xffffffff
        return None, bytes(u.mem_read(s.OUT, n)) if n else b''
    def load_dictionaries(s, romfs):
        why, d = s.decode(open(os.path.join(romfs, 'Pack', 'ZsDic.pack.zs'), 'rb').read()); assert why is None, why
        # SARC: members of ZsDic.pack
        hdr, = struct.unpack_from('<H', d, 4); base, = struct.unpack_from('<I', d, 12); n, = struct.unpack_from('<H', d, hdr + 6)
        for i in range(n):
            _, _, a, b = struct.unpack_from('<4I', d, hdr + 12 + 16 * i); assert s.add_dictionary(d[base + a:base + b])

def init(prefix, romfs):
    global EXE, ROMFS
    mcref.img = open(prefix + '.bin', 'rb').read(); mcref.imports = json.load(open(prefix + '.imports.json')); ROMFS = romfs
    EXE = Exe(); EXE.load_dictionaries(romfs)

def work(rel):
    try:
        with open(os.path.join(ROMFS, rel), 'rb') as f: d = f.read()
        why, o = EXE.decode(d)
        return rel, why, o is not None and hashlib.sha256(o).digest()[:8], len(o or b''), len(d) >= CHUNK
    except Exception as x: return rel, '%s: %s' % (type(x).__name__, x), None, 0, False

def list_files(romfs):
    out = []
    for r, _, fs in os.walk(romfs):
        out += [os.path.relpath(os.path.join(r, f), romfs).replace('\\', '/') for f in fs if f.endswith('.zs')]
    return sorted(out, key=lambda p: p.encode())

if __name__ == '__main__':
    prefix, romfs, outp = sys.argv[1:4]; n = int(sys.argv[4]) if len(sys.argv) > 4 else os.cpu_count(); step = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    t = time.time(); files = list_files(romfs)[::step]; print(len(files), 'files, listed in %.0fs' % (time.time() - t), flush=True)
    got = {}; failed = total = chunked = 0
    with multiprocessing.Pool(n, init, (prefix, romfs)) as pool:
        for i, (rel, why, h, size, big) in enumerate(pool.imap_unordered(work, files, 32)):
            if why: print('FAIL', rel, why, flush=True); failed += 1; h = bytes(8)
            got[rel] = h; total += size; chunked += big
            if i % 20000 == 0: print(i, '%.0fs' % (time.time() - t), flush=True)
    with open(outp, 'wb') as f: f.write(hashlib.sha256('\n'.join(files).encode()).digest()); f.write(b''.join(got[p] for p in files))
    print('wrote %d files, %d MiB decoded, %d of them read in chunks; %d failed; %.0fs' % (len(files), total >> 20, chunked, failed, time.time() - t))
