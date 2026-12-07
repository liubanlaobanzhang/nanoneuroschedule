using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Microsoft.UI.Xaml.Media.Imaging;

namespace NanoNeuroSchedule.Helpers;

/// <summary>
/// Zero-dependency QR Code generator (Byte mode, ECC Level L, Versions 1..15) for pairing payloads.
/// </summary>
public static class QrCodeGenerator
{
    private readonly record struct VersionSpec(
        int Version,
        int TotalCodewords,
        int DataCodewords,
        int EcCodewordsPerBlock,
        int BlocksGroup1,
        int DataPerBlock1,
        int BlocksGroup2,
        int DataPerBlock2,
        int[] AlignmentCenters);

    // ECC Level L specifications for Versions 1..15
    private static readonly VersionSpec[] Specs =
    [
        new(1, 26, 19, 7, 1, 19, 0, 0, []),
        new(2, 44, 34, 10, 1, 34, 0, 0, [6, 18]),
        new(3, 70, 55, 15, 1, 55, 0, 0, [6, 22]),
        new(4, 100, 80, 20, 1, 80, 0, 0, [6, 26]),
        new(5, 134, 108, 26, 1, 108, 0, 0, [6, 30]),
        new(6, 172, 136, 18, 2, 68, 0, 0, [6, 34]),
        new(7, 196, 156, 20, 2, 78, 0, 0, [6, 22, 38]),
        new(8, 242, 194, 24, 2, 97, 0, 0, [6, 24, 42]),
        new(9, 292, 232, 30, 2, 116, 0, 0, [6, 26, 46]),
        new(10, 346, 274, 18, 2, 68, 2, 69, [6, 28, 50]),
        new(11, 404, 324, 20, 4, 81, 0, 0, [6, 30, 54]),
        new(12, 466, 370, 24, 2, 92, 2, 93, [6, 32, 58]),
        new(13, 532, 428, 26, 4, 107, 0, 0, [6, 34, 62]),
        new(14, 581, 461, 30, 3, 115, 1, 116, [6, 26, 46, 66]),
        new(15, 655, 523, 22, 5, 87, 1, 88, [6, 26, 48, 70])
    ];

    // Precomputed Version info bits (Versions 7..15)
    private static readonly int[] VersionInfoBits =
    [
        0, 0, 0, 0, 0, 0, 0,
        0x07C94, 0x085BC, 0x09A99, 0x0A4D3, 0x0BBF6, 0x0C762, 0x0D847, 0x0E60D, 0x0F928
    ];

    // Format info bits for ECC Level L (01) and Masks 0..7
    private static readonly int[] FormatInfoL =
    [
        0x77C4, 0x72F3, 0x7DAA, 0x789D, 0x662F, 0x6318, 0x6C41, 0x6976
    ];

    public static bool[,] Encode(string text)
    {
        var utf8 = Encoding.UTF8.GetBytes(text);
        VersionSpec? chosen = null;
        foreach (var spec in Specs)
        {
            int countBits = spec.Version <= 9 ? 8 : 16;
            int totalBits = 4 + countBits + utf8.Length * 8;
            if (totalBits <= spec.DataCodewords * 8)
            {
                chosen = spec;
                break;
            }
        }
        var s = chosen ?? throw new ArgumentException("QR payload too long (> 520 bytes).");

        var dataBytes = BuildDataCodewords(utf8, s);
        var fullCodewords = InterleaveAndAddEcc(dataBytes, s);

        int size = s.Version * 4 + 17;
        var modules = new bool[size, size];
        var isFunction = new bool[size, size];

        DrawFunctionPatterns(modules, isFunction, s, size);
        DrawCodewords(modules, isFunction, fullCodewords, size);

        int bestMask = 0;
        int minPenalty = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            ApplyMask(modules, isFunction, size, mask);
            DrawFormatBits(modules, isFunction, size, mask);
            int penalty = ComputePenalty(modules, size);
            if (penalty < minPenalty)
            {
                minPenalty = penalty;
                bestMask = mask;
            }
            ApplyMask(modules, isFunction, size, mask);
        }

        ApplyMask(modules, isFunction, size, bestMask);
        DrawFormatBits(modules, isFunction, size, bestMask);
        return modules;
    }

    public static WriteableBitmap CreateBitmap(string text, int pixelSize = 512)
    {
        var matrix = Encode(text);
        int n = matrix.GetLength(0);
        int quiet = 4;
        int totalModules = n + quiet * 2;
        int scale = Math.Max(2, pixelSize / totalModules);
        int imgSize = totalModules * scale;

        var pixels = new byte[imgSize * imgSize * 4];
        for (int y = 0; y < imgSize; y++)
        {
            int my = y / scale - quiet;
            for (int x = 0; x < imgSize; x++)
            {
                int mx = x / scale - quiet;
                bool dark = mx >= 0 && mx < n && my >= 0 && my < n && matrix[my, mx];
                byte v = dark ? (byte)0x00 : (byte)0xFF;
                int idx = (y * imgSize + x) * 4;
                pixels[idx + 0] = v;   // B
                pixels[idx + 1] = v;   // G
                pixels[idx + 2] = v;   // R
                pixels[idx + 3] = 255; // A
            }
        }

        var bmp = new WriteableBitmap(imgSize, imgSize);
        using var stream = bmp.PixelBuffer.AsStream();
        stream.Write(pixels, 0, pixels.Length);
        bmp.Invalidate();
        return bmp;
    }

    private static byte[] BuildDataCodewords(byte[] utf8, VersionSpec s)
    {
        var bits = new List<int>(s.DataCodewords * 8);
        void AppendBits(int val, int len)
        {
            for (int i = len - 1; i >= 0; i--)
                bits.Add((val >> i) & 1);
        }

        AppendBits(0b0100, 4); // Byte mode
        AppendBits(utf8.Length, s.Version <= 9 ? 8 : 16);
        foreach (var b in utf8) AppendBits(b, 8);

        int capBits = s.DataCodewords * 8;
        int term = Math.Min(4, capBits - bits.Count);
        AppendBits(0, term);
        while (bits.Count % 8 != 0) bits.Add(0);

        byte[] result = new byte[s.DataCodewords];
        for (int i = 0; i < bits.Count / 8; i++)
        {
            int val = 0;
            for (int b = 0; b < 8; b++) val = (val << 1) | bits[i * 8 + b];
            result[i] = (byte)val;
        }

        int padIdx = bits.Count / 8;
        bool alt = true;
        while (padIdx < result.Length)
        {
            result[padIdx++] = alt ? (byte)0xEC : (byte)0x11;
            alt = !alt;
        }
        return result;
    }

    private static byte[] InterleaveAndAddEcc(byte[] data, VersionSpec s)
    {
        var rsDiv = ComputeRsDivisor(s.EcCodewordsPerBlock);
        int totalBlocks = s.BlocksGroup1 + s.BlocksGroup2;
        var dataBlocks = new byte[totalBlocks][];
        var eccBlocks = new byte[totalBlocks][];

        int offset = 0;
        for (int i = 0; i < totalBlocks; i++)
        {
            int len = i < s.BlocksGroup1 ? s.DataPerBlock1 : s.DataPerBlock2;
            dataBlocks[i] = new byte[len];
            Array.Copy(data, offset, dataBlocks[i], 0, len);
            offset += len;
            eccBlocks[i] = ComputeRsRemainder(dataBlocks[i], rsDiv);
        }

        var output = new List<byte>(s.TotalCodewords);
        int maxDataLen = Math.Max(s.DataPerBlock1, s.DataPerBlock2);
        for (int col = 0; col < maxDataLen; col++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                if (col < dataBlocks[b].Length) output.Add(dataBlocks[b][col]);
            }
        }
        for (int col = 0; col < s.EcCodewordsPerBlock; col++)
        {
            for (int b = 0; b < totalBlocks; b++)
            {
                output.Add(eccBlocks[b][col]);
            }
        }
        return [.. output];
    }

    private static byte[] ComputeRsDivisor(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < result.Length; j++)
            {
                result[j] = GfMul(result[j], (byte)root);
                if (j + 1 < result.Length) result[j] ^= result[j + 1];
            }
            root = GfMul((byte)root, 0x02);
        }
        return result;
    }

    private static byte[] ComputeRsRemainder(byte[] data, byte[] divisor)
    {
        byte[] rem = new byte[divisor.Length];
        foreach (byte b in data)
        {
            byte factor = (byte)(b ^ rem[0]);
            Array.Copy(rem, 1, rem, 0, rem.Length - 1);
            rem[^1] = 0;
            for (int i = 0; i < divisor.Length; i++)
            {
                rem[i] ^= GfMul(divisor[i], factor);
            }
        }
        return rem;
    }

    private static byte GfMul(byte x, byte y)
    {
        int z = 0;
        for (int bit = 7; bit >= 0; bit--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> bit) & 1) * x;
        }
        return (byte)z;
    }

    private static void DrawFunctionPatterns(bool[,] m, bool[,] fn, VersionSpec s, int size)
    {
        void SetFn(int r, int c, bool dark)
        {
            m[r, c] = dark;
            fn[r, c] = true;
        }

        // Timing patterns
        for (int i = 0; i < size; i++)
        {
            SetFn(6, i, i % 2 == 0);
            SetFn(i, 6, i % 2 == 0);
        }

        // Finder patterns + separators
        void DrawFinder(int r0, int c0)
        {
            for (int dr = -1; dr <= 7; dr++)
            {
                for (int dc = -1; dc <= 7; dc++)
                {
                    int r = r0 + dr, c = c0 + dc;
                    if (r < 0 || r >= size || c < 0 || c >= size) continue;
                    int dist = Math.Max(Math.Abs(dr - 3), Math.Abs(dc - 3));
                    SetFn(r, c, dist != 2 && dist != 4);
                }
            }
        }
        DrawFinder(0, 0);
        DrawFinder(0, size - 7);
        DrawFinder(size - 7, 0);

        // Alignment patterns
        var centers = s.AlignmentCenters;
        for (int i = 0; i < centers.Length; i++)
        {
            for (int j = 0; j < centers.Length; j++)
            {
                if ((i == 0 && j == 0) ||
                    (i == 0 && j == centers.Length - 1) ||
                    (i == centers.Length - 1 && j == 0))
                    continue;
                int cr = centers[i], cc = centers[j];
                for (int dr = -2; dr <= 2; dr++)
                {
                    for (int dc = -2; dc <= 2; dc++)
                    {
                        SetFn(cr + dr, cc + dc, Math.Max(Math.Abs(dr), Math.Abs(dc)) != 1);
                    }
                }
            }
        }

        // Dark module & reserve format info areas
        SetFn(size - 8, 8, true);
        for (int i = 0; i <= 8; i++)
        {
            if (i != 6)
            {
                fn[8, i] = true;
                fn[i, 8] = true;
            }
        }
        for (int i = 0; i < 8; i++) fn[8, size - 1 - i] = true;
        for (int i = 0; i < 7; i++) fn[size - 1 - i, 8] = true;

        // Version info (v >= 7)
        if (s.Version >= 7)
        {
            int bits = VersionInfoBits[s.Version];
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((bits >> i) & 1) != 0;
                int a = size - 11 + i % 3;
                int b = i / 3;
                SetFn(a, b, bit);
                SetFn(b, a, bit);
            }
        }
    }

    private static void DrawCodewords(bool[,] m, bool[,] fn, byte[] data, int size)
    {
        int i = 0;
        int totalBits = data.Length * 8;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? size - 1 - vert : vert;
                    if (!fn[y, x] && i < totalBits)
                    {
                        m[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
            }
        }
    }

    private static void ApplyMask(bool[,] m, bool[,] fn, int size, int mask)
    {
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                if (fn[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    7 => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    _ => false
                };
                if (invert) m[y, x] = !m[y, x];
            }
        }
    }

    private static void DrawFormatBits(bool[,] m, bool[,] fn, int size, int mask)
    {
        int data = FormatInfoL[mask];

        // First copy around top-left finder: (0,8)..(5,8), (7,8), (8,8), (8,7), (8,5)..(8,0)
        for (int i = 0; i <= 5; i++) m[i, 8] = ((data >> i) & 1) != 0;
        m[7, 8] = ((data >> 6) & 1) != 0;
        m[8, 8] = ((data >> 7) & 1) != 0;
        m[8, 7] = ((data >> 8) & 1) != 0;
        for (int i = 9; i < 15; i++) m[8, 14 - i] = ((data >> i) & 1) != 0;

        // Second copy: top-right (8, size-1)..(8, size-8) and bottom-left (size-7, 8)..(size-1, 8)
        for (int i = 0; i < 8; i++) m[8, size - 1 - i] = ((data >> i) & 1) != 0;
        for (int i = 8; i < 15; i++) m[size - 15 + i, 8] = ((data >> i) & 1) != 0;

        // Always-dark module
        m[size - 8, 8] = true;
    }

    private static int ComputePenalty(bool[,] m, int size)
    {
        int penalty = 0;
        for (int y = 0; y < size; y++)
        {
            int runLen = 1;
            for (int x = 1; x < size; x++)
            {
                if (m[y, x] == m[y, x - 1]) runLen++;
                else
                {
                    if (runLen >= 5) penalty += 3 + (runLen - 5);
                    runLen = 1;
                }
            }
            if (runLen >= 5) penalty += 3 + (runLen - 5);
        }
        for (int x = 0; x < size; x++)
        {
            int runLen = 1;
            for (int y = 1; y < size; y++)
            {
                if (m[y, x] == m[y - 1, x]) runLen++;
                else
                {
                    if (runLen >= 5) penalty += 3 + (runLen - 5);
                    runLen = 1;
                }
            }
            if (runLen >= 5) penalty += 3 + (runLen - 5);
        }
        for (int y = 0; y < size - 1; y++)
        {
            for (int x = 0; x < size - 1; x++)
            {
                bool c = m[y, x];
                if (m[y, x + 1] == c && m[y + 1, x] == c && m[y + 1, x + 1] == c)
                    penalty += 3;
            }
        }
        return penalty;
    }
}
