# Map files made up by chance, for what the maps of the game do not have: values of the wrong type or missing, equal hashes, groups and rails that the
# game refuses, more blackboards and logic files than it has room for, large angles, a map that is turned. Part of bancexe.py: python bancexe.py
# <main121> <sdk121.bin> <infos.pickle> <romfs> --cases <out.gz>. Of each case: 1 byte (with a transform), 48 bytes (that), length, file, sha256 (4).
import struct, random, gzip, multiprocessing
COUNT = 1000
F = lambda x: (0xd2, struct.unpack('<I', struct.pack('<f', x))[0]); S32 = lambda x: (0xd1, x & 0xffffffff); U32 = lambda x: (0xd3, x & 0xffffffff)
S64 = lambda x: (0xd4, struct.pack('<Q', x & (1 << 64) - 1)); U64 = lambda x: (0xd5, struct.pack('<Q', x & (1 << 64) - 1)); F64 = lambda x: (0xd6, struct.pack('<d', x))
BB = 'Component/Blackboard/BlackboardInfo/%s.engine__component__BlackboardInfo.gyml'
BOARDS = ['AIGroup_ConsiderMembersDeadWhenDeathProceduresComplete', 'EnemyAssassinSenior3rdBattle', 'EnemyCampWithBoarMeat', 'MetaAIBase', 'MetaAIEnemyCampNormal', 'MetaAIEnemyCampNormalConsiderMembersDeadWhenDeathProceduresComplete',
          'MetaAIEnemyCampNotDance', 'MetaAIHorablinCampEatOnly', 'MetaAIPhantomGanon']
PAUSE = [0x8979892f05965178, 0x89d6b0175ebf92f4, 0x0489c63d289b18e4, 0x413b2fa68102e320, 0x198d311897942a22]

class Case:
    def __init__(s, seed, names):
        r = s.r = random.Random(seed); s.wrong = r.choice([0, 0, .01, .04, .12]); s.names = names
        s.hashes = [r.choice([r.getrandbits(64), r.getrandbits(64), r.getrandbits(20), r.choice(PAUSE)]) for _ in range(r.choice([1, 3, 8, 20, 60, 150]))]
        s.rails = [r.getrandbits(r.choice([64, 8])) for _ in range(r.choice([0, 0, 1, 3, 9, 30]))]; s.guids = [r.choice([r.getrandbits(64), 0]) if r.random() < .1 else r.getrandbits(64) for _ in range(r.choice([0, 0, 1, 2, 5, 12, 300 if r.random() < .1 else 3]))]
    def odd(s, v):
        r = s.r
        if r.random() >= s.wrong: return v
        return r.choice([None, True, False, S32(-3), S32(7), U32(9), U32(1), F(1.5), S64(-1), S64(5), U64(77), F64(2.5), '', 'text', [], [F(1), F(2)], {}, {'Hash': U64(3)}])
    def d(s, **k):
        """A dictionary, with some of the keys missing or odd."""
        return {a: s.odd(b) for a, b in k.items() if b is not Case and s.r.random() >= s.wrong / 2}
    def some(s, p, v): return v() if s.r.random() < p else Case
    def hash(s, pool):
        r = s.r
        if not pool or r.random() < .03: return U64(r.getrandbits(64))
        v = r.choice(pool); return r.choice([S64, U64])(v) if r.random() < .02 else r.choice([S32, U32])(v & 0x7fffffff) if r.random() < .02 and v < 1 << 31 else U64(v)
    def vec(s, scale, n=3):
        r = s.r; v = [r.choice([0, 0, r.uniform(-scale, scale), r.gauss(0, scale)]) for _ in range(n if r.random() > s.wrong else r.randrange(5))]
        return [s.odd(F(x)) for x in v]
    def angles(s):
        r = s.r; k = r.random(); return s.vec(3.2) if k < .7 else [F(r.uniform(-1, 1) * 10 ** r.uniform(-9, 30)) for _ in range(3)] if k < .95 else [F(r.choice([float('inf'), float('nan'), 0.785398, 2.3561945, -3.9269908, 1e38, -0.0, 1e-42])) for _ in range(3)]
    def path(s, k):
        r = s.r; t = r.choice(['Logic/%s_%d.logic.%s.ain', 'Work/Logic/%s_%d.logic.%s.ain', '?Logic/%s_%d.logic.%s.ain', '%s_%d.%s']) % (r.choice(['A', 'Root/B-1/B-1', 'x' * r.choice([5, 60, 130])]), r.randrange(9), k); return t
    def actor(s, h):
        r = s.r; name = r.choice(s.names); long = 'n' * r.choice([1, 64, 200])
        return s.d(Gyaml=r.choice([name] * 6 + ['Work/Actor/%s.engine__actor__ActorParam.gyml' % name, 'Work\\Actor\\%s.gyml' % name, 'Work/%s' % name]), Hash=U64(h) if r.random() > .01 else s.hash(s.hashes), Name=s.some(.2, lambda: r.choice(['Link', long, 'ア'])), SRTHash=U32(r.getrandbits(32)),
            Translate=s.vec(5000), Rotate=s.some(.7, s.angles), Scale=s.some(.3, lambda: s.vec(3)), Bakeable=s.some(.2, lambda: r.random() < .7), Version=s.some(.3, lambda: S32(r.choice([-5, 99, 100, 101, 105]))),
            MoveRadius=s.some(.1, lambda: F(r.uniform(-9, 90))), ExtraCreateRadius=s.some(.1, lambda: F(r.uniform(-9, 90))), IsPhysicsStable=s.some(.1, lambda: r.random() < .7), IsForceActive=s.some(.1, lambda: r.random() < .7), IsInWater=s.some(.1, lambda: r.random() < .7), TurnActorNearEnemy=s.some(.1, lambda: r.random() < .7),
            ExternalParameter=s.some(.2, lambda: s.d(IsMiasmaSwarmCulling=s.some(.6, lambda: S32(r.randrange(-1, 5))), IsShortCreateRadiusInHeavy=s.some(.6, lambda: S32(r.randrange(-1, 5))))),
            Presence=s.some(.2, lambda: s.d(FlagName=s.some(.9, lambda: r.choice(['Flag_%d' % r.randrange(99), 'Work/GameData/A/B.game__Flag.gyml', '', 'Is.Dot'])), IsNegation=s.some(.6, lambda: r.random() < .5), IsCheckLazy=s.some(.6, lambda: r.random() < .5))),
            Dynamic=s.some(.3, lambda: s.d(IsLevelSensorTarget=s.some(.4, lambda: r.random() < .6), IsHiddenSmallDungeon=s.some(.4, lambda: r.random() < .6), RigidBodyShapeType=s.some(.6, lambda: S32(r.randrange(-2, 12))), Drop__DropActor='Item')),
            Links=s.some(.3, lambda: [s.odd(s.d(Dst=s.hash(s.hashes), Name=s.some(.9, lambda: r.choice(['Reference', 'Owned', long])), Gyaml='Reference')) for _ in range(r.choice([0, 1, 2, 7]))]),
            Rails=s.some(.2, lambda: [s.odd(s.d(Dst=s.hash(s.rails), Name='Rail')) for _ in range(r.randrange(4))]),
            Phive=s.some(.3, lambda: s.d(Placement=s.some(.6, lambda: s.d(GroupGUID=s.hash(s.guids), ID=S64(1))), ConstraintLink=s.some(.5, lambda: s.d(ID=U64(4), Refers=s.some(.3, lambda: [s.d(Owner=U64(5))]), Owners=s.some(.6, lambda: [s.odd(s.d(Refer=U64(r.choice([0, 0, 6])))) for _ in range(r.randrange(3))]))))))
    def point(s):
        r = s.r; return s.d(Hash=U64(r.getrandbits(64)), Name=s.some(.3, lambda: 'Point'), Translate=s.vec(99), Control0=s.some(.3, lambda: s.vec(9)), Control1=s.some(.3, lambda: s.vec(9)), Dynamic=s.some(.2, lambda: {'WaitTime': F(1)}))
    def group(s):
        r = s.r; n = r.choice([0, 1, 3, 8, 90 if r.random() < .2 else 2]); b = r.choice([0, 0, 0, 1, 3, 9]); boards = lambda: s.some([.1, .3, .7][b % 3], lambda: [s.odd(r.choice(['', 'Work/']) + BB % r.choice(BOARDS + ['Nothing']) if r.random() > .05 else 'Component/Blackboard/BlackboardParamTable/MetaAICommon.engine__component__BlackboardParamTable.gyml') for _ in range(r.randrange(b + 2))])
        meta = lambda: s.some(.2, lambda: r.choice(['', 'Work/AI/EnemyCampNormal.metaai.root.ain', 'AI/A.metaai.root.ain']))
        many = r.random()
        def reference(i):
            if r.random() < many: return s.d(Id='AiGroup', Logic=s.some(.9, lambda: s.path('module')), InstanceName=s.some(.95, lambda: r.choice(['_%04x' % r.getrandbits(16), '', 'i' * 200])), Path=s.some(.95, lambda: r.choice(['_a/_b', '_a', '/x', 'a/', '', '_%x/_%x/_%x' % (i, i, i), 'p' * 100 + '/' + 'q' * 60])), Blackboards=boards(), Meta=meta(), Reference=s.some(.2, lambda: s.hash(s.hashes)))
            return s.d(Id=s.some(.9, lambda: 'Enemy_%d' % i), Reference=s.hash(s.hashes), Blackboards=boards(), Meta=meta(), Path='_a')
        return s.d(Hash=U64(r.getrandbits(64)), InstanceName='G', Logic=s.some(.7, lambda: r.choice([s.path('root'), s.path('root'), ''])), Meta=meta(), Blackboards=boards(), References=s.some(.95, lambda: [s.odd(reference(i)) for i in range(n)]))
    def placement(s, i, n):
        r = s.r; stops = lambda: [s.odd(s.d(Trans=s.vec(99), Rot=s.angles())) for _ in range(r.choice([1, 2, 4]))]
        return s.d(Trans=[F(r.uniform(-999, 999)) for _ in range(3)], Rot=s.angles(), ParentLocalID=S32(r.choice([-1, -1, r.randrange(-3, n + 3), i, 0x10000])), GroupGUID=U64(s.guids[i]), GroupID=S32(i), Type=s.some(.7, lambda: r.choice(['Default', 'ResidentMoveTo', 'ResidentMoveTo', 'Other' if r.random() < .03 else 'Default'])),
            TypeData=s.some(.98, lambda: s.d(MoveSpeed=F(r.uniform(0, 9)), RotateBasedMoving=r.random() < .5, Transforms=stops())))
    def file(s):
        r = s.r; members = lambda: [s.odd(s.hash(s.hashes)) if r.random() < .2 else U64(r.choice(s.hashes)) for _ in range(r.randrange(6))]; n = len(s.guids)
        actors = [s.odd(s.actor(h)) for h in r.sample(s.hashes, len(s.hashes))]; group = [s.odd(s.group()) for _ in range(r.choice([0, 0, 1, 2, 5]))]; w, s.wrong = s.wrong, s.wrong * r.choice([0, 0, .2]); place = [s.odd(s.placement(i, n)) for i in range(n)]; s.wrong = w
        game = [s.d(PlgGuid=s.hash(s.guids), GameDataType=r.choice(['Int', 'Bool', 'BoolExp', 'Other' if r.random() < .1 else 'Int']), GameDataPath=r.choice(['Flag_1', 'Work/GameData/X/Y.game__Flag.gyml', '' if r.random() < .1 else 'F'])) for _ in range(r.randrange(4))]
        s.wrong *= .5
        return s.d(FilePath=r.choice(['Work/Banc/Scene/A.bcett.json', 'f' * 300]), Actors=actors, AiGroups=s.some(.6, lambda: group), SimultaneousGroups=s.some(.6, lambda: [s.odd(members()) for _ in range(r.randrange(7))]), FarDeleteGroups=s.some(.6, lambda: [s.odd(members()) for _ in range(r.randrange(7))]),
            Rails=s.some(.8, lambda: [s.odd(s.d(Hash=U64(h), Name=s.some(.8, lambda: 'Guide'), IsClosed=r.random() < .5, Dynamic=s.some(.2, lambda: {}), Points=[s.odd(s.point()) for _ in range(r.randrange(5))])) for h in s.rails]), PhiveHeader=s.some(.95, lambda: s.d(PlacementGroups=place)), PlgGdTable=s.some(.7, lambda: game))
    def matrix(s):
        r = s.r; return None if r.random() < .5 else struct.pack('<12f', *[r.uniform(-1, 1) if i % 4 < 3 else r.uniform(-999, 999) for i in range(12)])

def names(infos):
    """Actors of every kind there is in the tables, by their flags."""
    r = random.Random(1); by = {}
    for k in sorted(infos): x = infos[k]; by.setdefault((x[4] & 0xffffffff, x[6], x[8]), []).append(k)
    return [n for g in by.values() for n in r.sample(g, min(3, len(g)))]
def write(out, cases):
    with gzip.GzipFile(out, 'wb', mtime=0) as f:
        f.write(struct.pack('<I', len(cases)))
        for m, d, h in cases: f.write(bytes([m is not None]) + (m or bytes(48)) + struct.pack('<I', len(d)) + d + h)
def read(path):
    with gzip.open(path) as f:
        for _ in range(struct.unpack('<I', f.read(4))[0]): t, m = f.read(1), f.read(48); d = f.read(struct.unpack('<I', f.read(4))[0]); f.read(4); yield m if t[0] else None, d
