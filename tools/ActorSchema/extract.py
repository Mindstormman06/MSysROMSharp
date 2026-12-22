# Writes ActorComponents-1.2.1.txt, the library's table of the component slots of an actor, from the TotK 1.2.1 exe.
# The exe's code answers every question: it makes one actor per reference name (slots a component fills, order), and each
# component is made on its own and given a missing document, then one of no known class (what it loads, what it refuses).
# Usage: python extract.py <image prefix> <ParamSchema-1.2.1.txt> <out.txt>
import sys
from actorexe import *

COMMON = 'engine__component__ComponentParamBase'     # every component's getBlackboardTables looks for this one
LATE, LOOK_IK = 142, 99                          # made by initializeAdditionalComponents_ (99: also like the others)
V_PRELOAD, V_TABLES, V_INIT, V_POST = 0x20, 0x38, 0x48, 0x50
# loaded in a way the test does not see. Read in the code: how, limit, class, missing, other class
KNOWN = {9: ('post', 127, 'engine__actor__AIInfo', 'refuse', 'refuse'),                 # AIInfoComponent::postInitialize 0x710245bea4
         21: ('table', 255, 'engine__actor__GameParameterTable', 'refuse', 'refuse')}   # GameParameterTableComponent::loadComponents 0x7100e89018
# What the test cannot see, because the component needs the running game before it looks at its document. Read in the code.
MISSING = {
    7: 'accept',     # RetargetScale: raw file, postInitialize always succeeds
    8: 'refuse',     # AS: postInitialize needs the file (and a model)
    26: 'accept',    # ActorLogicNode::postInitialize 0x71010f355c looks the path up in a table; it always succeeds
    47: 'refuse',    # CaveEnvironment::postInitialize
    59: 'accept', 67: 'accept',     # DestructiblePiece 0x71015b1248, EffectBlur 0x71015cb814: raw file, both steps always succeed
    97: 'crash',     # Lifter::postInitialize 0x7101192ad0 reads the document without a check
    138: 'refuse',   # Shop::postInitialize
}

# The same for a document of another class.
OTHER = {127: 'refuse',     # ReplaceModel::postInitialize 0x710125880c: 0x7101632004 leaves nothing of a document of another class
         138: 'refuse',     # Shop::postInitialize 0x71010d57c4
         140: 'crash',      # SoundFlap::postInitialize 0x71011151d4 uses the cast, 0x7101115c14, without a check
         157: 'crash',      # UMiiDisguiseConfig::postInitialize 0x7101671db4, 0x7101671efc uses the cast without a check
         160: 'crash'}      # WeakPointUser::postInitialize 0x7101673980, 0x7101673c68, 0x7101673cc0

def make(e, slot, ref):
    """The component a slot's create function makes for a path, and the actor it was given."""
    act = e.alloc(0x1000); e.u.mem_write(act, b'\0' * 0x1000); sp = e.alloc(16); e.w(sp, e.put(ref.encode() + b'\0')); return e.call(e.entries[slot][0], e.heap, sp, act), act

def probe(e, c, act, doc):
    """Runs one component's own loading code. Returns what it asked for and when, and how it took the document."""
    u = e.u; r = {'pre': [], 'init': [], 'raw': [], 'post': [], 'table': [], 'seen': []}
    ctx = e.alloc(0x100); u.mem_write(ctx, b'\0' * 0x100); b = e.alloc(0x40); u.mem_write(b, b'\0' * 0x40); e.w(ctx, act, e.heap, e.heap, 0, 0, 0, 0, b)
    lst = e.alloc(0x40); e.w(lst, e.alloc(0x4800)); u.mem_write(lst + 8, struct.pack('<iiii', 0x40, 0, 0, 0))
    e.given = doc; e.asked = []; e.raw = []; e.last = 0; r['steps'] = e.vcall(c, V_STEPS)
    def run(f, *a):
        try: return e.call(e.q(e.q(c) + f), c, *a)
        except Exception: return 'crash'
    run(V_PRELOAD, ctx); r['pre'] = e.asked[:]; e.w(b + 0x18, doc); e.checked.clear(); run(V_TABLES, lst, ctx); r['table'] = e.checked[:]; e.asked.clear()
    for f, st in [(V_INIT, k) for k in range(r['steps'])] + [(V_POST, 0)]:
        e.checked.clear(); v = run(f, ctx, st)
        if f == V_INIT and st == 0: r['init'] = e.asked[:]
        if f == V_POST: r['post'] = e.asked[:]
        r['raw'] += e.raw; e.raw = []; r['seen'] += e.checked; r['end'] = v if v == 'crash' else ('refuse', 'accept')[v & 1]
        if r['end'] != 'accept': break
    r['at'] = e.last; return r

# What these take their document as; the test ends before it sees that. Same functions.
CLASSES = {127: 'game__component__ReplaceModelParam', 138: 'game__component__ShopParam', 140: 'game__component__SoundFlapParam'}

def main(prefix, schema, out):
    P.load_image(prefix); e = ActorExe(ppref.read_schema(schema)); u = e.u; N = len(e.entries)
    # initialization order, and the components that are initialized before all others
    o = e.alloc(0x700); e.w(o, V_GAMEACTOR); a = e.call(ORDER_LIST, o); order = list(u.mem_read(e.q(a + 8), e.i(a))); assert sorted(order) == list(range(N))
    first = [x for f in FACTORIES for x in u.mem_read(e.q(f + 0x30), e.i(f + 0x28))]
    # which slots a component fills: actors with one reference
    fills = {}; at = 'Actor/A.engine__actor__ActorParam.bgyml'; short = 'Work/C/B.x__Y.gyml'; long = 'Work/' + 'a/' * 150 + 'b.x__Y.gyml'
    def actor(**refs):
        doc = byml({'Components': refs})[0]; e.reset(); e.assemble('A', lambda p: doc if p == at else None); return e.slots()
    for ref in dict.fromkeys(e.refs):
        c = actor(**{ref: short})
        for i, x in enumerate(c):
            if x and e.refs[i] == ref and ref: assert e.owner(i) in (i, *fills), i
            if x and e.refs[i] == ref and e.owner(i) == i: fills[i] = [j for j, y in enumerate(c) if y == x and j != i]
    # loading
    e.reset(); types = {}; new = {}
    for f in e.fac.values(): o = e.call(f, e.heap); n = e.cstr(e.vcall(o, V_CLASSNAME)); types[e.vcall(o, V_TYPEINFO)] = n; new[n] = f
    e.checked = []; none = e.put(code(0xd2800000, 0xd65f03c0)); e.top = e.q(e.heap + 0x40)     # an object that is of no class
    u.hook_add(UC_HOOK_CODE, lambda u, a, z, ud: e.checked.append(types.get(u.reg_read(X[1]), '?')), begin=none, end=none); u.ctl_flush_tb()
    def block(u, a, z, ud): e.last = a
    u.hook_add(UC_HOOK_BLOCK, block); find = e.find
    def documents():
        vt = e.alloc(0x400); e.w(vt, *[none] * 0x80); obj = e.alloc(0x2000); u.mem_write(obj, b'\0' * 0x2000); e.w(obj, vt)
        def doc(o): d = e.alloc(0x200); u.mem_write(d, b'\0' * 0x200); u.mem_write(d + 0x164, struct.pack('<i', 1 << 28)); e.w(d + 0x150, o); return d
        return doc, doc(obj)
    L = []; e.given = 0
    for i in range(N):
        if i == LATE:       # only made after all others, for an actor with sound
            def get(ref): e.find = find; c = actor(SLinkRef=short, XLinkRef=short, SoundOcclusionRef=ref); return c[i], e.actor
            made = None; how_made = 'late'
        else:
            def get(ref): e.reset(); return make(e, i, ref)
            made = get('')[0]; how_made = 'always' if made else 'path'
        if i != LATE and i not in fills and i not in (LOOK_IK,): L.append([i, e.refs[i], '-', 'never', '-', 0, 0, '-', '-', '-', '-', '-']); continue
        def run(ref, cls=''):
            c, act = get(ref); e.find = lambda p: e.given; doc, bad = documents(); r = probe(e, c, act, 0 if cls == '' else bad if cls is None else doc(e.call(new[cls], e.heap))); r['name'] = e.name(c); return r
        a, b, c = run(short), run(short, None), run(long)
        how = next((k for k in ('raw', 'pre', 'init', 'post') if a[k]), 'none'); cut = max([len(p) for k in (('raw',) if a['raw'] else ('pre', 'init', 'post')) for p in c[k]], default=0)
        table = b['table'][0] if b['table'] else '-'; cls = next((x for x in b['seen'] if x != COMMON), table if table != COMMON else '-')
        missing = MISSING.get(i) or a['end']; wrong = b['end']
        if wrong != 'accept':       # is it the class? Not if nothing asked for one, or if a document of that class ends the same way
            if cls == '-' or (g := run(short, cls))['at'] == b['at'] and wrong == g['end'] == 'crash': wrong = '-'
        if how == 'none': missing = wrong = '-'
        if i in KNOWN: how, cut, cls, missing, wrong = KNOWN[i]
        if i in OTHER and wrong == '-': wrong = OTHER[i]
        if cls == '-': cls = CLASSES.get(i, cls)
        L.append([i, e.refs[i], a['name'], how_made, how, cut, a['steps'], cls, table, missing, wrong, ' '.join(map(str, fills.get(i, []))) or '-'])
        if i in MISSING and a['end'] != MISSING[i]: print('slot %d %s: %s, though the test says %s' % (i, e.refs[i], MISSING[i], a['end']))
    with open(out, 'w', encoding='utf8', newline='\n') as f:
        f.write('# The component slots of a GameActor, read out of the TotK 1.2.1 exe by tools/ActorSchema/extract.py. Tab-separated.\n'
                '# C slot reference component made loaded limit steps class table missing other fills\n'
                '#   made: path (if the actor names a file) | always | late (after all others, see initializeAdditionalComponents_) | never\n'
                '#   loaded: pre (preloadPrepare) | init (first initialize step) | post (postInitialize) | table (GameParameterTable) | raw (a file that is not a document, first step; with a class under table, also like pre with a limit of 255) | none\n'
                '#   limit: longest file name in bytes, the rest is cut off. class: what the component takes the document as. table: the class getBlackboardTables looks for\n'
                '#   missing, other: what happens without the document, or with one of another class: accept | refuse (the actor is not made) | crash. - : not known, or nothing to load\n'
                '#   fills: the slots of its base classes, which hold the same component\n'
                '# First: components that are initialized before the others. Order: the order within a step\n')
        for l in L: f.write('\t'.join(map(str, ['C'] + l)) + '\n')
        f.write('First\t%s\nOrder\t%s\n' % (' '.join(map(str, first)), ' '.join(map(str, order))))
    print(len(L), 'slots')

if __name__ == '__main__': main(*sys.argv[1:4])
