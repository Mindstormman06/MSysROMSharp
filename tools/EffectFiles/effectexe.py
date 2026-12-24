# Writes down what the exe makes of all effect files: EffectReference-1.2.1.bin for MSysROMSharp.Verify --effects.
# effectexe.py <prefix of the exe> <romfs> <reference>      or: effectexe.py <prefix> <romfs> - <name of a file> (prints one)
import glob, os, sys, time
from concurrent.futures import ProcessPoolExecutor
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from effects import *
from linkexe import unpacked

C = None
def start(main):
    global C
    P.load_image(main); C = Effects()
def text(d):
    at = d.find(b'VFXB    '); ok = C.load(d, at)
    if not ok: return ['refused']
    out = C.lines(); ids = set()
    n, sets = C.i(C.r + 0x558), C.q(C.r + 0x430)
    for i in range(n):
        for k in range(C.at(sets + 0x28 * i + 0x20, 'H')[0]):
            q = C.q(C.q(sets + 0x28 * i + 8) + 0x400 * k); ids |= {C.q(q + 0xf98 + 0x18 * j) for j in range(6)}
    return out + ['texture %x %s' % (i, C.texture(i) or '-') for i in sorted(ids | {0, 1})]
def work(files):
    out = []
    for f in files:
        try: out.append((os.path.basename(f).split('.Nin_NX')[0], text(unpacked(f)), None))
        except Exception: import traceback; out.append((os.path.basename(f), [], traceback.format_exc()[-900:]))
    return out, sorted(C.unknown)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, ref = sys.argv[1:4]; t0 = time.time(); F = sorted(glob.glob(romfs + '/Effect/*.esetb.byml.zs'), key=os.path.getsize, reverse=True)
    if ref == '-': start(main); out, un = work([f for f in F if os.path.basename(f).startswith(sys.argv[4] + '.Nin')]); print(*out[0][1], out[0][2] or '', sep='\n'); print(un, file=sys.stderr); sys.exit()
    seen = {}; bad = lines = 0; unknown = set()
    with ProcessPoolExecutor(12, initializer=start, initargs=(main,)) as e:
        for out, un in e.map(work, [[f] for f in F[:60]] + [F[i:i + 12] for i in range(60, len(F), 12)]):
            unknown |= set(un)
            for n, t, why in out:
                if why: bad += 1; print(n, why, flush=True) if bad < 5 else None
                else: assert n not in seen; seen[n] = '\n'.join(t); lines += len(t)
    open(ref, 'wb').write(b''.join(key(k) + key(t) for k, t in sorted(seen.items()))); print('%d failed, %d names, %d refused, %d lines, %d s' % (bad, len(seen), sum(t == 'refused' for t in seen.values()), lines, time.time() - t0), unknown)
