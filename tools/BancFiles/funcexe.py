# Runs single functions of the TotK 1.2.1 exe, and of the console's library, for what a map needs: from the name of a map to its files, and the
# sines and cosines of its rotations. BancCheck.cs compares.
# Usage: python funcexe.py <main121> <sdk121.bin> <infos.pickle> <romfs> <out.gz>
import sys, struct, gzip, random
import bancexe as B
from bancexe import *
SUFFIX, LOAD = 0x7100b1e808, 0x7100b229d0      # the suffix in front of the extension; engine::banc::LoadBancEntityAsync

def paths(r):
    folder = lambda: r.choice(['', 'Work/Banc/Scene/', 'Work/Banc/Scene/', 'Banc/Scene/', 'Work/Banc/', 'Work/', 'a.b/', '/', 'x\\', 'Work/Banc/Scene/MainField/Cave/', 'w' * r.randrange(300) + '/', 'Work/Banc/Scene/' + 'd' * r.randrange(260) + '/'])
    name = lambda: r.choice(['', 'A', 'E-4', 'Dungeon001', '.hidden', 'n' * r.randrange(1, 300), 'ア' * r.randrange(1, 60)])
    end = lambda: r.choice(['.bcett.json', '.bcett.json', '.bcett.byml', '.json', '', '.', '.b', '..', '.a.b.c', 'json', '.bcett.json/', '\\a.json'])
    return [folder() + name() + end() for _ in range(4000)]

if __name__ == '__main__':
    start(*sys.argv[1:5]); E = B.E; u = E.u; r = random.Random(5); out = []
    base = E.alloc(0x4000); buf, name = base + 0x1000, base + 0x2000
    def text(a, s): u.mem_write(a, s.encode() + b'\0')
    for p in paths(r):
        L = [p]
        for x in ('_Static', '_Dynamic'):
            u.mem_write(base, bytes(0x1000)); E.w(base, buf); E.word(base + 8, 0, 256); u.mem_write(buf, b'\0'); text(name, p); E.w(base + 0x20, name); text(base + 0x100, x)
            E.call(SUFFIX, base, base + 0x20, base + 0x100, 0); L.append(bytes(u.mem_read(buf, 256)).split(b'\0')[0].hex())
        u.mem_write(base, bytes(0x1000)); unit = base + 0x200; E.w(unit + 0x28, base + 0x400); E.word(unit + 0x30, 0x100); E.w(base + 0x20, name); E.raw = []; E.raw_bytes = None
        E.call(LOAD, unit, base + 0x20, 0); L.append(E.raw_bytes.hex()); out.append('path ' + '\t'.join(L))
    # rotations: every size of number there is, and closely around the angles where the two libraries change their way
    bits = [r.getrandbits(32) for _ in range(20000)] + [struct.unpack('<I', struct.pack('<f', x))[0] + d & 0xffffffff for x in (0, .785398163, 1.57079633, 2.35619449, 3.14159265, 4.71238898, 6.28318531, 120, 2 ** -12, 1e30, float('inf'), -0.0, -.785398163, -3.14159265) for d in range(-300, 300)]
    bits += [struct.unpack('<I', struct.pack('<f', r.uniform(-7, 7)))[0] for _ in range(40000)]
    for a, tag in ((SDK + SINF, 'sin'), (SDK + COSF, 'cos')):
        res = []
        for b in bits: u.reg_write(UC_ARM64_REG_S0, b); E.call(a); res.append(u.reg_read(UC_ARM64_REG_S0) & 0xffffffff)
        out.append(tag + ' ' + ' '.join('%x:%x' % x for x in zip(bits, res)))
    assert not E.unknown - HARMLESS, E.unknown
    with gzip.GzipFile(sys.argv[5], 'wb', mtime=0) as f: f.write('\n'.join(out).encode())
    print(len(out) - 2, 'paths,', len(bits), 'angles')
