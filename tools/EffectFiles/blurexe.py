# Reads the blur files (Effect/Blur/*.wbr) with the code of the TotK 1.2.1 exe itself: BlurReference-1.2.1.bin for MSysROMSharp.Verify --blur.
# blurexe.py <prefix of the exe> <romfs> <out>
# Run by the exe: the part of game::component::SwordBlur::postInitialize that makes the list, the search of an arc in CallbackEmitterPostCalc_SwordBlur, and the two readers of a pose
# (up to the maker of a matrix, which gets the two points).
import glob, hashlib, time
from concurrent.futures import ProcessPoolExecutor
from effects import *
LIST, LIST_END, FIND, FOUND, NONE, WEAPON, BASE_POSE, MATRIX = 0x710131379c, 0x7101313834, 0x71013d3678, 0x71013d3814, 0x71013d3790, 0x71013d3e50, 0x71013d3f00, 0x71013daa70
SP = STACK + 0x1ff000
def start(main):
    global C
    P.load_image(main); C = Links()
    C.u.hook_add(UC_HOOK_CODE, lambda u, *_: u.emu_stop(), begin=NONE, end=NONE)
    C.points = []; C.hook(MATRIX, lambda a, b, *_: C.points.append(bytes(C.u.mem_read(a, 12) + C.u.mem_read(b, 12))) or 0)
def work(f):
    u = C.u; keep = C.q(C.heap + 0x40)
    try:
        d = unpack_blur(f); file = C.zero(len(d) + 16); file = file + 15 & ~15; u.mem_write(file, d); arcs = C.zero(0x40); holder = C.zero(16); C.w(holder + 8, file); n, = struct.unpack_from('<I', d, 0); table = C.zero(4 * n + 4)
        # the list; its memory comes from here
        for i, v in ((21, arcs), (9, holder), (19, holder), (0, 0)): u.reg_write(X[i], v)
        u.reg_write(UC_ARM64_REG_SP, SP); u.emu_start(LIST, 0x71013137b4, count=100); C.word(arcs + 0x18, n); C.w(arcs + 0x20, table); u.emu_start(0x71013137e4, LIST_END, count=100 * n + 100); C.u.mem_write(arcs + 0x2c, b'\1'); o = []
        count = C.i(arcs + 0x28)
        for i in range(count):
            a = file + 4 * C.i(table + 4 * i); name = C.cstr(a); first, last, k = [C.i(a + x) for x in (0x40, 0x44, 0x48)]; h = hashlib.sha256()
            for j in range(k): C.points = []; C.call(WEAPON, arcs, i, j, holder); C.call(BASE_POSE, arcs, i, j, holder); h.update(C.points[0] + C.points[1])
            text = C.text(name); at = C.zero(16); obj = C.zero(0x60); part = C.zero(0xb0); C.w(obj + 0x40, part); C.w(part + 0x20, at); C.word(obj + 0x38, 1); s = '%s %d %d %d %s' % (name, first, last, k, h.hexdigest()[:16])
            for t in (0, first - 1.01, first - 1, first, last + 1, last + 1.01, (first + last) / 2, 1e9, float('nan')):
                u.mem_write(at, struct.pack('<f', t)); u.reg_write(UC_ARM64_REG_SP, SP); C.w(SP, arcs); C.w(SP + 0x30, obj); u.reg_write(UC_ARM64_REG_S0 + 8, 0xbf800000); u.reg_write(UC_ARM64_REG_S0 + 9, 0x3f800000)
                for x, v in ((9, arcs), (23, text), (27, 0), (28, count)): u.reg_write(X[x], v)
                u.emu_start(FIND, FOUND, count=2000000); pc = u.reg_read(UC_ARM64_REG_PC); s += ' %d' % (u.reg_read(X[20]) & 0xffffffff if pc == FOUND else -1)
            o.append(s)
        return os.path.basename(f)[:-7], '\n'.join(o)
    except Exception: import traceback; return f, None, traceback.format_exc()[-900:]
    finally: C.w(C.heap + 0x40, keep)
def unpack_blur(f):
    if not ZS: ZS.append(dictionary(os.path.dirname(os.path.dirname(os.path.dirname(f)))))
    return ZS[0].decompress(open(f, 'rb').read(), max_output_size=1 << 26)
ZS = []
def dictionary(romfs):
    import zstandard
    d = zstandard.ZstdDecompressor().decompress(open(romfs + '/Pack/ZsDic.pack.zs', 'rb').read(), max_output_size=1 << 26); h, = struct.unpack_from('<H', d, 4); at, = struct.unpack_from('<I', d, 12); n, = struct.unpack_from('<H', d, h + 6); names = h + 12 + 16 * n + 8
    for i in range(n):
        _, k, s, e = struct.unpack_from('<4I', d, h + 12 + 16 * i); q = names + 4 * (k & 0xffffff)
        if d[q:].split(b'\0')[0] == b'zs.zsdic': return zstandard.ZstdDecompressor(dict_data=zstandard.ZstdCompressionDict(d[at + s:at + e]))
if __name__ == '__main__':
    main, romfs, out = sys.argv[1:4]; t0 = time.time(); F = sorted(glob.glob(glob.escape(romfs) + '/Effect/Blur/*.wbr.zs'))
    with ProcessPoolExecutor(12, initializer=start, initargs=(main,)) as e: L = list(e.map(work, F, chunksize=4))
    bad = [x for x in L if len(x) == 3]; [print(x[0], x[2]) for x in bad[:2]]; key = lambda s: hashlib.sha256(s.encode()).digest()[:8]; L = [x for x in L if len(x) == 2]
    open(out, 'wb').write(b''.join(key(n) + key(t) for n, t in L)); print('%d files, %d failed, %d arcs, %d s' % (len(L), len(bad), sum(t.count('\n') + 1 for _, t in L), time.time() - t0)); print(L[0][1][:200] if L else '')
