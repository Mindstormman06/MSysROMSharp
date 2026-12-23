# AArch64 -> C# lifter for the .mc package decoder and the .zs decoder of TotK 1.2.1 main.
# Roots: two stretches of ares::ParallelMcDecompressor::tryDecompFromDevice (0x7100da3054), which inlines the MCPK header
# check, the zstd setup and the frame loop, and nn::mc::Decompress (0x7100da3958). Everything they can reach is lifted:
# ZSTD_decompressContinue and the rest of the exe's zstd decoder, StackAllocator, and all three nn::mc codecs (CodecNone,
# CodecZstd, MeshCodec) with every selector.
# For .zs: two stretches of sead::ParallelZstdDecompressor::tryDecompFromDevice (0x7100a6863c), which bring in the one-shot
# decoder, the chunk-by-chunk one its thread runs, and the frame header readers; sead::ZstdResource's dictionary setup; and
# addZsDic with its tree. A .zs file and an .mc file share ZSTD_decompressContinue and the block decoder below it.
# Every lifted function becomes `void F_<addr>(ulong* R)`; R is the register file:
#   R[0..30] = x0..x30, R[31] = sp, R[32+2n], R[33+2n] = v<n> low/high 64 bits, R[96] = NZCV (bit 3..0).
# Usage: python lift.py <main_reloc.bin> <out.cs>   (main_reloc.bin from nso2bin.py)
# Each instruction becomes one C# statement with the address and disassembly in a trailing comment;
# calls that leave the exe (sdk imports) go to the SHIMS below. Anything the lifter does not understand raises, so a
# successful run means every reachable instruction was translated.
import re, struct, sys, collections, capstone
from capstone.arm64 import *

BASE = 0x7100000000
img = open(sys.argv[1], 'rb').read()
md = capstone.Cs(capstone.CS_ARCH_ARM64, capstone.CS_MODE_ARM); md.detail = True
_c = {}
def ins_at(a):
    if a not in _c:
        l = list(md.disasm(img[a - BASE:a - BASE + 4], a)); _c[a] = l[0] if l else None
    return _c[a]
def q(a): return struct.unpack_from('<Q', img, a - BASE)[0]

# ---------------------------------------------------------------- roots / shims
ROOTS = [0x7100da31c4,   # in tryDecompFromDevice: MCPK header check and size
         0x7100da33a4,   # in tryDecompFromDevice: from the work slot being taken to it being given back
         0x7100da3958,   # nn::mc::Decompress(dst, dstSize, fmsh, fmshSize, work, workSize)
         0x7100a686f8,   # in ParallelZstdDecompressor::tryDecompFromDevice: first read, size, dictionary, limits
         0x7100a6889c,   # in the same: decoding, once the output buffer exists
         0x71024a0220,   # in sead::ZstdResource's create: filling in the ZSTD_DDict it has just allocated
         0x7101126c84,   # ParallelZstdDecompressor::addZsDic(this, ZSTD_DDict*)
         0x7100880e70,   # the size ares::System::readDecompressedSize gets from a file's first 0x20 bytes
         0x7100880584,   # sead::GetSzsDecompressedSize
         0x7100f8c320,   # game::cave::DecompressMeshCodec(streams and work, data, size)
         0x710225bb44]   # in ParallelSZSDecompressor::tryDecompFromDevice: everything once the file is open and the work buffer known
# Those marked "in" are not whole functions: they start in the middle, on the registers and stack slots McMachine sets up, and
# end where the exe goes on to allocate or to release its locks. Address -> ExitCode.
EXITS = {0x7100da3210: 0, 0x7100da3654: 1, 0x7100da37a8: 1,                          # header accepted / rejected
         0x7100da3698: 0, 0x7100da3590: 2, 0x7100da37b0: 3, 0x7100da38a8: 4,         # done / nn::mc error / zstd error / bad DCtx
         0x7100a68800: 0, 0x7100a68b04: 1, 0x7100a688f8: 2, 0x7100a68ba4: 2,         # .zs accepted / refused / no work buffer
         0x7100a688d0: 0, 0x7100a68ab8: 1,                                           # .zs decoded / failed
         0x71024a02b4: 0,                                                            # dictionary done (possibly refused)
         0x710225bc5c: 0, 0x710225bd84: 1, 0x710225bb6c: 2,                          # .szs decoded / wants its output buffer / shorter than 16 bytes
         0x710225bdf8: 3, 0x710225bde8: 4, 0x710225be0c: 4}                          # refused by the one-shot decoder / by the chunked one
# blr through a sead vtable, always the same target here: Thread::sendMessage on the decompressor's own thread. The caller
# hands over a whole chunk and the thread's body does nothing but this call, so making it directly gives the same result.
BLR_DIRECT = {0x7100a68a18: 0x7100a15220, 0x7100a68a98: 0x7100a15220,
              0x710225bd0c: 0x710225bf34, 0x710225bdd4: 0x710225bf34}
# Checks the exe does not make (it would read or write out of bounds), and two values the library reports.
INJECT = {
    0x7100a687c0: 'if (x9 == 0) throw new ResourceLoadException($"zstd frame wants dictionary id 0x{(uint)x8:X8}, which is not registered (the exe reads through a null pointer here)");',
    0x7100da34c0: 'if (x27 > x22) throw new ResourceLoadException("MCPK zstd frame runs past the end of the file");',
    0x7100da34f8: 'OnResource((byte*)x19, (long)(x25 - x19), (byte*)x23);',
    0x7100da3520: 'if ((long)x23 < 0x22) throw new ResourceLoadException("MCPK has no FMSH block although the BFRES asks for one (ResFile +0xEE bit 3)");',
    # decodeSZSNxAsm64_ checks nothing. If it writes too much the exe aborts afterwards.
    0x710225b7ec: 'SzsInput((byte*)x1, 1);', 0x710225b7fc: 'SzsInput((byte*)x1, 2);', 0x710225b81c: 'SzsInput((byte*)x1, 1);',
    0x710225b844: 'SzsInput((byte*)x1, 1); SzsRoom(1, (uint)x2);',
    0x710225b824: 'SzsRoom((uint)x7, (uint)x2); SzsBack((byte*)x0, (uint)x3);',
    0x710225b510: 'SzsBack((byte*)x8, (uint)x11);', 0x710225b5ac: 'SzsBack((byte*)x8, (uint)x11);',   # the chunked decoder checks the rest
    0x7100da3584: 'OnMesh((byte*)x25, (byte*)x27, (byte*)x0, (byte*)x2, (long)x3, (uint)x28);',
}
# T1 (stream layout) and T2 (reconstruct) are indexed by a 7-bit selector read from the stream (0x7100083ad8), without a
# range check. Each holds 113 entries: T2 starts right after T1, and the predictor table 0x71041db150 right after T2, so a
# selector >= 113 (corrupt stream) makes the exe call a function of the wrong kind; the port throws there.
SELECTOR_TABLES = {0x71041daa40: 113, 0x71041dadc8: 113}
# Pointers to data (not code) that lifted code loads from the exe image; they are rebased to the embedded copy at startup.
DATA_PTRS = {0x71046185f8}   # GOT -> CodecNone vtable 0x71041db1f0
UNUSED_PTRS = {0x7104639020}   # GOT -> sead::FileHandle's vtable: loaded for closing the file, after the exits
BLR_SITES = {}   # blr address -> (table address, targets)
# blr sites whose table is not a plain `ldr [table, idx, lsl #3]`: address -> (dispatcher id, slots holding the targets).
_IDX = (0x71046185c8, [0x71046185c8, 0x71046185d0, 0x71046185d8])   # index-mode workers (GOT slots)
_QUAT = (0x71046185e0, [0x71046185e0, 0x71046185e8, 0x71046185f0])  # quaternion readers by component format (GOT slots)
_VT = (0x71041db1f0, 0x71041db238, 0x71041daa18)                    # vtables: CodecNone (+0x10 is slot 0), CodecZstd, MeshCodec
BLR_OVERRIDE = {0x7100083f48: _IDX, 0x71000840d4: _IDX}
for _a in (0x7100091788, 0x71000917a4, 0x7100091c34, 0x7100091c50, 0x71000920cc, 0x71000920e8): BLR_OVERRIDE[_a] = _QUAT
BLR_OVERRIDE[0x710008309c] = (0x10, [_VT[0] + 0x20, _VT[1] + 0x10, _VT[2] + 0x10])   # codec->Initialize
BLR_OVERRIDE[0x71010cb250] = (0x18, [_VT[0] + 0x28, _VT[1] + 0x18, _VT[2] + 0x18])   # codec->Decompress
def blr_table(a, reg):
    if a in BLR_OVERRIDE:
        t, slots = BLR_OVERRIDE[a]; return t, [q(x) for x in slots]
    """Find `ldr reg, [tbl, idx, lsl #3]` before the blr and the adrp/add that built tbl."""
    k = a - 4
    while k > a - 4 * 120:
        x = ins_at(k)
        if x.mnemonic == 'ldr' and x.operands[0].reg == reg and x.operands[1].type == ARM64_OP_MEM and x.operands[1].mem.index:
            treg = x.operands[1].mem.base; val = None
            j = k - 4
            while j > k - 4 * 60:
                y = ins_at(j)
                if y.mnemonic == 'add' and y.operands[0].reg == treg and y.operands[2].type == ARM64_OP_IMM and val is None:
                    lo = y.operands[2].imm; preg = y.operands[1].reg
                    i2 = j - 4
                    while i2 > j - 4 * 60:
                        z = ins_at(i2)
                        if z.mnemonic == 'adrp' and z.operands[0].reg == preg: val = z.operands[1].imm + lo; break
                        i2 -= 4
                    break
                j -= 4
            if val is None: break
            tg = []
            if val in SELECTOR_TABLES:
                return val, [q(val + 8 * i) for i in range(SELECTOR_TABLES[val])]
            for i in range(128):
                t = q(val + 8 * i)
                if t == 0: break
                tg.append(t)
            return val, tg
        k -= 4
    raise Exception('blr table not found at %x' % a)
SHIMS = {
    0x7102b17290: 'Buffer.MemoryCopy((void*)x1, (void*)x0, x2, x2);',                  # memcpy (PLT)
    0x7102b172f0: 'Buffer.MemoryCopy((void*)x1, (void*)x0, x2, x2);',                  # memmove (PLT)
    0x7102b17250: 'NativeMemory.Fill((void*)x0, (nuint)x2, (byte)x1);',                # memset (PLT)
    0x7102b17380: '',                                                                  # nn::util::ReferSymbol (PLT): sdk no-op
    0x710075ceb4: '',                                                                  # nn::g3d ResFile::ResCast: returns its argument (see McMachine)
    0x7100a68c80: 'x0 = ReadChunk((uint*)x1, (byte*)x2, (uint)x3);',                   # sead::FileHandle::tryRead(this, &read, buffer, size)
    0x7100e7c404: 'x0 = (uint)_size;',                                                 # sead::FileHandle::getFileSize
    0x7102b18480: 'throw new ResourceLoadException("the exe aborts here");',             # nn::diag::detail::AbortImpl (PLT)
    0x710121b030: '',                                                                  # ZSTD_freeDDict: McDictionary owns the memory
    0x7102b17b50: '', 0x7102b18330: '', 0x7102b17c50: '',                              # nn::os light events between the reader and the decoder thread
    0x7102b18470: 'x0 = *(uint*)(x0 + 0x1c);',                                         # nn::util::BinaryFileHeader::GetFileSize (PLT)
    0x7100097980: 'throw new ResourceLoadException("nn::mc::Error: work memory exhausted (the exe calls exit(0) here)");',  # nn::mc::Error(file, line) -> exit(0)
}
SHIM_USES = {0x7100e7c404: 'x0', 0x7102b18480: '', 0x7102b17290: 'x0 x1 x2', 0x7102b172f0: 'x0 x1 x2', 0x7102b17250: 'x0 x1 x2', 0x7102b17380: '', 0x710075ceb4: 'x0', 0x7102b18470: 'x0', 0x7100097980: '',
             0x7100a68c80: 'x0 x1 x2 x3', 0x710121b030: '', 0x7102b17b50: '', 0x7102b18330: '', 0x7102b17c50: ''}
NORETURN = {0x7100097980, 0x7102b18480}
BOUND_OVERRIDE = {0x710009553c: 15,   # 16-byte table 0x7103806f58 (meshopt_kCodeAuxEncodingTable follows at 0x7103806f68)
                  0x71000832f0: 5}    # MeshCodec state 0..5 (u16 table 0x7103806ef4)
# `(desc & 7) - 1` = component count - 1, unchecked: twelve four-entry tables sit back to back at 0x7103806f10..0x7103806f58.
for _a in (0x7100088d70, 0x71000892c0, 0x7100089814, 0x7100089db4, 0x710008c54c, 0x710008ca90, 0x710008d020,
           0x710008e280, 0x710008e900, 0x710008ef88, 0x710008f648): BOUND_OVERRIDE[_a] = 3
# `br x19` in ZSTD_decompressSequences: x19 is a return label set by adr.
BR_TARGETS = {a: [0x71007bfa8c, 0x71007bfb88] for a in (0x71007bfb24, 0x71007bfb5c, 0x71007bfb74)}

# Test hook: after each vertex group (both T2 call paths and the raw path meet here) the machine may stop, so that
# mcfuzz.py cases can compare one group without decoding what a changed selector does to the rest of the stream.
STOP_POINT = 0x7100083c10     # a vertex attribute group is done (GroupLimit counts these when positive)
INDEX_STOP = 0x710008391c     # a batch of indices is done (counted when GroupLimit is negative)

CONDB = {'b.eq','b.ne','b.hs','b.lo','b.mi','b.pl','b.vs','b.vc','b.hi','b.ls','b.ge','b.lt','b.gt','b.le','b.cs','b.cc'}

def jumptable(a):
    if a in BR_TARGETS: return BR_TARGETS[a]
    seq = [ins_at(a - 4 * k) for k in range(40, 0, -1)]
    regs = {}; tbl = esz = base = bound = None; signed = False
    for x in seq:
        m = x.mnemonic
        if m == 'adrp': regs[x.operands[0].reg] = x.operands[1].imm
        elif m == 'add' and len(x.operands) == 3 and x.operands[2].type == ARM64_OP_IMM and x.operands[1].reg in regs:
            regs[x.operands[0].reg] = regs[x.operands[1].reg] + x.operands[2].imm
        elif m == 'add' and len(x.operands) == 3 and x.operands[2].type == ARM64_OP_REG and x.operands[2].ext in (ARM64_EXT_SXTB, ARM64_EXT_SXTH):
            signed = True
        elif m in ('ldrb', 'ldrh') and x.operands[1].type == ARM64_OP_MEM and x.operands[1].mem.base in regs:
            tbl = regs[x.operands[1].mem.base]; esz = 1 if m == 'ldrb' else 2
        elif m == 'adr': base = x.operands[1].imm
        elif m == 'cmp' and x.operands[1].type == ARM64_OP_IMM: bound = x.operands[1].imm
        elif m == 'lsr' and x.operands[2].type == ARM64_OP_IMM and x.reg_name(x.operands[0].reg)[0] == 'x' and bound is None:
            bound = (1 << (64 - x.operands[2].imm)) - 1
    if a in BOUND_OVERRIDE: bound = BOUND_OVERRIDE[a]
    if None in (tbl, base, bound): raise Exception('unresolved br at %x' % a)
    out = []
    for k in range(bound + 1):
        v = img[tbl - BASE + k] if esz == 1 else struct.unpack_from('<H', img, tbl - BASE + 2 * k)[0]
        if signed: v = v - 256 if (esz == 1 and v > 127) else (v - 65536 if (esz == 2 and v > 32767) else v)
        out.append(base + v * 4)
    return out

FUNCS = set()
def discover(entry):
    seen = set(); work = [entry]; calls = set(); jts = {}; tails = set()
    while work:
        a = work.pop()
        while a not in seen:
            x = ins_at(a)
            if x is None: raise Exception('bad insn %x' % a)
            seen.add(a); m = x.mnemonic
            if m in ('ret', 'udf') or a in EXITS: break
            if m == 'bl':
                calls.add(x.operands[0].imm)
                if x.operands[0].imm in NORETURN: break
                a += 4; continue
            if a in BLR_DIRECT: calls.add(BLR_DIRECT[a]); a += 4; continue
            if m == 'blr':
                BLR_SITES[a] = blr_table(a, x.operands[0].reg); calls.update(BLR_SITES[a][1]); a += 4; continue
            if m == 'b':
                t = x.operands[0].imm
                if t in FUNCS or t in SHIMS: tails.add(t); break
                a = t; continue
            if m in CONDB or m in ('cbz', 'cbnz', 'tbz', 'tbnz'):
                work.append(x.operands[-1].imm); a += 4; continue
            if m == 'br':
                jts[a] = jumptable(a); work += jts[a]; break
            a += 4
    return seen, calls, jts, tails

def discover_all():
    FUNCS.update(ROOTS)
    done = {}; todo = list(ROOTS)
    while todo:
        f = todo.pop()
        if f in done: continue
        r = discover(f); done[f] = r
        for t in r[1] | r[3]:
            if t in SHIMS: continue
            if t >= 0x7102b17000: raise Exception('unknown import %x from %x' % (t, f))
            if t not in done:
                if t not in FUNCS: FUNCS.add(t)
                todo.append(t)
    # a function body must not overlap another entry (would mean a missed tail call)
    return done

# ---------------------------------------------------------------- codegen helpers
RO_PAGES = set()
def rn(x, r): return x.reg_name(r)
def is_w(n): return n[0] == 'w' or n == 'wzr' or n == 'wsp'
def gidx(n):
    if n in ('sp', 'wsp'): return 'sp'
    if n == 'fp': return 'x29'
    if n == 'lr': return 'x30'
    if n in ('xzr', 'wzr'): return None
    return 'x' + n[1:]
def vidx(n):
    return int(n[1:])

USED = set()
def rd(n):  # read gp reg, typed by its name (uint for w, ulong for x)
    g = gidx(n)
    if g is None: return '0U' if is_w(n) else '0UL'
    USED.add(g)
    return '((uint)%s)' % g if is_w(n) else g
def wr(n, expr):
    g = gidx(n)
    if g is None: return '_ = %s;' % expr
    USED.add(g)
    if is_w(n): return '%s = (uint)(%s);' % (g, expr)
    return '%s = (ulong)(%s);' % (g, expr)
def vl(n): USED.add('v%dl' % vidx(n)); USED.add('v%dh' % vidx(n)); return 'v%dl' % vidx(n)
def vh(n): USED.add('v%dl' % vidx(n)); USED.add('v%dh' % vidx(n)); return 'v%dh' % vidx(n)

def shift_expr(e, st, sv, w):
    if sv == 0 or st == 0: return e
    if st == ARM64_SFT_LSL: return '(%s << %d)' % (e, sv)
    if st == ARM64_SFT_LSR: return '(%s >> %d)' % (e, sv)
    if st == ARM64_SFT_ASR: return '((%s)((%s)%s >> %d))' % ('uint' if w == 32 else 'ulong', 'int' if w == 32 else 'long', e, sv)
    if st == ARM64_SFT_ROR: return 'BitOperations.RotateRight(%s, %d)' % (e, sv)
    raise Exception('shift %d' % st)
def ext_expr(e, ext, w):
    T = 'uint' if w == 32 else 'ulong'
    return {ARM64_EXT_UXTB: '((%s)(byte)%s)', ARM64_EXT_UXTH: '((%s)(ushort)%s)', ARM64_EXT_UXTW: '((%s)(uint)%s)',
            ARM64_EXT_UXTX: '((%s)%s)', ARM64_EXT_SXTB: '((%s)(long)(sbyte)%s)', ARM64_EXT_SXTH: '((%s)(long)(short)%s)',
            ARM64_EXT_SXTW: '((%s)(long)(int)%s)', ARM64_EXT_SXTX: '((%s)%s)'}[ext] % (T, e)
def src(x, op, w):
    """value of a data-processing source operand at width w (32/64)"""
    T = 'uint' if w == 32 else 'ulong'
    if op.type == ARM64_OP_IMM:
        v = op.imm
        if op.shift.type == ARM64_SFT_LSL: v <<= op.shift.value
        v &= (1 << w) - 1
        return '0x%xU' % v if w == 32 else '0x%xUL' % v
    if op.type == ARM64_OP_REG:
        n = rn(x, op.reg); e = rd(n)
        if op.ext:
            e = ext_expr(e, op.ext, w)
            if op.shift.type: e = '(%s << %d)' % (e, op.shift.value)
            return e
        if w == 64 and is_w(n): e = '((ulong)%s)' % e
        if w == 32 and not is_w(n): e = '((uint)%s)' % e
        return shift_expr(e, op.shift.type, op.shift.value, w)
    raise Exception('src type %d at %x' % (op.type, x.address))
def width(x, op): return 32 if is_w(rn(x, op.reg)) else 64

COND = {ARM64_CC_EQ: 'z', ARM64_CC_NE: '!z', ARM64_CC_HS: 'c', ARM64_CC_LO: '!c', ARM64_CC_MI: 'n', ARM64_CC_PL: '!n',
        ARM64_CC_VS: 'v', ARM64_CC_VC: '!v', ARM64_CC_HI: '(c && !z)', ARM64_CC_LS: '(!c || z)', ARM64_CC_GE: '(n == v)',
        ARM64_CC_LT: '(n != v)', ARM64_CC_GT: '(!z && n == v)', ARM64_CC_LE: '(z || n != v)', ARM64_CC_AL: 'true'}
def cond(x): return COND[x.cc]

def flags_sub(a, b, w):
    T = 'uint' if w == 32 else 'ulong'; S = 'int' if w == 32 else 'long'; hb = w - 1
    return ('{ %s _a = %s, _b = %s, _r = unchecked(_a - _b); n = (%s)_r < 0; z = _r == 0; c = _a >= _b; v = (((_a ^ _b) & (_a ^ _r)) >> %d) != 0; _t = _r; }'
            % (T, a, b, S, hb))
def flags_add(a, b, w):
    T = 'uint' if w == 32 else 'ulong'; S = 'int' if w == 32 else 'long'; hb = w - 1
    return ('{ %s _a = %s, _b = %s, _r = unchecked(_a + _b); n = (%s)_r < 0; z = _r == 0; c = _r < _a; v = ((~(_a ^ _b) & (_a ^ _r)) >> %d) != 0; _t = _r; }'
            % (T, a, b, S, hb))
def flags_logic(r, w):
    S = 'int' if w == 32 else 'long'
    return '{ var _r = %s; n = (%s)_r < 0; z = _r == 0; c = false; v = false; _t = _r; }' % (r, S)

def mem_addr(x, op):
    """returns (pre-code, address expr, post-code) for a memory operand"""
    m = op.mem; base = rn(x, m.base); b = rd(base)
    pre = post = ''
    if m.index:
        idx = rn(x, m.index); ie = rd(idx)
        if op.ext: ie = ext_expr(ie, op.ext, 64)
        elif is_w(idx): ie = '((ulong)%s)' % ie
        if op.shift.type == ARM64_SFT_LSL and op.shift.value: ie = '(%s << %d)' % (ie, op.shift.value)
        return '', '(%s + %s)' % (b, ie), ''
    disp = m.disp
    return '', '(%s + 0x%xUL)' % (b, disp & 0xffffffffffffffff) if disp >= 0 else '(%s - 0x%xUL)' % (b, -disp), ''

LD = {'ldr': None, 'ldur': None, 'ldrb': ('byte', False), 'ldurb': ('byte', False), 'ldrh': ('ushort', False), 'ldurh': ('ushort', False),
      'ldrsb': ('sbyte', True), 'ldursb': ('sbyte', True), 'ldrsh': ('short', True), 'ldursh': ('short', True), 'ldrsw': ('int', True), 'ldursw': ('int', True)}
ST = {'str': None, 'stur': None, 'strb': 'byte', 'sturb': 'byte', 'strh': 'ushort', 'sturh': 'ushort'}
FPSZ = {'b': 'byte', 'h': 'ushort', 's': 'uint', 'd': 'ulong', 'q': 'q'}

def load_reg(x, n, addr, ty=None, sext=False):
    k = n[0]
    if n in ('fp', 'lr') or k in 'xw' or n in ('xzr', 'wzr', 'sp'):
        if ty is None: ty = 'uint' if is_w(n) else 'ulong'
        e = '*(%s*)%s' % (ty, addr)
        if sext: e = '(%s)(long)%s' % ('uint' if is_w(n) else 'ulong', e)
        return wr(n, e)
    # fp/simd register: zero the rest
    t = FPSZ[k]
    if t == 'q': return '%s = *(ulong*)%s; %s = *(ulong*)(%s + 8);' % (vl(n), addr, vh(n), addr)
    return '%s = *(%s*)%s; %s = 0;' % (vl(n), t, addr, vh(n))
def store_reg(x, n, addr, ty=None):
    k = n[0]
    if n in ('fp', 'lr') or k in 'xw' or n in ('xzr', 'wzr', 'sp'):
        if ty is None: ty = 'uint' if is_w(n) else 'ulong'
        return '*(%s*)%s = (%s)%s;' % (ty, addr, ty, rd(n))
    t = FPSZ[k]
    if t == 'q': return '*(ulong*)%s = %s; *(ulong*)(%s + 8) = %s;' % (addr, vl(n), addr, vh(n))
    return '*(%s*)%s = (%s)%s;' % (t, addr, t, vl(n))
def regsize(n):
    k = n[0]
    if n in ('fp', 'lr', 'xzr', 'sp'): return 8
    return {'w': 4, 'x': 8, 'b': 1, 'h': 2, 's': 4, 'd': 8, 'q': 16}[k]

def ldst(x):
    m = x.mnemonic; ops = x.operands
    pair = m in ('ldp', 'stp', 'ldpsw')
    memi = 2 if pair else 1
    mop = ops[memi]
    base = rn(x, mop.mem.base)
    postimm = ops[memi + 1].imm if len(ops) > memi + 1 else None
    code = []
    if x.writeback and postimm is None:
        # pre-index: base += disp first
        code.append(wr(base, '%s + 0x%xUL' % (rd(base), mop.mem.disp & 0xffffffffffffffff) if mop.mem.disp >= 0 else '%s - 0x%xUL' % (rd(base), -mop.mem.disp)))
        addr = '(%s)' % rd(base)
    elif postimm is not None:
        addr = '_ea'; code.append('_ea = %s;' % rd(base))
    else:
        _, addr, _ = mem_addr(x, mop)
        code.append('_ea = %s;' % addr); addr = '_ea'
    if pair:
        r1, r2 = rn(x, ops[0].reg), rn(x, ops[1].reg); sz = regsize(r1)
        a2 = '(%s + %d)' % (addr, sz)
        if m == 'ldp':
            code.append(load_reg(x, r1, addr)); code.append(load_reg(x, r2, a2))
        elif m == 'ldpsw':
            code.append(load_reg(x, r1, addr, 'int', True)); code.append(load_reg(x, r2, a2, 'int', True))
        else:
            code.append(store_reg(x, r1, addr)); code.append(store_reg(x, r2, a2))
    else:
        r1 = rn(x, ops[0].reg)
        if m in LD:
            spec = LD[m]
            code.append(load_reg(x, r1, addr) if spec is None else load_reg(x, r1, addr, spec[0], spec[1]))
        else:
            spec = ST[m]
            code.append(store_reg(x, r1, addr, spec))
    if postimm is not None:
        code.append(wr(base, '%s + 0x%xUL' % (rd(base), postimm & 0xffffffffffffffff) if postimm >= 0 else '%s - 0x%xUL' % (rd(base), -postimm)))
    # ordering: for loads with writeback where base == dest, arm says unpredictable; assert not used
    return ' '.join(code)

def bitmask(w): return (1 << w) - 1

FS = {'fadd': 'Add', 'fsub': 'Sub', 'fmul': 'Mul', 'fdiv': 'Div', 'fnmul': 'NMul', 'fmax': 'Max', 'fmaxnm': 'MaxNm', 'fmin': 'Min', 'fminnm': 'MinNm'}

def gen_insn(x, ctx):
    m = x.mnemonic; ops = x.operands; a = x.address
    R = lambda i: rn(x, ops[i].reg)
    if m in ('ldr','ldur','ldrb','ldurb','ldrh','ldurh','ldrsb','ldursb','ldrsh','ldursh','ldrsw','ldursw','str','stur','strb','sturb','strh','sturh','ldp','stp','ldpsw'):
        if m == 'ldr' and ops[1].type == ARM64_OP_IMM:
            if R(0)[0] != 'x': raise Exception('literal load %x' % a)
            return wr(R(0), '0x%xUL' % q(ops[1].imm))
        return ldst(x)
    if m in ('nop', 'prfm', 'prfum'): return ';'
    if m == 'mrs' and x.op_str.endswith('fpcr'): return wr(R(0), 'Fpcr')
    if m == 'msr' and x.op_str.startswith('fpcr'): return 'Fpcr = %s;' % rd(R(1))
    if m == 'extr':
        d = R(0); w = width(x, ops[0]); lsb = ops[3].imm
        if lsb == 0: return wr(d, src(x, ops[2], w))
        return wr(d, '(%s << %d) | (%s >> %d)' % (src(x, ops[1], w), w - lsb, src(x, ops[2], w), lsb))
    if m in ('add', 'sub', 'adds', 'subs'):
        d = R(0); w = width(x, ops[0])
        if d in ('sp', 'wsp') or rn(x, ops[1].reg) in ('sp', 'wsp'): w = 64 if d == 'sp' or rn(x, ops[1].reg) == 'sp' else w
        s1 = src(x, ops[1], w); s2 = src(x, ops[2], w)
        if m in ('adds', 'subs'):
            f = (flags_add if m == 'adds' else flags_sub)(s1, s2, w)
            return f + ' ' + wr(d, '_t')
        op = '+' if m == 'add' else '-'
        return wr(d, 'unchecked(%s %s %s)' % (s1, op, s2))
    if m in ('cmp', 'cmn'):
        w = width(x, ops[0]); s1 = src(x, ops[0], w); s2 = src(x, ops[1], w)
        return (flags_sub if m == 'cmp' else flags_add)(s1, s2, w)
    if m in ('neg', 'negs'):
        d = R(0); w = width(x, ops[0]); s = src(x, ops[1], w)
        if m == 'negs': return flags_sub('0U' if w == 32 else '0UL', s, w) + ' ' + wr(d, '_t')
        return wr(d, 'unchecked(%s - %s)' % ('0U' if w == 32 else '0UL', s))
    if m in ('and', 'orr', 'eor', 'bic', 'ands', 'bics', 'orn', 'eon'):
        d = R(0); w = width(x, ops[0]); s1 = src(x, ops[1], w); s2 = src(x, ops[2], w)
        e = {'and': '(%s & %s)', 'ands': '(%s & %s)', 'orr': '(%s | %s)', 'eor': '(%s ^ %s)', 'bic': '(%s & ~%s)', 'bics': '(%s & ~%s)',
             'orn': '(%s | ~%s)', 'eon': '(%s ^ ~%s)'}[m] % (s1, s2)
        if m in ('ands', 'bics'): return flags_logic(e, w) + ' ' + wr(d, '_t')
        return wr(d, e)
    if m == 'tst':
        w = width(x, ops[0]); return flags_logic('(%s & %s)' % (src(x, ops[0], w), src(x, ops[1], w)), w)
    if m == 'mvn':
        d = R(0); w = width(x, ops[0]); return wr(d, '~%s' % src(x, ops[1], w))
    if m in ('lsl', 'lsr', 'asr', 'ror'):
        d = R(0); w = width(x, ops[0]); s = src(x, ops[1], w); T = 'uint' if w == 32 else 'ulong'; S = 'int' if w == 32 else 'long'
        if ops[2].type == ARM64_OP_IMM: amt = str(ops[2].imm)
        else: amt = '(int)(%s & %d)' % (src(x, ops[2], w), w - 1)
        e = {'lsl': '(%s << %s)', 'lsr': '(%s >> %s)'}.get(m)
        if e: return wr(d, e % (s, amt))
        if m == 'asr': return wr(d, '(%s)((%s)%s >> %s)' % (T, S, s, amt))
        return wr(d, 'BitOperations.RotateRight(%s, %s)' % (s, amt))
    if m == 'mov':
        d = R(0)
        if ops[1].type == ARM64_OP_IMM:
            w = width(x, ops[0]); return wr(d, src(x, ops[1], w))
        sname = R(1)
        if d[0] in 'bhsdqv' and d not in ('sp',) and not d.startswith('w') and not d.startswith('x') and d not in ('fp', 'lr', 'xzr', 'wzr'):
            if ops[0].vas != ARM64_VAS_16B or ops[1].vas != ARM64_VAS_16B: raise Exception('vector mov %x' % a)
            return '%s = %s; %s = %s;' % (vl(d), vl(sname), vh(d), vh(sname))
        w = 64 if d == 'sp' or sname == 'sp' else width(x, ops[0])
        return wr(d, src(x, ops[1], w))
    if m == 'movk':
        d = R(0); w = width(x, ops[0]); sh = ops[1].shift.value; imm = ops[1].imm
        mask = bitmask(w) & ~(0xffff << sh)
        T = 'U' if w == 32 else 'UL'
        return wr(d, '(%s & 0x%x%s) | 0x%x%s' % (rd(d), mask, T, imm << sh, T))
    if m in ('mul', 'madd', 'msub', 'mneg'):
        d = R(0); w = width(x, ops[0]); s1 = src(x, ops[1], w); s2 = src(x, ops[2], w)
        if m == 'mul': return wr(d, 'unchecked(%s * %s)' % (s1, s2))
        if m == 'mneg': return wr(d, 'unchecked(0 - %s * %s)' % (s1, s2))
        s3 = src(x, ops[3], w)
        return wr(d, 'unchecked(%s %s %s * %s)' % (s3, '+' if m == 'madd' else '-', s1, s2))
    if m in ('smull', 'umull', 'smaddl', 'umaddl'):
        d = R(0); a1 = rd(R(1)); a2 = rd(R(2))
        if m[0] == 's': p = '(ulong)((long)(int)%s * (long)(int)%s)' % (a1, a2)
        else: p = '((ulong)%s * (ulong)%s)' % (a1, a2)
        if m.endswith('addl'): return wr(d, 'unchecked(%s + %s)' % (rd(R(3)), p))
        return wr(d, p)
    if m in ('sdiv', 'udiv'):
        d = R(0); w = width(x, ops[0]); s1 = src(x, ops[1], w); s2 = src(x, ops[2], w)
        if m == 'udiv': return wr(d, '%s == 0 ? 0 : %s / %s' % (s2, s1, s2))
        S = 'int' if w == 32 else 'long'
        return wr(d, 'A64.SDiv%d(%s, %s)' % (w, s1, s2))
    if m in ('ubfx', 'sbfx', 'ubfiz', 'sbfiz', 'bfi', 'bfxil'):
        d = R(0); w = width(x, ops[0]); s = src(x, ops[1], w); lsb = ops[2].imm; wd = ops[3].imm
        T = 'U' if w == 32 else 'UL'; TT = 'uint' if w == 32 else 'ulong'; S = 'int' if w == 32 else 'long'
        fm = bitmask(wd)
        if m == 'ubfx': return wr(d, '(%s >> %d) & 0x%x%s' % (s, lsb, fm, T))
        if m == 'sbfx': return wr(d, '(%s)((%s)(%s << %d) >> %d)' % (TT, S, s, w - lsb - wd, w - wd))
        if m == 'ubfiz': return wr(d, '(%s & 0x%x%s) << %d' % (s, fm, T, lsb))
        if m == 'sbfiz': return wr(d, '(%s)((%s)(%s << %d) >> %d)' % (TT, S, s, w - wd, w - wd - lsb))
        if m == 'bfi':
            dm = bitmask(w) & ~(fm << lsb)
            return wr(d, '(%s & 0x%x%s) | ((%s & 0x%x%s) << %d)' % (rd(d), dm, T, s, fm, T, lsb))
        if m == 'bfxil':
            dm = bitmask(w) & ~fm
            return wr(d, '(%s & 0x%x%s) | ((%s >> %d) & 0x%x%s)' % (rd(d), dm, T, s, lsb, fm, T))
    if m in ('sxtw', 'sxth', 'sxtb', 'uxtb', 'uxth'):
        d = R(0); w = width(x, ops[0]); s = rd(R(1))
        e = {'sxtw': '(long)(int)%s', 'sxth': '(long)(short)%s', 'sxtb': '(long)(sbyte)%s', 'uxtb': '(byte)%s', 'uxth': '(ushort)%s'}[m] % s
        return wr(d, '(%s)%s' % ('uint' if w == 32 else 'ulong', e))
    if m == 'clz':
        d = R(0); w = width(x, ops[0]); return wr(d, 'BitOperations.LeadingZeroCount(%s)' % src(x, ops[1], w))
    if m in ('rev', 'rbit'):
        d = R(0); w = width(x, ops[0])
        if m == 'rev': return wr(d, 'BinaryPrimitives.ReverseEndianness(%s)' % src(x, ops[1], w))
        return wr(d, 'A64.Rbit%d(%s)' % (w, src(x, ops[1], w)))
    if m in ('csel', 'csinc', 'csinv', 'csneg'):
        d = R(0); w = width(x, ops[0]); s1 = src(x, ops[1], w); s2 = src(x, ops[2], w)
        alt = {'csel': '%s', 'csinc': 'unchecked(%s + 1)', 'csinv': '~%s', 'csneg': 'unchecked(0 - %s)'}[m] % s2
        return wr(d, '%s ? %s : %s' % (cond(x), s1, alt))
    if m in ('cset', 'csetm'):
        d = R(0); w = width(x, ops[0]); T = 'U' if w == 32 else 'UL'
        one = '1' + T if m == 'cset' else ('0xffffffffU' if w == 32 else '0xffffffffffffffffUL')
        return wr(d, '%s ? %s : 0%s' % (cond(x), one, T))
    if m in ('cinc', 'cinv', 'cneg'):
        d = R(0); w = width(x, ops[0]); s = src(x, ops[1], w)
        alt = {'cinc': 'unchecked(%s + 1)', 'cinv': '~%s', 'cneg': 'unchecked(0 - %s)'}[m] % s
        return wr(d, '%s ? %s : %s' % (cond(x), alt, s))
    if m in ('ccmp', 'ccmn'):
        w = width(x, ops[0]); s1 = src(x, ops[0], w); s2 = src(x, ops[1], w); nz = ops[2].imm
        f = (flags_sub if m == 'ccmp' else flags_add)(s1, s2, w)
        return 'if (%s) %s else { n = %s; z = %s; c = %s; v = %s; }' % (cond(x), f, 'true' if nz & 8 else 'false', 'true' if nz & 4 else 'false', 'true' if nz & 2 else 'false', 'true' if nz & 1 else 'false')
    if m in ('adrp', 'adr'):
        t = ops[1].imm
        if m == 'adrp':
            RO_PAGES.add(t)
            return wr(R(0), '(ulong)(Ro + Ro_%x)' % t)
        return wr(R(0), '0x%xUL' % t)   # code address (jump-table base)
    # ------------------------------------------------ FP / SIMD
    if m in FS:
        d = R(0)
        if ops[0].vas:
            vas = ops[0].vas; n = 4 if vas == ARM64_VAS_4S else 2
            return 'A64.V%s(ref %s, ref %s, %s, %s, %s, %s, %d);' % (FS[m], vl(d), vh(d), vl(R(1)), vh(R(1)), vl(R(2)), vh(R(2)), n)
        if d[0] != 's': raise Exception('fp %s %x' % (d, a))
        return '%s = Fp.%s((uint)%s, (uint)%s); %s = 0;' % (vl(d), FS[m], vl(R(1)), vl(R(2)), vh(d))
    if m in ('fsqrt', 'fneg', 'fabs', 'frinti', 'frintn', 'frintz', 'frintm', 'frintp', 'frinta'):
        d = R(0)
        if d[0] != 's' or ops[0].vas: raise Exception('fp1 %x' % a)
        fn = {'fsqrt': 'Sqrt', 'fneg': 'Neg', 'fabs': 'Abs', 'frinti': 'RintI', 'frintn': 'RintN', 'frintz': 'RintZ', 'frintm': 'RintM', 'frintp': 'RintP', 'frinta': 'RintA'}[m]
        return '%s = Fp.%s((uint)%s); %s = 0;' % (vl(d), fn, vl(R(1)), vh(d))
    if m == 'fcsel':
        d = R(0); return '%s = %s ? (uint)%s : (uint)%s; %s = 0;' % (vl(d), cond(x), vl(R(1)), vl(R(2)), vh(d))
    if m in ('fcmp', 'fcmpe'):
        s1 = '(uint)' + vl(R(0))
        s2 = '0U' if ops[1].type != ARM64_OP_REG else '(uint)' + vl(R(1))
        return '{ int _f = Fp.Cmp(%s, %s); n = (_f & 8) != 0; z = (_f & 4) != 0; c = (_f & 2) != 0; v = (_f & 1) != 0; }' % (s1, s2)
    if m == 'fcvt':
        d = R(0); s = R(1)
        if d[0] == 'h' and s[0] == 's': return '%s = Fp.CvtSH((uint)%s); %s = 0;' % (vl(d), vl(s), vh(d))
        if d[0] == 's' and s[0] == 'h': return '%s = Fp.CvtHS((ushort)%s); %s = 0;' % (vl(d), vl(s), vh(d))
        raise Exception('fcvt %x' % a)
    if m == 'fcvtl':
        d = R(0); s = R(1)
        if ops[0].vas != ARM64_VAS_4S or ops[1].vas != ARM64_VAS_4H: raise Exception('fcvtl %x' % a)
        return 'A64.Fcvtl(ref %s, ref %s, %s);' % (vl(d), vh(d), vl(s))
    if m == 'fcvtn':
        d = R(0); s = R(1)
        if ops[0].vas != ARM64_VAS_4H or ops[1].vas != ARM64_VAS_4S: raise Exception('fcvtn %x' % a)
        return 'A64.Fcvtn(ref %s, ref %s, %s, %s);' % (vl(d), vh(d), vl(s), vh(s))
    if m == 'sshll':
        d = R(0); s = R(1)
        if ops[0].vas != ARM64_VAS_4S or ops[1].vas != ARM64_VAS_4H: raise Exception('sshll %x' % a)
        return 'A64.Sshll4s(ref %s, ref %s, %s, %d);' % (vl(d), vh(d), vl(s), ops[2].imm)
    if m in ('fcvtns', 'fcvtzu', 'fcvtzs', 'fcvtnu', 'fcvtms', 'fcvtas'):
        d = R(0); s = R(1)
        fn = {'fcvtns': 'CvtNS', 'fcvtzu': 'CvtZU', 'fcvtzs': 'CvtZS', 'fcvtnu': 'CvtNU', 'fcvtms': 'CvtMS', 'fcvtas': 'CvtAS'}[m]
        if s[0] != 's': raise Exception('fcvt* src %x' % a)
        if d[0] == 's': return '%s = (uint)Fp.%s((uint)%s); %s = 0;' % (vl(d), fn, vl(s), vh(d))
        if d[0] == 'w': return wr(d, '(uint)Fp.%s((uint)%s)' % (fn, vl(s)))
        raise Exception('fcvt* dst %x' % a)
    if m in ('scvtf', 'ucvtf'):
        d = R(0); s = R(1)
        if d[0] != 's': raise Exception('cvtf %x' % a)
        if s[0] == 's': e = 'Fp.FromI32((int)(uint)%s)' % vl(s) if m == 'scvtf' else 'Fp.FromU32((uint)%s)' % vl(s)
        elif s[0] == 'w': e = 'Fp.FromI32((int)%s)' % rd(s) if m == 'scvtf' else 'Fp.FromU32(%s)' % rd(s)
        elif s[0] == 'x': e = 'Fp.FromI64((long)%s)' % rd(s) if m == 'scvtf' else 'Fp.FromU64(%s)' % rd(s)
        else: raise Exception('cvtf src %x' % a)
        return '%s = %s; %s = 0;' % (vl(d), e, vh(d))
    if m == 'fmov':
        d = R(0)
        if ops[1].type == ARM64_OP_FP:
            bits = struct.unpack('<I', struct.pack('<f', ops[1].fp))[0]
            if d[0] != 's': raise Exception('fmov imm %x' % a)
            return '%s = 0x%xU; %s = 0;' % (vl(d), bits, vh(d))
        s = R(1)
        if d[0] == 's' and s[0] == 'w': return '%s = %s; %s = 0;' % (vl(d), rd(s), vh(d))
        if d[0] == 'w' and s[0] == 's': return wr(d, '(uint)%s' % vl(s))
        if d[0] == 'd' and s[0] == 'x': return '%s = %s; %s = 0;' % (vl(d), rd(s), vh(d))
        if d[0] == 'x' and s[0] == 'd': return wr(d, vl(s))
        if d[0] == 's' and s[0] == 's': return '%s = (uint)%s; %s = 0;' % (vl(d), vl(s), vh(d))
        raise Exception('fmov %x' % a)
    if m == 'movi':
        d = R(0)
        if d[0] == 'd' and not ops[0].vas:
            imm = ops[1].imm & 0xffffffffffffffff
            return '%s = 0x%xUL; %s = 0;' % (vl(d), imm, vh(d))
        raise Exception('movi %x %s' % (a, x.op_str))
    raise Exception('unhandled %s %s at %x' % (m, x.op_str, a))

def fname(a): return 'F_%x' % a

def gen_func(f, info, out):
    insns, calls, jts, tails = info
    global USED
    USED = set()
    body = []
    labels = set()
    for a in insns:
        x = ins_at(a)
        if a in EXITS: continue
        if x.mnemonic in CONDB or x.mnemonic in ('cbz', 'cbnz', 'tbz', 'tbnz', 'b'):
            labels.add(x.operands[-1].imm)
    for tg in jts.values(): labels.update(tg)
    sins = sorted(insns)
    outlined = sins[0] != f   # compiler-outlined blocks can sit below the entry point
    if outlined: labels.add(f)
    for i, a in enumerate(sins):
        x = ins_at(a); m = x.mnemonic; ops = x.operands
        lab = ('L_%x: ' % a) if a in labels else ''
        nxt = sins[i + 1] if i + 1 < len(sins) else None
        fall = True
        if a in EXITS:
            code = 'ExitCode = %d; goto Ret;' % EXITS[a]; fall = False
        elif m == 'ret':
            code = 'goto Ret;'; fall = False
        elif m == 'udf':
            code = 'throw new ResourceLoadException("mc: undefined instruction at 0x%x (corrupt stream; the exe would abort)");' % a; fall = False
        elif m == 'b':
            t = ops[0].imm
            if t in tails:
                code = 'SYNC_OUT; %s; return;' % (('{ ' + SHIMS[t] + ' }') if t in SHIMS else '%s(R)' % fname(t))
                if t in SHIMS:
                    code = 'SYNC_OUT_SHIM %s' % t
                    for g in SHIM_USES[t].split(): USED.add(g)
            else: code = 'goto L_%x;' % t
            fall = False
        elif m in CONDB:
            code = 'if (%s) goto L_%x;' % (cond(x), ops[0].imm)
        elif m in ('cbz', 'cbnz'):
            r = rn(x, ops[0].reg); code = 'if (%s %s 0) goto L_%x;' % (rd(r), '==' if m == 'cbz' else '!=', ops[1].imm)
        elif m in ('tbz', 'tbnz'):
            r = rn(x, ops[0].reg); b = ops[1].imm
            code = 'if (((%s >> %d) & 1) %s 0) goto L_%x;' % (rd(r) if not is_w(r) else '(ulong)' + rd(r), b, '==' if m == 'tbz' else '!=', ops[2].imm)
        elif m == 'bl':
            t = ops[0].imm
            if t in SHIMS:
                for g in SHIM_USES[t].split(): USED.add(g)
                if t in NORETURN: code = SHIMS[t]; fall = False
                else: code = '{ %s } x30 = 0x%xUL;' % (SHIMS[t], a + 4)
                USED.add('x30')
            else:
                code = 'x30 = 0x%xUL; SYNC_OUT; %s(R); SYNC_IN;' % (a + 4, fname(t)); USED.add('x30')
        elif a in BLR_DIRECT:
            code = 'x30 = 0x%xUL; SYNC_OUT; %s(R); SYNC_IN;' % (a + 4, fname(BLR_DIRECT[a])); USED.add('x30')
        elif m == 'blr':
            r = rn(x, ops[0].reg)
            code = '_ea = %s; x30 = 0x%xUL; SYNC_OUT; Dispatch_%x(_ea, R); SYNC_IN;' % (rd(r), a + 4, BLR_SITES[a][0]); USED.add('x30')
        elif m == 'br':
            r = rn(x, ops[0].reg)
            cases = ' '.join('case 0x%xUL: goto L_%x;' % (t, t) for t in sorted(set(jts[a])))
            code = 'switch (%s) { %s default: throw new ResourceLoadException("mc: jump out of table at 0x%x (corrupt stream; the exe would run garbage)"); }' % (rd(r), cases, a)
            fall = False
        else:
            code = gen_insn(x, None)
        if a in INJECT:
            code = INJECT[a] + ' ' + code
            for g in re.findall(r'\bx\d+\b', INJECT[a]): USED.add(g)
        if a == STOP_POINT: code = 'if (GroupLimit > 0 && --GroupLimit == 0) throw new GroupLimitReached(); ' + code
        if a == INDEX_STOP: code = 'if (GroupLimit < 0 && ++GroupLimit == 0) throw new GroupLimitReached(); ' + code
        body.append('        %s%s // %x %s %s' % (lab, code, a, m, x.op_str))
        if fall and nxt != a + 4:
            body.append('        goto L_%x;' % (a + 4))
            if a + 4 not in insns: raise Exception('fallthrough out of function at %x' % a)
            labels.add(a + 4)
    # labels added late (fallthrough targets) need re-render: simple second pass
    regs = sorted(USED, key=lambda r: (r[0], int(''.join(c for c in r if c.isdigit()) or 0), r))
    def ridx(r):
        if r == 'sp': return 31
        if r[0] == 'x': return int(r[1:])
        n = int(r[1:-1]); return 32 + 2 * n + (0 if r[-1] == 'l' else 1)
    sync_out = ' '.join('R[%d] = %s;' % (ridx(r), r) for r in regs) + ' R[96] = A64.PackNzcv(n, z, c, v);'
    sync_in = ' '.join('%s = R[%d];' % (r, ridx(r)) for r in regs) + ' A64.UnpackNzcv(R[96], out n, out z, out c, out v);'
    out.append('    /// <summary>Lifted from 0x%x (%d instructions).</summary>' % (f, len(insns)))
    out.append('    private void %s(ulong* R)' % fname(f))
    out.append('    {')
    if regs: out.append('        ulong %s;' % ', '.join(regs))
    out.append('        bool n, z, c, v; ulong _ea; ulong _t;')
    out.append('        ' + sync_in)
    out.append('        _ea = 0; _t = 0;')
    if outlined: out.append('        goto L_%x; // entry' % f)
    for line in body:
        line = line.replace('SYNC_OUT;', sync_out).replace('SYNC_IN;', sync_in)
        if 'SYNC_OUT_SHIM' in line:
            t = int(line.split('SYNC_OUT_SHIM ')[1].split()[0])
            line = line.replace('SYNC_OUT_SHIM %d' % t, '{ %s } %s return;' % (SHIMS[t], sync_out))
        lab = None
        # attach late fallthrough labels
        addr = line.split('// ')[-1].split()[0]
        a = int(addr, 16)
        if a in labels and ('L_%x:' % a) not in line:
            line = line.replace('        ', '        L_%x: ' % a, 1)
        out.append(line)
    out.append('    Ret:')
    out.append('        ' + sync_out)
    out.append('    }')
    out.append('')

def check_ptr_loads(done):
    """`adrp x; ldr x', [x, #off]`: the loaded word must be a lifted function, a DATA_PTRS entry, or not an image address."""
    for f, info in done.items():
        for a in info[0]:
            x = ins_at(a)
            if x.mnemonic != 'adrp': continue
            for k in range(1, 12):
                y = ins_at(a + 4 * k)
                if y is None or a + 4 * k not in info[0]: break
                if y.mnemonic == 'ldr' and rn(y, y.operands[0].reg)[0] == 'x' and y.operands[1].type == ARM64_OP_MEM and y.operands[1].mem.base == x.operands[0].reg and not y.operands[1].mem.index:
                    g = x.operands[1].imm + y.operands[1].mem.disp; t = q(g)
                    if BASE <= t < BASE + len(img) and t not in done and g not in DATA_PTRS | UNUSED_PTRS: raise Exception('pointer load %x -> %x at %x' % (g, t, y.address))
                if y.operands and y.operands[0].type == ARM64_OP_REG and y.operands[0].reg == x.operands[0].reg and y.mnemonic[:2] != 'st': break

def main():
    done = discover_all()
    check_ptr_loads(done)
    out = []
    for f in sorted(done):
        gen_func(f, done[f], out)
    hdr = ['// <auto-generated>',
           '// Mechanically lifted from the AArch64 code of TotK 1.2.1 main (the .mc and .zs decoders: see ROOTS) by tools/McLift/lift.py.',
           '// Do not edit by hand: regenerate from the exe instead.',
           '// </auto-generated>',
           '#pragma warning disable CS0162, CS0164, CS0219, CS0168, CS1717',
           'using System.Buffers.Binary;', 'using System.Numerics;', 'using System.Runtime.InteropServices;', '',
           'namespace MSysROMSharp.Compression.MeshCodec;', '',
           'internal sealed unsafe partial class McMachine', '{']
    # rodata
    pages = sorted(RO_PAGES)
    windows = []
    for p in pages:
        windows.append(p)
    blob = bytearray(); offs = {}
    for p in windows:
        offs[p] = len(blob); blob += img[p - BASE:p - BASE + 0x2000]
    # data pointers inside the embedded pages: rebase to the embedded copy
    rel = []
    for g in sorted(DATA_PTRS):
        t = q(g); tp = t & ~0xfff
        if tp not in offs: offs[tp] = len(blob); blob += img[tp - BASE:tp - BASE + 0x2000]; windows.append(tp)
        for p in list(offs):
            if p <= g < p + 0x2000: rel.append((offs[p] + g - p, offs[tp] + t - tp))
    ro = ['    /// <summary>Copies of the exe pages the lifted code addresses with adrp (each page and the one after it).</summary>',
          '    private static readonly byte* Ro = A64.Pin(RoData, RoRelocs);',
          '    /// <summary>{offset of a data pointer in <see cref="RoData"/>, offset it points to}.</summary>',
          '    private static ReadOnlySpan<int> RoRelocs => [' + ', '.join('0x%x, 0x%x' % r for r in rel) + '];']
    for p in windows: ro.append('    private const ulong Ro_%x = 0x%x; // 0x%x' % (p, offs[p], p))
    ro.append('    private static ReadOnlySpan<byte> RoData => [' + ', '.join('0x%02x' % b for b in blob) + '];')
    disp = []
    for tbl in sorted(set(v[0] for v in BLR_SITES.values())):
        tg = [v[1] for v in BLR_SITES.values() if v[0] == tbl][0]
        disp += ['    /// <summary>blr through the function table at 0x%x (%d non-null entries, read from the exe).</summary>' % (tbl, len(tg)),
                 '    private void Dispatch_%x(ulong target, ulong* R)' % tbl, '    {', '        switch (target)', '        {']
        for t in sorted(set(tg)): disp.append('            case 0x%xUL: %s(R); return;' % (t, fname(t)))
        disp.append('            default: throw new ResourceLoadException($"mc: call to 0x{target:x}, which is not an entry of the table (corrupt stream; the exe would jump there)");')
        disp += ['        }', '    }', '']
    open(sys.argv[2], 'w').write('\n'.join(hdr + ro + [''] + disp + out + ['}', '']))
    print('functions', len(done), 'insns', sum(len(v[0]) for v in done.values()), 'ro pages', [hex(p) for p in pages])

if __name__ == '__main__': main()
