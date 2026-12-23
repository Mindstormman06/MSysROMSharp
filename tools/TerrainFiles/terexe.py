# Loads the game's terrain with the code of the TotK 1.2.1 exe itself (see terrain.py), and writes down what comes out.
# Usage: python terexe.py <main121> <sdk121.bin> <romfs> <TerrainReference-1.2.1.bin> [every nth archive]
#        python terexe.py <main121> <sdk121.bin> <romfs> - <scene> [part of the path of an archive]       (prints the text)
# A name of the reference is the path of the scene, or the scene and the archive the exe asked for.
import time, glob
from concurrent.futures import ProcessPoolExecutor
from terrain import *

key = lambda t: hashlib.sha256(t.encode()).digest()[:8]
class Folder:
    def __init__(s, root): s.root = root
    def get(s, k): p = s.root + '/' + k; return open(p, 'rb').read() if os.path.exists(p) else None
def start(main, library, root):
    global T, romfs, scene; P.load_image(main); nvn.load_sdk(library); romfs = root; T = Terrain(); T.files = Folder(root); scene = None
def requests(T):
    "one area for each archive: (area, image info)"
    seen = set()
    for i in T.infos():
        flags = struct.unpack('<I', T.bytes(i + 6, 4))[0]; level = flags >> 13 & 3; files = flags >> 15 & 1; at = T.b(i + 1)
        for a in T.areas():
            b = T.bytes(a, 16); path, mask = struct.unpack('<2I', b[8:]); k = (i, b[0] & 15, path >> 2 * level) if files else (i, b[0] & 15)
            if mask >> at & 1 and k not in seen: seen.add(k); yield a, i
def image_text(T, area, info):
    "what the exe made of a request: the files it asked for, and each image as the resource's parse function left it"
    r, L = T.load_image(area, info); w = struct.unpack('<8I', T.bytes(info + 0x10, 32)); n = ((w[5] + w[6] - 1) // w[6]) * w[6] + w[7]
    return ['image %s %d %d %s' % (T.cstr(area + 0x40), T.b(info), r, ' '.join(T.asked) or '-')] + ['%s %d %s' % (T.cstr(a + 0x40), n, sha(T.bytes(p, n))) for a, p, _ in L]
def work(job):
    global scene; name, first, step = job; path = 'TerrainArc/' + name
    try:
        if scene != name: scene = None; assert T.load_scene(path, open('%s/%s.tscb' % (romfs, path), 'rb').read()); scene = name
        if step == 0: return job, [(path + '.tscb', '\n'.join(T.scene_text()))], len(list(requests(T))), None
        out = []
        for a, i in list(requests(T))[first::step]:
            t = image_text(T, a, i); out.append(('%s#%s' % (path, T.asked[0] if T.asked else t[0]), '\n'.join(t)))
        return job, out, len(out), None
    except Exception as e: scene = None; return job, [], 0, '%s %r' % (e, T.asked)

if __name__ == '__main__':
    main, library, romfs, out = sys.argv[1:5]
    if out == '-':
        start(main, library, romfs); name = sys.argv[5]
        if len(sys.argv) < 7: print(work((name, 0, 0))[1][0][1]); sys.exit()
        work((name, 0, 0))
        for a, i in requests(T):
            t = image_text(T, a, i)
            if sys.argv[6] in t[0]: print(*t, sep='\n')
        sys.exit()
    t0 = time.time(); every = int(sys.argv[5]) if len(sys.argv) > 5 else 1; names = [os.path.basename(p)[:-5] for p in sorted(glob.glob(romfs + '/TerrainArc/*.tscb'))]; b = b''; asked = set(); bad = 0; count = 0
    with ProcessPoolExecutor(6, initializer=start, initargs=(main, library, romfs)) as e:
        jobs = []
        for job, r, n, why in e.map(work, [(n, 0, 0) for n in names]):
            if why: bad += 1; print(job, why)
            for k, t in r: b += key(k) + key(t); count += 1
            parts = n // 200 + 1; jobs += [(job[0], i * every, parts * every) for i in range(parts)]
        for job, r, n, why in e.map(work, jobs):
            if why: bad += 1; print(job, why, flush=True)
            for k, t in r: b += key(k) + key(t); asked.add(k.split('#')[1]); count += 1
    open(out, 'wb').write(b); L = {'TerrainArc/%s/%s' % (n, os.path.basename(p)) for n in names for p in glob.glob('%s/TerrainArc/%s/*.ta.zs' % (romfs, n))}
    print('%d loads, %d failed, %d of the %d archives asked for, %d s' % (count, bad, len(L & asked), len(L), time.time() - t0)); print('asked for but not there:', len([a for a in asked - L if not a.startswith('image')]))
