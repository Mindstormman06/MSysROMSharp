# Made-up .txtg and .bntx files, and what the TotK 1.2.1 exe makes of them: formats, sizes and mistakes that no file of the game has.
# Usage: python texcases.py <main121> <sdk121.bin> <romfs> <TextureCases-1.2.1.bin.gz> [how many]
# A case is a name, the files there are (path, data), and the text of texexe.py with two more kinds of line: the files the exe asked for, and the result of
# txtg::Extractor::loadResource. "past" instead of a text: the exe wrote behind the memory of the texture, or read behind the end of an image, where anything can be. Cases that crash the exe are left out.
import gzip, random
import texexe
from texexe import *

FORMATS = [(1, w - 1 << 4 | h - 1) for w, h in ((4, 4), (5, 4), (5, 5), (6, 5), (6, 6), (8, 5), (8, 6), (8, 8), (10, 5), (10, 6), (10, 8), (10, 10), (12, 10), (12, 12))] + [(i, 0) for i in (2, 3, 5, 6, 7, 9, 10, 11, 12)]
SIZE = {2: 8, 3: 8, 6: 8, 10: 4, 11: 2, 12: 1}

def frame(R, n, plain=False):
    import zstandard as Z
    p = R.randbytes(min(n, R.choice((3, 17, 64)))); return Z.ZstdCompressor(level=R.choice((1, 3, 19)), write_content_size=not plain, write_checksum=R.random() < .1).compress((p * (n // max(len(p), 1) + 1))[:n])

def txtg(R):
    "a .txtg file, whole or with one mistake"
    k, astc = R.choice(FORMATS); wrong = R.choice([None] * 9 + ['form', 'magic', 'version', 'header', 'cut', 'type', 'order', 'refuse', 'frame', 'nosize', 'levels', 'zero', 'large', 'block'])
    side = lambda: R.choice((R.randint(1, 70), R.randint(1, 70), 1 << R.randint(0, 8), R.randint(100, 600))); w, h = side(), side(); layers = R.choice((1, 1, 1, 2, 3, R.randint(4, 9)))
    levels = R.randint(1, max(w, h).bit_length()); linear = R.random() < .25
    if wrong == 'levels': levels = R.randint(levels, 16)
    if wrong == 'zero': layers, levels = R.choice(((0, levels), (layers, 0), (0, 0)))
    if wrong == 'form': k, astc = R.choice(((R.randint(0, 255), astc), (1, R.randint(0, 255))))
    a = bytearray(0x50); struct.pack_into('<HH4sHHHBB', a, 0, 0x50, R.choice((0x10, 0x11)), b'6PK0', w, h, layers, levels, R.choice((1, 2)))
    a[0x14:0x18] = bytes(R.choice((i, i, R.randint(0, 5), R.randint(0, 15))) for i in range(4)); a[0x3d] = k; a[0x44] = astc if k == 1 else 0; a[0x4d] = R.randint(0, 31); a[0x4e] = 0 if linear else R.choice((1, 1, 1, 2, 7))
    if wrong == 'magic': a[R.randint(4, 7)] ^= 1 << R.randint(0, 7)
    if wrong == 'version': struct.pack_into('<H', a, 2, R.choice((0, 0xf, 0x12, 0x13, 0x110, 0xffff)))
    if wrong == 'header': struct.pack_into('<H', a, 0, R.choice((0, 0x4f, 0x51, 0x60)))
    if wrong == 'refuse': a[0x47] = R.randint(1, 255)
    if wrong == 'block': a[0x44] = R.randint(0, 255)
    bw, bh, size = ((astc >> 4) + 1, (astc & 15) + 1, 16) if k == 1 else (1, 1, SIZE[k]) if k in (10, 11, 12) else (4, 4, SIZE.get(k, 16))
    table, info, data = b'', b'', b''; odd = R.randint(0, max(layers * levels - 1, 0))
    for i in range(layers * levels):
        layer, level = i % layers, i // layers; count = 1 if R.random() < .97 else R.choice((0, 2, 3))
        if wrong == 'order' and i == odd: layer, level = R.choice(((layer + 1, level), (layer, level + 1), (layers - 1 - layer, level)))
        table += struct.pack('<HBB', layer, level, count)
        for _ in range(count):
            n = (max(1, w >> i // layers) + bw - 1) // bw * size * ((max(1, h >> i // layers) + bh - 1) // bh) if linear else R.choice((R.randint(0, 512), 512, 16))
            if wrong == 'large' and i == odd: n = R.choice((n, 4 * n, 70000))
            f = bytearray(frame(R, n, wrong == 'nosize' and i == odd)); kind = 6
            if wrong == 'frame' and i == odd: f[R.randrange(len(f))] ^= 1 << R.randint(0, 7)
            if wrong == 'type' and i == odd: kind = R.choice((0, 5, 7, 11, 255))
            info += struct.pack('<IB3x', len(f), kind); data += f
    d = bytes(a) + table + info + data; return d[:R.randint(0, len(d))] if wrong == 'cut' else d

def bntx(R, base):
    "a .bntx file, made of a small one of the game"
    d = bytearray(base); t = struct.unpack_from('<Q', d, struct.unpack_from('<Q', d, 0x28)[0])[0]; data = struct.unpack_from('<Q', d, struct.unpack_from('<Q', d, t + 0x70)[0])[0]; e = lambda f, o, *v: struct.pack_into('<' + f, d, t + o, *v)
    dim = R.choice((2, 2, 2, 3)); layers = R.choice((1, 1, 1, 2, 6)) if dim == 2 else 1; w, h = R.randint(1, 100), R.randint(1, 100); depth = R.choice((1, 2, 5, 8, 16, 17, 33)) if dim == 3 else 1; levels = R.randint(1, max(w, h, depth).bit_length())
    bh, bd = (R.randint(0, 5), 0) if dim == 2 else (R.randint(0, 5), R.randint(0, 4)); packed = R.random() < .6
    form = R.choice((0x201, 0x202, 0x203, 0x901, 0xa05, 0xb01, 0xb06, 0xe01, 0xf05, 0x1205, 0x1405, 0x1505, 0x1705, 0x1905, 0x1a01, 0x1a06, 0x1b06, 0x1c01, 0x1d02, 0x1e01, 0x1f05, 0x1f0a, 0x2006, 0x2d06, 0x2e01, 0x3401, 0x3506, 0x3806, 0x3a01))
    e('BBHHHH', 0x10, 8 | packed, dim, 0, 0, levels, 1); e('IIiiii', 0x1c, form, 0x20, w, h, depth, layers); e('I', 0x34, bh | bd << 4); e('I', 0x54, 512); e('5B', 0x58, *(R.randint(0, 5) for _ in range(4)), 2 if dim == 3 else R.choice((1, 5) if layers == 1 else (5, 5, 3) if layers == 6 else (5,)))
    n = R.choice((3, 6)) << 20; e('I', 0x50, n); p = R.randbytes(61); at = struct.unpack_from('<I', d, 0x18)[0]; moves = d[at:]      # the list of pointers stays at the end
    struct.pack_into('<I', d, 0x18, data + n); struct.pack_into('<I', d, 0x1c, data + n + len(moves)); struct.pack_into('<I', moves, 4, data + n); return bytes(d[:data]) + (p * (n // 61 + 1))[:n] + bytes(moves)

class Cases(Textures):
    def __init__(s):
        super().__init__(); s.result, s.behind = None, False
        def back(u, a, z, d): s.result = u.reg_read(X[0]) & 0xffffffff
        s.u.hook_add(UC_HOOK_CODE, back, begin=0x7100866794, end=0x7100866794)        # behind the call of txtg::Extractor::loadResource
        def tile(u, a, z, d):
            t = u.reg_read(X[0]); level = u.reg_read(X[1]) & 0xffffffff; w, h = struct.unpack('<2i', s.bytes(t + 8, 8)); bw, bh, size = struct.unpack('<3i', s.bytes(t + 0x14, 12))
            if (max(w >> level, 1) + bw - 1) // bw * ((max(h >> level, 1) + bh - 1) // bh) * size > u.reg_read(X[3]) & 0xffffffff: s.behind = True
        s.u.hook_add(UC_HOOK_CODE, tile, begin=0x71026829a4, end=0x71026829a4)        # before the call of 0x7102683290, which gets the size of the image and does not look at it
    def case(s, name, files):
        s.result, s.behind = None, False; s.u.mem_write(GPU, bytes(0x800000)); r = s.load(name, files); out = ['asked ' + ' '.join(s.asked)]
        if s.result is not None: out.append('result %d' % struct.unpack('<i', struct.pack('<I', s.result)))
        if s.behind or s.block and any(s.bytes(GPU + 0x1000 + s.block[0], 0x100000)): return ['past']
        return out + s.describe(r)

def begin(*a): global T, B; T = start(*a, Cases); texexe.T = None; B = read('TexToGo/minus_ceiling.bntx')
def make(i):
    global T
    R = random.Random('texture %d' % i); name = 'Tex%d' % i; f = {}
    if R.random() < .85: f['TexToGo/%s.txtg' % name] = txtg(R)
    if R.random() < .2 or not f: f[R.choice(('TexToGo/%s.bntx', 'TexToGo/%s.bntx', 'Tex/%s.bntx')) % name] = bntx(R, B)
    try: t, why = '\n'.join(T.case(name, f)), None
    except Exception as e: why = str(e) or repr(e)
    if why: T = None; gc.collect(); T = Cases(); return None, why        # after a crash the exe is started anew
    return b''.join([pack(name), struct.pack('<I', len(f)), *(pack(p) + pack(d) for p, d in f.items()), pack(t)]), t.split('\n')[-1].split(' ')[0]
def pack(b): b = b.encode() if isinstance(b, str) else b; return struct.pack('<I', len(b)) + b

if __name__ == '__main__':
    out = sys.argv[4]; n = int(sys.argv[5]) if len(sys.argv) > 5 else 4000; t0 = time.time(); L = []; why = {}
    with ProcessPoolExecutor(6, initializer=begin, initargs=sys.argv[1:4]) as e:
        for c, w in e.map(make, range(n), chunksize=20): why[w] = why.get(w, 0) + 1; L += [c] if c else []
    with gzip.GzipFile(out, 'wb', 9, mtime=0) as f: f.write(struct.pack('<I', len(L)) + b''.join(L))
    for w, k in sorted(why.items(), key=lambda x: -x[1])[:15]: print(k, w)
    print('%d cases, %d s' % (len(L), time.time() - t0))
