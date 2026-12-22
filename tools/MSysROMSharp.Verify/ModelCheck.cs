using System.Collections.Concurrent;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using MSysROMSharp;
using MSysROMSharp.FileSystem;
using MSysROMSharp.Models;

/// <summary>Compares every model file of the game with what the exe's own code makes of it (tools/ModelFiles/modelexe.py).</summary>
static class ModelCheck
{
    static string Here(string name, [CallerFilePath] string src = "") => Path.Combine(Path.GetDirectoryName(src)!, name);
    static readonly ParallelOptions Threads = new() { MaxDegreeOfParallelism = 12 };

    static List<string> Paths(string romfs) => Directory.EnumerateFiles(romfs, "*.bfres*", SearchOption.AllDirectories)
        .Select(p => Path.GetRelativePath(romfs, p).Replace('\\', '/')).Select(p => p.EndsWith(".zs") || p.EndsWith(".mc") ? p[..^3] : p).Order(StringComparer.Ordinal).ToList();
    static ulong Hash(ReadOnlySpan<byte> d) => BitConverter.ToUInt64(SHA256.HashData(d));

    /// <summary>--model romfs [reference]</summary>
    public static int Run(string[] args)
    {
        var reference = new Dictionary<ulong, ulong>(); var b = File.ReadAllBytes(args.Length > 2 ? args[2] : Here("ModelReference-1.2.1.bin"));
        for (int i = 0; i < b.Length; i += 16) reference.Add(BitConverter.ToUInt64(b, i), BitConverter.ToUInt64(b, i + 8));
        var sys = ResourceSystem.OpenRomfs(args[1]); var strings = sys.Load(ModelFile.ExternalStringPath).Data; var seen = new ConcurrentDictionary<ulong, byte>(); int bad = 0; long outside = 0, vertices = 0, numbers = 0, skinned = 0;
        Parallel.ForEach(Partitioner.Create(Paths(args[1]), EnumerablePartitionerOptions.NoBuffering), Threads, path =>
        {
            string? why = null;
            try
            {
                var data = sys.Load(path).Data; ulong key = Hash(data.Span); if (!seen.TryAdd(key, 0)) return;
                var file = new ModelFile(data, strings);
                why = !reference.TryGetValue(key, out ulong want) ? "is not in the reference" : Hash(Encoding.UTF8.GetBytes(Text(file, data, false))) != want ? "differs" : null;
                foreach (var m in file.Models) { var (n, o, a, k) = Inside(m); Interlocked.Add(ref vertices, n); Interlocked.Add(ref skinned, k); Interlocked.Add(ref outside, o); Interlocked.Add(ref numbers, a); }
            }
            catch (Exception e) { why = e.ToString(); }
            if (why != null && Interlocked.Increment(ref bad) <= 20) Console.WriteLine($"{path} {why}");
        });
        int missing = reference.Keys.Count(k => !seen.ContainsKey(k));
        Console.WriteLine($"{seen.Count:N0} model files, {seen.Count - bad:N0} read as the exe reads them, {bad} not; {missing} of the reference not found");
        Console.WriteLine($"{numbers:N0} numbers of vertices read; {vertices:N0} corners of triangles, {outside:N0} outside of the box of their mesh ({skinned:N0} more belong to several bones, and have no box to compare with)");
        return bad + missing == 0 && outside == 0 && seen.Count > 0 ? 0 : 1;
    }

    /// <summary>--model-cases [cases]: files made up by modelexe.py, for what the game's own files do not have.</summary>
    public static int Cases(string[] args)
    {
        using var r = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 1 ? args[1] : Here("ModelCases-1.2.1.bin.gz")), CompressionMode.Decompress)); int n = r.ReadInt32(), bad = 0;
        for (int i = 0; i < n; i++)
        {
            var data = r.ReadBytes(r.ReadInt32()); ulong want = r.ReadUInt64(); string? why;
            try { why = Hash(Encoding.UTF8.GetBytes(Text(new ModelFile(data), data, true))) == want ? null : "differs"; } catch (Exception e) { why = e.ToString(); }
            if (why != null && bad++ < 10) Console.WriteLine($"case {i} {why}");
        }
        Console.WriteLine($"{n - bad} of {n} made-up model files read as the exe reads them"); return bad == 0 && n > 0 ? 0 : 1;
    }

    /// <summary>--model-text romfs part-of-a-path, or --model-text cases number</summary>
    public static int Print(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        if (args[1] == "cases")
        {
            using var r = new BinaryReader(new GZipStream(File.OpenRead(args.Length > 3 ? args[3] : Here("ModelCases-1.2.1.bin.gz")), CompressionMode.Decompress)); r.ReadInt32(); byte[] d = [];
            for (int i = 0; i <= int.Parse(args[2]); i++) { d = r.ReadBytes(r.ReadInt32()); r.ReadUInt64(); }
            Console.Write(Text(new ModelFile(d), d, true)); return 0;
        }
        var sys = ResourceSystem.OpenRomfs(args[1]); string path = Paths(args[1]).First(p => p.Contains(args[2])); var data = sys.Load(path).Data;
        Console.Write(path + "\n" + Text(new ModelFile(data, sys.Load(ModelFile.ExternalStringPath).Data), data, false)); return 0;
    }

    /// <summary>--model-dump romfs file: the parts of all model files that modelexe.py needs, unpacked.</summary>
    public static int Dump(string[] args)
    {
        var sys = ResourceSystem.OpenRomfs(args[1]); var seen = new HashSet<ulong>(); using var o = new BinaryWriter(File.Create(args[2]));
        Parallel.ForEach(Partitioner.Create(Paths(args[1]), EnumerablePartitionerOptions.NoBuffering), Threads, path =>
        {
            var data = sys.Load(path).Data; var s = data.Span; ulong key = Hash(s);
            // what is left out for models: the data of the buffers, from the end of the first section to the relocation table
            int table = BitConverter.ToInt32(s[0x18..]), size = BitConverter.ToInt32(s[0x1c..]), note = size + 7 & ~7;
            int first = (s[0xee] & 8) == 0 ? table : BitConverter.ToInt32(s[(table + 0x18)..]) + BitConverter.ToInt32(s[(table + 0x1c)..]);
            byte[] a = s[..first].ToArray(), b = s[table..size].ToArray(), c = (s[0xee] & 8) == 0 ? [] : s.Slice(note, 8).ToArray();
            lock (o) { if (!seen.Add(key)) return; o.Write(path); o.Write(key); o.Write(s.Length); o.Write(table); o.Write(note); o.Write(a.Length); o.Write(b.Length); o.Write(c.Length); o.Write(a); o.Write(b); o.Write(c); }
        });
        Console.WriteLine($"{seen.Count:N0} files"); return 0;
    }

    /// <summary>The exe does not look at the vertices, the GPU does. But they have to be inside of the boxes, if they are read right. The boxes of shapes whose vertices follow several bones are in the space of a bone.</summary>
    static (long, long, long, long) Inside(Model m)
    {
        long n = 0, outside = 0, numbers = 0, skinned = 0;
        foreach (var v in m.Vertices) foreach (var a in v.Attributes) numbers += v.Read(a).Length;
        foreach (var s in m.Shapes)
        {
            var v = m.Vertices[s.VertexIndex]; if (v.Find("_p0") is not { } a) continue;
            var p = v.Read(a);
            foreach (var mesh in s.Meshes)
            {
                Vector3 low = mesh.Bounding.Center - mesh.Bounding.Extent, high = mesh.Bounding.Center + mesh.Bounding.Extent, room = Vector3.Max(Vector3.Max(Vector3.Abs(low), Vector3.Abs(high)) * 0.002f, new(0.002f));
                if (s.VertexSkinCount > 1) { skinned += mesh.ReadIndices().Length; continue; }
                foreach (uint i in mesh.ReadIndices())
                {
                    int at = checked((int)i + mesh.FirstVertex) * a.Components; var q = new Vector3(p[at], p[at + 1], p[at + 2]); n++;
                    if (Vector3.Min(q, low - room) != low - room || Vector3.Max(q, high + room) != high + room) outside++;
                }
            }
        }
        return (n, outside, numbers, skinned);
    }

    static string H(float f) => BitConverter.SingleToUInt32Bits(f).ToString("x8");
    static string H(Vector3 v) => $"{H(v.X)} {H(v.Y)} {H(v.Z)}";
    static string H(Vector4 v) => $"{H(v.X)} {H(v.Y)} {H(v.Z)} {H(v.W)}";
    static string H(Bounding b) => $"{H(b.Center)} {H(b.Extent)}";

    // what 0x7100030af4 gives to NVN
    static readonly int[] Wraps = [1, 6, 7, 5, 3];
    static string Nvn(TextureSampler s)
    {
        int mip = s.Filter & 3, mag = s.Filter >> 2 & 3, min = s.Filter >> 4 & 3;
        return $"{(min == 2 ? mip == 1 ? 3 : mip == 2 ? 5 : 1 : mip == 1 ? 2 : mip == 2 ? 4 : 0)} {mag - 1} {Wraps[s.AddressU]} {Wraps[s.AddressV]} {Wraps[s.AddressW]} {H(s.MinLod)} {H(s.MaxLod)} {H(s.LodBias)} {s.Filter >> 7 & 1} {s.Comparison + 1} {s.BorderColor} {((s.Filter & 0x40) != 0 ? H(s.MaxAnisotropy) : "-")} {s.Filter >> 8 & 3}";
    }

    static string Text(ModelFile f, ReadOnlyMemory<byte> data, bool all)
    {
        var sb = new StringBuilder(); void L(string s) => sb.Append(s).Append('\n');
        MemoryMarshal.TryGetArray(data, out var whole);
        string Place(ReadOnlyMemory<byte> d) => MemoryMarshal.TryGetArray(d, out var x) && x.Array == whole.Array ? $"{x.Offset - whole.Offset} {x.Count}" : "-";
        L($"file {f.Name}"); L($"events {f.AnimationEventPath ?? "-"}"); L($"attached {f.AttachedAnimationPath ?? "-"}");
        foreach (var e in f.EmbeddedFiles)
        {
            L($"embedded {e.Name} {Place(e.Data)} {(ReferenceEquals(f.FindEmbeddedFile(e.Name), e) ? 1 : 0)}");
            if (!e.Name.Contains(".recb")) continue;
            var t = new CameraTrack(e.Data); float last = t.Keys.Count == 0 ? 10 : t.Keys[^1].Frame;
            for (int i = -1; i <= 12; i++) { var k = t.Evaluate(last * i * 0.09375f); L($" {i} {H(k.Position)} {H(k.Target)} {H(k.Twist)} {H(k.FieldOfView)}"); }
        }
        L($"no such file {(f.FindEmbeddedFile("no such file") == null ? -1 : 0)}");
        foreach (var m in f.Models)
        {
            L($"model {m.Name}"); UserData(m.UserData); L($" skeleton {m.Skeleton.Flags:x} {(m.Skeleton.HasEulerRotations ? 1 : 0)} | {string.Join(' ', m.Skeleton.MatrixToBone)}");
            foreach (var x in m.Skeleton.InverseModelMatrices) L("  " + string.Join(' ', x.Select(H)));
            foreach (var x in m.Skeleton.Bones) L($"  {x.Name} {x.Index} {x.ParentIndex} {x.SmoothMatrixIndex} {x.RigidMatrixIndex} {x.Flags:x} {H(x.Scale)} {H(x.Rotation)} {H(x.Translation)} {(ReferenceEquals(m.Skeleton.FindBone(x.Name), x) ? 1 : 0)}");
            foreach (var v in m.Vertices)
            {
                L($" vertices {v.Count} {v.SkinCount}");
                foreach (var a in v.Attributes) L($"  {a.Name} {a.Format:x} {a.Offset} {a.Buffer} {a.Components} {(ReferenceEquals(v.Find(a.Name), a) ? 1 : 0)}");
                foreach (var x in v.Buffers) L($"  buffer {x.Stride} {Place(x.Data)}");
            }
            foreach (var s in m.Shapes)
            {
                L($" shape {s.Name} {s.VertexIndex} {s.MaterialIndex} {s.BoneIndex} {s.VertexSkinCount} | {string.Join(' ', s.SkinBoneIndices)} {(ReferenceEquals(m.FindShape(s.Name), s) ? 1 : 0)}");
                foreach (var x in s.Meshes) { L($"  mesh {x.PrimitiveType} {x.IndexSize} {x.IndexCount} {x.FirstVertex} {Place(x.Data)} {H(x.Bounding)}"); foreach (var y in x.SubMeshes) L($"   {y.Offset} {y.Count} {H(y.Bounding)}"); }
                foreach (var x in s.BoundingSpheres) L($"  sphere {H(x.Center)} {H(x.Radius)}");
            }
            foreach (var x in m.Materials)
            {
                L($" material {x.Name} {x.Index} {(x.IsVisible ? 1 : 0)} {x.ShaderArchive} {x.ShadingModel} {(ReferenceEquals(m.FindMaterial(x.Name), x) ? 1 : 0)}"); UserData(x.UserData);
                foreach (var y in x.Textures) L($"  texture {y.SamplerName} {y.TextureName} {Nvn(y.Sampler)} {(ReferenceEquals(x.FindTexture(y.SamplerName), y) ? 1 : 0)}");
                foreach (var y in x.ShaderOptions.OrderBy(y => y.Key, StringComparer.Ordinal)) L($"  option {y.Key} {y.Value}");
                foreach (var y in x.AttributeAssignments) L($"  attribute {y.Key} {y.Value}");
                foreach (var y in x.SamplerAssignments) L($"  sampler {y.Key} {y.Value}");
                foreach (var y in x.RenderInfos) L($"  info {y.Name} {(int)y.Type} {Values(y.Value)} {(ReferenceEquals(x.FindRenderInfo(y.Name), y) ? 1 : 0)}");
                foreach (var y in x.Parameters)
                {
                    // as nn::g3d2::ResShaderParam::Convert (0x710007207c) puts it into a uniform block: the rows of matrices are 16 bytes apart there
                    var d = y.Data.ToArray();
                    if (y.Type is >= 0x10 and < 0x1c) { int row = (y.Type & 3) * 4 + 4, n = d.Length / row; var e = new byte[16 * n]; for (int i = 0; i < n; i++) d.AsSpan(row * i, row).CopyTo(e.AsSpan(16 * i)); d = e; }
                    L($"  param {y.Name} {y.Type} {Convert.ToHexStringLower(d)} {(ReferenceEquals(x.FindParameter(y.Name), y) ? 1 : 0)}");
                }
            }
        }
        foreach (var a in f.SkeletalAnimations)
        {
            L($"skeletal {a.Name} {a.Flags:x} {(a.IsLooping ? 1 : 0)} {a.FrameCount}"); UserData(a.UserData); int j = 0;
            foreach (var x in a.Bones)
            {
                bool own = (j & 1) != 0; float t = Frame(j++, a.FrameCount); var r = x.Evaluate(t, own ? f.Models.Count > 0 ? f.Models[0].Skeleton.Bones[0] : null : null);
                L($" {x.Name} {r.Flags:x} {H(r.Scale)} {H(r.Translation)} {H(r.Rotation)}"); if (all) foreach (var c in x.Curves) Curve(c);
            }
        }
        foreach (var a in f.MaterialAnimations)
        {
            string kind = MaterialAnimation.GetKind(a.Name, out var rest) is { } k ? $"{(int)k} {rest}" : "-"; int j = 0;
            L($"material {a.Name} {a.Flags:x} {(a.IsLooping ? 1 : 0)} {a.FrameCount} {kind} | {string.Join(' ', a.TextureNames)}");
            foreach (var x in a.Materials)
            {
                float t = Frame(j++, a.FrameCount); L($" {x.Name}");
                foreach (var p in x.Parameters)
                {
                    L($"  {p.Name} |{string.Concat(p.IntCurves.Select(c => $" {c.Target} {(uint)c.EvaluateInt(t):x8}"))} |{string.Concat(p.FloatCurves.Select(c => $" {c.Target} {H(c.Evaluate(t))}"))} |{string.Concat(p.Constants.Select(c => $" {c.Target} {c.Value:x8}"))}");
                    if (all) foreach (var c in p.IntCurves.Concat(p.FloatCurves)) Curve(c);
                }
                foreach (var p in x.Textures) L($"  texture {p.SamplerName} {(p.Curve != null ? $"{p.Curve.EvaluateInt(t)}" : $"= {p.Constant}")} {a.GetTexture(p, t) ?? "-"}");
                L($"  visible {(x.VisibilityCurve != null ? $"{x.VisibilityCurve.EvaluateInt(t)}" : "-")} {x.IsVisible(t) switch { true => "1", false => "0", _ => "-" }}");
            }
        }
        foreach (var a in f.BoneVisibilityAnimations)
        {
            L($"visibility {a.Name} {a.Flags:x} {(a.IsLooping ? 1 : 0)} {a.FrameCount} | {string.Join(' ', a.BoneNames)}");
            for (int j = 0; j < 12; j++) L(" " + string.Concat(a.Evaluate(Frame(j, a.FrameCount)).Select(x => x ? '1' : '0'))); if (all) foreach (var c in a.Curves) Curve(c);
        }
        L($"shape animations {f.ShapeAnimationCount}");
        foreach (var s in f.SceneAnimations)
        {
            L($"scene {s.Name}");
            foreach (var a in s.Cameras)
            {
                L($" camera {a.Name} {a.Flags:x} {(a.HasAngles ? 1 : 0)} {a.FrameCount}");
                for (int j = 0; j < 12; j++) { var c = a.Evaluate(Frame(j, a.FrameCount)); L($"  {H(c.Near)} {H(c.Far)} {H(c.Aspect)} {H(c.FieldOfView)} {H(c.Position)} {H(c.Target)} {H(c.Twist)}"); }
                if (all) foreach (var c in a.Curves) Curve(c);
            }
        }
        return sb.ToString();

        static float Frame(int j, int frames) => (j * 37 + 11) % (4 * frames + 8) / 4f - 1;
        static string Values(Array v) => v switch { int[] i => string.Join(' ', i), float[] x => string.Join(' ', x.Select(H)), string[] s => string.Join(' ', s), byte[] y => Convert.ToHexStringLower(y), _ => "?" };
        void UserData(IReadOnlyList<ModelUserData> l) { foreach (var u in l) L($" user data {u.Name} {(int)u.Type} {Values(u.Value)}"); }
        void Curve(AnimationCurve c)
        {
            float length = c.EndFrame - c.StartFrame; var l = new List<string>();
            for (int i = -28; i <= 36; i++) { float t = c.StartFrame + length * (i * 0.09375f); l.Add(c.IsInteger ? $"{(uint)c.EvaluateInt(t):x8}" : H(c.Evaluate(t))); }
            L($"  curve {(int)c.Type} {(int)c.Before} {(int)c.After} {c.KeyCount} {string.Join(' ', l)}");
        }
    }
}
