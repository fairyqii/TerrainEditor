using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// 绘制编辑器：在 3D 网格世界中绘制地形/地砖/地毯/家具。
    /// 每次绘制后自动重新执行周围 3x3x3 格子的拓扑。
    /// 界面分三部分：绘制工具 / 资产 / 场景。
    /// </summary>
    public class WorldPaintWindow : EditorWindow
    {
        enum PaintTool { Brush, Box, Erase }

        static readonly string[] s_ToolNames = { "画笔", "框选", "删除" };

        [SerializeField] bool m_Painting;
        [SerializeField] PaintTool m_Tool;
        [SerializeField] int m_AssetId;
        [SerializeField] int m_Layer;
        [SerializeField] int m_Rot;
        [SerializeField] bool m_HideAbove;
        [SerializeField] bool m_FillBelow = true;
        [SerializeField] int m_Filter;
        [SerializeField] int m_Type2Filter = int.MinValue;
        [SerializeField] string m_Search = "";
        [SerializeField] float m_IconSize = 64;

        Vector2 m_PaletteScroll;
        bool m_HasHover;
        Vector3Int m_HoverCell;
        Vector3Int m_LastHoverCell = new Vector3Int(int.MinValue, 0, 0);
        bool m_Dragging;
        PaintTool m_DragTool;
        bool m_DragErase;
        Vector3Int m_DragStart;
        Vector3Int m_LastPainted;
        int m_UndoGroup;
        string m_HoverInfo = "";

        static readonly List<Vector3Int> s_FillCells = new List<Vector3Int>();
        static readonly List<(Vector3Int min, Vector3Int max)> s_BoxRanges = new List<(Vector3Int min, Vector3Int max)>();
        static readonly List<PlacedObject> s_Conflicts = new List<PlacedObject>();
        static readonly List<Vector3> s_GridLines = new List<Vector3>(1024);
        static GUIStyle s_ValueBox;

        static GUIStyle ValueBox => s_ValueBox ??= new GUIStyle(EditorStyles.textField) { alignment = TextAnchor.MiddleCenter };

        // ================================================================== 打开 / 初始化

        [MenuItem("Tools/拓扑地形编辑器/绘制编辑器", priority = 2)]
        public static WorldPaintWindow Open()
        {
            var w = GetWindow<WorldPaintWindow>();
            w.titleContent = new GUIContent("绘制编辑器");
            w.Show();
            return w;
        }

        public void SelectAsset(int id)
        {
            m_AssetId = id;
            if (m_Tool == PaintTool.Erase) m_Tool = PaintTool.Brush;
            Repaint();
        }

        void OnEnable()
        {
            titleContent = new GUIContent("绘制编辑器");
            minSize = new Vector2(300, 420);
            SceneView.duringSceneGui += OnSceneGUI;
            TEDB.Changed += Repaint;
            EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            EditorApplication.delayCall += InitScene;
            if (m_Painting) SetPainting(!EditorApplication.isPlayingOrWillChangePlaymode);
        }

        void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            TEDB.Changed -= Repaint;
            EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            if (m_Painting) Tools.hidden = false;
            RestoreUnityGrid();
            if (m_HideAbove)
            {
                WorldBuilder.HideAboveLayer = int.MaxValue;
                WorldBuilder.ApplyLayerVisibility(WorldBuilder.FindWorld());
            }
        }

        void OnActiveSceneChanged(Scene a, Scene b) => EditorApplication.delayCall += InitScene;

        /// <summary>运行中的修改在退出 Play 后会被 Unity 还原，进入 Play 时自动退出绘制</summary>
        void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode && m_Painting) SetPainting(false);
            Repaint();
        }

        static bool InPlayMode => EditorApplication.isPlayingOrWillChangePlaymode;

        /// <summary>
        /// 初始化当前场景：创建 TopoWorld / Terrain / Item 节点；
        /// 若场景中还没有绘制内容而数据文件中有，则自动从数据文件加载。
        /// </summary>
        void InitScene()
        {
            if (this == null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return;

            var map = WorldBuilder.EnsureWorld(false);

            // 每个场景每次打开只自动加载一次（脚本重编译/窗口重开不会把清空的内容又加载回来）
            const string key = "TerrainEditor.InitSceneHandle";
            if (SessionState.GetInt(key, 0) != scene.handle)
            {
                SessionState.SetInt(key, scene.handle);
                if (map.Count == 0 && !string.IsNullOrEmpty(scene.path) && WorldSerializer.HasDataFile(map))
                    WorldSerializer.Load(map, null, false);
            }
            Repaint();
        }

        void SetPainting(bool on)
        {
            if (on && InPlayMode)
            {
                ShowNotification(new GUIContent("运行中无法绘制，请先退出 Play"), 1.5);
                return;
            }
            // 绘制时隐藏移动/旋转手柄，避免误操作
            Tools.hidden = on;
            // 绘制时隐藏 Unity 自带的场景网格：它的线穿过格子中心，和格子边界的 1×1 网格叠在一起会显示成 0.5 的网格
            if (on) foreach (SceneView sv in SceneView.sceneViews) HideUnityGrid(sv);
            else RestoreUnityGrid();
            if (!on) m_Dragging = false;
            m_Painting = on;
            SceneView.RepaintAll();
            Repaint();
        }

        /// <summary>被临时隐藏了 Unity 网格的场景视图（退出绘制时恢复）</summary>
        static readonly HashSet<SceneView> s_HiddenGrid = new HashSet<SceneView>();
        // 脚本重新编译后上面的集合会清空，用 SessionState 记住“有网格被隐藏过”，保证退出绘制时能恢复
        const string HiddenGridKey = "TerrainEditor.HiddenUnityGrid";

        static void HideUnityGrid(SceneView sv)
        {
            if (sv == null || !sv.showGrid) return;
            sv.showGrid = false;
            s_HiddenGrid.Add(sv);
            SessionState.SetBool(HiddenGridKey, true);
        }

        static void RestoreUnityGrid()
        {
            if (s_HiddenGrid.Count == 0 && SessionState.GetBool(HiddenGridKey, false))
                foreach (SceneView sv in SceneView.sceneViews) s_HiddenGrid.Add(sv);
            foreach (var sv in s_HiddenGrid)
                if (sv != null) sv.showGrid = true;
            s_HiddenGrid.Clear();
            SessionState.EraseBool(HiddenGridKey);
        }

        void SetLayer(int layer)
        {
            m_Layer = layer;
            m_LastHoverCell = new Vector3Int(int.MinValue, 0, 0);
            if (m_HideAbove)
            {
                WorldBuilder.HideAboveLayer = m_Layer;
                WorldBuilder.ApplyLayerVisibility(WorldBuilder.FindWorld());
            }
            SceneView.RepaintAll();
            Repaint();
        }

        void SetRot(int rot)
        {
            m_Rot = rot & 3;
            SceneView.RepaintAll();
            Repaint();
        }

        // ================================================================== 窗口 GUI

        void OnGUI()
        {
            var db = TEDB.DB;
            HandleWindowKeys();

            // 顶部
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var old = GUI.backgroundColor;
            GUI.backgroundColor = m_Painting ? new Color(0.4f, 1f, 0.4f) : Color.white;
            bool p = GUILayout.Toggle(m_Painting, m_Painting ? "● 绘制中 (Esc退出)" : "○ 开始绘制", EditorStyles.toolbarButton, GUILayout.Width(130));
            GUI.backgroundColor = old;
            if (p != m_Painting) SetPainting(p);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("拓扑编辑器", EditorStyles.toolbarButton)) TopologyEditorWindow.Open();
            EditorGUILayout.EndHorizontal();

            if (InPlayMode)
                EditorGUILayout.HelpBox("运行中：绘制和场景操作已禁用（运行中的修改在退出 Play 后会被还原）。请先退出 Play。", MessageType.Warning);

            DrawToolSection();
            DrawPaletteSection(db);
            DrawSceneSection();
        }

        // ------------------------------------------------------------------ 第一部分：绘制工具

        void DrawToolSection()
        {
            TEGUI.SectionHeader("绘制工具");

            var nt = (PaintTool)GUILayout.Toolbar((int)m_Tool, s_ToolNames, GUILayout.Height(24));
            if (nt != m_Tool)
            {
                m_Tool = nt;
                SceneView.RepaintAll();
            }
            var sel = TEDB.DB.GetAsset(m_AssetId);
            GUILayout.Label(sel != null && sel.ValidType1
                ? $"Shift + 左键：删除（只删除{TEDefine.Type1Name(sel.type1)}，与当前资产同类型）"
                : "Shift + 左键：删除（先选择资产，只删除与它同类型的物体）", TEGUI.SmallGray);

            // 层级
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("层级", GUILayout.Width(36));
            if (GUILayout.Button("−", EditorStyles.miniButtonLeft, GUILayout.Width(24))) SetLayer(m_Layer - 1);
            int nl = EditorGUILayout.DelayedIntField(m_Layer, ValueBox, GUILayout.Width(48));
            if (nl != m_Layer) SetLayer(nl);
            if (GUILayout.Button("+", EditorStyles.miniButtonRight, GUILayout.Width(24))) SetLayer(m_Layer + 1);
            GUILayout.Space(8);
            bool ha = GUILayout.Toggle(m_HideAbove, new GUIContent("隐藏上层", "隐藏高于当前层的物体（仅编辑器显示）"));
            if (ha != m_HideAbove)
            {
                m_HideAbove = ha;
                WorldBuilder.HideAboveLayer = ha ? m_Layer : int.MaxValue;
                WorldBuilder.ApplyLayerVisibility(WorldBuilder.FindWorld());
            }
            GUILayout.Space(8);
            bool fb = GUILayout.Toggle(m_FillBelow, new GUIContent("补全下层",
                "在高于 0 层的地方画地形时，这一列从第 0 层到绘制层全部画成同一种地形：\n下方的空格子补上，已有的其它地形也换成绘制的地形\n（下方的格子即使拓扑规则没有命中也会画上，此时放变体链末端的地形，如斜边水 → 水）"));
            if (fb != m_FillBelow)
            {
                m_FillBelow = fb;
                SceneView.RepaintAll();
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 旋转
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("旋转", "每次 ±90°。只对没有拓扑的资产生效（拓扑资产朝向由规则决定），同时影响占据空间"), GUILayout.Width(36));
            if (GUILayout.Button("−", EditorStyles.miniButtonLeft, GUILayout.Width(24))) SetRot(m_Rot - 1);
            GUILayout.Label($"{m_Rot * 90}°", ValueBox, GUILayout.Width(48));
            if (GUILayout.Button("+", EditorStyles.miniButtonRight, GUILayout.Width(24))) SetRot(m_Rot + 1);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------------ 第二部分：资产

        void DrawPaletteSection(TopoDatabase db)
        {
            TEGUI.SectionHeader("资产");

            EditorGUI.BeginChangeCheck();
            m_Filter = GUILayout.Toolbar(m_Filter, PickerPopup.AssetCategories, EditorStyles.miniButton);
            EditorGUILayout.BeginHorizontal();
            var type2s = db.assets.rows.Where(r => m_Filter == 0 || r.type1 == m_Filter).Select(r => r.type2).Distinct().OrderBy(x => x).ToList();
            var t2Labels = new List<string> { "二级类型:全部" };
            t2Labels.AddRange(type2s.Select(x => "二级类型:" + TEDB.Type2Label(x)));
            int t2Index = m_Type2Filter == int.MinValue ? 0 : type2s.IndexOf(m_Type2Filter) + 1;
            t2Index = EditorGUILayout.Popup(Mathf.Max(0, t2Index), t2Labels.ToArray(), GUILayout.Width(120));
            m_Type2Filter = t2Index <= 0 ? int.MinValue : type2s[t2Index - 1];
            m_Search = EditorGUILayout.TextField(m_Search, EditorStyles.toolbarSearchField);
            m_IconSize = GUILayout.HorizontalSlider(m_IconSize, 40, 110, GUILayout.Width(60));
            EditorGUILayout.EndHorizontal();
            if (EditorGUI.EndChangeCheck()) GUIUtility.ExitGUI();

            var search = m_Search.Trim().ToLowerInvariant();
            var items = db.assets.rows.Where(r =>
                (m_Filter == 0 || r.type1 == m_Filter) &&
                (m_Type2Filter == int.MinValue || r.type2 == m_Type2Filter) &&
                (search.Length == 0 || $"{r.id} {r.name}".ToLowerInvariant().Contains(search))).ToList();

            m_PaletteScroll = EditorGUILayout.BeginScrollView(m_PaletteScroll, GUILayout.ExpandHeight(true));
            float tileW = m_IconSize + 8, tileH = m_IconSize + 30;
            float width = position.width - 20;
            int perRow = Mathf.Max(1, Mathf.FloorToInt(width / tileW));
            int rows = Mathf.CeilToInt(items.Count / (float)perRow);
            var area = GUILayoutUtility.GetRect(width, Mathf.Max(40, rows * tileH));
            if (items.Count == 0)
                GUI.Label(area, db.assets.rows.Count == 0 ? "资产表为空" : "没有匹配的资产", TEGUI.CenterLabel);

            var e = Event.current;
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i];
                var r = new Rect(area.x + (i % perRow) * tileW, area.y + (i / perRow) * tileH, tileW - 4, tileH - 4);
                bool sel = a.id == m_AssetId;
                EditorGUI.DrawRect(r, sel ? TEGUI.ColRowSel : r.Contains(e.mousePosition) ? new Color(1, 1, 1, 0.08f) : new Color(0, 0, 0, 0.2f));
                EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 3), a.ValidType1 ? TEGUI.SlotColors[a.Slot] : TEGUI.ColError);
                TEGUI.DrawIcon(new Rect(r.x + 4, r.y + 5, m_IconSize - 4, m_IconSize - 4), TEDB.GetAssetIcon(a), a.id.ToString());
                if (!a.ValidType1)
                {
                    TEGUI.DrawBorder(r, TEGUI.ColError, 2);
                    GUI.Label(new Rect(r.x + 4, r.y + 5, m_IconSize, 14), TEGUI.Colored("一级类型无效", TEGUI.ColError), TEGUI.RichLabel);
                }
                GUI.Label(new Rect(r.x, r.y + m_IconSize + 1, r.width, 26), $"{a.id}\n{a.name}", TEGUI.IconLabel);
                if (a.topologyId > 0)
                {
                    var tr = new Rect(r.xMax - 16, r.y + 5, 14, 12);
                    EditorGUI.DrawRect(tr, new Color(0.2f, 0.5f, 0.9f, 0.9f));
                    GUI.Label(tr, "拓", TEGUI.CellTag);
                }
                if (sel) TEGUI.DrawBorder(r, TEGUI.ColSelect, 2);
                GUI.Label(r, new GUIContent("", $"{a.id} {a.name}\n{TEDefine.Type1Name(a.type1)} / {TEDB.Type2Label(a.type2)}\n拓扑：{TEDB.TopologyLabel(a.topologyId)}\n模型：{a.modelPath}"));

                if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                {
                    if (e.button == 0)
                    {
                        SelectAsset(a.id);
                        if (!m_Painting) SetPainting(true);
                        if (e.clickCount == 2 && a.topologyId > 0) TopologyEditorWindow.OpenTopology(a.topologyId);
                    }
                    else if (e.button == 1)
                    {
                        var row = a;
                        var m = new GenericMenu();
                        if (row.topologyId > 0) m.AddItem(new GUIContent("在拓扑编辑器中打开拓扑"), false, () => TopologyEditorWindow.OpenTopology(row.topologyId));
                        else m.AddDisabledItem(new GUIContent("在拓扑编辑器中打开拓扑"));
                        var model = TEDB.LoadPrefab(row.modelPath);
                        if (model != null) m.AddItem(new GUIContent("定位模型"), false, () => EditorGUIUtility.PingObject(model));
                        m.ShowAsContext();
                    }
                    e.Use();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ 第三部分：场景

        void DrawSceneSection()
        {
            TEGUI.SectionHeader("场景");
            var map = WorldBuilder.FindWorld();
            using (new EditorGUI.DisabledScope(map == null || InPlayMode))
            {
                if (GUILayout.Button(new GUIContent("保存场景", "保存 Unity 场景，同时把绘制内容导出为场景数据文件（json）"), GUILayout.Height(24)))
                    WorldSerializer.SaveScene(map);

                if (GUILayout.Button(new GUIContent("从数据文件恢复", "用场景数据文件（json）覆盖当前场景中的绘制内容。\n打开场景时若场景内没有绘制内容，会自动从数据文件加载。")))
                {
                    if (!WorldSerializer.HasDataFile(map))
                        EditorUtility.DisplayDialog("从数据文件恢复", "当前场景还没有数据文件，请先保存场景。", "确定");
                    else if (EditorUtility.DisplayDialog("从数据文件恢复", "用数据文件覆盖当前场景中的绘制内容？\n（可 Ctrl+Z 撤销）", "恢复", "取消"))
                        WorldSerializer.Load(map);
                }

                if (GUILayout.Button(new GUIContent("重新生成全部模型", "删除全部模型实例，按绘制数据和当前拓扑规则重新生成。\n用于模型/Prefab 文件被替换或修改、层级中的模型被手动改乱时。")))
                    WorldBuilder.RefreshAll(map, true);

                if (GUILayout.Button(new GUIContent("清空场景", "删除当前场景中全部绘制内容（可 Ctrl+Z 撤销）")) &&
                    EditorUtility.DisplayDialog("清空场景", "删除当前场景中全部绘制内容？\n（可 Ctrl+Z 撤销）", "清空", "取消"))
                    WorldBuilder.ClearWorld(map);
            }
            GUILayout.Space(4);
        }

        // ------------------------------------------------------------------ 快捷键

        /// <summary>
        /// R：绘制时旋转 +90°（Shift+R 为 -90°）。
        /// Unity 自带的 R 是缩放工具（全局快捷键，会在场景事件之前处理），所以用快捷键系统注册一个
        /// 作用于 Scene 视图的 R，优先级高于全局快捷键；不在绘制状态时切换到缩放工具，保持原有行为。
        /// 可在 Edit → Shortcuts → 拓扑地形编辑器 中改键。
        /// </summary>
        [Shortcut("拓扑地形编辑器/绘制旋转", typeof(SceneView), KeyCode.R)]
        static void RotateShortcut(ShortcutArguments args) => HandleRotateShortcut(1);

        [Shortcut("拓扑地形编辑器/绘制反向旋转", typeof(SceneView), KeyCode.R, ShortcutModifiers.Shift)]
        static void RotateBackShortcut(ShortcutArguments args) => HandleRotateShortcut(-1);

        static void HandleRotateShortcut(int dir)
        {
            var windows = Resources.FindObjectsOfTypeAll<WorldPaintWindow>();
            foreach (var w in windows)
            {
                if (!w.m_Painting || InPlayMode) continue;
                w.SetRot(w.m_Rot + dir);
                SceneView.lastActiveSceneView?.ShowNotification(new GUIContent($"旋转 {w.m_Rot * 90}°"), 0.4);
                return;
            }
            // 没在绘制：保持 Unity 默认的 R = 缩放工具
            if (dir > 0) Tools.current = Tool.Scale;
        }

        void HandleWindowKeys()
        {
            var e = Event.current;
            if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;
            if (HandleCommonKeys(e))
            {
                e.Use();
                GUIUtility.ExitGUI();
            }
        }

        bool HandleCommonKeys(Event e)
        {
            if (e.control || e.command || e.alt) return false;
            switch (e.keyCode)
            {
                // 1/2：切换下 / 上一层（PageUp/PageDown 作为备用）
                case KeyCode.Alpha1:
                case KeyCode.PageDown:
                    SetLayer(m_Layer - 1);
                    break;
                case KeyCode.Alpha2:
                case KeyCode.PageUp:
                    SetLayer(m_Layer + 1);
                    break;
                // 3/4：旋转 -90° / +90°
                case KeyCode.Alpha3:
                    SetRot(m_Rot - 1);
                    break;
                case KeyCode.Alpha4:
                    SetRot(m_Rot + 1);
                    break;
                // 5/6：画笔 / 框选（删除用窗口上的工具按钮或 Shift+左键）
                case KeyCode.Alpha5: m_Tool = PaintTool.Brush; break;
                case KeyCode.Alpha6: m_Tool = PaintTool.Box; break;
                // 绘制编辑器窗口获得焦点时的 R（Scene 视图中由上面的快捷键处理）
                case KeyCode.R:
                    if (!m_Painting) return false;
                    SetRot(m_Rot + (e.shift ? -1 : 1));
                    break;
                case KeyCode.Escape:
                    if (!m_Painting) return false;
                    SetPainting(false);
                    break;
                default: return false;
            }
            Repaint();
            SceneView.RepaintAll();
            return true;
        }

        // ================================================================== 场景 GUI

        void OnSceneGUI(SceneView sv)
        {
            if (!m_Painting || InPlayMode) return;
            HideUnityGrid(sv); // 绘制中新打开的场景视图也隐藏 Unity 网格
            var e = Event.current;
            var map = WorldBuilder.FindWorld();
            var db = TEDB.DB;

            int controlId = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout) HandleUtility.AddDefaultControl(controlId);

            // 鼠标 → 当前层平面上的格子
            float cellSize = map != null ? map.cellSize : TEDefine.DefaultCellSize;
            float layerH = map != null ? map.layerHeight : TEDefine.DefaultLayerHeight;
            float baseY = map != null ? map.transform.position.y : 0;
            float planeY = baseY + m_Layer * layerH;
            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            var plane = new Plane(Vector3.up, new Vector3(0, planeY, 0));
            m_HasHover = plane.Raycast(ray, out float dist) && dist < 5000;
            if (m_HasHover)
            {
                var hit = ray.GetPoint(dist);
                m_HoverCell = map != null
                    ? map.WorldToCell(hit, m_Layer)
                    : new Vector3Int(Mathf.RoundToInt(hit.x / cellSize), m_Layer, Mathf.RoundToInt(hit.z / cellSize));
                if (m_HoverCell != m_LastHoverCell)
                {
                    m_LastHoverCell = m_HoverCell;
                    UpdateHoverInfo(map);
                }
            }

            // 键盘 / 滚轮
            if (e.type == EventType.KeyDown && HandleCommonKeys(e)) e.Use();
            if (e.type == EventType.ScrollWheel)
            {
                if (EditorGUI.actionKey)
                {
                    SetLayer(m_Layer + (e.delta.y < 0 ? 1 : -1));
                    e.Use();
                }
                else if (e.shift)
                {
                    float d = Mathf.Abs(e.delta.y) > Mathf.Abs(e.delta.x) ? e.delta.y : e.delta.x;
                    SetRot(m_Rot + (d > 0 ? 1 : -1));
                    e.Use();
                }
            }

            // 鼠标
            if (!e.alt)
            {
                switch (e.type)
                {
                    case EventType.MouseDown when e.button == 0 && m_HasHover:
                    {
                        m_DragTool = m_Tool;
                        m_DragErase = m_Tool == PaintTool.Erase || e.shift;
                        if (m_DragErase && m_DragTool == PaintTool.Brush) m_DragTool = PaintTool.Erase;
                        m_Dragging = true;
                        m_DragStart = m_HoverCell;
                        Undo.IncrementCurrentGroup();
                        m_UndoGroup = Undo.GetCurrentGroup();
                        if (m_DragTool != PaintTool.Box) ApplyAt(new List<Vector3Int> { m_HoverCell }, m_DragErase);
                        GUIUtility.hotControl = controlId;
                        e.Use();
                        break;
                    }
                    case EventType.MouseDrag when m_Dragging && e.button == 0:
                        if (m_HasHover && m_DragTool != PaintTool.Box && m_HoverCell != m_LastPainted)
                            ApplyAt(new List<Vector3Int> { m_HoverCell }, m_DragErase);
                        e.Use();
                        break;
                    case EventType.MouseUp when m_Dragging && e.button == 0:
                        if (m_DragTool == PaintTool.Box && m_HasHover) ApplyAt(BoxCells(m_DragStart, m_HoverCell), m_DragErase);
                        Undo.CollapseUndoOperations(m_UndoGroup);
                        m_Dragging = false;
                        GUIUtility.hotControl = 0;
                        e.Use();
                        break;
                    case EventType.MouseMove:
                        sv.Repaint();
                        break;
                }
            }

            if (e.type == EventType.Repaint) DrawSceneVisuals(map, db, planeY, cellSize, layerH, sv);
            DrawOverlay(db, sv);
        }

        static List<Vector3Int> BoxCells(Vector3Int a, Vector3Int b)
        {
            var list = new List<Vector3Int>();
            int x0 = Mathf.Min(a.x, b.x), x1 = Mathf.Max(a.x, b.x);
            int z0 = Mathf.Min(a.z, b.z), z1 = Mathf.Max(a.z, b.z);
            for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                list.Add(new Vector3Int(x, b.y, z));
            return list;
        }

        void ApplyAt(List<Vector3Int> cells, bool erase)
        {
            var db = TEDB.DB;
            var map = WorldBuilder.EnsureWorld();
            map.EnsureCache(db);
            m_LastPainted = m_HoverCell;
            var changed = new List<Vector3Int>();
            var terrainChanged = new List<(Vector3Int cell, int oldId)>(); // 地形变化的格子（同步关联地砖用）

            if (erase)
            {
                // 只删除与当前选中资产同类型（一级类型 = 同一槽位）的物体，避免误删地面等其它层级的物体
                var asset = db.GetAsset(m_AssetId);
                if (asset == null || !asset.ValidType1)
                {
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent("请先选择资产：删除只会删掉与它同类型的物体"));
                    return;
                }
                Undo.RecordObject(map, $"删除{TEDefine.Type1Name(asset.type1)}");
                foreach (var c in cells)
                {
                    var owner = map.GetOwner(c, asset.Slot);
                    if (owner != null && asset.Slot == TerrainSlot) terrainChanged.Add((owner.Cell, owner.assetId));
                    map.Remove(owner, changed);
                }
            }
            else
            {
                var asset = db.GetAsset(m_AssetId);
                if (asset == null)
                {
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent("请先在绘制编辑器中选择资产"));
                    return;
                }
                if (!asset.ValidType1)
                {
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent($"{asset.id} 的一级类型 {asset.type1} 无效（只能是 1~4），请在资产表中修正"));
                    return;
                }
                Undo.RecordObject(map, "绘制 " + asset.name);
                int blocked = 0, noHit = 0;
                var fillTops = FillBelowActive(asset) ? new List<Vector3Int>() : null; // 画上了的格子：补全它们下方的整列
                foreach (var c in cells)
                {
                    // 地砖只能铺在输出了「地砖面」的地形上
                    if (asset.IsTile && !TopologyResolver.CanLayTile(db, map, c))
                    {
                        blocked++;
                        continue;
                    }
                    // 规则没有命中且变体为空：这一格不发生任何改变；没命中但有变体：直接放变体
                    int id = TopologyResolver.PlaceableId(db, map, c, asset.id);
                    if (id == 0)
                    {
                        noHit++;
                        continue;
                    }
                    int oldId = map.GetAssetAt(c, asset.Slot), before = changed.Count;
                    var placed = map.Place(db, c, db.GetAsset(id), m_Rot, false, changed);
                    if (asset.Slot == TerrainSlot && changed.Count > before) terrainChanged.Add((c, oldId));
                    if (fillTops != null && placed != null && c.y > 0) fillTops.Add(c);
                }
                if (fillTops != null && fillTops.Count > 0) FillBelow(db, map, asset, fillTops, changed, terrainChanged);
                if (blocked > 0)
                    SceneView.lastActiveSceneView?.ShowNotification(new GUIContent($"{blocked} 格不能铺地砖：地形没有勾选「地砖面」的输出（如水地形）或没有地形"));
                else if (noHit > 0)
                    Debug.Log($"[拓扑编辑器] 绘制 {asset.id} {asset.name}：{noHit} 格没有绘制，拓扑规则没有命中，且没有变体", map);
            }

            if (changed.Count > 0)
            {
                WorldBuilder.ApplyVariants(map, db, changed);
                // 地形 = 地形 + 关联地砖：铺上 / 更换 / 删除这些格子的地砖（地砖的拓扑随下面的刷新一起更新）
                foreach (var (c, oldId) in terrainChanged) WorldBuilder.SyncTile(map, db, c, oldId, changed);
                WorldBuilder.RefreshAround(map, changed);
                m_LastHoverCell = new Vector3Int(int.MinValue, 0, 0);
            }
        }

        static readonly int TerrainSlot = TEDefine.SlotOfType1((int)ObjectType1.Terrain);

        bool FillBelowActive(AssetRow asset) => m_FillBelow && asset != null && asset.ValidType1 && asset.Slot == TerrainSlot;

        /// <summary>
        /// 补全下层：这一格正下方从第 0 层到下一层的整列格子，从下往上排列。
        /// 这一列全部画成绘制的地形：空格子补上，已有的其它地形也换掉。在 0 层及以下绘制时不补
        /// </summary>
        static void CollectFillCells(Vector3Int cell, List<Vector3Int> result)
        {
            result.Clear();
            for (int y = 0; y < cell.y; y++) result.Add(new Vector3Int(cell.x, y, cell.z));
        }

        /// <summary>
        /// 补全下层：把画上的格子（tops）下方整列都画成这个地形，已有的其它地形也替换。
        /// - 从上往下逐层画（框选时整层画完再画下一层）：下层格子的拓扑依赖上方格子（如水的 Bottom/Middle 要求上方是水），
        ///   这样判定每一格时，上方已经是最终结果。
        /// - 补全的格子不受「规则没有命中」限制（如四周都是地形的水下格子没有对应规则，也必须是水）：
        ///   有规则命中时按变体规则放（自身 / 变体）；都没有命中时放变体链末端的地形（如斜边水 → 水），
        ///   与绘制层没有命中时换成变体保持一致。
        /// </summary>
        void FillBelow(TopoDatabase db, TopoWorldMap map, AssetRow asset, List<Vector3Int> tops,
            List<Vector3Int> changed, List<(Vector3Int cell, int oldId)> terrainChanged)
        {
            var fallback = VariantChainEnd(db, asset);
            int maxY = 0;
            foreach (var t in tops) maxY = Mathf.Max(maxY, t.y);
            for (int y = maxY - 1; y >= 0; y--)
            {
                foreach (var t in tops)
                {
                    if (t.y <= y) continue;
                    var c = new Vector3Int(t.x, y, t.z);
                    int id = TopologyResolver.PlaceableId(db, map, c, asset.id);
                    int oldId = map.GetAssetAt(c, TerrainSlot), before = changed.Count;
                    map.Place(db, c, id != 0 ? db.GetAsset(id) : fallback, m_Rot, false, changed);
                    if (changed.Count > before) terrainChanged.Add((c, oldId));
                }
            }
        }

        /// <summary>变体链末端：资产 → 变体 → 变体的变体 … 的最后一个（如斜边水 → 水）。没有变体时就是自己；出现循环时停在循环处</summary>
        static AssetRow VariantChainEnd(TopoDatabase db, AssetRow asset)
        {
            var visited = new HashSet<int>();
            var cur = asset;
            while (visited.Add(cur.id))
            {
                var topo = cur.topologyId > 0 ? db.GetTopology(cur.topologyId) : null;
                var next = topo != null && topo.variantId > 0 ? db.GetAsset(topo.variantId) : null;
                if (next == null || next.Slot != asset.Slot) break;
                cur = next;
            }
            return cur;
        }

        void UpdateHoverInfo(TopoWorldMap map)
        {
            if (map == null)
            {
                m_HoverInfo = "";
                return;
            }
            var lines = new List<string>();
            for (int s = TEDefine.SlotCount - 1; s >= 0; s--)
            {
                var d = WorldBuilder.Describe(map, m_HoverCell, s);
                if (d != null) lines.Add($"[{TEDefine.SlotName(s)}] {d}");
            }
            m_HoverInfo = string.Join("\n", lines);
        }

        // ------------------------------------------------------------------ 场景绘制

        /// <summary>
        /// 无限网格：每帧只绘制相机可见范围内的网格线（最多约 400 条），
        /// 视野很大时自动隔行绘制，开销恒定，与网格“大小”无关。
        /// </summary>
        static void DrawInfiniteGrid(SceneView sv, Vector3 origin, float planeY, float cs)
        {
            var cam = sv.camera;
            if (cam == null) return;
            var plane = new Plane(Vector3.up, new Vector3(0, planeY, 0));
            float maxDist = Mathf.Min(cam.farClipPlane, 400f * cs);

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i <= 4; i++)
            for (int j = 0; j <= 4; j++)
            {
                var r = cam.ViewportPointToRay(new Vector3(i / 4f, j / 4f, 0));
                var p = plane.Raycast(r, out float d) && d <= maxDist ? r.GetPoint(d) : r.GetPoint(maxDist);
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.z); maxZ = Mathf.Max(maxZ, p.z);
            }

            int x0 = Mathf.FloorToInt((minX - origin.x) / cs), x1 = Mathf.CeilToInt((maxX - origin.x) / cs) + 1;
            int z0 = Mathf.FloorToInt((minZ - origin.z) / cs), z1 = Mathf.CeilToInt((maxZ - origin.z) / cs) + 1;
            int step = 1;
            while (Mathf.Max(x1 - x0, z1 - z0) / step > 200) step *= 2;
            x0 = Mathf.FloorToInt(x0 / (float)step) * step;
            z0 = Mathf.FloorToInt(z0 / (float)step) * step;

            float wx0 = origin.x + (x0 - 0.5f) * cs, wx1 = origin.x + (x1 - 0.5f) * cs;
            float wz0 = origin.z + (z0 - 0.5f) * cs, wz1 = origin.z + (z1 - 0.5f) * cs;
            s_GridLines.Clear();
            for (int x = x0; x <= x1; x += step)
            {
                float wx = origin.x + (x - 0.5f) * cs;
                s_GridLines.Add(new Vector3(wx, planeY, wz0));
                s_GridLines.Add(new Vector3(wx, planeY, wz1));
            }
            for (int z = z0; z <= z1; z += step)
            {
                float wz = origin.z + (z - 0.5f) * cs;
                s_GridLines.Add(new Vector3(wx0, planeY, wz));
                s_GridLines.Add(new Vector3(wx1, planeY, wz));
            }
            var lines = s_GridLines.ToArray();
            Handles.zTest = CompareFunction.LessEqual;
            Handles.color = new Color(1f, 1f, 1f, 0.22f);
            Handles.DrawLines(lines);
            Handles.zTest = CompareFunction.Always;
            Handles.color = new Color(1f, 1f, 1f, 0.05f);
            Handles.DrawLines(lines);
        }

        void DrawSceneVisuals(TopoWorldMap map, TopoDatabase db, float planeY, float cs, float lh, SceneView sv)
        {
            var origin = map != null ? map.transform.position : Vector3.zero;
            Vector3 CellPos(Vector3Int c) => map != null ? map.CellToWorld(c) : new Vector3(c.x * cs, c.y * lh, c.z * cs);

            DrawInfiniteGrid(sv, origin, planeY, cs);

            if (!m_HasHover) return;

            // 光标
            var ev = Event.current;
            var tool = m_Dragging ? m_DragTool : m_Tool;
            bool erase = m_Dragging ? m_DragErase : (m_Tool == PaintTool.Erase || ev.shift);
            List<Vector3Int> cells = tool == PaintTool.Box && m_Dragging
                ? BoxCells(m_DragStart, m_HoverCell)
                : new List<Vector3Int> { m_HoverCell };
            Color col = erase ? new Color(1f, 0.3f, 0.3f) : tool == PaintTool.Box ? new Color(1f, 0.85f, 0.2f) : new Color(0.4f, 1f, 0.4f);

            Handles.zTest = CompareFunction.Always;
            float h = cs * 0.5f;
            foreach (var c in cells)
            {
                var p = CellPos(c);
                var verts = new[]
                {
                    new Vector3(p.x - h, planeY + 0.02f, p.z - h), new Vector3(p.x - h, planeY + 0.02f, p.z + h),
                    new Vector3(p.x + h, planeY + 0.02f, p.z + h), new Vector3(p.x + h, planeY + 0.02f, p.z - h),
                };
                Handles.DrawSolidRectangleWithOutline(verts, new Color(col.r, col.g, col.b, 0.18f), col);
            }

            var asset = db.GetAsset(m_AssetId);

            // 删除：红框标出将被删除的同类型物体（整个占据范围）
            if (erase && asset != null && asset.ValidType1 && map != null)
            {
                map.EnsureCache(db);
                var targets = new HashSet<PlacedObject>();
                foreach (var c in cells)
                {
                    var o = map.GetOwner(c, asset.Slot);
                    if (o != null) targets.Add(o);
                    if (targets.Count >= 200) break;
                }
                foreach (var o in targets)
                {
                    var oc = map.GetOccupiedCells(o);
                    DrawCellsBox(oc != null && oc.Count > 0 ? oc : new List<Vector3Int> { o.Cell }, CellPos, cs, lh, new Color(1f, 0.25f, 0.25f, 1f), true);
                }
            }

            // 占据空间：每个 box 单独画一个框（一个 box 按它占据的 m×n×层 拉伸），冲突时变红
            if (asset != null && !erase && !m_Dragging)
            {
                // 这一格已经就是这个物体（同资产、同朝向）：重复绘制不算阻挡
                PlacedObject same = map != null && asset != null ? map.GetAnchor(m_HoverCell, asset.Slot, asset.id) : null;
                if (same != null && same.rot != m_Rot) same = null;
                bool ok = map == null || map.CanPlace(db, m_HoverCell, asset, m_Rot, s_Conflicts, same);
                if (ok && map != null)
                {
                    map.EnsureCache(db);
                    // 地砖：地形没有地砖面（如水）时不能铺；规则没有命中且没有变体：不能画。预览变红
                    ok = (!asset.IsTile || TopologyResolver.CanLayTile(db, map, m_HoverCell)) &&
                         TopologyResolver.PlaceableId(db, map, m_HoverCell, asset.id) != 0;
                }
                OccupyUtil.GetBoxRanges(asset.occupy, m_HoverCell, m_Rot, cs, lh, s_BoxRanges);
                var occCol = ok ? new Color(0.4f, 1f, 0.4f, 0.9f) : new Color(1f, 0.25f, 0.25f, 1f);
                foreach (var (bmin, bmax) in s_BoxRanges) DrawCellRange(bmin, bmax, CellPos, cs, lh, occCol, true);
                // 补全下层：淡色线框标出下方将被画成这个地形的整列格子
                if (FillBelowActive(asset))
                {
                    CollectFillCells(m_HoverCell, s_FillCells);
                    if (s_FillCells.Count > 0) DrawCellsBox(s_FillCells, CellPos, cs, lh, new Color(occCol.r, occCol.g, occCol.b, 0.4f), false);
                }
                if (!ok)
                {
                    var conflictCol = new Color(1f, 0.25f, 0.25f, 0.6f);
                    foreach (var o in s_Conflicts)
                    {
                        var oc = map.GetOccupiedCells(o);
                        DrawCellsBox(oc != null && oc.Count > 0 ? oc : new List<Vector3Int> { o.Cell }, CellPos, cs, lh, conflictCol, false);
                    }
                }
                // 模型半透明预览（拓扑资产按周围格子求解出的 Prefab 显示；朝向即预览模型的朝向）
                PaintGhost.Draw(map, db, asset, m_HoverCell, m_Rot, cs, lh,
                    ok ? new Color(0.55f, 1f, 0.6f, 0.45f) : new Color(1f, 0.35f, 0.3f, 0.45f), sv.camera);
            }
        }

        /// <summary>
        /// 把一组格子画成一个整体：取所有格子的包围范围，画一个 m×n（×层数）的立体线框，
        /// filled=true 时在底面加半透明填充。格子在世界坐标中以格子中心 ± 半格、地面 ~ 层高 计算。
        /// </summary>
        static void DrawCellsBox(List<Vector3Int> cells, System.Func<Vector3Int, Vector3> cellPos, float cs, float lh, Color col, bool filled)
        {
            if (cells == null || cells.Count == 0) return;
            var min = cells[0];
            var max = cells[0];
            foreach (var c in cells)
            {
                min = Vector3Int.Min(min, c);
                max = Vector3Int.Max(max, c);
            }
            DrawCellRange(min, max, cellPos, cs, lh, col, filled);
        }

        /// <summary>画格子范围 [min, max]（两端都包含）的立体线框，filled=true 时在底面加半透明填充</summary>
        static void DrawCellRange(Vector3Int min, Vector3Int max, System.Func<Vector3Int, Vector3> cellPos, float cs, float lh, Color col, bool filled)
        {
            var p0 = cellPos(min);
            var p1 = cellPos(max);
            const float inset = 0.02f;
            float h = cs * 0.5f - inset;
            var lo = new Vector3(Mathf.Min(p0.x, p1.x) - h, Mathf.Min(p0.y, p1.y) + 0.02f, Mathf.Min(p0.z, p1.z) - h);
            var hi = new Vector3(Mathf.Max(p0.x, p1.x) + h, Mathf.Max(p0.y, p1.y) + lh - inset, Mathf.Max(p0.z, p1.z) + h);

            var oldZ = Handles.zTest;
            Handles.zTest = CompareFunction.Always;
            if (filled)
            {
                var floor = new[]
                {
                    new Vector3(lo.x, lo.y, lo.z), new Vector3(lo.x, lo.y, hi.z),
                    new Vector3(hi.x, lo.y, hi.z), new Vector3(hi.x, lo.y, lo.z),
                };
                Handles.DrawSolidRectangleWithOutline(floor, new Color(col.r, col.g, col.b, 0.15f), col);
            }
            Handles.color = col;
            Handles.DrawWireCube((lo + hi) * 0.5f, hi - lo);
            Handles.zTest = oldZ;
        }

        void DrawOverlay(TopoDatabase db, SceneView sv)
        {
            Handles.BeginGUI();
            var a = db.GetAsset(m_AssetId);
            string line1 = $"<b>{s_ToolNames[(int)m_Tool]}</b>   层 <b>{m_Layer}</b>   旋转 {m_Rot * 90}°   资产：{(a != null ? $"{a.id} {a.name}" : "未选择")}" +
                           (a != null && a.ValidType1 ? $"   删除对象：{TEDefine.Type1Name(a.type1)}" : "") +
                           (FillBelowActive(a) ? "   补全下层" : "");
            string line2 = m_HasHover ? $"格子 ({m_HoverCell.x}, 层{m_HoverCell.y}, {m_HoverCell.z})" : "";
            string hint = "左键绘制 · Shift+左键删除同类型 · 1/2 换层 · 3/4 旋转 · 5 画笔 · 6 框选 · Ctrl+滚轮换层 · Esc退出";
            var style = new GUIStyle(EditorStyles.helpBox) { richText = true, fontSize = 11 };
            string text = line1 + (line2.Length > 0 ? "\n" + line2 : "") + (m_HoverInfo.Length > 0 ? "\n" + m_HoverInfo : "") + "\n" + TEGUI.Colored(hint, Color.gray);
            var content = new GUIContent(text);
            float w = Mathf.Min(style.CalcSize(content).x + 10, sv.position.width - 20);
            float hgt = style.CalcHeight(content, w);
            GUI.Label(new Rect(10, sv.position.height - hgt - 30, w, hgt), text, style);
            Handles.EndGUI();
        }
    }
}
