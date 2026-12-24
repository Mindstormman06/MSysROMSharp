# Lets the TotK 1.2.1 exe itself read every event flow file and cut info of the game, and get every event of the game ready (see event.py), and writes down what comes out.
# Usage: python eventexe.py <main121> <romfs> <EventReference-1.2.1.bin> [every nth]
#        python eventexe.py <main121> <romfs> - <a name>       (prints the text)
# Names of the reference: "Event/…" the path of a file; "setting <event>" a row of the tables, with the files that it stands for; "event <flowchart>:<entry point> <others>"
# what is needed for it, and every step of it; "alone <file>" the same for every entry point of a file, without other files.
import time, glob, zstandard, collections
from concurrent.futures import ProcessPoolExecutor
from event import *

key = lambda t: hashlib.sha256(t.encode()).digest()[:8]
def unpacked(p):
    "with the dictionaries of the game"
    d = open(p, 'rb').read(); n = zstandard.get_frame_parameters(d).dict_id; return zstandard.ZstdDecompressor(dict_data=dictionaries.get(n)).decompress(d, max_output_size=1 << 26)
def read_dictionaries(romfs):
    d = zstandard.ZstdDecompressor().decompress(open(romfs + '/Pack/ZsDic.pack.zs', 'rb').read(), max_output_size=1 << 26); n, base = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]; r = {}
    for i in range(n): a, e = struct.unpack_from('<II', d, 0x28 + 16 * i); z = zstandard.ZstdCompressionDict(d[base + a:base + e]); r[z.dict_id()] = z
    return r

def flow_text(C, f, plain=True):
    F = C.name(f + 0x20); actors, events, dic, points = (C.q(f + o) for o in (0x28, 0x30, 0x38, 0x40)); na, nact, nq, ne, np = struct.unpack('<5H', C.bytes(f + 0x10, 10)); names = C.dic(dic, np); out = ['flowchart %s %d %d %d %d %d' % (F, na, nact, nq, ne, np)]
    out += actor_lines(C, actors, na)
    for i in range(ne):
        a = events + 0x28 * i; t = C.b(a + 8); m = C.q(a + 0x10) if t in (0, 1, 4) else 0; line = 'event %d %s %d %s' % (i, C.name(a), t, C.meta(m))
        if t in (0, 1): line += ' ' + C.args(m)
        if t == 4: line += ' %s %s' % (C.name(a + 0x18), C.name(a + 0x20))
        line += ' >%s' % {0: '%d.%d>%d', 1: '%d.%d', 2: '%s+%d', 3: '%d', 4: '%d'}.get(t, '?%s') % ((C.h(a + 12), C.h(a + 14), C.h(a + 10)) if t == 0 else (C.h(a + 12), C.h(a + 14)) if t == 1 else (','.join(str(C.h(C.q(a + 0x10) + 2 * k)) for k in range(C.h(a + 10))), C.h(a + 12)) if t == 2 else C.h(a + 10) if t in (3, 4) else '')
        if t == 1: line += ' ' + ','.join('%d:%d' % struct.unpack('<iH', C.bytes(C.q(a + 0x18) + 8 * k, 6)) for k in range(C.h(a + 10)))
        out.append(line)
        if i % 500 == 499: C.reset()
    for i in range(np):
        p = points + 0x20 * i; out.append('entry %s %d %s %s' % (names[i], C.h(p + 0x1c), ','.join(str(C.h(C.q(p) + 2 * k)) for k in range(C.h(p + 0x18))), C.variables(p) if C.h(p + 0x1a) else '-'))
    return out
def actor_lines(C, actors, n):
    out = []
    for i in range(n):
        a = actors + 0x38 * i; L = [','.join(C.name(C.q(a + o) + 8 * k) for k in range(C.h(a + c))) for o, c in ((0x18, 0x30), (0x20, 0x32))]
        out.append('actor %s|%s|%s|%s|%s|%d %d %s' % (C.name(a), C.name(a + 8), C.name(a + 0x10), *L, C.h(a + 0x34), C.h(a + 0x36), C.meta(C.q(a + 0x28))))
    return out
def timeline_text(C, t, run=True):
    n = struct.unpack('<6H', C.bytes(t + 0x14, 12)); P = [C.q(t + o) for o in range(0x28, 0x60, 8)]; out = ['timeline %s %s %s' % (C.name(t + 0x20), bits(C.f(t + 0x10)), ' '.join(map(str, n)))] + actor_lines(C, P[0], n[0]); f = lambda a: '%08x' % (C.i(a) & 0xffffffff)
    for i in range(n[2]): c = P[1] + 0x18 * i; m = C.q(c + 0x10); out.append('clip %s %s %d %d %d %s %s' % (f(c), f(c + 4), C.h(c + 8), C.h(c + 10), C.b(c + 12), C.meta(m), C.args(m)))
    for i in range(n[3]): c = P[2] + 0x18 * i; m = C.q(c + 0x10); out.append('oneshot %s %d %d %s %s' % (f(c), C.h(c + 4), C.h(c + 6), C.meta(m), C.args(m)))
    if run: out += C.run_timeline(t)
    else: out += ['trigger %d %d' % (C.h(P[3] + 4 * i), C.b(P[3] + 4 * i + 2)) for i in range(2 * n[2])]
    out += ['sub ' + C.name(P[4] + 8 * i) for i in range(n[4])]; cuts = [P[5] + 0x18 * i for i in range(n[5])]; out += ['cut %s %s %s' % (f(c), C.name(c + 8), C.meta(C.q(c + 0x10))) for c in cuts]; out.append(C.meta(P[6]))
    times = [0., -5., 1e6] + [x for c in cuts[:40] for x in (C.f(c), C.f(c) + .5)]; out.append('at ' + ' '.join(str(C.cut_index(t, x)) for x in times)); return out
def file_text(C, a, run=True):
    nf, nt = C.h(a + 0x20), C.h(a + 0x22); out = ['file %d %d' % (nf, nt)]
    if C.q(a + 0x28): out += flow_text(C, C.q(C.q(a + 0x28)))
    if C.q(a + 0x38): out += timeline_text(C, C.q(C.q(a + 0x38)), run)
    return out
def flowchart(C, a): return C.q(C.q(a + 0x28))
def event_text(C, flows, name, entry, most=400):
    C.walked = 0; r, c = C.build(flows, name, entry); return [r] + (C.bindings(c) + C.walk(most) if c else [])
def cut_text(C, d):
    if struct.unpack_from('<i', d, 4)[0] != 0x1002: return ['nothing' if C.cuts(d, 0.) == [] else '?']
    return ['%s: %s' % (bits(t), ' '.join(C.cuts(d, t))) for t in C.cut_times(d)]

class Lazy(dict):
    def __missing__(s, n): p = romfs + '/Event/EventFlow/' + n; s[n] = unpacked(p + '.bfevfl.zs') if os.path.exists(p + '.bfevfl.zs') else None; return s[n]
def start(main, root):
    global C, romfs, dictionaries, files; P.load_image(main); romfs = root; dictionaries = read_dictionaries(root); C = Events(); files = Lazy()
def table(n):
    return unpacked(glob.glob(romfs + '/' + n)[0])
def tables(C): C.reset(); C.tables(table('RSDB/EventSetting.Product.121.rstbl.byml.zs'), table('RSDB/GameAnalyzedEventInfo.Product.121.rstbl.byml.zs'), table('Event/EventFlow/EventFlowFileEntry.Product.121.byml.zs'))
def work(job):
    kind, *a = job; out = []; steps = 0
    try:
        if kind == 'files':
            for n in a[0]: C.reset(); out.append(('Event/EventFlow/%s.bfevfl' % n, file_text(C, C.load(n, files[n]))))
        if kind == 'cuts':
            for n in a[0]: C.reset(); out.append(('Event/CutInfo/%s.cutinfo' % n, cut_text(C, unpacked(romfs + '/Event/CutInfo/%s.cutinfo.zs' % n))))
        if kind == 'rows':
            tables(C)
            for p in C.rows[a[0]:a[1]]: n, t = C.setting(p); out.append(('setting ' + n, [t]))
        if kind == 'events':
            for name, entry, paths in a[0]:
                C.reset(); C.given = 0; F = [flowchart(C, C.load(n, files[n])) for n in paths]; out.append(('event %s:%s %s' % (name, entry, ' '.join(paths)), event_text(C, F, name, entry))); steps += C.walked
        if kind == 'alone':
            for n in a[0]:
                if not struct.unpack_from('<H', files[n], 0x20)[0]: continue
                C.reset(); f = flowchart(C, C.load(n, files[n])); L = []; mark = C.q(C.heap + 0x40)
                for e in C.dic(C.q(f + 0x38)): L += ['start ' + e] + event_text(C, [f], C.name(f + 0x20), e, 60); steps += C.walked; C.reset(mark)
                out.append(('alone ' + n, L))
        assert not C.unknown, C.unknown; return job, out, steps, None
    except Exception: import traceback; return job, out, steps, traceback.format_exc()[-900:]
    finally: C.unmap_files()

def jobs_of(settings):
    "settings: what the exe made of the rows. The same flowcharts with the same entry point are one"
    cut = lambda L, n: [L[i:i + n] for i in range(0, len(L), n)]; names = lambda d, x: sorted(os.path.basename(p)[:-len(x)] for p in glob.glob('%s/Event/%s/*%s' % (romfs, d, x)))
    flows = names('EventFlow', '.bfevfl.zs'); J = [('files', g) for g in cut(flows, 12)] + [('alone', g) for g in cut(flows, 12)] + [('cuts', [n]) for n in names('CutInfo', '.cutinfo.zs')]; E = {}
    for t in settings.values():
        kind, flow, entry, _, _, _, paths, *_ = t.split('|')
        if kind != '0' or not flow or paths == 'stops': continue
        paths = tuple(p[16:-7] for p in paths.split(',')); E[flow, entry, paths] = all(files[n] is not None for n in paths)
    missing = [k for k, v in E.items() if not v]; E = sorted((k for k, v in E.items() if v), key=lambda k: (k[2], k[1])); return J + [('events', g) for g in cut(E, 12)], len(missing)
def settings_of(e, count):
    r = {}
    for _, out, _, why in e.map(work, [('rows', i, i + 900) for i in range(0, count, 900)]):
        if why: print(why)
        for k, t in out: assert k not in r; r[k] = t[0]
    return r

if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main, romfs, ref = sys.argv[1:4]; t0 = time.time(); start(main, romfs)
    if ref == '-':
        n = sys.argv[4]
        if n.startswith('setting '):
            tables(C); [print(*C.setting(p), sep='\n') for p in C.rows if C.cstr(C.q(p)) == n[8:]]; sys.exit()
        j = ('files', [os.path.basename(n)[:-7]]) if n.endswith('.bfevfl') else ('cuts', [os.path.basename(n)[:-8]]) if n.endswith('.cutinfo') else ('alone', [n[6:]]) if n.startswith('alone ') else ('events', [(*n.split()[1].split(':'), n.split()[2:])])
        _, out, steps, why = work(j); [print(k, *t, sep='\n') for k, t in out]; print(why or '', C.unknown); sys.exit()
    every = int(sys.argv[4]) if len(sys.argv) > 4 else 1; b = b''; seen = {}; bad = steps = 0; tables(C); count = len(C.rows)
    with ProcessPoolExecutor(10, initializer=start, initargs=(main, romfs)) as e:
        S = settings_of(e, count); J, missing = jobs_of(S); J = J[::every]; print('%d settings, %d events of which a file is missing, %d jobs, %d s' % (len(S), missing, len(J), time.time() - t0), flush=True)
        seen.update(S)
        for job, out, n, why in e.map(work, J):
            steps += n
            if why: bad += 1; print(str(job)[:200], why, flush=True) if bad < 6 else None
            for k, t in out: assert k not in seen; seen[k] = '\n'.join(t)
    for k, t in seen.items(): b += key(k) + key(t)
    open(ref, 'wb').write(b); print('%d of %d jobs failed, %d names, %d steps, %d s' % (bad, len(J), len(seen), steps, time.time() - t0))
