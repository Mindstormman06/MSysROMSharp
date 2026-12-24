namespace MSysROMSharp.Audio;

/// <summary>The state of an ADPCM decoder.</summary>
/// <param name="Header">The first byte of the frame: the predictor and the scale.</param>
/// <param name="Last">The sample before.</param>
/// <param name="BeforeLast">The one before that.</param>
public record struct AdpcmContext(ushort Header, short Last, short BeforeLast);

/// <summary>The console's ADPCM: frames of 8 bytes, a header and 14 samples of 4 bits (nn::codec::DecodeAdpcm and aal::AdpcmUpdateContext 0x710126e2b0).</summary>
public static class Adpcm
{
    public const int FrameSamples = 14;

    /// <summary>The bytes of a number of samples.</summary>
    public static int SizeOf(int samples) => samples / 14 * 8 + (samples % 14 is > 0 and var r ? 1 + (r + 1) / 2 : 0);

    /// <summary>Decodes from the start of a frame on. The coefficients are those of <see cref="Waveform.Coefficients"/>.</summary>
    public static void Decode(ref AdpcmContext context, ReadOnlySpan<short> coefficients, ReadOnlySpan<byte> data, Span<short> samples)
    {
        int last = context.Last, before = context.BeforeLast; byte h = 0;
        for (int i = 0; i < samples.Length;)
        {
            h = data[i / 14 * 8]; int shift = (h & 0xf) + 11, a = coefficients[h >> 4 << 1 & 0xf], b = coefficients[h >> 4 << 1 & 0xf | 1]; var frame = data[(i / 14 * 8 + 1)..];
            for (int k = 0; k < 14 && i < samples.Length; k++, i++)
            {
                int n = (k & 1) == 0 ? (sbyte)frame[k >> 1] >> 4 : (sbyte)(frame[k >> 1] << 4) >> 4;
                (last, before) = (Math.Clamp((n << shift) + a * last + b * before + 0x400 >> 11, short.MinValue, short.MaxValue), last); samples[i] = (short)last;
            }
        }
        if (samples.Length > 0) context = new(h, (short)last, (short)before);
    }

    /// <summary>The state at the sample <paramref name="to"/>, from that at <paramref name="from"/>. The exe has the scale as a 16-bit number here. The data are those of the whole channel.</summary>
    public static void Advance(ref AdpcmContext context, ReadOnlySpan<short> coefficients, ReadOnlySpan<byte> data, uint from, uint to)
    {
        int last = context.Last, before = context.BeforeLast, scale = 0, a = 0, b = 0; ushort h = context.Header;
        for (uint i = from; i < to; i++)
        {
            int f = (int)(i / 14 * 8), k = (int)(i % 14);
            // when it starts within a frame, the exe has no scale and no predictor until the next one
            if (k == 0) { h = data[f]; scale = (short)(1 << (h & 0xf)); a = coefficients[h >> 4 << 1 & 0xf]; b = coefficients[h >> 4 << 1 & 0xf | 1]; }
            int n = (k & 1) == 0 ? (sbyte)data[f + 1 + (k >> 1)] >> 4 : (sbyte)(data[f + 1 + (k >> 1)] << 4) >> 4;
            (last, before) = (Math.Clamp(a * last + b * before + (n << 11) * scale + 0x400 >> 11, short.MinValue, short.MaxValue), last);
        }
        context = new((ushort)(h & 0xff), (short)last, (short)before);
    }
}
