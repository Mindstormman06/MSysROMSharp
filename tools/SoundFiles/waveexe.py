# Writes down what the TotK 1.2.1 exe and the console's library make of the sound files (.bwav), for "MSysROMSharp.Verify --waves".
#   python waveexe.py <image prefix> <romfs> <reference file>
# Run by the console's library: nn::codec::DecodeAdpcm (the audio renderer's own copy, nn::audio::dsp, does the same) and nn::codec::GetOpusPacketSize.
# Run by the exe: the state of the decoder at a position (0x710126e1cc), and everything between an Opus file and the console's decoder:
# aal::OpusContext, aal::OpusDecoder::setupDecoder, aal::OpusDecoderContext and the reading buffers. The decoder object is laid out as aal::OpusMgr::initialize does.
import random, zlib, gzip
import os, sys, struct
from concurrent.futures import ProcessPoolExecutor
HERE = os.path.dirname(os.path.abspath(__file__)); sys.dont_write_bytecode = True
sys.path[:0] = [os.path.join(HERE, '..', 'LinkFiles')]
from links import *

DECODE, PACKET_SIZE = SDK + 0x248810, SDK + 0x28d3f0
CONTEXT_AT, INITIALIZE, SETUP_DECODER, PREPARE, NEXT, ACQUIRE = 0x710126e1cc, 0x7102267388, 0x71022676a8, 0x7102266b04, 0x7102266f8c, 0x7102266d70
READ_FILE = '_ZN2nn2fs8ReadFileENS0_10FileHandleElPvm'
rnd = lambda d: random.Random(zlib.crc32(d[:0x400]))

class Wave(Links):
    LIMIT = 2000000000
    def __init__(s, sdk):
        super().__init__(sdk); s.w(BASE + P.imports['_ZN2nn5codec17GetOpusPacketSizeEPKhm'][0], PACKET_SIZE)
        # the library is not at the address it was linked for: the jump inside of it
        s.u.hook_add(UC_HOOK_CODE, lambda u, a, z, d: u.reg_write(UC_ARM64_REG_PC, SDK + 0x28d5dc), begin=SDK + 0x5cde20, end=SDK + 0x5cde20); s.hold()
    def _stub(s, u, a, z, ud):
        if s.names.get(a) == READ_FILE:
            _, at, to, n = [u.reg_read(X[i]) for i in range(4)]; d = s.file_data[at:at + n]; assert len(d) == n; u.mem_write(to, d); s.at[to] = at; u.reg_write(X[0], 0); return
        return Links._stub(s, u, a, z, ud)
    def d(s, a): return struct.unpack('<I', s.u.mem_read(a, 4))[0]
    def channels(s, d):
        p = 16
        for _ in range(struct.unpack_from('<H', d, 14)[0]): n = struct.unpack_from('<H', d, p + 0x38)[0]; yield p, n; p += 0x40 + 12 * n
    def adpcm(s, d, p, loops):
        "the samples' checksum, the state behind them, and the state at some positions"
        s.reset(); count, at = struct.unpack_from('<I', d, p + 12)[0], struct.unpack_from('<I', d, p + 0x30)[0]; body = d[at:at + (count + 13) // 14 * 8]
        data, coef, ctx, out = s.put(body + bytes(16)), s.put(d[p + 0x10:p + 0x30]), s.zero(16), s.zero(2 * count + 16); s.call(DECODE, out, ctx, coef, data, len(body), count)
        r = struct.pack('<II3H', count, zlib.crc32(s.u.mem_read(out, 2 * count)), *struct.unpack('<3H', s.u.mem_read(ctx, 6)))
        starts = [struct.unpack_from('<I', d, p + 0x40 + 12 * i)[0] for i in range(loops)]; rr = rnd(d); P_ = starts + [0, 1, 13, 14, 15, count - 1] + [rr.randrange(count) for _ in range(4)]; P_ = [x for x in P_ if x < count]
        r += struct.pack('<B', len(P_)); head = s.put(d[p:p + 0x40 + 12 * loops]); src = s.zero(0x20); s.w(src + 0x10, head, data); buf = s.zero(16)
        for x in P_:
            r += struct.pack('<I', x)
            for whole in (0, 1): s.u.mem_write(src + 8, bytes([whole])); s.u.mem_write(buf, bytes(16)); a = s.zero(16); s.w(a, buf); s.call(CONTEXT_AT, src, a, x); r += bytes(s.u.mem_read(buf, 6))
        return r
    def packets(s, d, channel, start, size, loop, warm, most):
        "what the console's decoder is given: each packet, and what is done with its samples"
        s.reset(); s.file_data, s.at = d, {}; o = s.zero(0x360)
        s.word(o + 0x30, 1); s.u.mem_write(o + 0x34, b'\1'); s.u.mem_write(o + 0x98, b'\1'); s.word(o + 0x74, 0x70); s.word(o + 0x8c, 0x70); s.word(o + 0x58, 2, 0)
        w = s.zero(0x100); s.w(o + 0x50, w)
        for h in (o + 0x60, o + 0x78): s.w(h, h, h)
        for i in (0, 1):            # as the constructor puts them into the list of the free ones
            s.w(w + 0x80 * i + 0x40, s.zero(size), size); n, l = w + 0x80 * i + 0x70, s.q(o + 0x60); s.w(o + 0x60, n); s.w(n, l, o + 0x60); s.w(l + 8, n); s.word(o + 0x70, i + 1)
        vt = s.put(struct.pack('<16Q', *[s.put(code(0x52800000, 0xd65f03c0))] * 16)); codec = s.zero(16); s.w(codec, vt); s.w(o + 8, codec)
        info = s.zero(0x20); s.w(info, s.put(d[:0x1000])); s.word(info + 8, s.stream, struct.unpack_from('<H', d, 14)[0]); s.u.mem_write(info + 0x11, bytes([warm]))
        if loop: s.word(info + 0x14, 1, *loop)
        s.w(o + 0x120, info); ok = s.call(INITIALIZE, o + 0x128, info, channel) & 1; s.call(SETUP_DECODER, o, 1)
        if not ok or not s.u.mem_read(o, 1)[0]: return None
        r = []; c = o + 0x38
        if not s.call(PREPARE, c, start) & 1: return r
        while len(r) < most:
            a = s.zero(0x28)
            if not s.call(ACQUIRE, c, a) & 1:
                if not s.call(NEXT, c) & 1: break
                continue
            at = s.q(a); b = max(x for x in s.at if x <= at); r.append((s.at[b] + at - b, *struct.unpack('<QiiBBxxii', s.u.mem_read(a + 8, 0x1c))))
        return r

def start(prefix, romfs):
    global W, R; P.load_image(prefix); W = Wave(os.path.join(os.path.dirname(prefix), 'sdk121.bin')); R = romfs
    a = W.zero(0x20); W.call(0x710226600c, a); t = W.q(0x710463d808); n = W.d(t); W.stream = [W.d(W.q(t + 8) + 4 * i) for i in range(n)].index(1); W.hold()

def one(name):
    "u8 kind; ADPCM: each channel as in adpcm(); Opus: for each start of each channel u32 start, u8 longWarmUp, u32 packets, u32 checksum"
    d = open(os.path.join(R, name), 'rb').read(); C = list(W.channels(d)); codec = struct.unpack_from('<H', d, 16)[0]; r = struct.pack('<HB', len(name), codec) + name.encode() + struct.pack('<B', len(C)); rr = rnd(d)
    for i, (p, loops) in enumerate(C):
        count = struct.unpack_from('<I', d, p + 8)[0]
        if codec == 1: r += W.adpcm(d, p, loops); continue
        for start, warm in ((0, 1), (rr.randrange(count), 1), (rr.randrange(count), 0), (count - 1, 1)):
            g = b''.join(struct.pack('<IIIBBii', a, n, at, reset, silent, skip, cut) for a, n, at, _, reset, silent, skip, cut in W.packets(d, i, start, 0xc000, None, warm, 1 << 30)); r += struct.pack('<IBII', start, warm, len(g) // 22, zlib.crc32(g))
    return r

if __name__ == '__main__':
    prefix, romfs, out = sys.argv[1:]; names = []
    for top in ('Sound', 'Voice'):
        for f, _, g in os.walk(os.path.join(romfs, top)): names += [os.path.relpath(os.path.join(f, x), romfs).replace('\\', '/') for x in g if x.endswith('.bwav')]
    def head(n): 
        with open(os.path.join(romfs, n), 'rb') as h: return h.read(0x60)
    H = {n: head(n) for n in names}; names = sorted(n for n in names if len(H[n]) == 0x60); loops = [n for n in names if struct.unpack_from('<I', H[n], 0x4c)[0] != 0xffffffff]
    chosen = sorted(set(names[::25] + loops[::3] + [n for n in names if H[n][14] > 2])); chosen = [n for n in chosen if H[n][16] in (1, 2)]
    with ProcessPoolExecutor(12, initializer=start, initargs=(prefix, romfs)) as e: rows = list(e.map(one, chosen, chunksize=8))
    with gzip.open(out, 'wb') as o: o.write(struct.pack('<I', len(rows)) + b''.join(rows))
    print(len(names), 'sounds,', len(rows), 'of them read,', len(loops), 'loop')
