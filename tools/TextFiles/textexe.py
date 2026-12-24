# python textexe.py <main.bin without .bin> <console library (nnSdk), unpacked> <romfs> <reference file, or - to print one name>
# Every text of every language, every tag in them, all fonts and the languages, as the exe reads them. The reference holds the first 8 bytes of SHA256 of name and text.
# Names: "USen ActorMsg/Boss.msbt" the texts of a file; "tag <hex>" a tag; "Font/….bfarc" the fonts of an archive; "layout USen", "languages", "plural <language>", "patchim <from>".
import time, zstandard
from concurrent.futures import ProcessPoolExecutor
import texts
from texts import *

key = lambda t: hashlib.sha256(t.encode()).digest()[:8]
def read_dictionaries(romfs):
    d = zstandard.ZstdDecompressor().decompress(open(romfs + '/Pack/ZsDic.pack.zs', 'rb').read(), max_output_size=1 << 26); return {z.dict_id(): z for z in map(zstandard.ZstdCompressionDict, sarc(d).values())}
def unpacked(p): d = open(p, 'rb').read(); n = zstandard.get_frame_parameters(d).dict_id; return zstandard.ZstdDecompressor(dict_data=dictionaries.get(n)).decompress(d, max_output_size=1 << 27)
def sarc(d):
    n, base = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]; names = 0x28 + 16 * n; r = {}
    for i in range(n):
        at, a, e = struct.unpack_from('<III', d, 0x24 + 16 * i); p = names + (at & 0xffffff) * 4; r[d[p:d.index(b'\0', p)].decode()] = d[base + a:base + e]
    return r
def labels(d):
    "in the order of the file"
    at = 0x20
    for _ in range(struct.unpack_from('<H', d, 0xe)[0]):
        if d[at:at + 4] == b'LBL1': break
        at = at + struct.unpack_from('<I', d, at + 4)[0] + 0x1f & ~0xf
    else: return []
    at += 0x10; out = []
    for b in range(struct.unpack_from('<I', d, at)[0]):
        n, o = struct.unpack_from('<II', d, at + 4 + 8 * b); o += at
        for _ in range(n): k = d[o]; out.append(d[o + 1:o + 1 + k]); o += k + 5
    return out
def tags_of(t, found):
    i = 0
    while i < len(t):
        c = t[i] | t[i + 1] << 8
        if c == 14: n = 8 + struct.unpack_from('<H', t, i + 6)[0]
        elif c == 15: n = 6
        else: i += 2; continue
        found.add(t[i:i + n]); i += n

def start(main, library, root):
    global C, romfs, dictionaries, held; P.load_image(main); texts.sdk = open(library, 'rb').read(); romfs = root; dictionaries = read_dictionaries(root); C = Texts(); held = None
def drop():
    global held
    C.reset(); C.w(MANAGER, C.empty_manager); held = None
def hold(language):
    "the archive of a language, as the game has it"
    global held, files
    if held == language: return
    drop(); d = unpacked('%s/Mals/%s.Product.121.sarc.zs' % (romfs, language)); files = sarc(d); C.manager(); a = C.load(d); C.ready(); C.ids = {x[2]: x for x in C.sets(a)}; held = language; C.kept = C.q(C.heap + 0x40)
def file_text(C, path, d, L=None):
    p = C.ref(path); out = []; found = set()
    for l in labels(d) if L is None else L:
        r, a, n, i, number = C.find(p, C.ref(l)); t = C.characters(a, n); tags_of(t, found); out.append('%s|%d|%d|%08x|%s|%s' % (l.decode(), r, i, number, t.hex(), C.about(C.out, n)))
    return out, found
def work(job):
    kind, *a = job; out = []; found = set()
    try:
        if kind == 'texts':
            hold(a[0])
            for n in sorted(files)[a[1]::a[2]]: C.reset(C.kept); t, f = file_text(C, n[:-5], files[n]); found |= f; out.append(('%s %s' % (a[0], n), t))
        if kind == 'layout':
            hold(a[0]); C.reset(C.kept); L = []
            for n in sorted(files):
                name = n[:-5].split('/', 1)[-1]; r = C.call(FIND_LAYOUT, C.m, C.ref(name)); s = C.call(FIND_SET, C.m, C.ref(n[:-5])); L.append('%s %s %08x' % (name, '%08x' % (C.i(r + 12) & 0xffffffff) if r else '-', C.i(s + 12) & 0xffffffff))
            out.append(('layout ' + a[0], L))
        if kind in ('tags', 'languages', 'fonts', 'plural', 'patchim'): drop()
        if kind == 'tags':
            for t in a[0]: C.reset(); out.append(('tag ' + t.hex(), C.tag(t)))
        if kind == 'languages':
            d = open(romfs + '/System/RegionLangMask.txt', 'rb').read(); L = []
            for r in range(6):
                for l in range(11): C.reset(); L.append('%d %d %s %s %d' % ((r, l) + C.languages(d, BUILT_IN, r, l)))
            out.append(('languages', L))
        if kind == 'plural':
            C.speaks = a[0]; out.append(('plural %d' % a[0], ['%d %d' % (n, C.call(COUNT, n) & 0xff) for n in [*range(-250, 1300), 0x7fffffff, -0x80000000]]))
        if kind == 'patchim': out.append(('patchim %x' % a[0], [''.join(str(C.call(0x71022adc80, c, r) & 1) for r in (0, 1) for c in range(a[0], a[0] + 0x1000))]))
        if kind == 'fonts':
            d = unpacked('%s/Font/%s.zs' % (romfs, a[0])); C.reset(); L = C.fonts(d) + C.font_names(d)
            for n, f in sarc(d).items():
                if n.startswith('scft/'): L.append('%s %s' % (n, scrambled(C, f)))
            out.append(('Font/' + a[0], L))
        assert not C.unknown, C.unknown; return job, out, found, None
    except Exception: import traceback; return job, out, found, traceback.format_exc()[-900:]
def scrambled(C, f, size=None):
    d = C.decode(f, size)
    if d == 0: return 'nothing'
    w, n = struct.unpack_from('>II', f); n = min(len(f), len(f) if size is None else size) - 8 if w == 0x7f9a0218 else n ^ w ^ 0x7f9a0218; return '%d %s' % (n, hashlib.sha256(d[:n]).hexdigest())

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8'); main, library, romfs, ref = sys.argv[1:5]; t0 = time.time(); languages = sorted(f[:4] for f in os.listdir(romfs + '/Mals')); fonts = sorted(f[:-3] for f in os.listdir(romfs + '/Font'))
    J = [('texts', l, i, 8) for l in languages for i in range(8)] + [('layout', l) for l in languages] + [('fonts', f) for f in fonts] + [('languages', 0)] + [('plural', l) for l in range(11)] + [('patchim', c) for c in range(0, 0x10000, 0x1000)]
    if ref == '-':
        start(main, library, romfs); n = sys.argv[5]
        if n.startswith('tag '): j = ('tags', [bytes.fromhex(n[4:])])
        elif n[4:5] == ' ' and n.endswith('.msbt'): hold(n[:4]); k = sorted(files); j = ('texts', n[:4], k.index(n[5:]), len(k))
        else: j = next(j for j in J if (n.startswith('Font/') and j[1:] == (n[5:],)) or (n.split()[0] == j[0] and (len(n.split()) == 1 or n.split()[1] in (str(j[1]), '%x' % j[1] if j[0] == 'patchim' else ''))))
        _, out, _, why = work(j); [print(k, *t, sep='\n') for k, t in out]; print(why or ''); sys.exit()
    seen = {}; tags = set(); bad = lines = 0
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, library, romfs)) as e:
        for step in 0, 1:
            if step: T = sorted(tags); J = [('tags', T[i:i + 400]) for i in range(0, len(T), 400)]; print('%d tags, %d s' % (len(T), time.time() - t0), flush=True)
            for job, out, found, why in e.map(work, J):
                tags |= found
                if why: bad += 1; print(str(job)[:200], why, flush=True) if bad < 6 else None
                for k, t in out: assert k not in seen; seen[k] = '\n'.join(t); lines += len(t)
    open(ref, 'wb').write(b''.join(key(k) + key(t) for k, t in seen.items())); print('%d jobs failed, %d names, %d lines, %d s' % (bad, len(seen), lines, time.time() - t0))
