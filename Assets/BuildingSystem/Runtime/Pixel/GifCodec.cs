using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// GIF 编解码（GIF89a）。像素画本身就是“调色板 + 索引”，与 GIF 格式一一对应：
    /// 每帧写一个 16 色局部调色板，索引 0 作为透明色，帧时长写入图形控制扩展，并循环播放。
    /// 解码支持任意 GIF（全局/局部调色板、交错、各种帧处置方式），输出每帧合成后的 RGBA 图。
    /// </summary>
    public static class GifCodec
    {
        // ================================================================== 编码

        public static byte[] Encode(PixelArt art)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Encoding.ASCII.GetBytes("GIF89a"));
                w.Write((ushort)art.width);
                w.Write((ushort)art.height);
                w.Write((byte)0x00); // 无全局调色板（每帧使用自己的局部调色板）
                w.Write((byte)0);    // 背景色索引
                w.Write((byte)0);    // 像素宽高比

                // 循环播放（NETSCAPE2.0）
                if (art.frames.Count > 1)
                {
                    w.Write(new byte[] { 0x21, 0xFF, 0x0B });
                    w.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
                    w.Write(new byte[] { 0x03, 0x01, 0x00, 0x00, 0x00 });
                }

                foreach (var f in art.frames)
                {
                    // 图形控制扩展：处置方式 2（恢复为背景），透明色 = 索引 0，帧时长（1/100 秒）
                    w.Write(new byte[] { 0x21, 0xF9, 0x04, (2 << 2) | 0x01 });
                    w.Write((ushort)Mathf.Clamp(Mathf.RoundToInt(f.durationMs / 10f), 2, 65535));
                    w.Write((byte)PixelFrame.Transparent);
                    w.Write((byte)0);

                    // 图像描述符 + 16 色局部调色板（size 字段 3 → 2^(3+1) = 16）
                    w.Write((byte)0x2C);
                    w.Write((ushort)0);
                    w.Write((ushort)0);
                    w.Write((ushort)art.width);
                    w.Write((ushort)art.height);
                    w.Write((byte)(0x80 | 3));
                    for (int i = 0; i < PixelFrame.MaxColors; i++)
                    {
                        var c = f.palette[i];
                        w.Write(c.r);
                        w.Write(c.g);
                        w.Write(c.b);
                    }

                    // 像素：GIF 第一行在最上面，像素画行 0 在最下面 → 翻转
                    var indices = new byte[art.width * art.height];
                    for (int y = 0; y < art.height; y++)
                        Array.Copy(f.pixels, (art.height - 1 - y) * art.width, indices, y * art.width, art.width);
                    const int minCodeSize = 4;
                    w.Write((byte)minCodeSize);
                    var lzw = LzwEncode(indices, minCodeSize);
                    for (int i = 0; i < lzw.Length; i += 255)
                    {
                        int n = Math.Min(255, lzw.Length - i);
                        w.Write((byte)n);
                        w.Write(lzw, i, n);
                    }
                    w.Write((byte)0);
                }
                w.Write((byte)0x3B);
                w.Flush();
                return ms.ToArray();
            }
        }

        static byte[] LzwEncode(byte[] data, int minCodeSize)
        {
            int clear = 1 << minCodeSize, eoi = clear + 1;
            var output = new List<byte>(data.Length);
            int bitBuf = 0, bitCount = 0;
            int codeSize = minCodeSize + 1;
            void Emit(int code)
            {
                bitBuf |= code << bitCount;
                bitCount += codeSize;
                while (bitCount >= 8)
                {
                    output.Add((byte)(bitBuf & 0xFF));
                    bitBuf >>= 8;
                    bitCount -= 8;
                }
            }

            var dict = new Dictionary<int, int>();
            int next = eoi + 1;
            Emit(clear);
            if (data.Length == 0)
            {
                Emit(eoi);
                if (bitCount > 0) output.Add((byte)(bitBuf & 0xFF));
                return output.ToArray();
            }
            int prefix = data[0];
            for (int i = 1; i < data.Length; i++)
            {
                int k = data[i];
                int key = (prefix << 8) | k;
                if (dict.TryGetValue(key, out int code))
                {
                    prefix = code;
                    continue;
                }
                Emit(prefix);
                if (next < 4096)
                {
                    dict[key] = next++;
                    // 解码器在读到下一个码之前就已把表扩到 next，所以这里用 > 判断位宽增长
                    if (next > (1 << codeSize) && codeSize < 12) codeSize++;
                }
                else
                {
                    Emit(clear);
                    dict.Clear();
                    next = eoi + 1;
                    codeSize = minCodeSize + 1;
                }
                prefix = k;
            }
            Emit(prefix);
            Emit(eoi);
            if (bitCount > 0) output.Add((byte)(bitBuf & 0xFF));
            return output.ToArray();
        }

        // ================================================================== 解码

        public class DecodedFrame
        {
            /// <summary>合成后的整幅画面，行 0 在最下面（与 Unity 纹理一致）</summary>
            public Color32[] pixels;
            public int delayMs;
        }

        public static List<DecodedFrame> Decode(byte[] data, out int width, out int height)
        {
            var frames = new List<DecodedFrame>();
            int pos = 0;
            string sig = Encoding.ASCII.GetString(data, 0, Math.Min(6, data.Length));
            if (sig != "GIF87a" && sig != "GIF89a") throw new Exception("不是 GIF 文件");
            pos = 6;
            width = U16(data, pos); height = U16(data, pos + 2);
            int flags = data[pos + 4];
            int bgIndex = data[pos + 5];
            pos += 7;
            Color32[] global = null;
            if ((flags & 0x80) != 0)
            {
                int n = 1 << ((flags & 7) + 1);
                global = ReadPalette(data, ref pos, n);
            }

            var canvas = new Color32[width * height]; // 行 0 在最上面（GIF 顺序），最后再翻转
            Color32[] restore = null;
            int delay = 100, transIndex = -1, disposal = 0;

            while (pos < data.Length)
            {
                byte b = data[pos++];
                if (b == 0x3B) break; // 结束
                if (b == 0x21)
                {
                    byte label = data[pos++];
                    if (label == 0xF9 && data[pos] >= 4)
                    {
                        int pf = data[pos + 1];
                        disposal = (pf >> 2) & 7;
                        delay = U16(data, pos + 2) * 10;
                        transIndex = (pf & 1) != 0 ? data[pos + 4] : -1;
                    }
                    SkipBlocks(data, ref pos);
                    continue;
                }
                if (b != 0x2C) break;

                int fx = U16(data, pos), fy = U16(data, pos + 2), fw = U16(data, pos + 4), fh = U16(data, pos + 6);
                int iflags = data[pos + 8];
                pos += 9;
                var palette = global;
                if ((iflags & 0x80) != 0) palette = ReadPalette(data, ref pos, 1 << ((iflags & 7) + 1));
                bool interlaced = (iflags & 0x40) != 0;
                int minCode = data[pos++];
                var lzw = ReadBlocks(data, ref pos);
                var idx = LzwDecode(lzw, minCode, fw * fh);

                if (disposal == 3) restore = (Color32[])canvas.Clone();
                var rows = interlaced ? InterlacedRows(fh) : null;
                for (int r = 0; r < fh; r++)
                {
                    int y = fy + (rows != null ? rows[r] : r);
                    if (y < 0 || y >= height) continue;
                    for (int x = 0; x < fw; x++)
                    {
                        int k = r * fw + x;
                        if (k >= idx.Length) break;
                        int ci = idx[k];
                        if (ci == transIndex || palette == null || ci >= palette.Length) continue;
                        int cx = fx + x;
                        if (cx < 0 || cx >= width) continue;
                        canvas[y * width + cx] = palette[ci];
                    }
                }

                var outPx = new Color32[width * height];
                for (int y = 0; y < height; y++) Array.Copy(canvas, y * width, outPx, (height - 1 - y) * width, width);
                frames.Add(new DecodedFrame { pixels = outPx, delayMs = delay <= 10 ? 100 : delay });

                // 帧处置
                if (disposal == 2)
                {
                    for (int y = fy; y < fy + fh && y < height; y++)
                    for (int x = fx; x < fx + fw && x < width; x++)
                        if (y >= 0 && x >= 0) canvas[y * width + x] = default;
                }
                else if (disposal == 3 && restore != null) canvas = restore;
                delay = 100;
                transIndex = -1;
                disposal = 0;
            }
            return frames;
        }

        static int U16(byte[] d, int p) => d[p] | (d[p + 1] << 8);

        static Color32[] ReadPalette(byte[] d, ref int pos, int n)
        {
            var p = new Color32[n];
            for (int i = 0; i < n; i++, pos += 3) p[i] = new Color32(d[pos], d[pos + 1], d[pos + 2], 255);
            return p;
        }

        static void SkipBlocks(byte[] d, ref int pos)
        {
            while (pos < d.Length)
            {
                int n = d[pos++];
                if (n == 0) return;
                pos += n;
            }
        }

        static byte[] ReadBlocks(byte[] d, ref int pos)
        {
            var ms = new MemoryStream();
            while (pos < d.Length)
            {
                int n = d[pos++];
                if (n == 0) break;
                ms.Write(d, pos, Math.Min(n, d.Length - pos));
                pos += n;
            }
            return ms.ToArray();
        }

        static int[] InterlacedRows(int h)
        {
            var rows = new int[h];
            int r = 0;
            foreach (var (start, step) in new[] { (0, 8), (4, 8), (2, 4), (1, 2) })
                for (int y = start; y < h; y += step) rows[r++] = y;
            return rows;
        }

        static byte[] LzwDecode(byte[] data, int minCodeSize, int pixelCount)
        {
            var output = new byte[pixelCount];
            int outPos = 0;
            int clear = 1 << minCodeSize, eoi = clear + 1;
            int codeSize = minCodeSize + 1, next = eoi + 1;
            var prefix = new int[4096];
            var suffix = new byte[4096];
            var stack = new byte[4097];
            for (int i = 0; i < clear; i++) suffix[i] = (byte)i;

            int bitBuf = 0, bitCount = 0, dp = 0;
            int prev = -1;
            byte first = 0;
            while (outPos < pixelCount)
            {
                while (bitCount < codeSize && dp < data.Length)
                {
                    bitBuf |= data[dp++] << bitCount;
                    bitCount += 8;
                }
                if (bitCount < codeSize) break;
                int code = bitBuf & ((1 << codeSize) - 1);
                bitBuf >>= codeSize;
                bitCount -= codeSize;

                if (code == clear)
                {
                    codeSize = minCodeSize + 1;
                    next = eoi + 1;
                    prev = -1;
                    continue;
                }
                if (code == eoi) break;
                if (prev < 0)
                {
                    output[outPos++] = suffix[code];
                    first = suffix[code];
                    prev = code;
                    continue;
                }

                int cur = code, sp = 0;
                if (code >= next)
                {
                    stack[sp++] = first;
                    cur = prev;
                }
                while (cur >= clear)
                {
                    stack[sp++] = suffix[cur];
                    cur = prefix[cur];
                }
                stack[sp++] = suffix[cur];
                first = suffix[cur];
                while (sp > 0 && outPos < pixelCount) output[outPos++] = stack[--sp];

                if (next < 4096)
                {
                    prefix[next] = prev;
                    suffix[next] = first;
                    next++;
                    if (next == (1 << codeSize) && codeSize < 12) codeSize++;
                }
                prev = code;
            }
            return output;
        }
    }
}
