# Finds the names behind the hashes of the parameter archives (AAMP) of the scenes and of the filters of the menus, for src/MSysROMSharp/Param/AglNames-1.2.1.txt.
#   python aglnames.py <image prefix> <romfs> <output>
# The exe has few of the names as text. Mostly the compiler has turned "the hash of this name" into one crc32b instruction for each letter; the letters are in the code.
import os, sys, re, bisect, struct, zlib
import numpy as np
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, os.path.join(HERE, '..', 'SmallFiles'))
import smallexe, sceneexe
main, romfs, output = sys.argv[1:4]; d = open(main + '.bin', 'rb').read(); w = np.frombuffer(d[:len(d) & ~3], dtype='<u4')
# the letters in the code, function by function; a function begins where a call leads
at = np.nonzero((w & 0xffe0fc00) == 0x1ac04000)[0]; code = int(at[-1]) + 1000; calls = np.nonzero((w[:code] & 0xfc000000) == 0x94000000)[0]; to = (w[calls] & 0x3ffffff).astype(np.int64); to = np.where(to >= 1 << 25, to - (1 << 26), to)
F = [0] + sorted(set(int(x) * 4 for x in calls + to if 0 < x < code)); spans = {}; found = {}
for i in at:
    a=int(i)*4; j=bisect.bisect_right(F,a)-1; spans[F[j]]=F[j+1] if j+1<len(F) else a+4000
for s,e in spans.items():
    R={}; M={}; B={}      # constants, strings by register, stack
    for a in range(s,e,4):
        x=int(w[a//4]); rd=x&31; rn=x>>5&31; rm=x>>16&31
        if (x&0xffe0fc00)==0x1ac04000:
            base='' if R.get(rn)==0xffffffff else M.get(rn); c=R.get(rm); t=base+chr(c&255) if base is not None and c is not None else None; R.pop(rd,None); M.pop(rd,None)
            if t is not None:
                M[rd]=t
                h=zlib.crc32(t.encode('latin1')); found[h]=t
        elif (x&0x7f800000)==0x52800000: R[rd]=(x>>5&0xffff)<<(16*(x>>21&3)); M.pop(rd,None)
        elif (x&0x7f800000)==0x12800000: R[rd]=~((x>>5&0xffff)<<(16*(x>>21&3)))&0xffffffff; M.pop(rd,None)
        elif (x&0x7fe0ffe0)==0x2a0003e0:      # mov wd, wm
            for T in (R,M):
                if rm in T: T[rd]=T[rm]
                else: T.pop(rd,None)
        elif (x&0x7f800000)==0x32000000 and rn==31:     # orr wd, wzr, #imm
            n=x>>22&1; imms=x>>10&63; immr=x>>16&63; ln=(n<<6|(~imms&63)).bit_length()-1
            if ln>0:
                size=1<<ln; ones=(imms&(size-1))+1; r=immr&(size-1); v=(1<<ones)-1; v=(v>>r|v<<(size-r))&((1<<size)-1); k=v
                for q in range(size,32,size): k|=v<<q
                R[rd]=k&0xffffffff; M.pop(rd,None)
        elif (x&0xbfc00000)==0xb9000000 and rn==31: B[x>>10&0xfff]=(R.get(rd),M.get(rd))
        elif (x&0xbfc00000)==0xb9400000 and rn==31:
            c,t=B.get(x>>10&0xfff,(None,None)); R.pop(rd,None); M.pop(rd,None)
            if c is not None: R[rd]=c
            if t is not None: M[rd]=t
        elif (x&0xffc00000) in (0x29000000,): B[x>>15&0x7f]=(R.get(rd),M.get(rd)); B[(x>>15&0x7f)+1]=(R.get(x>>10&31),M.get(x>>10&31))
        elif (x&0xffc00000)==0x29400000 and rn==31:
            for r,o in ((rd,0),(x>>10&31,1)):
                c,t=B.get((x>>15&0x7f)+o,(None,None)); R.pop(r,None); M.pop(r,None)
                if c is not None: R[r]=c
                if t is not None: M[r]=t
        elif (x&0x0e000000)==0x0e000000: pass
        elif (x&0x1c000000)!=0x14000000 and (x&0x0a000000)!=0x08000000:      # anything else that writes a register
            R.pop(rd,None); M.pop(rd,None)
        elif (x&0x3f000000) in (0x39000000,0x38000000) and x>>22&3: R.pop(rd,None); M.pop(rd,None)

# the text in the exe, also with numbers
text = {}
def add(x, sure=False):
    if x == 'ReflectionsPreDelayTimeN': return      # the end of a longer text, by chance with the hash of PointLightRig0
    h = zlib.crc32(x.encode()); text[h] = x if sure else text.get(h, x)
strings = sorted({m.group()[:-1].decode() for m in re.finditer(rb'[\x20-\x7e]{1,60}\0', d)})
for x in strings:
    for i in range(1, min(len(x), 25)): add(x[i:])
    if '%' in x:
        for n in range(64):
            try: add(x % n)
            except Exception: break
    elif len(x) <= 40 and x.replace('_', '').isalnum() and x[0].isalpha():
        for n in range(10): add(x + str(n))
for x in strings: add(x, True)
# the hashes in the files
hashes = set()
def walk(b):
    u = lambda a: struct.unpack_from('<I', b, a)[0]; ref = lambda o, f: (o + ((u(f) & 0xffff) << 2), u(f) >> 16)
    def group(a):
        hashes.add(u(a)); p, n = ref(a, a + 4); hashes.update(u(p + 8 * i) for i in range(n))
    def lists(a):
        hashes.add(u(a)); p, n = ref(a, a + 4); q, m = ref(a, a + 8); [lists(p + 12 * i) for i in range(n)]; [group(q + 8 * i) for i in range(m)]
    lists(0x30 + u(0x14))
sceneexe.open_romfs(romfs)
for n in ('Env/GameScene.Nin_NX_NVN.genvb', 'Shader/ApplicationPackage.Nin_NX_NVN.release.sarc'):
    for b in smallexe.files(smallexe.get(n)).values():
        if bytes(b[:4]) == b'AAMP': walk(bytes(b))
for b in smallexe.files(smallexe.files(smallexe.get('Pack/UIMultiFilter.pack'))['UI/MultiFilter.sarc']).values(): walk(bytes(b))
names = {h: found.get(h) or text.get(h) for h in hashes if h in found or h in text}; left = hashes - set(names)
for x in sorted({re.sub(r'\d+$', '', v) for v in names.values()} | set(names.values())):
    for n in range(3000):
        for t in (x + str(n), x + '_%d' % n, x + '%02d' % n, x + '%03d' % n, x + '%04d' % n):
            h = zlib.crc32(t.encode())
            if h in left: names[h] = t
open(output, 'w', newline='\n', encoding='utf-8').write('\n'.join(sorted(names.values())) + '\n'); print(len(names), 'names,', len(hashes) - len(names), 'hashes without:', *('%08x' % h for h in sorted(hashes - set(names))[:9]))
