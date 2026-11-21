using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>拉伸组件中的一块：C = 拐角，M = 中间模块（按长度拉伸），E = 开放路径的端头</summary>
    public struct SweepPiece
    {
        public char kind;
        /// <summary>块的起点（C 为拐角顶点），世界 2D</summary>
        public Vector2 pos;
        /// <summary>块的朝向（沿边方向）；C 为出边方向</summary>
        public Vector2 dir;
        /// <summary>M / E 的长度（拉伸量）</summary>
        public float length;
        /// <summary>C：进边方向</summary>
        public Vector2 inDir;
        /// <summary>C：两侧各占的长度（≤ 拐角半径）</summary>
        public float c;
    }

    /// <summary>
    /// 沿路径的模块化拉伸：每个拐角放一个 C（半径 0.5），
    /// 每条边去掉两端 C 后的长度 ÷ M 模块长度取整得到 M 的数量，余数平均拉伸到各个 M 上。
    /// </summary>
    public static class Sweeper
    {
        public static List<SweepPiece> Plan(IList<Vector2> path, bool closed, float cRadius, float mLength)
        {
            var list = new List<SweepPiece>();
            int n = path.Count;
            if (n < 2) return list;
            int segs = closed ? n : n - 1;
            mLength = Mathf.Max(0.05f, mLength);

            float SegLen(int s) => Vector2.Distance(path[s], path[(s + 1) % n]);
            Vector2 SegDir(int s) => (path[(s + 1) % n] - path[s]).normalized;

            // 每个顶点占用的拐角长度
            var c = new float[n];
            for (int i = 0; i < n; i++)
            {
                bool hasPrev = closed || i > 0, hasNext = closed || i < n - 1;
                float lim = cRadius;
                if (hasPrev) lim = Mathf.Min(lim, SegLen((i + n - 1) % n) / 2);
                if (hasNext) lim = Mathf.Min(lim, SegLen(i % n) / 2);
                c[i] = lim;
            }

            for (int i = 0; i < n; i++)
            {
                bool interior = closed || (i > 0 && i < n - 1);
                if (interior)
                {
                    list.Add(new SweepPiece { kind = 'C', pos = path[i], dir = SegDir(i % n), inDir = SegDir((i + n - 1) % n), c = c[i] });
                }
                else if (i == 0)
                {
                    list.Add(new SweepPiece { kind = 'E', pos = path[0], dir = SegDir(0), length = c[0] });
                }
                else
                {
                    var d = SegDir(n - 2);
                    list.Add(new SweepPiece { kind = 'E', pos = path[n - 1] - d * c[n - 1], dir = d, length = c[n - 1] });
                }
            }

            for (int s = 0; s < segs; s++)
            {
                var d = SegDir(s);
                float s0 = c[s], s1 = SegLen(s) - c[(s + 1) % n];
                float mid = s1 - s0;
                if (mid < 1e-3f) continue;
                int count = Mathf.Max(1, Mathf.FloorToInt(mid / mLength + 1e-4f));
                float piece = mid / count;
                for (int k = 0; k < count; k++)
                    list.Add(new SweepPiece { kind = 'M', pos = path[s] + d * (s0 + k * piece), dir = d, length = piece });
            }
            return list;
        }

        /// <summary>块的局部坐标系：+X 沿边、+Z 指向室内（外侧为 -Z）、+Y 向上</summary>
        public static Quaternion Rotation(Vector2 dir)
        {
            var n = BuildingOutline.Normal(dir);
            return Quaternion.LookRotation(new Vector3(-n.x, 0, -n.y), Vector3.up);
        }

        /// <summary>把世界方向转到以 dir 为 +X 的局部 2D（x, z）</summary>
        public static Vector2 ToLocal(Vector2 v, Vector2 dir)
        {
            var z = -BuildingOutline.Normal(dir);
            return new Vector2(Vector2.Dot(v, dir), Vector2.Dot(v, z));
        }
    }

    /// <summary>拉伸组件的外观：生成单位长度的 M / E，以及拐角 C</summary>
    public abstract class SweepStyle
    {
        /// <summary>直段（局部 x 从 0 到 1，生成后按长度缩放 X）</summary>
        public abstract void Straight(MeshKit k, bool caps);

        /// <summary>拐角：局部原点为顶点，出边沿 +X，inDir 为进边方向（局部 2D）</summary>
        public abstract void Corner(MeshKit k, Vector2 inDir, float c);

        public Mesh StraightMesh(bool caps)
        {
            var k = new MeshKit();
            Straight(k, caps);
            return k.ToMesh(caps ? "E" : "M");
        }

        public Mesh CornerMesh(Vector2 inDir, float c)
        {
            var k = new MeshKit();
            Corner(k, inDir, c);
            return k.ToMesh("C");
        }
    }

    /// <summary>截面放样样式：截面 (o, y)，o = 向外距离，y = 高度，逆时针</summary>
    public class ProfileSweep : SweepStyle
    {
        readonly List<Vector2> m_Profile;

        public ProfileSweep(List<Vector2> profile)
        {
            m_Profile = profile;
            if (BuildingOutline.SignedArea(m_Profile) < 0) m_Profile.Reverse();
        }

        /// <summary>截面在 base（水平位置）处沿水平方向 h 展开</summary>
        List<Vector3> Section(Vector2 basePos, Vector2 h)
        {
            var l = new List<Vector3>(m_Profile.Count);
            foreach (var p in m_Profile) l.Add(new Vector3(basePos.x + h.x * p.x, p.y, basePos.y + h.y * p.x));
            return l;
        }

        List<Vector3> Outward(Vector2 n)
        {
            var l = new List<Vector3>(m_Profile.Count);
            for (int i = 0; i < m_Profile.Count; i++)
            {
                var e = m_Profile[(i + 1) % m_Profile.Count] - m_Profile[i];
                l.Add(new Vector3(n.x * e.y, -e.x, n.y * e.y));
            }
            return l;
        }

        public override void Straight(MeshKit k, bool caps)
        {
            var n = new Vector2(0, -1);
            var s0 = Section(Vector2.zero, n);
            var s1 = Section(new Vector2(1, 0), n);
            k.Loft(s0, s1, Outward(n));
            if (!caps) return;
            k.Polygon(s0, Vector3.left);
            k.Polygon(s1, Vector3.right);
        }

        public override void Corner(MeshKit k, Vector2 inDir, float c)
        {
            var n1 = BuildingOutline.Normal(inDir);
            var n2 = new Vector2(0, -1);
            var miter = (n1 + n2) / Mathf.Max(0.2f, 1 + Vector2.Dot(n1, n2));
            var sA = Section(-inDir * c, n1);
            var sV = Section(Vector2.zero, miter);
            var sB = Section(new Vector2(c, 0), n2);
            k.Loft(sA, sV, Outward(n1));
            k.Loft(sV, sB, Outward(n2));
        }
    }

    /// <summary>铁艺栏杆：上下横杆 + 竖向栏杆，拐角处立柱</summary>
    public class RailingSweep : SweepStyle
    {
        readonly float m_H, m_T;
        const float Inset = 0.06f;

        public RailingSweep(float height, float thickness)
        {
            m_H = Mathf.Max(0.3f, height);
            m_T = Mathf.Clamp(thickness, 0.02f, 0.15f);
        }

        void Rails(MeshKit k, Vector3 a, Vector3 b)
        {
            var d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            var rot = Quaternion.LookRotation(d.normalized, Vector3.up);
            var mid = (a + b) / 2;
            k.Box(mid + Vector3.up * (m_H - m_T / 2), new Vector3(m_T * 1.4f, m_T, d.magnitude), rot);
            k.Box(mid + Vector3.up * 0.12f, new Vector3(m_T, m_T * 0.8f, d.magnitude), rot);
        }

        public override void Straight(MeshKit k, bool caps)
        {
            var a = new Vector3(0, 0, Inset);
            var b = new Vector3(1, 0, Inset);
            Rails(k, a, b);
            const int count = 7;
            for (int i = 0; i < count; i++)
            {
                float x = (i + 0.5f) / count;
                k.Box(new Vector3(x, (m_H + 0.12f) / 2, Inset), new Vector3(m_T * 0.6f, m_H - 0.12f, m_T * 0.6f), Quaternion.identity);
            }
            if (caps)
            {
                k.Box(new Vector3(0, m_H / 2, Inset), new Vector3(m_T * 2f, m_H, m_T * 2f), Quaternion.identity);
                k.Box(new Vector3(1, m_H / 2, Inset), new Vector3(m_T * 2f, m_H, m_T * 2f), Quaternion.identity);
            }
        }

        public override void Corner(MeshKit k, Vector2 inDir, float c)
        {
            var n1 = BuildingOutline.Normal(inDir);
            var n2 = new Vector2(0, -1);
            var miter = (n1 + n2) / Mathf.Max(0.2f, 1 + Vector2.Dot(n1, n2));
            Vector3 P(Vector2 p, Vector2 n) => new Vector3(p.x - n.x * Inset, 0, p.y - n.y * Inset);
            var v = P(Vector2.zero, miter);
            Rails(k, P(-inDir * c, n1), v);
            Rails(k, v, P(new Vector2(c, 0), n2));
            k.Box(v + Vector3.up * m_H / 2, new Vector3(m_T * 2f, m_H, m_T * 2f), Quaternion.identity);
        }
    }
}
