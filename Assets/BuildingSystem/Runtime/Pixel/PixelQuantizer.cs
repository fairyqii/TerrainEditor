using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// 图片 → 像素画：缩放到画布尺寸（区域平均），再用中位切分把颜色压缩到 15 色（加上固定的透明色共 16 色）。
    /// </summary>
    public static class PixelQuantizer
    {
        /// <summary>alpha 低于此值的像素视为透明</summary>
        public const byte AlphaThreshold = 128;

        /// <summary>
        /// 把任意尺寸的 RGBA 图缩放到 w×h（保持比例居中，空白处透明）。src 行 0 在最下面。
        /// 缩小时对覆盖到的源像素取平均，避免丢失细节。
        /// </summary>
        public static Color32[] Resample(Color32[] src, int sw, int sh, int w, int h, bool keepAspect = true)
        {
            var dst = new Color32[w * h];
            float scale = keepAspect ? Mathf.Min(w / (float)sw, h / (float)sh) : 1f;
            float fw = keepAspect ? sw * scale : w, fh = keepAspect ? sh * scale : h;
            float ox = (w - fw) * 0.5f, oy = (h - fh) * 0.5f;
            float sx = sw / fw, sy = sh / fh;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // 目标像素在源图中覆盖的范围
                float x0 = (x - ox) * sx, x1 = (x + 1 - ox) * sx;
                float y0 = (y - oy) * sy, y1 = (y + 1 - oy) * sy;
                if (x1 <= 0 || y1 <= 0 || x0 >= sw || y0 >= sh) continue;
                int ix0 = Mathf.Clamp(Mathf.FloorToInt(x0), 0, sw - 1), ix1 = Mathf.Clamp(Mathf.CeilToInt(x1) - 1, 0, sw - 1);
                int iy0 = Mathf.Clamp(Mathf.FloorToInt(y0), 0, sh - 1), iy1 = Mathf.Clamp(Mathf.CeilToInt(y1) - 1, 0, sh - 1);
                // 很大的缩小比例时限制采样数量
                int stepX = Mathf.Max(1, (ix1 - ix0 + 1) / 8), stepY = Mathf.Max(1, (iy1 - iy0 + 1) / 8);
                float r = 0, g = 0, b = 0, a = 0, n = 0;
                for (int yy = iy0; yy <= iy1; yy += stepY)
                for (int xx = ix0; xx <= ix1; xx += stepX)
                {
                    var c = src[yy * sw + xx];
                    float wa = c.a / 255f;
                    r += c.r * wa; g += c.g * wa; b += c.b * wa; a += c.a; n++;
                }
                if (n == 0) continue;
                float aw = a / 255f;
                dst[y * w + x] = aw > 0
                    ? new Color32((byte)(r / aw), (byte)(g / aw), (byte)(b / aw), (byte)(a / n))
                    : new Color32(0, 0, 0, 0);
            }
            return dst;
        }

        /// <summary>
        /// 量化成一帧：最多 maxColors（≤15）个不透明颜色 + 透明色。
        /// 返回的帧调色板 [0] 为透明，[1..] 为图中用到的颜色（按使用量从多到少），未使用的位置填灰色占位。
        /// </summary>
        public static PixelFrame Quantize(Color32[] img, int w, int h, int maxColors = PixelFrame.MaxColors - 1)
        {
            maxColors = Mathf.Clamp(maxColors, 1, PixelFrame.MaxColors - 1);
            var frame = new PixelFrame(w, h);

            // 收集不透明像素（按颜色计数，去重以加快中位切分）
            var hist = new Dictionary<int, int>();
            foreach (var c in img)
            {
                if (c.a < AlphaThreshold) continue;
                int key = (c.r << 16) | (c.g << 8) | c.b;
                hist.TryGetValue(key, out int n);
                hist[key] = n + 1;
            }

            var palette = MedianCut(hist, maxColors);
            // 按使用量排序：先把每个像素映射一遍统计
            var lookup = new Dictionary<int, int>();
            int Nearest(int key)
            {
                if (lookup.TryGetValue(key, out int k)) return k;
                int r = (key >> 16) & 255, g = (key >> 8) & 255, b = key & 255;
                int best = 0, bestD = int.MaxValue;
                for (int i = 0; i < palette.Count; i++)
                {
                    var p = palette[i];
                    int dr = r - p.r, dg = g - p.g, db = b - p.b;
                    // 人眼对绿色更敏感：加权距离
                    int d = 2 * dr * dr + 4 * dg * dg + 3 * db * db;
                    if (d < bestD) { bestD = d; best = i; }
                }
                lookup[key] = best;
                return best;
            }

            var raw = new int[img.Length];
            var count = new int[palette.Count];
            for (int i = 0; i < img.Length; i++)
            {
                var c = img[i];
                if (c.a < AlphaThreshold) { raw[i] = -1; continue; }
                raw[i] = Nearest((c.r << 16) | (c.g << 8) | c.b);
                count[raw[i]]++;
            }
            var order = new List<int>();
            for (int i = 0; i < palette.Count; i++) if (count[i] > 0) order.Add(i);
            order.Sort((a, b) => count[b].CompareTo(count[a]));
            var remap = new int[palette.Count];
            for (int k = 0; k < order.Count; k++)
            {
                remap[order[k]] = k + 1;
                frame.palette[k + 1] = palette[order[k]];
            }
            // 没用到的颜色位：灰阶占位，方便玩家改成自己的颜色
            for (int k = order.Count + 1; k < PixelFrame.MaxColors; k++)
            {
                byte v = (byte)(255 * (k - order.Count) / Mathf.Max(1, PixelFrame.MaxColors - order.Count));
                frame.palette[k] = new Color32(v, v, v, 255);
            }
            for (int i = 0; i < raw.Length; i++) frame.pixels[i] = raw[i] < 0 ? (byte)0 : (byte)remap[raw[i]];
            return frame;
        }

        /// <summary>中位切分：每次把像素数×颜色范围最大的盒子沿最长的轴从中位数处切开</summary>
        static List<Color32> MedianCut(Dictionary<int, int> hist, int maxColors)
        {
            var result = new List<Color32>();
            if (hist.Count == 0) return result;
            var all = new List<(int key, int n)>(hist.Count);
            foreach (var kv in hist) all.Add((kv.Key, kv.Value));
            if (all.Count <= maxColors)
            {
                foreach (var (key, _) in all) result.Add(new Color32((byte)(key >> 16), (byte)(key >> 8), (byte)key, 255));
                return result;
            }

            var boxes = new List<List<(int key, int n)>> { all };
            while (boxes.Count < maxColors)
            {
                int bi = -1, axis = 0;
                long bestScore = -1;
                for (int i = 0; i < boxes.Count; i++)
                {
                    if (boxes[i].Count < 2) continue;
                    Range(boxes[i], out int ax, out int range);
                    long pop = 0;
                    foreach (var e in boxes[i]) pop += e.n;
                    long score = range * (long)Math.Sqrt(pop);
                    if (score > bestScore) { bestScore = score; bi = i; axis = ax; }
                }
                if (bi < 0) break;
                var box = boxes[bi];
                int shift = 16 - axis * 8;
                box.Sort((a, b) => ((a.key >> shift) & 255).CompareTo((b.key >> shift) & 255));
                long total = 0, half = 0;
                foreach (var e in box) total += e.n;
                int cut = 0;
                for (; cut < box.Count - 1; cut++)
                {
                    half += box[cut].n;
                    if (half * 2 >= total) break;
                }
                cut = Mathf.Clamp(cut + 1, 1, box.Count - 1);
                boxes[bi] = box.GetRange(0, cut);
                boxes.Add(box.GetRange(cut, box.Count - cut));
            }

            foreach (var box in boxes)
            {
                double r = 0, g = 0, b = 0, n = 0;
                foreach (var (key, cnt) in box)
                {
                    r += ((key >> 16) & 255) * (double)cnt;
                    g += ((key >> 8) & 255) * (double)cnt;
                    b += (key & 255) * (double)cnt;
                    n += cnt;
                }
                result.Add(new Color32((byte)Math.Round(r / n), (byte)Math.Round(g / n), (byte)Math.Round(b / n), 255));
            }
            return result;
        }

        static void Range(List<(int key, int n)> box, out int axis, out int range)
        {
            int rMin = 255, rMax = 0, gMin = 255, gMax = 0, bMin = 255, bMax = 0;
            foreach (var (key, _) in box)
            {
                int r = (key >> 16) & 255, g = (key >> 8) & 255, b = key & 255;
                if (r < rMin) rMin = r; if (r > rMax) rMax = r;
                if (g < gMin) gMin = g; if (g > gMax) gMax = g;
                if (b < bMin) bMin = b; if (b > bMax) bMax = b;
            }
            int dr = (rMax - rMin) * 2, dg = (gMax - gMin) * 4, db = (bMax - bMin) * 3;
            if (dg >= dr && dg >= db) { axis = 1; range = dg; }
            else if (dr >= db) { axis = 0; range = dr; }
            else { axis = 2; range = db; }
        }
    }
}
