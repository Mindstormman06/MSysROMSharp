# Which file does a request read, and how much memory is set aside for it? Runs the TotK 1.2.1 exe's own
# ares::ResourceUnit::prepareResourceLoad (with prepareSize and CalculateFallbackSize) for every combination of: the file in the
# request's archive, in the romfs, under its compressed name, under its bare name, in the size table; compression flag on or off.
# The devices, the type table lookup and readDecompressedSize are stand-ins that know the case at hand.
# Usage: python loadcases.py <image prefix> <out.txt>     (image: see tools/McLift; pip install unicorn zstandard)
import sys, os, struct, zlib, itertools
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P, zstandard
from ppexe import *

G_ARES = 0x710462eeb8; PREPARE = 0x710087ec18
G_ARCHIVE_DEVICE = 0x710463d260                 # guard of sead::ArchiveFileDevice's type info
LOOKUP, BINDER_EXT, UNLOAD, DECOMPRESSED = 0x71007cbbf0, 0x71007cc658, 0x710076fd90, 0x71008803a0
SUFFIX = ['', '.szs', '.zs', '.mc']; CODEC = {'dummy': 1, 'asb': 2, 'byml': 2, 'sarc': 2, 'bfres': 3, 'bgyml': 0, 'xyz': 0}
BARE, FULL = 0x123, 0x456

class Loader(Exe):
    def __init__(s):
        super().__init__(); u = s.u; ret = code(0xd65f03c0); s.log = []
        for a in (LOOKUP, BINDER_EXT, UNLOAD, DECOMPRESSED): u.mem_write(a, ret)
        for g in (0x710463d260, 0x710463a430, 0x710463a440): u.mem_write(s.q(g), b'\1')
        S = s.sys = s.zero(0x1000); s.w(s.q(G_ARES), S); s.w(S + 0x600, S + 0x5f8); s.w(S + 0x648, S + 0x640)
        f = [s.put(ret) for _ in range(32)]; vt = s.put(struct.pack('<32Q', *f)); s.archive = S + 0x4c8; s.romfs = s.zero(0x100); s.pack = s.zero(0x100)
        for d in (s.archive, s.romfs, s.pack): s.w(d, vt); u.mem_write(d + 0x58, b'\1')
        s.w(S + 0x458, s.romfs)
        s.hook(f[0], lambda d, *a: d if d == s.archive else 0)               # is it an ArchiveFileDevice
        s.hook(f[0x30 // 8], lambda *a: 0)                                   # a look into the archive for a message
        s.hook(f[0xb0 // 8], s._size); s.hook(f[0xc0 // 8], s._exists)
        s.hook(LOOKUP, s._lookup); s.hook(BINDER_EXT, lambda *a: 1); s.hook(UNLOAD, lambda *a: 0); s.hook(DECOMPRESSED, s._decompressed)
        s.types = {c: s.put(b'\0' * 0x20 + struct.pack('<Q', c)) for c in (1, 2, 3)}
        s.base = s.q(s.heap + 0x40); u.ctl_flush_tb()
    def zero(s, n): return s.put(b'\0' * n)
    def hook(s, a, f): s.u.hook_add(UC_HOOK_CODE, lambda u, pc, z, ud: u.reg_write(X[0], f(*[u.reg_read(X[i]) for i in range(4)])), begin=a, end=a)
    def file(s, d, p):
        """Size of a file, or None. The archive device looks into the archive that was put at +0x60."""
        n = s.cstr(s.q(p)); at = s.files['archive' if d == s.archive else 'romfs']
        assert d != s.archive or s.q(d + 0x60) == s.pack
        return at.get(n)
    def _size(s, d, out, p, *a):
        n = s.file(d, p)
        if n is None: return 0
        s.u.mem_write(out, struct.pack('<i', n)); return 1
    def _exists(s, d, out, p, *a): s.u.mem_write(out, bytes([s.file(d, p) is not None])); return 1
    def _lookup(s, m, arc, ext, *a): return s.types.get(CODEC[s.cstr(s.q(ext))], 0)
    def _decompressed(s, m, out, arg, *a):
        if s.file(s.q(arg + 16) or s.romfs, arg + 8) is None: return 0
        s.w(out, FULL + 0x1f & ~0x1f); return 1
    def run(s, path, compressed, archive, files, table):
        s.files = files; s.w(s.heap + 0x40, s.base); U = s.zero(0x400); u = s.u; codec = CODEC[path.split('.')[-1]]
        s.w(s.archive + 0x60, 0)
        if table: s.w(s.sys + 0x5f0, t := s.zero(0x40)); u.mem_write(t + 8, struct.pack('<i', 1)); s.w(t + 0x10, s.put(struct.pack('<Ii', zlib.crc32(path.encode()), table)))
        else: s.w(s.sys + 0x5f0, 0)
        u.mem_write(U + 4, bytes([[0, 2, 4, 8][codec if compressed else 0]])); u.mem_write(U + 8, struct.pack('<I', 0x20 if archive else 0))
        if archive: s.w(U + 0x58, s.pack)
        u.mem_write(U + 0x94, struct.pack('<i', 8)); s.w(U + 0x2d8, s.put(path.encode() + b'\0' * 0xa0)); u.mem_write(U + 0x2e0, struct.pack('<i', 0xa0))
        size = s.call(PREPARE, U) & 0xffffffff
        if not size: return '-'
        # what ResourceUnit::loadFile then reads
        at = 'archive' if s.q(U + 0x58) else 'romfs'; bits = s.b(U + 4) >> 1 & 7; f = path + SUFFIX[{0: 0, 1: 1, 2: 2, 4: 3}[bits]]
        return '%s %s %d' % (at, f, size) if f in files[at] else '-'

if __name__ == '__main__':
    P.load_image(sys.argv[1]); e = Loader(); out = []
    for ext, compressed, archive, table, *there in itertools.product(CODEC, (1, 0), (1, 0), (0, 0x4321), *[(0, 1)] * 4):
        if not archive and (there[0] or there[1]): continue
        path = 'Dir/Name.' + ext; c = CODEC[ext]
        if not c and (there[0] or there[2]): continue
        files = {'archive': {}, 'romfs': {}}
        for (at, name, n), t in zip((('archive', path + SUFFIX[c], 0x99), ('archive', path, BARE), ('romfs', path + SUFFIX[c], 0x99), ('romfs', path, BARE)), there):
            if t: files[at][name] = n
        out.append('\t'.join([path, str(compressed), str(archive), str(table), ''.join(map(str, there)), e.run(path, compressed, archive, files, table)]))
    print(len(out), 'cases', e.unknown); from collections import Counter; print(Counter(l.split('\t')[-1].split(' ')[0] for l in out))
    open(sys.argv[2], 'w', newline='\n').write('# path, compression flag, has an archive, size table entry, then which files exist (archive compressed, archive bare, romfs compressed, romfs bare), and what the exe (1.2.1) reads: device, file, memory. Made by tools/LoadCases/loadcases.py.\n' + '\n'.join(out) + '\n')
