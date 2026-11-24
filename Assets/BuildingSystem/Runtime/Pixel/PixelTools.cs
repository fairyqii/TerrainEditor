using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>像素绘图操作（都在一帧的索引数组上进行，坐标原点在左下角）</summary>
    public static class PixelTools
    {
        public static bool In(int w, int h, int x, int y) => x >= 0 && y >= 0 && x < w && y < h;

        /// <summary>方形笔刷：以 (x, y) 为中心、边长 size 的方块</summary>
        public static void Stamp(byte[] px, int w, int h, int x, int y, int size, byte color)
        {
            int r0 = -(size - 1) / 2, r1 = size / 2;
            for (int dy = r0; dy <= r1; dy++)
            for (int dx = r0; dx <= r1; dx++)
            {
                int xx = x + dx, yy = y + dy;
                if (In(w, h, xx, yy)) px[yy * w + xx] = color;
            }
        }

        /// <summary>从 (x0, y0) 画到 (x1, y1)（Bresenham），每个点盖一个笔刷</summary>
        public static void Line(byte[] px, int w, int h, int x0, int y0, int x1, int y1, int size, byte color)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                Stamp(px, w, h, x0, y0, size, color);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        /// <summary>油漆桶：把与 (x, y) 相连（四方向）的同色区域填成 color</summary>
        public static int Fill(byte[] px, int w, int h, int x, int y, byte color)
        {
            if (!In(w, h, x, y)) return 0;
            byte target = px[y * w + x];
            if (target == color) return 0;
            int count = 0;
            var stack = new Stack<int>();
            stack.Push(y * w + x);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (px[i] != target) continue;
                // 横向扫描整段，减少入栈
                int cx = i % w, cy = i / w;
                int l = cx, r = cx;
                while (l > 0 && px[cy * w + l - 1] == target) l--;
                while (r < w - 1 && px[cy * w + r + 1] == target) r++;
                for (int xx = l; xx <= r; xx++)
                {
                    px[cy * w + xx] = color;
                    count++;
                    if (cy > 0 && px[(cy - 1) * w + xx] == target) stack.Push((cy - 1) * w + xx);
                    if (cy < h - 1 && px[(cy + 1) * w + xx] == target) stack.Push((cy + 1) * w + xx);
                }
            }
            return count;
        }

        /// <summary>矩形：filled=false 时只画边框（边框粗细 = 笔刷大小）</summary>
        public static void Rect(byte[] px, int w, int h, int x0, int y0, int x1, int y1, int size, byte color, bool filled)
        {
            int xa = Mathf.Min(x0, x1), xb = Mathf.Max(x0, x1);
            int ya = Mathf.Min(y0, y1), yb = Mathf.Max(y0, y1);
            if (filled)
            {
                for (int y = Mathf.Max(0, ya); y <= Mathf.Min(h - 1, yb); y++)
                for (int x = Mathf.Max(0, xa); x <= Mathf.Min(w - 1, xb); x++)
                    px[y * w + x] = color;
                return;
            }
            size = Mathf.Max(1, size);
            for (int t = 0; t < size; t++)
            {
                int l = xa + t, r = xb - t, b = ya + t, tp = yb - t;
                if (l > r || b > tp) break;
                for (int x = l; x <= r; x++)
                {
                    if (In(w, h, x, b)) px[b * w + x] = color;
                    if (In(w, h, x, tp)) px[tp * w + x] = color;
                }
                for (int y = b; y <= tp; y++)
                {
                    if (In(w, h, l, y)) px[y * w + l] = color;
                    if (In(w, h, r, y)) px[y * w + r] = color;
                }
            }
        }

        /// <summary>帧的 RGBA 图（透明色为 alpha 0）</summary>
        public static Color32[] ToColors(PixelFrame f)
        {
            var c = new Color32[f.pixels.Length];
            for (int i = 0; i < c.Length; i++) c[i] = f.palette[f.pixels[i]];
            return c;
        }

        /// <summary>发光遮罩：发光颜料为原色，其余为黑色（透明色永远不发光）</summary>
        public static Color32[] GlowMask(PixelFrame f)
        {
            var c = new Color32[f.pixels.Length];
            var black = new Color32(0, 0, 0, 255);
            for (int i = 0; i < c.Length; i++)
            {
                int k = f.pixels[i];
                c[i] = k != PixelFrame.Transparent && f.glow[k] ? f.palette[k] : black;
            }
            return c;
        }

        /// <summary>统计每种颜色使用的像素数</summary>
        public static int[] Usage(PixelFrame f)
        {
            var n = new int[PixelFrame.MaxColors];
            foreach (var p in f.pixels) n[p]++;
            return n;
        }
    }
}
