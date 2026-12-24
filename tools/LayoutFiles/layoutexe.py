# Writes down what the exe makes of all menus in all languages, and of their animations: LayoutReference-1.2.1.bin for MSysROMSharp.Verify --layouts.
# layoutexe.py <prefix of the exe> <romfs> <reference>      or: layoutexe.py <prefix> <romfs> - "Title/Title_00 USen" (prints one)
import os, sys, struct, hashlib, time, zlib
from concurrent.futures import ProcessPoolExecutor
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from layouts import *

LANGUAGES = 'JPja USen USes USfr USpt EUen EUes EUfr EUde EUit EUpt EUnl EUru KRko CNzh TWzh'.split()
KINDS = {0x71045d2f90: 'root', 0x71045d2be0: 'pane', 0x71045d2e50: 'picture', 0x71045d2d18: 'parts', 0x71045d3720: 'window', 0x71045d33f0: 'text', 0x71045d22e0: 'shadowtext', 0x71045d2068: 'dynamiccapture',
    0x71045d1cb0: 'align', 0x71045d21a0: 'dynamicpicture', 0x71045d2608: 'bounding', 0x71045d32b8: 'scissor', 0x71045d1ef8: 'capture', 0x71045d2948: 'filterpicture', 0x71045d2aa8: 'filterwindow', 0x71045d35e0: 'vectorgraphics'}
UNIQUE_NAME, ANIMATOR = 0x7100d2d7e0, 0x7100754f3c
def hx(b): return bytes(b).hex()
def floats(b): return b''.join(struct.pack('<I', 0x7fc00000 if i & 0x7fffffff > 0x7f800000 else i) for i in struct.unpack('<%dI' % (len(b) // 4), b)).hex()        # of one that is no number only that, not which one

class Dump(Layouts):
    def raw(s, a, n): return bytes(s.u.mem_read(a, n))
    def at(s, a, f): return struct.unpack('<' + f, s.raw(a, struct.calcsize('<' + f)))
    def name(s, a, n=24): return s.raw(a, n).split(b'\0')[0].decode('utf-8', 'replace')
    def data(s, p):
        """the extra data of a pane, without what the exe adds to it itself"""
        u, bits = s.q(p + 0xa8), s.i(p + 0x60) & 0xffffffff; o = 'bits %x' % (bits & 0x3f)
        if not u: return o + ' none'
        n = s.at(u + 8, 'H')[0]; own = s.b(p + 0x5c) >> 6 & 1
        for i in range(n):
            e = u + 12 + 12 * i; no, do, c, t = s.at(e, 'IIHB')
            if t == 3:
                v, k = s.at(e + do, 'HH')
                for j in range(k):
                    q = e + do + s.i(e + do + 4 + 4 * j); y = s.i(q)
                    if y < 0x10: o += ' system%d=%s' % (y, hx(s.raw(q + 4, s.size(y))))
                continue
            d = s.raw(e + do, c * 4 if t in (1, 2) else c) if c else b''
            o += ' %s:%d=%s' % (s.cstr(e + no) if no else '-', t, hx(d))
        return o
    def size(s, y): return {3: 0x28, 4: 0x78, 6: 0xf8, 1: 0x14}.get(y, 0)
    def texture(s, a): t = s.q(a + 8); return '%04x %s' % (s.at(a, 'H')[0], s.by_address.get(t, '%x' % t if t else '-') + ('' if not t or s.by_address.get(t) and s.exists(s.by_address[t]) else ' missing'))
    def material(s, m):
        if not m: return 'none'
        n, b, c = s.i(m + 0x14), s.i(m + 0x10), s.b(m + 0x49); r = s.q(m + 0x28); at = s.q(m + 0x18); o = '%s %02x ' % (s.name(r, 28), c)
        o += hx(s.raw(s.q(m + 8), 32) if c & 0x28 == 0x28 else s.raw(m + 8, 8)) + ' %x' % (n & 0x3fffff)
        num = lambda w, a, k: w >> a & (1 << k) - 1
        for i in range(num(n, 0, 2)): o += '|' + s.texture(at + 16 * i)
        def part(label, size, count, have):
            nonlocal at
            if count: o_.append('|%s %s' % (label, hx(s.raw(at, size * count))))
            at += size * have
        o_ = []; at += 16 * num(b, 0, 2); part('srt', 20, num(n, 2, 2), num(b, 2, 2)); k = num(n, 4, 2)
        for i in range(k): o_.append('|gen %s %d' % (hx(s.raw(at + 16 * i, 8)), (s.q(at + 16 * i + 8) - s.q(m + 0x18)) if s.q(at + 16 * i + 8) else -1))
        at += 16 * num(b, 4, 2); part('alpha', 8, num(b, 9, 1), num(b, 9, 1)); part('blend', 4, num(b, 10, 2), num(b, 10, 2)); part('indirect', 12, num(b, 12, 1), num(b, 12, 1)); part('stage', 4, num(n, 6, 3), num(b, 6, 3))
        part('proj', 20, num(n, 13, 2), num(b, 13, 2)); part('shadow', 8, num(b, 15, 1), num(b, 15, 1)); part('detail', 28, num(b, 16, 1), num(b, 16, 1)); part('stages', 16, num(n, 6, 3) if num(b, 16, 1) else 0, num(b, 6, 3) if num(b, 16, 1) else 0)
        part('user', 0x74, num(b, 17, 1), num(b, 17, 1)); assert not b >> 18 & 0xf, 'vector graphics'
        return o + ''.join(o_)
    def coords(s, a): return hx(s.raw(s.q(a + 8), 32 * s.b(a + 1))) if s.b(a + 1) else '-'
    def own(s, p, kind):
        if kind in ('picture', 'dynamicpicture', 'filterpicture', 'vectorgraphics'): return ['%s %s %s' % (hx(s.raw(p + 0xe0, 16)), s.coords(p + 0xf0), s.material(s.q(p + 0xd8)))]
        if kind in ('window', 'filterwindow'):
            n = s.b(p + 0x109); f = s.q(p + 0x110); return ['%s %s %02x%02x%02x %s' % (hx(s.raw(p + 0xd2, 16)), hx(s.raw(p + 0xe8, 16)), *s.raw(p + 0x108, 3), s.coords(p + 0xf8)), s.material(s.q(p + 0x118))] + ['frame %d %s' % (s.b(f + 16 * i), s.material(s.q(f + 16 * i + 8))) for i in range(n)]
        if kind == 'align': return [hx(s.raw(p + 0xdc, 3)) + ' ' + hx(s.raw(p + 0xe0, 4))]
        if kind in ('text', 'shadowtext'):
            i, f, t = s.q(p + 0xe0), s.q(p + 0xf0), s.q(p + 0xd8); n, bits = s.at(p + 0x112, 'HH'); lines, chars = s.q(p + 0x138), s.q(p + 0x150); o = '%s font %s ' % (hx(s.raw(p + 0xe8, 8)), next((k for k, v in s.fonts.items() if v == f), '-'))
            o += '%s %04x %02x %s %s ' % (hx(s.raw(p + 0xf8, 16)), bits & ~0x4, s.b(p + 0x116), hx(s.raw(p + 0x118, 4)), hx(s.raw(p + 0x11c, 0x1c))) + '%d %s' % (n, hx(s.raw(t, 2 * n)) if t and n else '-')
            if lines: o += ' lines ' + hx(s.raw(s.q(lines + 8), 64)) + ' ' + hx(s.raw(s.q(lines), 64))
            if chars:
                o += ' letters %s %s' % (hx(s.raw(chars, 8)), hx(s.raw(chars + 0x10, 0x10)))
                for j in range(s.b(chars + 0x12)): q = s.q(chars + 0x20 + 16 * j); k = s.i(chars + 0x28 + 16 * j); c, y, e, u, m, v = s.at(q, 'BBBBHH'); o += ' %d %d %d %s' % (y, k, m, hx(s.raw(q + s.i(q + 8), 12 * m)))
            return [o, 'id %s' % (s.cstr(i) if i else '-') + ' label ' + s.label(p, i), s.material(s.q(p + 0x140))]
        return []
    def label(s, p, i):
        b = s.zero(0x118); s.w(b, b + 0x10); s.word(b + 8, 0, 0x100); r = s.call(UNIQUE_NAME, b, i, p, s.layout); return s.cstr(b + 0x10) if r & 1 else '-'
    def tree(s, p, depth, out):
        kind = KINDS.get(s.q(p), '%x' % s.q(p)); s.panes.append(p); inner = s.q(p + 0xe8) if kind == 'parts' else 0
        out.append('%d %s %s "%s" %02x %02x %02x %s %s %s %s' % (depth, kind, s.name(p + 0xb0, 25), s.name(p + 0xc9, 9), s.b(p + 0x58), s.b(p + 0x5b), s.b(p + 0x5c) & 0xbf, hx(s.raw(p + 0x59, 1)), floats(s.raw(p + 0x30, 24)), floats(s.raw(p + 0x48, 16)), s.data(p)))
        out += ['  ' + x for x in s.own(p, kind)]; before = s.layout
        if inner: s.layout = inner; out.append('  layout ' + s.about(inner))
        h = p + 0x20; c = s.q(h + 8)
        while c != h: s.tree(c - 8, depth + 1, out); c = s.q(c + 8)
        s.layout = before
    def animator(s, a, name): return ' %s@%s/%02x/%d' % (name, hx(s.raw(a + 0x20, 4)), s.b(a + 0x24), s.at(a + 0x38, 'H')[0]) if a else ''
    def about(s, x):
        o = '%s size %s state %02x animators' % (s.cstr(s.q(x + 0x30)), hx(s.raw(x + 0x28, 8)), s.b(x + 0x90)); return o + ''.join(s.animator(s.q(x + 0x60 + 8 * i), n) for i, n in enumerate(('In', 'Out', 'Loop', 'Wait'))) + ' groups' + s.groups(s.q(x + 0x20))
    def groups(s, g):
        if not g: return ' none'
        o = ''; h = g; c = s.q(h + 8) if s.q(h) else h
        while c != h:
            p = c - 8; o += ' %s(' % s.cstr(s.q(p + 0x28)); l = p + 0x18; d = s.q(l + 8); names = []
            while d != l: names.append(s.name(s.q(d + 0x10) + 0xb0, 25)); d = s.q(d + 8)
            o += ' '.join(names) + ')'; c = s.q(c + 8)
        return o
    def lines(s, x):
        s.by_address = {v: k for k, v in s.textures.items()}; s.layout = x; s.panes = []; out = ['layout ' + s.about(x)]; s.tree(s.q(x + 0x18), 0, out); return out

    def control_lines(s):
        """nn::ui2d::ControlSrc: the name of the control and what it calls its panes and animations"""
        for l, name, user, panes, anims, a, b, c, d, u in s.controls:
            texts = lambda t, n: ' '.join('%s' % s.cstr(t + s.i(t + 4 * i)) for i in range(n))
            yield '%s in %s "%s" panes(%s = %s) animations(%s = %s)' % (s.cstr(name), s.cstr(s.q(l + 0x30)), s.cstr(user), ' '.join(s.name(a + 24 * i) for i in range(panes)), texts(c, panes), texts(b, anims), texts(d, anims))
    def animate(s, x, name, out):
        """what an animation of the menu does at its start, in between and at its end: the lines that are no longer the same"""
        a = s.call(ANIMATOR, x, s.text(name), 1); before = s.lines(x)
        if not a: out.append('animation %s: none' % name); return
        n = s.i(a + 0x38) & 0xffff; size = s.at(s.q(a + 0x18) + 8, 'H')[0]; out.append('animation %s size %d ends %d values %d' % (name, size, s.b(a + 0x56), n))
        for f in (0.0, size * 0.37, float(size)):
            s.u.mem_write(a + 0x20, struct.pack('<f', f)); s.call(s.q(s.q(a) + 0x28), a); now = s.lines(x); out.append('at %s' % hx(struct.pack('<f', f))); out += ['%d: %s' % (i, l) for i, (l, o) in enumerate(zip(now, before)) if l != o]; before = now

C = None
def files(d):
    n, data = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 12)[0]; base = 0x20 + 16 * n + 8; r = {}
    for i in range(n): _, at, a, b = struct.unpack_from('<4I', d, 0x20 + 16 * i); q = base + 4 * (at & 0xffffff); r[d[q:d.index(b'\0', q)].decode()] = d[data + a:data + b]
    return r
def start(main, romfs):
    global C
    P.load_image(main); C = Dump(); C.archive = None; C.first = C.q(C.heap + 0x40); C.romfs = romfs
def ready(archive):
    if C.archive != archive: C.archive = archive; C.w(C.heap + 0x40, C.first); C.archive_data = archives(C.romfs)[archive]; b = files(C.archive_data).get('timg/__Combined.bntx', b''); C.exists = lambda n: len(n) > 2 and struct.pack('<H', len(n.encode())) + n.encode() + b'\0' in b; C.at_ = C.put(C.archive_data); C.accessor = C.open(C.at_); C.top = C.q(C.heap + 0x40)
def text(archive, layout, language, animations=()):
    """clean memory for every menu, as nothing may stay behind of the last one"""
    a = C.q(C.heap + 0x40); C.u.mem_write(C.top, bytes(max(a - C.top, 0))); C.w(C.heap + 0x40, C.top); C.textures.clear(); C.fonts.clear(); C.word(C.region, LANGUAGES.index(language)); C.word(C.random, 1, 2, 3, 4)
    x = C.build(C.accessor, layout); out = C.lines(x); out += ['control ' + c for c in C.control_lines()]
    for n in animations: C.animate(x, n, out)
    if animations: C.u.mem_write(C.at_, bytes(C.archive_data))        # animations may write to the extra data of the file
    return out
def archives(romfs, _={}):
    if not _:
        import linkexe; d = romfs + '/UI/LayoutArchive/'; _.update((f.split('.')[0], linkexe.unpacked(d + f)) for f in sorted(os.listdir(d)) if '.blarc' in f)
    return _
def jobs(romfs):
    J = []
    for a, d in archives(romfs).items():
        F = files(d); L = sorted(f[5:-6] for f in F if f.endswith('.bflyt')); N = {l: [] for l in L}
        for f in sorted(F):
            if f.endswith('.bflan'): n = f[5:-6]; l = max((x for x in L if n.startswith(x + '_')), key=len, default=None); assert l, f; N[l].append(n[len(l) + 1:])
        for g in LANGUAGES: J += [(a, l, g, N[l] if g == 'USen' else []) for l in L]
    return J
def work(job):
    a, part = job; out = []
    for l, g, n in part:
        try: ready(a); out.append(('%s/%s %s' % (a, l, g), text(a, l, g, n), None))
        except Exception: import traceback; out.append(('%s/%s %s' % (a, l, g), [], traceback.format_exc()[-900:])); C.archive = None
    return out, sorted(C.unknown)
def key(t): return hashlib.sha256(t.encode()).digest()[:8]

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, romfs, ref = sys.argv[1:4]; t0 = time.time(); J = jobs(romfs)
    if ref == '-':
        n = sys.argv[4]; start(main, romfs); j = next(j for j in J if '%s/%s %s' % j[:3] == n); out, un = work((j[0], [j[1:]])); print(n, *out[0][1], out[0][2] or '', sep='\n'); print(un, file=sys.stderr); sys.exit()
    parts = {}
    for j in J: parts.setdefault((j[0], len(j[3]) > 0, zlib.crc32(j[1].encode()) % 40 if len(j[3]) else j[2]), []).append(j[1:])
    seen = {}; bad = lines = 0; unknown = set()
    with ProcessPoolExecutor(12, initializer=start, initargs=(main, romfs)) as e:
        for out, un in e.map(work, sorted([(k[0], p) for k, p in parts.items()], key=lambda p: -len(p[1]))):
            unknown |= set(un)
            for n, t, why in out:
                if why: bad += 1; print(n, why, flush=True) if bad < 5 else None
                else: assert n not in seen; seen[n] = '\n'.join(t); lines += len(t)
    open(ref, 'wb').write(b''.join(key(k) + key(t) for k, t in sorted(seen.items()))); print('%d failed, %d names, %d lines, %d s' % (bad, len(seen), lines, time.time() - t0), unknown)
