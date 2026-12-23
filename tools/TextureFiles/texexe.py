# Loads the game's textures with the code of the TotK 1.2.1 exe itself, and writes down what the graphics chip would get.
# Usage: python texexe.py <main121> <sdk121.bin> <romfs> <TextureReference-1.2.1.bin> [every nth file]
#        python texexe.py <main121> <sdk121.bin> <romfs> - <part of a path>       (prints the text)
# A name of the reference is the path of the file, and for the textures inside a layout archive also //timg/__Combined.bntx#<number>.
# Run by the exe: all of game::gfx::TexToGoMgr::loadTexture (0x7100865d84) for .txtg, and of shaft::texture::TextureResourceMgr::loadBntxTexture (0x71008b2e30) for
# .bntx, from the file in memory to the texture of the driver and its memory. The texture is then asked for with the driver's own functions.
# Stood in for: the file system (the file is given), the memory manager, and the chip's answer to which kind of memory to use, which does not change the layout.
import gc, hashlib, time, glob
from concurrent.futures import ProcessPoolExecutor
import nvn
from nvn import *

LOAD_TXTG, LOAD_BNTX, TRY_LOAD, BINDER_END = 0x7100865d84, 0x71008b2e30, 0x710076f8f0, 0x7100770b8c
OWN = HEAP + HEAP_SIZE // 2
NEW_BLOCK, REGISTER, NEW_EXTRACTOR = 0x7100867de4, 0x7100a5b0b4, 0x7100eaf820       # agl::Texture::allocNewMemBlock, NVNMgr::registerTexture, TexToGoMgr::createTexToGoExtractor
G_TEXTURES = 0x7104635730
FILE, FILE_SIZE, GPU, GPU_SIZE, LINEAR = 0x8000000000, 0x8000000, 0x8100000000, 0x10000000, 0x8200000000

sha = lambda d: '%016x' % struct.unpack('<Q', hashlib.sha256(d).digest()[:8])

class Textures(Console):
    def __init__(s):
        super().__init__(); u = s.u; u.mem_map(FILE, FILE_SIZE); u.mem_map(GPU, GPU_SIZE); u.mem_map(LINEAR, GPU_SIZE)
        def kind(dev, ask, out, *_): u.mem_write(out, struct.pack('<I', 0xfe)); return 0
        s.hook(SDK + nvn.symbols['NvRmGpuDeviceChooseKind'], kind)
        s.hook(TRY_LOAD, s._load); s.hook(BINDER_END, lambda *a: 0); s.hook(NEW_BLOCK, s._block); s.hook(REGISTER, lambda *a: 1)
        # the managers
        s.textures = s.alloc(0x800); s.w(s.q(G_TEXTURES), s.textures); s.w(s.textures + 0x38, s.heap)
        pool = s.alloc(0x200); s.w(pool + 0x18, GPU); s.w(pool + 0x30, GPU); s.w(pool + 0x100, GPU); s.w(s.textures + 0x50, pool); s.w(s.textures + 0x180, pool); s.w(s.textures + 0x2d0, GPU)      # the driver's memory, where the texture goes
        s.manager = s.alloc(0x800); s.on_missing = s.put(b'\0')
        s.w(s.manager + 0x10, s.put(b'TexToGo\0'), 8);       # GameGraphicsModule::prepare_ gives it that folder
        s.w(s.manager + 0x1b8, s.on_missing); s.w(s.manager + 0x1d0, s.on_missing); s.w(s.manager + 0x1e8, s.on_missing)
        s.resource = s.put(struct.pack('<4Q', s.put(struct.pack('<8Q', *[STUB + 0xfff8] * 8)), FILE, 0, 0))       # asked for its type, it says yes
        # TexToGoMgr with one extractor
        a = s.put(struct.pack('<9Q', s.put(struct.pack('<4Q', STUB + 0xfff8, STUB + 0xfff8, s.halloc, STUB + 0xfff8)), *[0] * 7, OWN)); slot = s.alloc(0x20); s.w(slot, a, 0, 0, 0)
        assert s.call(NEW_EXTRACTOR, slot + 0x10, a, 0) == 0
        s.txtg = s.alloc(0x100); s.w(s.txtg, 0, s.manager, 0, 0, 1, slot, 0); s.view, s.region = s.alloc(0x40), s.alloc(0x20); s.used = 0; s.placed = None; s.mark = s.q(s.heap + 0x40); s.state = s.bytes(HEAP, s.mark - HEAP)
        s.own = s.bytes(OWN, s.q(a + 0x40) - OWN); s.end = a + 0x40       # the extractor, with a heap of its own
    def _load(s, binder, name, arg, result, *_):
        name = s.cstr(s.q(name)); s.asked.append(name); d = s.files.get(name); s.u.mem_write(result, struct.pack('<i', 5 if d is None else 1))      # 5: no such file
        if d is None: return 0
        if d is not s.placed: s.placed = None; assert len(d) < FILE_SIZE - 0x100; s.u.mem_write(FILE, d + bytes(0x100)); s.w(s.resource + 0x10, len(d))
        return s.resource
    def _block(s, texture, heap, size, align, *_):
        size &= 0xffffffff; align &= 0xffffffff; s.block = (size, align); assert size < GPU_SIZE - 0x1000, 'size %x' % size
        s.w(texture + 0x18, GPU + 0x1000 - 0x10); return 1       # the first 0x10 bytes of a block are its header
    def load(s, name, files, folder=None):
        "files: what the file system has. With a folder, the loader of .bntx; without, that of TexToGo. (the entry or 0, the result)"
        u = s.u; u.mem_write(OWN, bytes(max(s.q(s.end) - OWN, 0))); u.mem_write(HEAP, s.state); u.mem_write(OWN, s.own); s.w(s.heap + 0x40, s.mark); s.asked = []; s.files = files; s.block = None; u.mem_write(GPU, bytes(s.used)); s.used = 0
        n = s.put(name.encode() + b'\0')
        if folder: t = s.call(LOAD_BNTX, s.manager, s.put(struct.pack('<6Q', s.put(folder.encode() + b'\0'), n, 0, 0, 0, 0)))
        else: t = s.call(LOAD_TXTG, s.txtg, s.put(struct.pack('<Q', n)), 0, 0, 0)
        if s.block: s.used = 0x1000 + s.block[0]
        return t
    def text(s, path, data):
        folder, file = path.rsplit('/', 1); name, kind = file.rsplit('.', 1)
        return s.describe(s.load(name, {path: data}, None if folder == 'TexToGo' else folder))
    def inside(s, data):
        "the texts of all textures of a .bntx: loadBntxTexture only takes the first of the list, so each is put there in turn"
        s.placed = None; f = {'T/x.bntx': data}; s.load('x', f, 'T'); s.placed = data; L = s.q(FILE + 0x28); n = struct.unpack('<I', s.bytes(FILE + 0x24, 4))[0]; a = struct.unpack('<%dQ' % n, s.bytes(L, 8 * n))
        for t in a: s.w(L, t); yield s.describe(s.load('x', f, 'T'))
    def describe(s, r):
        """what is there after loading: the exe's own entry for the texture (nn::gfx::ResTexture), the driver's texture and view, the memory, and every surface as the
        driver reads it back (nvnTextureReadTexelsStrided), line by line and without the order of the chip"""
        if not r: return ['none']
        u = s.u; out = []; say = lambda *a: out.append(' '.join(str(x) for x in a)); e = s.bytes(r, 0xa0); name = s.q(r + 0x60)
        flags, dim, tile, swizzle, levels, samples, _, form, access, w, h, d, layers, layout = struct.unpack_from('<BBHHHHHIIiiiiH', e, 0x10)
        say('entry', s.bytes(name + 2, struct.unpack('<H', s.bytes(name, 2))[0]).decode(), dim, tile, levels, samples, '%x' % form, access, w, h, d, layers, '%x' % layout if flags & 1 else '-', *struct.unpack_from('<2I', e, 0x50), *e[0x58:0x5d])
        t = s.q(s.q(r + 0x80) + 8); v = s.q(s.q(r + 0x88) + 0x10); n = lambda f, *a: s.nvn('Texture' + f, t, *a) & 0xffffffff
        W, H, D, L, F, target = (n('Get' + f) for f in ('Width', 'Height', 'Depth', 'Levels', 'Format', 'Target')); say('texture', W, H, D, L, F, target, n('GetSamples'), n('GetFlags'))
        x = s.alloc(64); s.nvn('TextureViewGetSwizzle', v, x, x + 4, x + 8, x + 12); f = s.alloc(16)
        def g(k): return struct.unpack('<2I', s.bytes(f, 8)) if s.nvn('TextureViewGet' + k, v, f, f + 4) & 0xff else ('-', '-')
        say('view', *struct.unpack('<4I', s.bytes(x, 16)), *g('Levels'), *g('Layers'), g('Format')[0], g('Target')[0])
        say('memory', *s.block, sha(s.bytes(GPU + 0x1000, s.block[0]))); bw, bh, size = s.texel(F); layers = D if target in (4, 5, 6, 7) else 1
        for level in range(L):
            w, h, d = max(1, W >> level), max(1, H >> level), max(1, D >> level) if target == 2 else 1; row = (w + bw - 1) // bw * size; image = (h + bh - 1) // bh * row; q = hashlib.sha256(); at = []
            for layer in range(layers):
                view = s.view; s.nvn('TextureViewSetDefaults', view); s.nvn('TextureViewSetLevels', view, level, 1); s.nvn('TextureViewSetLayers', view, layer, 1); at.append(s.nvn('TextureGetViewOffset', t, view))
                u.mem_write(s.region, struct.pack('<6I', 0, 0, 0, w, h, d)); s.nvn('TextureReadTexelsStrided', t, view, s.region, LINEAR, row, image); q.update(s.bytes(LINEAR, image * d))
            step = at[1] - at[0] if len(at) > 1 else 0; assert all(b - a == step for a, b in zip(at, at[1:]))
            say('level', level, w, h, d, row, image, 'at', at[0], step, q.hexdigest()[:16])
        return out
    def texel(s, form):
        "width, height and bytes of a block of a format, out of the driver's table"
        b = s.bytes(s.q(SDK + 0xd18b60) + 0x30 * form, 0x30); return b[8], b[9], b[0x10]

def sarc(d):
    n, base = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]; names = 0x20 + 16 * n + 8
    for i in range(n): o, a, e = struct.unpack_from('<III', d, 0x24 + 16 * i); p = names + (o & 0xffffff) * 4; yield d[p:d.index(b'\0', p)].decode(), d[base + a:base + e]
def start(main, library, root, kind=Textures):
    global T, romfs, plain, dics; import zstandard as Z
    romfs = root; plain = Z.ZstdDecompressor(); dics = {}
    for n, d in sarc(plain.decompress(open(root + '/Pack/ZsDic.pack.zs', 'rb').read(), max_output_size=1 << 24)): D = Z.ZstdCompressionDict(d); dics[D.dict_id()] = Z.ZstdDecompressor(D)
    P.load_image(main); nvn.load_sdk(library); T = kind(); return T
def read(path):
    import zstandard as Z
    if os.path.exists(romfs + '/' + path): return open(romfs + '/' + path, 'rb').read()
    d = open(romfs + '/' + path + '.zs', 'rb').read(); return dics.get(Z.get_frame_parameters(d).dict_id, plain).decompress(d, max_output_size=1 << 27)
def texts(path):
    "(name, text) of each texture of a file"
    d = read(path)
    if path.endswith('.blarc'):
        for n, f in sarc(d):
            if n.endswith('.bntx'):
                for i, t in enumerate(T.inside(f)): yield '%s//%s#%d' % (path, n, i), t
    else: yield path, T.text(path, d)
key = lambda t: hashlib.sha256(t.encode()).digest()[:8]
def work(path):
    global T
    try: return path, b''.join(key(n) + key('\n'.join(t)) for n, t in texts(path)), None
    except Exception as e: why = str(e) or repr(e)
    T = None; gc.collect(); T = Textures(); return path, b'', why
def paths(romfs):
    L = [p for g in ('TexToGo/*.txtg', 'TexToGo/*.bntx.zs', 'UI/**/*.bntx.zs', 'UI/LayoutArchive/*.blarc.zs') for p in glob.glob(romfs + '/' + g, recursive=True)]
    return [p.replace(os.sep, '/')[len(romfs) + 1:].removesuffix('.zs') for p in sorted(L, key=os.path.getsize, reverse=True)]

if __name__ == '__main__':
    main, library, romfs, out = sys.argv[1:5]; L = paths(romfs)
    if out == '-':
        start(main, library, romfs)
        for p in [p for p in L if sys.argv[5] in p][:5]:
            for n, t in texts(p): print(n); print(*t, sep='\n')
        sys.exit()
    t0 = time.time(); L = L[::int(sys.argv[5]) if len(sys.argv) > 5 else 1]; bad = 0; b = b''
    with ProcessPoolExecutor(12, initializer=start, initargs=(main, library, romfs)) as e:
        for i, (p, r, why) in enumerate(e.map(work, L, chunksize=4)):
            b += r
            if why: bad += 1; print(p, why, flush=True) if bad < 20 else None
            if i % 4000 == 0: print(i, int(time.time() - t0), flush=True)
    open(out, 'wb').write(b); print('%d files, %d textures, %d not read, %d s' % (len(L), len(b) // 16, bad, time.time() - t0))
