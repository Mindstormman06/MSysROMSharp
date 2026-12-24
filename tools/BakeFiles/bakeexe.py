# Writes down what the TotK 1.2.1 exe makes of the baked light files, for "MSysROMSharp.Verify --bake".
#   python bakeexe.py <image prefix> <romfs> <reference file>            a hash of the text of every file
#   python bakeexe.py <image prefix> <romfs> - <file name>               the text
#   python bakeexe.py <image prefix> <romfs> cases <reference> <cases>   changes files, and does the same with them
import os, sys, struct, hashlib, glob, time, gzip, random
from concurrent.futures import ProcessPoolExecutor
sys.dont_write_bytecode = True; HERE = os.path.dirname(os.path.abspath(__file__)); [sys.path.insert(0, os.path.join(HERE, '..', d)) for d in ('LinkFiles', 'SmallFiles')]
from small import *
import smallexe as S
P.HEAP_SIZE = 0x10000000
C = None

class Bake(Links):
    def __init__(s):
        super().__init__(); s.res = s.zero(0x40); vt = s.zero(0x200); s.w(s.res, vt)      # the archive
        s.w(vt, s.stub(lambda o, *_: o)); s.w(vt + 0x30, s.stub(s.member)); s.hook(0x7100c265f4, lambda *_: s.res); s.shaders = s.zero(0x100); s.w(s.q(0x7104635300), s.shaders); s.hold()
    def stub(s, f): a = s.put(code(0xd503201f, 0xd65f03c0)); s.hook(a, f); return a
    def member(s, o, name, size, *_): s.asked = s.cstr(s.q(name)); return s.data if s.asked == 'bkdat.byaml' else 0
    def read(s, d):
        s.data = s.put(d + bytes(16)); r = s.zero(0x60); s.call(0x71010c0dd0, r, s.data, len(d), s.heap)
        if s.i(r + 0x28) != 1: return ['refused']
        L = ['external %d' % (s.i(r + 0x2c) & 1)]
        for i in range(s.i(r + 0x30)):
            e = s.q(r + 0x38) + 0x88 * i; names = [s.cstr(p) for p in s.addresses(s.q(e + 0x78), s.i(e + 0x70))]; n = s.i(e + 0x48); L.append('element type %d space %d textures %s models %d materials %d of %d' % (s.i(e + 0x18), s.i(e + 0x10), names, n, s.i(e + 0x80), s.i(e + 0x84)))
            for k in range(n):
                m = s.mem(s.q(e + 0x50) + 0x38 * k, 0x38); count, mats = struct.unpack_from('<IxxxxQ', m, 0x10); first, original, guid, name = struct.unpack_from('<iiQQ', m, 0x20); L.append('model %s %s first %d of %d' % (s.cstr(guid), s.cstr(name), first, original))
                for j in range(count): b = s.mem(mats + 0x20 * j, 0x20); L.append('%s %d %d %s' % (hexes(b[:16]), *struct.unpack_from('<2i', b, 16), s.cstr(struct.unpack_from('<Q', b, 24)[0])))
            cap = s.i(e + 0x34); keys = struct.unpack('<%dQ' % cap, s.mem(s.q(e + 0x20), 8 * cap)); index = struct.unpack('<%dI' % cap, s.mem(s.q(e + 0x28), 4 * cap)); L.append('found ' + hx(b''.join(struct.pack('<QI', *x) for x in sorted(zip(keys, index)) if x[0])))
            t = s.zero(16 * max(s.i(e + 0x84), 0) + 16); at = s.put(struct.pack('<Q', t))
            if s.i(e + 0x84) > 0:
                if not s.call(0x71010c15ec, e, at) & 1: return ['refused']
                L.append('table %s' % hx(s.mem(t, s.q(at) - t)))
        return L
    def mem(s, a, n): return bytes(s.u.mem_read(a, n))

def start(main, romfs):
    global C
    S.ROMFS = romfs; S.start(main); C = Bake()
def member(n): return S.files(S.get(n))['bkdat.byaml']
def work(n):
    try: C.reset(); return n, '\n'.join(C.read(member(n))), None
    except Exception: import traceback; return n, '', '%s: %s' % (n, traceback.format_exc()[-600:])
def case(job):
    seed, n = job; r = random.Random(seed); d = bytearray(member(n)); t = seed % 4
    for _ in range(1 + r.randrange(3)):
        i = r.randrange(16, len(d)) & ~3
        if t == 0: d[r.randrange(len(d))] = r.randrange(256)
        elif t == 1: d[i:i + 4] = d[(k := r.randrange(16, len(d)) & ~3):k + 4].ljust(4, b'\0')
        elif t == 2: d[i:i + 4] = struct.pack('>I', r.choice((0, 1, 2, 3, 4, 5, 6, 8, 0xffffffff, 0x3f800000, 0xbf800000)))
        else: i = r.randrange(16, min(len(d), 400)); d[i] = r.choice((0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0xa0, 0xc0, 0xc1, 0xd1, 0xd2, 0xd3, 0xff))
    try: C.reset(); return n, bytes(d), '\n'.join(C.read(bytes(d)))
    except Exception as e: return n, bytes(d), 'stops ' + str(e)[:60]
if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, ref = sys.argv[1:4]; t0 = time.time(); S.ROMFS = romfs
    if ref == '-': start(main, romfs); C.asked = ''; print('\n'.join(C.read(member(sys.argv[4])))); print(C.unknown, file=sys.stderr); sys.exit()
    J = S.names('Bake/Scene/*') + S.names('Bake/Model/*')
    if ref == 'cases':
        small = [n for n in J if os.path.getsize(romfs + '/' + n + '.zs') < 900]; r = random.Random(5); jobs = [(i, r.choice(small)) for i in range(3000)]
        with ProcessPoolExecutor(10, initializer=start, initargs=(main, romfs)) as e: R = [x for x in e.map(case, jobs, chunksize=50) if x[2].isprintable() or not any(c in x[2] for c in ('\ufffd', '\\x'))]      # names that are no text any more can't be compared as text
        with gzip.GzipFile(sys.argv[5], 'wb', mtime=0) as f:
            for i, (n, d, t) in enumerate(R): f.write(struct.pack('<I', len(d)) + d)
        open(sys.argv[4], 'wb').write(b''.join(key(t) if not t.startswith('stops') else bytes(8) for n, d, t in R)); print(len(R), 'cases', sum(t == 'refused' for *_, t in R), 'refused', sum(t.startswith('stops') for *_, t in R), 'stop the exe', '%d s' % (time.time() - t0)); sys.exit()
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, romfs)) as e: R = list(e.map(work, J, chunksize=30))
    for n, t, why in [x for x in R if x[2]][:5]: print(why)
    open(ref, 'wb').write(b''.join(key(n) + key(t) for n, t, w in sorted(R) if not w)); print('%d files, %d failed, %d refused, %d lines, %d s' % (len(R), sum(1 for r in R if r[2]), sum(r[1] == 'refused' for r in R), sum(t.count('\n') + 1 for _, t, _ in R), time.time() - t0))
