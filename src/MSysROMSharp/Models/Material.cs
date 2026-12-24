namespace MSysROMSharp.Models;

public enum RenderInfoType { Int, Float, String }

/// <summary>A setting for how a material is drawn. Value: int[], float[] or string[].</summary>
public sealed record RenderInfo(string Name, RenderInfoType Type, Array Value);

/// <summary>
/// A value for the shader. Type: nn::g3d2::ShaderParamType, up to 15 one to four numbers (4 to 7 int, 8 to 11 uint, 12 to 15 float), 16 to 27 matrices, then sets that move a texture; 30 is the only one of those in the files.
/// </summary>
public sealed record ShaderParameter(string Name, int Type, ReadOnlyMemory<byte> Data)
{
    /// <summary>nn::g3d2::ResShaderParam::GetSize (0x710075ad90) and Convert (0x710007207c), which has matrices without gaps in the file.</summary>
    internal static int Size(int type) => type switch { < 0x10 => (type & 3) * 4 + 4, < 0x1c => ((type - 0x10 >> 2) + 2) * ((type & 3) * 4 + 4), 0x1c or 0x1e => 24, 0x1d => 48, _ => throw new ResourceLoadException($"Shader parameter of type {type}") };
    public float[] Floats => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(Data.Span).ToArray();
}

/// <summary>How a texture is read (nn::gfx::SamplerInfo, by 0x7100030af4). The numbers are those of nn::gfx.</summary>
public readonly record struct TextureSampler(byte AddressU, byte AddressV, byte AddressW, byte Comparison, byte BorderColor, byte MaxAnisotropy, ushort Filter, float MinLod, float MaxLod, float LodBias);

/// <summary>A texture of a material, by its name. The textures are in other files. SamplerName: e.g. "_a0", what <see cref="Material.SamplerAssignments"/> has.</summary>
public sealed record MaterialTexture(string SamplerName, string TextureName, TextureSampler Sampler);

/// <summary>What a shader needs from materials (nn::g3d2::ResShaderReflection).</summary>
internal sealed class ShaderReflection
{
    public readonly string Archive, Model;
    public readonly List<(string Name, RenderInfoType Type)> RenderInfos;
    public readonly List<(string Name, int Offset, int Type)> Parameters;
    public readonly NameTable RenderInfoNames, ParameterNames, Attributes, Samplers, Options;

    public ShaderReflection(ModelBinary f, int o)
    {
        Archive = f.Text(o); Model = f.Text(o + 8);
        RenderInfos = f.List(f.At(o + 0x10), f.U16(o + 0x48), 0x10, r => (f.External(r), (RenderInfoType)f.B(r + 8)));
        Parameters = f.List(f.At(o + 0x20), f.U16(o + 0x4a), 0x18, p => (f.External(p + 8), (int)f.U16(p + 0x10), (int)f.B(p + 0x12)));
        RenderInfoNames = f.Names(o + 0x18, RenderInfos.Select(r => r.Name).ToList());
        ParameterNames = f.Names(o + 0x28, Parameters.Select(p => p.Name).ToList());
        Attributes = f.Names(o + 0x30); Samplers = f.Names(o + 0x38); Options = f.Names(o + 0x40);
    }
}

/// <summary>A material (nn::g3d2::ResMaterial).</summary>
public sealed class Material
{
    private readonly ShaderReflection? _reflection;
    private readonly NameTable _samplers;

    public string Name { get; }
    public int Index { get; }
    public bool IsVisible { get; }
    /// <summary>The shader file and the shading model in it. Empty without a shader.</summary>
    public string ShaderArchive => _reflection?.Archive ?? "";
    public string ShadingModel => _reflection?.Model ?? "";
    /// <summary>
    /// The options the shader is picked by (gsys::ModelShader::calcShaderOption 0x7100764814). Those the material does not set are not here; some more come from <see cref="RenderState.ShaderOptions"/>.
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> ShaderOptions { get; } = [];
    public IReadOnlyList<RenderInfo> RenderInfos { get; } = [];
    /// <summary>What the game makes of <see cref="RenderInfos"/>.</summary>
    public RenderState RenderState => _state ??= new(this);
    private RenderState? _state;
    public IReadOnlyList<ShaderParameter> Parameters { get; } = [];
    public IReadOnlyList<MaterialTexture> Textures { get; }
    /// <summary>For an attribute of the shader: which <see cref="VertexAttribute"/> it gets (gsys::G3dResShapeEx::bindShader 0x7100767568).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> AttributeAssignments { get; } = [];
    /// <summary>For a sampler of the shader: which <see cref="MaterialTexture.SamplerName"/> it gets.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> SamplerAssignments { get; } = [];
    public IReadOnlyList<ModelUserData> UserData { get; }

    internal Material(ModelBinary f, int o, Func<int, ShaderReflection> reflections)
    {
        IsVisible = (f.U(o + 4) & 1) != 0; Name = f.Text(o + 8); Index = f.U16(o + 0xa0);
        _samplers = f.Names(o + 0x38);
        int names = f.At(o + 0x20), infos = f.At(o + 0x30);
        Textures = f.List(names, f.B(o + 0xa3), 8, f.Text).Select((t, i) =>
        {
            int s = infos + 0x20 * i;
            return new MaterialTexture(_samplers[i], t, new(f.B(s), f.B(s + 1), f.B(s + 2), f.B(s + 3), f.B(s + 4), f.B(s + 5), f.U16(s + 6), f.F(s + 8), f.F(s + 12), f.F(s + 16)));
        }).ToList();
        UserData = ModelUserData.List(f, o + 0x70, f.U16(o + 0xa6));
        int a = f.At(o + 0x10); if (a == 0 || f.At(a) == 0) return;
        var r = _reflection = reflections(f.At(a));

        int data = f.At(o + 0x40), counts = f.At(o + 0x48), offsets = f.At(o + 0x50), values = f.At(o + 0x58);
        RenderInfos = r.RenderInfos.Select((x, i) =>
        {
            int n = f.U16(counts + 2 * i), at = data + f.U16(offsets + 2 * i);
            return new RenderInfo(x.Name, x.Type, x.Type switch
            {
                RenderInfoType.Int => f.List(at, n, 4, f.I).ToArray(), RenderInfoType.Float => f.List(at, n, 4, f.F).ToArray(), RenderInfoType.String => f.List(at, n, 8, f.Text).ToArray(),
                var t => throw new ResourceLoadException($"Render info of type {(int)t}"),
            });
        }).ToList();
        Parameters = r.Parameters.Select(p => new ShaderParameter(p.Name, p.Type, f.Data.Slice(values + p.Offset, ShaderParameter.Size(p.Type)))).ToList();

        int bits = f.At(a + 0x28), strings = f.At(a + 0x30), table = f.At(a + 0x38), bools = f.U16(a + 0x46), set = f.U16(a + 0x48);
        var options = new List<KeyValuePair<string, string>>();
        for (int i = 0; i < r.Options.Count; i++)
        {
            int k = table == 0 ? i : f.U16(table + 2 * (set + i)); if (table != 0 && k == 0xffff) continue;
            options.Add(new(r.Options[i], k < bools ? (f.U(bits + (k >> 5) * 4) >> (k & 31) & 1) != 0 ? "1" : "0" : f.Text(strings + 8 * (k - bools))));
        }
        ShaderOptions = options;
        AttributeAssignments = Assign(r.Attributes, 8, 0x10, 0x44);
        SamplerAssignments = Assign(r.Samplers, 0x18, 0x20, 0x45);

        List<KeyValuePair<string, string>> Assign(NameTable shader, int to, int by, int count)
        {
            var l = new List<KeyValuePair<string, string>>(); int first = f.At(a + to), order = f.At(a + by); if (first == 0) return l;
            for (int i = 0; i < shader.Count; i++)
                if ((order == 0 ? i : f.B(order + f.B(a + count) + i)) is var k && (order == 0 || k != 0xff)) l.Add(new(shader[i], f.Text(first + 8 * k)));
            return l;
        }
    }

    public RenderInfo? FindRenderInfo(string name) => _reflection?.RenderInfoNames.IndexOf(name) is >= 0 and int i ? RenderInfos[i] : null;
    public ShaderParameter? FindParameter(string name) => _reflection?.ParameterNames.IndexOf(name) is >= 0 and int i ? Parameters[i] : null;
    public MaterialTexture? FindTexture(string samplerName) => _samplers.IndexOf(samplerName) is >= 0 and var i ? Textures[i] : null;
    public override string ToString() => $"{Name} ({ShaderArchive}/{ShadingModel})";
}
