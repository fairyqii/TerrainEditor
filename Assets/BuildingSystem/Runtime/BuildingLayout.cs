using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>
    /// 轮廓计算。坐标：建筑底面中心为原点，俯视 x 向右、z 向上（Unity 的 x/z），
    /// 所有轮廓点按逆时针（俯视）排列，第 0 个点为左下角。
    /// </summary>
    public static class BuildingOutline
    {
        /// <summary>根据形状和尺寸生成基点（包围盒中心在原点）</summary>
        public static List<Vector2> Base(BuildingInfo info)
        {
            float W = info.width, D = info.depth;
            switch (info.shape)
            {
                case BuildingShape.LLeft:
                case BuildingShape.LRight:
                {
                    // 矩形 A 在上（宽 W、深 D），矩形 B 在下（宽 WB、深 DB），B 靠左 = 左L，靠右 = 右L
                    float WB = info.widthB, H = info.depth + info.depthB;
                    float xl = -W / 2, xr = W / 2, zb = -H / 2, zt = H / 2, zm = zb + info.depthB;
                    if (info.shape == BuildingShape.LLeft)
                    {
                        float xb = xl + WB;
                        return new List<Vector2> { V(xl, zb), V(xb, zb), V(xb, zm), V(xr, zm), V(xr, zt), V(xl, zt) };
                    }
                    else
                    {
                        float xb = xr - WB;
                        return new List<Vector2> { V(xb, zb), V(xr, zb), V(xr, zt), V(xl, zt), V(xl, zm), V(xb, zm) };
                    }
                }
                case BuildingShape.PentaLeft:
                case BuildingShape.PentaRight:
                {
                    info.SlantLegs(out float cx, out float cz);
                    float xl = -W / 2, xr = W / 2, zb = -D / 2, zt = D / 2;
                    // 左五边形：斜边在右下；右五边形：斜边在左下
                    if (info.shape == BuildingShape.PentaLeft)
                        return new List<Vector2> { V(xl, zb), V(xr - cx, zb), V(xr, zb + cz), V(xr, zt), V(xl, zt) };
                    return new List<Vector2> { V(xl + cx, zb), V(xr, zb), V(xr, zt), V(xl, zt), V(xl, zb + cz) };
                }
                default:
                    return new List<Vector2> { V(-W / 2, -D / 2), V(W / 2, -D / 2), V(W / 2, D / 2), V(-W / 2, D / 2) };
            }
        }

        static Vector2 V(float x, float z) => new Vector2(x, z);

        /// <summary>边方向（单位向量）</summary>
        public static Vector2 Dir(IList<Vector2> p, int i) => (p[(i + 1) % p.Count] - p[i]).normalized;

        /// <summary>逆时针轮廓的外法线</summary>
        public static Vector2 Normal(Vector2 dir) => new Vector2(dir.y, -dir.x);

        public static float SignedArea(IList<Vector2> p)
        {
            float a = 0;
            for (int i = 0; i < p.Count; i++)
            {
                var q = p[(i + 1) % p.Count];
                a += p[i].x * q.y - q.x * p[i].y;
            }
            return a * 0.5f;
        }

        public static bool LineIntersect(Vector2 p1, Vector2 d1, Vector2 p2, Vector2 d2, out Vector2 hit)
        {
            float den = d1.x * d2.y - d1.y * d2.x;
            if (Mathf.Abs(den) < 1e-6f)
            {
                hit = p1;
                return false;
            }
            float t = ((p2.x - p1.x) * d2.y - (p2.y - p1.y) * d2.x) / den;
            hit = p1 + d1 * t;
            return true;
        }

        /// <summary>
        /// 每条边按各自距离向内平移，相邻边求交得到新轮廓。
        /// 边反向或短于 minEdge 时返回 null（缩进过大）。
        /// </summary>
        public static List<Vector2> Inset(IList<Vector2> p, IList<float> inset, float minEdge)
        {
            int n = p.Count;
            var org = new Vector2[n];
            var dir = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                dir[i] = Dir(p, i);
                float d = inset != null && i < inset.Count ? inset[i] : 0;
                org[i] = p[i] - Normal(dir[i]) * d;
            }
            var result = new List<Vector2>(n);
            for (int i = 0; i < n; i++)
            {
                int prev = (i + n - 1) % n;
                if (!LineIntersect(org[prev], dir[prev], org[i], dir[i], out var v)) v = org[i];
                result.Add(v);
            }
            for (int i = 0; i < n; i++)
            {
                var e = result[(i + 1) % n] - result[i];
                if (Vector2.Dot(e, dir[i]) < minEdge) return null;
            }
            return result;
        }

        /// <summary>顶点处的转角（度）：正 = 凸角（左转），负 = 凹角（IC 角）</summary>
        public static float Turn(IList<Vector2> p, int i)
        {
            int n = p.Count;
            var d1 = Dir(p, (i + n - 1) % n);
            var d2 = Dir(p, i);
            return Vector2.SignedAngle(d1, d2);
        }
    }

    /// <summary>一段墙面（某层轮廓的一条边）</summary>
    public class WallEdge
    {
        public int floor, index;
        public Vector2 a, b, dir, normal;
        public float length, baseY, height;

        /// <summary>墙面外表面上的点：u 沿墙（从起点量），v 离本层地面高度</summary>
        public Vector3 Point(float u, float v)
        {
            var p = a + dir * u;
            return new Vector3(p.x, baseY + v, p.y);
        }

        public Vector3 Dir3 => new Vector3(dir.x, 0, dir.y);
        public Vector3 Normal3 => new Vector3(normal.x, 0, normal.y);
        /// <summary>局部 +X 沿墙、+Z 指向室内、+Y 向上</summary>
        public Quaternion Rotation => Quaternion.LookRotation(-Normal3, Vector3.up);
    }

    public class FloorLayout
    {
        public int index;
        public float baseY, height;
        public List<Vector2> poly;
        public List<WallEdge> edges = new List<WallEdge>();
    }

    /// <summary>由建筑信息计算出的布局：各层轮廓、墙面，以及组件摆放的合法性检查</summary>
    public class BuildingLayout
    {
        public const float EdgeMargin = 0.05f;
        public const float MinInsetEdge = 1.2f;

        public BuildingInfo info;
        public BuildingConfig config;
        public List<Vector2> basePoly;
        public FloorLayout[] floors;
        /// <summary>倒角厚度 r（墙面两端各剪掉 r）</summary>
        public float cornerR;
        /// <summary>夹层高度的一半（二楼墙面底部被夹层遮住的部分）</summary>
        public float mezzanineHalf;
        public string error;

        public bool Valid => error == null;

        public static BuildingLayout Build(BuildingInfo info, BuildingConfig cfg)
        {
            var L = new BuildingLayout { info = info, config = cfg };
            info.Sanitize();
            L.basePoly = BuildingOutline.Base(info);
            var corner = cfg.GetOrDefault(info.cornerId, BuildingAssetType.Corner);
            L.cornerR = corner != null ? Mathf.Max(0.01f, corner.sizeM) : 0.25f;
            var mez = info.mezzanineId != 0 ? cfg.Get(info.mezzanineId) : null;
            L.mezzanineHalf = info.floors > 1 ? (mez != null ? mez.sizeN * 0.5f : 0.1f) : 0;

            L.floors = new FloorLayout[info.floors];
            for (int f = 0; f < info.floors; f++)
            {
                var poly = BuildingOutline.Inset(L.basePoly, info.Indents(f), Mathf.Max(MinInsetEdge, 2 * L.cornerR + 0.2f));
                if (poly == null)
                {
                    L.error = $"{f + 1}楼墙面缩进过大";
                    poly = new List<Vector2>(L.basePoly);
                }
                var fl = new FloorLayout { index = f, baseY = info.FloorBase(f), height = info.FloorHeight(f), poly = poly };
                for (int i = 0; i < poly.Count; i++)
                {
                    var a = poly[i];
                    var b = poly[(i + 1) % poly.Count];
                    var d = (b - a).normalized;
                    fl.edges.Add(new WallEdge
                    {
                        floor = f, index = i, a = a, b = b, dir = d, normal = BuildingOutline.Normal(d),
                        length = Vector2.Distance(a, b), baseY = fl.baseY, height = fl.height,
                    });
                }
                L.floors[f] = fl;
            }
            return L;
        }

        public WallEdge Edge(int floor, int edge)
        {
            if (floor < 0 || floor >= floors.Length) return null;
            var e = floors[floor].edges;
            return edge >= 0 && edge < e.Count ? e[edge] : null;
        }

        // ------------------------------------------------------------------ 组件摆放

        public static bool IsOpening(BuildingAssetType t) =>
            t == BuildingAssetType.Door || t == BuildingAssetType.Window || t == BuildingAssetType.Showcase;

        public float UMin => cornerR + EdgeMargin;
        public float UMax(WallEdge e) => e.length - cornerR - EdgeMargin;
        /// <summary>二楼底部被夹层遮住，一楼顶部被夹层遮住</summary>
        public float VMin(int floor) => floor > 0 ? mezzanineHalf : 0;
        public float VMax(int floor) => info.FloorHeight(floor) - (floor == 0 && info.floors > 1 ? mezzanineHalf : 0) - 0.05f;

        /// <summary>组件在墙面上的占据矩形（x=u, y=v）</summary>
        public Rect ItemRect(PlacedItem it)
        {
            var a = config.Get(it.assetId);
            float w = a != null ? a.sizeM : 1, h = a != null ? a.sizeN : 1;
            return new Rect(it.u - w / 2, it.v, w, h);
        }

        /// <summary>把组件位置修正到墙面范围内（门始终贴地）</summary>
        public void Clamp(PlacedItem it)
        {
            var e = Edge(it.floor, it.edge);
            var a = config.Get(it.assetId);
            if (e == null || a == null) return;
            float hw = a.sizeM / 2;
            float u0 = UMin + hw, u1 = UMax(e) - hw;
            it.u = u1 < u0 ? (u0 + u1) / 2 : Mathf.Clamp(it.u, u0, u1);
            float v0 = VMin(it.floor), v1 = VMax(it.floor) - a.sizeN;
            // 门始终贴本层地面（二楼的门贴在楼板之上，通常配合阳台使用）
            if (a.Type == BuildingAssetType.Door) it.v = v0;
            else it.v = v1 < v0 ? v0 : Mathf.Clamp(it.v, v0, v1);
        }

        /// <summary>检查组件能否放在当前位置：不超出墙面、不与同一墙面的其它组件重叠</summary>
        public bool CanPlace(PlacedItem it, out string reason)
        {
            reason = null;
            var e = Edge(it.floor, it.edge);
            var a = config.Get(it.assetId);
            if (e == null || a == null)
            {
                reason = "墙面或资产不存在";
                return false;
            }
            var r = ItemRect(it);
            if (r.xMin < UMin - 1e-3f || r.xMax > UMax(e) + 1e-3f || r.yMin < VMin(it.floor) - 1e-3f || r.yMax > VMax(it.floor) + 1e-3f)
            {
                reason = $"{a.name}（{a.sizeM}×{a.sizeN}）超出墙面范围";
                return false;
            }
            foreach (var o in info.items)
            {
                if (o == it || o.uid == it.uid || o.floor != it.floor || o.edge != it.edge) continue;
                var or = ItemRect(o);
                if (r.xMin < or.xMax - 1e-3f && or.xMin < r.xMax - 1e-3f && r.yMin < or.yMax - 1e-3f && or.yMin < r.yMax - 1e-3f)
                {
                    reason = $"与 {config.Get(o.assetId)?.name} 的占据空间重叠";
                    return false;
                }
            }
            return true;
        }

        /// <summary>为组件找一个空位：优先当前墙面，从左到右扫描；找不到时尝试其它墙面</summary>
        public bool FindFreeSpot(PlacedItem it)
        {
            int edges = floors[Mathf.Clamp(it.floor, 0, floors.Length - 1)].edges.Count;
            for (int k = 0; k < edges; k++)
            {
                int edge = (it.edge + k) % edges;
                var e = Edge(it.floor, edge);
                if (e == null) continue;
                var save = it.edge;
                it.edge = edge;
                for (float u = UMin; u <= UMax(e) + 1e-3f; u += 0.25f)
                {
                    it.u = u + (config.Get(it.assetId)?.sizeM ?? 1) / 2;
                    Clamp(it);
                    if (CanPlace(it, out _)) return true;
                }
                it.edge = save;
            }
            return false;
        }

        /// <summary>在组件当前所在墙面上，从 preferU 开始向两侧交替寻找能放下的位置</summary>
        public bool FindSpotOnEdge(PlacedItem it, float preferU)
        {
            var e = Edge(it.floor, it.edge);
            if (e == null) return false;
            const float step = 0.25f;
            for (int k = 0; ; k++)
            {
                float off = ((k + 1) / 2) * step * (k % 2 == 0 ? 1 : -1);
                if (Mathf.Abs(off) > e.length) return false;
                it.u = preferU + off;
                Clamp(it);
                if (CanPlace(it, out _)) return true;
            }
        }

        /// <summary>结构变化后修正全部组件；放不下的组件会被移除，返回移除数量</summary>
        public int ResolveItems()
        {
            int removed = 0;
            for (int i = 0; i < info.items.Count; i++)
            {
                var it = info.items[i];
                Clamp(it);
                if (CanPlace(it, out _)) continue;
                if (FindFreeSpot(it)) continue;
                info.items.RemoveAt(i--);
                removed++;
            }
            return removed;
        }
    }
}
