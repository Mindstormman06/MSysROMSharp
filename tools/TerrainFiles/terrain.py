# Loads terrain with the code of the TotK 1.2.1 exe itself. Shared by terexe.py and tercases.py.
# Run by the exe: all of tera::Scene::loadBinaryTerrainScene (0x7100dcd690), and all of tera::ImageResourceMgr::loadTerrainImageSync (0x7100cd0554) with
# loadResource (0x7100c235a4) in it, from the request for the image of an area to the finished memory of the images of its archive.
# Stood in for: the file system (the file is given), the memory managers, and the terrain model, of which only the block of material colours is there.
import collections, os, sys, struct, hashlib
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'TextureFiles'))
import nvn
from nvn import *

DATA, DATA_END = 0x71045f0000, 0x710472b000          # what the exe can write to
G_SYSTEM = 0x710462efb0
DEFAULT_INFO, MANAGER, SCENE, LOAD_SCENE, LOAD_IMAGE = 0x7102ad0870, 0x7100ecbde4, 0x7100dc992c, 0x7100dcd690, 0x7100cd0554
ALLOC_IMAGE, ALLOC_STORAGE, MAX_BLOCK, FREE_BLOCK, FREE_IMAGE = 0x7100c26a14, 0x7100c268bc, 0x7100c28e9c, 0x7102436d70, 0x7100c292a4
HANDLE, JOB, NOTIFY, REGISTERED = 0x7100bb1ea0, 0x710086727c, 0x7100c21e44, 0x7100dced68
MODEL, UPDATE_MATERIALS, UPLOAD, NEW_UNIT, ARCHIVE, TURN = 0x710243b400, 0x7100dcd11c, 0x7100c2752c, 0x7100c290bc, 0x7100c26414, 0x710243bf10
FILE, FILE_SIZE, WORK, WORK_SIZE, IMAGE, IMAGE_SIZE = 0x8000000000, 0x8000000, 0x8100000000, 0x4000000, 0x8200000000, 0x10000000

def sarc(d):
    n, base = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]; names = 0x20 + 16 * n + 8
    for i in range(n): o, a, e = struct.unpack_from('<III', d, 0x24 + 16 * i); p = names + (o & 0xffffff) * 4; yield d[p:d.index(b'\0', p)].decode(), d[base + a:base + e]
sha = lambda d: hashlib.sha256(d).hexdigest()[:16]
hexes = lambda b: ' '.join('%08x' % x for x in struct.unpack('<%dI' % (len(b) // 4), b))

class Terrain(Console):
    def __init__(s):
        super().__init__(); u = s.u; u.mem_map(FILE, FILE_SIZE); u.mem_map(WORK, WORK_SIZE); u.mem_map(IMAGE, IMAGE_SIZE); s.files = {}; s.asked = []; s.fill = b'\0'; s.blank = b'\xcd'; s.used = 0; s.first = None
        def kind(dev, ask, out, *_): u.mem_write(out, struct.pack('<I', 0xfe)); return 0
        s.hook(SDK + nvn.symbols['NvRmGpuDeviceChooseKind'], kind)
        s.hook(ALLOC_IMAGE, s._image); s.hook(ALLOC_STORAGE, lambda m, n, *_: (s.put(s.fill * (n + 0x20140)) + 0x3f & ~0x7f) + 0x40)       # an archive that is not packed is used 0x40 on, and must be at a multiple of 0x80; the exe asks for 0x20 only; s.hook(MAX_BLOCK, lambda *a: IMAGE_SIZE)
        s.hook(HANDLE, lambda heap, at, d, *_: s.w(at, d))
        for f in (JOB, NOTIFY, FREE_BLOCK, UPDATE_MATERIALS): s.hook(f, lambda *a: 0)
        s.hook(REGISTERED, lambda *a: 1); s.hook(0x710243c164, lambda *a: 0); s.hook(FREE_IMAGE, lambda *a: setattr(s, 'freed', True) or 0)
        s.loader = STUB + 0x1f000; s.hook(s.loader, s._load); s.hook(MODEL, lambda *a: s.model)
        s.hook(UPLOAD, lambda *a: 1 if s.units else 0)       # tera::InitializeImageUnit: asked before, whether the image is there already, and after, to give it to the graphics chip
        def unit(uc, a, z, d): s.units.append((uc.reg_read(X[2]), uc.reg_read(X[1]), s.last))
        u.hook_add(UC_HOOK_CODE, unit, begin=NEW_UNIT, end=NEW_UNIT)
        def file(uc, a, z, d): s.data = uc.reg_read(X[0])                    # the scene's file, unpacked
        u.hook_add(UC_HOOK_CODE, file, begin=TURN, end=TURN)
        def packed(uc, a, z, d):
            at, n = uc.reg_read(X[1]), uc.reg_read(X[2])                      # an archive, unpacked: nothing after it is of the file, though the unpacking writes a little further
            if WORK <= at < WORK + WORK_SIZE: uc.mem_write(at + n, s.fill * 0x20000)
        u.hook_add(UC_HOOK_CODE, packed, begin=ARCHIVE, end=ARCHIVE)
        run = u.emu_start; s.limit = 0         # seconds that the exe may take for one call; 0: any
        def limited(f, end):
            run(f, end, timeout=int(s.limit * 1e6))
            if s.limit and u.reg_read(UC_ARM64_REG_PC) != end: raise Exception('Invalid: it does not end')
        u.emu_start = limited
        # tera::System and ImageResourceMgr
        s.system = s.alloc(0x1000); s.w(s.q(G_SYSTEM), s.system); m = s.mgr = s.alloc(0xb000); s.w(s.system + 0x88, m)
        s.w(s.system + 0x498, s.put(b'\0')); s.w(s.system + 0x4a0, 1)
        s.call(MANAGER, m); s.call(DEFAULT_INFO)
        s.w(m + 0x10, s.heap); s.w(m + 0x94b8, WORK); s.w(m + 0x94f0, WORK_SIZE); s.w(m + 0x94f8, s.alloc(0x60000) + 15 & ~15)
        s.w(m + 0x9748, s.put(struct.pack('<Q', s.put(struct.pack('<4Q', 0, 0, s.loader, 0)))))
        s.one = s.alloc(16); s.model = s.alloc(0x2000); s.mark = s.q(s.heap + 0x40); s.state = s.bytes(HEAP, s.mark - HEAP); s.scene = 0
        s.globals = s.bytes(DATA, DATA_END - DATA)
    def _image(s, m, size, align, head, *_):
        size &= 0xffffffff; assert size < IMAGE_SIZE // 8, 'size %x' % size
        a = s.at; s.at = a + size + 0x10fff & ~0xfff; h = s.alloc(0x400); d = s.alloc(head + 16); s.last = (a, size); s.first = s.first or s.last; assert s.at < IMAGE + IMAGE_SIZE
        s.w(s.u.reg_read(UC_ARM64_REG_X8), h, d, a); s.u.mem_write(a, s.blank * size)
        if s.used: s.u.mem_write(a + s.used, s.fill * (s.at - a - s.used))
        return 0
    def _load(s, loader, out, ask, *_):
        n = s.cstr(s.q(ask)); s.asked.append(n); d = s.files.get(n)
        if d is None: return 9
        s.u.mem_write(FILE, d + s.fill * 0x20000); s.w(out, FILE, len(d)); return 1
    def reset(s):
        a = s.q(s.heap + 0x40); s.u.mem_write(s.mark, bytes(max(a - s.mark, 0))); s.u.mem_write(HEAP, s.state); s.u.mem_write(DATA, s.globals); s.scene = 0
    def load_scene(s, path, data, capacity=0x10000):
        "the scene, or 0 if the exe turns the file down"
        s.reset(); c = s.scene = s.alloc(0x2300); s.call(SCENE, c); s.w(c + 0x40, s.put(b'\0'))
        s.u.mem_write(c + 0x48, struct.pack('<I', capacity)); s.w(c + 0x50, s.alloc(8 * capacity)); s.u.mem_write(c + 0x5c, struct.pack('<I', capacity)); s.w(c + 0x60, s.alloc(8 * capacity))
        m = s.alloc(0x1000); s.w(c + 0x70, s.put(struct.pack('<Q', m))); s.w(m, s.put(struct.pack('<20Q', *[STUB + 0xfff8] * 20))); s.material_model = m
        d = s.put(data + s.fill * 0x4000)
        r = s.call(LOAD_SCENE, c, s.heap, d, len(data), s.put(struct.pack('<2Q', s.put(path.encode() + b'\0'), 0x104)), 1) & 1
        s.kept = s.q(s.heap + 0x40)
        s.w(s.mgr + 0x9548, c); s.after = s.bytes(HEAP, s.kept - HEAP); return c if r else 0
    def areas(s):
        "every area, in the order the exe numbered them"
        c = s.scene; L = []; r = s.q(c + 8)
        def walk(a):
            L.append(a)
            for i in range(4):
                k = s.q(a + 0x20 + 8 * i)
                if k: walk(k)
        if r: walk(r)
        L.sort(key=lambda a: struct.unpack('<H', s.bytes(a + 2, 2))[0]); return [a for a in L if s.bytes(a + 2, 2) != b'\xff\xff']                    # one more than 15 deep has no number, and the exe does not use it
    def infos(s): c = s.scene; return [s.q(s.q(c + 0x80) + 8 * i) for i in range(s.i(c + 0x78))]
    def scene_text(s):
        c = s.scene; out = []; say = lambda *a: out.append(' '.join(str(x) for x in a)); I = s.infos(); n = struct.unpack('<I', s.bytes(s.data + 0x34, 4))[0]
        say('scene', hexes(s.bytes(c + 0x18, 0x14)), hexes(s.bytes(c + 0x38, 8)), s.b(c + 0x1e42), s.cstr(s.q(c + 0x1e48)))
        for i in I:
            b = s.bytes(i, 0x98); r = s.q(i + 0x40); d = struct.unpack('<4I', b[0x20:0x30])       # 0x10 to 0x1c: the same for the graphics chip's copy
            say('info', b[0], b[1], *struct.unpack('<H', b[2:4]), b[4], b[5], '%x' % (struct.unpack('<I', b[6:10])[0] & 0x3ffffff), *b[10:13], *b[13:13 + (b[9] & 3)], '|', *d, s.cstr(s.vcall(r, 0x20)) if r else '-',
                hexes(b[0x30:0x40]), s.cstr(s.q(i + 0x48)), s.cstr(s.q(i + 0x68)), s._wide(s.q(i + 0x88)))
        for i in range(n): b = s.bytes(c + 0xee0 + 0x1c * i, 0x1c); say('material', i, hexes(b[:20] + b[24:]), hexes(s.bytes(s.model + 0xa40 + 16 * i, 16)))
        number = collections.defaultdict(lambda: 65535, {a: struct.unpack('<H', s.bytes(a + 2, 2))[0] for a in s.areas()}); number[0] = '-'
        for a, k in list(number.items()):
            if not a: continue
            b = s.bytes(a, 0x50); t = s.q(a + 0x10); images = []
            while t and s.q(t):
                e = s.bytes(s.q(t), 0x20); images.append('%d:%x:%d:%d' % (e[0x10], struct.unpack('<H', e[0x12:0x14])[0], *struct.unpack('<2h', e[0x1c:0x20]))); t += 8
            say('area', k, s.cstr(a + 0x40), b[0x4b], '%08x' % struct.unpack('<I', b[0x4c:])[0], b[0] & 15, b[0] >> 4 & 7, b[0] >> 7, *struct.unpack('<I', b[4:8]), '%x' % struct.unpack('<I', b[8:12])[0], '%x' % struct.unpack('<I', b[12:16])[0],
                number[s.q(a + 0x18)], *[number[s.q(a + 0x20 + 8 * i)] for i in range(4)], *images)
        say('levels', s.b(c + 7), *struct.unpack('<16H', s.bytes(c + 0xec0, 32)))
        order = [number[s.q(s.q(c + 0x60) + 8 * i)] for i in range(s.i(c + 0x58))]; say('order', sha(struct.pack('<%dI' % len(order), *order)), len(order))
        return out
    def _wide(s, a):
        t = b''
        while (c := s.bytes(a + len(t), 2)) != b'\0\0': t += c
        return t.hex() or '-'
    def load_image(s, area, info):
        "asks for the image of an area: (the exe's result, [(area, memory, size)] of all the images it made)"
        s.u.mem_write(HEAP, s.after); s.units = []; s.at = IMAGE; s.asked = []; s.last = None
        s.freed = False; s.first = None; r = s.call(LOAD_IMAGE, s.mgr, s.scene, area, info, 0, 0) & 0xff
        # an image with a file of its own is made elsewhere; freed: the file was no good
        if s.asked and not s.asked[0].endswith('.ta.zs') and s.files.get(s.asked[0]) is not None and not s.freed and s.first: s.units = [(area, 0, s.first)]
        s.lost = s.asked and s.units and not s.asked[0].endswith('.ta.zs') and s.bytes(s.first[0], s.used or s.first[1]) == s.blank * (s.used or s.first[1])       # nothing came into the image
        return r, [(a, *m) for a, _, m in s.units]
