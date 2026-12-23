# Files of the romfs, unpacked. Needs: pip install zstandard
import os, struct, zstandard

class Romfs:
    def __init__(s, root):
        s.root = root; s.plain = zstandard.ZstdDecompressor(); d = s.plain.decompress(open(root + '/Pack/ZsDic.pack.zs', 'rb').read())
        n, first = struct.unpack_from('<H', d, 0x1a)[0], struct.unpack_from('<I', d, 0xc)[0]; names = 0x28 + 16 * n; s.packs = {}
        for i in range(n):
            _, a, b, e = struct.unpack_from('<4I', d, 0x20 + 16 * i); o = names + (a & 0xffffff) * 4
            z = zstandard.ZstdCompressionDict(d[first + b:first + e]); s.packs[z.dict_id()] = zstandard.ZstdDecompressor(dict_data=z)
    def __call__(s, path):
        b = open(s.root + '/' + path + '.zs', 'rb').read(); i = zstandard.get_frame_parameters(b).dict_id
        return (s.packs[i] if i else s.plain).decompress(b)
    def maps(s): return sorted(os.path.join(r, f)[len(s.root) + 1:-3].replace('\\', '/') for r, _, fs in os.walk(s.root + '/Banc') for f in fs if f.endswith('.bcett.byml.zs'))
    def tables(s): return [s('RSDB/%s.Product.121.rstbl.byml' % n) for n in ('Tag', 'ActorInfo', 'GameActorInfo')]
