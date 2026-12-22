# Differential test cases for the nn::mc paths no romfs file uses: other selectors, index modes, codecs 0/1, other codec
# parameters, and plain corruption. Every case is run through the exe's own nn::mc::Decompress (0x7100da3958) under
# Unicorn, in one arena [OUT | SRC | WORK | STACK]; MSysROMSharp.Verify --meshcodec-cases replays it in an identical arena.
#
# Usage: python mcfuzz.py <image prefix from nso2bin.py> <romfs> <out.txt> [seconds] [seed] [--all=<all.txt>] [--want=89,95]
#        python mcfuzz.py <image prefix> <romfs> <out.txt> --reduce=<all1.txt>,<all2.txt>   merges runs into a small corpus
# Needs: pip install unicorn zstandard capstone
#
# A case is dropped when the exe itself leaves defined behaviour: it touches memory outside the arena (a crash or someone
# else's data in the game), branches through a table with an index the table does not have, or gives different results
# when the arena sits at another address (a corrupt index made it read part of a pointer as data).
# Output lines:  <source> <patches> <groups> <result hex> <sha256 of OUT up to the end of buffer 1>
#   source  = romfs path of a .bfres.mc (its FMSH block is SRC), or @<base64 of deflated SRC>
#   groups  = stop after that many vertex groups, or index batches if negative (result ffffffff); 0 = run to the end. A changed selector shifts the rest
#             of the stream, so most selector cases are compared right after the changed group.
#   patches = offset:hexbytes[,offset:hexbytes...] applied to SRC, or -
# <out.txt> gets the cases that execute something new plus a few per selector/mode/codec; --all=<file> also gets every case.
import sys, os, glob, struct, random, time, hashlib, base64, zlib, multiprocessing, collections
import zstandard
from unicorn import *
from unicorn.arm64_const import *

BASE, RET, STUB = 0x7100000000, 0x7500000000, 0x7200000000
ARENAS = 0x7400000000, 0x26b37d0000   # every case runs at both
WORK_SIZE, STACK_SIZE, PAGE = 0x280000, 0x10000, 0x10000
MAX_MICROSECONDS = 3_000_000
X = [getattr(sys.modules[__name__], 'UC_ARM64_REG_X%d' % i) for i in range(31)]
V = [getattr(sys.modules[__name__], 'UC_ARM64_REG_Q%d' % i) for i in range(32)]
up = lambda v, a: (v + a - 1) & -a

def fmsh_of(path):
    d = open(path, 'rb').read()
    o = zstandard.ZstdDecompressor().decompressobj()
    b = o.decompress(b'\x28\xb5\x2f\xfd' + d[12:])
    if not (b[0xee] >> 3) & 1: return None
    return d[(len(d) - len(o.unused_data) + 3) & ~3:]

def layout(src):
    """OUT, SRC, WORK, STACK sizes; also computed by the C# side from the same (unpatched) bytes."""
    s0, s1 = struct.unpack_from('<II', src, 0x10)
    out = up(s0 + s1 + 0x200, PAGE); srcsz = up(len(src) + 64, PAGE)
    return out, srcsz

def extent(src):
    """End of buffer 1 (or of buffer 0). The exe's zstd copies in 8/16-byte steps and may leave junk just past it."""
    s0, s1 = struct.unpack_from('<II', src, 0x10); a1 = src[0x19]
    return max(s0, ((s0 + a1 - 1) & -a1) + s1)

class Exe:
    def __init__(s, prefix):
        import json
        sys.argv = ['lift.py', prefix + '.bin', os.devnull]
        import lift
        lift.ROOTS[:] = [0x7100da3958]      # nn::mc::Decompress only; mcframes.py covers the zstd frame around it
        s.lift = lift; s.done = lift.discover_all()
        s.valid = set(); s.ends = {}; s.regs = {}
        for f, (ins, calls, jts, tails) in s.done.items():
            s.valid |= ins
            for a, t in jts.items(): s.ends[a] = set(t)
        for a, (t, tg) in lift.BLR_SITES.items(): s.ends[a] = set(tg)
        img = lift.img
        u = s.u = Uc(UC_ARCH_ARM64, UC_MODE_ARM)
        u.mem_map(BASE, up(len(img), 0x1000)); u.mem_write(BASE, img)
        u.mem_map(STUB, 0x10000); u.mem_write(STUB, b'\xc0\x03\x5f\xd6' * 0x4000); u.mem_map(RET, 0x1000)
        s.names = {}
        for i, (n, offs) in enumerate(sorted(json.load(open(prefix + '.imports.json')).items())):
            s.names[STUB + i * 4] = n
            for o in offs: u.mem_write(BASE + o, struct.pack('<Q', STUB + i * 4))
        u.reg_write(UC_ARM64_REG_CPACR_EL1, 0x300000)
        u.hook_add(UC_HOOK_CODE, s.stub, begin=STUB, end=STUB + 0xffff)
        u.hook_add(UC_HOOK_EDGE_GENERATED, s.block)
        for a in s.ends: u.hook_add(UC_HOOK_CODE, s.indirect, begin=a, end=a)
        # the image is only mapped for code and tables; nothing may read outside the pages lift.py embeds
        s.ro = None; s.mapped = None; s.bad = None
        s.lift_pages()
        u.hook_add(UC_HOOK_MEM_READ | UC_HOOK_MEM_WRITE, s.image_access, begin=BASE, end=BASE + len(img))
        u.hook_add(UC_HOOK_CODE, s.at_stop, begin=s.lift.STOP_POINT, end=s.lift.STOP_POINT)
        u.hook_add(UC_HOOK_CODE, s.at_index_stop, begin=s.lift.INDEX_STOP, end=s.lift.INDEX_STOP)
        for a in (0x7100091614, 0x7100091ab8, 0x7100091f54): u.hook_add(UC_HOOK_CODE, s.at_refs, begin=a, end=a)
        for a in (0x7100084120, 0x7100084f2c): u.hook_add(UC_HOOK_CODE, s.at_triangles, begin=a, end=a)
        u.hook_add(UC_HOOK_CODE, s.at_chunk, begin=0x71000856a0, end=0x71000856a0)
        u.hook_add(UC_HOOK_CODE, s.at_streams, begin=0x7100083b10, end=0x7100083b10)
        u.hook_add(UC_HOOK_CODE, s.at_attribute, begin=0x7100083588, end=0x7100083588)
        for a, fn in ((0x7100083ae4, s.at_selector), (0x7100083d64, s.at_mode0), (0x7100083ff8, s.at_mode)):
            u.hook_add(UC_HOOK_CODE, fn, begin=a, end=a)
    def lift_pages(s):
        L = s.lift; pages = set()
        for ins, *_ in s.done.values():
            for a in ins:
                x = L.ins_at(a)
                if x.mnemonic == 'adrp': pages.add(x.operands[1].imm)
        for g in L.DATA_PTRS: pages.add(L.q(g) & ~0xfff)
        s.ro = {p + d for p in pages for d in (0, 0x1000)}
    def stop(s, why): s.bad = s.bad or why; s.u.emu_stop()
    def image_access(s, u, kind, addr, size, value, ud):
        if kind == UC_MEM_WRITE: s.stop('image write %x' % addr)
        elif (addr & ~0xfff) in s.ro or addr & ~7 == 0x71007bfc00 or 0x7104615000 <= addr < 0x7104617000: pass   # tables; literal; PLT GOT
        else: s.stop('unembedded read %x' % addr)
    def block(s, u, tb, prev, ud):
        # called when a block is translated, just before it first runs (run() flushes the translations)
        addr = tb.pc
        if not BASE <= addr < STUB or 0x7102b17000 <= addr < 0x7102b1a000: return     # stubs, PLT
        if addr == 0x7100097980: s.stop('nn::mc::Error')
        elif addr not in s.valid: s.stop('exec %x' % addr)
        else: s.cov.add((addr, tb.size))
    def indirect(s, u, a, size, ud):
        # br / blr: the target must be one the table really has
        if u.reg_read(s.lift_reg(a)) not in s.ends[a]: s.stop('table overrun at %x' % a)
    def lift_reg(s, a):
        r = s.regs.get(a)
        if r is None:
            n = s.lift.gidx(s.lift.ins_at(a).reg_name(s.lift.ins_at(a).operands[0].reg)); r = s.regs[a] = X[int(n[1:])]
        return r
    def stub(s, u, addr, size, ud):
        n = s.names.get(addr, '?')
        x0, x1, x2 = [u.reg_read(r) for r in X[:3]]
        try:
            if n in ('memcpy', 'memmove'):
                if x2: u.mem_write(x0, bytes(u.mem_read(x1, x2)))
            elif n == 'memset':
                if x2 > 0x10000000: raise UcError(UC_ERR_WRITE_UNMAPPED)
                if x2: u.mem_write(x0, bytes([x1 & 0xff]) * x2)
            elif 'ReferSymbol' in n: pass
            else: s.stop('import ' + n)
        except (UcError, MemoryError, OverflowError): s.stop('bad ' + n)
    # ---- where the interesting fields are read from, as (byte offset, bit) positions in SRC
    def at_selector(s, u, a, size, ud):
        x9, x11, x8, x22, x19 = [u.reg_read(X[i]) for i in (9, 11, 8, 22, 19)]
        bits = x8 & 0xffffffff
        # the stream runs downwards: `bits` unread bits are buffered above bit address (p + 8) * 8, and 7 were just taken
        g = struct.unpack('<i', u.mem_read(x19 + 0x218, 4))[0]
        desc = struct.unpack('<I', u.mem_read(x19 + 0x240 + 4 * g, 4))[0]
        # the two optional per-block arrays: vertex references for prediction, and exact repeats
        arrays = tuple(p != 0 for p in struct.unpack('<QQ', u.mem_read(x19 + 0x220, 16)))
        s.sel.append(((x9 - s.src + 8) * 8 + bits + 7, x22, desc, s.groups, arrays))
        s.selused.add(x22); s.cursor = struct.unpack('<Q', u.mem_read(u.reg_read(X[20]) + 0x48, 8))[0] - s.src
    def at_stop(s, u, a, size, ud):
        s.groups += 1
        if s.groups == s.limit: s.stopped = True; u.emu_stop()
    def at_index_stop(s, u, a, size, ud):
        s.batches += 1
        if s.batches == -s.limit: s.stopped = True; u.emu_stop()
    def at_chunk(s, u, a, size, ud):
        # the index decoder's streams come in 128 KiB chunks: 1 bit (1 = raw), LEB128 length, data
        x8, x20, x27, x29 = [u.reg_read(X[i]) for i in (8, 20, 27, 29)]
        s.idx.append(((x20 - s.src + 8) * 8 + (x29 & 0xffffffff) + 1, x8 - s.src, x27 - s.src, u.reg_read(X[1]) - s.src, u.reg_read(X[4]) & 0xffffffff))
    def at_triangles(s, u, a, size, ud):
        # index modes 2 and 3: one byte per corner; the first stack argument points at the byte cursor
        c = struct.unpack('<Q', u.mem_read(u.reg_read(UC_ARM64_REG_SP), 8))[0]
        s.tris.append((struct.unpack('<Q', u.mem_read(c, 8))[0] - s.src, u.reg_read(X[2]) & 0xffffffff))
    def at_refs(s, u, a, size, ud):
        # selectors 100-102 rebuild an attribute from two others, named by two bytes; w8 holds the first, x9 points at them
        p, x0 = u.reg_read(X[9]), u.reg_read(X[0]); g = struct.unpack('<i', u.mem_read(x0, 4))[0]
        s.refs = (p - s.src, g)
        if max(u.mem_read(p, 2)) > g: s.stop('attribute index out of range')
    def at_streams(s, u, a, size, ud):
        # the selector's first function has just read its LEB128 stream lengths and returned w0 streams as
        # (log2 of the component size, components, elements); each non-empty one takes 2 mode bits next (3 = raw bytes)
        n = u.reg_read(X[0]) & 0xffffffff; sp = u.reg_read(UC_ARM64_REG_SP)
        if n > 16: return
        t = struct.unpack('<%dI' % (3 * n), u.mem_read(sp + 0x88, 12 * n)); g = struct.unpack('<i', u.mem_read(u.reg_read(X[19]) + 0x218, 4))[0]
        cur = struct.unpack('<Q', u.mem_read(u.reg_read(X[20]) + 0x48, 8))[0] - s.src
        s.plan[s.groups] = (s.cursor, cur, [t[k:k + 3] for k in range(0, 3 * n, 3) if t[k + 2]], g)
    def at_attribute(s, u, a, size, ud):
        # 11 bits per vertex attribute: 2 = log2 of the component size, 5 = bits - 1, 2 = components - 1, 2 = layout flags
        s.attrs.append((u.reg_read(X[9]) - s.src + 8) * 8 + (u.reg_read(X[12]) & 0xffffffff))
    def at_mode0(s, u, a, size, ud): s.mode.append((u.reg_read(X[14]) - 1 - s.src, s.batches))
    def at_mode(s, u, a, size, ud): s.mode.append((u.reg_read(X[10]) - 1 - s.src, s.batches))

    def run(s, src0, patches, limit=0):
        r = s.run_at(ARENAS[1], src0, patches, limit)
        if r is None: return None
        q = s.run_at(ARENAS[0], src0, patches, limit)
        if q is not None and q != r: s.bad = 'address dependent'; return None
        return q
    def run_at(s, ARENA, src0, patches, limit, timeout=MAX_MICROSECONDS):
        out, srcsz = layout(src0); u = s.u
        total = out + srcsz + WORK_SIZE + STACK_SIZE
        if s.mapped != (ARENA, total):
            if s.mapped: u.mem_unmap(*s.mapped)
            u.mem_map(ARENA, total); s.mapped = (ARENA, total)
        src = bytearray(src0)
        for o, b in patches: src[o:o + len(b)] = b
        u.mem_write(ARENA, bytes(out) + bytes(src) + bytes(srcsz - len(src)) + bytes(WORK_SIZE + STACK_SIZE))
        for r in X: u.reg_write(r, 0)
        for r in V: u.reg_write(r, 0)
        u.reg_write(UC_ARM64_REG_FPCR, 0); u.reg_write(UC_ARM64_REG_NZCV, 0)
        s.src = ARENA + out; s.cov = set(); s.bad = None; s.sel = []; s.mode = []; s.selused = set()
        s.groups = s.batches = 0; s.refs = None; s.plan = {}; s.tris = []; s.idx = []; s.attrs = []; s.limit = limit; s.stopped = False
        s0, s1 = struct.unpack_from('<II', src, 0x10)
        for i, v in enumerate((ARENA, s0 + s1, s.src, len(src), ARENA + out + srcsz, WORK_SIZE)): u.reg_write(X[i], v)
        u.reg_write(UC_ARM64_REG_SP, ARENA + total); u.reg_write(X[30], RET)
        u.ctl_flush_tb()
        try: u.emu_start(0x7100da3958, RET, timeout=timeout)
        except UcError as e: s.bad = s.bad or 'fault: %s' % e
        if s.bad is None and not s.stopped and u.reg_read(UC_ARM64_REG_PC) != RET: s.bad = 'too long'
        if s.bad: return None
        return 0xffffffff if s.stopped else u.reg_read(X[0]) & 0xffffffff, hashlib.sha256(u.mem_read(ARENA, min(out, extent(src)))).hexdigest()

# ------------------------------------------------------------------------------------------- case generators
def set_bits(buf, pos, n, v):
    """pos = bit address one past the field's first (most significant) bit; the stream runs downwards, MSB first."""
    for k in range(n):
        b = pos - 1 - k; m = 1 << (b & 7)
        buf[b >> 3] = (buf[b >> 3] | m) if (v >> (n - 1 - k)) & 1 else (buf[b >> 3] & ~m)
def get_bits(src, pos, n):
    return sum(((src[(pos - 1 - k) >> 3] >> ((pos - 1 - k) & 7)) & 1) << (n - 1 - k) for k in range(n))
def patches_of(src, buf): return [(o, bytes([b])) for o, b in enumerate(buf) if b != src[o]]

def corner_codes(r, n):
    """0 = next new vertex, 1..64 = that many back in the history (which starts out as stack garbage), above = explicit."""
    out = bytearray(); new = r.choice([.3, .5, .8]); rare = r.choice([0, 0, .02]); known = 0
    for i in range(n):
        if known < 3 or r.random() < new: out.append(0); known += 1
        elif r.random() < rare: out.append(r.randrange(65, 256))
        else: out.append(r.randrange(1, 1 + min(known, 64)))
    return out

def build_corners(r, src, buf, limit):
    """Rewrites the index decoder's chunks as raw ones with well-formed data: corner codes, small LEB128 values elsewhere."""
    chunks = set(); done = set()
    for _ in range(10):
        EXE.run_at(ARENAS[0], src, patches_of(src, buf), limit, 100_000)
        if EXE.bad == 'too long': return
        todo = [t for t in EXE.idx if t[0] not in chunks and t[0] > 0x22 * 8]
        if todo:
            pos, at, *_ = todo[0]; chunks.add(pos); room = len(buf) - at - 2
            if at < 0x22 or room < 8: return
            n = min(3000, max(8, room * 2 // 3))        # leave some for the next chunk
            set_bits(buf, pos, 1, 1); buf[at:at + 2] = bytes([n >> 7 | 128, n & 127]); buf[at + 2:at + 2 + n] = bytes(r.randrange(4) for _ in range(n))
            continue
        # the decoder copied the chunks to its ring buffer; map each run of corner codes back to the file
        hit = [(data + cur - ring, min(3 * n, size - (cur - ring))) for cur, n in EXE.tris for _, _, data, ring, size in EXE.idx if ring <= cur < ring + size]
        hit = [h for h in hit if h[0] not in done and 0x22 <= h[0] < h[0] + h[1] <= len(buf)]
        if not hit: return
        at, n = hit[0]; done.add(at); buf[at:at + n] = corner_codes(r, n)

def usable(j, arrays):
    if 94 <= j <= 99: return all(arrays)
    return arrays[0] or not (88 <= j <= 93 or 103 <= j <= 106)

def build_group(r, src, buf, pos, g, j):
    """Gives group g selector j and well-formed input: lengths that fit, raw streams, reference indices that exist."""
    set_bits(buf, pos, 7, j)
    def look():
        EXE.run_at(ARENAS[0], src, patches_of(src, buf), g + 1); return EXE.plan.get(g)
    plan = look()
    if not plan: return
    lebs = sum(b < 128 for b in buf[plan[0]:plan[1]])
    if lebs:
        full = max((c * n for _, c, n in plan[2]), default=0) if j in (92, 93, 98, 99, 103, 104, 105, 106) else max((n for _, _, n in plan[2]), default=0)
        for i in range(lebs): buf[plan[0] + i] = r.randrange(1, 1 + max(1, min(120, r.choice([4, full // 2]))))
        plan = look()
        if not plan: return
    for i in range(len(plan[2])): set_bits(buf, pos - 7 - 2 * i, 2, 3)
    if 103 <= j <= 106 and plan[3]: set_bits(buf, pos - 7 - 2 * len(plan[2]), 5, r.randrange(plan[3]) << 1 | r.randrange(2))
    if 100 <= j <= 102:
        look(); at = EXE.refs
        if at and 0x22 <= at[0] < len(src) - 2: buf[at[0]], buf[at[0] + 1] = r.randrange(max(1, at[1])), r.randrange(max(1, at[1]))

def leb(v):
    o = bytearray()
    g = [v & 127]; v >>= 7
    while v: g.append(v & 127); v >>= 7
    return g
def leb_lo(v): g = leb(v); return bytes([x | 0x80 for x in g[:-1]] + [g[-1]])          # low group first (block sizes)
def leb_hi(v): g = leb(v)[::-1]; return bytes([x | 0x80 for x in g[:-1]] + [g[-1]])    # high group first (codec fields)

def container(codec, param, s0, s1, a0, a1, bodies, work=0x100000):
    """bodies = [(payload read by the byte cursor, tail of part A = bits read backwards)] -> FMSH stream."""
    blocks = []; nxt = (0, 0)
    for payload, bits in reversed(bodies):
        a = leb_lo(nxt[0]) + leb_lo(nxt[1]) + payload + bits; blocks.append(a); nxt = (len(a), 0)
    h = b'FMSH' + struct.pack('<IIIIIBBH', 0, work, sum(map(len, blocks)), s0, s1, a0, a1, codec | param << 2)
    return h + nxt[0].to_bytes(3, 'little') + nxt[1].to_bytes(3, 'little') + b''.join(reversed(blocks))

def pattern(r, n):
    k = r.randrange(5)
    if k == 0: return r.randbytes(n)
    if k == 1: return bytes([r.randrange(256)]) * n
    if k == 2: return b''.join(struct.pack('<H', (i * 3 + r.randrange(4)) & 0xffff) for i in range(n // 2 + 1))[:n]
    if k == 3: w = [r.randbytes(r.randrange(3, 40)) for _ in range(20)]
    else: w = [bytes(r.choice(b'abcdefgh ,.') for _ in range(r.randrange(2, 12))) for _ in range(300)]
    o = bytearray()
    while len(o) < n: o += r.choice(w)
    return bytes(o[:n])

def codec_none(r):
    s0, s1 = r.choice([0, 1, 100, 0x3ffff, 0x40000, 0x40001, 0x81234]), r.choice([0, 5, 777, 0x40000, 0x50001])
    data = pattern(r, s0), pattern(r, s1)
    parts = [d[i:i + 0x40000] for d in data for i in range(0, len(d), 0x40000)] or [b'']
    return container(0, r.randrange(0, 0x400), s0, s1, 1 << r.randrange(7), 1 << r.randrange(7), [(p, b'') for p in parts]), data

def zstd_blocks(chunks, level):
    """Compresses consecutive chunks as one zstd frame, one block per chunk; returns [(raw?, bytes)]."""
    c = zstandard.ZstdCompressor(level=level, write_checksum=False, write_content_size=False).compressobj()
    out = b''.join(c.compress(x) + c.flush(zstandard.COMPRESSOBJ_FLUSH_BLOCK) for x in chunks) + c.flush()
    p = zstandard.frame_header_size(out); res = []; k = 0
    while True:
        h = int.from_bytes(out[p:p + 3], 'little'); p += 3; t, n = h >> 1 & 3, h >> 3
        if t == 2: res.append((False, out[p:p + n]))
        elif t == 0: res.append((True, out[p:p + n]))
        else: res.append((True, bytes([out[p]]) * n)); n = 1
        p += n
        if h & 1: return [x for x in res if x[1]]

def codec_zstd(r):
    s0 = r.choice([1, 100, 5000, 0x1ffff, 0x20000, 0x40000, 0x60000]); s1 = r.choice([1, 777, 0x4001, 0x20000, 0x34567])
    d = pattern(r, s0), pattern(r, s1)
    chunks = [x[i:i + 0x20000] for x in d for i in range(0, len(x), 0x20000)]
    if s1 >= 0x4000 and r.random() < .5: d = (d[0], (d[0] * (s1 // s0 + 1))[:s1]); chunks = [x[i:i + 0x20000] for x in d for i in range(0, len(x), 0x20000)]
    blocks = zstd_blocks(chunks, r.choice([1, 3, 9, 19, 22]))
    if len(blocks) != len(chunks): return None
    # CodecZstd::Decompress stops a container block once it has consumed 0x25800 bytes
    bodies = []; pay = b''; flags = []
    for raw, b in blocks:
        if raw: pay += b; flags.append(1)
        else: pay += leb_hi(len(b)) + b; flags.append(0)
        if len(pay) >= 0x25800: bodies.append((pay, flags)); pay = b''; flags = []
    if flags: bodies.append((pay, flags))
    def bits(fl):
        # first flag = top bit of the last byte; pad so the 64-bit refills stay inside part A
        n = 0; v = bytearray(16)
        for i, f in enumerate(fl):
            if f: v[15 - i // 8] |= 0x80 >> (i % 8)
        return bytes(v)
    return container(1, r.randrange(0, 0x400), s0, s1, 1, 1, [(p, bits(f)) for p, f in bodies]), d

EXE = FILES = ALL = WANT = None
def init(prefix, files, every, want, romfs):
    global EXE, FILES, ALL, WANT, ROMFS
    ROMFS = romfs
    EXE = Exe(prefix); FILES = files; ALL = every; WANT = want

NEVER_USED = [3, 4, 5, 6, 10, 11, 12, 13, 14, 22, 24, 25, 26, 27, 28, 33, 38, 40, 41, 42, 43, 44, 45, 48, 49, 50, 51, 52, 53, 54, 55, 56,
              57, 60, 68, 70, 71, 72, 73, 74, 84, 85, 86, 87, 88, 89, 90, 91, 94, 95, 96, 97, 100, 101, 102, 109, 112]   # by the 1.2.1 romfs

def worker(args):
    seed, budget, romfs = args
    r = random.Random(seed); end = time.time() + budget
    romfs_cov = set(); found = []; drops = collections.Counter()
    while time.time() < end - budget * .8:      # plain romfs files of any size: --meshcodec already checks them, so only coverage
        src = fmsh_of(r.choice(ALL))
        if src and EXE.run_at(ARENAS[0], src, [], 0): romfs_cov |= EXE.cov
    want = list(WANT or list(range(113)) + NEVER_USED * 3); r.shuffle(want); turn = 0
    def attempt(tag, name, src, patches, limit=0):
        res = EXE.run(src, patches, limit)
        if res is None: drops[(tag if WANT else tag.split(':')[0]) + ' ' + EXE.bad.split(' at ')[0][:28]] += 1; return
        p = ','.join('%x:%s' % (o, b.hex()) for o, b in patches) or '-'
        found.append((tag, '%s %s %d %x %s' % (name, p, limit, res[0], res[1]), frozenset(EXE.cov), tuple(EXE.selused)))
    while time.time() < end:
        k = r.random()
        if k < .12:
            made = codec_none(r) if r.random() < .3 else codec_zstd(r)
            if made is None: continue
            src, data = made
            name = '@' + base64.b64encode(zlib.compress(src, 9)).decode()
            if len(name) > 60000: continue
            attempt('codec%d' % (src[0x1a] & 3), name, src, [])
            # these streams are built from known data, so the exe must give that data back
            got = [bytes(EXE.u.mem_read(o, len(x))) for o, x in ((ARENAS[0], data[0]), (up(ARENAS[0] + len(data[0]), src[0x19]), data[1]))]
            assert not EXE.bad and got == list(data), 'codec %d stream does not decode to its source data (%s)' % (src[0x1a] & 3, EXE.bad)
            if r.random() < .5 and len(src) > 0x30:
                o = r.randrange(0x22, len(src)); attempt('codec%d-corrupt' % (src[0x1a] & 3), name, src, [(o, r.randbytes(1))])
            continue
        path = r.choice(FILES); src = fmsh_of(path)
        if src is None or len(src) < 0x40: continue
        name = os.path.relpath(path, romfs).replace('\\', '/')
        if ' ' in name or EXE.run_at(ARENAS[0], src, [], 0) is None: drops['base'] += 1; continue
        romfs_cov.update(EXE.cov)
        sel, mode, attrs = list(EXE.sel), list(EXE.mode), list(EXE.attrs)
        for p, v, *_ in sel[:4]: assert get_bits(src, p, 7) == v, 'selector position'
        for _ in range(12):
            if time.time() > end: break
            k = r.random()
            if k < .75 and sel:
                j = want[turn % len(want)]; turn += 1
                fit = [x for x in sel if usable(j, x[4])]
                if not fit:
                    if r.random() < .9: continue
                    fit = sel
                comps = r.choice(sorted({x[2] & 7 for x in fit})); p, v, d, g, _ = r.choice([x for x in fit if x[2] & 7 == comps])
                limit = 0 if r.random() < .1 else g + r.choice([1, 1, 1, 2])
                buf = bytearray(src); buf[8:12] = struct.pack('<I', WORK_SIZE)
                if attrs and r.random() < .3:
                    q = r.choice(attrs)
                    if r.random() < .5: set_bits(buf, q, 2, r.randrange(4))
                    else: set_bits(buf, q - 2, 5, r.choice([1, 7, 9, 9, 15, 31]))      # 2, 8, 10, 16 or 32 bits
                set_bits(buf, p, 7, j)
                if r.random() < .7: build_group(r, src, buf, p, g, j)
                attempt('sel:%d' % j, name, src, patches_of(src, buf), limit)
            elif k < .87 and mode:
                (o, done), m = r.choice(mode), r.choice([0, 1, 2, 2, 3, 3])
                limit = 0 if r.random() < .2 else -(done + 1)     # a garbled index sends the vertex steps out of bounds, so stop before them
                buf = bytearray(src); buf[8:12] = struct.pack('<I', WORK_SIZE); buf[o] = m << 4 | r.choice([src[o] & 15, src[o] & 15, 0, 1, 2])
                if m >= 2 and r.random() < .8:
                    build_corners(r, src, buf, limit)
                attempt('mode:%d' % m, name, src, patches_of(src, buf), limit)
            elif k < .9:
                attempt('param', name, src, [(0x1a, struct.pack('<H', 2 | r.randrange(0x401) << 2))])
            else:
                attempt('corrupt', name, src, [(r.randrange(0x18, len(src)), r.randbytes(1)) for _ in range(r.choice([1, 1, 2, 4]))])
    return found, drops, romfs_cov

def replay(line):
    """Runs one written case in the exe again -> (line, same result, coverage, selectors)."""
    name, patches, groups, res, sha = line.split(' ')
    src = zlib.decompress(base64.b64decode(name[1:])) if name[0] == '@' else fmsh_of(os.path.join(ROMFS, name))
    p = [] if patches == '-' else [(int(o, 16), bytes.fromhex(b)) for o, b in (x.split(':') for x in patches.split(','))]
    q = EXE.run_at(ARENAS[0], src, p, int(groups))
    return line, q == (int(res, 16), sha), frozenset(EXE.cov), frozenset(EXE.selused)

def reduce(pool, files, outp):
    """Keeps a small set of cases that executes everything the given case files execute, two cases per selector."""
    lines = sorted({l for f in files for l in open(f).read().split('\n') if l}); done = pool.map(replay, lines, 16)
    assert all(ok for _, ok, _, _ in done), 'the exe gave a different result this time'
    left = set().union(*(c for _, _, c, _ in done)); every = set(left); sels = set().union(*(u for *_, u in done)); have = collections.Counter(); keep = []
    pick = lambda d: (keep.append(d[0]), have.update(d[3]), left.difference_update(d[2]))
    for d in sorted(done, key=lambda d: (-len(d[2]), len(d[0]))):
        if len(d[2] & left) > 20: pick(d)
    for d in sorted(done, key=lambda d: len(d[0])):
        if d[0] not in keep and (d[2] & left or any(have[u] < 2 for u in d[3])): pick(d)
    open(outp, 'w', newline='\n').write('\n'.join(sorted(keep)) + '\n')
    print('%d cases replayed, %d kept; selectors missing: %s' % (len(lines), len(keep), [i for i in range(113) if i not in sels]))
    return every

def report(seen, real):
    insns = lambda cov: {a + 4 * i for a, sz in cov for i in range(sz // 4)}
    done = insns(seen) & EXE.valid; total = EXE.valid
    print('instructions executed: %d of %d%s' % (len(done), len(total), ' (%d by a sample of the plain romfs files)' % len(insns(real) & total) if real else ''))
    for f, info in sorted(EXE.done.items(), key=lambda t: -len(t[1][0] - done))[:45]:
        miss = info[0] - done
        if miss: print('  %x: %d of %d not executed (first %s)' % (f, len(miss), len(info[0]), ' '.join('%x' % a for a in sorted(miss)[:4])))

if __name__ == '__main__':
    argv = [a for a in sys.argv if not a.startswith('--')]; all_path = next((a[6:] for a in sys.argv if a.startswith('--all=')), None)
    want = [int(x) for a in sys.argv if a.startswith('--want=') for x in a[7:].split(',')]   # only these selectors
    prefix, romfs, outp = argv[1:4]; budget = float(argv[4]) if len(argv) > 4 else 40; seed = int(argv[5]) if len(argv) > 5 else 1
    every = sorted(glob.glob(os.path.join(romfs, 'Model', '*.bfres.mc'))); files = [f for f in every if os.path.getsize(f) < 12000]
    n = max(1, (os.cpu_count() or 2) * 3 // 4)
    with multiprocessing.Pool(n, init, (prefix, files, every, want, romfs)) as pool:
        old = next((a[9:].split(',') for a in sys.argv if a.startswith('--reduce=')), None)
        if old:
            seen = reduce(pool, old, outp); init(prefix, files, every, want, romfs); report(seen, None); sys.exit()
        parts = pool.map(worker, [(seed * 1000 + i, budget, romfs) for i in range(n)], 1)
    init(prefix, files, every, want, romfs)
    drops = collections.Counter(); tags = collections.Counter(); seen = set(); lines = []; every_line = set(); sels = collections.Counter(); cases = 0
    real = set().union(*(c for _, _, c in parts)); seen |= real
    for found, d, _ in parts:
        drops += d
        for tag, line, cov, used in found:
            cases += 1; new = not cov <= seen; seen |= cov
            for v in used: sels[v] += 1
            every_line.add(line)
            if new or tags[tag] < 6: lines.append(line)
            tags[tag] += 1
    lines = sorted(set(lines)); open(outp, 'w', newline='\n').write('\n'.join(lines) + '\n')
    if all_path: open(all_path, 'w', newline='\n').write('\n'.join(sorted(every_line)) + '\n')
    print('%d comparable cases, %d written; %d dropped' % (cases, len(lines), sum(drops.values())))
    print('tags', dict(sorted((t, c) for t, c in tags.items() if ':' not in t)), 'modes', {t: c for t, c in tags.items() if t.startswith('mode')})
    print('selectors executed: %d of 113; missing %s' % (len([s for s in sels if s < 113]), [s for s in range(113) if s not in sels]))
    print('drops', drops.most_common(60 if want else 14))
    report(seen, real)
