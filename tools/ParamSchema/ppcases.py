# Makes up parameter documents and has the TotK 1.2.1 exe read them (ppref.py), for the rules real files do not exercise: every
# inheritance mode, "$type", parents of related and unrelated classes, '?' sub-paths (good and bad, with %XX), relative
# paths, parents that do not exist, refused values, wrong node types, keys containing separators, and the BYML node types TotK does not use.
# The first case is an empty document of every class, for the defaults of all their members.
# Usage: python ppcases.py <image prefix> <out.txt.gz> [cases to keep] [extra cases for a mismatch search, not kept] [processes] [seed]
#   Each case: "D path base64" per document, "T path text" per document, then an empty line.
import sys, random, base64, gzip, os, multiprocessing, collections, time
import ppexe as P, ppref as R
from ppexe import *

F32 = lambda x: struct.unpack('<I', struct.pack('<f', x))[0]
KEYS = ['a', 'b', 'c', 'a.b', 'x[0]', '100%', '%61', '0', 'é', 'あ', 'a}', 'Basic']

class Gen:
    def __init__(g, r, cls, enums, bases):
        g.r, g.cls, g.enums, g.bases = r, cls, enums, bases; g.derived = collections.defaultdict(list)
        for c, bs in bases.items():
            for b in bs: g.derived[b].append(c)
        kinds = lambda c: [m for m in g.cls[c].values() if m[0] not in ('prop', 'struct')]
        inherit = lambda m: m[0] == 'proplist' and m[1] == '1' or m[0] in ('map', 'propmap', 'enummap', 'propenummap') and m[1] == '2'
        g.main = [c for c in cls if any(inherit(m) for m in kinds(c))]; g.poly = [c for c in cls if any(m[0] != 'prop' and m[-1] in g.derived for m in cls[c].values())]
        g.fixed = [c for c in cls if any(m[0] in ('enummap', 'propenummap') or m[0] in ('list', 'proplist') and int(m[2]) for m in kinds(c))]; g.all = list(cls)
        # classes holding one of those further down
        up = set(g.main + g.poly + g.fixed); g.deep = [c for c in cls if any(m[0] in ('struct', 'list', 'map', 'enummap') and m[-1] in up for m in cls[c].values())]
    def pick(g):
        return g.r.choice(g.r.choice([g.main, g.main, g.poly, g.fixed, g.deep, g.all]))
    def number(g): return (0xd2, F32(g.r.choice([0.5, 1.5, 2.25, -3.0, 1e9])))
    def junk(g):
        r = g.r; return r.choice(['zzz', '', {}, [], True, (0xd1, 3), (0xd1, 0xffffffff), g.number(), (0xd3, 7), (0xd3, 0xffffffff), (0xd4, b'\3' + bytes(7)), (0xd4, b'\xff' * 8), (0xd5, b'\xfe' * 8),
            (0xd6, struct.pack('<d', 1.5)), None, {'X': g.number()}, {'X': g.number(), 'Y': g.number()}, [g.number()], ['zzz', (0xd1, 1)], {'a': {}}, {'a': 'b'}, Hashed({'a': (0xd1, 5), 'b': {}}), Mono([(0xd1, 1), (0xd1, 2)])])
    def value(g, t, bad=.12):
        r = g.r
        if r.random() < bad: return g.junk()
        if t == 'bool': return r.random() < .5
        if t == 's32': return (0xd1, r.choice([0, 5, 0xfffffff0, 123456]))
        if t == 'u32': return (r.choice([0xd1, 0xd3]), r.randrange(1 << 31))
        if t == 'u64': return r.choice([(0xd1, 4), (0xd3, 0xfffffff0), (0xd4, bytes(range(8))), (0xd5, b'\xf1' * 8)])
        if t == 'f32': return g.number()
        if t == 'str': return r.choice(['x', 'Work/Foo.gyml', '', 'テスト', 'q' * 90])
        if t in ('vec2', 'vec3', 'ivec2', 'ivec3'):
            v = {k: g.number() if t[0] == 'v' else (0xd1, r.randrange(99)) for k in 'XYZ'[:int(t[-1])]}
            if r.random() < .2: v['W'] = None
            return v
        if t == 'rgba': return {k: g.number() for k in 'RGBA'}
        if t == 'curve':
            v = {r.choice(['Type', 'Type', 'type']): r.choice(R.CURVES), r.choice(['Data', 'Data', 'data']): [g.number() for _ in range(r.randrange(4))]}
            if r.random() < .5: v['MaxX'] = r.choice([g.number(), (0xd1, 2)])
            if r.random() < .1: v['type'] = 'Sin'; v['Type'] = r.choice(['zz', (0xd1, 1)])
            return v
        return r.choice(g.enums[t])[0]
    def dictionary(g, d):
        if g.r.random() < .06 and d and len(d) < 200: d = Remapped(d); d.order = g.r.sample(range(len(d)), len(d))
        return d
    def struct(g, cls, depth, parent, root=False):
        r = g.r
        if not root and r.random() < .05: return g.junk()
        real = cls; d = {}
        if not root and r.random() < (.35 if g.derived.get(cls) else .04):
            real = r.choice(g.derived.get(cls) or [cls]) if r.random() < .85 else r.choice(g.all + ['nope']); d['$type'] = real if r.random() < .95 else (0xd1, 1)
            if real not in g.cls or cls != real and cls not in g.bases.get(real, ()): real = cls
        dens = r.choice([.15, .4, .7])
        for k, m in g.cls[real].items():
            if r.random() > dens or m[0] == 'prop' and len(g.cls[real]) > 30 and r.random() < .7: continue
            d[k] = g.member(m, depth, parent)
        if r.random() < .05: d['Undeclared'] = g.junk()
        if r.random() < (.75 if root else .25): d['$parent'] = parent() if r.random() < .95 else r.choice(['', '*', (0xd1, 1), '*x.y.gyml?'[:1]])
        return g.dictionary(d)
    def member(g, m, depth, parent):
        r = g.r; n = r.choice([0, 1, 2, 3])
        if r.random() < .04: return g.junk()
        if m[0] == 'prop': return g.value(m[1])
        if m[0] in ('proplist', 'list'):
            f = int(m[2]); n = r.choice([f, f, max(f - 1, 0), f + 1]) if 0 < f < 40 else n
            v = [g.value(m[3]) if m[0] == 'proplist' else g.struct(m[3], depth - 1, parent) for _ in range(n)] if depth > 0 or m[0] == 'proplist' else []
            return {'k%d' % i: x for i, x in enumerate(v)} if r.random() < .05 else v
        if m[0] == 'struct': return g.struct(m[1], depth - 1, parent) if depth > 0 else {}
        keys = r.sample([k for k, _ in g.enums[m[2]]], min(n + 1, len(g.enums[m[2]]))) if m[0] in ('enummap', 'propenummap') else r.sample(KEYS, n)
        if r.random() < .05: keys.append('zz')
        return g.dictionary({k: g.value(m[-1]) if m[0][:4] == 'prop' else g.struct(m[-1], depth - 1, parent) if depth > 0 else {} for k in keys})
    def path(g, cls):
        """A sub-path that may lead to a struct inside an object of the class."""
        r = g.r; out = ''
        esc = lambda k: ''.join('%%%02x' % b if r.random() < .15 else chr(b) if b < 128 else '%%%02X' % b for b in k.encode()) if r.random() < .3 else k
        for _ in range(r.choice([1, 1, 2, 2, 3, 4])):
            c = [(k, m) for k, m in g.cls[cls].items() if m[0] in ('struct', 'list', 'map', 'enummap')]
            if not c: break
            k, m = r.choice(c); out += ('.' if out else '') + esc(k)
            if m[0] == 'list': out += r.choice(['[%d]', '[%d]', '.%d', '[%d', '[0%d]']) % r.randrange(3)
            elif m[0] == 'map': out += r.choice(['{%s}', '.%s', '[%s]']) % esc(r.choice(KEYS))
            elif m[0] == 'enummap': out += '{%s}' % esc(r.choice(g.enums[m[2]])[0])
            cls = m[-1]
            if g.derived.get(cls) and r.random() < .3: cls = r.choice(g.derived[cls])
        return out + (r.choice(['.', 'x', '.zz', '%']) if r.random() < .1 else '')
    def case(g):
        """Documents that only refer to later ones, so there are no cycles."""
        r = g.r; c0 = g.pick(); fam = [c0] * 4 + sorted(g.bases[c0]); docs = []
        inner = [m[-1] for m in g.cls[c0].values() if m[0] in ('struct', 'list', 'map', 'enummap')]
        for i in range(r.choice([2, 3, 4, 5])):
            c = c0 if i == 0 else r.choice(fam + inner[:6]) if r.random() < .9 else g.pick()
            docs.append((r.choice(['A', 'A/B', 'Root']) + '/d%d.%s.bgyml' % (i, c), c))
        out = {}
        for i, (p, c) in enumerate(docs):
            later = docs[i + 1:]
            def parent():
                if not later: return r.choice(['*', ''])
                q, qc = r.choice(later) if r.random() < .5 else later[0]; g_ = q[:-6] + '.gyml'
                if r.random() < .04: g_ = 'None/' + g_     # a parent that does not exist
                up = '../' * p.count('/'); s = r.choice(['Work/' + g_, 'Work/' + g_, g_, '/' + g_, './' + up + g_, up + g_])
                return s + ('?' + g.path(qc) if r.random() < .3 else '')
            root = g.struct(c, 4, parent, True) if r.random() < .98 else [g.number()]
            out[p] = byml(root, r.random() < .05)[0]
        return out

def init(prefix, schema):
    global E, G; load_image(prefix); E = R.Reader(R.read_schema(schema)); bases = {}
    for l in open(schema, encoding='utf8'):
        f = l.rstrip('\n').split('\t')
        if f[0] == 'T': bases[f[1]] = {b for b in f[2].split(',') if b}
    G = lambda seed: Gen(random.Random(seed), E.cls, E.enums, bases)
def run(seed):
    c = G(seed).case() if seed else {'Empty/d.%s.bgyml' % n: byml({})[0] for n in E.cls}; E.reset(); E.loading = []; E.absent = set(); E.on = None
    try: t = {p: E.document(p, c.get) for p in reversed(c)}
    except Exception as e: return seed, None, str(e), E.unknown
    return seed, ''.join('D %s %s\n' % (p, base64.b64encode(b).decode()) for p, b in c.items()) + ''.join('T %s %s\n' % (p, t[p]) for p in c) + '\n', None, E.unknown

if __name__ == '__main__':
    t0 = time.time(); prefix, out = sys.argv[1:3]; keep, extra, procs, seed = [int(sys.argv[i]) if len(sys.argv) > i else d for i, d in ((3, 400), (4, 0), (5, 10), (6, 1))]
    schema = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt'); err = collections.Counter(); unk = set(); ex = {}
    with multiprocessing.Pool(procs, init, (prefix, schema)) as pool, gzip.GzipFile(out, 'wb', 9, mtime=0) as f:
        n = 0
        for sd, text, e, u in pool.imap(run, [0] + [seed * 1000000 + i for i in range(keep + extra)], 8):
            unk |= u
            if e: err[e[:60]] += 1; ex.setdefault(e[:60], (sd, e)); continue
            f.write(text.encode('utf8')); n += 1
    if unk: sys.exit('calls the runner does not know: %s' % unk)
    print(n, 'cases written,', sum(err.values()), 'left out:', *['\n  %d x %s' % (c, ex[e]) for e, c in err.most_common(12)], '\n%.0fs' % (time.time() - t0))
