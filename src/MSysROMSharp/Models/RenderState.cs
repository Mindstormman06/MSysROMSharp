using System.Numerics;

namespace MSysROMSharp.Models;

/// <summary>"gsys_render_state_mode"</summary>
public enum RenderMode { Opaque = 0, Mask = 1, Translucent = 2, Custom = 5 }

/// <summary>What the material is drawn with: its mode, changed by the pass it asks for.</summary>
public enum RenderKind { Opaque = 0, Mask = 1, Translucent = 2, Seal = 3, TranslucentWater = 4, Custom = 5 }

/// <summary>"gsys_pass"</summary>
public enum RenderPass { Default = 0, Seal = 1, TranslucentWater = 2, ReducedBuffer = 3 }

/// <summary>"gsys_render_state_display_face"</summary>
[Flags] public enum DisplayFaces { None = 0, Front = 1, Back = 2, Both = 3 }

/// <summary>"gsys_priority_hint"</summary>
public enum PriorityHint { None, FieldGround, FieldWall, VR, Player, Npc, Object, Effect }

/// <summary>The graphics library's numbers.</summary>
public enum CompareFunction { Never = 1, Less, Equal, LessOrEqual, Greater, NotEqual, GreaterOrEqual, Always }

/// <summary>The graphics library's numbers.</summary>
public enum BlendFunction
{
    Zero = 1, One, SourceColor, OneMinusSourceColor, SourceAlpha, OneMinusSourceAlpha, DestinationAlpha, OneMinusDestinationAlpha, DestinationColor, OneMinusDestinationColor, SourceAlphaSaturate,
    ConstantColor = 0x61, OneMinusConstantColor, ConstantAlpha, OneMinusConstantAlpha,
}

/// <summary>The graphics library's numbers.</summary>
public enum BlendOperation { Add = 1, SourceMinusDestination, DestinationMinusSource, Min, Max }

/// <summary>The yes and no of a material that are not in the shader ("1" is yes).</summary>
[Flags]
public enum MaterialFlags
{
    DynamicDepthShadow = 1, DynamicDepthShadowOnly = 2, StaticDepthShadow = 4, StaticDepthShadowOnly = 8, CubeMap = 0x10, CubeMapOnly = 0x20, Bake = 0x40, DynamicProjection = 0x80, DynamicReflection = 0x100,
    /// <summary>The shading model with "_override" behind its name is taken, if the shader file has it.</summary>
    OverrideShader = 0x200,
}

/// <summary>
/// How the graphics chip draws a material: what the game makes of the material's <see cref="Material.RenderInfos"/> (gsys::ModelRenderState::update 0x710076540c). A word that the game does not know,
/// or one that is not there, is taken as the exe takes it.
/// </summary>
public sealed class RenderState
{
    private static readonly string[] Compares = ["never", "less", "equal", "lequal", "greater", "nequal", "gequal", "always"];
    private static readonly string[] Blends = ["zero", "one", "src_color", "one_minus_src_color", "dst_color", "one_minus_dst_color", "src_alpha", "one_minus_src_alpha", "dst_alpha", "one_minus_dst_alpha", "const_color", "one_minus_const_color",
        "const_alpha", "one_minus_const_alpha", "src_alpha_saturate", "src1_color", "one_minus_src1_color", "src1_alpha", "one_minus_src1_alpha"];
    // 0x7103870ef0: a second color of the shader is taken for the first. The last one is for an unknown word, for which the exe reads on behind the table
    private static readonly byte[] BlendNumbers = [1, 2, 3, 4, 9, 10, 5, 6, 7, 8, 0x61, 0x62, 0x63, 0x64, 11, 3, 4, 5, 6, 1];
    private static readonly string[] Operations = ["add", "src_minus_dst", "dst_minus_src", "min", "max"];
    private static readonly string[] Hints = ["none", "field_ground", "field_wall", "vr", "player", "npc", "object", "effect"];
    private static readonly string[] FlagNames = ["gsys_dynamic_depth_shadow", "gsys_dynamic_depth_shadow_only", "gsys_static_depth_shadow", "gsys_static_depth_shadow_only", "gsys_cube_map", "gsys_cube_map_only", "gsys_bake",
        "gsys_dynamic_projection", "gsys_dynamic_reflection", "gsys_override_shader"];

    internal RenderState(Material m)
    {
        // ModelSharedResource::findRenderInfo 0x71007661b4 and 0x7100766608
        string Word(string name) => m.FindRenderInfo(name) is { Type: RenderInfoType.String, Value: string[] { Length: > 0 } v } ? v[0] : "";
        float[]? Numbers(string name) => m.FindRenderInfo(name) is { Type: RenderInfoType.Float, Value: float[] { Length: > 0 } v } ? v : null;
        CompareFunction Compare(string name, CompareFunction other) => Array.IndexOf(Compares, Word(name)) is >= 0 and var i ? (CompareFunction)(i + 1) : other;
        BlendFunction Blend(string name) => (BlendFunction)BlendNumbers[Array.IndexOf(Blends, Word(name)) is >= 0 and var i ? i : 19];
        BlendOperation Operation(string name) => Array.IndexOf(Operations, Word(name)) is >= 0 and var i ? (BlendOperation)(i + 1) : (BlendOperation)0xd7;

        for (int i = 0; i < FlagNames.Length; i++) if (Word(FlagNames[i]) is ['1', ..]) Flags |= (MaterialFlags)(1 << i);
        PriorityHint = (PriorityHint)Math.Max(Array.IndexOf(Hints, Word("gsys_priority_hint")), 0);
        if (m.FindRenderInfo("gsys_priority") is { Type: RenderInfoType.Int, Value: int[] { Length: > 0 } p }) Priority = (sbyte)p[0];
        Mode = Word("gsys_render_state_mode") switch { "mask" => RenderMode.Mask, "translucent" => RenderMode.Translucent, "custom" => RenderMode.Custom, _ => RenderMode.Opaque };
        DisplayFaces = Word("gsys_render_state_display_face") switch { "both" => DisplayFaces.Both, "back" => DisplayFaces.Back, "none" => DisplayFaces.None, _ => DisplayFaces.Front };
        TestsDepth = Word("gsys_depth_test_enable") == "true"; WritesDepth = Word("gsys_depth_test_write") == "true"; DepthFunction = Compare("gsys_depth_test_func", CompareFunction.LessOrEqual);
        IsBlended = Word("gsys_render_state_blend_mode") != "none";
        if (Numbers("gsys_color_blend_const_color") is { } c) { float At(int i, float other) => i < c.Length ? c[i] : other; ConstantColor = new(At(0, 0), At(1, 0), At(2, 0), At(3, 1)); }
        ColorSource = Blend("gsys_color_blend_rgb_src_func"); ColorDestination = Blend("gsys_color_blend_rgb_dst_func"); ColorOperation = Operation("gsys_color_blend_rgb_op");
        AlphaSource = Blend("gsys_color_blend_alpha_src_func"); AlphaDestination = Blend("gsys_color_blend_alpha_dst_func"); AlphaOperation = Operation("gsys_color_blend_alpha_op");
        AlphaReference = Numbers("gsys_alpha_test_value")?[0] ?? 0; AlphaFunction = Compare("gsys_alpha_test_func", CompareFunction.Greater); TestsAlpha = Word("gsys_alpha_test_enable") == "true";
        Kind = (RenderKind)Mode; bool translucent = Mode is RenderMode.Translucent or RenderMode.Custom;
        switch (Word("gsys_pass"))
        {
            case "seal": Pass = RenderPass.Seal; if (translucent) Kind = RenderKind.Seal; break;
            case "xlu_water": Pass = RenderPass.TranslucentWater; if (translucent) Kind = RenderKind.TranslucentWater; break;
            case "reduced_buffer": Pass = RenderPass.ReducedBuffer; break;
        }
    }

    public RenderMode Mode { get; }
    public RenderPass Pass { get; }
    public RenderKind Kind { get; }
    public DisplayFaces DisplayFaces { get; }
    public MaterialFlags Flags { get; }
    /// <summary>What is drawn first.</summary>
    public PriorityHint PriorityHint { get; }
    public int Priority { get; }

    public bool TestsDepth { get; }
    public bool WritesDepth { get; }
    public CompareFunction DepthFunction { get; }

    public bool TestsAlpha { get; }
    public CompareFunction AlphaFunction { get; }
    /// <summary>The game also writes it into the shader parameter "gsys_alpha_test_ref_value" of the material, whatever the file has there.</summary>
    public float AlphaReference { get; }

    /// <summary>Mixes with what is behind it, on all targets in the same way.</summary>
    public bool IsBlended { get; }
    public BlendFunction ColorSource { get; }
    public BlendFunction ColorDestination { get; }
    public BlendOperation ColorOperation { get; }
    public BlendFunction AlphaSource { get; }
    public BlendFunction AlphaDestination { get; }
    public BlendOperation AlphaOperation { get; }
    public Vector4 ConstantColor { get; } = new(0, 0, 0, 1);

    /// <summary>The options of the shader that the game sets by the state, over those of the material (the end of gsys::ModelShader::calcShaderOption 0x7100764814).</summary>
    public IReadOnlyList<KeyValuePair<string, string>> ShaderOptions =>
    [
        new("gsys_renderstate", Mode switch { RenderMode.Mask => "1", RenderMode.Translucent => "2", RenderMode.Custom => "3", _ => "0" }),
        new("gsys_alpha_test_func", ((int)AlphaFunction - 1).ToString()),
        new("gsys_alpha_test_enable", TestsAlpha ? "1" : "0"),
        new("gsys_pass", ((int)Pass).ToString()),
        new("gsys_display_face_type", DisplayFaces switch { DisplayFaces.Front => "1", DisplayFaces.Back => "2", DisplayFaces.None => "3", _ => "0" }),
    ];
}
