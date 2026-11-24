using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>
    /// 模块化建筑演示：自动搭建相机、灯光、地面、UGUI 界面，挂在场景中任意物体上即可运行。
    /// 门窗/装饰物：点击选中，按住拖动可沿墙面移动（可拖到同层其它墙面）；面板中也可输入数值精确定位。
    /// </summary>
    public partial class BuildingDemoApp : MonoBehaviour
    {
        BuildingConfig m_Cfg;
        BuildingGenerator m_Gen;
        OrbitCamera m_Cam;
        Camera m_Camera;
        UIKit m_UI;
        RectTransform m_Panel;
        UnityEngine.UI.Text m_Status;
        LineRenderer m_ItemLine, m_WallLine;

        int m_SelItem;
        bool m_UIDirty;

        // ---- 拖动
        bool m_Dragging, m_DragMoved;
        PlacedItem m_DragStart;
        Vector2 m_DragGrab;     // 按下时鼠标相对组件锚点的偏移（u, v）
        Vector3 m_DragDownMouse;
        bool m_DragBlocked;
        string m_DragReason;

        // ---- 墙面编号提示（鼠标悬停在“墙面”数字上时高亮）
        int m_HoverEdge = -1, m_HoverFloor;

        BuildingInfo Info => m_Gen.info;
        BuildingLayout Layout => m_Gen.Layout;
        PlacedItem Selected => Info.FindItem(m_SelItem);

        static readonly Color ColOk = UIKit.Accent;
        static readonly Color ColBlocked = new Color(1f, 0.3f, 0.25f);

        void Start()
        {
            m_Cfg = BuildingConfig.Load();
            SetupScene();

            var go = new GameObject("Building");
            m_Gen = go.AddComponent<BuildingGenerator>();
            m_Gen.config = m_Cfg;
            ResetFramework(new BuildingInfo());

            m_UI = new UIKit();
            var canvas = UIKit.CreateCanvas("BuildingUI");
            m_CanvasRoot = (RectTransform)canvas.transform;
            m_MainUI = new GameObject("MainUI", typeof(RectTransform)).GetComponent<RectTransform>();
            m_MainUI.SetParent(m_CanvasRoot, false);
            UIKit.Anchor(m_MainUI, 0, 0, 1, 1);
            m_Panel = m_UI.SidePanel(m_MainUI, 380, true);
            var hint = m_UI.Label(m_MainUI,
                "左键/右键拖动空白处：旋转    滚轮：缩放    中键拖动：平移    点击组件：选中    按住组件拖动：移动    Delete：删除选中", 14, UIKit.TextColor);
            var hrt = hint.rectTransform;
            hrt.anchorMin = hrt.anchorMax = new Vector2(1, 0);
            hrt.pivot = new Vector2(1, 0);
            hrt.sizeDelta = new Vector2(980, 30);
            hrt.anchoredPosition = new Vector2(-16, 10);
            hint.alignment = TextAnchor.LowerRight;
            BuildUI();
        }

        void Update()
        {
            if (m_Painting) return; // 广告牌绘制界面打开时，建筑界面不响应操作
            if (m_Dragging) UpdateDrag();
            if (Selected != null && !m_Dragging && (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) && !InputFocused())
                DeleteSelected();
            if (Input.GetKeyDown(KeyCode.Escape) && !m_Dragging && m_SelItem != 0)
            {
                m_SelItem = 0;
                m_UIDirty = true;
            }
        }

        static bool InputFocused()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var sel = es != null ? es.currentSelectedGameObject : null;
            return sel != null && sel.GetComponent<UnityEngine.UI.InputField>() != null;
        }

        void LateUpdate()
        {
            if (m_Painting) return;
            if (m_UIDirty)
            {
                m_UIDirty = false;
                BuildUI();
            }
            UpdateHighlights();
        }

        // ================================================================== 场景

        void SetupScene()
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var cgo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                cgo.tag = "MainCamera";
                cam = cgo.GetComponent<Camera>();
            }
            m_Camera = cam;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.72f, 0.82f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 500f;
            if (!cam.TryGetComponent(out m_Cam)) m_Cam = cam.gameObject.AddComponent<OrbitCamera>();
            m_Cam.OnLeftPress = OnLeftPress;
            m_Cam.OnClick += OnEmptyClick;

            if (FindObjectOfType<Light>() == null)
            {
                var lgo = new GameObject("Directional Light");
                var l = lgo.AddComponent<Light>();
                l.type = LightType.Directional;
                l.intensity = 1.1f;
                l.shadows = LightShadows.Soft;
                lgo.transform.rotation = Quaternion.Euler(48, -30, 0);
            }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.57f, 0.6f);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.localScale = new Vector3(8, 1, 8);
            ground.transform.position = new Vector3(0, -0.005f, 0);
            ground.GetComponent<Renderer>().sharedMaterial = BuildingStyles.Mat(new Color(0.55f, 0.6f, 0.5f));

            m_ItemLine = MakeLine("ItemHighlight", ColOk, 0.05f);
            m_WallLine = MakeLine("WallHint", new Color(0.2f, 0.9f, 1f), 0.04f);
        }

        static LineRenderer MakeLine(string name, Color c, float width)
        {
            var go = new GameObject(name);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = true;
            lr.widthMultiplier = width;
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = c;
            lr.positionCount = 0;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return lr;
        }

        // ================================================================== 建筑

        /// <summary>按基本信息生成基本框架：默认样式，清空组件，并在最长的一楼墙面放一扇门</summary>
        void ResetFramework(BuildingInfo basic)
        {
            var info = basic.Clone();
            info.items.Clear();
            info.indent1.Clear();
            info.indent2.Clear();
            info.Sanitize();
            info.ApplyDefaultStyles(m_Cfg);
            m_Gen.info = info;
            m_Gen.Rebuild();

            var door = m_Cfg.Default(BuildingAssetType.Door);
            if (door != null)
            {
                var it = new PlacedItem { uid = info.nextUid++, assetId = door.id, floor = 0, edge = FrontEdge(0) };
                it.u = Layout.Edge(0, it.edge).length / 2;
                Layout.Clamp(it);
                if (Layout.CanPlace(it, out _) || Layout.FindFreeSpot(it)) info.items.Add(it);
                m_Gen.Rebuild();
            }
            m_SelItem = 0;
            FrameCamera();
        }

        void FrameCamera()
        {
            var b = new Bounds(new Vector3(0, Info.TotalHeight / 2, 0), new Vector3(0.1f, Info.TotalHeight, 0.1f));
            foreach (var p in Layout.basePoly) b.Encapsulate(new Vector3(p.x, 0, p.y));
            m_Cam.Frame(b);
        }

        /// <summary>修改建筑后重新生成；修改导致缩进非法时回滚</summary>
        void Apply(System.Action change, bool rebuildUI = false)
        {
            var backup = Info.Clone();
            change();
            var test = BuildingLayout.Build(Info.Clone(), m_Cfg);
            if (!test.Valid)
            {
                m_Gen.info = backup;
                m_Gen.Rebuild(false);
                SetStatus(test.error + "，已撤销此修改", true);
                m_UIDirty = true;
                return;
            }
            m_Gen.Rebuild();
            if (m_Gen.LastRemovedItems > 0) SetStatus($"有 {m_Gen.LastRemovedItems} 个组件放不下，已移除", true);
            else SetStatus("");
            if (Selected == null) m_SelItem = 0;
            if (rebuildUI) m_UIDirty = true;
        }

        void SetStatus(string msg, bool error = false)
        {
            if (m_Status == null) return;
            m_Status.text = msg;
            m_Status.color = error ? UIKit.ErrorColor : UIKit.SubTextColor;
        }

        // ================================================================== 选中 / 拖动

        /// <summary>左键按下：按在门窗/装饰物上则选中并开始拖动（相机不旋转）</summary>
        bool OnLeftPress(Vector2 screen)
        {
            if (!Physics.Raycast(m_Camera.ScreenPointToRay(screen), out var hit, 500f)) return false;
            var part = hit.collider.GetComponent<BuildingPart>();
            if (part == null || part.kind != BuildingPart.Kind.Item) return false;
            var it = Info.FindItem(part.uid);
            if (it == null) return false;

            if (m_SelItem != it.uid)
            {
                m_SelItem = it.uid;
                m_UIDirty = true;
            }
            m_Dragging = true;
            m_DragMoved = false;
            m_DragBlocked = false;
            m_DragStart = it.Clone();
            m_DragDownMouse = Input.mousePosition;
            var e = Layout.Edge(it.floor, it.edge);
            m_DragGrab = WallUV(e, screen, out var uv) ? uv - new Vector2(it.u, it.v) : Vector2.zero;
            return true;
        }

        /// <summary>点击空白处 / 墙面：取消选中</summary>
        void OnEmptyClick(Vector2 screen)
        {
            if (m_SelItem == 0) return;
            m_SelItem = 0;
            m_UIDirty = true;
        }

        /// <summary>鼠标射线与墙面所在平面的交点，转换为墙面坐标 (u, v)</summary>
        bool WallUV(WallEdge e, Vector2 screen, out Vector2 uv)
        {
            uv = default;
            if (e == null) return false;
            var ray = m_Camera.ScreenPointToRay(screen);
            var plane = new Plane(e.Normal3, e.Point(0, 0));
            if (!plane.Raycast(ray, out float d)) return false;
            var p = ray.GetPoint(d) - e.Point(0, 0);
            uv = new Vector2(Vector3.Dot(p, e.Dir3), p.y);
            return true;
        }

        /// <summary>
        /// 拖动时鼠标下方的墙面：取射线击中的第一面墙的外表面（一楼、二楼都可以）；没有击中时沿用当前墙面。
        /// 只认外表面，避免射线穿过门窗洞口打到对面墙的内侧。
        /// 另外在当前墙面的平面上判断鼠标高度：越过楼层分界时也切换楼层（夹层、阳台遮挡墙面时依然可以换层）。
        /// </summary>
        WallEdge DragTargetEdge(PlacedItem it, Vector2 screen)
        {
            var ray = m_Camera.ScreenPointToRay(screen);
            var hits = Physics.RaycastAll(ray, 500f);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                var part = h.collider.GetComponent<BuildingPart>();
                if (part == null || part.kind != BuildingPart.Kind.Wall) continue;
                var e = Layout.Edge(part.floor, part.edge);
                if (e == null || Vector3.Dot(h.normal, e.Normal3) < 0.7f) continue;
                return e;
            }

            var cur = Layout.Edge(it.floor, it.edge);
            if (Info.floors > 1 && cur != null && WallUV(cur, screen, out var uv))
            {
                float worldY = cur.baseY + uv.y;
                int floor = worldY >= Info.FloorBase(1) ? 1 : 0;
                if (floor != it.floor)
                {
                    // 两层的同一条边：缩进不同时边仍一一对应
                    var other = Layout.Edge(floor, it.edge);
                    if (other != null) return other;
                }
            }
            return cur;
        }

        void UpdateDrag()
        {
            var it = Selected;
            if (it == null || !Input.GetMouseButton(0))
            {
                EndDrag();
                return;
            }
            if (!m_DragMoved && (Input.mousePosition - m_DragDownMouse).sqrMagnitude < 16f) return;
            m_DragMoved = true;

            Vector2 screen = Input.mousePosition;
            var e = DragTargetEdge(it, screen);
            if (!WallUV(e, screen, out var uv)) return;

            var probe = it.Clone();
            bool switched = e.index != it.edge || e.floor != it.floor;
            if (switched)
            {
                // 换到另一面墙 / 另一层：以鼠标位置为组件中心
                probe.floor = e.floor;
                probe.edge = e.index;
                probe.u = uv.x;
                probe.v = uv.y - (m_Cfg.Get(it.assetId)?.sizeN ?? 1) / 2;
            }
            else
            {
                probe.u = uv.x - m_DragGrab.x;
                probe.v = uv.y - m_DragGrab.y;
            }
            probe.u = Mathf.Round(probe.u / 0.05f) * 0.05f;
            probe.v = Mathf.Round(probe.v / 0.05f) * 0.05f;
            Layout.Clamp(probe);

            m_DragBlocked = !Layout.CanPlace(probe, out m_DragReason);
            if (m_DragBlocked)
            {
                SetStatus(m_DragReason, true);
                return;
            }
            if (!switched && Mathf.Approximately(probe.u, it.u) && Mathf.Approximately(probe.v, it.v)) return;

            int oldEdge = it.edge, oldFloor = it.floor;
            if (switched) m_DragGrab = new Vector2(uv.x - probe.u, uv.y - probe.v);
            CopyItem(probe, it);
            m_Gen.RefreshItemTransform(it);
            if (IsOpening(it))
            {
                m_Gen.RefreshWall(it.floor, it.edge);
                if (switched) m_Gen.RefreshWall(oldFloor, oldEdge);
            }
            SetStatus("");
            RefreshItemFields(it);
        }

        void EndDrag()
        {
            bool moved = m_DragMoved;
            m_Dragging = false;
            m_DragMoved = false;
            m_DragBlocked = false;
            var it = Selected;
            if (it == null || !moved) return;
            if (it.floor != m_DragStart.floor) SetStatus($"已移到{it.floor + 1}楼 墙面{it.edge + 1}");
            if (it.floor != m_DragStart.floor || it.edge != m_DragStart.edge || it.u != m_DragStart.u || it.v != m_DragStart.v)
            {
                // 踢脚线断口等依赖门位置的部分需要整体刷新
                Apply(() => { });
                m_UIDirty = true;
            }
        }

        bool IsOpening(PlacedItem it)
        {
            var a = m_Cfg.Get(it.assetId);
            return a != null && BuildingLayout.IsOpening(a.Type);
        }

        // ================================================================== 高亮

        void UpdateHighlights()
        {
            if (Layout == null) return;
            var it = Selected;
            var ie = it != null ? Layout.Edge(it.floor, it.edge) : null;
            if (ie != null)
            {
                var r = Layout.ItemRect(it);
                var c = m_Dragging && m_DragBlocked ? ColBlocked : ColOk;
                m_ItemLine.startColor = m_ItemLine.endColor = c;
                SetRect(m_ItemLine, ie, r.xMin, r.yMin, r.xMax, r.yMax, 0.12f);
            }
            else m_ItemLine.positionCount = 0;

            // 拖动时显示所在墙面的可放置范围；鼠标悬停在“墙面”编号上时显示对应墙面
            WallEdge we = null;
            if (m_Dragging && m_DragMoved && ie != null) we = ie;
            else if (m_HoverEdge >= 0) we = Layout.Edge(m_HoverFloor, m_HoverEdge);
            if (we != null)
            {
                SetRect(m_WallLine, we, Layout.UMin, Layout.VMin(we.floor), Layout.UMax(we), Layout.VMax(we.floor), 0.05f);
            }
            else m_WallLine.positionCount = 0;
        }

        static void SetRect(LineRenderer lr, WallEdge e, float u0, float v0, float u1, float v1, float outward)
        {
            var off = e.Normal3 * outward;
            lr.positionCount = 4;
            lr.SetPosition(0, e.Point(u0, v0) + off);
            lr.SetPosition(1, e.Point(u1, v0) + off);
            lr.SetPosition(2, e.Point(u1, v1) + off);
            lr.SetPosition(3, e.Point(u0, v1) + off);
        }

        // ================================================================== 广告牌绘制

        RectTransform m_CanvasRoot, m_MainUI;
        bool m_Painting;

        /// <summary>进入广告牌绘制：隐藏建筑界面，打开绘制界面；保存时写回组件数据</summary>
        void OpenBillboardPaint(PlacedItem it)
        {
            var a = m_Cfg.Get(it.assetId);
            var go = m_Gen.ItemObject(it.uid);
            var screen = m_Gen.ItemScreen(it.uid);
            if (a == null || go == null || screen == null) return;

            m_Painting = true;
            m_MainUI.gameObject.SetActive(false);
            m_ItemLine.positionCount = 0;
            m_WallLine.positionCount = 0;
            m_Cam.enabled = false;
            int uid = it.uid;
            Pixel.BillboardPaintScreen.Open(m_UI, m_CanvasRoot, go.transform, screen, it.art,
                BuildingStyles.ScreenSize(a),
                art =>
                {
                    var item = Info.FindItem(uid);
                    if (item != null) item.art = art;
                },
                () =>
                {
                    m_Painting = false;
                    m_MainUI.gameObject.SetActive(true);
                    m_Cam.enabled = true;
                    m_UIDirty = true;
                });
        }

        // ================================================================== 组件

        /// <summary>一楼最朝向镜头的墙面（新组件默认放在这里）</summary>
        int FrontEdge(int floor)
        {
            var edges = Layout.floors[Mathf.Clamp(floor, 0, Layout.floors.Length - 1)].edges;
            var view = m_Camera != null ? -m_Camera.transform.forward : Vector3.back;
            int best = 0;
            float bestScore = float.MinValue;
            foreach (var e in edges)
            {
                // 朝向镜头且足够长的墙面优先
                float score = Vector3.Dot(e.Normal3, view) * 10f + Mathf.Min(e.length, 6f);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = e.index;
                }
            }
            return best;
        }

        /// <summary>添加组件：放在面向镜头的墙面中间，放不下则自动找空位，添加后选中可直接拖动</summary>
        void AddItem(BuildingAssetType type, int floor)
        {
            var a = m_Cfg.Default(type);
            if (a == null)
            {
                SetStatus($"配置表中没有{m_Cfg.TypeName(type)}资产", true);
                return;
            }
            floor = Mathf.Clamp(floor, 0, Info.floors - 1);
            var it = new PlacedItem { uid = Info.nextUid, assetId = a.id, floor = floor, edge = FrontEdge(floor) };
            var e = Layout.Edge(it.floor, it.edge);
            // 默认离地高度取资产“参数”列（门始终贴地，二楼会自动抬到楼板之上）
            it.v = type == BuildingAssetType.Door ? 0 : a.param;
            Layout.Clamp(it);
            bool ok = Layout.FindSpotOnEdge(it, e.length / 2) || Layout.FindFreeSpot(it);
            for (int f = 0; !ok && f < Info.floors; f++)
            {
                if (f == floor) continue;
                it.floor = f;
                it.edge = FrontEdge(f);
                it.v = type == BuildingAssetType.Door ? 0 : a.param;
                Layout.Clamp(it);
                ok = Layout.FindSpotOnEdge(it, Layout.Edge(f, it.edge).length / 2) || Layout.FindFreeSpot(it);
            }
            if (!ok)
            {
                SetStatus($"墙面上没有空间放置{a.name}（占据 {a.sizeM}×{a.sizeN}）", true);
                return;
            }
            Info.nextUid++;
            Apply(() => Info.items.Add(it), true);
            m_SelItem = it.uid;
            SetStatus($"已添加{a.name}，按住它拖动即可移动");
        }

        void AddBillboard()
        {
            var a = m_Cfg.OfType(BuildingAssetType.Decoration).Find(BuildingStyles.IsBillboard);
            if (a == null)
            {
                SetStatus("配置表中没有广告牌资产（装饰物 样式=3）", true);
                return;
            }
            var it = new PlacedItem { uid = Info.nextUid, assetId = a.id, floor = Info.floors - 1, edge = FrontEdge(Info.floors - 1) };
            var e = Layout.Edge(it.floor, it.edge);
            it.v = a.param;
            Layout.Clamp(it);
            bool ok = Layout.FindSpotOnEdge(it, e.length / 2) || Layout.FindFreeSpot(it);
            for (int f = 0; !ok && f < Info.floors; f++)
            {
                it.floor = f;
                it.edge = FrontEdge(f);
                it.v = a.param;
                Layout.Clamp(it);
                ok = Layout.FindSpotOnEdge(it, Layout.Edge(f, it.edge).length / 2) || Layout.FindFreeSpot(it);
            }
            if (!ok)
            {
                SetStatus($"墙面上没有空间放置{a.name}", true);
                return;
            }
            Info.nextUid++;
            Apply(() => Info.items.Add(it), true);
            m_SelItem = it.uid;
            SetStatus($"已添加{a.name}，可在左侧换尺寸，点“绘制广告牌”开始绘制");
        }

        void DeleteSelected()
        {
            var it = Selected;
            if (it == null) return;
            Apply(() => Info.items.Remove(it), true);
            m_SelItem = 0;
        }

        /// <summary>修改选中组件；放不下时回滚并提示原因</summary>
        bool ChangeItem(PlacedItem it, System.Action<PlacedItem> change, bool clamp = true)
        {
            var backup = it.Clone();
            change(it);
            if (clamp) Layout.Clamp(it);
            if (!Layout.CanPlace(it, out var reason))
            {
                CopyItem(backup, it);
                SetStatus(reason, true);
                return false;
            }
            Apply(() => { });
            return true;
        }

        static void CopyItem(PlacedItem from, PlacedItem to)
        {
            to.assetId = from.assetId;
            to.floor = from.floor;
            to.edge = from.edge;
            to.u = from.u;
            to.v = from.v;
        }

        static List<string> Names(List<BuildingAssetRow> rows, string none = null)
        {
            var l = new List<string>();
            if (none != null) l.Add(none);
            foreach (var r in rows) l.Add($"{r.name}  ({r.sizeM}×{r.sizeN})");
            return l;
        }
    }
}
