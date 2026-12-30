using System;
using System.Buffers.Binary;
using System.Numerics;

namespace FysZeRewardOverlay;

// Keep reference pixels and the exact alpha bytes even though the editor displays percentages.
internal sealed record Cs2Settings(ushort ScreenHeight, bool Dot, byte Alpha, byte OutlineAlpha,
    uint Split, byte ScopeScale)
{
    internal static int Percent(byte alpha) => (alpha * 100 + 127) / 255;
    internal bool IsValid => ScreenHeight >= 240 && Split < (1u << 29);
}

internal static class CrosshairCode
{
    // Layout: https://github.com/akiver/csgo-sharecode/blob/master/doc/code_layout.md
    private const string Alphabet = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";
    private const uint DefaultSplit = (100u << 7) | (70u << 14) | (100u << 21);

    internal static CrosshairAppearance? Import(string text, int screenHeight)
    {
        string code = text.Trim();
        bool legacy = code.Length is 34 or 29 && code.StartsWith("CSGO", StringComparison.Ordinal);
        if (legacy && code.Length == 34)
        {
            for (int i = 4; i < 34; i += 6)
                if (code[i] != '-') return null;
            code = code.Replace("-", "");
        }
        if (legacy ? code.Length != 29 : code.Length != 46 || !code.StartsWith("CS", StringComparison.Ordinal))
            return null;

        // Base 57 digits are least significant first. The fixed-width payload is big endian.
        BigInteger value = 0;
        for (int i = code.Length - 1; i >= (legacy ? 4 : 2); i--)
        {
            int digit = Alphabet.IndexOf(code[i]);
            if (digit < 0) return null;
            value = value * Alphabet.Length + digit;
        }
        var bytes = new byte[legacy ? 18 : 32];
        int count = value.GetByteCount(isUnsigned: true);
        if (count > bytes.Length) return null;
        value.TryWriteBytes(bytes.AsSpan(bytes.Length - count), out _, isUnsigned: true, isBigEndian: true);
        if (bytes[0] != Checksum(bytes)) return null;
        if (legacy) return ImportLegacy(bytes, screenHeight);

        int style = bytes[4] & 31, outline = bytes[13] >> 6, thickness = bytes[13] & 63;
        int gap = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(14));
        var options = new Cs2Settings(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)),
            (bytes[4] & 64) != 0, bytes[8], bytes[12], BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(18)), bytes[22]);
        if (bytes[1] != 1 || !options.IsValid || style > 9 || outline > 2 || thickness > 32 ||
            Math.Abs(gap) > 3840 || bytes.AsSpan(23).ContainsAnyExcept((byte)0)) return null;
        return Appearance(style, options, (bytes[4] & 128) != 0, Hex(bytes, 5), Hex(bytes, 9),
            outline, thickness, gap, bytes[16]);
    }

    private static CrosshairAppearance? ImportLegacy(byte[] bytes, int screenHeight)
    {
        if (bytes[16] != 0 || bytes[17] != 0) return null;
        if (bytes[1] == 1)
        {
            // Old fractional sizes were relative to 480p. Gap was measured from the bar edge.
            int Pixels(int tenths) => (int)Math.Round(tenths * (double)screenHeight / 4800);
            int width = Math.Clamp(Pixels(bytes[12]), 1, 32);
            int space = (40 + (sbyte)bytes[2]) / 10 + (width + 1) / 2;
            int length = Math.Min(255, Pixels(bytes[14] | ((bytes[15] & 31) << 8)));
            int oldStyle = (bytes[13] >> 1) & 7;
            if (oldStyle > 5 || (bytes[15] & 224) != 0) return null;
            string color = (bytes[10] & 7) switch
            {
                0 => "#FF0000", 1 => "#00FF00", 2 => "#FFFF00", 3 => "#0000FF", 4 => "#00FFFF",
                _ => Hex(bytes, 4)
            };
            byte alpha = (bytes[13] & 64) != 0 ? bytes[7] : (byte)255;
            var old = new Cs2Settings(Height(screenHeight), (bytes[13] & 16) != 0, alpha, 255, DefaultSplit, 90);
            return Appearance(length == 0 && old.Dot ? 6 : 4, old, (bytes[13] & 128) != 0, color,
                "#000000", (bytes[10] >> 3) & 1, width, space, length);
        }
        if (bytes[1] is not (3 or 4)) return null;
        uint bits = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(10));
        int style = bytes[2] & 15;
        int outline = bytes[1] == 3 ? (bytes[2] >> 5) & 1 : (int)(bits >> 28);
        var options = new Cs2Settings(BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(14)),
            (bytes[2] & 64) != 0, bytes[6], 255, DefaultSplit, 90);
        if (!options.IsValid || style > (bytes[1] == 3 ? 7 : 8) || outline > 2) return null;
        return Appearance(style, options, (bytes[2] & 128) != 0, Hex(bytes, 3), "#000000",
            outline, (int)(bits >> 23) & 31, bytes[7], bytes[8]);
    }

    private static CrosshairAppearance Appearance(int style, Cs2Settings options, bool tee, string color,
        string outlineColor, int outline, int thickness, int gap, int length) => new()
    {
        Cs2 = options,
        Shape = style switch
        {
            1 or 3 => CrosshairShape.Ring, 6 => CrosshairShape.Dot, 8 => CrosshairShape.Square,
            7 or 9 => CrosshairShape.Quad, _ => options.Dot ? CrosshairShape.CrossDot : CrosshairShape.Cross
        },
        Color = color, OutlineColor = outlineColor, Outline = outline != 0, HalfOutline = outline == 2,
        Opacity = Cs2Settings.Percent(options.Alpha), OutlineOpacity = Cs2Settings.Percent(options.OutlineAlpha),
        Thickness = thickness, Size = length, Gap = gap, TShape = tee
    };

    internal static string Export(CrosshairAppearance appearance, int screenHeight)
    {
        var style = appearance.Validated();
        var options = style.Cs2;
        var bytes = new byte[32];
        bytes[1] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(2), options?.ScreenHeight ?? Height(screenHeight));
        int shape = style.Shape switch
        {
            CrosshairShape.Ring => 3, CrosshairShape.Dot => 6, CrosshairShape.Square => 8,
            CrosshairShape.Quad => 9, _ => 4
        };
        bool dot = shape == 4 ? style.Shape == CrosshairShape.CrossDot : options?.Dot ?? shape == 6;
        // Static styles only. Leave follow recoil (bit 5) and spread limit (byte 17) zero.
        bytes[4] = (byte)(shape | (dot ? 64 : 0) | (style.TShape ? 128 : 0));
        Convert.FromHexString(style.Color[1..]).CopyTo(bytes, 5);
        bytes[8] = Alpha(style.Opacity, options?.Alpha);
        Convert.FromHexString(style.OutlineColor[1..]).CopyTo(bytes, 9);
        bytes[12] = Alpha(style.OutlineOpacity, options?.OutlineAlpha);
        int thickness = style.Thickness, gap = style.Gap, length = style.Size;
        if (options == null)
        {
            // The local editor uses diameter for dots, inner radius for rings and edge-to-edge spacing.
            if (shape == 6) { thickness = style.Size; length = 0; }
            else if (shape == 3)
            {
                // CS2 draws a ring one pixel thinner than the thickness setting.
                gap = style.Size;
                if (thickness > 1 && gap > 1) { gap--; thickness++; }
            }
            else if (shape == 4) gap += (thickness + 1) / 2;
        }
        bytes[13] = (byte)(thickness | (!style.Outline ? 0 : style.HalfOutline ? 128 : 64));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14), (short)gap);
        bytes[16] = (byte)length;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(18), options?.Split ?? DefaultSplit);
        bytes[22] = options?.ScopeScale ?? 90;
        bytes[0] = Checksum(bytes);
        var value = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        Span<char> digits = stackalloc char[44];
        for (int i = 0; i < digits.Length; i++)
        {
            value = BigInteger.DivRem(value, Alphabet.Length, out var remainder);
            digits[i] = Alphabet[(int)remainder];
        }
        return "CS" + new string(digits);
    }

    private static ushort Height(int height) => (ushort)Math.Clamp(height, 240, ushort.MaxValue);
    private static string Hex(byte[] bytes, int start) => "#" + Convert.ToHexString(bytes, start, 3);
    private static byte Alpha(int percent, byte? original) =>
        original is byte alpha && percent == Cs2Settings.Percent(alpha) ? alpha : (byte)((percent * 255 + 50) / 100);

    private static byte Checksum(byte[] bytes)
    {
        int sum = 0;
        for (int i = 1; i < bytes.Length; i++) sum += bytes[i];
        return (byte)sum;
    }
}
