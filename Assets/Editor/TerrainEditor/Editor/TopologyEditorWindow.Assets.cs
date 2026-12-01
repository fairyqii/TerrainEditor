using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    public partial class TopologyEditorWindow
    {
        [SerializeField] int m_SelAssetId;
        [SerializeField] string m_AssetSearch = "";
        [SerializeField] int m_AssetFilter; // 0=全部 1..4
        [SerializeField] int m_OccPreviewRot;
        AssetRow m_SelAssetRef;
        AssetTable m_SelAssetTable;
        Vector2 m_AssetScroll, m_AssetDetailScroll;

        [SerializeField] int m_AssetSubTab;
        [SerializeField] int m_Type2PageFilter;
        Vector2 m_TypeScroll;

        static readonly string[] s_AssetSubTabs = { AssetTable.SheetMain, AssetTable.SheetType1, AssetTable.SheetType2 };
        static readonly string[] s_ColDesc = { "", "ID", "名称", "一级类型", "二级类型", "拓扑ID", "图标", "模型路径", "占据空间", "物品堆叠", "材质", "" };
        static readonly string[] s_ColName = { "", "id", "name", "type1", "type2", "topologyId", "icon", "modelPath", "occupy", "stack", "material", "" };
        static readonly string[] s_ColType = { "", "int", "string", "enum", "enum", "int", "string", "string", "list<float>", "int", "string", "" };
        static readonly float[] s_ColW = { 48, 80, 120, 84, 120, 170, 200, 220, 160, 72, 200, 64 };
        static readonly int[] s_Type1Values = { 1, 2, 3, 4 };

        static string[] Type1Options => s_Type1Values.Select(t => $"{t} {TEDefine.Type1Name(t)}").ToArray();

        AssetRow SelectedAsset
        {
            get
            {
                var t = TEDB.DB.assets;
                if (m_SelAssetRef != null && m_SelAssetTable == t && t.rows.Contains(m_SelAssetRef)) return m_SelAssetRef;
                m_SelAssetTable = t;
                m_SelAssetRef = t.rows.Find(r => r.id == m_SelAssetId);
                return m_SelAssetRef;
            }
        }

        void SelectAsset(AssetRow r)
        {
            m_SelAssetRef = r;
            m_SelAssetTable = TEDB.DB.assets;
            m_SelAssetId = r != null ? r.id : 0;
            GUI.FocusControl(null);
        }

        void DrawAssetsTab(TopoDatabase db)
        {
            var table = db.assets;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            int nt = GUILayout.Toolbar(m_AssetSubTab, s_AssetSubTabs, EditorStyles.toolbarButton, GUILayout.Width(240));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{TEPaths.AssetTableFile}{(TEDB.IsDirty(table) ? "  未保存*" : "")}", EditorStyles.miniLabel);
            if (GUILayout.Button("保存资产表", EditorStyles.toolbarButton, GUILayout.Width(70)))
                Defer(() => { if (CheckAssetTableBeforeSave(db)) TEDB.Save(table); });
            if (GUILayout.Button(new GUIContent("外部打开", "用 Excel / WPS 打开资产表；外部保存后切回 Unity 会自动重新加载"), EditorStyles.toolbarButton, GUILayout.Width(60)))
                Defer(() => OpenCsvExternally(table));
            EditorGUILayout.EndHorizontal();
            if (nt != m_AssetSubTab)
            {
                m_AssetSubTab = nt;
                GUI.FocusControl(null);
                GUIUtility.ExitGUI();
            }

            switch (m_AssetSubTab)
            {
                case 1: DrawType1Page(db); break;
                case 2: DrawType2Page(db); break;
                default: DrawAssetRowsPage(db); break;
            }
        }

        void DrawAssetRowsPage(TopoDatabase db)
        {
            var table = db.assets;
            var sel = SelectedAsset;
            if (sel != null && Event.current.type == EventType.Layout) m_SelAssetId = sel.id;

            // 工具栏
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var addRect = GUILayoutUtility.GetRect(new GUIContent("+ 新增 ▼"), EditorStyles.toolbarDropDown, GUILayout.Width(66));
            if (GUI.Button(addRect, "+ 新增 ▼", EditorStyles.toolbarDropDown))
            {
                var m = new GenericMenu();
                for (int t = 1; t <= TEDefine.SlotCount; t++)
                {
                    int type = t;
                    m.AddItem(new GUIContent($"{TEDefine.Type1Name(t)}（ID {TEDefine.IdBaseOfType1(t) + 1} 起）"), false, () => Defer(() => AddAssetRow(table, type)));
                }
                m.DropDown(addRect);
            }
            using (new EditorGUI.DisabledScope(sel == null))
            {
                if (GUILayout.Button("复制行", EditorStyles.toolbarButton, GUILayout.Width(50))) Defer(() => DuplicateAssetRow(table, sel));
                if (GUILayout.Button("删除行", EditorStyles.toolbarButton, GUILayout.Width(50))) Defer(() => DeleteAssetRow(db, sel));
            }
            GUILayout.Space(8);
            if (GUILayout.Button(new GUIContent("生成缺失图标", "为图标为空或文件不存在的行，根据模型自动渲染图标"), EditorStyles.toolbarButton, GUILayout.Width(84)))
                Defer(() => GenerateIcons(db, table.rows.Where(r => string.IsNullOrEmpty(r.icon) || !File.Exists(TEPaths.ToFull(r.icon))).ToList()));
            GUILayout.Space(8);
            GUILayout.Label("筛选", EditorStyles.miniLabel, GUILayout.Width(26));
            m_AssetFilter = GUILayout.Toolbar(m_AssetFilter, PickerPopup.AssetCategories, EditorStyles.toolbarButton, GUILayout.Width(220));
            m_AssetSearch = EditorGUILayout.TextField(m_AssetSearch, EditorStyles.toolbarSearchField, GUILayout.Width(180));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{table.rows.Count} 行", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            var dup = new HashSet<int>(table.rows.GroupBy(r => r.id).Where(g => g.Count() > 1).Select(g => g.Key));
            var search = m_AssetSearch.Trim().ToLowerInvariant();
            var rows = table.rows.Where(r =>
                (m_AssetFilter == 0 || r.type1 == m_AssetFilter) &&
                (search.Length == 0 || $"{r.id} {r.name} {r.modelPath} {TEDB.Type2Label(r.type2)}".ToLowerInvariant().Contains(search))).ToList();

            float totalW = s_ColW.Sum() + 8;
            const float rowH = 44, headH = 50;

            // 表头（随水平滚动）
            var headRect = GUILayoutUtility.GetRect(10, headH, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(headRect, TEGUI.ColHeaderBg);
            GUI.BeginGroup(headRect);
            float hx = 4 - m_AssetScroll.x;
            for (int i = 0; i < s_ColW.Length; i++)
            {
                GUI.Label(new Rect(hx, 2, s_ColW[i], 18), s_ColDesc[i], EditorStyles.boldLabel);
                GUI.Label(new Rect(hx, 18, s_ColW[i], 14), s_ColName[i], TEGUI.SmallGray);
                GUI.Label(new Rect(hx, 32, s_ColW[i], 14), s_ColType[i], TEGUI.SmallGray);
                if (i > 0) EditorGUI.DrawRect(new Rect(hx - 4, 4, 1, headH - 8), new Color(1, 1, 1, 0.08f));
                hx += s_ColW[i];
            }
            GUI.EndGroup();

            // 数据行
            float detailH = sel != null ? 260 : 0;
            m_AssetScroll = EditorGUILayout.BeginScrollView(m_AssetScroll, GUILayout.ExpandHeight(true));
            var area = GUILayoutUtility.GetRect(totalW, rows.Count * rowH + 4, GUILayout.Width(totalW));
            float viewH = position.height - detailH - 120;
            for (int i = 0; i < rows.Count; i++)
            {
                var r = new Rect(area.x, area.y + i * rowH, totalW, rowH - 2);
                if (r.yMax < m_AssetScroll.y - 10 || r.y > m_AssetScroll.y + viewH + 50) continue;
                DrawAssetRow(db, rows[i], r, i, dup);
            }
            if (rows.Count == 0) GUI.Label(new Rect(area.x, area.y, 400, 30), "  没有数据。点击“+ 新增”添加资产。", TEGUI.SmallGray);
            EditorGUILayout.EndScrollView();

            // 选中行详情
            if (sel != null)
            {
                TEGUI.Separator(0);
                m_AssetDetailScroll = EditorGUILayout.BeginScrollView(m_AssetDetailScroll, GUILayout.Height(detailH));
                DrawAssetDetail(db, sel);
                EditorGUILayout.EndScrollView();
            }
        }

        void DrawAssetRow(TopoDatabase db, AssetRow row, Rect r, int index, HashSet<int> dup)
        {
            var ev = Event.current;
            bool selected = row == SelectedAsset;
            if (ev.type == EventType.MouseDown && r.Contains(ev.mousePosition) && !selected)
            {
                var target = row;
                Defer(() => SelectAsset(target));
            }

            EditorGUI.DrawRect(r, selected ? TEGUI.ColRowSel : index % 2 == 0 ? new Color(0, 0, 0, 0.12f) : new Color(0, 0, 0, 0.04f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), TEDefine.IsValidType1(row.type1) ? TEGUI.SlotColors[row.Slot] : TEGUI.ColError);

            float x = r.x + 6, y1 = r.y + 4, y2 = r.y + 24;
            Rect Col(int i, float y, float h = 18) => new Rect(x, y, s_ColW[i] - 8, h);
            void Bad(Rect cr) => EditorGUI.DrawRect(new Rect(cr.x - 2, cr.y - 2, cr.width + 4, cr.height + 4), new Color(1, 0.2f, 0.2f, 0.35f));

            // 0 图标预览
            TEGUI.DrawIcon(new Rect(x, r.y + 1, 40, 40), TEDB.GetAssetIcon(row), "无");
            x += s_ColW[0];

            // 1 ID
            var idRect = Col(1, y1);
            if (row.id <= 0 || dup.Contains(row.id)) Bad(idRect);
            int nid = EditorGUI.DelayedIntField(idRect, row.id);
            if (nid != row.id)
            {
                var target = row;
                Defer(() => ChangeAssetId(db, target, nid));
            }
            if (dup.Contains(row.id)) GUI.Label(Col(1, y2), TEGUI.Colored("ID重复", TEGUI.ColError), TEGUI.RichLabel);
            x += s_ColW[1];

            // 2 名称
            row.name = EditorGUI.TextField(Col(2, y1), row.name);
            x += s_ColW[2];

            // 3 一级类型
            var t1Rect = Col(3, y1);
            if (!TEDefine.IsValidType1(row.type1)) Bad(t1Rect);
            if (TEDefine.IsValidType1(row.type1)) row.type1 = EditorGUI.IntPopup(t1Rect, row.type1, Type1Options, s_Type1Values);
            else
            {
                // 无效值也显示出来（只能是 1~4），选择后修正
                var opts = new[] { $"{row.type1} 无效" }.Concat(Type1Options).ToArray();
                var vals = new[] { row.type1 }.Concat(s_Type1Values).ToArray();
                row.type1 = EditorGUI.IntPopup(t1Rect, row.type1, opts, vals);
                GUI.Label(Col(3, y2, 16), TEGUI.Colored("只能是1~4", TEGUI.ColError), TEGUI.RichLabel);
            }
            x += s_ColW[3];

            // 4 二级类型：只列出属于该一级类型的二级类型
            {
                var t2Rect = Col(4, y1);
                var opts = new List<string> { "无" };
                var vals = new List<int> { 0 };
                foreach (var d in db.assets.type2Defs)
                {
                    if (d.type1 != row.type1 || vals.Contains(d.id)) continue;
                    opts.Add($"{d.id} {d.name}");
                    vals.Add(d.id);
                }
                bool bad = row.type2 != 0 && !vals.Contains(row.type2);
                if (bad)
                {
                    var d = db.assets.GetType2(row.type2);
                    opts.Insert(1, d == null ? $"{row.type2} 未定义" : $"{row.type2} {d.name}");
                    vals.Insert(1, row.type2);
                    Bad(t2Rect);
                    GUI.Label(Col(4, y2, 16), TEGUI.Colored(d == null ? "未定义" : $"属于{TEDefine.Type1Name(d.type1)}", TEGUI.ColError), TEGUI.RichLabel);
                }
                row.type2 = EditorGUI.IntPopup(t2Rect, row.type2, opts.ToArray(), vals.ToArray());
            }
            x += s_ColW[4];

            // 5 拓扑
            var topoRect = Col(5, y1);
            var topoMissing = row.topologyId > 0 && db.GetTopology(row.topologyId) == null;
            if (topoMissing) Bad(topoRect);
            var btnRect = new Rect(topoRect.x, topoRect.y, topoRect.width - 46, topoRect.height);
            if (GUI.Button(btnRect, TEDB.TopologyLabel(row.topologyId), EditorStyles.popup))
            {
                var target = row;
                PickerPopup.Show(btnRect, "选择拓扑ID（每个资产只能对应一个拓扑）", PickerPopup.TopologyItems(), false, new[] { row.topologyId },
                    list => { if (list.Count > 0) target.topologyId = list[0]; }, null, this);
            }
            if (GUI.Button(new Rect(topoRect.xMax - 44, topoRect.y, 22, 18), new GUIContent("+", "新建拓扑并绑定到此资产"), EditorStyles.miniButtonLeft))
            {
                var target = row;
                Defer(() =>
                {
                    var t = TEDB.CreateTopology(string.IsNullOrEmpty(target.name) ? "新拓扑" : target.name);
                    target.topologyId = t.topologyId;
                    TEDB.MarkModified(db.assets);
                });
            }
            using (new EditorGUI.DisabledScope(row.topologyId <= 0 || topoMissing))
            {
                if (GUI.Button(new Rect(topoRect.xMax - 22, topoRect.y, 22, 18), new GUIContent("→", "打开拓扑规则"), EditorStyles.miniButtonRight))
                {
                    int tid = row.topologyId;
                    Defer(() => { m_Tab = Tab.Rules; SelectTopology(tid); });
                }
            }
            if (row.topologyId > 0)
            {
                var tp = db.GetTopology(row.topologyId);
                if (tp != null) GUI.Label(Col(5, y2, 16), $"{tp.rules.Count}条规则{(tp.variantId > 0 ? $"  变体{tp.variantId}" : "")}", TEGUI.SmallGray);
            }
            x += s_ColW[5];

            // 6 图标路径
            var iconRect = Col(6, y1);
            bool iconBad = string.IsNullOrEmpty(row.icon) || !File.Exists(TEPaths.ToFull(row.icon));
            if (iconBad) Bad(iconRect);
            var iconTex = TEDB.LoadIcon(row.icon);
            var nIcon = (Texture2D)EditorGUI.ObjectField(iconRect, iconTex, typeof(Texture2D), false);
            if (nIcon != iconTex && nIcon != null) row.icon = AssetDatabase.GetAssetPath(nIcon);
            GUI.Label(Col(6, y2, 16), new GUIContent(string.IsNullOrEmpty(row.icon) ? TEGUI.Colored("不能为空", TEGUI.ColError) : row.icon, row.icon), TEGUI.SmallGray);
            x += s_ColW[6];

            // 7 模型路径
            var modelRect = Col(7, y1);
            var model = TEDB.LoadPrefab(row.modelPath);
            bool modelBad = !string.IsNullOrEmpty(row.modelPath) && model == null;
            if (modelBad) Bad(modelRect);
            var nModel = (GameObject)EditorGUI.ObjectField(modelRect, model, typeof(GameObject), false);
            if (nModel != model) row.modelPath = nModel != null ? AssetDatabase.GetAssetPath(nModel) : "";
            GUI.Label(Col(7, y2, 16), new GUIContent(string.IsNullOrEmpty(row.modelPath) ? "（可为空）" : row.modelPath, row.modelPath), TEGUI.SmallGray);
            x += s_ColW[7];

            // 8 占据空间
            var boxes = OccupyUtil.Parse(row.occupy);
            string occ = boxes.Count == 0 ? "默认 1 格" : boxes.Count == 1 ? $"{boxes[0].size.x:0.##}×{boxes[0].size.y:0.##}×{boxes[0].size.z:0.##} m" : $"{boxes.Count}个Box";
            bool occBad = row.occupy.Count % 6 != 0;
            var occRect = Col(8, y1);
            if (occBad) Bad(occRect);
            GUI.Label(occRect, occBad ? TEGUI.Colored("数量不是6的倍数", TEGUI.ColError) : occ, TEGUI.RichLabel);
            GUI.Label(Col(8, y2, 16), CsvUtil.FormatFloatList(row.occupy), TEGUI.SmallGray);
            x += s_ColW[8];

            // 9 物品堆叠
            var stackRect = Col(9, y1);
            if (row.stack < 1) Bad(stackRect);
            row.stack = EditorGUI.IntField(stackRect, row.stack);
            x += s_ColW[9];

            // 10 材质（地砖用：普通地砖填材质，换地形地砖面的材质；不填 = 只输出地砖拓扑中的 Prefab）
            var matRect = Col(10, y1);
            var mat = TEDB.LoadMaterial(row.material);
            if (row.HasMaterial && mat == null) Bad(matRect);
            var nMat = (Material)EditorGUI.ObjectField(matRect, mat, typeof(Material), false);
            if (nMat != mat) row.material = nMat != null ? AssetDatabase.GetAssetPath(nMat) : "";
            string matHint = !row.IsTile ? "（地砖用）" : row.HasMaterial ? row.material : "未填：只输出拓扑中的 Prefab";
            GUI.Label(Col(10, y2, 16), new GUIContent(matHint, row.material), TEGUI.SmallGray);
            x += s_ColW[10];

            // 11 操作
            if (GUI.Button(new Rect(x, y1, 28, 18), new GUIContent("图", "根据模型生成图标"), EditorStyles.miniButtonLeft))
            {
                var target = row;
                Defer(() => GenerateIcons(db, new List<AssetRow> { target }));
            }
            if (GUI.Button(new Rect(x + 28, y1, 22, 18), new GUIContent("×", "删除此行"), EditorStyles.miniButtonRight))
            {
                var target = row;
                Defer(() => DeleteAssetRow(db, target));
            }
        }

        // ------------------------------------------------------------------ 详情：占据空间

        void DrawAssetDetail(TopoDatabase db, AssetRow row)
        {
            EditorGUILayout.BeginHorizontal();

            // 左：信息
            EditorGUILayout.BeginVertical(GUILayout.Width(220));
            GUILayout.Label($"<b>{row.id}</b>  {row.name}", TEGUI.BigTitle);
            var ir = GUILayoutUtility.GetRect(96, 96, GUILayout.Width(96), GUILayout.Height(96));
            TEGUI.DrawIcon(ir, TEDB.GetAssetIcon(row), "无图标");
            GUILayout.Label($"一级类型：{row.type1} {TEDefine.Type1Name(row.type1)}  （放入 {(TEDefine.SlotInTerrainRoot(row.Slot) ? "Terrain" : "Item")} 节点）", TEGUI.SmallGray);
            GUILayout.Label($"二级类型：{TEDB.Type2Label(row.type2)}", TEGUI.SmallGray);
            GUILayout.Label($"拓扑：{TEDB.TopologyLabel(row.topologyId)}", TEGUI.SmallGray);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("生成图标", EditorStyles.miniButtonLeft)) Defer(() => GenerateIcons(db, new List<AssetRow> { row }));
            using (new EditorGUI.DisabledScope(TEDB.LoadPrefab(row.modelPath) == null))
            {
                if (GUILayout.Button("定位模型", EditorStyles.miniButtonRight)) EditorGUIUtility.PingObject(TEDB.LoadPrefab(row.modelPath));
            }
            EditorGUILayout.EndHorizontal();
            if (GUILayout.Button("在绘制编辑器中选中", EditorStyles.miniButton))
            {
                var w = WorldPaintWindow.Open();
                w.SelectAsset(row.id);
            }
            EditorGUILayout.EndVertical();

            // 中：占据空间编辑
            EditorGUILayout.BeginVertical(GUILayout.Width(560));
            TEGUI.SectionHeader("占据空间", "每6个数为一个Box：中心偏移 X,Y,Z + 尺寸 X,Y,Z（单位：米，相对模型原点）");
            EditorGUI.BeginChangeCheck();
            var rawText = CsvUtil.FormatFloatList(row.occupy);
            var raw = EditorGUILayout.DelayedTextField("原始数据", rawText);
            if (raw != rawText) row.occupy = CsvUtil.ParseFloatList(raw);

            var boxes = OccupyUtil.Parse(row.occupy);
            bool modified = false;
            for (int i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label($"Box{i + 1}", TEGUI.Bold, GUILayout.Width(40));
                GUILayout.Label("中心", GUILayout.Width(28));
                var center = EditorGUILayout.Vector3Field(GUIContent.none, b.center, GUILayout.Width(190));
                GUILayout.Label("尺寸", GUILayout.Width(28));
                var size = Vector3.Max(EditorGUILayout.Vector3Field(GUIContent.none, b.size, GUILayout.Width(190)), Vector3.zero);
                if (center != b.center || size != b.size)
                {
                    boxes[i] = new OccupyBox { center = center, size = size };
                    modified = true;
                }
                if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22)))
                {
                    boxes.RemoveAt(i);
                    modified = true;
                    EditorGUILayout.EndHorizontal();
                    break;
                }
                EditorGUILayout.EndHorizontal();
            }
            if (boxes.Count == 0) GUILayout.Label("未配置占据空间：默认只占据锚点所在的 1 格", TEGUI.SmallGray);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("+ 添加Box", EditorStyles.miniButtonLeft, GUILayout.Width(80)))
            {
                boxes.Add(new OccupyBox { center = new Vector3(0, 0.5f, 0), size = Vector3.one });
                modified = true;
            }
            var model = TEDB.LoadPrefab(row.modelPath);
            using (new EditorGUI.DisabledScope(model == null))
            {
                if (GUILayout.Button(new GUIContent("按模型计算", "根据模型网格的包围盒重新计算（覆盖现有数据）"), EditorStyles.miniButtonMid, GUILayout.Width(80))
                    && OccupyCalculator.FromModel(model, out var mc, out var ms))
                {
                    boxes.Clear();
                    boxes.Add(new OccupyBox { center = mc, size = ms });
                    modified = true;
                }
            }
            if (GUILayout.Button("清空(默认1格)", EditorStyles.miniButtonRight, GUILayout.Width(90)))
            {
                boxes.Clear();
                modified = true;
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (modified) OccupyUtil.Write(boxes, row.occupy);
            GUILayout.Label($"放到网格上时按格子尺寸 {TEDefine.DefaultCellSize}m、层高 {TEDefine.DefaultLayerHeight}m 换算占据的格子（超出格子不到10%忽略）。物体旋转时占据空间随之旋转，同一槽位（一级类型）之间互相阻挡。", TEGUI.SmallGray);
            if (EditorGUI.EndChangeCheck()) GUIUtility.ExitGUI();
            EditorGUILayout.EndVertical();

            // 右：可视化
            EditorGUILayout.BeginVertical();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("俯视预览  旋转", GUILayout.Width(84));
            m_OccPreviewRot = GUILayout.Toolbar(m_OccPreviewRot, new[] { "0°", "90°", "180°", "270°" }, EditorStyles.miniButton, GUILayout.Width(200));
            EditorGUILayout.EndHorizontal();
            DrawOccupyPreview(row, m_OccPreviewRot);
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        static void DrawOccupyPreview(AssetRow row, int rot)
        {
            var cells = new List<Vector3Int>();
            OccupyUtil.GetCells(row.occupy, Vector3Int.zero, rot, cells);
            var min = Vector3Int.zero;
            var max = Vector3Int.zero;
            foreach (var c in cells)
            {
                min = Vector3Int.Min(min, c);
                max = Vector3Int.Max(max, c);
            }
            min -= new Vector3Int(1, 0, 1);
            max += new Vector3Int(1, 0, 1);
            int w = max.x - min.x + 1, d = max.z - min.z + 1;
            int layers = max.y - min.y + 1;
            float cs = Mathf.Clamp(150f / Mathf.Max(w, d), 8, 22);
            float gw = w * cs, gh = d * cs;
            var area = GUILayoutUtility.GetRect(Mathf.Min(layers, 4) * (gw + 16), gh + 20, GUILayout.ExpandWidth(false));
            var set = new HashSet<Vector3Int>(cells);
            for (int li = 0; li < Mathf.Min(layers, 4); li++)
            {
                int y = max.y - li;
                float ox = area.x + li * (gw + 16);
                GUI.Label(new Rect(ox, area.y, gw, 16), $"层 {(y >= 0 ? "+" : "")}{y}", TEGUI.CenterSmall);
                for (int z = max.z; z >= min.z; z--)
                for (int x = min.x; x <= max.x; x++)
                {
                    var r = new Rect(ox + (x - min.x) * cs, area.y + 18 + (max.z - z) * cs, cs - 1, cs - 1);
                    bool occ = set.Contains(new Vector3Int(x, y, z));
                    EditorGUI.DrawRect(r, occ ? TEGUI.SlotColors[row.Slot] : new Color(0.2f, 0.2f, 0.2f));
                    if (x == 0 && z == 0 && y == 0) TEGUI.DrawBorder(r, TEGUI.ColCenter, 2);
                }
            }
            GUILayout.Label("橙框 = 锚点格（绘制位置），上方为前(+Z)", TEGUI.SmallGray);
        }

        // ------------------------------------------------------------------ 行操作

        void AddAssetRow(AssetTable table, int type1)
        {
            var row = new AssetRow { id = table.SuggestNextId(type1), name = "新" + TEDefine.Type1Name(type1), type1 = type1 };
            for (int i = 0; i < table.extraName.Count; i++) row.extra.Add("");
            table.rows.Add(row);
            table.MarkDirty();
            SelectAsset(row);
            m_AssetFilter = 0;
            m_AssetSearch = "";
            m_AssetScroll.y = float.MaxValue;
        }

        void DuplicateAssetRow(AssetTable table, AssetRow src)
        {
            if (src == null) return;
            var row = src.Clone();
            row.id = table.SuggestNextId(src.type1);
            row.name = src.name + "_副本";
            row.icon = "";
            int idx = table.rows.IndexOf(src);
            table.rows.Insert(idx + 1, row);
            table.MarkDirty();
            SelectAsset(row);
        }

        void DeleteAssetRow(TopoDatabase db, AssetRow row)
        {
            if (row == null) return;
            int refs = CountAssetRefs(db, row.id);
            if (!EditorUtility.DisplayDialog("删除资产", $"确定删除 {row.id} {row.name}？" + (refs > 0 ? $"\n\n该ID被 {refs} 处集合/规则/变体引用。" : "") + "\n（可用 Ctrl+Z 撤销）", "删除", "取消")) return;
            db.assets.rows.Remove(row);
            db.assets.MarkDirty();
            SelectAsset(null);
        }

        static int CountAssetRefs(TopoDatabase db, int id)
        {
            int n = db.collections.collections.Sum(c => c.ids.Count(x => x == id));
            foreach (var t in db.topologies)
            {
                if (t.variantId == id) n++;
                foreach (var r in t.rules)
                foreach (var c in r.cells)
                    if (c.IsMatch && c.field == MatchField.Id) n += c.values.Count(x => x == id);
            }
            return n;
        }

        void ChangeAssetId(TopoDatabase db, AssetRow row, int newId)
        {
            if (newId <= 0)
            {
                EditorUtility.DisplayDialog("修改ID", "ID必须为正整数", "确定");
                return;
            }
            if (db.assets.rows.Exists(r => r != row && r.id == newId))
            {
                EditorUtility.DisplayDialog("修改ID", $"ID {newId} 已存在", "确定");
                return;
            }
            int old = row.id;
            int refs = CountAssetRefs(db, old);
            var map = WorldBuilder.FindWorld();
            int sceneRefs = map != null ? map.Objects.Count(p => p.assetId == old) : 0;
            bool update = (refs + sceneRefs) > 0 && EditorUtility.DisplayDialog("修改ID",
                $"ID {old} 被 {refs} 处集合/规则/变体引用，当前场景中有 {sceneRefs} 个物体使用。\n是否同步更新为 {newId}？", "同步更新", "不更新");
            row.id = newId;
            m_SelAssetId = newId;
            db.assets.MarkDirty();
            if (!update) return;

            foreach (var c in db.collections.collections)
                for (int i = 0; i < c.ids.Count; i++) if (c.ids[i] == old) c.ids[i] = newId;
            TEDB.MarkModified(db.collections);
            foreach (var t in db.topologies)
            {
                bool changed = false;
                if (t.variantId == old) { t.variantId = newId; changed = true; }
                foreach (var r in t.rules)
                foreach (var c in r.cells)
                {
                    if (!c.IsMatch || c.field != MatchField.Id) continue;
                    for (int i = 0; i < c.values.Count; i++) if (c.values[i] == old) { c.values[i] = newId; changed = true; }
                }
                if (changed) TEDB.MarkModified(t);
            }
            if (sceneRefs > 0)
            {
                Undo.RecordObject(map, "修改资产ID");
                foreach (var p in map.Objects) if (p.assetId == old) p.assetId = newId;
                map.InvalidateCache();
                WorldBuilder.RefreshAll(map, false);
            }
        }

        void GenerateIcons(TopoDatabase db, List<AssetRow> rows)
        {
            if (rows.Count == 0)
            {
                ShowNotification(new GUIContent("没有需要生成图标的行"));
                return;
            }
            int ok = 0, fail = 0;
            try
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    EditorUtility.DisplayProgressBar("生成图标", $"{rows[i].id} {rows[i].name}", i / (float)rows.Count);
                    if (IconGenerator.Generate(rows[i])) ok++;
                    else fail++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
            TEDB.MarkModified(db.assets);
            ShowNotification(new GUIContent($"生成成功 {ok} 个" + (fail > 0 ? $"，{fail} 个没有可用模型" : "")));
        }

        void OpenCsvExternally(AssetTable table)
        {
            if (TEDB.IsDirty(table) || !File.Exists(TEPaths.ToFull(TEPaths.AssetTableFile)))
            {
                int c = EditorUtility.DisplayDialogComplex("外部打开资产表", "资产表有未保存的修改，是否先保存？\n（外部修改保存后切回 Unity 会自动重新加载）", "保存并打开", "取消", "直接打开");
                if (c == 1) return;
                if (c == 0 && !(CheckAssetTableBeforeSave(TEDB.DB) && TEDB.Save(table))) return;
            }
            var full = TEPaths.ToFull(TEPaths.AssetTableFile);
            if (!File.Exists(full)) TEDB.Save(table);
            EditorUtility.OpenWithDefaultApp(full);
        }

        // ================================================================== 一级类型页签

        void DrawType1Page(TopoDatabase db)
        {
            var table = db.assets;
            var counts = table.rows.GroupBy(r => r.type1).ToDictionary(g => g.Key, g => g.Count());
            float[] w = { 90, 160, 120, 60, 0 };

            m_TypeScroll = EditorGUILayout.BeginScrollView(m_TypeScroll);
            TypeHeader(new[] { "一级类型ID", "名称", "节点", "资产数", "说明" }, w);
            int i = 0;
            foreach (var t in table.type1Defs)
            {
                var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(22));
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(r, i++ % 2 == 0 ? new Color(0, 0, 0, 0.12f) : new Color(0, 0, 0, 0.04f));
                    EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), TEGUI.SlotColors[TEDefine.SlotOfType1(t.id)]);
                }
                GUILayout.Space(6);
                GUILayout.Label(t.id.ToString(), GUILayout.Width(w[0] - 6));
                t.name = EditorGUILayout.TextField(t.name, GUILayout.Width(w[1] - 8));
                GUILayout.Space(8);
                GUILayout.Label(TEDefine.SlotInTerrainRoot(TEDefine.SlotOfType1(t.id)) ? "Terrain" : "Item", GUILayout.Width(w[2]));
                GUILayout.Label(counts.TryGetValue(t.id, out int n) ? n.ToString() : "0", GUILayout.Width(w[3]));
                t.desc = EditorGUILayout.TextField(t.desc);
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        // ================================================================== 二级类型页签

        void DrawType2Page(TopoDatabase db)
        {
            var table = db.assets;
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var addRect = GUILayoutUtility.GetRect(new GUIContent("+ 新增 ▼"), EditorStyles.toolbarDropDown, GUILayout.Width(66));
            if (GUI.Button(addRect, "+ 新增 ▼", EditorStyles.toolbarDropDown))
            {
                var m = new GenericMenu();
                for (int t = 1; t <= TEDefine.SlotCount; t++)
                {
                    int type = t;
                    m.AddItem(new GUIContent($"{t} {TEDefine.Type1Name(t)}"), false, () => Defer(() => AddType2(table, type)));
                }
                m.DropDown(addRect);
            }
            if (GUILayout.Button("按ID排序", EditorStyles.toolbarButton, GUILayout.Width(60)))
                Defer(() => table.type2Defs.Sort((a, b) => a.id.CompareTo(b.id)));
            GUILayout.Space(8);
            int nf = GUILayout.Toolbar(m_Type2PageFilter, PickerPopup.AssetCategories, EditorStyles.toolbarButton, GUILayout.Width(220));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{table.type2Defs.Count} 个", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            if (nf != m_Type2PageFilter)
            {
                m_Type2PageFilter = nf;
                GUIUtility.ExitGUI();
            }

            var counts = table.rows.GroupBy(r => r.type2).ToDictionary(g => g.Key, g => g.Count());
            var dup = new HashSet<int>(table.type2Defs.GroupBy(t => t.id).Where(g => g.Count() > 1).Select(g => g.Key));
            float[] w = { 90, 160, 120, 60, 0, 28 };

            m_TypeScroll = EditorGUILayout.BeginScrollView(m_TypeScroll);
            TypeHeader(new[] { "二级类型ID", "名称", "所属一级类型", "资产数", "说明" }, w);
            int i = 0;
            foreach (var t in table.type2Defs)
            {
                if (m_Type2PageFilter > 0 && t.type1 != m_Type2PageFilter) continue;
                var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(22));
                if (Event.current.type == EventType.Repaint)
                {
                    EditorGUI.DrawRect(r, i++ % 2 == 0 ? new Color(0, 0, 0, 0.12f) : new Color(0, 0, 0, 0.04f));
                    EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), TEDefine.IsValidType1(t.type1) ? TEGUI.SlotColors[TEDefine.SlotOfType1(t.type1)] : TEGUI.ColError);
                }
                GUILayout.Space(6);
                var old = GUI.backgroundColor;
                if (dup.Contains(t.id) || t.id <= 0) GUI.backgroundColor = new Color(1f, 0.45f, 0.45f);
                int nid = EditorGUILayout.DelayedIntField(t.id, GUILayout.Width(w[0] - 14));
                GUI.backgroundColor = old;
                if (nid != t.id)
                {
                    var target = t;
                    Defer(() => ChangeType2Id(db, target, nid));
                }
                GUILayout.Space(8);
                t.name = EditorGUILayout.TextField(t.name, GUILayout.Width(w[1] - 8));
                GUILayout.Space(8);
                var nt = EditorGUILayout.IntPopup(t.type1, Type1Options, s_Type1Values, GUILayout.Width(w[2] - 8));
                if (nt != t.type1)
                {
                    var target = t;
                    Defer(() => ChangeType2Parent(db, target, nt));
                }
                GUILayout.Space(8);
                GUILayout.Label(counts.TryGetValue(t.id, out int n) ? n.ToString() : "0", GUILayout.Width(w[3]));
                t.desc = EditorGUILayout.TextField(t.desc);
                if (GUILayout.Button(new GUIContent("×", "删除"), EditorStyles.miniButton, GUILayout.Width(22)))
                {
                    var target = t;
                    Defer(() => DeleteType2(db, target));
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        static void TypeHeader(string[] titles, float[] w)
        {
            var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(20));
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, TEGUI.ColHeaderBg);
            GUILayout.Space(6);
            for (int i = 0; i < titles.Length; i++)
            {
                if (w[i] > 0) GUILayout.Label(titles[i], EditorStyles.boldLabel, GUILayout.Width(w[i]));
                else GUILayout.Label(titles[i], EditorStyles.boldLabel);
            }
            EditorGUILayout.EndHorizontal();
        }

        void AddType2(AssetTable table, int type1)
        {
            table.type2Defs.Add(new TypeDef { id = table.SuggestNextType2(type1), type1 = type1 });
            table.MarkDirty();
            if (m_Type2PageFilter > 0 && m_Type2PageFilter != type1) m_Type2PageFilter = 0;
            m_TypeScroll.y = float.MaxValue;
        }

        static int CountType2Refs(TopoDatabase db, int id, out int ruleRefs)
        {
            ruleRefs = 0;
            foreach (var t in db.topologies)
            foreach (var r in t.rules)
            foreach (var c in r.cells)
                if (c.IsMatch && c.field == MatchField.Type2 && c.values.Contains(id)) ruleRefs++;
            return db.assets.rows.Count(a => a.type2 == id);
        }

        void ChangeType2Id(TopoDatabase db, TypeDef def, int newId)
        {
            var table = db.assets;
            if (newId <= 0 || table.type2Defs.Exists(t => t != def && t.id == newId))
            {
                EditorUtility.DisplayDialog("修改二级类型ID", newId <= 0 ? "ID 必须为正整数" : $"二级类型 {newId} 已存在", "确定");
                return;
            }
            int old = def.id;
            int assetRefs = CountType2Refs(db, old, out int ruleRefs);
            bool update = assetRefs + ruleRefs > 0 && EditorUtility.DisplayDialog("修改二级类型ID",
                $"二级类型 {old} 被 {assetRefs} 个资产、{ruleRefs} 处规则格子使用，是否同步改为 {newId}？", "同步更新", "不更新");
            def.id = newId;
            if (update)
            {
                foreach (var a in table.rows) if (a.type2 == old) a.type2 = newId;
                foreach (var t in db.topologies)
                {
                    bool changed = false;
                    foreach (var r in t.rules)
                    foreach (var c in r.cells)
                    {
                        if (!c.IsMatch || c.field != MatchField.Type2) continue;
                        for (int i = 0; i < c.values.Count; i++)
                            if (c.values[i] == old) { c.values[i] = newId; changed = true; }
                    }
                    if (changed) TEDB.MarkModified(t);
                }
            }
            table.MarkDirty();
        }

        void ChangeType2Parent(TopoDatabase db, TypeDef def, int newType1)
        {
            int n = db.assets.rows.Count(a => a.type2 == def.id && a.type1 != newType1);
            if (n > 0 && !EditorUtility.DisplayDialog("修改所属一级类型",
                    $"有 {n} 个资产使用二级类型 {def.id} {def.name}，但一级类型不是 {TEDefine.Type1Name(newType1)}，修改后这些资产会提示类型不一致。是否继续？", "继续", "取消"))
                return;
            def.type1 = newType1;
        }

        void DeleteType2(TopoDatabase db, TypeDef def)
        {
            int assetRefs = CountType2Refs(db, def.id, out int ruleRefs);
            string msg = $"删除二级类型 {def.id} {def.name}？";
            if (assetRefs + ruleRefs > 0) msg += $"\n{assetRefs} 个资产、{ruleRefs} 处规则格子正在使用，删除后会显示为“未定义”。";
            if (!EditorUtility.DisplayDialog("删除二级类型", msg + "\n（可 Ctrl+Z 撤销）", "删除", "取消")) return;
            db.assets.type2Defs.Remove(def);
            db.assets.MarkDirty();
        }
    }
}
