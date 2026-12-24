# Lets the console's own library read and play the vibrations, for "MSysROMSharp.Verify --rumble".
#   python rumbleexe.py <image prefix> <sdk121.bin> <romfs> <output .gz>
# Run: nn::hid::VibrationPlayer (SetVibrationFileAddress, Play, OnNextSampleRequired) with ParseVibrationFile and RetrieveVibrationValue.
# The output has for each case the file, and what the library makes of it: the error, or the head, the values, and what it plays.
import os, sys, struct, random, gzip
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path[:0] = [os.path.join(HERE, '..', x) for x in ('TextureFiles', 'SmallFiles', 'SceneFiles')]
import nvn, smallexe, sceneexe
from nvn import *
main, sdk, romfs, output = sys.argv[1:5]; P.load_image(main); nvn.load_sdk(sdk); sceneexe.open_romfs(romfs); files = smallexe.files(smallexe.get('Rumble/Common.bnvib.sarc'))
S = nvn.Console(); f = lambda n: SDK + next(a for k, a in nvn.symbols.items() if k.startswith(n))
PLAYER, SET, PLAY, NEXT = map(f, ('_ZN2nn3hid15VibrationPlayerC1', '_ZN2nn3hid15VibrationPlayer23SetVib', '_ZN2nn3hid15VibrationPlayer4PlayEv', '_ZN2nn3hid15VibrationPlayer20OnNext'))
mem, value, player = S.alloc(0x4000), S.alloc(0x40), S.alloc(0x400)
def run(d):
    S.u.mem_write(mem, bytes(0x2000)); S.u.mem_write(mem, d); S.u.mem_write(player, bytes(0x400)); S.call(PLAYER, player)
    try: r = S.call(SET, player, mem, len(d)) & 0xffffffff
    except Exception: return None
    if r: return struct.pack('<I', r)
    head = S.bytes(player + 0x60, 0x20); n = struct.unpack_from('<I', head, 0xc)[0]; at = struct.unpack_from('<I', d)[0] + 8
    if at + 4 * n > len(d) or n > 4000: return None
    S.call(PLAY, player); out = b''
    for _ in range(3 * n + 60): S.call(NEXT, player, value, 0); out += S.bytes(value, 16) + S.bytes(player + 0x3a, 1)
    return struct.pack('<I', 0) + head + struct.pack('<I', len(out) // 17) + out
cases = [bytes(b) for b in files.values()]; R = random.Random(1); small = [c for c in cases if len(c) < 200]; loops = [c for c in cases if c[0] == 12][:4]
for i in range(600):
    b = bytearray(R.choice(small + loops)); b = b[:300] if len(b) > 300 else b
    if i % 3 == 0 and b[0] == 12: struct.pack_into('<I', b, 16, len(b) - 20)
    if i % 5 == 0: b = bytearray(struct.pack('<IHHIIi', 16, 3, 200, *sorted((R.randrange(0, 9), R.randrange(0, 9))), R.randrange(-1, 5)) + struct.pack('<I', 32) + R.randbytes(32))
    for _ in range(R.randrange(0, 3)):
        k = R.randrange(0, 20)
        if k < len(b): b[k] = R.choice((0, 1, 2, 3, 4, 5, 8, 12, 13, 16, 20, 200, 255, b[k] ^ 1))
    if R.randrange(6) == 0: b = b[:R.randrange(24, len(b) + 1)] if len(b) > 24 else b
    cases.append(bytes(b))
with gzip.GzipFile(output, 'wb', mtime=0) as z:
    n = [0, 0, 0]
    for c in cases:
        r = run(c); n[0 if r is None else 1 if len(r) == 4 else 2] += 1
        if r is not None: z.write(struct.pack('<I', len(c)) + c + struct.pack('<I', len(r)) + r)
print(n[2], 'read,', n[1], 'refused,', n[0], 'read outside of the file or crash (left out)')
