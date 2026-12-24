# Writes down what the exe makes of all shader files: ShaderReference-1.2.1.bin for MSysROMSharp.Verify --shaders.
# shaderexe.py <prefix of the exe> <romfs> <reference>      or: shaderexe.py <prefix> <romfs> - <part of a name> (prints them)
import glob, os, re, sys, time
from concurrent.futures import ProcessPoolExecutor
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from shaders import *
from linkexe import unpacked

C = None
def start(main):
    global C
    P.load_image(main); C = Shaders()
def sarc(d):
    """the files of an archive"""
    h, n = struct.unpack_from('<H', d, 4)[0], struct.unpack_from('<H', d, struct.unpack_from('<H', d, 4)[0] + 6)[0]; data = struct.unpack_from('<I', d, 12)[0]; t = h + 12 + 16 * n + 8
    for i in range(n): _, a, x, y = struct.unpack_from('<4I', d, h + 12 + 16 * i); q = t + 4 * (a & 0xffffff); yield d[q:d.index(b'\0', q)].decode(), d[data + x:data + y]
def particles(d):
    """the shaders of an effect file"""
    for m in re.finditer(b'BNSH\0\0\0\0', d): yield d[m.start():m.start() + struct.unpack_from('<I', d, m.start() + 0x1c)[0]]
def jobs(romfs):
    for f in sorted(glob.glob(romfs + '/Shader/*.bfsha.zs')): yield (f, 'bfsha', None)
    for f in glob.glob(romfs + '/Shader/Appl*.sarc.zs') + glob.glob(romfs + '/Lib/*/*_resource*.sarc.zs'): yield from ((f, 'sharcb', n) for n, _ in sarc(unpacked(f)) if n.endswith('.sharcb'))
    for f in glob.glob(romfs + '/UI/LayoutArchive/*.blarc.zs'): yield (f, 'menu', None)
    E = sorted(glob.glob(romfs + '/Effect/*.esetb.byml.zs')); yield from ((E[i:i + 10], 'effects', None) for i in range(0, len(E), 10))
def short(f): return os.path.basename(f).split('.')[0]
def work(job):
    f, kind, x = job; out = []
    try:
        if kind == 'bfsha':
            if isinstance(x, tuple): C.load(unpacked(f)); return [(short(f), x, [C.part(*x)])], None
            C.load(unpacked(f)); L = [(short(f), (-1, 0), C.head())]; n = list(C.programs)
            for k in range(len(n)): L.append((short(f), (k, -1), C.model(k))); L += [(short(f), (k, i), [C.part(k, i)] if n[k] <= PART else None) for i in range(0, n[k], PART)]
            return L, None
        if kind == 'sharcb': return [(short(f) + '/' + x, 0, C.agl(dict(sarc(unpacked(f)))[x]))], None
        if kind == 'menu':
            d = dict(sarc(unpacked(f)))
            return [(short(f) + '/' + n, 0, g(d[p])) for n, p, g in (('shaders', 'bgsh/__ArchiveShader.bnsh', C.shader_file), ('table', 'bgsh/__ArchiveShader.bushvt', C.table)) if p in d], None
        for e in f:
            for i, d in enumerate(particles(unpacked(e))): out.append(('%s/%d' % (os.path.basename(e).split('.Nin_NX')[0], i), 0, C.shader_file(d)))
        return out, None
    except Exception: import traceback; return out, '%s %s' % (job if kind != 'effects' else 'effects', traceback.format_exc()[-900:])

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, ref = sys.argv[1:4]; t0 = time.time(); J = list(jobs(romfs)); T = {}; bad = 0
    if ref == '-':
        start(main)
        for j in J:
            if j[1] != 'effects' and sys.argv[4] in short(j[0]) + '/' + (j[2] or ''):
                L, why = work(j); print(why or '')
                for n, k, t in L: print(n, k); print(*(t or []), sep='\n')
        print(C.unknown, file=sys.stderr); sys.exit()
    def take(r):
        global bad
        L, why = r
        if why: bad += 1; print(why, flush=True)
        for n, k, t in L: T.setdefault(n, {})[k] = t
    with ProcessPoolExecutor(10, initializer=start, initargs=(main,)) as e:
        first = [j for j in J if j[1] == 'bfsha']; [take(r) for r in e.map(work, first)]
        parts = [(f, 'bfsha', k) for f, _, _ in first for k, t in T[short(f)].items() if t is None]; [take(r) for r in e.map(work, parts + [j for j in J if j[1] != 'bfsha'])]
    S = {n: '\n'.join(x for k in sorted(t) for x in t[k]) for n, t in T.items()}
    open(ref, 'wb').write(b''.join(key(k) + key(t) for k, t in sorted(S.items()))); print('%d failed, %d files, %d lines, %d s' % (bad, len(S), sum(t.count('\n') + 1 for t in S.values()), time.time() - t0))
