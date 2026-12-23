# Finds which map files a scene loads, by running the TotK 1.2.1 exe on every GameBancParam of the romfs:
#   game::scene::component::BancLoadMgr::setup (0x7100ed3214, with initializeOutputPlacemarks), loadBanc (0x7100b12aa0) for the
#   main field and the one below, loadDynamicBancEntitiesByPos (0x7100b1cf84) for a walk over the map and for each large dungeon.
# The documents are the exe's own objects (../ParamSchema/ppref.py). Instead of loading a map, it notes the entity and the path.
# BancCheck.cs makes the same text; the reference has the first 8 bytes of its sha256 for each scene, sorted by path.
# Usage: python sceneexe.py <image prefix> <documents.pkl from ../ParamSchema/collect.py> <reference.bin> [processes]
#        python sceneexe.py <image prefix> <documents.pkl> --text <resource path>...
import sys, os, struct, hashlib, pickle, multiprocessing
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppref
from ppref import *

MODULE, GMD, FAKE_FLAG = 0x710462fce0, 0x710462e3d8, 0x71007aab98
CTOR, SETUP, LOAD, BY_POS, SKY_BASE, CAVE_BASE = 0x710130227c, 0x7100ed3214, 0x7100b12aa0, 0x7100b1cf84, 0x7102802b2c, 0x7102802b60
ACTOR_INDEX, LOAD_DOCUMENT, REQUEST, REQUEST_IMPL, REQUEST_ASYNC, TRY_REQUEST, TRY_REQUEST2, LARGE = 0x7100abd750, 0x71007a395c, 0x7100b1f974, 0x7100b1ad9c, 0x7100b1b018, 0x71019571d8, 0x71019572b0, 0x7100b23450
UNLOAD, INVALIDATE, COMPONENT, TO_ALL_CORES, TRY_LOAD, ARCHIVE, NO_ARCHIVE, WAKE = 0x7100b1dcb4, 0x7100b1e508, 0x7100b2361c, 0x7101054b28, 0x710076f8f0, 0x710091ee94, 0x710091fcf0, 0x7101956f4c
IDLE = [UNLOAD, INVALIDATE, COMPONENT, TO_ALL_CORES, TRY_LOAD, ARCHIVE, NO_ARCHIVE, WAKE]
ENTITIES, SIZE = 0x400, 0xf200
EVENTS = {'_ZN2nn2os20InitializeLightEventEPNS0_14LightEventTypeEbNS0_14EventClearModeE', '_ZN2nn2os16SignalLightEventEPNS0_14LightEventTypeE'}      # between threads

def fl(b): return ' '.join('%08x' % v for v in struct.unpack('<%dI' % (len(b) // 4), b))

class Scene:
    def __init__(s, r, docs):
        s.r = r; s.docs = docs; u = r.u; s.loads = []; s.miss = set(); s.flag = 0
        for a in IDLE: u.mem_write(a, code(0xd2800000, 0xd65f03c0))
        for a in (REQUEST, REQUEST_IMPL, REQUEST_ASYNC, TRY_REQUEST, TRY_REQUEST2, LARGE, LOAD_DOCUMENT, FAKE_FLAG, ACTOR_INDEX): u.mem_write(a, code(0xd65f03c0))
        reg = lambda i: u.reg_read(X[i])
        def note(entity, path):
            def on(u, a, z, ud): s.loads.append((reg(entity) & 0xffffffff, r.cstr(r.q(reg(path))))); u.reg_write(X[0], 1)
            return on
        def document(u, a, z, ud):
            p = resource_path(r.cstr(r.q(reg(2 - 1)))); d = r.docs.get(p, 0); r.w(reg(8), d)
            if not d and p and p not in r.absent: s.miss.add(p)
        def flag(u, a, z, ud): u.mem_write(reg(1), bytes([reg(2) & 0xffffffff == s.flag]))
        def actor(u, a, z, ud): s.far.append(r.cstr(r.q(reg(1)))); u.reg_write(X[0], 0xffffffff)      # the actor that is drawn in place of a far island
        for a, f in ((ACTOR_INDEX, actor), (REQUEST, note(1, 3)), (REQUEST_IMPL, note(1, 6)), (REQUEST_ASYNC, note(1, 4)), (TRY_REQUEST, note(1, 3)), (TRY_REQUEST2, note(1, 3)), (LARGE, note(0, 2)), (LOAD_DOCUMENT, document), (FAKE_FLAG, flag)):
            u.hook_add(UC_HOOK_CODE, f, begin=a, end=a)
        u.ctl_flush_tb()
        r.reset()

    def make(s, d):
        r = s.r; m = r.alloc(SIZE); r.u.mem_write(m, b'\0' * SIZE); name = r.put(b'\0' * 16); scene = r.put(b'\0' * 0x100); r.call(CTOR, m, name, scene)
        module = r.put(b'\0' * 0x200); r.w(r.q(MODULE), module); r.w(module + 0x28, d); r.w(module + 0x140, ENTITIES); r.w(module + 0x148, r.put(b'\0' * 0x2e0 * ENTITIES)); r.w(r.q(GMD), r.put(b'\0' * 0x200)); [r.w(r.q(a), r.put(b'\0' * 0x200)) for a in (0x710462f748, 0x710462e3c8)]; s.far = []
        s.loads.clear(); r.call(SETUP, m); return m

    def text(s, path):
        r = s.r
        if not r.room(): r.reset()
        while True:
            d = r.load(path, s.docs.get); s.miss = set(); m = s.make(d)
            if not s.miss: break
            for p in sorted(s.miss): r.load(p, s.docs.get)
        i = lambda o: r.i(m + o); o = []; mem = r.u.mem_read; n = [i(0x3d88), i(0x3d98), i(0x3da8), i(0x3db8)]
        small = r.q(m + 0xecf8); o.append('main %s | %d %d %d %d %d %d | minus %d below %08x | small %s' % (r.cstr(r.q(m + 0x20)), *(i(0xed00 + 4 * k) for k in range(6)), i(0xed30) >> 11 & 1, i(0xc520) & 0xffffffff, r.cstr(r.q(small + 0x38)) if small else '-'))
        for k, at in enumerate((0x3d90, 0x3da0, 0x3db0, 0x3dc0)):
            for j in range(n[k]):
                p = r.q(m + at) + 0x60 * j; b = bytes(mem(p, 0x60)); o.append('place %d %s %s %d %02x' % (k, r.cstr(r.q(p + 8)), fl(b[0x10:0x54]), b[0x58], b[0x59]))
        o.extend('far ' + f for f in s.far)
        def run(title, f, *a): s.loads.clear(); x = r.call(f, *a); o.append(title); o.extend(' %d %s' % l for l in s.loads); return x
        doc = r.alloc(16); r.w(doc, d); at = r.alloc(16)
        def pos(x, z): r.u.mem_write(at, struct.pack('<3f', x, 0, z))
        pos(0, 0)
        for main in (1, 0): run('static %d' % main, LOAD, m, main, 1, at, 0)
        if n[0]: o.append('sky %d %d' % (r.call(SKY_BASE, m, n[0] - 1, 0) & 0xffffffff, r.call(SKY_BASE, m, n[0] - 1, 1) & 0xffffffff))
        if n[1]: o.append('cave %d %d' % (r.call(CAVE_BASE, m, n[1] - 1, 0) & 0xffffffff, r.call(CAVE_BASE, m, n[1] - 1, 1) & 0xffffffff))
        if not r.cstr(r.q(m + 0x20)) and i(0xed10) > 1 and i(0xed14) > 1:
            x0, z0, ux, uz, c, w = (i(0xed00 + 4 * k) for k in range(6))
            # a walk with small and large steps, over the edges too; the cells depend on where it was before
            for k in range(90):
                x = x0 + ux * ((k * 0.13 + (k % 7) * 0.05) % (c + 1) - 0.5); z = z0 + uz * ((k * 0.11 + (k % 5) * 0.07) % (w + 1) - 0.5); main = k % 3 != 2
                pos(x, z); run('at %s %d' % (fl(bytes(mem(at, 12))), main), BY_POS, m, doc, at, int(main)); o.append(' %d %d' % (i(0xed18), i(0xed1c)))
            for j in range(n[3]):
                s.flag = struct.unpack_from('<I', mem(r.q(m + 0x3dc0) + 0x60 * j + 0x50, 4))[0]
                r.u.mem_write(m + 0xc2c0, b'\xff' * 4); r.u.mem_write(m + 0xed41, b'\0')      # not in a dungeon before
                if s.flag: run('dungeon %d' % j, BY_POS, m, doc, at, 1)
            s.flag = 0
        return '\n'.join(o)

def begin(prefix, schema, docs):
    global S
    ppref.init(prefix, schema, docs); S = Scene(ppref.E, ppref.DOCS)
def work(p):
    try: return p, S.text(p), S.r.unknown - EVENTS
    except Exception as e: return p, None, repr(e) + ' ' + str(S.r.why)

if __name__ == '__main__':
    prefix, docs = sys.argv[1:3]; schema = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt')
    if sys.argv[3] == '--text':
        begin(prefix, schema, docs); sys.stdout.reconfigure(encoding='utf8')
        for p in sys.argv[4:]: print(S.text(p))
        sys.exit('calls the runner does not know: %s' % S.r.unknown if S.r.unknown - EVENTS else 0)
    names = sorted(k for k in pickle.load(open(docs, 'rb')) if k.endswith('.game__banc__GameBancParam.bgyml')); out = {}
    with multiprocessing.Pool(int(sys.argv[4]) if len(sys.argv) > 4 else 6, begin, (prefix, schema, docs)) as pool:
        for p, t, unknown in pool.imap_unordered(work, names):
            if t is None or unknown: sys.exit('%s: %s' % (p, unknown))
            out[p] = hashlib.sha256(t.encode()).digest()[:8]
    open(sys.argv[3], 'wb').write(b''.join(out[p] for p in names)); print(len(names), 'scenes')
