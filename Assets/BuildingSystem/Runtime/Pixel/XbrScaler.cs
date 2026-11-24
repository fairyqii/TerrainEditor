using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// xBR 2x 像素放大（按 Hyllian 的 xBR level 2 原始规则实现）：
    /// 根据 5x5 邻域判断边缘走向，在斜边处把输出的 2x2 像素与邻居按 1/4、1/2、3/4、7/8 混合，
    /// 缓坡、陡坡、45° 斜边都能变平滑，同时色块内部保持清晰。
    /// 透明像素单独处理：与透明混合只降低 alpha、不混入黑色，边缘不会出现黑边。输入/输出行 0 在最下面。
    /// </summary>
    public static class XbrScaler
    {
        /// <summary>重复放大 times 次（每次 ×2）</summary>
        public static Color32[] Scale(Color32[] src, int w, int h, int times, out int ow, out int oh)
        {
            var cur = src;
            ow = w;
            oh = h;
            for (int i = 0; i < times; i++)
            {
                cur = Scale2x(cur, ow, oh);
                ow *= 2;
                oh *= 2;
            }
            return cur;
        }

        // ------------------------------------------------------------------ 颜色比较与混合

        /// <summary>YUV 加权差（与原版一致：48·|ΔY| + 7·|ΔU| + 6·|ΔV|）；透明与不透明视为差异极大</summary>
        static int Df(Color32 a, Color32 b)
        {
            bool ta = a.a < 128, tb = b.a < 128;
            if (ta || tb) return ta == tb ? 0 : 48 * 255;
            int r = a.r - b.r, g = a.g - b.g, bl = a.b - b.b;
            float y = Mathf.Abs(0.299f * r + 0.587f * g + 0.114f * bl);
            float u = Mathf.Abs(-0.169f * r - 0.331f * g + 0.5f * bl);
            float v = Mathf.Abs(0.5f * r - 0.419f * g - 0.081f * bl);
            return (int)(48f * y + 7f * u + 6f * v);
        }

        static bool Eq(Color32 a, Color32 b) => Df(a, b) < 155;

        static bool Same(Color32 a, Color32 b) =>
            a.a < 128 && b.a < 128 || a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

        /// <summary>dst 向 src 混合 w/256</summary>
        static void Blend(ref Color32 dst, Color32 src, int w)
        {
            float t = w / 256f;
            if (src.a < 128 && dst.a >= 128)
            {
                dst.a = (byte)Mathf.RoundToInt(dst.a * (1 - t));
                return;
            }
            if (dst.a < 128 && src.a >= 128)
            {
                dst = new Color32(src.r, src.g, src.b, (byte)Mathf.RoundToInt(src.a * t + dst.a * (1 - t)));
                return;
            }
            dst = Color32.Lerp(dst, src, t);
        }

        // ------------------------------------------------------------------ 主循环

        static Color32 Px(Color32[] s, int w, int h, int x, int y)
        {
            x = x < 0 ? 0 : x >= w ? w - 1 : x;
            y = y < 0 ? 0 : y >= h ? h - 1 : y;
            return s[y * w + x];
        }

        /// <summary>
        /// 邻域命名（图像坐标，y 向下）：
        ///        A1 B1 C1
        ///     A0 PA PB PC C4
        ///     D0 PD PE PF F4
        ///     G0 PG PH PI I4
        ///        G5 H5 I5
        /// 输出 E[0] 左上、E[1] 右上、E[2] 左下、E[3] 右下。
        /// </summary>
        static Color32[] Scale2x(Color32[] s, int w, int h)
        {
            int ow = w * 2;
            var d = new Color32[ow * h * 2];
            var E = new Color32[4];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // 存储行 0 在最下面：图像坐标“向下”(dy>0) 对应存储 y-dy
                Color32 P(int dx, int dy) => Px(s, w, h, x + dx, y - dy);
                Color32 A1 = P(-1, -2), B1 = P(0, -2), C1 = P(1, -2);
                Color32 A0 = P(-2, -1), PA = P(-1, -1), PB = P(0, -1), PC = P(1, -1), C4 = P(2, -1);
                Color32 D0 = P(-2, 0), PD = P(-1, 0), PE = P(0, 0), PF = P(1, 0), F4 = P(2, 0);
                Color32 G0 = P(-2, 1), PG = P(-1, 1), PH = P(0, 1), PI = P(1, 1), I4 = P(2, 1);
                Color32 G5 = P(-1, 2), H5 = P(0, 2), I5 = P(1, 2);

                E[0] = E[1] = E[2] = E[3] = PE;
                // 四个角：参数按原版的四次旋转调用排列
                Filter(E, PE, PI, PH, PF, PG, PC, PD, PB, F4, I4, H5, I5, 1, 2, 3);
                Filter(E, PE, PC, PF, PB, PI, PA, PH, PD, B1, C1, F4, C4, 0, 3, 1);
                Filter(E, PE, PA, PB, PD, PC, PG, PF, PH, D0, A0, B1, A1, 2, 1, 0);
                Filter(E, PE, PG, PD, PH, PA, PI, PB, PF, H5, G5, D0, G0, 3, 0, 2);

                int ox = x * 2, oy = y * 2;
                d[(oy + 1) * ow + ox] = E[0];
                d[(oy + 1) * ow + ox + 1] = E[1];
                d[oy * ow + ox] = E[2];
                d[oy * ow + ox + 1] = E[3];
            }
            return d;
        }

        /// <summary>xBR 2x 单角规则（以右下角 N3 为例，其余三角为旋转后的同一规则）</summary>
        static void Filter(Color32[] E, Color32 PE, Color32 PI, Color32 PH, Color32 PF, Color32 PG, Color32 PC, Color32 PD, Color32 PB,
            Color32 F4, Color32 I4, Color32 H5, Color32 I5, int n1, int n2, int n3)
        {
            if (Same(PE, PH) || Same(PE, PF)) return;
            int e = Df(PE, PC) + Df(PE, PG) + Df(PI, H5) + Df(PI, F4) + (Df(PH, PF) << 2);
            int i = Df(PH, PD) + Df(PH, I5) + Df(PF, I4) + Df(PF, PB) + (Df(PE, PI) << 2);
            var px = Df(PE, PF) <= Df(PE, PH) ? PF : PH;
            if (e < i && (!Eq(PF, PB) && !Eq(PH, PD) || Eq(PE, PI) && !Eq(PF, I4) && !Eq(PH, I5) || Eq(PE, PG) || Eq(PE, PC)))
            {
                int ke = Df(PF, PG), ki = Df(PH, PC);
                bool ex2 = !Same(PE, PC) && !Same(PB, PC);
                bool ex3 = !Same(PE, PG) && !Same(PD, PG);
                if ((ke << 1) <= ki && ex3 && ke >= (ki << 1) && ex2)
                {
                    Blend(ref E[n3], px, 224);
                    Blend(ref E[n2], px, 64);
                    E[n1] = E[n2];
                }
                else if ((ke << 1) <= ki && ex3)
                {
                    // 缓坡
                    Blend(ref E[n3], px, 192);
                    Blend(ref E[n2], px, 64);
                }
                else if (ke >= (ki << 1) && ex2)
                {
                    // 陡坡
                    Blend(ref E[n3], px, 192);
                    Blend(ref E[n1], px, 64);
                }
                else
                {
                    // 45°
                    Blend(ref E[n3], px, 128);
                }
            }
            else if (e <= i)
            {
                Blend(ref E[n3], px, 128);
            }
        }
    }
}
