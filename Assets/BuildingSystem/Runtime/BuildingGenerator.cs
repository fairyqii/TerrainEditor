using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>挂在生成物体上的标记，用于点击选择</summary>
    public class BuildingPart : MonoBehaviour
    {
        public enum Kind { Wall, Item }

        public Kind kind;
        public int floor;
        public int edge;
        public int uid;
    }

    /// <summary>
    /// 建筑生成器：根据 BuildingInfo 生成墙面（扣洞）、倒角、屋顶、夹层、踢脚线、阳台、门窗和装饰物。
    /// 原点为建筑底面中心。
    /// </summary>
    public class BuildingGenerator : MonoBehaviour
    {
        public BuildingInfo info = new BuildingInfo();
        public BuildingConfig config;

        public BuildingLayout Layout { get; private set; }
        public int LastRemovedItems { get; private set; }

        readonly List<Mesh> m_Meshes = new List<Mesh>();
        readonly Dictionary<string, Mesh> m_Cache = new Dictionary<string, Mesh>();
        readonly Dictionary<int, GameObject> m_Items = new Dictionary<int, GameObject>();
        readonly Dictionary<int, GameObject> m_Walls = new Dictionary<int, GameObject>();

        static int WallKey(int floor, int edge) => floor * 1000 + edge;

        float T => BuildingConfig.WallThickness;

        public GameObject ItemObject(int uid) => m_Items.TryGetValue(uid, out var g) ? g : null;

        public Pixel.LedScreen ItemScreen(int uid)
        {
            var go = ItemObject(uid);
            return go != null ? go.GetComponent<Pixel.LedScreen>() : null;
        }

        void OnDestroy() => ClearMeshes();

        void ClearMeshes()
        {
            foreach (var m in m_Meshes)
                if (m) Destroy(m);
            m_Meshes.Clear();
            m_Cache.Clear();
        }

        Mesh Keep(Mesh m)
        {
            m_Meshes.Add(m);
            return m;
        }

        Mesh Cached(string key, System.Func<Mesh> make)
        {
            if (!m_Cache.TryGetValue(key, out var m) || !m)
            {
                m = Keep(make());
                m_Cache[key] = m;
            }
            return m;
        }

        // ================================================================== 生成

        /// <summary>重新生成整栋建筑；resolveItems=true 时修正（或移除）放不下的组件</summary>
        public void Rebuild(bool resolveItems = true)
        {
            config ??= BuildingConfig.Load();
            // Destroy 延迟到帧末执行：先移出层级，避免下面按名字找到旧节点
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var c = transform.GetChild(i);
                c.SetParent(null, false);
                Destroy(c.gameObject);
            }
            ClearMeshes();
            m_Items.Clear();
            m_Walls.Clear();

            info.ValidateStyles(config);
            var L = Layout = BuildingLayout.Build(info, config);
            LastRemovedItems = resolveItems ? L.ResolveItems() : 0;

            BuildWalls(L);
            BuildCorners(L);
            BuildSlabAndMezzanine(L);
            BuildRoof(L);
            BuildBaseboard(L);
            BuildBalcony(L);
            BuildItems(L);
        }

        Transform Group(string name)
        {
            var t = transform.Find(name);
            if (t) return t;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            return go.transform;
        }

        GameObject Part(Transform parent, string name, Mesh mesh, Material[] mats, Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            // 材质数量与子网格数量一致，避免多出的材质重复绘制最后一个子网格
            int n = Mathf.Max(1, mesh.subMeshCount);
            var use = new Material[n];
            for (int i = 0; i < n; i++) use[i] = mats[Mathf.Min(i, mats.Length - 1)];
            mr.sharedMaterials = use;
            return go;
        }

        // ------------------------------------------------------------------ 墙面

        void BuildWalls(BuildingLayout L)
        {
            var root = Group("墙面");
            foreach (var fl in L.floors)
            {
                var wp = config.GetOrDefault(info.wallpaperIds[fl.index], BuildingAssetType.Wallpaper);
                var mats = new[] { BuildingStyles.Wallpaper(wp), BuildingStyles.Interior };
                foreach (var e in fl.edges)
                {
                    var mesh = Keep(WallMesh(L, e));
                    var go = Part(root, $"墙面_{fl.index + 1}F_{e.index + 1}", mesh, mats, e.Point(0, 0), e.Rotation, Vector3.one);
                    go.AddComponent<MeshCollider>().sharedMesh = mesh;
                    var tag = go.AddComponent<BuildingPart>();
                    tag.kind = BuildingPart.Kind.Wall;
                    tag.floor = fl.index;
                    tag.edge = e.index;
                    m_Walls[WallKey(fl.index, e.index)] = go;
                }
            }
        }

        Mesh WallMesh(BuildingLayout L, WallEdge e)
        {
            var wp = config.GetOrDefault(info.wallpaperIds[e.floor], BuildingAssetType.Wallpaper);
            var tile = wp != null ? new Vector2(Mathf.Max(0.1f, wp.sizeM), Mathf.Max(0.1f, wp.sizeN)) : Vector2.one;
            var holes = new List<Rect>();
            foreach (var it in info.items)
            {
                var a = config.Get(it.assetId);
                if (it.floor == e.floor && it.edge == e.index && a != null && BuildingLayout.IsOpening(a.Type))
                    holes.Add(L.ItemRect(it));
            }
            return WallBuilder.BuildWall(L.cornerR, e.length - L.cornerR, e.height, T, holes, tile, e.baseY);
        }

        /// <summary>只重新生成一面墙（拖动门窗时更新洞口，避免整栋重建）</summary>
        public void RefreshWall(int floor, int edge)
        {
            var e = Layout?.Edge(floor, edge);
            if (e == null || !m_Walls.TryGetValue(WallKey(floor, edge), out var go) || !go) return;
            var mf = go.GetComponent<MeshFilter>();
            var old = mf.sharedMesh;
            var mesh = Keep(WallMesh(Layout, e));
            mf.sharedMesh = mesh;
            go.GetComponent<MeshCollider>().sharedMesh = mesh;
            if (old)
            {
                m_Meshes.Remove(old);
                Destroy(old);
            }
        }

        /// <summary>只更新组件物体的位置（拖动时使用）</summary>
        public void RefreshItemTransform(PlacedItem it)
        {
            var go = ItemObject(it.uid);
            var e = Layout?.Edge(it.floor, it.edge);
            if (!go || e == null) return;
            go.transform.localPosition = e.Point(it.u, it.v);
            go.transform.localRotation = e.Rotation;
            var tag = go.GetComponent<BuildingPart>();
            tag.floor = it.floor;
            tag.edge = it.edge;
        }

        // ------------------------------------------------------------------ 倒角（竖直拉伸）

        void BuildCorners(BuildingLayout L)
        {
            var root = Group("倒角");
            var a = config.GetOrDefault(info.cornerId, BuildingAssetType.Corner);
            if (a == null) return;
            var mats = new[] { BuildingStyles.Mat(a.Color), BuildingStyles.Mat(a.Color * 0.75f + new Color(0, 0, 0, 0.25f)) };
            float p = Mathf.Clamp(a.param, 0, 0.2f);
            foreach (var fl in L.floors)
            {
                var poly = fl.poly;
                int n = poly.Count;
                for (int i = 0; i < n; i++)
                {
                    var d1 = BuildingOutline.Dir(poly, (i + n - 1) % n);
                    var d2 = BuildingOutline.Dir(poly, i);
                    float turn = Vector2.SignedAngle(d1, d2);
                    int interior = Mathf.RoundToInt(180 - turn);
                    string key = $"corner_{a.id}_{Mathf.RoundToInt(turn)}";
                    var fp = WallBuilder.ToCornerLocal(WallBuilder.CornerFootprint(poly[i], d1, d2, L.cornerR, p, T), poly[i], d2);
                    var mesh = Cached(key, () => WallBuilder.BuildCorner(fp, a.style));
                    string kind = turn < 0 ? "IC" : interior.ToString();
                    Part(root, $"倒角_{fl.index + 1}F_{i + 1}_{kind}", mesh, mats,
                        new Vector3(poly[i].x, fl.baseY, poly[i].y), Sweeper.Rotation(d2), new Vector3(1, fl.height, 1));
                }
            }
        }

        // ------------------------------------------------------------------ 拉伸组件（C + M）

        void BuildSweep(Transform root, BuildingAssetRow a, IList<Vector2> path, bool closed, float y)
        {
            var style = BuildingStyles.Sweep(a, T);
            var mats = new[] { BuildingStyles.Mat(a.Color) };
            int ci = 0, mi = 0;
            foreach (var pc in Sweeper.Plan(path, closed, BuildingConfig.CRadius, a.sizeM))
            {
                var pos = new Vector3(pc.pos.x, y, pc.pos.y);
                var rot = Sweeper.Rotation(pc.dir);
                switch (pc.kind)
                {
                    case 'C':
                    {
                        var inLocal = Sweeper.ToLocal(pc.inDir, pc.dir);
                        string key = $"C_{a.id}_{Mathf.RoundToInt(Vector2.SignedAngle(pc.inDir, pc.dir))}_{pc.c:F2}";
                        var mesh = Cached(key, () => style.CornerMesh(inLocal, pc.c));
                        Part(root, $"C_{++ci}", mesh, mats, pos, rot, Vector3.one);
                        break;
                    }
                    case 'M':
                        Part(root, $"M_{++mi}", Cached($"M_{a.id}", () => style.StraightMesh(false)), mats, pos, rot, new Vector3(pc.length, 1, 1));
                        break;
                    default:
                        Part(root, "E", Cached($"E_{a.id}", () => style.StraightMesh(true)), mats, pos, rot, new Vector3(pc.length, 1, 1));
                        break;
                }
            }
        }

        void Cap(Transform root, string name, IList<Vector2> poly, float y0, float y1, Material mat)
        {
            var k = new MeshKit();
            k.Prism(poly, y0, y1);
            Part(root, name, Keep(k.ToMesh(name)), new[] { mat }, Vector3.zero, Quaternion.identity, Vector3.one);
        }

        void BuildRoof(BuildingLayout L)
        {
            var a = config.GetOrDefault(info.roofId, BuildingAssetType.Roof);
            if (a == null) return;
            var root = Group("屋顶");
            var top = L.floors[L.floors.Length - 1];
            float y = info.TotalHeight;
            BuildSweep(root, a, top.poly, true, y);
            float capH = BuildingStyles.RoofCapHeight(a);
            Cap(root, "屋顶面", top.poly, y, y + capH, BuildingStyles.Mat(a.Color * 0.85f + new Color(0, 0, 0, 0.15f)));
        }

        void BuildSlabAndMezzanine(BuildingLayout L)
        {
            if (info.floors < 2) return;
            float y = info.FloorBase(1);
            var a = info.mezzanineId != 0 ? config.Get(info.mezzanineId) : null;
            if (a != null)
            {
                var root = Group("夹层");
                BuildSweep(root, a, L.basePoly, true, y);
                Cap(Group("楼板"), "二楼楼板", L.basePoly, y - 0.1f, y + L.mezzanineHalf - 0.01f, BuildingStyles.Slab);
            }
            else
            {
                // 夹层被删除时保留楼板
                Cap(Group("楼板"), "二楼楼板", L.basePoly, y - 0.08f, y + 0.08f, BuildingStyles.Slab);
            }
        }

        /// <summary>阳台围栏的地面高度（楼板顶面）</summary>
        float BalconyFloorY(BuildingLayout L) =>
            info.FloorBase(1) + (info.mezzanineId != 0 && config.Get(info.mezzanineId) != null ? L.mezzanineHalf - 0.01f : 0.08f);

        void BuildBaseboard(BuildingLayout L)
        {
            if (info.baseboardId == 0) return;
            var a = config.Get(info.baseboardId);
            if (a == null) return;
            var root = Group("踢脚线");
            var fl = L.floors[0];
            // 门、落地橱窗处断开
            var breaks = new List<Vector3>(); // (edge, u0, u1)
            foreach (var it in info.items)
            {
                var ia = config.Get(it.assetId);
                if (it.floor != 0 || ia == null || !BuildingLayout.IsOpening(ia.Type) || it.v >= a.sizeN) continue;
                var r = L.ItemRect(it);
                breaks.Add(new Vector3(it.edge, r.xMin - 0.02f, r.xMax + 0.02f));
            }
            foreach (var (path, closed) in BreakPath(fl.poly, breaks))
                BuildSweep(root, a, path, closed, 0);
        }

        /// <summary>把闭合轮廓在若干区间处断开，返回剩余的路径</summary>
        public static List<(List<Vector2>, bool)> BreakPath(IList<Vector2> poly, List<Vector3> breaks)
        {
            var result = new List<(List<Vector2>, bool)>();
            int n = poly.Count;
            if (breaks.Count == 0)
            {
                result.Add((new List<Vector2>(poly), true));
                return result;
            }
            var cum = new float[n + 1];
            for (int i = 0; i < n; i++) cum[i + 1] = cum[i] + Vector2.Distance(poly[i], poly[(i + 1) % n]);
            float P = cum[n];

            var iv = new List<Vector2>();
            foreach (var b in breaks)
            {
                int e = (int)b.x;
                float len = cum[e + 1] - cum[e];
                iv.Add(new Vector2(cum[e] + Mathf.Clamp(b.y, 0, len), cum[e] + Mathf.Clamp(b.z, 0, len)));
            }
            iv.Sort((x, y) => x.x.CompareTo(y.x));
            for (int i = iv.Count - 1; i > 0; i--)
            {
                if (iv[i].x > iv[i - 1].y) continue;
                iv[i - 1] = new Vector2(iv[i - 1].x, Mathf.Max(iv[i - 1].y, iv[i].y));
                iv.RemoveAt(i);
            }

            Vector2 At(float t)
            {
                t = Mathf.Repeat(t, P);
                for (int i = 0; i < n; i++)
                    if (t <= cum[i + 1] + 1e-5f) return Vector2.Lerp(poly[i], poly[(i + 1) % n], (t - cum[i]) / Mathf.Max(1e-5f, cum[i + 1] - cum[i]));
                return poly[0];
            }

            for (int k = 0; k < iv.Count; k++)
            {
                float a = iv[k].y, b = k + 1 < iv.Count ? iv[k + 1].x : iv[0].x + P;
                if (b - a < 0.05f) continue;
                var path = new List<Vector2> { At(a) };
                for (int rep = 0; rep < 2; rep++)
                for (int i = 0; i < n; i++)
                {
                    float t = cum[i] + rep * P;
                    if (t > a + 1e-4f && t < b - 1e-4f) path.Add(poly[i]);
                }
                path.Add(At(b));
                result.Add((path, false));
            }
            return result;
        }

        void BuildBalcony(BuildingLayout L)
        {
            if (info.floors < 2) return;
            var a = config.GetOrDefault(info.balconyId, BuildingAssetType.Balcony);
            if (a == null) return;
            var paths = BalconyPaths(L);
            if (paths.Count == 0) return;
            var root = Group("阳台");
            float y = BalconyFloorY(L);
            foreach (var (path, closed) in paths) BuildSweep(root, a, path, closed, y);
        }

        /// <summary>二楼缩进的墙面：沿楼板外沿生成围栏路径（连续缩进的墙面合并成一条）</summary>
        public static List<(List<Vector2>, bool)> BalconyPaths(BuildingLayout L)
        {
            var result = new List<(List<Vector2>, bool)>();
            if (L.floors.Length < 2) return result;
            var ind = L.info.indent2;
            var basePoly = L.basePoly;
            var f2 = L.floors[1].poly;
            int n = basePoly.Count;
            bool On(int i) => ind[(i + n) % n] > 0.01f;

            int start = -1;
            for (int i = 0; i < n; i++)
                if (!On(i)) { start = i; break; }
            if (start < 0)
            {
                result.Add((new List<Vector2>(basePoly), true));
                return result;
            }
            for (int k = 1; k <= n; k++)
            {
                int i = (start + k) % n;
                if (!On(i) || On(i - 1)) continue;
                // 一段连续缩进：i .. j
                int j = i;
                while (On(j + 1)) j = (j + 1) % n;
                var path = new List<Vector2> { f2[i] };
                for (int v = i; ; v = (v + 1) % n)
                {
                    path.Add(basePoly[v]);
                    if (v == (j + 1) % n) break;
                }
                path.Add(f2[(j + 1) % n]);
                // 去掉重合点（缩进的边与相邻边夹角使端点重合时）
                for (int p = path.Count - 1; p > 0; p--)
                    if (Vector2.Distance(path[p], path[p - 1]) < 0.01f) path.RemoveAt(p);
                if (path.Count >= 2) result.Add((path, false));
            }
            return result;
        }

        // ------------------------------------------------------------------ 门窗 / 装饰物

        void BuildItems(BuildingLayout L)
        {
            var openRoot = Group("门窗");
            var decoRoot = Group("装饰物");
            foreach (var it in info.items)
            {
                var a = config.Get(it.assetId);
                var e = L.Edge(it.floor, it.edge);
                if (a == null || e == null) continue;
                bool opening = BuildingLayout.IsOpening(a.Type);
                var mesh = Cached($"item_{a.id}", () => opening ? BuildingStyles.Opening(a, T) : BuildingStyles.Decoration(a));
                var go = Part(opening ? openRoot : decoRoot, $"{a.name}_{it.uid}", mesh, BuildingStyles.ItemMaterials(a),
                    e.Point(it.u, it.v), e.Rotation, Vector3.one);
                var col = go.AddComponent<BoxCollider>();
                var b = mesh.bounds;
                col.center = b.center;
                col.size = Vector3.Max(b.size, new Vector3(0.1f, 0.1f, 0.1f));
                var tag = go.AddComponent<BuildingPart>();
                tag.kind = BuildingPart.Kind.Item;
                tag.floor = it.floor;
                tag.edge = it.edge;
                tag.uid = it.uid;
                m_Items[it.uid] = go;

                // 广告牌：LED 屏幕显示绘制内容（没有内容时为黑色屏幕）
                if (BuildingStyles.IsBillboard(a))
                {
                    var led = go.AddComponent<Pixel.LedScreen>();
                    led.screenSubMesh = BuildingStyles.SubScreen;
                    led.screenColor = BuildingStyles.ScreenColor;
                    if (it.art != null)
                    {
                        var px = Pixel.PixelArt.ForScreen(BuildingStyles.ScreenSize(a));
                        it.art.Resize(px.width, px.height);
                        it.art.Sanitize();
                        led.SetArt(it.art);
                    }
                }
            }
        }
    }
}
