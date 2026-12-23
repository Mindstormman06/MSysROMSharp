# Runs the TotK 1.2.1 exe's own code on the actor tables (RSDB): what it keeps of each actor before it is made
# (engine::actor::ActorInfo). Used on its own for the check of ActorInfo, and by bancexe.py, which needs it for every actor of a map.
#   python infoexe.py <main121> <romfs> <out.pickle> <reference.bin>
import sys, os, struct, pickle, multiprocessing, time, hashlib
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
from romfs import Romfs

RSDB, GAME_RSDB = 0x710462e3d0, 0x710462fe48                         # GOT: engine::rsdb::RSDBModule, the game's tables
TAG_TABLE, TAG_LOAD, TAG_MAP = 0x71022a4088, 0x7101213844, 0x71007d678c # createTable, loadByml, game::system::InitializeTagTableIndexMap
INFO_TABLE, INFO_LOAD = 0x71024a9410, 0x7100a89da8                    # engine::rsdb::ActorInfoTable
GAME_TABLE, GAME_LOAD = 0x7101935d90, 0x7100cc57a0                    # game::GameActorInfoTable
INITIALIZE, GAME_INFO = 0x7100abbb84, 0x71007f27b0                    # engine::actor::ActorInfo::initialize, the game's half of it
SIZE = 0xd8
NO_ROW = 0x7100abf20c         # loadActorParam, for an actor without a row. Here it finds no pack: no actor of a map is without a row

class Tables(P.Exe):
    def __init__(s, tag, info, game):
        super().__init__(); s.register(); h = s.heap; s.u.mem_write(NO_ROW, P.code(0x52800000, 0xd65f03c0))
        s.engine, s.game = s.alloc(0x200), s.alloc(0x200); s.u.mem_write(s.engine, bytes(0x200)); s.u.mem_write(s.game, bytes(0x200))
        s.w(s.q(RSDB), s.engine); s.w(s.q(GAME_RSDB), s.game)
        t = s.call(TAG_TABLE, h); s.call(TAG_LOAD, t, s.put(tag), h); s.w(s.engine + 0x30, t); s.call(TAG_MAP)
        t = s.call(INFO_TABLE, h); s.load(INFO_LOAD, t, info); s.w(s.engine + 0x40, t)
        t = s.call(GAME_TABLE, h); s.load(GAME_LOAD, t, game); s.w(s.game + 8, t)
        e = s.call(GAME_TABLE, h); s.load(GAME_LOAD, e, P.byml([])[0]); s.w(s.game + 0x10, e); s.w(s.game + 0x58, e)     # not looked at for maps
        s.mark = s.q(h + 0x40); s.info = s.alloc(SIZE); s.top = s.q(h + 0x40)
    def load(s, f, t, d): s.call(f, t, s.put(d), s.heap)
    def read(s, name):
        s.w(s.heap + 0x40, s.top); s.u.mem_write(s.info, bytes(SIZE)); s.call(INITIALIZE, s.info, 5, s.put(struct.pack('<Q', s.put(name.encode() + b'\0')) + bytes(8))); s.call(GAME_INFO, s.info)
        d = bytes(s.u.mem_read(s.info, SIZE)); row, g = struct.unpack_from('<Q', d, 0xc8)[0], struct.unpack_from('<Q', d, 0)[0]
        text = lambda o: d[o:o + 64].split(b'\0')[0].decode('utf8', 'replace')
        return (text(0x14), text(0x54), *struct.unpack_from('<Ii', d, 0x94), struct.unpack_from('<I', d, 0xbc)[0], struct.unpack_from('<i', d, 0xd0)[0],
                struct.unpack('<b', s.u.mem_read(g + 0x4c, 1))[0] if g else None, bytes(s.u.mem_read(row + 0xac, 4)) if row else None,
                struct.unpack_from('<I', d, 0xc0)[0], *[s.cstr(x) for x in struct.unpack_from('<QQ', d, 0xa0)])

E = None
def start(prefix, *t): global E; P.load_image(prefix); E = Tables(*t)
def work(L): return [(n, E.read(n)) for n in L]
def names(d):
    """The __RowId of each row of a table, in its order."""
    u = lambda o: struct.unpack_from('<I', d, o)[0]; text = lambda t, i: d[t + u(t + 4 + 4 * i):d.index(b'\0', t + u(t + 4 + 4 * i))].decode()
    keys, strs, root = u(4), u(8), u(12); key = next(i for i in range(u(keys) >> 8) if text(keys, i) == '__RowId'); n = u(root) >> 8; first = root + 4 + (n + 3 & ~3); out = []
    for i in range(n):
        o = u(first + 4 * i); out.append(next(text(strs, u(o + 8 + 8 * j)) for j in range(u(o) >> 8) if u(o + 4 + 8 * j) & 0xffffff == key))
    return out
def line(r): return '%s|%s|%08x|%d|%08x|%d|%s|%x|%s|%s' % (*r[:4], r[4] & MASK, r[5], r[6], *r[8:11])
# the bits of +0xbc that this looks at; 10 is from a table of another kind (AttachmentActorInfo)
MASK = 0xffffffff & ~(1 << 10)

if __name__ == '__main__':
    t = time.time(); prefix, root, out, reference = sys.argv[1:5]; T = Romfs(root).tables(); N = names(T[1])
    with multiprocessing.Pool(8, start, (prefix, *T)) as pool: got = dict(x for l in pool.imap_unordered(work, [N[i::64] for i in range(64)]) for x in l)
    pickle.dump(got, open(out, 'wb'))
    open(reference, 'wb').write(b''.join(hashlib.sha256(line(got[n]).encode()).digest()[:4] for n in N))
    print(len(got), 'actors', round(time.time() - t), 's')
