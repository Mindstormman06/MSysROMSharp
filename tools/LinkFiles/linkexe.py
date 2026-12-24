# Writes down what the exe makes of all users of both link files, of the tables of properties and of the parameters: LinkReference-1.2.1.bin for MSysROMSharp.Verify --links.
# linkexe.py <prefix of the exe> <the console's library (nnSdk), unpacked> <romfs> <reference>      or: linkexe.py <prefix> <library> <romfs> - "E 508aa150" (prints one)
import os, sys, struct, hashlib, time, zstandard
from concurrent.futures import ProcessPoolExecutor
sys.dont_write_bytecode = True; sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from links import *
GLOBAL = 'Work/XLink/PropertyTableListParam/Global.engine__xlink__PropertyTableListParam.gyml'
FILES = {'E': '/ELink2/elink2.Product.110.belnk.zs', 'S': '/SLink2/slink2.Product.110.bslnk.zs'}
ROUNDS = 6
def unpacked(p, _={}):
    """with the dictionaries of the game"""
    if not _:
        d = zstandard.ZstdDecompressor().decompress(open(p[:p.index('romfs') + 5] + '/Pack/ZsDic.pack.zs', 'rb').read(), max_output_size=1 << 26); n, base = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]
        for i in range(n): a, e = struct.unpack_from('<II', d, 0x28 + 16 * i); z = zstandard.ZstdCompressionDict(d[base + a:base + e]); _[z.dict_id()] = z
    d = open(p, 'rb').read(); return zstandard.ZstdDecompressor(dict_data=_.get(zstandard.get_frame_parameters(d).dict_id)).decompress(d, max_output_size=1 << 27)
key = lambda t: hashlib.sha256(t.encode()).digest()[:8]
crc32 = __import__('zlib').crc32

class Chance:
    """The same numbers here and in LinkCheck.cs."""
    def __init__(s, seed): s.x = seed | 1
    def next(s): x = s.x; x ^= x << 13 & 0xffffffff; x ^= x >> 17; x ^= x << 5 & 0xffffffff; s.x = x; return x
    def value(s, type, entries, pool):
        r = s.next()
        if type < 0: return 0
        if type == 0 and entries and r & 3: return entries[(r >> 8) % len(entries)] & 0xffffffff
        if type == 3: return r >> 8 & 1
        if r & 4 and pool: return pool[(r >> 8) % len(pool)] + (r >> 4 & 3 == 0) & 0xffffffff
        return bits((r >> 8) % 4000 / 16 - 50) if type in (2, 5) else (r >> 8) % 200 - 20 & 0xffffffff

class Dump(Links):
    def begin(s, tables, lists):
        s.module(); s.tables(tables, lists); s.systems(); s.globals = s.lists.get(GLOBAL)
        s.all = [p for n in sorted(s.tab) for p in s.addresses(s.q(s.tab[n] + 0x10), s.i(s.tab[n] + 8)) if p]; s.by_name = {}
        for p in s.all: s.by_name.setdefault(s.cstr(s.q(p + 8)), []).append(p)
    def open(s, kind, d): s.data = d; s.kind = kind; ok = s.load(kind, d); s.set_globals(kind, s.globals) if ok else None; return ok
    def entries(s, p): e = s.q(p + 0x68); return [s.i(e + 16 * i + 8) for i in range(s.i(p + 0x64))] if p and s.i(p + 0x58) == 0 else []
    def words(s, a, n, f='I'): z = struct.calcsize('<' + f); return struct.unpack('<%d%s' % (n, f), s.u.mem_read(a, n * z)) if n > 0 else ()
    def at(s, a, f): return struct.unpack('<' + f, s.u.mem_read(a, struct.calcsize('<' + f)))
    def table(s, name): return s.properties_text(s.addresses(s.q(s.tab[name] + 0x10), s.i(s.tab[name] + 8)))
    def list(s, name): return s.properties_text(s.properties(s.lists[name]))
    def properties_text(s, L): return [s.property(p) if s.q(p + 8) else '-' for p in L if p] if all(L) else [s.property(p) for p in L]
    def file_text(s):
        d = s.data; out = ['%d %d' % s.at(s.file + 4, 'II')]; t = s.q(s.system[s.kind] + 8) + 0x570; standard = s.i(t + 0x34); s.standard = standard; out.append('own %d %d' % (s.i(t + 0x3c), standard))
        for n, a in ('user', t + 0x10), ('asset', t + 0x18), ('trigger', t + 0x20):
            for i in range(s.i(t + ('user', 'asset', 'trigger').index(n) * 4)): out.append(n + ' ' + s.define(s.q(a) + 24 * i))
        g = s.system[s.kind]; out += ['global ' + s.property(p) if p else 'global -' for p in s.addresses(s.q(g + 0x40), s.i(g + 0x3c))]
        n, ne = s.at(s.file + 0x28, 'II'); a = s.file + s.at(s.file + 0x20, 'Q')[0]
        out += ['local ' + s.cstr(x) for x in s.addresses(a, n)] + ['value ' + s.cstr(x) for x in s.addresses(a + 8 * n, ne)]
        c = struct.unpack_from('<Q', d, 0x50)[0]; end = struct.unpack_from('<Q', d, 0x58)[0]
        start_ = c
        while c < end: out.append('%x ' % (c - start_) + s.condition(s.file + c)); t = struct.unpack_from('<I', d, c)[0]; c += (24 if d[c + 4] == 0 else 16) if t == 0 else 16 if t == 3 else 8
        return out
    def define(s, e): t = s.i(e + 8); v = s.at(e + 16, 'Q')[0]; return '%s %d ' % (s.cstr(s.q(e)), t) + (s.cstr(v) if t == 4 else '%08x' % bits(s.at(e + 16, 'd')[0]) if t == 1 else '%08x' % (v & 0xffffffff))
    def condition(s, c):
        if not c: return '-'
        s.untouched(c)
        t = s.i(c)
        if t == 0: p, k, solved, g, i, v = s.at(c + 4, 'BBBBiI'); return '0 %d %d %d %d %d %08x' % (p, k, solved != 0, g != 0, i, v) + (' ' + s.cstr(s.q(c + 16)) if p == 0 else '')
        if t in (1, 2): return '%d %08x' % (t, s.at(c + 4, 'I')[0])
        if t == 3: return '3 %08x %08x %d %d' % s.at(c + 4, 'IIBB')
        return '4 %d' % (s.i(c + 4) != 0)
    def finds(s):
        n = struct.unpack_from('<I', s.data, 0x48)[0]; H = struct.unpack_from('<%dI' % n, s.data, 0x60); out = []; o = s.zero(8); name = s.text('x')
        for h in sorted({x + k & 0xffffffff for x in H for k in (-1, 0, 1)} | {0, 0xffffffff}): s.hash = h; r = s.call(SEARCH, s.q(s.system[s.kind] + 8), name, o); out.append('%08x %x' % (h, r and r - s.file))
        s.hash = None; return out
    # ---- a user
    def untouched(s, p):
        if bytes(s.u.mem_read(p, 4)) != s.data[p - s.file:p - s.file + 4]: raise KeyError('the exe has written here')
    def overwrite(s, p, defs):
        if not p: return '-'
        s.untouched(p); m = s.at(p, 'I')[0]; out = '%x' % m; a = p + 4
        for i in range(s.i(s.q(s.system[s.kind] + 8) + 0x578)):
            if m >> i & 1: out += ' %d=%s' % (i, s.raw(s.at(a, 'I')[0], s.i(defs + 24 * i + 8))); a += 4
        return out
    def raw(s, v, type):
        d = s.q(s.q(s.param)+ 0x48) if s.q(s.param) else 0
        return s.cstr(s.q(s.q(s.param) + 0x78) + (v & 0xffffff)) if type == 4 else '%08x' % (s.at(d + 4 * (v & 0xffffff), 'I')[0] if type != 1 or v >> 24 == 0 else v)
    def dump(s, hash, rounds=ROUNDS):
        kind = s.kind; p = s.user(kind, hash, [], []); h = s.q(p + 8); chance = Chance(hash); number = next((i for i, x in enumerate(struct.unpack_from('<%dI' % struct.unpack_from('<I', s.data, 0x48)[0], s.data, 0x60)) if x == hash), 0)
        ne = s.i(h + 8); calls = s.q(p + 0x28); names = [s.cstr(x) for x in s.addresses(s.q(p + 0x10), s.at(h + 4, 'H')[0])]; E = [calls + 0x30 * i for i in range(ne)]; t = s.q(s.system[kind] + 8) + 0x570; standard = s.i(t + 0x34); s.standard = standard
        boxes = [(i, e, s.q(e + 0x20)) for i, e in enumerate(E) if s.b(e + 10) & 1 and s.q(e + 0x20)]; assets = [(i, e) for i, e in enumerate(E) if not s.b(e + 10) & 1]
        # its properties: those of its names from any table, others, and what stands in brackets
        D = []; have = []
        def add(name, make):
            L = s.by_name.get(name)
            if name in have: return
            if L: have.append(name); D.append(L[number % len(L)])
            elif make and number % 7 != 3: have.append(name); D.append(s.definition(name.encode(), 3 + crc32(name.encode()) % 3))
        other = s.all[number % len(s.all)]; add(s.cstr(s.q(other + 8)), False); [add(n, True) for n in names[::-1]]; marked = []
        for i, e in assets:
            n = s.get('string', e, 1, standard)
            if '[' in n and ']' in n[n.index('['):]: marked.append((i, e)); add(n[n.index('[') + 1:n.index(']', n.index('['))], False)
        if names and number % 3 == 0 and len(s.by_name.get(names[0], ())) > 1: L = s.by_name[names[0]]; D.append(L[(number + 1) % len(L)])
        slots = []
        for x in [s.cstr(s.q(s.q(p + 0x38) + 16 * i)) for i in range(s.i(h + 0x14))] + [s.cstr(s.q(c + 0x10)) for _, _, c in boxes if s.b(c) == 0 and s.b(c + 0x1f)]:
            if x not in slots: slots.append(x)
        if slots and hash % 4 == 0: slots.pop()
        D = [s.keep(d) for d in D]; s.reset(); D = [d if isinstance(d, int) else s.definition(*d) for d in D]; p = s.user(kind, hash, D, slots); h = s.q(p + 8); calls = s.q(p + 0x28); E = [calls + 0x30 * i for i in range(ne)]
        boxes = [(i, E[i], s.q(E[i] + 0x20)) for i, _, _ in boxes]; assets = [(i, E[i]) for i, _ in assets]; marked = [(i, E[i]) for i, _ in marked]
        out = ['properties ' + ' '.join(names), 'defined ' + ' '.join('%s:%d' % (s.cstr(s.q(d + 8)), s.i(d + 0x58)) for d in D), 'slots ' + ' '.join(slots), 'places ' + ' '.join(map(str, s.words(s.q(p + 0x70), s.i(p + 0x68), 'b')))]
        out.append('counts %d %d %d %d' % (s.at(h + 6, 'H')[0], ne, *s.at(h + 0xc, 'II'))); out.append('sorted ' + ' '.join(map(str, s.words(s.q(p + 0x20), ne, 'H'))))
        types = [s.i(s.q(t + 0x10) + 24 * i + 8) for i in range(s.i(t))]; out.append('user ' + ' '.join(s.raw(v, k) if k != 5 else '%08x' % v for v, k in zip(s.words(s.q(p + 0x18), s.i(t)), types)))
        if kind == 'S':
            g, dist = s.at(p + 0xc8, 'QQ'); out.append('sound %s|%s|' % (g and s.cstr(g), dist and s.cstr(dist)) + '%d %d %08x %d %08x' % (*s.at(p + 0xd8, 'iiI'), s.b(p + 0xe4), s.at(p + 0xe8, 'I')[0]))
            G = s.q(p + 0xf8); n = s.i(p + 0xf0); n0 = s.q(s.q(p) + 0x78)
            for i in range(n): a = G + 4 - 4 + 16 * i; o, l, m, f = s.at(a, 'QbbB'); out.append('group %s %d %d %d' % (s.cstr(o + n0), l, m, f))
        solved = s.q(p + 0x80); grids = s.q(p + 0xc0); atypes = [s.i(s.q(t + 0x18) + 24 * i + 8) for i in range(s.i(t + 4))]; condition0 = None
        for i, e in enumerate(E):
            name, asset, flags, repeat, parent, guid, nh, param, cond = s.at(e, 'QhHiiIIxxxxQQ'[:0] + 'QhHiiII') + s.at(e + 0x20, 'QQ')
            out.append('entry %d %s %d %x %d %d %08x %08x %d ' % (i, s.cstr(name), asset, flags, repeat, parent, guid, nh, s.at(solved + 8 * i, 'h')[0]) + s.condition(cond))
            if flags & 1:
                if not param: out.append('nothing'); continue
                ty, fl, endless, _, first, last = s.at(param, 'BBBBii'); line = 'box %d %d %d %d %d' % (ty, fl, endless != 0, first, last)
                if ty == 0 or fl: nm, watch, ix, g, act = s.at(param + 0x10, 'QihBB'); line += ' %s %d %d %d %d' % (s.cstr(nm), watch, ix, g != 0, act != 0)
                elif ty == 5:
                    a, b, x, y, f, n1, n2 = s.at(param + 0x10, 'QQhhHBB'); v = s.q(grids + 8 * s.b(solved + 8 * i + 3))
                    line += ' %s %s %d %d %d %d %d|' % (s.cstr(a), s.cstr(b), x, y, f & 3, n1, n2) + ' '.join('%d' % (w if f >> (k >= n1) & 1 else self_) for k, (w, self_) in enumerate(zip(s.words(param + 0x28, n1 + n2, 'i'), s.words(v, n1 + n2, 'h') if v else (0,) * (n1 + n2)))) + '|' + ' '.join(map(str, s.words(param + 0x28 + 4 * (n1 + n2), n1 * n2, 'i')))
                out.append(line)
            else:
                m = s.at(param, 'Q')[0]; line = 'asset %x' % m; show = i < 2
                for k, ty in enumerate(atypes):
                    if not (m >> k & 1 or show): continue
                    if ty in (3, 5):
                        r = s.call(ASSET_PARAM, s.accessor, param, k); v = '%08x' % (s.at(s.q(s.q(p) + 0x48) + 4 * (s.at(r, 'I')[0] & 0xffffff), 'I')[0] if r else s.at(s.q(t + 0x18) + 24 * k + 16, 'I')[0])
                    elif ty == 1 and m >> k & 1 and (r := s.at(s.call(ASSET_PARAM, s.accessor, param, k), 'I')[0]) >> 24: v = s.reference(p, r)
                    elif ty == 4: v = s.get('string', e, k, standard)
                    else: v = '%08x' % s.get({0: 'int', 1: 'float', 2: 'int'}[ty] if ty != 2 else 'bool', e, k, standard)
                    line += ' %d=%s' % (k, v)
                out.append(line + ' called ' + s.cstr(s.call(ASSET_NAME[kind], s.accessor, e)))
        finds = []
        for e in E[:60]:
            nm = s.cstr(s.q(e)); r = s.zero(0x10); s.call(ENTRY, s.resource, r, s.text(nm)); q = s.q(r); finds.append(str((q - calls) // 0x30 if q else -1))
        r = s.zero(0x10); s.call(ENTRY, s.resource, r, s.text('nothing like it')); assert not s.q(r); out.append('found ' + ' '.join(finds))
        L = s.q(p + 0x38); A = s.q(p + 0x40); T = s.q(p + 0x48); PR = s.q(p + 0x50); PT = s.q(p + 0x58); AL = s.q(p + 0x60); tdefs = s.q(t + 0x20); frames = s.words(s.q(p + 0x90), s.i(p + 0x88), 'B') if s.i(p + 0x88) > 0 else ()
        for i in range(s.i(h + 0x14)): n, a, b = s.at(L + 16 * i, 'Qhh'); out.append('slot %s %d %d' % (s.cstr(n), a, max(b, a - 1)))
        for i in range(s.i(h + 0x18)): n, a, pre, _, b = s.at(A + 16 * i, 'QhBBi'); out.append('action %s %d %d %d %d' % (s.cstr(n), pre != 0, a, max(b, a - 1), frames[i]))
        for i in range(s.i(h + 0x1c)):
            a = T + 0x28 * i; g, _, target, start, end, f, oh, ov = s.at(a, 'IIQqiHHQ'); after = f & 0x1c == 0x10
            out.append('on %08x %d %x %04x %d %d %s ' % (g, (target - calls) // 0x30, f, oh, 0 if after else s.i(a + 0x10), end, s.cstr(start) if after else '-') + s.overwrite(ov, tdefs))
        for i in range(s.i(h + 0x20)): n, g, a, b = s.at(PR + 0x18 * i, 'QIii'); out.append('property %s %d %d %d' % (s.cstr(n), g != 0, a, max(b, a - 1)))
        for i in range(s.i(h + 0x24)): g, f, oh, target, cond, ov = s.at(PT + 0x20 * i, 'IHHQQQ'); out.append('when %08x %d %x %04x ' % (g, (target - calls) // 0x30, f, oh) + s.overwrite(ov, tdefs) + ' ' + s.condition(cond))
        for i in range(s.i(h + 0x28)): g, f, oh, target, ov = s.at(AL + 0x18 * i, 'IHHQQ'); out.append('always %08x %d %x %04x ' % (g, (target - calls) // 0x30, f, oh) + s.overwrite(ov, tdefs))
        # what it does with some values
        pool = []; acts = []; moving = []
        def words(c):
            if c and s.i(c) == 0: pool.extend(s.at(c + 8, 'II'))
            if c and s.i(c) == 3: pool.extend(s.at(c + 4, 'II'))
        for e in E: words(s.q(e + 0x28))
        for i in range(s.i(h + 0x24)): words(s.q(PT + 0x20 * i + 0x10))
        for i, e, c in boxes:
            if s.b(c) == 0 and s.b(c + 0x1f):
                for k in range(s.i(c + 4), s.i(c + 8) + 1):
                    q = s.q(E[k] + 0x28)
                    if q: acts.append(s.at(q + 8, 'I')[0])
        for i, e in assets:
            m = s.at(s.q(e + 0x20), 'Q')[0]
            for k, ty in enumerate(atypes):
                if ty == 1 and m >> k & 1 and (r := s.at(s.call(ASSET_PARAM, s.accessor, s.q(e + 0x20), k), 'I')[0]) >> 24:
                    moving.append((i, e, k))
                    if r >> 24 == 2: c = s.q(s.q(p) + 0x58) + 24 * (r & 0xffffff); f, n = s.at(c, 'HH'); pool.extend(s.words(s.q(s.q(p) + 0x60) + 8 * f, 2 * n)[::2])
        G = s.addresses(s.q(s.system[kind] + 0x40), s.i(s.system[kind] + 0x3c)); info = [(s.i(d + 0x58) if d else -1, s.entries(d)) for d in D]; ginfo = [(s.i(d + 0x58) if d else -1, s.entries(d)) for d in G]
        s.forget()
        for r in range(rounds):
            s.randoms(kind, hash, r + 1, 0x9e3779b9, 0x12345678); GV = [chance.value(*x, pool) for x in ginfo]; V = [chance.value(*x, pool) for x in info]; act = []
            for _ in slots: c = chance.next(); act.append(None if c & 3 == 0 else acts[(c >> 8) % len(acts)] if acts and c & 4 else c | 1)
            s.set_globals_values(kind, GV); s.set_values(V); s.set_actions(act); again = s.q(s.heap + 0x40)
            for i, e, c in boxes: ty, fl = s.b(c), s.b(c + 1); out.append('%d.%d ' % (r, i) + ' '.join('%d:%08x' % ((a - calls) // 0x30, b) for a, b in s.choose(e, START[ty, 1 if ty == 3 and fl else 0])))
            out.append('%d triggers ' % r + ' '.join(map(str, s.triggered(V, GV))))
            for i, e, k in moving: v = s.get('float', e, k, standard); out.append('%d %d %d ' % (r, i, k) + ('nan' if v & 0x7fffffff > 0x7f800000 else '%08x' % v))
            if kind == 'S':
                for i, e in marked:
                    n = s.get('string', e, 1, standard); key_ = n[n.index('[') + 1:n.index(']', n.index('['))]; j = next((j for j, d in enumerate(D) if s.cstr(s.q(d + 8)) == key_), -1)
                    out.append('%d sound %d ' % (r, i) + ('!' if j >= 0 and info[j][0] == 0 and V[j] >= len(info[j][1]) else s.emit_sound(e) or 'nothing'))
        return out
    def keep(s, d): return d if d < s.mark else (s.cstr(s.q(d + 8)).encode(), s.i(d + 0x58))
    def reference(s, p, r):
        k = r >> 24; i = r & 0xffffff; f = s.q(p)
        if k == 2:
            a, n, ty, g, nm, used, ix = s.at(s.q(f + 0x58) + 24 * i, 'HHHHQih'); return 'curve(%d %d %s %d %d%s)' % (ty, g == 1, s.cstr(nm), used, ix, ''.join(' %08x' % x for x in s.words(s.q(f + 0x60) + 8 * a, 2 * n)))
        if k != 3 and not 6 <= k <= 17: return 'kind%d' % k
        return 'random%d(%08x %08x)' % (k, *s.words(s.q(f + 0x50) + 8 * i, 2))

C = None
def start(main, sdk, romfs):
    global C
    P.load_image(main); C = Dump(sdk); C.begin(unpacked(romfs + '/RSDB/XLinkPropertyTable.Product.121.rstbl.byml.zs'), unpacked(romfs + '/RSDB/XLinkPropertyTableList.Product.121.rstbl.byml.zs')); C.romfs = romfs; C.now = None
def work(job):
    kind, *a = job; out = []
    try:
        if kind == 'tables': out = [('table ' + n, C.table(n)) for n in C.tab] + [('list ' + n, C.list(n)) for n in C.lists]
        else:
            if C.now != kind: C.now = kind; d = unpacked(C.romfs + FILES[kind]); assert C.open(kind, d); C.hold()
            C.reset()
            if a[0] == 'file': out = [('file ' + kind, C.file_text())]
            elif a[0] == 'finds': out = [('finds ' + kind, C.finds())]
            else:
                for h in a: C.reset(); out.append(('%s %08x' % (kind, h), C.dump(h)))
        return job, out, None, sorted(C.unknown)
    except Exception: import traceback; return job, out, traceback.format_exc()[-1200:], []
def hashes(romfs, kind): d = unpacked(romfs + FILES[kind]); return struct.unpack_from('<%dI' % struct.unpack_from('<I', d, 0x48)[0], d, 0x60)

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, sdk, romfs, ref = sys.argv[1:5]; t0 = time.time()
    if ref == '-':
        n = sys.argv[5]; start(main, sdk, romfs); j = ('tables',) if n.split()[0] in ('table', 'list') else (n[5:].strip(), n.split()[0]) if n.split()[0] in ('file', 'finds') else (n[0], int(n[2:], 16)); _, out, why, _ = work(j)
        [print(k, *t, sep='\n') for k, t in out if k == n]; print(why or ''); sys.exit()
    J = [('tables',)]
    for kind in 'ES': H = hashes(romfs, kind); J += [(kind, 'file'), (kind, 'finds')] + [(kind, *H[i::60]) for i in range(60)]
    seen = {}; bad = lines = 0; unknown = set()
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, sdk, romfs)) as e:
        for job, out, why, un in e.map(work, J):
            unknown |= set(un)
            if why: bad += 1; print(job[:2], len(out), why, flush=True) if bad < 5 else None
            for k, t in out: assert k not in seen; seen[k] = '\n'.join(t); lines += len(t)
    open(ref, 'wb').write(b''.join(key(k) + key(t) for k, t in seen.items())); print('%d jobs failed, %d names, %d lines, %d s' % (bad, len(seen), lines, time.time() - t0), unknown)
