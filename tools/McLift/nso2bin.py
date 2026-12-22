# Unpacks a Switch NSO (TotK exefs/main) and applies its relocations, as the loader would at base
# 0x7100000000. Writes <out>.bin (relocated image) and <out>.imports.json (import name -> GOT offsets).
# Usage: python nso2bin.py <exefs/main> <out prefix>      (needs: pip install lz4)
import struct, sys, json, lz4.block
d = open(sys.argv[1], 'rb').read()
fl = struct.unpack_from('<I', d, 0xC)[0]
segs = []
for i, (h, fs) in enumerate([(0x10, 0x60), (0x20, 0x64), (0x30, 0x68)]):
    fo, mo, sz = struct.unpack_from('<III', d, h)
    raw = d[fo:fo + struct.unpack_from('<I', d, fs)[0]]
    if fl & (1 << i): raw = lz4.block.decompress(raw, uncompressed_size=sz)
    segs.append((mo, raw))
bss = struct.unpack_from('<I', d, 0x3C)[0]
img = bytearray(max(mo + len(r) for mo, r in segs) + bss)
for mo, r in segs: img[mo:mo + len(r)] = r
mod0 = struct.unpack_from('<I', img, 4)[0]
assert img[mod0:mod0 + 4] == b'MOD0'
dyn = mod0 + struct.unpack_from('<i', img, mod0 + 4)[0]
tags = {}
o = dyn
while True:
    t, v = struct.unpack_from('<qQ', img, o); o += 16
    if t == 0: break
    tags.setdefault(t, []).append(v)
symtab, strtab = tags[6][0], tags[5][0]
imports = {}
def apply(off, sz):
    for i in range(off, off + sz, 24):
        r_off, info, add = struct.unpack_from('<QQq', img, i)
        typ, sym = info & 0xffffffff, info >> 32
        if typ == 0x403:  # R_AARCH64_RELATIVE
            struct.pack_into('<Q', img, r_off, 0x7100000000 + add)
        elif typ in (0x401, 0x402, 0x101):  # GLOB_DAT, JUMP_SLOT, ABS64
            st_name, _, _, st_shndx, st_value, _ = struct.unpack_from('<IBBHQQ', img, symtab + sym * 24)
            n = img[strtab + st_name:img.index(0, strtab + st_name)].decode()
            if st_shndx != 0: struct.pack_into('<Q', img, r_off, 0x7100000000 + st_value + add)
            else: imports.setdefault(n, []).append(r_off)
apply(tags[7][0], tags[8][0])
apply(tags.get(23, [0])[0], tags.get(2, [0])[0])
open(sys.argv[2] + '.bin', 'wb').write(img)
json.dump(imports, open(sys.argv[2] + '.imports.json', 'w'))
print('image 0x%x bytes, %d imports' % (len(img), len(imports)))
