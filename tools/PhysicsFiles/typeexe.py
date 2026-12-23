# Writes the types that the Havok library inside the TotK 1.2.1 exe knows, and what it does to an object of each after
# loading it, for the library to embed. Everything is asked from the running exe.
# Usage: python typeexe.py <main121> <HavokTypes-1.2.1.txt>
import sys, struct
from havok import *
from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM

def constant(u, f, md=Cs(CS_ARCH_ARM64, CS_MODE_ARM)):
    "a function that does nothing but set one member to a constant: (offset, size, value), else None"
    reg = {'wzr': 0, 'xzr': 0}
    for _ in range(8):
        i = next(md.disasm(bytes(u.mem_read(f, 4)), f)); a = [x.strip(' []') for x in i.op_str.split(',')]; f += 4
        if i.mnemonic == 'b' : f = int(a[0][1:], 16)
        elif i.mnemonic in ('mov', 'movz', 'orr') and a[-1][0] == '#' and (i.mnemonic != 'orr' or a[1] == 'wzr'): reg[a[0]] = int(a[-1][1:], 0)
        elif i.mnemonic in ('str', 'strb', 'strh') and a[0] in reg and a[1] == 'x0' and '!' not in i.op_str:
            r = int(a[2][1:], 0) if len(a) > 2 else 0, {'str': 8 if a[0][0] == 'x' else 4, 'strb': 1, 'strh': 2}[i.mnemonic], reg[a[0]]
            return r if next(md.disasm(bytes(u.mem_read(f, 4)), f)).mnemonic == 'ret' else None
        else: return None

def linking(E, T, t, char, byte):
    "what linking does to a member of the type: one letter, see the head of the table"
    d = T[t]; kind = (d['format_'] or 0) & 31; n = max(d['size_'] & 0xffff, 16) + 31 & ~15; res = []
    if kind not in (3, 6, 8): return '-'
    for index in (2, 0):      # to three things right after it, and to nothing
        data = bytearray(b'\xa5' * n + bytes(16)); struct.pack_into('<I', data, 0, index); E.log.clear()
        try: p, _ = E.load(E.file(T, bytes(data), [(t, 1, 0, 1), (char if kind == 3 else byte, 1, n, 3)], [(t, [0])]))
        except Exception: return '?'
        if not p:
            return '-' if any('Failed to apply' in x for x in E.log) else '?'
        res.append(bytes(E.u.mem_read(p, n)).rstrip(b'\xa5'))
    q = lambda *a: struct.pack('<Q%di' % (len(a) - 1), *a); a = DATA + 0x20 + n      # the data starts at 0x20
    known = {'P': (q(a), q(0)), 'R': (q(n), q(0)), 'A': (q(a, 3, 3 - 2 ** 31), q(0, 0, -2 ** 31)), 'B': (q(n, 3), q(0, 0)), 'V': (struct.pack('<2I', n, 3), bytes(8)), 'N': (bytes(4), bytes(4))}
    for k, v in known.items():
        if [x.rstrip(b'\xa5') for x in v] == res and (k != 'N' or d['full'] == 'nullptr_t'): return 'S' if k == 'P' and kind == 3 else k
    return '?'

if __name__ == '__main__':
    P.load_image(sys.argv[1]); E = Havok(); u = E.u; T = E.types(); after = {}; virtual = {}; now = [0]; char, byte = (next(t for t in T if T[t]['full'] == x) for x in ('char', 'hkUint8'))
    def values(base):
        "the list of (offset, value) of the type an initializer is called for"
        k = E.i(u.reg_read(X[1]))
        if k < 0: return []
        e = E.q(E.q(u.reg_read(X[0])) + base) + k * 0x18; l = E.q(e + 8); return [(E.q(l + 16 * i), E.q(l + 16 * i + 8)) for i in range(E.i(e + 16))]
    def on_after(*_): after.setdefault(now[0], values(0x38)); u.reg_write(X[0], 0); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
    def on_virtual(*_): virtual.setdefault(now[0], values(0x18))
    u.hook_add(UC_HOOK_CODE, on_after, begin=AFTER_INIT, end=AFTER_INIT); u.hook_add(UC_HOOK_CODE, on_virtual, begin=VTABLE_INIT, end=VTABLE_INIT)
    same = {}; order = []; canon = {}; shape = lambda d: (d['format_'], d['sub_'] and T[d['sub_']]['hash'], d['size_'], d['flags_'], [f[:3] + (T[f[3]]['hash'],) for f in d['fields']])
    for t, d in T.items():      # some templates are there more than once
        k = d['full'], d['hash']; o = same.setdefault(k, t); canon[t] = o
        assert shape(d) == shape(T[o]); T[o]['registered'] |= d['registered']
        if o == t: order.append(t)
    num = {t: i + 1 for i, t in enumerate(order)}; ref = lambda t: num[canon[t]] if t else 0; out = []; bad = []; C = {}
    for t in order:
        d = T[t]; now[0] = t; loads = 0
        if d['size_']:
            E.log.clear(); f = E.file(T, bytes((d['size_'] & 0xffff) + 15 & ~15), [(t, 1, 0, 1)], [])
            try: r = E.load(f); loads = int(r[0] != 0 and canon.get(r[1]) == t)
            except Exception: loads = 2      # the function that finds its virtual tables needs the running game
        # the last function of the list runs first
        fs = [(o, constant(u, f), f) for o, f in after.get(t, [])[::-1]]
        ini = ';'.join('%x:%x:%x' % (o + c[0], c[1], c[2]) if c else '%x@%x' % (o, f) for o, c, f in fs) or '-'
        vts = ';'.join('%x' % o for o, _ in virtual.get(t, [])) or '-'; s = d['size_'] or 0
        if loads == 1: link = linking(E, T, t, char, byte)
        else: link = '-'
        num_ = lambda v: '-' if v is None else '%x' % v
        out.append('\t'.join(['T', d['full'], '%08x' % d['hash'], str(ref(d['parent'])), num_(d['format_']), str(ref(d['sub_'])), num_(d['size_'] and s & 0xffff), num_(d['size_'] and s >> 16 & 0xffff), num_(d['flags_']), str(loads), link, vts, ini] +
                             ['%s=%s' % (k, ref(v) if k[0] == 't' else '%x' % v) for k, v in d['args']]))
        out += ['\t'.join(('M', n or '-', '%x' % o, '%x' % f, str(ref(m)))) for n, o, f, m in d['fields']]; C[loads] = C.get(loads, 0) + 1
        if not loads and d['size_']: bad.append((d['full'], d['registered'], E.log[:3]))
    head = ('# The types of the Havok library inside the TotK 1.2.1 exe, written by tools/PhysicsFiles/typeexe.py. Tab-separated, hexadecimal but for the numbers of types (from 1, in order).\n'
            '# T name hash parent format sub-type size align flags loads links virtual-tables after template-arguments...\n'
            '#   loads: 1 = a file can have an object of it, 2 = its virtual tables could not be read out\n'
            '#   after: what the game writes into an object after loading a file with patches, offset:size:value, or offset@function if it is more than that\n'
            '#   links: what the game writes where a patch of the type is. P: address (8 bytes); S: the same, only to characters; R: distance from itself (8); A: address, count (4), count | 80000000 (4);\n'
            '#     B: distance (8), count (4); V: distance (4), count (4); N: only sets 4 bytes to 0; -: refuses the file; ?: more than that\n'
            '# M member offset flags type\n')
    open(sys.argv[2], 'w', newline='\n', encoding='utf8').write(head + '\n'.join(out) + '\n'); print(len(T), 'types,', len(order), 'different', C); print(bad[:10])
