# Has the TotK 1.2.1 exe put together every actor of the romfs (actorexe.py), each from ResidentCommon, its own pack and the romfs, and
# writes a hash of the text form that ActorCheck.cs also makes: what is in each slot, the initialization order and steps, the
# blackboard tables, every file asked for, and the game parameters.
# Usage: python reference.py <image prefix> <romfs> <out.bin> [processes] [every nth chunk]
#        python reference.py <image prefix> <romfs> --text <actor>...
import sys, os, struct, hashlib, multiprocessing, time
import zstandard
from actorexe import *
P.HEAP_SIZE = 0x10000000

def sarc(d):
    ho, = struct.unpack_from('<H', d, 4); do, = struct.unpack_from('<I', d, 12); n, = struct.unpack_from('<H', d, ho + 6); names = ho + 0xc + 16 * n + 8
    for i in range(n):
        _, a, s, t = struct.unpack_from('<4I', d, ho + 0xc + 16 * i); p = names + 4 * (a & 0xffff); yield d[p:d.index(b'\0', p)].decode(), d[do + s:do + t]
def packs(romfs):
    read = lambda p: open(os.path.join(romfs, 'Pack', p), 'rb').read(); size = dict(max_output_size=1 << 28)
    z = zstandard.ZstdCompressionDict(dict(sarc(zstandard.ZstdDecompressor().decompress(read('ZsDic.pack.zs'), **size)))['pack.zsdic']); d = zstandard.ZstdDecompressor(dict_data=z)
    return lambda name: dict(sarc(d.decompress(read(name + '.pack.zs'), **size)))
def loose(romfs):
    """The parameter documents of the romfs that are in no pack."""
    return {os.path.relpath(os.path.join(d, f), romfs).replace(os.sep, '/') for d, _, l in os.walk(romfs) for f in l if f.endswith('.bgyml')}
class Files:
    """The game looks in the cache of ResidentCommon, then in the actor's pack, then in the romfs."""
    def __init__(s, pack): s.pack = pack
    def __contains__(s, p): return p in RESIDENT or p in s.pack or p in LOOSE
    def get(s, p):
        if p in RESIDENT: return RESIDENT[p]
        return s.pack[p] if p in s.pack else open(os.path.join(ROMFS, p), 'rb').read() if p in LOOSE else None
def init(prefix, romfs, documents):
    global E, READ, RESIDENT, NAMES, LOOSE, ROMFS
    LOOSE = documents; ROMFS = romfs
    load_image(prefix); schema = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt')
    E = ActorExe(ppref.read_schema(schema)); READ = packs(romfs); RESIDENT = READ('ResidentCommon'); NAMES = names(romfs)
def names(romfs): return sorted(f[:-8] for f in os.listdir(os.path.join(romfs, 'Pack', 'Actor')) if f.endswith('.pack.zs'))
def actor(name):
    files = Files(READ('Actor/' + name)); E.allowed = files; return E.text(E.assemble(name, files.get))
def run(r):
    out = []; bad = []; refused = []
    for n in NAMES[r[0]:r[1]]:
        try: t = actor(n); out.append(hashlib.sha256(t.encode()).digest()[:8]); t.startswith('made') or refused.append(n)
        except Exception as e: out.append(bytes(8)); bad.append((n, str(e))); E.reset(); E.loading = []; E.on = None
    return r[0], b''.join(out), bad, refused, E.unknown

if __name__ == '__main__':
    prefix, romfs, out = sys.argv[1:4]
    if out == '--text':
        init(prefix, romfs, loose(romfs)); sys.stdout.reconfigure(encoding='utf8')
        for n in sys.argv[4:]: print(actor(n))
        sys.exit()
    t = time.time(); procs = int(sys.argv[4]) if len(sys.argv) > 4 else 12; step = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    N = names(romfs); C = 100; todo = [(k, min(k + C, len(N))) for k in range(0, len(N), C)][::step]
    o = bytearray(8 * len(N)); bad = []; refused = []; unk = set()
    with multiprocessing.Pool(procs, init, (prefix, romfs, loose(romfs))) as pool:
        for k, b, f, r, x in pool.imap_unordered(run, todo): o[8 * k:8 * k + len(b)] = b; bad += f; refused += r; unk |= x
    for n, e in sorted(bad)[:30]: print('FAIL', n, e)
    if step == 1: open(out, 'wb').write(hashlib.sha256('\n'.join(N).encode()).digest() + o)
    print(sum(b - a for a, b in todo), 'actors,', len(bad), 'failed,', len(refused), 'not made', sorted(refused)[:10], unk, '%.0fs' % (time.time() - t))
