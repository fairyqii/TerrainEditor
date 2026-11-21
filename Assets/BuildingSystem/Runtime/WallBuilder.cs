using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>墙面（带洞）与倒角柱的网格生成</summary>
    public static class WallBuilder
    {
        /// <summary>
        /// 墙面网格（墙面局部坐标：+X 沿墙、+Y 向上、+Z 指向室内，外表面在 z=0）。
        /// 墙面从 u0 到 u1、高 h；holes 为要扣掉的洞（x=u, y=v）。
        /// 扣洞方式：按所有洞的边界把墙面横纵切分成网格，去掉落在洞内的格子，再给洞口补上侧面。
        /// </summary>
        public static Mesh BuildWall(float u0, float u1, float h, float thickness, IList<Rect> holes, Vector2 tile, float uvYOffset)
        {
            var kit = new MeshKit();
            if (u1 - u0 < 1e-3f || h < 1e-3f) return kit.ToMesh("Wall");

            var clipped = new List<Rect>();
            foreach (var r in holes)
            {
                float x0 = Mathf.Max(r.xMin, u0), x1 = Mathf.Min(r.xMax, u1);
                float y0 = Mathf.Max(r.yMin, 0), y1 = Mathf.Min(r.yMax, h);
                if (x1 - x0 > 1e-3f && y1 - y0 > 1e-3f) clipped.Add(Rect.MinMaxRect(x0, y0, x1, y1));
            }

            var xs = new List<float> { u0, u1 };
            var ys = new List<float> { 0, h };
            foreach (var r in clipped)
            {
                xs.Add(r.xMin); xs.Add(r.xMax);
                ys.Add(r.yMin); ys.Add(r.yMax);
            }
            Unique(xs);
            Unique(ys);

            Vector2 UV(float x, float y) => new Vector2(x / tile.x, (y + uvYOffset) / tile.y);
            float t = thickness;
            for (int i = 0; i + 1 < xs.Count; i++)
            for (int j = 0; j + 1 < ys.Count; j++)
            {
                float x0 = xs[i], x1 = xs[i + 1], y0 = ys[j], y1 = ys[j + 1];
                var c = new Vector2((x0 + x1) / 2, (y0 + y1) / 2);
                if (clipped.Exists(r => r.Contains(c))) continue;
                var uv = new[] { UV(x0, y0), UV(x1, y0), UV(x1, y1), UV(x0, y1) };
                // 外表面（朝外 -Z）与内表面（朝内 +Z）
                kit.Quad(new Vector3(x0, y0, 0), new Vector3(x1, y0, 0), new Vector3(x1, y1, 0), new Vector3(x0, y1, 0), Vector3.back, 0, uv);
                kit.Quad(new Vector3(x0, y0, t), new Vector3(x1, y0, t), new Vector3(x1, y1, t), new Vector3(x0, y1, t), Vector3.forward, 1);
            }

            // 洞口侧面
            foreach (var r in clipped)
            {
                Reveal(kit, new Vector3(r.xMin, r.yMin, 0), new Vector3(r.xMin, r.yMax, 0), t, Vector3.right);
                Reveal(kit, new Vector3(r.xMax, r.yMin, 0), new Vector3(r.xMax, r.yMax, 0), t, Vector3.left);
                if (r.yMin > 1e-3f) Reveal(kit, new Vector3(r.xMin, r.yMin, 0), new Vector3(r.xMax, r.yMin, 0), t, Vector3.up);
                if (r.yMax < h - 1e-3f) Reveal(kit, new Vector3(r.xMin, r.yMax, 0), new Vector3(r.xMax, r.yMax, 0), t, Vector3.down);
            }

            // 墙顶
            kit.Quad(new Vector3(u0, h, 0), new Vector3(u1, h, 0), new Vector3(u1, h, t), new Vector3(u0, h, t), Vector3.up, 1);
            return kit.ToMesh("Wall");
        }

        static void Reveal(MeshKit kit, Vector3 a, Vector3 b, float t, Vector3 normal)
        {
            var z = new Vector3(0, 0, t);
            kit.Quad(a, b, b + z, a + z, normal, 1);
        }

        static void Unique(List<float> l)
        {
            l.Sort();
            for (int i = l.Count - 1; i > 0; i--)
                if (l[i] - l[i - 1] < 1e-4f) l.RemoveAt(i);
        }

        // ------------------------------------------------------------------ 倒角柱

        /// <summary>
        /// 倒角柱的俯视截面（世界 2D 坐标）。V 为轮廓顶点，d1/d2 为进/出边方向（逆时针轮廓）。
        /// r = 倒角厚度（两侧墙面各剪掉 r），p = 凸出墙面外侧的距离，t = 墙厚。
        /// 适用于 90° 凸角、IC 凹角、135° 角等任意转角。
        /// </summary>
        public static List<Vector2> CornerFootprint(Vector2 V, Vector2 d1, Vector2 d2, float r, float p, float t)
        {
            var n1 = BuildingOutline.Normal(d1);
            var n2 = BuildingOutline.Normal(d2);
            var ao = V - d1 * r + n1 * p;
            var ai = V - d1 * r - n1 * t;
            var bo = V + d2 * r + n2 * p;
            var bi = V + d2 * r - n2 * t;
            if (!BuildingOutline.LineIntersect(V + n1 * p, d1, V + n2 * p, d2, out var o)) o = V + n1 * p;
            if (!BuildingOutline.LineIntersect(V - n1 * t, d1, V - n2 * t, d2, out var i)) i = V - n1 * t;
            return new List<Vector2> { ai, ao, o, bo, bi, i };
        }

        /// <summary>世界 2D → 倒角局部坐标（原点在顶点，+X 沿出边，+Z 指向室内）</summary>
        public static List<Vector2> ToCornerLocal(List<Vector2> pts, Vector2 V, Vector2 d2)
        {
            var z = -BuildingOutline.Normal(d2);
            return pts.ConvertAll(p => new Vector2(Vector2.Dot(p - V, d2), Vector2.Dot(p - V, z)));
        }

        /// <summary>单位高度的倒角柱（竖直拉伸时缩放 Y）。style 1 = 上下加装饰带</summary>
        public static Mesh BuildCorner(List<Vector2> localFp, int style)
        {
            var kit = new MeshKit();
            kit.Prism(localFp, 0, 1);
            if (style == 1)
            {
                var fp = new List<Vector2>(localFp);
                if (BuildingOutline.SignedArea(fp) < 0) fp.Reverse();
                var outer = BuildingOutline.Inset(fp, Filled(fp.Count, -0.03f), 0);
                if (outer != null)
                {
                    kit.Prism(outer, 0, 0.06f, 1);
                    kit.Prism(outer, 0.94f, 1, 1);
                }
            }
            return kit.ToMesh("Corner");
        }

        static List<float> Filled(int n, float v)
        {
            var l = new List<float>(n);
            for (int i = 0; i < n; i++) l.Add(v);
            return l;
        }
    }
}
