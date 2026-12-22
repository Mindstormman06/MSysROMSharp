# Gathers every parameter document (.bgyml) of a romfs, loose or in a pack, for ppref.py: a pickled {resource path: bytes}.
# Stops if two packs hold different files under one name, since the check goes by name.
# Usage: python collect.py <romfs> <out.pkl> [processes]
# Needs: pip install zstandard
import sys, os, glob, struct, pickle, time
from concurrent.futures import ProcessPoolExecutor
import zstandard

def sarc(d):
    ho, = struct.unpack_from('<H', d, 4); do, = struct.unpack_from('<I', d, 12); n, = struct.unpack_from('<H', d, ho + 6); names = ho + 0xc + 16 * n + 8
    for i in range(n):
        _, a, s, t = struct.unpack_from('<4I', d, ho + 0xc + 16 * i); p = names + 4 * (a & 0xffff); yield d[p:d.index(b'\0', p)].decode(), d[do + s:do + t]
def plain(f): return zstandard.ZstdDecompressor().decompress(open(f, 'rb').read(), max_output_size=1 << 28)
def packs(a):
    romfs, files = a; z = zstandard.ZstdDecompressor(dict_data=zstandard.ZstdCompressionDict(dict(sarc(plain(os.path.join(romfs, 'Pack', 'ZsDic.pack.zs'))))['pack.zsdic'])); out = {}
    for f in files:
        try: d = z.decompress(open(f, 'rb').read(), max_output_size=1 << 28)
        except zstandard.ZstdError: d = plain(f)
        for n, b in sarc(d):
            if n.endswith('.bgyml') and out.setdefault(n, b) != b: raise Exception('%s: different contents' % n)
    return out

if __name__ == '__main__':
    t = time.time(); romfs = sys.argv[1]; docs = {}
    files = sorted(f for f in glob.glob(os.path.join(romfs, 'Pack', '**', '*.pack.zs'), recursive=True) if 'ZsDic' not in f)
    with ProcessPoolExecutor(int(sys.argv[3]) if len(sys.argv) > 3 else 10) as p:
        for out in p.map(packs, [(romfs, files[i::40]) for i in range(40)]):
            for n, b in out.items():
                if docs.setdefault(n, b) != b: raise Exception('%s: different contents' % n)
    for r, _, fs in os.walk(romfs):
        for f in fs:
            if f.endswith('.bgyml'): q = os.path.join(r, f); docs[os.path.relpath(q, romfs).replace('\\', '/')] = open(q, 'rb').read()
    pickle.dump(docs, open(sys.argv[2], 'wb')); print(len(docs), 'documents, %d MiB, %.0fs' % (sum(map(len, docs.values())) >> 20, time.time() - t))
