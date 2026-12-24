# Reads texts (Mals/*.sarc, .msbt), their tags, font archives (.bfarc) and the list of languages with the code of the TotK 1.2.1 exe itself.
# Shared by textexe.py and textcases.py.
# Run by the exe: MessageMgr::createInstance, loadArchive and unloadArchive with the archive and the message library behind them, findMessage, findMessageSet and
# getLayoutMessageSet, tryMakeTagStrippedString, all of eui::Grammar that reads a text, the fill-in tags (0x71012eec58), pictures, faces, voices and pauses,
# setupTextureCacheArg with both BuildTextureCacheArg and acquireFontForFcpx, the list of font names and its sort, RegionLanguageMgr::initialize.
# From the console's own library: ScalableFontEngineHelper::Decode.
# Stood in for: the memory manager, the values of the running game (which one is asked for is written down), and what an actor does.
import os, sys, struct, hashlib
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
P.HEAP_SIZE = 0x10000000
from ppexe import *

CREATE, LOAD, UNLOAD, FIND, FIND_SET, FIND_LAYOUT = 0x71011c336c, 0x71011e3000, 0x71022addb4, 0x7100d7af44, 0x7101a87e10, 0x7100f102d4
STRIP, WORD_ATTR, NOUN_CASE = 0x71006c3408, 0x7101a88c20, 0x7101a88fa0
GENDER, DECLENSION, PLURAL, COUNT, PATCHIM, ENDS, CASE = 0x7101a87fc0, 0x7101a88290, 0x7101a882e0, 0x7101a88380, 0x7101a88460, 0x7101a884f0, 0x7101a89040
APP_TAG, PICTURE, FACE, HANDLE = 0x71012eec58, 0x7101a8a2e4, 0x7101afd51c, 0x7101afd38c
FONTS, FONT_NAMES, ACQUIRE, DECODE = 0x71011c5070, 0x71011c4b00, 0x71022b3e00, 0x2fe950
CONTAIN_HEAP, FILE_LOAD, FILE_UNLOAD, LANGUAGES = 0x71007fe124, 0x7100cd089c, 0x71021ba708, 0x7100e7bd34
GET_LANGUAGE, GET_REGION_, GET_LANGUAGE_, JUMP = 0x71010885bc, 0x71010883b0, 0x7101088680, 0x7101a8a478
G_FILES, G_GAME_DATA, G_DIALOG, G_UI = 0x710462f758, 0x710462e3d8, 0x710462fe10, 0x710462ec80
# getters of values by hash: name -> address; list getters also take a place
GETTERS = {'Int': 0x7100882d00, 'IntDirect': 0x7101a89c88, 'IntArray': 0x7100db4598, 'IntArrayDirect': 0x71012f1e7c, 'Float': 0x7100d7d620, 'FloatDirect': 0x7100b95770, 'FloatArray': 0x71019d8cf4,
           'FloatArrayDirect': 0x7101a89d94, 'Bool': 0x71011a87bc, 'BoolDirect': 0x71007dce38, 'BoolArray': 0x710126dd10, 'BoolArrayDirect': 0x71007d91e0, 'String': 0x7101a890c8,
           'StringArray': 0x7101a8917c}
NOTHING = {0x710164a364: 'String64', 0x71012f1ed4: 'String32', 0x7100f93850: 'Enum', 0x7100f92f04: 'EnumDirect', 0x7100ddbb04: 'Struct', 0x71010cd5bc: 'IntOf', 0x7100d45810: 'BoolOf', 0x71008773c8: 'BoolExpOf'}   # of the running game, and not there
FORMAT = 0x7101061440, 0x71010614f0
MANAGER, CHECK_MASK, SAY, SET_VOICE, SET_FACE = 0x710471acc8, 0x7100e7be64, 0x7101a1bb4c, 0x7101672b58, 0x7101aff08c
NO_ACTOR, SOMEBODY = (0x71009ee828,), (0x7100fa853c, 0x7101aff074, 0x71016709dc)
LIBRARY = 0x7600000000        # where the console's library goes
BUILT_IN = 'JPja USen USes USfr EUen EUes EUfr EUde EUit'          # handed over by RegionLanguageMgr::create (0x7100e7af50)
sdk = None
u16 = lambda s: s.encode('utf-16-le', 'surrogatepass')

class Texts(Exe):
    def __init__(s):
        super().__init__(); s.register(); u = s.u; z = s.alloc
        s.hook(CONTAIN_HEAP, lambda *_: 0)
        s.region = s.speaks = 0; s.jump = 0; s.log = None; s.value = 1; s.file = None
        s.hook(GET_LANGUAGE, lambda *_: s.speaks); s.hook(GET_LANGUAGE_, lambda *_: s.speaks); s.hook(GET_REGION_, lambda *_: s.region); s.hook(JUMP, lambda *_: s.jump)
        # the values of the game
        g = s.data = z(0x400); s.w(s.q(G_GAME_DATA), g); vt = z(0x100); s.w(g + 200, vt); a = STUB + 0xfe00; s.w(vt + 0x20, a); s.hook(a, lambda *_: 0); s.w(g + 0x248, vt)
        for n, at in GETTERS.items(): s.hook(at, s.getter(n))
        def formats(uc, a, n, d): s.log[-1:] != ['thousands'] and s.log.append('thousands')
        for at in FORMAT: u.hook_add(UC_HOOK_CODE, formats, begin=at, end=at)
        for at, n in NOTHING.items(): s.hook(at, (lambda n: lambda m, out, h, *_: s.log.append('%s %08x' % (n, h & 0xffffffff)))(n))
        # who speaks
        s.w(s.q(G_DIALOG), z(0x100)); s.w(s.q(G_UI), z(0x1000)); one = z(0x100)
        for at in NO_ACTOR: s.hook(at, lambda *_: 0)
        for at in SOMEBODY: s.hook(at, lambda *_: one)
        s.hook(SET_FACE, lambda o, face, more, *_: s.log.append('face %d %d' % (face & 0xff, more & 1)))
        s.hook(SET_VOICE, lambda o, name, *_: s.log.append('voice ' + s.cstr(name))); s.hook(SAY, lambda o, name, *_: s.log.append('voice ' + s.cstr(name)))
        # fonts: the name that is asked for, and the fonts of the console, whose address tells their number
        s.shared = s.put(struct.pack('<I', 0x100) * 8)
        def acquire(uc, a, n, d): s.asked.append(s.cstr(uc.reg_read(X[1])))
        u.hook_add(UC_HOOK_CODE, acquire, begin=ACQUIRE, end=ACQUIRE)
        # files
        s.w(s.q(G_FILES), z(0x100)); s.hook(FILE_UNLOAD, lambda *_: 0)
        def load(m, arg, *_):
            if s.file is None: return 0
            s.w(arg + 0x30, len(s.file)); return s.put(s.file + b'\0' * 16)
        s.hook(FILE_LOAD, load)
        if sdk: u.mem_map(LIBRARY + (DECODE & ~0xfff), 0x2000); u.mem_write(LIBRARY + (DECODE & ~0xfff), sdk[DECODE & ~0xfff:][:0x2000])
        s.u.mem_write(s.heap + 0x7c, struct.pack('<i', 0x10))        # where an object keeps its place in the list of those to be taken away
        s.end = None; s.empty_manager = s.manager(); s.mark = s.q(s.heap + 0x40)
    def getter(s, name):
        def on(m, out, h, i, *_):
            i = struct.unpack('<h', struct.pack('<H', i & 0xffff))[0] if 'Array' in name else -1; s.log.append('%s %08x %d' % (name, h & 0xffffffff, i))
            if name.startswith('String'): return 0
            s.u.mem_write(out, struct.pack('<f', 1.) if name.startswith('Float') else struct.pack('<B' if name.startswith('Bool') else '<i', s.value)); return 1
        return on
    def hook(s, at, f):
        def on(u, a, z, d): r = f(*[u.reg_read(x) for x in X[:6]]); u.reg_write(X[0], (r or 0) & 0xffffffffffffffff); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        s.u.hook_add(UC_HOOK_CODE, on, begin=at, end=at)
    def _stub(s, u, a, z, ud):
        n = s.names.get(a) or ''; x = u.reg_read(X[0])
        if n == 'strstr': i = s.u_bytes(x).find(s.u_bytes(u.reg_read(X[1]))); r = x + i if i >= 0 else 0
        elif 'GetSharedFontLoadState' in n: r = 1
        elif 'GetSharedFontSize' in n: r = 1000 + x
        elif 'GetSharedFontAddress' in n: r = s.shared + 4 * x
        else: return super()._stub(u, a, z, ud)
        u.reg_write(X[0], r)
    def bytes(s, a, n): return bytes(s.u.mem_read(a, n)) if n > 0 else b''
    def reset(s, to=None): to = to or s.mark; a = s.q(s.heap + 0x40); s.u.mem_write(to, bytes(max(a - to, 0))); s.w(s.heap + 0x40, to)
    def call(s, f, *a, out=0, limit=0):
        for i, v in enumerate(a): s.u.reg_write(X[i], v & 0xffffffffffffffff)
        s.u.reg_write(X[8], out); s.u.reg_write(UC_ARM64_REG_SP, STACK + 0x1f0000); s.u.reg_write(UC_ARM64_REG_LR, RET); s.why = None
        try: s.u.emu_start(f, RET, 0, limit)
        except UcError as e: raise Exception('%s: %s, pc %x' % (e, s.why, s.u.reg_read(UC_ARM64_REG_PC)))
        if s.u.reg_read(UC_ARM64_REG_PC) != RET: raise Exception('goes on for ever')
        return s.u.reg_read(X[0])
    def on_end(s, d):
        "data at the end of the memory that there is, so that the exe can't read on"
        n = max(len(d) + 0xfff & ~0xfff, 0x1000); a = LIBRARY + 0x10000000
        if s.end: s.u.mem_unmap(a, s.end)
        s.u.mem_map(a, n); s.end = n; s.u.mem_write(a + n - len(d), d); return a + n - len(d)
    def archive(s, d): "the exe takes archives only at a multiple of 0x80"; a = s.alloc(len(d) + 0x80) + 0x7f & ~0x7f; s.u.mem_write(a, d); return a
    def text(s, t): return s.put(t.encode() + b'\0' if isinstance(t, str) else t + b'\0')
    def ref(s, t): return s.put(struct.pack('<Q', s.text(t)))

    # --- texts
    def manager(s): s.w(MANAGER, 0); s.m = s.call(CREATE, s.heap); return s.m
    def load(s, d, at=None): at = at or s.archive(d); s.call(LOAD, s.m, s.heap, at, len(d)); return s.q(s.m + 8) - s.i(s.m + 0x1c)
    def sets(s, archive): n, a = s.i(archive + 0x38), s.q(archive + 0x40); return [struct.unpack('<QiI', s.bytes(a + 16 * i, 16)) for i in range(n)]
    def unload(s, archive): s.call(UNLOAD, s.m, s.q(archive + 0x50))
    def find(s, path, label):
        "path and label: addresses of string pointers. The result code, then the text: address, length, number, id"
        o = s.out; r = s.call(FIND, s.m, o, path, label) & 0xff; return (r, *struct.unpack('<Qi4xiI', s.bytes(o, 24)))
    def characters(s, a, n): return s.bytes(a, 2 * n) if a else b''
    def about(s, o, n):
        "o: a MessageString. Without tags, word attributes, case"
        b = s.buffer; s.w(s.strip, b); s.u.mem_write(s.strip + 8, struct.pack('<i', n + 2)); ok = s.call(STRIP, o, s.strip) & 1; assert ok; t = s.bytes(b, 2 * n + 2); i = 0
        while t[i:i + 2] != b'\0\0' and i < 2 * n: i += 2
        a = s.word; w = '-'; c = '-'
        if s.call(WORD_ATTR, a, o) & 1: w = '%d %d %d %d' % struct.unpack('<BbbB', s.bytes(a, 4))
        if s.call(NOUN_CASE, a, o) & 1: c = str(s.i(a))
        return '%s|%s|%s' % (s.bytes(b, i).hex(), w, c)
    def ready(s): s.out, s.strip, s.word, s.buffer = s.alloc(64), s.alloc(32), s.alloc(32), s.alloc(0x40000)
    def string(s, d): return s.put(struct.pack('<Qi4xQ', s.put(d + b'\0\0') if d else 0, len(d) // 2, 0))
    def message(s, a): p, n = struct.unpack('<Qi', s.bytes(a, 12)); return s.characters(p, n).hex()

    # --- tags
    def tag(s, t):
        code, group, kind = struct.unpack_from('<3H', t); s.log = []; a = s.put(t + bytes(16)); L = s.log
        if code == 0xe and group == 201:
            o = s.alloc(0x60)
            if kind == 0: s.call(WORD_ATTR, o, s.string(t)); L.append('word %d %d %d %d' % struct.unpack('<BbbB', s.bytes(o, 4)))
            if kind in (5, 6): s.call(GENDER if kind == 5 else PLURAL, o, a); L += [s.message(o + 0x18 * i) for i in range(3)]
            if kind in (7, 8): s.call(PATCHIM, o, a); L += [str(s.b(o)), s.message(o + 8), s.message(o + 0x20)]
            if kind == 9: L.append('case %d' % (s.call(CASE, a) & 0xff))
            if kind == 10:
                i, at = 0, 8
                while at < len(t): s.call(DECLENSION, i, a, out=o); L.append(s.message(o)); at += 2 + struct.unpack_from('<H', t, at)[0]; i += 1
        elif code == 0xe and group == 1 and kind == 4:
            o = s.alloc(16)
            for s.jump in 0, 1: s.call(PICTURE, 0, o, o + 8, t[8]); L.append('%04x' % struct.unpack('<H', s.bytes(o, 2)))
            s.jump = 0
        elif code == 0xe and group == 3 and kind == 0: s.call(FACE, a, a, 1, 0)
        elif code == 0xe and group == 4 and kind == 0: s.call(HANDLE, s.data, a)
        elif group in (2, 5):
            for s.value in (0, 1) if (group, kind) == (2, 23) else (1,):
                p = s.alloc(0x100); s.w(p + 0x38, s.empty_manager); s.u.mem_write(p + 0x50, b'\xff' * 4); o = s.alloc(0x400); n = s.alloc(16); state = s.alloc(0x40)
                s.stack(p, a, o, n, n + 4, 0x200, a, len(t) // 2, state, state)
                if group == 5: L.append(s.bytes(o, 2 * s.i(n)).hex())
                if (group, kind) == (2, 23): L.append('dropped' if s.i(p + 0x50) >= 0 else 'stays')
        return L
    def stack(s, *a):
        "a call with more than eight parameters"
        sp = STACK + 0x1f0000; s.w(sp, *a[8:]); s.call(APP_TAG, *a[:8])

    # --- languages
    def languages(s, file, first, region, language):
        "the list that the game goes by, the other three lines, and the language that it takes"
        s.file = file; s.region, s.speaks = region, language; m = s.alloc(0x80); empty = s.text(''); given = {}
        def got(uc, a, n, d): p, size, head, count = struct.unpack('<QiII', s.bytes(uc.reg_read(X[3]), 20)); given['list'] = [s.i(p + 4 * ((head + i) % size)) for i in range(count)]
        h = s.u.hook_add(UC_HOOK_CODE, got, begin=CHECK_MASK, end=CHECK_MASK)
        args = s.put(struct.pack('<5Q', s.text(first), empty, s.text('System/RegionLangMask.txt'), 0, s.heap)); s.call(LANGUAGES, m, args); s.u.hook_del(h); s.file = None
        lines = [s.cstr(s.q(m + o)) if s.q(m + o) else '' for o in (0x28, 0x30, 0x38)]
        return given['list'], lines, s.i(m)

    # --- fonts
    def fonts(s, d, at=None, room=40):
        "what setupTextureCacheArg makes of every font, and the names in the order that texts use"
        at = at or s.archive(d); s.asked = []; n = s.alloc(16); L = s.alloc(0xa0 * room); names = s.alloc(0x100 * room)
        for i in range(room): s.w(L + 0xa0 * i, names + 0x100 * i, 0x80)
        s.u.mem_write(n, struct.pack('<IIQ', room, 0, L)); arg = s.alloc(0x17400); count = s.call(FONTS, arg, n, s.heap, at, len(d)); out = []
        F = lambda o, f, k: struct.unpack('<' + f * k, s.bytes(arg + o, struct.calcsize('<' + f * k)))
        for i in range(count):
            e = L + 0xa0 * i; k = s.i(arg + 0x16a1c + 4 * i) if s.i(arg + 0x16a18) > i else 0
            out.append('font %s %d %d %d %d' % (s.cstr(s.q(e)), s.i(e + 0x90), s.i(e + 0x98), struct.unpack('<H', s.bytes(e + 0x9c, 2))[0] or 63, k))
        s.arg = arg; return s.font_details(out, F)
    def font_details(s, out, F):
        "the font files of each: which file or font of the console, and what is said about it"
        n = s.i(s.arg + 0x16a18); r = []; at = 0
        for i, line in enumerate(out):
            r.append(line); k = int(line.split()[-1])
            for j in range(min(k, 16)):
                p, size = F(0x18 + 0x80 * i + 8 * j, 'Q', 1)[0], F(0x1018 + 0x80 * i + 8 * j, 'Q', 1)[0]; f4 = lambda o: F(o + 0x40 * i + 4 * j, 'I', 1)[0]; f2 = lambda o: F(o + 0x20 * i + 2 * j, 'h', 1)[0]; f1 = lambda o: F(o + 0x10 * i + j, 'B', 1)[0]
                count = F(0x6218 + 0x40 * i + 4 * j, 'i', 1)[0]; m = max(min(count, 16), 0); R = zip(F(0x6a18 + 0x400 * i + 0x40 * j, 'I', 16)[:m], F(0xea18 + 0x400 * i + 0x40 * j, 'I', 16)[:m])
                r.append(' '.join(['%s' % s.asked[at], '%d' % size, '%08x %08x %08x' % (f4(0x2018), f4(0x2a18), f4(0x3218)), '%d %d' % (f4(0x3a18), f4(0x16ab8)), '%d %d %d %d %d' % (f1(0x2818), f1(0x4218), f1(0x4418), f1(0x4a18), f1(0x4c18)),
                    '%d %d %d %d' % (f2(0x4618), f2(0x4e18), f2(0x5a18), f2(0x5e18)), '%d' % F(0x5218 + 0x40 * i + 4 * j, 'i', 1)[0], '%d:' % count, ','.join('%x-%x' % x for x in R)])); at += 1
        return r
    def font_names(s, d, at=None, room=40):
        "the names of all fonts as texts count them"
        at = at or s.archive(d); L = s.alloc(8 * room); n = s.put(struct.pack('<IIQ', room, 0, L)); k = s.call(FONT_NAMES, n, s.heap, at, len(d)) & 0xffffffff; return [s.cstr(s.q(L + 8 * i)) for i in range(k)]
    def decode(s, d, size=None):
        "a font file unscrambled, or None"
        a = s.on_end(d + b'\0' * (-len(d) % 4)); r = s.call(LIBRARY + DECODE, a, len(d) if size is None else size); return r and s.bytes(r, len(d) - 8)
