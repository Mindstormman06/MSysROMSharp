# The TotK 1.2.1 exe under Unicorn, together with the console's own library (exefs/sdk), which has the driver of the graphics chip (NVN 15.3.1) in it.
# Shared by texexe.py and texcases.py. Needs: pip install unicorn
import sys, os, struct, bisect
sys.dont_write_bytecode = True
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'ParamSchema'))
import ppexe as P
from ppexe import *

SDK = 0x7800000000
LOAD_PROCS, G_NVN, G_NVN_MGR = 0x71021babe0, 0x710462ef88, 0x710462ef90     # nvnLoadCProcs(device, nvnDeviceGetProcAddress), the pointers to the instances of agl's managers
sdk = None; symbols = {}

def load_sdk(path):
    "the unpacked sdk (../McLift/nso2bin.py places it at 0x7100000000), moved to SDK"
    global sdk
    b = bytearray(open(path, 'rb').read()); m = struct.unpack_from('<I', b, 4)[0]; dyn = m + struct.unpack_from('<i', b, m + 4)[0]; t = {}
    while True:
        k, v = struct.unpack_from('<QQ', b, dyn); dyn += 16
        if not k: break
        t[k] = v
    for at, size in (7, 8), (23, 2):
        for i in range(t[at], t[at] + t[size], 24):
            o, v = struct.unpack_from('<Q', b, i)[0], None; v = struct.unpack_from('<Q', b, o)[0]
            if BASE <= v < BASE + len(b): struct.pack_into('<Q', b, o, v - BASE + SDK)
    for i in range(struct.unpack_from('<II', b, t[4])[1]):
        n, _, _, sh, v, _ = struct.unpack_from('<IBBHQQ', b, t[6] + 24 * i)
        if sh and v: symbols[b[t[5] + n:b.index(0, t[5] + n)].decode()] = v
    sdk = bytes(b)

class Console(Exe):
    def __init__(s):
        super().__init__(); u = s.u; u.mem_map(SDK, len(sdk) + 0xfff & ~0xfff); u.mem_write(SDK, sdk)
        for n, a in symbols.items():        # the system: does nothing and says 0
            if n.startswith(('_ZN2nn2os', '_ZN2nn3svc')): u.mem_write(SDK + a, code(0xd2800000, 0xd65f03c0))
        u.mem_write(SDK + 0x15849c, code(0xd2800000, 0xd65f03c0))       # svcOutputDebugString: the game prints that a file is missing
        for n, offs in P.imports.items():
            if n in symbols and not n.startswith(('_ZN2nn2os', '_ZN2nn3svc')):
                for o in offs: s.w(BASE + o, SDK + symbols[n])
        t = s.alloc(0x400); s.w(t + 0x1f8, s.alloc(0x2000)); u.reg_write(UC_ARM64_REG_TPIDRRO_EL0, t); u.reg_write(UC_ARM64_REG_TPIDR_EL0, t)
        s.device = s.alloc(0x8000); s.proc = s.call(SDK + symbols['nvnBootstrapLoader'], s.put(b'nvnDeviceGetProcAddress\0')); s.procs = {}
        s.call(LOAD_PROCS, 0, s.proc)
        s.nvn_holder, s.nvn_mgr = s.alloc(0x1000), s.alloc(0x1000); s.w(s.q(G_NVN), s.nvn_holder); s.w(s.q(G_NVN_MGR), s.nvn_mgr); s.w(s.nvn_holder + 0x30, s.device); s.w(s.nvn_mgr + 0x30, s.put(struct.pack('<Q', s.device)))
    def nvn(s, name, *a):
        if name not in s.procs: s.procs[name] = s.call(s.proc, 0, s.put(b'nvn' + name.encode() + b'\0')); assert s.procs[name], name
        return s.call(s.procs[name], *a)
    def hook(s, at, f):
        "f(x0, x1, …) instead of the function there; its result goes to x0"
        def on(u, a, z, d):
            r = f(*[u.reg_read(x) for x in X[:6]]); u.reg_write(X[0], r or 0); u.reg_write(UC_ARM64_REG_PC, u.reg_read(UC_ARM64_REG_LR))
        s.u.hook_add(UC_HOOK_CODE, on, begin=at, end=at)
    def bytes(s, a, n): return bytes(s.u.mem_read(a, n)) if n > 0 else b''
