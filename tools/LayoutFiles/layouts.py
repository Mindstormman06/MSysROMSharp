# Builds the menus (UI/LayoutArchive/*.blarc) with the code of the TotK 1.2.1 exe itself.
# Shared by layoutexe.py and layoutcases.py.
import os, sys, struct, math
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'LinkFiles'))
import links as K
from links import *

ALLOCATE, FREE, USER_DATA = 0x7104618130, 0x7104618138, 0x7104618140
LAYOUT, LAYOUT_VT, ACCESSOR_VT, PREPARE, FIND_ENTRY, GET_FILE = 0x71006ff24c, 0x71045d1de8, 0x71045d2880, 0x71000672e8, 0x71007558f0, 0x7100755888
BUILD_WITH_NAME, GRAPHICS, REGION = 0x7100e98bc0, 0x710462ef88, 0x7104638cb8
ACQUIRE_TEXTURE, ACQUIRE_FONT, SETUP_SHADER, BUFFER_SIZE, BLEND = 0x71022ab988, 0x7100938bb4, 0x710006a720, 0x710006a91c, 0x710006aa8c

PREPROCESS, SCREEN, RANDOM = 0x71009d8474, 0x7100ed736c, 0x710462dec8
GPU = 0x7100e74188, 0x71000511a0, 0x71007016c0, 0x710004d1d4, 0x7100031014, 0x71007007f4, 0x71007005d4        # the shader of a rounded picture, and the pictures that panes are drawn into (eui::CapturePane, DynamicCapturePane)
PI = 0x7104616c70        # nn::util::FloatPi, of the console's own library
FONT = 10, 20           # width and height of the fonts that are stood in for

class Layouts(Exe):
    hook, whole, cstr, zero, text, word, call = [getattr(K.Links, n) for n in 'hook whole cstr zero text word call'.split()]
    def _stub(s, u, a, z, ud):
        n = s.names.get(a) or ''
        if n in ('expf', 'sinf', 'cosf'): x = struct.unpack('<f', struct.pack('<I', u.reg_read(UC_ARM64_REG_S0)))[0]; u.reg_write(UC_ARM64_REG_S0, struct.unpack('<I', struct.pack('<f', getattr(math, n[:-1])(x)))[0]); return
        if n in ('sin', 'exp2'): x = struct.unpack('<d', struct.pack('<Q', u.reg_read(UC_ARM64_REG_D0)))[0]; u.reg_write(UC_ARM64_REG_D0, struct.unpack('<Q', struct.pack('<d', math.sin(x) if n == 'sin' else 2.0 ** x))[0]); return
        if 'SNPrintf' not in n or 'VSNPrintf' in n: return K.Links._stub(s, u, a, z, ud)
        to, size, form, arg = [u.reg_read(X[i]) for i in range(4)]; r = s.whole(form).replace(b'%s', s.whole(arg)); u.mem_write(to, r[:size - 1] + b'\0'); u.reg_write(X[0], len(r))
    def __init__(s):
        super().__init__(); s.w(s.q(ALLOCATE), s.trap(lambda n, *_: s.zero(n + 15 & ~15))); s.w(s.q(FREE), s.trap(lambda *_: 0))
        for a in (SETUP_SHADER, BUFFER_SIZE, BLEND) + GPU: s.hook(a, lambda *_: 0)
        s.w(PI, s.put(struct.pack('<f', math.pi)))
        s.textures = {}; s.fonts = {}; s.controls = []; s.missing = []
        def texture(x, dev, name, *_):
            n = s.cstr(name)
            if n not in s.textures: s.textures[n] = s.zero(0x40); s.w(s.textures[n], found if s.exists(n) else nothing)
            return s.textures[n]
        s.hook(PREPROCESS, s.preprocess); s.exists = lambda n: True; found = s.put(struct.pack('<64Q', *[s.trap(lambda *a, i=i: int(i == 6)) for i in range(64)])); nothing = s.put(struct.pack('<64Q', *[s.trap(lambda *a: 0)] * 64)); size = {4: FONT[0], 5: FONT[1], 11: FONT[1]}
        fonts = s.put(struct.pack('<64Q', *[s.trap(lambda *a, i=i: size.get(i, 0)) for i in range(64)]))
        def font(x, dev, name, *_):
            n = s.cstr(name)
            if n not in s.fonts: s.fonts[n] = s.zero(0x100); s.w(s.fonts[n], fonts)
            return s.fonts[n]
        s.hook(ACQUIRE_TEXTURE, texture); s.hook(ACQUIRE_FONT, font)
        s.device = s.zero(0x100); g = s.zero(0x100); s.w(s.q(GRAPHICS), g); s.w(g + 0x48, s.device)
        s.random = s.zero(16); s.w(s.q(RANDOM), s.random); s.word(s.random, 1, 2, 3, 4); s.region = s.zero(0x80); s.w(s.q(REGION), s.region); s.u.mem_write(s.region + 0x40, b'\1'); s.word(s.region, 0)
        s.control_vt = s.put(struct.pack('<8Q', *[s.trap(lambda *a: 0)] * 2, s.trap(s.control), *[s.trap(lambda *a: 0)] * 5)); s.creator = s.zero(0x40); s.w(s.creator, s.control_vt)
        a, b = s.zero(0x80), s.zero(0x80); s.w(a, nothing); s.tags = a; s.searcher = s.zero(0x40); s.w(a + 0x40, b); s.w(s.searcher, s.put(struct.pack('<4Q', *[s.trap(lambda *a: 0)] * 2, *[s.trap(s.search)] * 2)), 0, a); s.searched = []
    def trap(s, f): a = s.put(code(0xd65f03c0)); s.hook(a, f); return a
    def control(s, me, dev, layout, src, *_): s.controls.append((layout, *struct.unpack('<QQHH4xQQQQQ', s.u.mem_read(src, 0x40)))); return 0
    def preprocess(s, me, to, length, lines, text, n):
        n &= 0xffff; p = s.q(to); t = bytes(s.u.mem_read(text, 2 * n)) if text else b''; s.u.mem_write(p, t[:2 * s.i(to + 8) - 2] + b'\0\0'); s.word(length, n); s.word(lines, 1); return 1
    def search(s, me, result, text, label, *_): s.searched.append(s.cstr(text) if text else None); return 0
    def open(s, *files):
        """The accessor with one or more archives, as eui::Screen::doCreateResourceAccessor_ makes it. The last one is asked first."""
        a = s.zero(0x48); s.w(a, ACCESSOR_VT, 0, 0); s.w(a + 0x18, a + 0x18, a + 0x18, a + 0x28, a + 0x28, a + 0x38, a + 0x38)
        for d in files:
            e = s.zero(0x50); s.w(e, e, e); s.word(e + 0x40, 1); s.call(PREPARE, e + 0x10, d); f = s.q(a + 0x28)
            old = s.q(a + 0x30); s.w(e, a + 0x28, old); s.w(old, e); s.w(a + 0x30, e)
        return a
    def build(s, accessor, name):
        x = s.zero(0x98); s.call(LAYOUT, x); s.w(x, LAYOUT_VT); s.u.mem_write(x + 0x90, b'\0\2'); s.screen = s.zero(0x800); s.call(SCREEN, s.screen); s.w(x + 0x80, s.screen, 0)
        o = s.zero(0x40); s.u.mem_write(o + 0x20, b'\1'); result = s.zero(0x100); s.controls = []
        s.call(BUILD_WITH_NAME, x, result, s.device, accessor, s.creator, s.searcher, o, s.text(name + '.bflyt')); return x
