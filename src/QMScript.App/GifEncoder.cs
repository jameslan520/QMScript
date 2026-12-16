using System.Drawing;
using System.IO;

namespace QMScript.App;

/// <summary>
/// 纯托管 GIF89a 编码器：3-3-2 调色板量化 + LZW 压缩，支持多帧与帧延迟。
/// 不依赖 System.Drawing 的多帧 SaveAdd（在 .NET 6+ 上不可靠）。
/// </summary>
public static class GifEncoder
{
    public static bool Encode(string path, IReadOnlyList<Bitmap> frames, int frameDelayMs)
    {
        if (frames.Count == 0) return false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            int w = frames[0].Width, h = frames[0].Height;
            int delay = Math.Max(1, frameDelayMs / 10); // 1/100 秒

            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var bw = new BinaryWriter(fs);

            // GIF89a Header
            WriteAscii(bw, "GIF89a");
            // Logical Screen Descriptor：使用全局 256 色表(3-3-2)
            bw.Write((ushort)w); bw.Write((ushort)h);
            bw.Write((byte)0xF7); // GCT flag=1, color resolution=7, sort=0, GCT size=256
            bw.Write((byte)0); bw.Write((byte)0);
            // Global Color Table: 3-3-2
            for (int i = 0; i < 256; i++)
            {
                int r = (i >> 5) & 0x7, g = (i >> 2) & 0x7, b = i & 0x3;
                bw.Write((byte)(r * 255 / 7));
                bw.Write((byte)(g * 255 / 7));
                bw.Write((byte)(b * 255 / 3));
            }
            // Netscape 循环扩展：无限循环
            WriteAscii(bw, "!\xFF\x0BNETSCAPE2.0\x03\x01\x00\x00\x00");

            foreach (var frame in frames)
            {
                // Graphic Control Extension
                bw.Write((byte)0x21); bw.Write((byte)0xF9); bw.Write((byte)0x04);
                bw.Write((byte)0x00); // disposal=0, no transparent
                bw.Write((ushort)delay);
                bw.Write((byte)0); bw.Write((byte)0);
                // Image Descriptor
                bw.Write((byte)0x2C);
                bw.Write((ushort)0); bw.Write((ushort)0);
                bw.Write((ushort)w); bw.Write((ushort)h);
                bw.Write((byte)0x00); // no local table
                // LZW
                var pixels = Quantize(frame, w, h);
                bw.Write((byte)8); // LZW min code size
                WriteLzw(bw, pixels, 8);
            }
            bw.Write((byte)0x3B); // Trailer
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteAscii(BinaryWriter bw, string s)
    {
        foreach (char c in s) bw.Write((byte)c);
    }

    /// <summary>把帧量化为 3-3-2 的 256 色索引。</summary>
    private static byte[] Quantize(Bitmap bmp, int w, int h)
    {
        var result = new byte[w * h];
        var data = bmp.LockBits(new Rectangle(0, 0, w, h),
            System.Drawing.Imaging.ImageLockMode.ReadOnly,
            System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            unsafe
            {
                byte* p = (byte*)data.Scan0;
                for (int y = 0; y < h; y++)
                {
                    byte* row = p + y * stride;
                    for (int x = 0; x < w; x++)
                    {
                        byte b = row[x * 4], g = row[x * 4 + 1], r = row[x * 4 + 2];
                        int ri = r * 7 / 255, gi = g * 7 / 255, bi = b * 3 / 255;
                        result[y * w + x] = (byte)((ri << 5) | (gi << 2) | bi);
                    }
                }
            }
        }
        finally { bmp.UnlockBits(data); }
        return result;
    }

    /// <summary>GIF LZW 压缩（MSB 打包为 LSB-first 子块流）。</summary>
    private static void WriteLzw(BinaryWriter bw, byte[] pixels, int minCodeSize)
    {
        int clearCode = 1 << minCodeSize;      // 256
        int endCode = clearCode + 1;           // 257
        int codeSize = minCodeSize + 1;        // 9
        int nextCode = endCode + 1;            // 258

        // 字典：(prefix<<8)|byte -> code
        var dict = new Dictionary<int, int>();
        var bitBuf = new BitWriter(bw);

        void ResetDict()
        {
            dict.Clear();
            nextCode = endCode + 1;
            codeSize = minCodeSize + 1;
        }

        bitBuf.Write(clearCode, codeSize);
        int prefix = pixels.Length > 0 ? pixels[0] : 0;
        for (int i = 1; i < pixels.Length; i++)
        {
            int k = pixels[i];
            int key = (prefix << 8) | k;
            if (dict.TryGetValue(key, out int code))
            {
                prefix = code;
            }
            else
            {
                bitBuf.Write(prefix, codeSize);
                if (nextCode < 4096)
                {
                    dict[key] = nextCode++;
                    if (nextCode - 1 == (1 << codeSize) && codeSize < 12) codeSize++;
                }
                else
                {
                    bitBuf.Write(clearCode, codeSize);
                    ResetDict();
                }
                prefix = k;
            }
        }
        bitBuf.Write(prefix, codeSize);
        bitBuf.Write(endCode, codeSize);
        bitBuf.Flush();
    }

    /// <summary>把变长 code 按 LSB-first 写入 GIF 子块（每块≤255字节）。</summary>
    private sealed class BitWriter
    {
        private readonly BinaryWriter _bw;
        private int _curByte;
        private int _bitCount;
        private readonly List<byte> _block = new();

        public BitWriter(BinaryWriter bw) { _bw = bw; }

        public void Write(int code, int bits)
        {
            for (int i = 0; i < bits; i++)
            {
                _curByte |= (code & 1) << _bitCount;
                code >>= 1;
                _bitCount++;
                if (_bitCount == 8)
                {
                    _block.Add((byte)_curByte);
                    _curByte = 0; _bitCount = 0;
                    if (_block.Count == 255) FlushBlock();
                }
            }
        }

        private void FlushBlock()
        {
            if (_block.Count == 0) return;
            _bw.Write((byte)_block.Count);
            foreach (var b in _block) _bw.Write(b);
            _block.Clear();
        }

        public void Flush()
        {
            if (_bitCount > 0) { _block.Add((byte)_curByte); _curByte = 0; _bitCount = 0; }
            FlushBlock();
            _bw.Write((byte)0); // block terminator
        }
    }
}
