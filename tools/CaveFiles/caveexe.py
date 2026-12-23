# Loads the files of the caves and every .vsts of the game with the code of the TotK 1.2.1 exe itself (see cave.py), and writes down what comes out.
# Usage: python caveexe.py <main121> <sdk121.bin> <romfs> <CaveReference-1.2.1.bin> [every nth file]
#        python caveexe.py <main121> <sdk121.bin> <romfs> - <part of a name>       (prints the text)
# A name of the reference is the path of the file, as the exe asked for it; for a page of a cave, of its .chunk or .quad.
import time, glob, zstandard
from concurrent.futures import ProcessPoolExecutor
from cave import *
from terexe import Folder, key

CHUNK_DATA, QUAD_DATA, GPU_ADDRESS = 0x71008f9934, 0x7100900120, 0x71046173d0
SIZE = {'MainField': 10000., 'MinusField': 10000.}
# the parts of the world that change with the story (VolumeStats/WorldParam/MainField.game__vstats__WorldParam.bgyml): (game data, only a default, from, to)
PARTIALS_OF_WORLD = [('SageOfGerudo_IsAfter_DungeonFind_Exp', 0, (0, 0, 14), (1, 0, 15)), ('SageOfGerudo_IsAfter_DungeonBossDead_Exp', 0, (2, 0, 13), (2, 0, 14)), ('SageOfSoul_HiddenStairsAppear', 0, (12, 0, 12), (12, 0, 12)),
    ('HyruleCastleIncident_Equal_DefeatBlackZelda_Exp', 1, (0, 0, 0), (0, 0, 0)), ('SageOfGerudo_Equal_DefenseStart_ForKorokPresence_Exp', 1, (0, 0, 0), (0, 0, 0)), ('MainChallenge_PlacementHyruleCastleVisible', 1, (0, 0, 0), (0, 0, 0))]

class Rand:
    "the same numbers in the C# check"
    def __init__(s, seed): s.s = seed & 0xffffffffffffffff
    def __call__(s, n): s.s = (s.s * 0x5851F42D4C957F2D + 0x14057B7EF767814F) & 0xffffffffffffffff; return (s.s >> 33) % n

def words(b, step, keep):
    "of records of step bytes, the first bytes that are kept"
    return b''.join(b[i:i + keep] for i in range(0, len(b), step))
def cave_text(C, path, d):
    ok, valid, folder = C.cave(path, d); out = ['cave %d %d %s' % (ok, valid, folder or '-')]
    if not ok or not valid: return '\n'.join(out)
    at = C.q(C.handle + 8); h = lambda o: C.i(at + o); pages = h(0xac); nodes = h(0x6c)
    if nodes:                                                               # ChunkedMeshMgr::updateDynamicData: what is drawn of a node, and of one that is drawn as a part of its parent
        parent = {}
        for i in range(nodes):
            a, b = struct.unpack('<ii', C.bytes(at + h(0x70) + 8 * i, 8))
            for k in range(a, b): parent[k] = i
        slots = C.put(struct.pack('<%dI' % (pages + 1), *range(pages + 1))); state = C.put(struct.pack('<QQQQ', C.handle, 0, pages, slots)); materials = C.put(b''.join(struct.pack('<4I4Q', 0, 0, 0, 0, i, 0, 0, 0) for i in range(pages + 1)))
        for near in (1, 0):
            L = [(i, 0, 0.) for i in range(nodes)] if near else [(i, p, 1000.) for i, p in sorted(parent.items())]
            if not L: continue
            inst = C.put(b''.join(struct.pack('<QiiiiiI8f', state, 7, i, p, 0, 0, 0, *[dist] * 8) for i, p, dist in L)); m = C.alloc(0xa00); group = C.put(struct.pack('<5i', 0, 0, len(L), 0, 0)); most = 300 * len(L)
            C.w(m + 0x38, inst); C.w(m + 0x78, C.alloc(0x60 * len(L))); C.w(m + 0x98, C.alloc(0x30 * most)); C.u.mem_write(m + 0xa0, struct.pack('<II', most, 0)); C.w(m + 0x5a8, group); C.u.mem_write(m + 0x5b4, struct.pack('<I', 1))
            C.u.mem_write(m + 0x928, struct.pack('<I', pages + 1)); C.w(m + 0x930, materials); C.call(CHUNK_DATA, m, C.put(b'\0\0\1' + bytes(13))); n = C.i(m + 0xa4); draws = C.bytes(C.q(m + 0x98), 0x30 * n)
            # of a draw: the page, the instance, where its indices begin, how many there are, and for a whole node the kind
            text = b''.join(draws[k:k + 4] + draws[k + 0x1c:k + (0x2a if near else 0x28)] for k in range(0, len(draws), 0x30))
            out.append('%s %d %s %d %s' % ('nodes' if near else 'octants', len(L), sha(words(C.bytes(C.q(m + 0x78), 0x60 * len(L)), 0x60, 0x38)), n, sha(text)))
    nodes = h(0xf8)
    if nodes:                                                               # SetupQuadStreams
        pages = h(0x138); slots = C.put(struct.pack('<%dI' % (pages + 1), *range(pages + 1))); table = C.put(b''.join(struct.pack('<I', i) for i in range(256))); lods = C.put(struct.pack('<16I', *range(16)))
        C.w(GPU_ADDRESS, C.put(struct.pack('<Q', C.none))); gpu = C.put(b''.join(struct.pack('<9Q', 0, 0, i, 0, 0, 0, i, 0, 0) for i in range(pages + 1))); a, b = [], []; H = at + 0xe4
        for first in range(0, nodes, 20000):
            last = min(first + 20000, nodes); t = C.q(C.heap + 0x40)
            n = sum(max(0, y - (x & 0xfffffff)) for x, y in struct.iter_unpack('<II', C.bytes(at + h(0x104) + 8 * first, 8 * (last - first)))); A = C.put(struct.pack('<QQ', C.alloc(0x30 * n), 0)); B = C.put(struct.pack('<QQ', C.alloc(0x18 * n), 0))
            I = C.put(struct.pack('<Q', C.put(b''.join(struct.pack('<8I', 0, 0, i, i, 0, 0, 0, 0) for i in range(first, last)))) + bytes(8)); state = C.put(struct.pack('<4Q', 0, 0, 0, slots))
            args = [H, 0, at + h(0xf4), 0, at + h(0x104), 0, at + h(0x10c), 0, 0, at + h(0x12c), state, 9, 0, table, A, B, I, 0, last - first, gpu, lods]
            # the instances are counted from the first of these nodes, but name their node themselves
            C.stack(args[8:]); C.call(QUAD_DATA, *args[:8]); a.append(C.bytes(C.q(A), 0x30 * n)); b.append(C.bytes(C.q(B), 0x18 * n)); C.u.mem_write(t, bytes(C.q(C.heap + 0x40) - t)); C.w(C.heap + 0x40, t)
        a, b = b''.join(a), b''.join(b); out.append('quads %d %d %s %s' % (nodes, len(a) // 0x30, sha(words(a, 0x30, 8) + b''.join(a[k + 0x18:k + 0x30] for k in range(0, len(a), 0x30))), sha(b)))
    return '\n'.join(out)

def bounding_text(C, d): L, box, on = C.bounding(d); return '\n'.join(['bounding %s | %s %d' % (' '.join(str(len(x) // 48) for x in L), hexes(box), on)] + [sha(x) for x in L])
def grass_texts(C, scene, size, blocks):
    "every unit of the scene there is, nine at a time"
    C.grass(scene, size); C.grass_at(0, 0, 0, 1); out = []; box = struct.unpack('<3f3i3f', C.bytes(C.g + 0x1c8, 36)); nx, nz = box[3], box[5]; head = 'grid %s' % hexes(C.bytes(C.g + 0x1c8, 0x30)); out.append(('GrassStats/' + scene, head))
    for bx, bz in blocks if blocks is not None else []:
        if bx >= nx or bz >= nz: continue
        C.grass(scene, size); C.asked = []
        for f, on, state, now, want, data, n, _ in C.grass_at(box[6] + 250 * (bx + 1.5), 0, box[8] + 250 * (bz + 1.5)):
            if now[0] < 0 or not now[0] // 3 * 3 == bx or not now[2] // 3 * 3 == bz: continue
            path = 'GrassStats/%s/X%d_Z%d__%d_%d.vsts' % (scene, now[0] // 2, now[2] // 2, now[0] % 2, now[2] % 2); assert path in C.asked, path
            if C.files.get(path + '.zs') is None: continue
            flags, material = C.grass_cells(f, now[0], now[2]) if on & 1 else (b'', b''); out.append((path, 'grass %d %d %x %s %s' % (on, state, n, sha(flags), sha(material))))
    return out, (nx, nz)
def points(C, area, base, R):
    "places in an area: some at random, and some that are found by going down its tree"
    L = [struct.unpack('<Q', C.bytes(area + 0x78 + 8 * k, 8))[0] for k in range(8)]
    for i in range(24):
        if i < 6: yield tuple(b + R(264) - 4 for b in base); continue
        at = 0; p = [0, 0, 0]; going = True
        for k in range(8):
            w = C.i(L[k] + 4 * at) & 0xffffffff if going else 0; have = [c for c in range(8) if w >> c & 1]
            if have: c = have[R(len(have))]; at = (w >> 8) + bin(w & (1 << c) - 1).count('1')
            else: going = False; c = R(8)
            for a in range(3): p[a] |= (c >> a & 1) << 7 - k
        yield tuple(b + x for b, x in zip(base, p))
def unit_text(C, x, z, name):
    flags, state = C.load_unit(x, z); out = ['unit %d %d' % (flags, state)]
    if not flags & 1: return '\n'.join(out)
    A = C.areas(); out.append('areas %d %s' % (len(A), sha('\n'.join(C.area_text(a) for a in A).encode()))); R = Rand(len(name) * 1000003 + x * 1009 + z); P = []; mark = C.q(C.heap + 0x40); O = b''; hits = 0
    for a in A:
        if not C.q(a + 0x78): continue
        p = list(points(C, a, struct.unpack('<3i', C.bytes(a + 0x20, 12)), R)); r = C.put(bytes(0x40 * len(p))); q = C.put(b''.join(struct.pack('<3iI', *t, 0) for t in p)); C.many(AREA_QUERY, a, [(r + 0x40 * i, q + 16 * i) for i in range(len(p))])
        b = C.bytes(r, 0x40 * len(p)); hits += sum(b[i] & 1 for i in range(0, len(b), 0x40)); O += b; P.append(p[-1]); C.u.mem_write(mark, bytes(C.q(C.heap + 0x40) - mark)); C.w(C.heap + 0x40, mark)
    out.append('found %d %s' % (hits, sha(O))); O = []
    for i, p in enumerate(P):
        q = C.put(struct.pack('<3f', *[v + .25 for v in p])); r = C.alloc(0x40); O.append('%d %s' % (C.call(UNIT_QUERY, C.unit, r, q, i & 3) & 1, C.bytes(r, 0x34).hex())); C.w(C.heap + 0x40, mark); C.u.mem_write(mark, bytes(0x100))
    out.append('at %d %s' % (len(O), sha('\n'.join(O).encode()))); return '\n'.join(out)
def world_texts(C, scene, units, mask=0):
    out = []
    if units is None: C.world('Banc/GameBancParam/' + scene if scene else None); return [('VolumeStats/' + (scene or 'MainField'), 'world %d %s' % (C.valid(), C.world_text()))]
    for x, z in units:
        C.world('Banc/GameBancParam/' + scene if scene else None, mask, PARTIALS_OF_WORLD)
        path, part = C.unit_path(x, z)
        if C.files.get(path + '.zs') is not None: out.append((path, unit_text(C, x, z, path) + '\npart %d' % (part if part < 1 << 31 else -1)))
    return out

def start(main, library, root):
    global C, romfs; P.load_image(main); nvn.load_sdk(library); romfs = root; C = Caves(); C.blank = b'\0'; C.files = Folder(root); C.stack_hook()
unpacked = lambda p: zstandard.ZstdDecompressor().decompress(open(p, 'rb').read(), max_output_size=1 << 28)
def work(job):
    kind, *a = job
    try:
        if kind == 'cave': return job, [(a[0], cave_text(C, a[0], open(romfs + '/' + a[0], 'rb').read()))], None
        if kind == 'pages':
            r = []
            for path, c in a[0]: ok, m, n = C.page(path.endswith('.quad'), c, path); assert C.asked == [path]; r.append((path, 'page %d %d %s' % (ok, n, sha(C.bytes(m, n)))))
            return job, r, None
        if kind == 'bounding': return job, [(p, bounding_text(C, unpacked(romfs + '/' + p + '.zs'))) for p in a[0]], None
        if kind == 'grass': return job, grass_texts(C, *a)[0], None
        if kind == 'world': return job, world_texts(C, *a), None
    except Exception as e: import traceback; return job, [], traceback.format_exc()[-900:]

def jobs_of(romfs):
    rel = lambda p: p.replace('\\', '/')[len(romfs) + 1:]; cut = lambda L, n: [L[i:i + n] for i in range(0, len(L), n)]; J = []
    for p in sorted(glob.glob(romfs + '/Cave/cave017/**/C.crbin', recursive=True)):
        J.append(('cave', rel(p))); c = struct.unpack('<I', open(p, 'rb').read(16)[12:])[0]
        J += [('pages', [(rel(q), c) for q in g]) for g in cut(sorted(glob.glob(p + '.*/*')), 20)]
    J += [('bounding', [rel(p)[:-3] for p in g]) for g in cut(sorted(glob.glob(romfs + '/CaveBounding/*/*.zs')), 20)]
    for s in sorted(os.listdir(romfs + '/GrassStats')):
        J.append(('grass', s, SIZE.get(s, 10000.), None)); J += [('grass', s, SIZE.get(s, 10000.), g) for g in cut([(x, z) for x in range(0, 42 if s in SIZE else 9, 3) for z in range(0, 42 if s in SIZE else 9, 3)], 4)]
    main = lambda p: tuple(int(v[1:]) for v in os.path.basename(p)[:-8].split('_'))
    for s in [None] + sorted(x for x in os.listdir(romfs + '/VolumeStats') if x not in ('MainField', 'WorldParam')):
        J.append(('world', s, None)); units = [main(p) for p in sorted(glob.glob('%s/VolumeStats/%s/X*.zs' % (romfs, s or 'MainField')))]; J += [('world', s, g) for g in cut(units, 4)]
    for i, (n, *_) in enumerate(PARTIALS_OF_WORLD): J += [('world', None, g, 1 << i) for g in cut([main(p) for p in sorted(glob.glob('%s/VolumeStats/MainField/%s/X*.zs' % (romfs, n)))], 4)]
    return J

if __name__ == '__main__':
    main, library, romfs, out = sys.argv[1:5]; J = jobs_of(romfs); t0 = time.time()
    if out == '-':
        start(main, library, romfs)
        for j in J:
            if sys.argv[5] in str(j) or len(j) > 3 and j[0] == 'world' and any(p[0] in sys.argv[5] and j[3] >> i & 1 for i, p in enumerate(PARTIALS_OF_WORLD)):
                _, r, why = work(j); print(why or '')
                for k, t in r:
                    if sys.argv[5] in k: print(k); print(t)
        sys.exit()
    every = int(sys.argv[5]) if len(sys.argv) > 5 else 1; J = J[::every]; b = b''; seen = {}; bad = 0
    with ProcessPoolExecutor(6, initializer=start, initargs=(main, library, romfs)) as e:
        for job, r, why in e.map(work, J, chunksize=2):
            if why: bad += 1; print(str(job)[:200], why, flush=True) if bad < 6 else None
            for k, t in r:
                if k in seen: assert seen[k] == t, k; continue
                seen[k] = t; b += key(k) + key(t)
    open(out, 'wb').write(b); print('%d of %d jobs failed, %d names, %d s' % (bad, len(J), len(seen), time.time() - t0))
