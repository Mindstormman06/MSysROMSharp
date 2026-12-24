# Writes down what the TotK 1.2.1 exe makes of the smaller kinds of files, for "MSysROMSharp.Verify --small".
#   python smallexe.py <image prefix> <romfs> <reference file>            a hash of the text of every file
#   python smallexe.py <image prefix> <romfs> - <part of a name>          the text
import glob, time, random
from concurrent.futures import ProcessPoolExecutor
from small import *
sys.path.insert(0, os.path.join(HERE, '..', 'ParamSchema'))
C = None
def start(main):
    global C, Z
    import zstandard; P.load_image(main); C = Small(os.path.join(os.path.dirname(main), 'sdk121.bin')); d = open(ROMFS + '/Pack/ZsDic.pack.zs', 'rb').read(); d = zstandard.ZstdDecompressor().decompress(d, 1 << 26)
    Z = [zstandard.ZstdDecompressor(), *[zstandard.ZstdDecompressor(dict_data=zstandard.ZstdCompressionDict(x)) for x in files(d).values()]]
def files(d):
    """the files of an archive"""
    h = struct.unpack_from('<H', d, 4)[0]; n = struct.unpack_from('<H', d, h + 6)[0]; data = struct.unpack_from('<I', d, 12)[0]; t = h + 12 + 16 * n + 8; out = {}
    for i in range(n): _, a, x, y = struct.unpack_from('<4I', d, h + 12 + 16 * i); q = t + 4 * (a & 0xffffff); out[d[q:d.index(b'\0', q)].decode()] = d[data + x:data + y]
    return out
def get(name):
    p = ROMFS + '/' + name
    if os.path.exists(p): return open(p, 'rb').read()
    d = open(p + '.zs', 'rb').read()
    for z in Z:
        try: return z.decompress(d, 1 << 28)
        except Exception: pass
    raise Exception('unpack ' + name)
names = lambda pattern: sorted(os.path.relpath(f, ROMFS).replace('\\', '/').removesuffix('.zs') for f in glob.glob(ROMFS + '/' + pattern))
spot = lambda t: (t * 7919 % 48000 / 4 - 6000, t * 104729 % 40000 / 4 - 5000)       # places all over the world, in steps of 25 cm

def heights(n):
    d = get(n); a = C.file(d); return ['%s' % ' '.join(C.heights(a, *spot(t)) for t in range(i, i + 50)) for i in range(0, 300, 50)]
def forest(n):
    m = n.split('/')[1]; k = ('MainField', 'MinusField').index(m); g = lambda L: [get('Forest/%s/%s.blwp' % (m, x)) for x in L]; models = [['Tree%d' % i for i in range(4)], ['Tree4'] + ['Tree5_%d' % i for i in range(8)]][k]
    L = C.forest(k, *g(['TreeInfo']), g([['Default', 'RitoSnow', 'RitoNotSnow'], ['Default']][k]), g(models))
    for x in models: L += [x] + C.model(int(x[4]), *g([x]))
    for t in range(400): x, z = spot(t); p = (x, (t * 613 % 5000) - 1500 if k == 0 else -(t * 613 % 3500) + 100, z); L.append('at %s' % C.cell(k, p, 0.5 + t % 7 / 4))
    return L
def areas(n):
    C.world([get('Ecosystem/FieldMapArea/%s.beco' % x) for x in ('Sky', 'Ground', 'Cave', 'MinusField')], files(get('Pack/Bootup.Nin_NX_NVN.pack'))['WorldMgr/AreaHeight/MainField.beco']); L = []
    for t in range(6000): x, z = spot(t); L.append('area ' + ' '.join('%04x' % (C.area(x, z, k) >> 16) for k in range(5)))
    for t in range(4000): x, z = spot(t); L.append('sky ' + C.sky((x, t * 613 % 4000 / 2 - 300, z), (150, 60, 400)[t % 3]))
    return L
def blueprint(n):
    d = get(n); L = ['valid %d' % C.blueprint(d)]
    for i in range(12): b = bytearray(d); b[i] ^= (1, 0x10, 0x80)[len(L) % 3]; L.append('with byte %d changed: %d' % (i, C.blueprint(bytes(b))))
    return L
def module():
    if 'module_' not in C.__dict__:
        def exists(n): return get(n) if os.path.exists(ROMFS + '/' + n + '.zs') else None
        C.cull(files(get('Pack/Bootup.Nin_NX_NVN.pack'))['System/GameCull/CullModuleParam/Default.game__cull__ModuleParam.bgyml'], exists); C.all_caves = C.caves(); C.seen((120, 50, -1700)); C.hold()      # 0 is both the first square and "nothing yet", so the exe doesn't load that file if it comes first
def seen(L, *a, **k):
    asked, id, cell, found = C.seen(*a, **k); L.append('%s %d cell %d %d %d %d: %d %s' % (' '.join(asked) or 'same', id, cell[3], *cell[:3], len(found), hx(b''.join(struct.pack('<QB', *f) for f in found))))
def cull(n):
    module(); C.held = {}; L = []; k = int(n.split(' ')[1]); below = k >= 0x140; sq = k % 0x140
    if k < 0x280:
        x, z = (sq // 4 % 10 - 5) * 1000 + 500 * (sq & 1), (sq // 40 - 4) * 1000 + 500 * (sq >> 1 & 1)
        for t in range(12): f = t % 4 == 3; y = t * 613 % 3000 + 0.5; seen(L, (x + t * 7919 % 2000 / 4 + .125, (y if f else -y) if below else y, z + t * 104729 % 2000 / 4 + .125), forced=(1 + below) * f)
    else:
        i, o, on, instance = C.all_caves[k - 0x400]; L.append('on %d' % on)
        for t in range(12): seen(L, tuple(o[j] + (t * (7919, 613, 104729)[j] % 2200) / 4 - 25 for j in range(3)), cave=instance)
    return L
def special(n):
    module(); C.held = {}; L = []
    for t in range(400): seen(L, (-4525 + t * 7919 % 4800 / 4 - 600, 250 + t * 613 % 4000 / 4 - 500, 3570 + t * 104729 % 4800 / 4 - 600), types=1 << t % 4 if t % 5 else 0xffff)
    return L
KINDS = [('UI/Map/HeightMap/*', heights), ('Preload/*', lambda n: C.preload(get(n))), ('Game/DestructiblePiece/*', lambda n: C.pieces(get(n))), ('Forest/*/TreeInfo*', forest), ('Ecosystem/FieldMapArea/Sky*', areas), ('Game/BluePrint/CombinedActorInfo/*', blueprint), ('-', cull), ('-', special)]

def work(job):
    k, n = job
    try: C.reset(); return n, '\n'.join(KINDS[k][1](n)), None
    except Exception: import traceback; return n, '', '%s: %s' % (n, traceback.format_exc()[-700:])
if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, ROMFS, ref = sys.argv[1:4]; t0 = time.time(); J = [(k, n) for k, (p, _) in enumerate(KINDS) for n in names(p)]; J += [(len(KINDS) - 2, 'Cull %d' % i) for i in [*range(0x280), *range(0x400, 0x4fd)]] + [(len(KINDS) - 1, 'Cull special')]
    if ref == '-':
        start(main)
        for j in J:
            if sys.argv[4] in j[1]: n, t, why = work(j); print(n, why or ''); print(t)
        print(C.unknown, file=sys.stderr); sys.exit()
    os.environ['SMALL_ROMFS'] = ROMFS
    with ProcessPoolExecutor(10, initializer=start, initargs=(main,)) as e: R = list(e.map(work, J, chunksize=4))
    for n, t, why in R:
        if why: print(why)
    open(ref, 'wb').write(b''.join(key(n) + key(t) for n, t, w in sorted(R) if not w)); print('%d files, %d failed, %d lines, %d s' % (len(R), sum(1 for r in R if r[2]), sum(t.count('\n') + 1 for _, t, _ in R), time.time() - t0))
else: ROMFS = os.environ.get('SMALL_ROMFS')
