using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>程序化网格构建工具：平面法线、自动修正三角形朝向、多子网格</summary>
    public class MeshKit
    {
        readonly List<Vector3> m_V = new List<Vector3>();
        readonly List<Vector3> m_N = new List<Vector3>();
        readonly List<Vector2> m_UV = new List<Vector2>();
        readonly List<List<int>> m_Sub = new List<List<int>>();

        public int VertexCount => m_V.Count;

        List<int> Sub(int i)
        {
            while (m_Sub.Count <= i) m_Sub.Add(new List<int>());
            return m_Sub[i];
        }

        /// <summary>按法线主方向自动生成平面 UV（单位：米）</summary>
        static Vector2 AutoUV(Vector3 p, Vector3 n)
        {
            var a = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
            if (a.y >= a.x && a.y >= a.z) return new Vector2(p.x, p.z);
            if (a.x >= a.z) return new Vector2(p.z, p.y);
            return new Vector2(p.x, p.y);
        }

        /// <summary>三角形，自动调整顶点顺序使正面朝向 normal</summary>
        public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 normal, int sub = 0)
        {
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0) (b, c) = (c, b);
            int i = m_V.Count;
            normal = normal.normalized;
            foreach (var p in new[] { a, b, c })
            {
                m_V.Add(p);
                m_N.Add(normal);
                m_UV.Add(AutoUV(p, normal));
            }
            var s = Sub(sub);
            s.Add(i);
            s.Add(i + 1);
            s.Add(i + 2);
        }

        /// <summary>四边形（a b c d 为环绕顺序），可指定 UV</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, int sub = 0, Vector2[] uv = null)
        {
            normal = normal.normalized;
            bool flip = Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0;
            int i = m_V.Count;
            var pts = new[] { a, b, c, d };
            for (int k = 0; k < 4; k++)
            {
                m_V.Add(pts[k]);
                m_N.Add(normal);
                m_UV.Add(uv != null ? uv[k] : AutoUV(pts[k], normal));
            }
            var s = Sub(sub);
            if (!flip) s.AddRange(new[] { i, i + 1, i + 2, i, i + 2, i + 3 });
            else s.AddRange(new[] { i, i + 2, i + 1, i, i + 3, i + 2 });
        }

        /// <summary>任意简单多边形（可凹），投影到 normal 所在平面做耳切三角化</summary>
        public void Polygon(IList<Vector3> loop, Vector3 normal, int sub = 0)
        {
            if (loop.Count < 3) return;
            // 投影坐标系
            var n = normal.normalized;
            var t = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            var bt = Vector3.Cross(n, t);
            var p2 = new List<Vector2>(loop.Count);
            foreach (var p in loop) p2.Add(new Vector2(Vector3.Dot(p, t), Vector3.Dot(p, bt)));
            foreach (var tri in Triangulate(p2))
                Tri(loop[tri.x], loop[tri.y], loop[tri.z], n, sub);
        }

        /// <summary>竖直拉伸的棱柱：footprint 为俯视多边形（x,z），从 y0 拉伸到 y1</summary>
        public void Prism(IList<Vector2> fp, float y0, float y1, int sub = 0, bool top = true, bool bottom = true)
        {
            int n = fp.Count;
            float area = BuildingOutline.SignedArea(fp);
            for (int i = 0; i < n; i++)
            {
                var a = fp[i];
                var b = fp[(i + 1) % n];
                var d = (b - a).normalized;
                var out2 = area >= 0 ? new Vector2(d.y, -d.x) : new Vector2(-d.y, d.x);
                Quad(new Vector3(a.x, y0, a.y), new Vector3(b.x, y0, b.y), new Vector3(b.x, y1, b.y), new Vector3(a.x, y1, a.y),
                    new Vector3(out2.x, 0, out2.y), sub);
            }
            var loopTop = new List<Vector3>();
            var loopBot = new List<Vector3>();
            foreach (var p in fp)
            {
                loopTop.Add(new Vector3(p.x, y1, p.y));
                loopBot.Add(new Vector3(p.x, y0, p.y));
            }
            if (top) Polygon(loopTop, Vector3.up, sub);
            if (bottom) Polygon(loopBot, Vector3.down, sub);
        }

        /// <summary>长方体（中心、尺寸、旋转）</summary>
        public void Box(Vector3 center, Vector3 size, Quaternion rot, int sub = 0)
        {
            var h = size * 0.5f;
            Vector3 P(float x, float y, float z) => center + rot * new Vector3(x * h.x, y * h.y, z * h.z);
            var X = rot * Vector3.right;
            var Y = rot * Vector3.up;
            var Z = rot * Vector3.forward;
            Quad(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), X, sub);
            Quad(P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), -X, sub);
            Quad(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), Y, sub);
            Quad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), -Y, sub);
            Quad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), Z, sub);
            Quad(P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1), -Z, sub);
        }

        public void Box(Vector3 center, Vector3 size, int sub = 0) => Box(center, size, Quaternion.identity, sub);

        /// <summary>
        /// 截面放样：沿两个截面之间连接侧面。section0/section1 为同一闭合截面在两端的位置，
        /// outward[i] 为截面第 i 条边的朝外方向。
        /// </summary>
        public void Loft(IList<Vector3> s0, IList<Vector3> s1, IList<Vector3> outward, int sub = 0)
        {
            int n = s0.Count;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Quad(s0[i], s0[j], s1[j], s1[i], outward[i], sub);
            }
        }

        /// <summary>低多边形球（装饰物用）</summary>
        public void Sphere(Vector3 center, float radius, int sub = 0, int seg = 8)
        {
            int rings = seg / 2;
            for (int r = 0; r < rings; r++)
            {
                float t0 = Mathf.PI * r / rings, t1 = Mathf.PI * (r + 1) / rings;
                for (int s = 0; s < seg; s++)
                {
                    float p0 = 2 * Mathf.PI * s / seg, p1 = 2 * Mathf.PI * (s + 1) / seg;
                    Vector3 P(float t, float p) => center + radius * new Vector3(Mathf.Sin(t) * Mathf.Cos(p), Mathf.Cos(t), Mathf.Sin(t) * Mathf.Sin(p));
                    var a = P(t0, p0);
                    var b = P(t0, p1);
                    var c = P(t1, p1);
                    var d = P(t1, p0);
                    var nrm = ((a + b + c + d) * 0.25f - center).normalized;
                    if (r == 0) Tri(a, c, d, nrm, sub);
                    else if (r == rings - 1) Tri(a, b, c, nrm, sub);
                    else Quad(a, b, c, d, nrm, sub);
                }
            }
        }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            if (m_V.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(m_V);
            m.SetNormals(m_N);
            m.SetUVs(0, m_UV);
            m.subMeshCount = Mathf.Max(1, m_Sub.Count);
            for (int i = 0; i < m_Sub.Count; i++) m.SetTriangles(m_Sub[i], i);
            m.RecalculateBounds();
            return m;
        }

        // ------------------------------------------------------------------ 耳切三角化

        public static List<Vector3Int> Triangulate(IList<Vector2> pts)
        {
            var result = new List<Vector3Int>();
            int n = pts.Count;
            if (n < 3) return result;
            var idx = new List<int>(n);
            bool ccw = BuildingOutline.SignedArea(pts) > 0;
            for (int i = 0; i < n; i++) idx.Add(ccw ? i : n - 1 - i);

            int guard = 0;
            while (idx.Count > 3 && guard++ < 10000)
            {
                bool clipped = false;
                for (int i = 0; i < idx.Count; i++)
                {
                    int ia = idx[(i + idx.Count - 1) % idx.Count], ib = idx[i], ic = idx[(i + 1) % idx.Count];
                    Vector2 a = pts[ia], b = pts[ib], c = pts[ic];
                    if (Cross(b - a, c - b) <= 1e-7f) continue; // 凹顶点
                    bool inside = false;
                    foreach (int k in idx)
                    {
                        if (k == ia || k == ib || k == ic) continue;
                        if (InTri(pts[k], a, b, c)) { inside = true; break; }
                    }
                    if (inside) continue;
                    result.Add(new Vector3Int(ia, ib, ic));
                    idx.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped) break; // 退化多边形
            }
            if (idx.Count == 3) result.Add(new Vector3Int(idx[0], idx[1], idx[2]));
            return result;
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
            return d1 >= -1e-6f && d2 >= -1e-6f && d3 >= -1e-6f;
        }
    }
}
