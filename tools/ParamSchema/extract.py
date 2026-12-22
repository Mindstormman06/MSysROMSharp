# Writes ParamSchema-1.2.1.txt, the library's copy of the game's parameter type definitions, by running the TotK 1.2.1 exe:
#   - every pp::TypedParamFactory registration, then each type's create(), then its own member visitors (loopEmbeds,
#     loopComposites, loopProps) for the names, kinds, inheritance modes and fixed sizes;
#   - each value type's own setValueFromBgyml, on probe values, for what it accepts. An enum's names are found by watching
#     which strings the exe compares a name with, and every name is then confirmed by giving it to the exe;
#   - an empty object of each type, read with the exe's own getters, for the value a member has when no file sets it;
#   - the runtime type info of every pair of types, for which type derives from which.
# A value type whose answers match none of the known signatures stops the script, so nothing is filled in by guesswork.
# Usage: python extract.py <image prefix from McLift/nso2bin.py> <out.txt> [processes]
import sys, struct, collections, multiprocessing
import ppexe as P
from ppexe import *

F32 = lambda x: struct.unpack('<I', struct.pack('<f', x))[0]
f, i, d8 = (0xd2, F32(1.5)), (0xd1, 3), struct.pack('<d', 1.5)
vec = lambda keys, v: {k: v for k in keys}
curve = lambda **k: {**{'Type': 'Hermit', 'Data': [f, f]}, **k}
PROBES = {
    'str': 'zzz', 'list': [f, f, f], 'dict': {}, 'bool': True, 'int': i, 'int<0': (0xd1, 0xffffffff), 'float': f, 'uint': (0xd3, 3), 'uint-big': (0xd3, 0xffffffff),
    's64': (0xd4, b'\3' + bytes(7)), 's64<0': (0xd4, b'\xff' * 8), 'u64': (0xd5, b'\3' + bytes(7)), 'u64-big': (0xd5, b'\xff' * 8), 'f64': (0xd6, d8), 'null': None,
    'XYZW': vec('XYZW', f), 'XYZ': vec('XYZ', f), 'XY': vec('XY', f), 'YZ': vec('YZ', f), 'XZ': vec('XZ', f), 'X': vec('X', f), 'RGBA': vec('RGBA', f), 'RGB': vec('RGB', f),
    'iXYZW': vec('XYZW', i), 'iXYZ': vec('XYZ', i), 'iXY': vec('XY', i), 'iYZ': vec('YZ', i), 'iXZ': vec('XZ', i), 'iRGBA': vec('RGBA', i),
    'XYiZ': {**vec('XY', f), 'Z': i}, 'iXYfZ': {**vec('XY', i), 'Z': f}, 'XiY': {'X': f, 'Y': i}, 'iXfY': {'X': i, 'Y': f}, 'RGBiA': {**vec('RGB', f), 'A': i},
    'curve': curve(), 'curve-lower': {'type': 'Linear', 'data': [f]}, 'curve-empty': curve(Data=[]), 'curve-badtype': curve(Type='zzz'), 'curve-notype': {'Data': [f]},
    'curve-nodata': {'Type': 'Hermit'}, 'curve-int': curve(Data=[f, i]), 'curve-int0': curve(Data=[i]), 'curve-badmax': curve(MaxX=i), 'curve-datadict': curve(Data={'a': f}),
    'curve-badtype-lower-ok': curve(Type='zzz', type='Linear'), 'curve-inttype-lower-ok': curve(Type=i, type='Linear'),
}
SIGNATURES = {  # which probes a value type accepts -> its code in the schema
    ('bool',): 'bool', ('float',): 'f32', ('str',): 'str', ('int', 'int<0'): 's32', ('int', 'uint', 'uint-big'): 'u32',
    ('XYZW', 'XYZ'): 'vec3', ('XYZW', 'XYZ', 'XY', 'XYiZ'): 'vec2', ('RGBA',): 'rgba', ('iXYZW', 'iXYZ'): 'ivec3', ('iXYZW', 'iXYZ', 'iXY', 'iXYfZ'): 'ivec2',
    ('curve', 'curve-lower', 'curve-empty', 'curve-badmax', 'curve-inttype-lower-ok'): 'curve',
}
CONTAINERS = {STRUCT: 'struct', LIST: 'list', MAP: 'map', ENUMMAP: 'enummap'}

class Extractor(Exe):
    def __init__(s):
        super().__init__(); s.fac = s.register(); s.objs = {}; s.warned = 0
        for a in LOG: s.u.mem_write(a, code(0xd65f03c0))
        def warn(u, a, z, ud): s.warned += 1
        s.u.hook_add(UC_HOOK_CODE, warn, begin=WARN, end=WARN); s.u.ctl_flush_tb()  # translated code would run without the new hook
        for h, create in s.fac.items(): s.objs[h] = s.call(create, s.heap)
        s.name = {}
        for h, o in s.objs.items():
            n = s.name[h] = s.cstr(s.vcall(o, V_CLASSNAME)); assert hash64(n.encode()) == h, n
        # Element classes: a container falls back to its own for an unknown "$type", so that one is asked for with a bad hash.
        s.elem = {}
        for o in s.objs.values():
            for g in s.members(o, V_COMPOSITES):
                c = g[5]; kind = c and CONTAINERS.get(s.q(s.q(c) + V_LOAD))
                if not kind or kind == 'struct' or s.q(c) in s.elem: continue
                t, make = (0x60, 0x68) if kind == 'list' else (0x78, 0x80); h = s.vcall(c, t)
                o = s.vcall(c, make, 0xdead, 0, s.heap)
                n = s.elem[s.q(c)] = s.cstr(s.vcall(o, V_CLASSNAME)); assert hash64(n.encode()) == h and h in s.objs, n
        s.info = {h: s.vcall(o, V_TYPEINFO) for h, o in s.objs.items()}
    def set_value(s, acc, val):
        """acc: 4 qwords of a prop accessor. Does its setValueFromBgyml take the value?"""
        d, t, o = byml({'v': val}); a = s.put(d); tk, v = struct.unpack_from('<II', d, o + 4); m = s.put(struct.pack('<4Q', *acc))
        return bool(s.call(s.q(acc[0] + 0x20), m, a, o | t << 32, v | (tk >> 24) << 32) & 1)
    def load(s, c, val):
        """Does the container's loadBgyml take the value without a warning?"""
        d, t, o = byml({'v': val}); a = s.put(d); tk, v = struct.unpack_from('<II', d, o + 4); s.warned = 0
        s.vcall(c, V_LOAD, a, v | (tk >> 24) << 32, 0, s.heap); return s.warned == 0
    def strings_read(s, run):
        """Strings of the exe's data the code reads while run() executes, in order."""
        seen = []; h = s.u.hook_add(UC_HOOK_MEM_READ, lambda u, t, a, z, v, ud: seen.append(a) if z == 1 and BASE <= a < BASE + len(P.img) else None)
        s.u.ctl_flush_tb()
        run(); s.u.hook_del(h); return [s.cstr(a) for a in dict.fromkeys(seen)]
    def text(s, t, a):
        """The value at an address, as the schema has it. t: a value type from classify()."""
        def f32(bits):
            x = struct.unpack('<f', struct.pack('<I', bits))[0]; r = next(r for r in ('%.*g' % (n, x) for n in range(1, 10)) if F32(float(r)) == bits); return repr(float(r)).removesuffix('.0')
        ints = lambda f: struct.unpack('<%d%s' % (SIZE.get(t, 4) // struct.calcsize(f), f), s.u.mem_read(a, SIZE.get(t, 4)))
        if t == 'str': v = s.cstr(s.q(a)); assert not set(v) & set('\t\r\n'), v; return v
        if t == 'curve': ty, mx, d = s.curve(a); return '/'.join([ty, *map(f32, (mx,) + d)])
        if t in ('f32', 'vec2', 'vec3', 'rgba'): return '/'.join(map(f32, ints('I')))
        return '/'.join(map(str, ints({'bool': 'B', 'u32': 'I', 'u64': 'Q'}.get(t, 'i'))))
    def entries(s, c, count, at, t, where):
        """The one default all entries of an empty container have."""
        v = {s.text(t, at(j)) for j in range(count)}; assert len(v) == 1, (where, v); return v.pop()
    def classify(s, accepts, read_value, where):
        got = tuple(k for k, v in PROBES.items() if accepts(v))
        if got in SIGNATURES: return SIGNATURES[got]
        if got: raise Exception('%s: value type accepts %s' % (where, got))
        # an enum: takes no probe, only its own names. "\x01" differs from every name at the first character.
        names = [n for n in s.strings_read(lambda: accepts('\1')) if n and accepts(n)]
        if not names: raise Exception('%s: value type accepts nothing' % where)
        vals = []
        for n in names: accepts(n); vals.append(read_value() if read_value else None)
        assert all(' ' not in n and '=' not in n for n in names), names
        return ('enum', tuple(zip(names, vals)))

def is_base(args):
    """Runtime type info: for each type of the slice, the types it derives from."""
    e = is_base.e; hs = list(e.objs); out = {}
    for h in hs[args[0]::args[1]]:
        ti = e.info[h]; fn = e.q(e.q(ti)); out[h] = [b for b in hs if b != h and e.call(fn, ti, e.info[b]) & 1]
    return out
def init(prefix): load_image(prefix); is_base.e = Extractor()

def main(prefix, out, procs):
    load_image(prefix); e = Extractor(); enums = {}; cache = {}
    def code_of(c):
        if isinstance(c, str): return c
        return 'e%d' % enums.setdefault(c[1], len(enums))
    refused = {}
    def after_refusal(t, at, where):
        """What a refused entry reads as where there is no default: 0 everywhere, except for some enums."""
        v = e.b(at) if t == 'bool' else e.i(at)
        if isinstance(t, str): assert v == 0 or t == 'str' and e.cstr(e.q(at)) == '', where
        else: assert refused.setdefault(code_of(t), v) == v, where
    def prop(acc, address, where):
        if acc[0] not in cache: cache[acc[0]] = e.classify(lambda v: e.set_value(acc, v), lambda: e.i(acc[1]), where)
        return code_of(cache[acc[0]]), e.text(cache[acc[0]], address)
    def u64_signature():
        SIGNATURES[('int', 'uint', 'uint-big', 's64', 'u64', 'u64-big')] = 'u64'
    u64_signature()
    lines = []; stats = collections.Counter()
    for h, o in sorted(e.objs.items(), key=lambda t: e.name[t[0]].encode()):
        n = e.name[h]; mem = []
        embeds = {g[0]: g for g in e.members(o, V_EMBEDS)}
        e.call(INIT_DEFAULTS, o, e.heap, 1)
        new = e.call(e.fac[h], e.heap); e.call(INIT_DEFAULTS, new, e.heap, 1)   # stays empty; the probes only touch o
        for g, d in zip(e.members(o, V_PROPS), e.getters(new, V_FORMAT_PROPS)): assert g[0] == d[0], n; mem.append((e.cstr(g[0]), 'prop', *prop(g[8], d[1], n + '.' + e.cstr(g[0]))))
        for g, d in zip(e.members(o, V_COMPOSITES), e.getters(new, V_FORMAT_COMPOSITES)):
            assert g[0] == d[0], n; empty = d[1]; key = e.cstr(g[0]); c = g[5]; fn = e.q(e.q(c) + V_LOAD); kind = CONTAINERS.get(fn); where = n + '.' + key
            elem = e.elem.get(e.q(c))
            if kind == 'struct':
                eg = embeds.pop(g[0]); t = e.cstr(eg[5]); assert e.info[hash64(t.encode())] == eg[6] and e.cstr(e.vcall(c, V_CLASSNAME)) == t, where
                mem.append((key, 'struct', t))
            elif kind == 'list': mem.append((key, 'list', e.i(c + 0x20), max(e.i(c + 0x24), 0), elem))
            elif kind == 'map': mem.append((key, 'map', e.i(c + 0x28), elem))
            elif kind == 'enummap':
                ks = tuple(e.cstr(e.q(e.q(c + 0x18) + 8 * k)) for k in range(e.i(c + 0x2c))); mem.append((key, 'enummap', e.i(c + 0x28), code_of(('enum', tuple((k, j) for j, k in enumerate(ks)))), elem))
            elif fn == PROPLIST:
                cfg = e.q(c + 8); fixed = e.i(cfg + 4)
                if e.q(c) not in cache:
                    # a fixed-size list takes its default for a bad value without a warning; as a dynamic one, the same setter warns
                    e.u.mem_write(cfg + 4, b'\xff' * 4); cache[e.q(c)] = e.classify(lambda v: e.load(c, [v]), lambda: e.i(e.q(c + 0x18)), where)
                    e.load(c, [None]); after_refusal(cache[e.q(c)], e.q(c + 0x18), where)
                    e.u.mem_write(cfg + 4, struct.pack('<i', fixed))
                t = cache[e.q(c)]; mem.append((key, 'proplist', e.i(cfg), max(fixed, 0), code_of(t)))
                if fixed > 0: assert e.i(empty + 0x24) == fixed, where; mem[-1] += e.entries(empty, fixed, lambda j: e.q(empty + 0x18) + j * SIZE.get(t, 4), t, where),
                else: assert e.i(empty + 0x24) == 0, where
            else:
                # PropMap has its mode at +0x28 and any keys; PropEnumMap points to its settings (mode first) and reads fixed keys.
                r = e.q(e.q(c) + V_RESOLVE); word = struct.unpack('<8I', e.u.mem_read(r, 32))
                ldr = [((w >> 10 & 0xfff) * (8 if w >> 30 == 3 else 4), w >> 30) for w in word if (w & 0xbfc003e0) == 0xb9400000]  # ldr w/x, [x0, #n]
                if ldr[0] == (0x28, 2):
                    if e.q(c) not in cache: cache[e.q(c)] = e.classify(lambda v: e.load(c, {'k': v}), lambda: e.i(e.q(c + 8) + 0x28), where); e.load(c, {'k': None}); after_refusal(cache[e.q(c)], e.q(c + 8) + 0x28, where)
                    mem.append((key, 'propmap', e.i(c + 0x28), code_of(cache[e.q(c)])))
                else:
                    assert ldr[0][1] == 3, where; off = ldr[0][0]; mode = e.i(e.q(c + off))
                    if e.q(c) not in cache:
                        ks = tuple(k for k in e.strings_read(lambda: e.load(c, {'\1': i})) if k)
                        cache[e.q(c)] = ks, e.classify(lambda v: e.load(c, {ks[0]: v}), None, where)
                        assert e.load(c, {'\1': None}) and not any(e.load(c, {k: None}) for k in ks), where  # each is a key it looks for
                    ks, vt = cache[e.q(c)]; mem.append((key, 'propenummap', mode, code_of(('enum', tuple((k, j) for j, k in enumerate(ks)))), code_of(vt)))
                    mem[-1] += e.entries(empty, len(ks), lambda j: e.vcall(empty, V_GETPROP, e.put(struct.pack('<Q', e.put(ks[j].encode() + b'\0')))), vt, where),
        assert not embeds, n; assert len({m[0] for m in mem}) == len(mem) and all('\t' not in m[0] for m in mem), n
        lines.append((h, n, mem)); stats.update(m[1] for m in mem)
        for m in mem:
            if m[1] not in('prop', 'struct'): stats[(m[1], m[2])] += 1
    assert not e.unknown, e.unknown
    with multiprocessing.Pool(procs, init, (prefix,)) as p:
        n = procs * 4; bases = {k: v for r in p.imap_unordered(is_base, [(k, n) for k in range(n)]) for k, v in r.items()}
    with open(out, 'w', encoding='utf8', newline='\n') as fo:
        fo.write('# TotK 1.2.1 parameter types, read out of the exe by tools/ParamSchema/extract.py. Tab-separated.\n'
                 '# E id name=value...                          an enum (or the fixed keys of an enum map, in order); then what a refused entry of a list or map of any length reads as, if not 0\n'
                 '# T class [base classes, nearest and further, comma-separated]; its members follow: values, then the rest, each in the order the exe visits them\n'
                 '# prop key value default | struct key class | list key mode count class | map key mode class | enummap key mode enum class\n'
                 '# proplist key mode count value [default] | propmap key mode value | propenummap key mode enum value default\n'
                 '# default: what the member, or an entry of the container, reads as when no file sets it. Enums as their number, parts of a vector or colour with "/" between them, a curve as type/MaxX/data\n'
                 '# mode 0: never looks at the parent. count 0: any length. value: bool s32 u32 u64 f32 str vec2 vec3 ivec2 ivec3 rgba curve eN\n')
        for c, k in enums.items(): fo.write('E\t%d\t%s%s\n' % (k, ' '.join(a if b is None else '%s=%d' % (a, b) for a, b in c), '\t%d' % refused['e%d' % k] if refused.get('e%d' % k) else ''))
        for h, n, mem in lines:
            fo.write('T\t%s\t%s\n' % (n, ','.join(sorted(e.name[b] for b in bases[h]))))
            for m in mem: fo.write('\t'.join([m[1], m[0], *map(str, m[2:])]) + '\n')
    print(len(lines), 'types,', len(enums), 'enums,', sum(map(len, bases.values())), 'base pairs'); [print(' ', k, v) for k, v in sorted(stats.items(), key=str) if v]

if __name__ == '__main__': main(sys.argv[1], sys.argv[2], int(sys.argv[3]) if len(sys.argv) > 3 else 8)
