# Which files the components of an actor ask for beyond their own document, found by running the TotK 1.2.1 exe's own preloadPrepare,
# getBlackboardTables and initialize on each component, with the documents it asks for loaded and linked by the exe.
# The rest of the game is not there: address 0 is readable and full of zeros, and a function pointer read from it returns 0.
# A component is run again until every document it asks for is loaded.
# Usage: python files.py <image prefix> --table <ActorFiles-1.2.1.txt>                 which strings of a document name further files
#        python files.py <image prefix> --cases <out.txt.gz> [cases]                    made-up documents
#        python files.py <image prefix> <romfs> <out.bin> [processes] [every nth chunk]  every actor of the romfs, as hashes
#        python files.py <image prefix> <romfs> --text <actor>...
import sys, os, re, zlib, hashlib, multiprocessing, time, json, gzip, random, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))     # ParamSchema has an extract.py too
import extract as EX
import reference as F
from actorexe import *
from ppexe import byml

FORMATTER, FIX_RESOURCE_PATH = 0x71047275c0, 0x7104638cc8     # the object components format paths with; the vtable of the game's own (its first function: game::resource::FixResourcePath)
FLUSH, FLUSH_SIZE, FLUSH_CALL, FREE = P.WARN, 0x1c4, 0x710091b91c, 0x7108000000       # sead::PrintFormatter::flush, which ppref replaces, and where the function that makes the name of a model's .baev calls it; room for a copy
G_GRAPHICS = 0x710462f3a0       # engine::graphics::GraphicsModule::sInstance: a model component looks whether a scene is there
AI_INITIALIZE = 0x71007a3dc0  # engine::ai::AIControllerSet::initialize: here it answers whether the files are there
LIMIT = 20000000
CREATE_ACTOR = 0x7100ab92cc   # engine::actor::ActorMgr::requestCreateActorAsync(this, name, ...): loads Pack/Actor/<name>.pack first; the result (0: fine) goes to the address at sp+8
GET_BOOL_EXP = 0x71007aab98      # gmd::GameDataMgr::getBoolExp(this, out, hash): 1 if the save data has such an entry. A shop refuses goods whose entry is not in the list of the save data
SWEEP_OUT_ELEMENT = 0x710103715c    # game::sweepout::SweepOutElement::initialize: comes after everything that depends on files, and needs the actor's model
FIND_SIZE = 0x7100d55ed0      # ares::System::findResourceSize(this, path, 0): 0 if there is no such file
POST_OK = (6, 9, 18, 25, 38, 43, 45, 48, 57, 61, 77, 84, 95, 121, 122, 129, 137, 138, 148, 162, 165)       # the components whose postInitialize runs alone: it succeeds on the files of real actors
POST = POST_OK + (130, 160)                      # and those where it asks for files before it needs the rest of the game
STRICT = {137}                # where a write to address 0 is a crash of the game and not something missing here
NOT_HERE = {46, 47, 156}      # Cave, CaveEnvironment: what they ask for depends on the scene. UMii: its models come from UMiiConstructionMgr
# Classes of documents that the exe does not check here, or only with more of the game around; the names of the files have them
TAKEN_AS = {'phive__' + c: n for c, n in dict(RigidBodyControllerEntityParam='ControllerEntityNamePathAry[]/FilePath', RigidBodyControllerSensorParam='ControllerSensorNamePathAry[]/FilePath',
    LookIKResourceVariationUnitParam='LookIKControllerNamePathAry[]/FilePath > ParamVariationInfoArray[]/FilePath', TailBoneResourceVariationUnitParam='TailBoneControllerNamePathAry[]/FilePath > VariationInfoArray[]/FilePath',
    ConstraintControllerParam='ConstraintControllerPath', FishBoneControllerParam='FishBoneControllerNamePathAry[]/FilePath', BonePrecomputingParam='BonePrecomputingPath', LookingControllerParam='LookingControllerNamePathAry[]/FilePath',
    EyeTextureScrollControllerParam='EyeTextureScrollNamePathAry[]/FilePath', BoneGroupParam='HelperBoneControlBoneGroup[]/FilePath', FootIKParam='PathFootIK', HandIKParam='PathHandIK', BoneModifierParam='PathBoneModifier',
    ClothReaction='ClothReaction[]/FilePath', ClothAdvancedOption='ClothAdvandecOption[]/FilePath', RagdollStructureParam='RagdollStructure[]/FilePath', RagdollReactionParam='RagdollReaction[]/FilePath',
    RagdollAnimationDriveParam='RagdollReactionList[]/FilePath > AnimationDrive[]/FilePath').items()}
TAKEN_AS = {'ControllerSetPath > ' + n: c for c, n in TAKEN_AS.items()} | {'ControllerSetPath > ClothReactionDefault': 'phive__ClothReaction', 'ControllerSetPath > RagdollReactionList[]/FilePath > Reaction[]/FilePath': 'phive__RagdollReactionParam'}

# Classes of the slots whose class the exe does not ask for, as the files of the actors have them
REAL = {i: c if '__' in c else 'game__component__' + c for i, c in {7: 'engine__component__RetargetScale', 33: 'AreaRendererParam', 47: 'CaveEnvironmentParam', 58: 'DestructibleParam', 62: 'DuplicatedASParam', 63: 'DuplicatedModelParam',
    68: 'EmotionParam', 80: 'engine__component__ModelInfo', 81: 'engine__component__PhysicsParam', 82: 'engine__component__ReactionParam', 86: 'GroundControlParam', 89: 'HiddenKorokGimmickParam', 91: 'HorseReinsOrSaddleParam',
    103: 'MiasmaConversionParam', 107: 'NavMeshObjectParam', 110: 'PathFindingParam', 111: 'PerceptionEmitterParam', 114: 'PersonalityParam', 120: 'PlayerHouseParam', 125: 'RagdollReactionControllerParam', 126: 'RaumiGolemParam',
    127: 'ReplaceModelParam', 131: 'SageSoulRef', 133: 'SensorHitParam', 136: 'ShootableParam', 138: 'ShopParam', 140: 'SoundFlapParam', 145: 'SpFigureParam', 147: 'SwarmParam', 153: 'TravelerParam', 164: 'ActorMergeParam'}.items()}
C_, B_ = 'ControllerSetPath > ', 'SchedulerParamPath > '; L_, T_ = C_ + 'LookIKControllerNamePathAry[]/FilePath', C_ + 'TailBoneControllerNamePathAry[]/FilePath'
# What a component refuses because of the values in its files: slot, step, member, test, when. Found by running each component with
# every member of its documents set to odd values in turn (--odd does that again); those with an address were read in the code.
RULES = [
    (2, 1, 'SubModels[]/FmdbName', 'empty', '/FmdbName'), (2, 1, 'SubModels[]/ModelProjectName', 'empty', '/FmdbName'),       # ModelComponent::initialize 0x7100f239b0
    (9, 'post', 'RootAIRef PostCalcAIRef PostUpdateMatrix PostSensorAIRef', 'empty', '-'),       # AIInfoComponent::postInitialize 0x710245bea4
    (10, 2, C_ + 'ShapeNamePathAry[]/FilePath', 'empty', '-'), (10, 2, C_ + 'RagdollReactionList[]/FilePath', 'empty', '-'), (10, 2, T_, 'empty', '-'), (10, 2, L_, 'empty', '-'),
    (10, 'post', C_ + 'RigidBodySensorNamePathAry[]/FilePath', 'empty', '-'), (10, 'post', C_ + 'MatterRigidBodyNamePathAry[]/FilePath', 'empty', '-'), (10, 'post', C_ + 'RigidBodyEntityNamePathAry[]/FilePath', 'empty', '-'),
    (10, 'post', T_ + ' > BoneInfoArray', 'empty', '-'), (10, 'post', T_ + ' > BoneInfoArray[]/EnableSimPoint', 'none', '-'), (10, 'post', T_ + ' > VariationInfoArray', 'empty', '-'), (10, 'post', T_ + ' > VariationInfoArray[]/FilePath', 'empty', '-'),
    (10, 'post', L_ + ' > BoneInfoArray', 'empty', '-'), (10, 'post', L_ + ' > ParamVariationInfoArray', 'empty', '-'), (10, 'post', L_ + ' > ParamVariationInfoArray[]/FilePath', 'empty', '-'),
    (10, 'post', L_ + ' > ParamVariationInfoArray[]/FilePath > MoveBoneUnitDictionary', 'empty', '-'),
    *[(i, 'post', *x) for i in (25, 165) for x in (('ActorHoldSettings', 'empty', '-'), ('ActorHoldSettings{}/MaxActors', '<1', '-'), ('ActorHoldSettings{}/Actor', 'empty', 'IsCreateFirstWithHolder'))],
    (38, 'post', 'ClientList[]', 'empty', '-'),
    (43, 0, 'BrainAinPath', 'empty', '-'), (43, 0, 'SchedulerParamPath', 'empty', '-'), (43, 0, 'ActionSlotMainAin', 'empty', '-'), (43, 1, B_ + 'InterruptSeqParam', 'empty', '!UseCustomScheduler'),
    (43, 2, B_ + 'BrainVerbs[]/ActionSeqContainer > ActionSeqs', 'empty', '-'), (43, 2, B_ + 'BrainVerbs[]/FormChangeActionSeqContainers{} > ActionSeqs', 'empty', '-'),
    *[(43, 'post', B_ + x, 'empty', '-') for x in ('InterruptSeqParam > InterruptSeqAinPath', 'MovementControlSeqParam > MoveControlSeqAinPath', 'BrainVerbs[]/ActionSeqContainer > ActionSeqs[]/AinPath', 'BrainVerbs[]/FormChangeActionSeqContainers{} > ActionSeqs[]/AinPath')],      # Brain::initialize 0x7100d35230
    (48, 1, 'Object[]/ChemicalMaterial', 'empty', '-'), (57, 'post', 'DeathProcedures', 'empty', '-'),
    (61, 0, 'DropTableResourceList', 'empty', '-'), (61, 1, 'DropTableResourceList[]', 'empty', '-'), (61, 'post', 'DropTableResourceList[] > DropTableElementResourceList[]', 'empty', '-'),
    (64, 'post', 'MaxActorContainerNum', '<1', '-'), (64, 'post', 'OffsetBones', 'empty', '!UseHardcodedValuesFromPrequel'),                     # DynamicActorContainer::postInitialize 0x7101193cac
    (84, 'post', 'ClothBoneNumForEye', '<1', '-'), (95, 0, 'DamageParameters', 'empty', '-'), (95, 1, 'LifeParameters', 'empty', '-'), (95, 'post', 'HealParameters', 'empty', '-'),
    (121, 'post', 'Object[]', 'empty', '-'), (122, 'post', 'BufferSize', '<1', '-'), (122, 'post', 'RecordInterval', '<1', '-'),
    (127, 'post', 'Fmdb', 'empty', '-'),                 # ReplaceModel::postInitialize 0x710125880c
    (129, 'post', 'Seats', 'empty', '-'),
    (137, 'post', 'ShootableActorSettings[]/KeyHash', 'key', '-'), (137, 'post', 'ShootableShareActorSettings[]/KeyHash', 'key', '-'),      # Shooter::postInitialize 0x7101017b54, 0x7101018ed8: there is no new entry for these keys, and it writes to address 0
    (138, 'post', 'GoodsList', 'empty', '-'), (138, 'post', 'GoodsList[]/ReleaseRequirements/ReleaseGameData', 'gamedata', 'IsCheckReleaseGameData'),        # Shop::postInitialize 0x71010d57c4
    (140, 'post', 'WingParamSetList', 'empty', '-'), (140, 'post', 'MaxEmitNum', '<1', 'IsEnableControllEmitPos'), (140, 'post', 'MaxEmitNum', '>2*WingParamSetList', 'IsEnableControllEmitPos'),       # SoundFlap::postInitialize 0x71011151d4
    (148, 'post', 'SweepOutElements', 'empty', '-'), (162, 'post', 'ASPlaySpeedMax', '<ASPlaySpeedMin', '-'), (162, 'post', 'ASPlaySpeedMaxWindPower', '<ASPlaySpeedMinWindPower', '-'),
]

# What happens without a file that is not a document, read in the code.
MISSING = {(2, 'Model/{%sModelProjectName}.{%sFmdbName}.bfres' % (x, x)): 'refuse:post' for x in ('', 'SubModels[]/')}       # ModelComponent::postInitialize 0x7102474994, which also wants a model of this name in the file

# Entries that are left out, read in the code: Brain::preInitialize_ 0x7100d8f6d0 loads nothing for a BrainVerb that has files already.
V_ = 'SchedulerParamPath > BrainVerbs[]/'
FIRST = {(43, V_ + 'ActionSeqContainer'): V_ + 'BrainVerb=first', (43, V_ + 'FormChangeActionSeqContainers{}'): V_ + 'BrainVerb=first'}

HEADER = '''# The members of a component's parameters that name further files, found by running the TotK 1.2.1 exe: tools/ActorSchema/files.py --table. Tab-separated.
# F slot step kind member when class missing other path
#   step: the initialization step that asks for it, or post
#   kind: doc: a parameter document. ai: a file of the AI system, see AIControllerSet::initialize. phive: a file of the physics library, whose name goes through phive::FormatResourcePath. raw: another file; its name with the members in {}: {m} as it is, {m:file} without its folders, {m:stem} without the extension too, {m:base} up to the first dot
#   member: a/b: member b of the structure a; []: each entry of a list; {}: each entry of a map; " > ": in the document that this names
#   when: the bools that have to be true, or with ! false, or names that must not be empty. ?name: it is asked for even if the name is empty. name=first: of the entries with the same value in it, only the first that names a file counts. -: none. created: those that Shooter::postInitialize 0x7101017b54 creates: see ActorFileTable.Created
#   class: what the exe takes the document as. missing, other: what happens without it, or with one of another class: accept | refuse | crash, with :step if that is not the step that asks for it. -: not seen in the parts that can be run alone
#   path: runtime: the name goes through engine::util::FormatRuntimePath first; direct: it is given to the loader as it is
# R slot step member test when: values that make a component refuse its files
#   test: empty: no text, or no entries; with more than one member: all of them. <1: a number below 1. <x: below member x. >2*x: more than twice the entries of x. none: no entry has it true. gamedata: nothing is left of the name after 0x71007dab98. key: crashes the game if the number, or for 0 the Murmur3 hash of the base name of Actor, is 0 or there twice
#   when: the bool that has to be true, or with ! false or 0. /name: a name in the document itself that must not be empty
'''

class World:
    """What a component needs to run on its own."""
    def __init__(s, e):
        s.e = e; u = e.u; e.reset(); e.asked = []; e.raw = []; e.absent = set(); s.ret = 0; s.cache = {}; s.exists = lambda p: True; u.mem_write(FIND_SIZE, code(0xd65f03c0)); e.hook(FIND_SIZE, lambda x0, x1, *a: u.reg_write(X[0], int(s.exists(e.cstr(e.q(x1))))))
        e.w(FORMATTER, FIX_RESOURCE_PATH); u.mem_map(0, 0x100000)
        def null(u, a, z, ud): u.reg_write(X[0], s.ret); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        def unmapped(u, t, a, z, v, ud):
            for n in (0x2000, 0x1000):
                try: u.mem_map(a & ~0xfff, n); return True
                except Exception: pass
            return False
        def write(u, t, a, z, v, ud):
            if s.strict: s.crashed = True; u.emu_stop()
        s.strict = s.crashed = False; u.hook_add(UC_HOOK_MEM_WRITE, write, begin=1, end=0xfff)       # address 0 itself: creating a component clears a pointer there
        s.unmapped = unmapped; u.hook_add(UC_HOOK_CODE, null, begin=0, end=0xfffff); u.hook_add(UC_HOOK_MEM_READ_UNMAPPED | UC_HOOK_MEM_WRITE_UNMAPPED, unmapped)
        def create(x0, x1, *a):
            n = e.cstr(e.q(x1)); u.mem_write(e.q(u.reg_read(UC_ARM64_REG_SP) + 8), struct.pack('<i', 0 if n else 1))
            if n: e.raw.append('Pack/Actor/%s.pack' % n)
        u.mem_write(CREATE_ACTOR, code(0x52800020, 0xd65f03c0)); e.hook(CREATE_ACTOR, create)
        s.ai = []; s.ai_exists = lambda n: True
        def ai(x0, x1, *a):       # the names in its argument
            n = [e.cstr(e.q(x1 + 0x48 + 8 * i)) for i in range(e.i(x1 + 0x40))]; s.ai.extend(n); u.reg_write(X[0], int(all(s.ai_exists(x) for x in n if x)))
        u.mem_write(SWEEP_OUT_ELEMENT, code(0xd65f03c0)); s.ai_component = None
        u.mem_write(GET_BOOL_EXP, code(0x52800020, 0xd65f03c0))
        u.mem_write(AI_INITIALIZE, code(0xd65f03c0)); e.hook(AI_INITIALIZE, ai)
        u.mem_map(FREE, 0x1000); u.mem_write(FREE, P.img[FLUSH - P.BASE:][:FLUSH_SIZE]); u.mem_write(FLUSH_CALL, code(0x94000000 | (FREE - FLUSH_CALL) >> 2))
        u.ctl_flush_tb()
    def call(s, f, *a):
        """1: succeeded, 0: refused, None: it did not come back."""
        u = s.e.u; u.reg_write(UC_ARM64_REG_SP, STACK + 0x1ff000); u.reg_write(UC_ARM64_REG_LR, RET)
        for i, v in enumerate(a): u.reg_write(X[i], v)
        s.crashed = False
        try: u.emu_start(f, RET, 0, LIMIT)
        except (UcError, struct.error): return None       # struct: more memory than there is
        return u.reg_read(X[0]) & 1 if u.reg_read(UC_ARM64_REG_PC) == RET and not s.crashed else None
    def zero(s, n): a = s.e.alloc(n); s.e.u.mem_write(a, b'\0' * n); return a
    def pool(s, n=1024):
        """The binders an initialization step loads further documents with."""
        e = s.e; p = s.zero(0x100); e.w(p + 0x10, s.zero(0x18 * n), 0, s.zero(0x30 * n)); e.u.mem_write(p + 8, struct.pack('<i', n)); e.u.mem_write(p + 0x18, struct.pack('<i', n))
        e.w(p + 0x38, 1); e.w(p + 0x48, e.put(struct.pack('<%dH' % n, *range(n)))); e.u.mem_write(p + 0x50, struct.pack('<iii', n, 0, n)); return p
    def attempt(s, slot, reference, steps, find, post=False):
        """Runs the steps of a new component. find(path): the address of a document, or 0. Returns [(step, 'doc' | 'raw' | 'ai' | 'end', path | result)]."""
        e = s.e; e.u.mem_write(0, b'\0' * 0x100000); s.strict = slot in STRICT; out = []; asked = []
        def ask(p): asked.append(p); return find(p)
        e.find = ask; c, act = EX.make(e, slot, reference); b = s.zero(0x40); ctx = s.zero(0x100); e.w(ctx, act, e.heap, e.heap, 0, 0, 0, s.pool(), b)
        if slot == 18: s.give_ai(act, ctx, steps, find)
        if slot == 2: g = s.zero(0x100); x = s.zero(16); e.w(x, x); e.w(g + 0x48, x)
        e.w(e.q(G_GRAPHICS), g if slot == 2 else 0)
        for step, f in [('pre', EX.V_PRELOAD)] + [(str(k), EX.V_INIT) for k in range(steps)] + ([('post', EX.V_POST)] if post else []):
            asked.clear(); e.raw = []; s.ai = []; r = s.call(e.q(e.q(c) + f), c, ctx, int(step) if step.isdigit() else 0)
            out += [(step, 'doc', p) for p in dict.fromkeys(asked)] + [(step, 'raw', p) for p in dict.fromkeys(e.raw)] + [(step, 'ai', p) for p in s.ai if p]
            if step == 'pre':
                l = s.zero(0x40); e.w(l, e.alloc(0x4800)); e.u.mem_write(l + 8, struct.pack('<i', 0x40)); s.call(e.q(e.q(c) + EX.V_TABLES), c, l, ctx); continue
            out.append((step, 'end', r))
            if r != 1: break
        return out
    def give_ai(s, act, ctx, steps, find):
        """EventPerformer looks at the AI component of the actor, made here from ai_component, its reference."""
        e = s.e; slots = s.zero(0x800); e.w(act + 0x228, slots)
        if s.ai_component is None: return
        c, _ = EX.make(e, 9, s.ai_component); e.w(slots + 8 * 9, c); s.ai = []
        ok = all(s.call(e.q(e.q(c) + f), c, ctx, k) == 1 for f, k in [(EX.V_INIT, k) for k in range(STEPS[9])] + [(EX.V_POST, 0)]); n = len(s.ai) if ok else 4
        if not ok: e.u.mem_write(c + 0x10, struct.pack('<4i', 0, 1, 2, 3))         # the actor ends there in the game; what comes after is not looked at
        a = s.zero(0x40); e.w(a + 0x18, 1); e.w(c + 0x28, e.put(struct.pack('<2Q', n, e.put(struct.pack('<%dQ' % (n + 1), *[a] * n, 0)))))
    def run(s, slot, reference, steps, data):
        """Everything one component does, with real documents: data(path) gives their bytes, or None."""
        e = s.e
        for used, out in s.cache.get((slot, reference), ()) if slot != 18 else ():
            if all(crc(data(p)) == k for p, k in used.items()): return out
        while True:
            if not e.room(): e.reset(); e.absent = set()
            want = []
            def find(p):
                d = e.docs.get(p, 0)
                if not d and p not in e.absent: want.append(p)
                return d
            out = s.attempt(slot, reference, steps, find, slot in POST)
            if not want: break
            for p in set(want):
                if not e.load(p, data): e.absent.add(p)
        s.cache.setdefault((slot, reference), []).append(({p: crc(data(p)) for _, k, p in out if k == 'doc'}, out)); return out
    def text(s, slot, reference, steps, data):
        """What it asks for apart from its own document: slot, step, path; for AI files the name. Or that it refuses its files."""
        own = ppref.resource_path(s.e.format(reference)); L = set(); out = s.run(slot, reference, steps, data); end = out[-1]
        if end[1] == 'end' and end[2] != 1 and (end[0] != 'post' or slot in POST_OK): return ['%d %s' % (slot, 'stopped' if end[2] is None else 'refused')]
        for st, k, p in out:
            if k == 'doc' and p != own and st not in ('pre', 'post') or k in ('raw', 'ai') and p and (slot != 8 or p != s.e.format(reference)): L.add('%d %s %s%s' % (slot, st, 'ai ' if k == 'ai' else '', p))
        return sorted(L, key=lambda l: l.encode())
def crc(d): return 0 if d is None else zlib.crc32(d) + 1


# ---- the table: a document whose strings are all different paths shows which of them are used as such
MARK = 'M/'
class Marks:
    def __init__(s, w):
        e = s.e = w.e; s.w = w; s.types = {}; e.alloc(0x2000); s.none = e.put(code(0xd2800000, 0xd65f03c0)); e.alloc(0x2000); s.checks = []; s.docs = set(); s.direct = set(); s.bools = set(); s.strings = set(); s.only = s.drop = s.blank = None
        for f in e.fac.values(): o = e.call(f, e.heap); s.types[e.vcall(o, V_TYPEINFO)] = e.cstr(e.vcall(o, V_CLASSNAME))
        e.top = e.q(e.heap + 0x40)
        e.u.hook_add(UC_HOOK_CODE, lambda u, a, z, ud: s.checks.append((u.reg_read(X[0]), s.types.get(u.reg_read(X[1])))), begin=s.none, end=s.none); e.u.ctl_flush_tb()
    def document(s, cls, at='', depth=4, flag=None, ext='gyml'):
        """flag: the value of every bool, or the set of those that are true."""
        d = {}; path = lambda n: 'Work/%s%s.x__Y.%s' % (MARK, n.replace('/', '|'), 'gyml' if n in s.docs else ext)
        for k, m in s.e.cls[cls].items():
            n = at + k
            if k == 'BlackboardTableRef' or s.only and at == C_ and k != s.only: continue
            if n == s.drop: continue
            if n == s.blank: d[k] = ''; continue
            if m[0] == 'prop' and m[1] == 'str': d[k] = path(n); s.strings.add(n)
            elif m[0] == 'prop' and m[1] == 'bool' and flag is not None: d[k] = n in flag if isinstance(flag, set) else flag; s.bools.add(n)
            elif m[0] == 'struct' and depth: d[k] = s.document(m[1], n + '/', depth - 1, flag, ext)
            elif m[0] == 'list' and depth: d[k] = [s.document(m[3], n + '[]/', depth - 1, flag, ext)]
            elif m[0] in ('map', 'enummap') and depth: d[k] = {'K' if m[0] == 'map' else s.e.enums[m[2]][0][0]: s.document(m[-1], n + '{}/', depth - 1, flag, ext)}
            elif m[0] == 'proplist' and m[3] == 'str': d[k] = [path(n + '[]')]
            elif m[0] == 'propmap' and m[2] == 'str': d[k] = {'K': path(n + '{}')}
            elif m[0] == 'propenummap' and m[3] == 'str': d[k] = {x[0]: path(n + '{}') for x in s.e.enums[m[2]]}
        return d
    def go(s, slot, cls, steps, classes, flag=None, ret=0, missing=None, other=None, post=True, ext='gyml'):
        """One run. classes: mark -> class of the document it gets; others get an object of no class, which shows what it is asked for."""
        e = s.e; u = e.u; e.reset(); e.absent = set(); e.asked = []; s.w.ret = ret; s.checks.clear(); docs = {}; blank = {}; s.docs = set(classes); vt = e.alloc(0x400); e.w(vt, *[s.none] * 0x80)
        def load(m, c): q = '%d.%s.bgyml' % (len(docs), c); docs[m] = e.load(q, lambda p: byml(s.document(c, m + ' > ' if m else '', flag=flag, ext=ext))[0] if p == q else None)
        load('', cls)
        for m, c in classes.items():
            if m not in (missing, other): load(m, c)
        def find(p):
            m = mark(p)
            if m == missing: return 0
            if m not in docs: o = s.w.zero(0x2000); e.w(o, vt); d = s.w.zero(0x200); u.mem_write(d + 0x164, struct.pack('<i', 1 << 28)); e.w(d + 0x150, o); docs[m] = d; blank[o] = m
            return docs[m]
        out = s.w.attempt(slot, 'Work/%s.%s.gyml' % (MARK, cls), steps, find, post); s.direct |= {mark(p) for p in e.asked if p.startswith('Work/' + MARK)}
        return out, {blank[o]: t for o, t in reversed(s.checks) if o in blank and t}
def mark(p):
    if p.startswith('Work/'): p = p[5:]
    if not p.startswith(MARK): return p
    return '' if p[len(MARK):len(MARK) + 1] == '.' else p[len(MARK):].split('.x__Y')[0].replace('|', '/')
def pattern(p, ext):
    """A file name with the members in it as {member}. For the physics files, whose extension the exe changes, "phive" and the member."""
    if p.startswith(MARK) and ext != 'gyml': return 'phive', mark(p)
    def member(m): return '{%s%s}' % (m[2].replace('|', '/'), '' if m[1] and m[4] else ':file' if m[4] else ':stem' if m[3] else ':base')
    return 'raw', re.sub(r'(Work/%s)?((?:\w|[][{}|]|\s>\s)+\b(?:\[\]|\{\})?)(\.x__Y)?(\.gyml)?' % MARK, lambda m: member(m) if m[1] or m[3] or '|' in m[2] else m[0], p)
def table(slot):
    """The names of one slot."""
    s = T; s.direct = set(); cls = CLASS[slot]; steps = STEPS[slot]; classes = {}; found = {}
    def look(out, ext):
        f = {}
        for st, k, p in out:
            if k == 'raw' or k != 'end' and (p[5:] if k == 'ai' else p).startswith(MARK) and mark(p): f.setdefault(pattern(p, ext) if k == 'raw' else (k, mark(p)), st)
        return f
    def new(f): return [(k, st) for k, st in f.items() if k not in found and k != ('raw', '') and (k[0] != 'raw' or '{' in k[1])]
    while True:
        n = len(classes)
        for ret in (0, 1):
            for ext in ('gyml', 'phsh', 'tmb', 'phcl', 'phhb') if slot == 10 else ('gyml',):
                for flag in (None, False, True):
                    out, seen = s.go(slot, cls, steps, classes, flag, ret, ext=ext)
                    for k, st in new(look(out, ext)): found[k] = st
                    for m, c in seen.items(): classes.setdefault(m, c)
        if slot == 10: classes.update((m, c) for m, c in TAKEN_AS.items() if ('doc', m) in found and m not in classes)
        if len(classes) == n: break
    when = {}; doc = lambda m: m.rpartition(' > ')[0]
    for ext in ('gyml', 'phsh', 'phcl') if slot == 10 else ('gyml',):       # which bool is it that has to be true or false, or which name not empty?
        run = lambda flags: look(s.go(slot, cls, steps, classes, flags, 1, ext=ext)[0], ext)
        s.bools = set(); s.strings = set(); run(True); run(False); every = set(s.bools); no = set()
        near = {re.sub(r'[^/ ]*$', '', m) for k, m in found for m in (re.findall(r'\{((?:[^{}:]|\{\})+)', m) if k == 'raw' else [m])}
        for b in sorted(b for b in every if re.sub(r'[^/ ]*$', '', b) in near):      # those beside a name
            seen = [set().union(*(run((o | {b}) if v else (o - {b})) for o in (every - no, set()))) for v in (False, True)]
            for k in seen[1] - seen[0]: when.setdefault(k, set()).add(b)
            for k in seen[0] - seen[1]: when.setdefault(k, set()).add('!' + b); no.add(b)
        flags = every - no; all_ = run(flags)
        for b in sorted(b for b in s.strings if slot != 10 and re.sub(r'[^/ ]*$', '', b) in near):
            s.drop = b; out = s.go(slot, cls, steps, classes, flags, 1, ext=ext)[0]; s.drop = None; now = look(out, ext)
            if out[-1][2] == 1:       # one that is refused shows nothing
                for k in all_:
                    if k not in now and not re.search(r'(^|[ {])' + re.escape(b) + r'($|[ :}])', k[1]): when.setdefault(k, set()).add(b)
        for k in [k for k in all_ if k[0] == 'raw' and slot in (2, 6)]:       # with one of the names in it empty: is it asked for all the same? The first has to be there, if it is not listed with ?
            for i, b in enumerate(re.findall(r'\{((?:[^{}:]|\{\})+)', k[1])):
                s.blank = b; out = s.go(slot, cls, steps, classes, flags, 1, ext=ext)[0]; s.blank = None
                if out[-1][2] == 1 or out[-1][0] == 'post':
                    asked = (k[0], re.sub(r'\{%s(:\w+)?\}' % re.escape(b), '', k[1])) in look(out, ext)
                    if asked == (i == 0): when.setdefault(k, set()).add('?' * asked + b)
    for k, w in when.items():       # what goes for the document that names another goes for all in that one
        if k[0] != 'raw': when[k] = {b for b in w if doc(b.lstrip('!')) == doc(k[1])}
    if slot == 137: when[[k for k in found if k[0] == 'raw'][0]] = {'created'}
    return [(slot, k, m, st, ' '.join(sorted(when.get((k, m)) or '-')), classes, flags, m in s.direct) for (k, m), st in found.items()]
def finish(l):
    """One line, with what happens without the file and with one of another class."""
    slot, k, m, at, when, classes, flags, direct = l; s = T; cls = CLASS[slot]; steps = STEPS[slot]
    def effect(how):
        """refuse: a run that succeeds with the document does not without it."""
        r = '-'
        for only in [None] + [m[len(C_):].split('[')[0].split(' ')[0]] * (slot == 10 and m.startswith(C_)):       # physics: then with this member alone
            for ret in (0, 1):
                s.only = only; good = s.go(slot, cls, steps, classes, None, ret)[0][-1]; bad = s.go(slot, cls, steps, classes, None, ret, **{how: m})[0][-1]; s.only = None
                if good[2] == 1 and good[0] == 'post' or bad[2] != 1 and bad[0] != good[0]: r = {1: 'accept', 0: 'refuse', None: 'crash'}[bad[2]]
                if r not in ('-', 'accept'): return r + (':' + bad[0]) * (bad[0] != at)       # not where it asks for it
        return r
    def no_ai():
        for f in (flags, None, True):
            good = s.go(slot, cls, steps, classes, f, 0)[0]; s.w.ai_exists = lambda n: mark(n) != m; bad = s.go(slot, cls, steps, classes, f, 0)[0][-1]; s.w.ai_exists = lambda n: True
            if good[-1][2] == 1 and m in {mark(p) for st, k, p in good if k == 'ai'}: return 'accept' if bad[2] == 1 else 'refuse'
        return '-'
    if (slot, m) in FIRST: when = ' '.join([x for x in [when] if x != '-'] + [FIRST[slot, m]])
    return (slot, at, k, m, when) + ((classes.get(m, '-'), effect('missing'), effect('other') if m in classes else '-', 'direct' if direct else 'runtime') if k == 'doc' else ('-', no_ai() if k == 'ai' else MISSING.get((slot, m), '-'), '-', '-'))

GLOBAL_AI = None
FILES = None       # only these slots
def setup(prefix, make):
    global W, STEPS, CLASS
    e = make(); W = World(e); here = os.path.dirname(os.path.abspath(__file__))
    rows = [l.rstrip('\n').split('\t') for l in open(os.path.join(here, '..', '..', 'src', 'MSysROMSharp', 'Actor', 'ActorComponents-1.2.1.txt'), encoding='utf8') if l.startswith('C\t')]
    STEPS = {int(r[1]): int(r[7]) for r in rows if r[4] != 'never' and r[5] != 'none' and r[2] != 'GameParameterTableRef' and int(r[1]) not in NOT_HERE and (FILES is None or int(r[1]) in FILES)}
    CLASS = {i: c for i, c in (REAL | {int(r[1]): r[8] for r in rows if r[8] != '-'}).items() if i in STEPS}
def init_table(prefix):
    global T
    def make(): load_image(prefix); return ActorExe(ppref.read_schema(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Param', 'ParamSchema-1.2.1.txt')))
    setup(prefix, make); T = Marks(W)
def init(prefix, romfs, documents):
    global FILES
    FILES = {int(l.split('\t')[1]) for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'src', 'MSysROMSharp', 'Actor', 'ActorFiles-1.2.1.txt'), encoding='utf8') if l[:2] in ('F\t', 'R\t')} | set(POST) | {8}        # 8: AS, whose own file is no document; it asks for the events of its nodes too
    def make(): F.init(prefix, romfs, documents); return F.E
    setup(prefix, make)
def components(name, files):
    e = F.E; e.__dict__.pop('find', None); e.allowed = files; e.assemble(name, files.get); e.allowed = None; c = e.slots()
    return [(i, e.reference(x)) for i, x in enumerate(c) if x and e.owner(i) == i and i in STEPS]
def ai_path(n): n = re.split(r'[/\\\\]', n)[-1]; return ('AI/' + (n.rsplit('.', 1)[0] if '.' in n else n) + '.ainb').encode()[:127].decode(errors='ignore')
def actor(name):
    global GLOBAL_AI
    if GLOBAL_AI is None: GLOBAL_AI = F.READ('AI.Global.Product.120')
    pack = F.READ('Actor/' + name); files = F.Files(pack); W.ai_exists = lambda n: ai_path(n) in GLOBAL_AI or W.exists(ai_path(n)); W.exists = lambda p: p in pack or os.path.exists(os.path.join(F.ROMFS, p + '.zs')) or os.path.exists(os.path.join(F.ROMFS, p)); L = components(name, files); F.E.reset(); F.E.absent = set()
    W.ai_component = dict(L).get(9)
    return '\n'.join(l for i, r in L for l in W.text(i, r, STEPS[i], files.get))
def run(r):
    out = []; bad = []
    for n in F.NAMES[r[0]:r[1]]:
        try: out.append(hashlib.sha256(actor(n).encode()).digest()[:8])
        except Exception as x: out.append(bytes(8)); bad.append((n, '%s %s' % (type(x).__name__, x))); F.E.reset(); F.E.loading = []; F.E.on = None
    return r[0], b''.join(out), bad

class Maker:
    """Random documents for one component, with the names in them leading to others, to none and to those of another class."""
    def __init__(s, k, slot): s.r = random.Random(k); s.slot = slot; s.files = {}; s.n = 0; s.there = set()
    def name(s, at):
        """A string: what the table says the member names."""
        r = s.r; q = r.random(); kind, cls = NAMES[s.slot].get(at, (None, None)); s.n += 1
        if q < 0.03: return ''
        if kind == 'doc' and cls == '-':       # nothing looks at these
            p = 'Case/%d.game__component__ShopParam' % s.n
            if q > 0.5: s.files[p + '.bgyml'] = byml({})[0]
            return 'Work/%s.gyml' % p
        if kind == 'doc':
            p = 'Case/%d.%s' % (s.n, cls)
            if q > 0.97: return 'Work/%s.gyml' % p
            if q > 0.94: cls = 'game__component__ShopParam'; p = 'Case/%d.%s' % (s.n, cls); s.files[p + '.bgyml'] = byml({})[0]; return 'Work/%s.gyml' % p
            s.files[p + '.bgyml'] = byml(s.document(cls, at + ' > '))[0]; return r.choice(['Work/%s.gyml', '?%s.bgyml', '/Work/%s.gyml']) % p
        if kind == 'ai':
            n = r.choice(['Work/AI/Root/x%d.root.ain', 'x%d.ain', 'AI/x%d', 'a.b/x%d.logic.root.ain', 'a\\\\x%d.y']) % s.n
            if q < 0.96: s.files[ai_path(n)] = b'AIB '
            return n
        if kind == 'phive': return r.choice(['Work/', 'work/', 'WORK/', '', '/Work/', 'Work/Work/']) + r.choice(['Phive/', 'a.b/', '']) + 'n%d' % s.n + r.choice(['.phsh', '.tmb', '.phcl', '.phhb', '.PHSH', '.x.Tmb', '.bphsh', '', '.phshx'])
        return r.choice(['n%d', 'Work/Actor/n%d.engine__actor__ActorParam.gyml', 'a/n%d.b.c', 'n%d.x', 'Work/n%d.gyml']) % s.n
    def document(s, cls, at='', depth=5):
        r = s.r; d = {}
        for k, m in W.e.cls[cls].items():
            n = at + k; t = m[1]
            if k == 'BlackboardTableRef': continue
            if r.random() < 0.2 and (s.slot, n) != (10, 'ControllerSetPath'): continue
            if n.startswith(C_) and not any(x == n or x.startswith((n + '[', n + ' ')) for x in s.keep): continue
            if m[0] == 'prop':
                if t == 'str': d[k] = s.name(n)
                elif t == 'bool': d[k] = r.random() < 0.6
                elif t in ('s32', 'u32'): v = r.choice([1, 1, 2, 3, 5, 12, 0] + [-1] * (t == 's32')); d[k] = (0xd1 if t == 's32' else 0xd3, v & 0xffffffff)
                elif t == 'f32': d[k] = (0xd2, struct.unpack('<I', struct.pack('<f', r.choice([0.0, 0.5, 1.0, 1.0, 2.0, 10.0])))[0])
                elif t in W.e.enums: d[k] = r.choice(W.e.enums[t])[0]
            elif not depth: pass
            elif m[0] == 'struct': d[k] = s.document(t, n + '/', depth - 1)
            elif m[0] == 'list':
                d[k] = l = [s.document(m[3], n + '[]/', depth - 1) for _ in range(r.choice([0, 1, 1, 1, 2, 2, 3]))]
                for x in l[1:]:       # the same kind of entry again
                    for j, y in W.e.cls[m[3]].items():
                        if y[0] == 'prop' and y[1] in W.e.enums and j in l[0] and r.random() < 0.3: x[j] = l[0][j]
            elif m[0] in ('map', 'enummap'):
                keys = ['K%d' % i for i in range(3)] if m[0] == 'map' else [x[0] for x in W.e.enums[m[2]]]
                d[k] = {x: s.document(m[-1], n + '{}/', depth - 1) for x in r.sample(keys, min(len(keys), r.choice([0, 1, 1, 2])))}
            elif m[0] == 'proplist' and m[3] == 'str': d[k] = [s.name(n + '[]') for _ in range(r.choice([0, 1, 1, 2, 3]))]
            elif m[0] == 'propmap' and m[2] == 'str': d[k] = {'K%d' % i: s.name(n + '{}') for i in range(r.choice([0, 1, 2]))}
            elif m[0] == 'propenummap' and m[3] == 'str': d[k] = {x[0]: s.name(n + '{}') for x in r.sample(W.e.enums[m[2]], min(len(W.e.enums[m[2]]), 2))}
        return d
def init_cases(prefix):
    global NAMES, REFS
    init_table(prefix); here = os.path.dirname(os.path.abspath(__file__)); src = os.path.join(here, '..', '..', 'src', 'MSysROMSharp', 'Actor', '')
    NAMES = {i: {} for i in CLASS}; REFS = {int(l.split('\t')[1]): l.split('\t')[2] for l in open(src + 'ActorComponents-1.2.1.txt', encoding='utf8') if l.startswith('C\t')}
    for f in (l.rstrip('\n').split('\t') for l in open(src + 'ActorFiles-1.2.1.txt', encoding='utf8') if l.startswith('F\t')): NAMES[int(f[1])][f[4]] = f[3], f[6]
def case(k):
    slot = CASE_SLOTS[k % len(CASE_SLOTS)]; m = Maker(k, slot); names = sorted(set(x[len(C_):].split('[')[0].split(' ')[0] for x in NAMES[10] if x.startswith(C_)) - NOT_ALONE); m.keep = [C_ + x for x in m.r.sample(names, m.r.choice([1, 1, 2, 4]))]
    d = m.document(CLASS[slot]); ref = 'Work/Case/0.%s.gyml' % CLASS[slot]; m.files['Case/0.%s.bgyml' % CLASS[slot]] = byml(d)[0]
    e = W.e; e.reset(); e.absent = set(); W.cache.clear(); W.ret = 0; W.exists = m.files.__contains__; W.ai_exists = lambda n: ai_path(n) in m.files
    parts = {REFS[slot]: ref}; W.ai_component = None
    if slot == 18 and m.r.random() < 0.8:      # it needs the AI component
        m.slot = 9; W.ai_component = parts[REFS[9]] = 'Work/Case/0.engine__actor__AIInfo.gyml'; m.files['Case/0.engine__actor__AIInfo.bgyml'] = byml(m.document(CLASS[9]))[0]
    text = '\n'.join(W.text(slot, ref, STEPS[slot], lambda p: m.files.get(p)))
    m.files['Actor/Case.engine__actor__ActorParam.bgyml'] = byml({'Components': parts})[0]
    return json.dumps(dict(slot=slot, files={p: b.hex() for p, b in m.files.items()}, text=text), sort_keys=True)
CASE_SLOTS = sorted(set(POST + (2, 10, 10, 10, 66)) - {160}) + [10, 10, 43, 77, 137, 137]
# Physics members that need others: names of bodies, shapes and sensors that have to fit together
NOT_ALONE = {'ControllerEntityNamePathAry', 'ControllerSensorNamePathAry', 'CColEntityNamePathAry', 'CColSensorNamePathAry', 'PathCharacterController', 'ExternalShapeNamePathAry', 'ShapeForInstancingCompound', 'ExtensionPath'}

if __name__ == '__main__':
    prefix, romfs, out = sys.argv[1:4]; t = time.time()
    if romfs == '--table':
        only = [int(x) for x in sys.argv[4:]]
        init_table(prefix)       # for the list of slots
        with multiprocessing.Pool(12, init_table, (prefix,)) as pool: L = pool.map(finish, sum(pool.map(table, only or sorted(CLASS, key=lambda i: i not in (10, 43)), 1), []), 1)
        with open(out, 'w', encoding='utf8', newline='\n') as f:
            f.write(HEADER)
            for l in sorted(L, key=lambda l: l[0]): f.write('\t'.join(map(str, ('F',) + l)) + '\n')
            for l in RULES: f.write('\t'.join(map(str, ('R',) + l)) + '\n')
        print(len(L), 'members of', len({l[0] for l in L}), 'components, %.0fs' % (time.time() - t)); sys.exit()
    if romfs == '--cases':
        n = int(sys.argv[4]) if len(sys.argv) > 4 else 4000
        with multiprocessing.Pool(12, init_cases, (prefix,)) as pool: L = pool.map(case, range(n), 20)
        with open(out, 'wb') as f, gzip.GzipFile('', 'wb', 9, f, 0) as z: z.write('\n'.join(L).encode())
        print(n, 'cases,', sum(' refused' in l[-12:] or 'refused"' in l for l in L), 'refused, %.0fs' % (time.time() - t)); sys.exit()
    if out == '--text':
        init(prefix, romfs, F.loose(romfs)); sys.stdout.reconfigure(encoding='utf8')
        for n in sys.argv[4:]: print('== ' + n); print(actor(n))
        sys.exit()
    procs = int(sys.argv[4]) if len(sys.argv) > 4 else 12; step = int(sys.argv[5]) if len(sys.argv) > 5 else 1
    N = F.names(romfs); C = 50; todo = [(k, min(k + C, len(N))) for k in range(0, len(N), C)][::step]; o = bytearray(8 * len(N)); bad = []
    with multiprocessing.Pool(procs, init, (prefix, romfs, F.loose(romfs))) as pool:
        for k, b, f in pool.imap_unordered(run, todo): o[8 * k:8 * k + len(b)] = b; bad += f
    for n, e in sorted(bad)[:30]: print('FAIL', n, e)
    if step == 1: open(out, 'wb').write(hashlib.sha256('\n'.join(N).encode()).digest() + o)
    print(sum(b - a for a, b in todo), 'actors,', len(bad), 'failed, %.0fs' % (time.time() - t))
