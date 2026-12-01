using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    public partial class TopologyEditorWindow
    {
        [SerializeField] int m_SelTopoId = -1;
        [SerializeField] int m_SelRule = -1;
        [SerializeField] RuleGridSelection m_GridSel = new RuleGridSelection();
        [SerializeField] string m_TopoSearch = "";
        [SerializeField] bool m_AdaptiveZoom = true;
        [SerializeField] float m_CellSize = 60;
        [SerializeField] bool m_ShowTransformPreview;

        Vector2 m_TopoScroll, m_MidScroll, m_DetailScroll;
        TopologyData m_SelTopoRef;
        TopoDatabase m_SelTopoDb;
        TopoRule m_SelRuleRef;
        readonly List<AssetRow> m_Owners = new List<AssetRow>();
        readonly List<GridTransform> m_Ts = new List<GridTransform>();
        readonly List<ValidationIssue> m_RuleIssues = new List<ValidationIssue>();

        const float LeftW = 210f;
        const float MidW = 280f;
        const string RuleClipPrefix = "TERULE:";

        // ================================================================== 选择

        TopologyData SelectedTopology
        {
            get
            {
                var db = TEDB.DB;
                if (m_SelTopoRef != null && m_SelTopoDb == db && db.topologies.Contains(m_SelTopoRef)) return m_SelTopoRef;
                m_SelTopoRef = db.topologies.Find(t => t.topologyId == m_SelTopoId);
                m_SelTopoDb = db;
                return m_SelTopoRef;
            }
        }

        TopoRule SelectedRule
        {
            get
            {
                var t = SelectedTopology;
                if (t == null) return null;
                if (m_SelRuleRef != null && t.rules.Contains(m_SelRuleRef)) return m_SelRuleRef;
                m_SelRuleRef = m_SelRule >= 0 && m_SelRule < t.rules.Count ? t.rules[m_SelRule] : null;
                return m_SelRuleRef;
            }
        }

        int SelectedRuleIndex
        {
            get
            {
                var t = SelectedTopology;
                var r = SelectedRule;
                return t != null && r != null ? t.rules.IndexOf(r) : -1;
            }
        }

        void SelectTopology(int id) => SelectTopologyRef(TEDB.DB.topologies.Find(x => x.topologyId == id));

        void SelectTopologyRef(TopologyData t)
        {
            m_SelTopoRef = t;
            m_SelTopoDb = TEDB.DB;
            m_SelTopoId = t != null ? t.topologyId : -1;
            m_SelRuleRef = null;
            m_SelRule = t != null && t.rules.Count > 0 ? 0 : -1;
            m_GridSel.Clear();
            GUI.FocusControl(null);
        }

        void SelectRule(int index)
        {
            var t = SelectedTopology;
            m_SelRule = t != null ? Mathf.Clamp(index, -1, t.rules.Count - 1) : -1;
            m_SelRuleRef = t != null && m_SelRule >= 0 ? t.rules[m_SelRule] : null;
            m_GridSel.Clear();
            GUI.FocusControl(null);
        }

        static string RuleDisplayName(TopoRule r) => string.IsNullOrEmpty(r.name) ? TEGUI.Colored("未命名", Color.gray) : r.name;
        static string TopoDisplayName(TopologyData t) => string.IsNullOrEmpty(t.name) ? TEGUI.Colored("未命名", Color.gray) : t.name;

        // ================================================================== 页面

        void DrawRulesTab(TopoDatabase db)
        {
            var topo = SelectedTopology;
            if (topo != null && Event.current.type == EventType.Layout)
            {
                m_SelTopoId = topo.topologyId;
                m_SelRule = SelectedRuleIndex;
            }

            EditorGUILayout.BeginHorizontal();
            DrawTopologyList(db);
            DrawVLine();
            DrawTopologyInfo(db, topo);
            DrawVLine();
            DrawRuleDetail(db, topo);
            EditorGUILayout.EndHorizontal();
        }

        static void DrawVLine()
        {
            var r = GUILayoutUtility.GetRect(1, 1, GUILayout.Width(1), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.4f));
        }

        // ------------------------------------------------------------------ 第一栏：拓扑列表

        void DrawTopologyList(TopoDatabase db)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(LeftW));
            TEGUI.SectionHeader("拓扑列表");
            var ns = EditorGUILayout.TextField(m_TopoSearch, EditorStyles.toolbarSearchField);
            if (ns != m_TopoSearch)
            {
                m_TopoSearch = ns;
                GUIUtility.ExitGUI();
            }

            m_TopoScroll = EditorGUILayout.BeginScrollView(m_TopoScroll);
            var sel = SelectedTopology;
            var search = m_TopoSearch.Trim();
            var e = Event.current;
            foreach (var t in db.topologies)
            {
                db.AssetsUsingTopology(t.topologyId, m_Owners);
                string ids = m_Owners.Count > 0 ? string.Join(", ", m_Owners.Select(o => o.id)) : "";
                if (search.Length > 0 && !$"{t.topologyId} {t.name} {ids}".Contains(search)) continue;

                var r = GUILayoutUtility.GetRect(10, 36, GUILayout.ExpandWidth(true));
                if (t == sel) EditorGUI.DrawRect(r, TEGUI.ColRowSel);
                else if (r.Contains(e.mousePosition)) EditorGUI.DrawRect(r, TEGUI.ColRowHover);

                var delRect = new Rect(r.xMax - 22, r.y + 9, 20, 18);
                bool dirty = TEDB.IsDirty(t);
                GUI.Label(new Rect(r.x + 4, r.y + 2, r.width - 30, 18),
                    $"<b>{t.topologyId}</b>  {TopoDisplayName(t)}{(dirty ? TEGUI.Colored(" *", TEGUI.ColWarn) : "")}", TEGUI.RichLabel);
                GUI.Label(new Rect(r.x + 4, r.y + 18, r.width - 30, 16), ids.Length > 0 ? ids : "—", TEGUI.SmallGray);

                var target = t;
                if (GUI.Button(delRect, new GUIContent("×", "删除拓扑"), EditorStyles.miniButton))
                    Defer(() => DeleteTopology(target));

                if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                {
                    if (e.button == 0) Defer(() => SelectTopologyRef(target));
                    else if (e.button == 1)
                    {
                        var m = new GenericMenu();
                        m.AddItem(new GUIContent("复制拓扑"), false, () => DuplicateTopology(target));
                        m.AddItem(new GUIContent("删除拓扑"), false, () => DeleteTopology(target));
                        m.ShowAsContext();
                    }
                    e.Use();
                }
            }
            EditorGUILayout.EndScrollView();

            if (GUILayout.Button("+ 新建拓扑", GUILayout.Height(22)))
                Defer(() => SelectTopologyRef(TEDB.CreateTopology("")));
            GUILayout.Space(4);
            EditorGUILayout.EndVertical();
        }

        void DuplicateTopology(TopologyData src)
        {
            if (src == null) return;
            var t = TEDB.CreateTopology("");
            int id = t.topologyId;
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(src), t);
            t.topologyId = id;
            t.name = string.IsNullOrEmpty(src.name) ? "" : src.name + "_副本";
            t.variantId = 0;
            t.Sanitize();
            TEDB.MarkModified(t);
            SelectTopologyRef(t);
            Repaint();
        }

        void DeleteTopology(TopologyData t)
        {
            if (t == null) return;
            var db = TEDB.DB;
            db.AssetsUsingTopology(t.topologyId, m_Owners);
            string msg = $"删除拓扑 {t.topologyId} {t.name}？\n数据文件会被删除。";
            if (m_Owners.Count > 0) msg += $"\n关联物体（{string.Join(", ", m_Owners.Select(o => o.id))}）的拓扑ID会被清空。";
            if (!EditorUtility.DisplayDialog("删除拓扑", msg, "删除", "取消")) return;

            if (m_Owners.Count > 0)
            {
                foreach (var o in m_Owners) o.topologyId = 0;
                TEDB.MarkModified(db.assets);
            }
            bool wasSelected = SelectedTopology == t;
            m_Undo.Remove(t);
            TEDB.DeleteTopology(t);
            if (wasSelected) SelectTopologyRef(db.topologies.Count > 0 ? db.topologies[0] : null);
            Repaint();
        }

        // ------------------------------------------------------------------ 第二栏：基础信息 + 规则列表

        void DrawTopologyInfo(TopoDatabase db, TopologyData topo)
        {
            EditorGUILayout.BeginVertical(GUILayout.Width(MidW));
            m_MidScroll = EditorGUILayout.BeginScrollView(m_MidScroll);
            if (topo == null)
            {
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();
                return;
            }

            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 56;

            // 基础信息
            TEGUI.SectionHeader("基础信息");
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.IntField("拓扑ID", topo.topologyId);
            topo.name = EditorGUILayout.TextField("名称", topo.name);

            // 关联物体
            db.AssetsUsingTopology(topo.topologyId, m_Owners);
            string owners = string.Join(";", m_Owners.Select(o => o.id));
            EditorGUILayout.BeginHorizontal();
            string nOwners = EditorGUILayout.DelayedTextField(new GUIContent("关联物体", OwnersTooltip()), owners);
            if (nOwners != owners)
            {
                var ids = CsvUtil.ParseIntList(nOwners);
                Defer(() => SetOwners(topo, ids));
            }
            var ownRect = GUILayoutUtility.GetRect(new GUIContent("…"), EditorStyles.miniButton, GUILayout.Width(22));
            if (GUI.Button(ownRect, "…", EditorStyles.miniButton))
            {
                var items = PickerPopup.AssetItems();
                foreach (var it in items)
                {
                    var a = db.GetAsset(it.id);
                    if (a != null && a.topologyId > 0 && a.topologyId != topo.topologyId) it.label += $"  (拓扑 {a.topologyId})";
                }
                PickerPopup.Show(ownRect, "关联物体", items, true, m_Owners.Select(o => o.id),
                    list => SetOwners(topo, list), PickerPopup.AssetCategories, this);
            }
            EditorGUILayout.EndHorizontal();

            // 变体
            var variantErr = TopoValidator.CheckVariant(db, topo, out _, out _);
            EditorGUILayout.BeginHorizontal();
            var oldBg = GUI.backgroundColor;
            if (variantErr != null) GUI.backgroundColor = new Color(1f, 0.45f, 0.45f);
            int v = EditorGUILayout.DelayedIntField(new GUIContent("变体", variantErr ?? VariantTooltip(db, topo)), topo.variantId);
            GUI.backgroundColor = oldBg;
            if (v != topo.variantId) Defer(() => TrySetVariant(topo, v));
            var vr = GUILayoutUtility.GetRect(new GUIContent("…"), EditorStyles.miniButton, GUILayout.Width(22));
            if (GUI.Button(vr, "…", EditorStyles.miniButton))
            {
                PickerPopup.Show(vr, "变体", PickerPopup.AssetItems(), false, new[] { topo.variantId },
                    list => { if (list.Count > 0) TrySetVariant(topo, list[0]); }, PickerPopup.AssetCategories, this);
            }
            EditorGUILayout.EndHorizontal();

            GUILayout.Label("备注");
            topo.desc = EditorGUILayout.TextArea(topo.desc, GUILayout.MinHeight(48));

            // 规则列表
            TEGUI.SectionHeader("规则列表");
            DrawRuleTree(topo);

            EditorGUIUtility.labelWidth = lw;
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        string OwnersTooltip()
        {
            if (m_Owners.Count == 0) return "资产表中“拓扑ID”为本拓扑的物体。多个ID用 ; 分隔";
            return string.Join("\n", m_Owners.Select(o => $"{o.id} {o.name}  [{TEDefine.Type1Name(o.type1)} / {TEDB.Type2Label(o.type2)}]"));
        }

        static string VariantTooltip(TopoDatabase db, TopologyData topo)
        {
            if (topo.variantId <= 0) return "所有规则都未命中时，改用变体ID绘制。0 = 无变体";
            var a = db.GetAsset(topo.variantId);
            return a != null ? $"{a.id} {a.name}  [{TEDefine.Type1Name(a.type1)} / {TEDB.Type2Label(a.type2)}]  拓扑 {TEDB.TopologyLabel(a.topologyId)}" : "";
        }

        /// <summary>设置关联物体：一个物体只能对应一个拓扑ID</summary>
        void SetOwners(TopologyData topo, List<int> ids)
        {
            var db = TEDB.DB;
            var missing = ids.Where(id => db.GetAsset(id) == null).ToList();
            if (missing.Count > 0)
                EditorUtility.DisplayDialog("关联物体", "以下ID不在资产表中，已忽略：\n" + string.Join(", ", missing), "确定");
            ids = ids.Where(id => db.GetAsset(id) != null).Distinct().ToList();

            var others = ids.Select(db.GetAsset).Where(a => a.topologyId > 0 && a.topologyId != topo.topologyId).ToList();
            if (others.Count > 0 && !EditorUtility.DisplayDialog("关联物体",
                    "以下物体已关联其它拓扑，一个物体只能对应一个拓扑，是否改为关联本拓扑？\n" +
                    string.Join("\n", others.Select(a => $"{a.id} {a.name}（拓扑 {a.topologyId}）")), "改为本拓扑", "跳过这些物体"))
            {
                var skip = new HashSet<int>(others.Select(a => a.id));
                ids = ids.Where(id => !skip.Contains(id)).ToList();
            }

            bool changed = false;
            foreach (var a in db.assets.rows)
            {
                if (ids.Contains(a.id))
                {
                    if (a.topologyId != topo.topologyId) { a.topologyId = topo.topologyId; changed = true; }
                }
                else if (a.topologyId == topo.topologyId)
                {
                    a.topologyId = 0;
                    changed = true;
                }
            }
            if (changed) TEDB.MarkModified(db.assets);
            Repaint();
        }

        /// <summary>设置变体，带安全检查（存在 / 不是自身 / 无循环）</summary>
        void TrySetVariant(TopologyData topo, int id)
        {
            id = Mathf.Max(0, id);
            int old = topo.variantId;
            topo.variantId = id;
            var err = TopoValidator.CheckVariant(TEDB.DB, topo, out _, out _);
            if (err != null)
            {
                topo.variantId = old;
                EditorUtility.DisplayDialog("变体", err, "确定");
            }
            GUI.FocusControl(null);
            Repaint();
        }

        // ------------------------------------------------------------------ 规则树

        static readonly string[] s_OrderNames = { "平级", "顺序" };
        const string OrderTooltip = "平级：同一级的规则全部判定，满足的都输出\n" +
                                    "顺序：从上到下依次判定，一条满足后，同一级其后的规则不再判定";
        const string RulesClipPrefix = "TERULES:";
        const float RuleIndent = 14f;

        [System.Serializable]
        class RuleClip
        {
            public List<TopoRule> rules = new List<TopoRule>();
        }

        static int OrderToolbar(bool inOrder, float width) =>
            GUILayout.Toolbar(inOrder ? 1 : 0, s_OrderNames, EditorStyles.miniButton, GUILayout.Width(width));

        void DrawRuleTree(TopologyData topo)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("顶层判定", OrderTooltip), GUILayout.Width(56));
            topo.rulesInOrder = OrderToolbar(topo.rulesInOrder, 100) == 1;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            int dragId = GUIUtility.GetControlID(FocusType.Passive);
            m_RowRects.Clear();
            var box = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            var number = new List<int>(); // 每一级的序号（顺序判断时显示）
            for (int i = 0; i < topo.rules.Count; i++)
            {
                int d = topo.rules[i].depth;
                while (number.Count <= d) number.Add(0);
                number.RemoveRange(d + 1, number.Count - d - 1);
                number[d]++;
                m_RowRects.Add(DrawRuleRow(topo, i, number[d], dragId));
            }
            if (topo.rules.Count == 0) GUILayout.Label("没有规则，点击下方“+ 规则”添加", TEGUI.SmallGray);
            EditorGUILayout.EndVertical();
            HandleRuleDrag(topo, dragId);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("拖动 ≡ 调整同一级规则的顺序", TEGUI.SmallGray);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(new GUIContent("+ 规则", "在末尾添加顶层规则"), EditorStyles.miniButton, GUILayout.Width(60)))
                Defer(() => InsertRules(topo, new List<TopoRule> { new TopoRule() }, topo.rules.Count, 0));
            EditorGUILayout.EndHorizontal();

            // 列表空白处右键：粘贴到末尾
            var ev = Event.current;
            if (ev.type == EventType.MouseDown && ev.button == 1 && box.Contains(ev.mousePosition))
            {
                ShowRuleMenu(topo, -1);
                ev.Use();
            }
        }

        // ------------------------------------------------------------------ 拖动排序（只在同一级内移动，连同子规则）

        readonly List<Rect> m_RowRects = new List<Rect>();
        TopoRule m_DragRule;
        Vector2 m_DragStart;
        bool m_DraggingRule;
        int m_DropBefore = -1; // 插到这一条同级规则之前；-1 = 插到这一级末尾
        Rect m_DropLine;

        /// <summary>规则 i 所在这一级的范围 [start, end)</summary>
        static void GroupRange(TopologyData topo, int i, out int start, out int end)
        {
            int p = topo.ParentIndex(i);
            start = p + 1;
            end = p < 0 ? topo.rules.Count : topo.SubtreeEnd(p);
        }

        void HandleRuleDrag(TopologyData topo, int dragId)
        {
            if (m_DragRule == null) return;
            int i = topo.rules.IndexOf(m_DragRule);
            var e = Event.current;
            if (i < 0 || m_RowRects.Count != topo.rules.Count)
            {
                EndRuleDrag();
                return;
            }

            switch (e.GetTypeForControl(dragId))
            {
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != dragId) break;
                    if (!m_DraggingRule && (e.mousePosition - m_DragStart).sqrMagnitude > 16) m_DraggingRule = true;
                    if (m_DraggingRule) UpdateDropTarget(topo, i, e.mousePosition.y);
                    e.Use();
                    Repaint();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != dragId) break;
                    if (m_DraggingRule)
                    {
                        int target = m_DropBefore;
                        var rule = m_DragRule;
                        Defer(() => DropRule(topo, rule, target));
                    }
                    EndRuleDrag();
                    e.Use();
                    break;
                case EventType.Repaint:
                    if (!m_DraggingRule) break;
                    var src = m_RowRects[i];
                    EditorGUI.DrawRect(new Rect(src.x, src.y, src.width, m_RowRects[topo.SubtreeEnd(i) - 1].yMax - src.y), new Color(1, 1, 1, 0.08f));
                    EditorGUI.DrawRect(m_DropLine, TEGUI.ColCenter);
                    break;
            }
        }

        void EndRuleDrag()
        {
            if (m_DragRule != null && GUIUtility.hotControl != 0) GUIUtility.hotControl = 0;
            m_DragRule = null;
            m_DraggingRule = false;
            m_DropBefore = -1;
        }

        /// <summary>按鼠标高度找插入位置：只考虑同一级的规则</summary>
        void UpdateDropTarget(TopologyData topo, int i, float mouseY)
        {
            GroupRange(topo, i, out int start, out int end);
            int depth = topo.rules[i].depth;
            m_DropBefore = -1;
            float lineY = m_RowRects[end - 1].yMax;
            for (int s = start; s < end; s = topo.SubtreeEnd(s))
            {
                if (mouseY >= m_RowRects[s].center.y) continue;
                m_DropBefore = s;
                lineY = m_RowRects[s].yMin;
                break;
            }
            var row = m_RowRects[i];
            float x = row.x + 2 + depth * RuleIndent;
            m_DropLine = new Rect(x, lineY - 1, row.xMax - x, 2);
        }

        /// <summary>把规则（连同子规则）移到同一级的 target 之前（target = -1 为这一级末尾）</summary>
        void DropRule(TopologyData topo, TopoRule rule, int target)
        {
            int i = topo.rules.IndexOf(rule);
            if (i < 0) return;
            int end = topo.SubtreeEnd(i);
            if (target == i || target == end) return; // 位置没变
            int p = topo.ParentIndex(i);
            var parent = p >= 0 ? topo.rules[p] : null;
            var targetRule = target >= 0 ? topo.rules[target] : null;
            var block = TakeSubtree(topo, i);
            int at = targetRule != null
                ? topo.rules.IndexOf(targetRule)
                : parent != null ? topo.SubtreeEnd(topo.rules.IndexOf(parent)) : topo.rules.Count;
            topo.rules.InsertRange(at, block);
            SelectRuleRef(topo, rule);
        }

        Rect DrawRuleRow(TopologyData topo, int i, int number, int dragId)
        {
            var rule = topo.rules[i];
            var r = GUILayoutUtility.GetRect(10, 22, GUILayout.ExpandWidth(true));
            if (rule == SelectedRule) EditorGUI.DrawRect(r, TEGUI.ColRowSel);

            float x = r.x + 2 + rule.depth * RuleIndent;
            for (int d = 1; d <= rule.depth; d++)
                EditorGUI.DrawRect(new Rect(r.x + 2 + d * RuleIndent - 8, r.y, 1, r.height), new Color(1, 1, 1, 0.18f));

            // 拖动手柄：在同一级内调整顺序
            var handle = new Rect(x, r.y + 2, 12, r.height - 2);
            GUI.Label(handle, new GUIContent("≡", "拖动调整顺序（只在同一级内，连同子规则一起移动）"), TEGUI.SmallGray);
            EditorGUIUtility.AddCursorRect(handle, MouseCursor.Pan);
            x += 13;

            bool active = GUI.Toggle(new Rect(x, r.y + 3, 18, 16), !rule.hidden, new GUIContent("", "生效（不勾选时连同子规则一起不生效）"));
            if (active == rule.hidden) rule.hidden = !active;
            x += 20;

            bool hasChildren = topo.HasChildren(i);
            string label = (topo.GroupInOrder(i) ? TEGUI.Colored(number + ". ", TEGUI.ColCenter) : "") + RuleDisplayName(rule);
            float right = hasChildren ? 92 : 46;
            var labelRect = new Rect(x, r.y + 2, r.xMax - x - right, r.height - 2);
            GUI.Label(labelRect, new GUIContent(label, hasChildren ? "有子规则：只作为条件，不输出 Prefab" : ""), TEGUI.RichLabel);

            int idx = i;
            // 子规则这一级的判定方式：点击切换 平级 / 顺序
            if (hasChildren &&
                GUI.Button(new Rect(r.xMax - 90, r.y + 2, 44, 17),
                    new GUIContent(rule.childrenInOrder ? "▾顺序" : "▾平级", "子规则这一级的判定方式，点击切换\n" + OrderTooltip), EditorStyles.miniButton))
                rule.childrenInOrder = !rule.childrenInOrder;
            if (GUI.Button(new Rect(r.xMax - 44, r.y + 2, 20, 17), new GUIContent("+", "添加子规则"), EditorStyles.miniButton))
                Defer(() => AddChildRule(topo, idx));
            if (GUI.Button(new Rect(r.xMax - 22, r.y + 2, 20, 17), new GUIContent("×", "删除规则（连同子规则）"), EditorStyles.miniButton))
                Defer(() => RemoveRule(topo, idx));

            var e = Event.current;
            if (e.type == EventType.MouseDown && (labelRect.Contains(e.mousePosition) || handle.Contains(e.mousePosition)))
            {
                Defer(() => SelectRule(idx));
                if (e.button == 1) ShowRuleMenu(topo, idx);
                else if (e.button == 0)
                {
                    // 按住拖动：调整顺序（移动超过几个像素才开始拖动，单击仍是选中）
                    m_DragRule = rule;
                    m_DragStart = e.mousePosition;
                    m_DraggingRule = false;
                    GUIUtility.hotControl = dragId;
                }
                e.Use();
            }
            return r;
        }

        void ShowRuleMenu(TopologyData topo, int index)
        {
            var m = new GenericMenu();
            var clip = GetRuleClipboard();
            void Item(string name, bool enabled, System.Action action)
            {
                if (enabled) m.AddItem(new GUIContent(name), false, () => { action(); Repaint(); });
                else m.AddDisabledItem(new GUIContent(name));
            }

            if (index >= 0)
            {
                int d = topo.rules[index].depth;
                Item("添加子规则", true, () => AddChildRule(topo, index));
                Item("在下方添加同级规则", true, () => InsertRules(topo, new List<TopoRule> { new TopoRule() }, topo.SubtreeEnd(index), d));
                m.AddSeparator("");
                Item("上移", PrevSibling(topo, index) >= 0, () => MoveRule(topo, index, -1));
                Item("下移", NextSibling(topo, index) >= 0, () => MoveRule(topo, index, 1));
                Item("降为上一条的子规则", PrevSibling(topo, index) >= 0, () => IndentRule(topo, index));
                Item("升为上一级", d > 0, () => OutdentRule(topo, index));
                m.AddSeparator("");
                Item("复制（含子规则）", true, () => CopyRule(topo, index));
                Item("粘贴为同级", clip != null, () => InsertRules(topo, clip, topo.SubtreeEnd(index), d));
                Item("粘贴为子规则", clip != null, () => InsertRules(topo, clip, topo.SubtreeEnd(index), d + 1));
                m.AddSeparator("");
                Item("删除", true, () => RemoveRule(topo, index));
            }
            else Item("粘贴", clip != null, () => InsertRules(topo, clip, topo.rules.Count, 0));
            m.ShowAsContext();
        }

        static int PrevSibling(TopologyData topo, int i)
        {
            int d = topo.rules[i].depth;
            for (int j = i - 1; j >= 0; j--)
            {
                if (topo.rules[j].depth < d) return -1;
                if (topo.rules[j].depth == d) return j;
            }
            return -1;
        }

        static int NextSibling(TopologyData topo, int i)
        {
            int e = topo.SubtreeEnd(i);
            return e < topo.rules.Count && topo.rules[e].depth == topo.rules[i].depth ? e : -1;
        }

        /// <summary>取出规则 i 连同子规则（从列表中移除）</summary>
        static List<TopoRule> TakeSubtree(TopologyData topo, int i)
        {
            int n = topo.SubtreeEnd(i) - i;
            var block = topo.rules.GetRange(i, n);
            topo.rules.RemoveRange(i, n);
            return block;
        }

        void SelectRuleRef(TopologyData topo, TopoRule rule)
        {
            m_SelRuleRef = rule;
            m_SelRule = topo.rules.IndexOf(rule);
            m_GridSel.Clear();
            GUI.FocusControl(null);
        }

        /// <summary>插入一组规则（第一条为根，层级整体平移到 depth），并选中第一条</summary>
        void InsertRules(TopologyData topo, List<TopoRule> block, int index, int depth)
        {
            if (block == null || block.Count == 0) return;
            int delta = depth - block[0].depth;
            foreach (var r in block)
            {
                r.Sanitize();
                r.depth = Mathf.Max(0, r.depth + delta);
            }
            index = Mathf.Clamp(index, 0, topo.rules.Count);
            topo.rules.InsertRange(index, block);
            topo.Sanitize();
            SelectRuleRef(topo, block[0]);
        }

        void AddChildRule(TopologyData topo, int i)
        {
            var parent = topo.rules[i];
            var child = new TopoRule();
            // 角度默认与父规则相同（可单独修改）
            System.Array.Copy(parent.rotations, child.rotations, 4);
            System.Array.Copy(parent.mirrorRotations, child.mirrorRotations, 4);
            InsertRules(topo, new List<TopoRule> { child }, topo.SubtreeEnd(i), parent.depth + 1);
        }

        void MoveRule(TopologyData topo, int i, int dir)
        {
            var rule = topo.rules[i];
            if (dir < 0)
            {
                int p = PrevSibling(topo, i);
                if (p < 0) return;
                topo.rules.InsertRange(p, TakeSubtree(topo, i));
            }
            else
            {
                int n = NextSibling(topo, i);
                if (n < 0) return;
                topo.rules.InsertRange(i, TakeSubtree(topo, n));
            }
            SelectRuleRef(topo, rule);
        }

        /// <summary>降为上一条同级规则的子规则（放在它的子规则末尾）</summary>
        void IndentRule(TopologyData topo, int i)
        {
            if (PrevSibling(topo, i) < 0) return;
            int end = topo.SubtreeEnd(i);
            for (int j = i; j < end; j++) topo.rules[j].depth++;
            SelectRuleRef(topo, topo.rules[i]);
        }

        /// <summary>升为上一级：移到父规则（连同其子规则）之后，成为父规则的下一条同级规则</summary>
        void OutdentRule(TopologyData topo, int i)
        {
            int p = topo.ParentIndex(i);
            if (p < 0) return;
            var rule = topo.rules[i];
            var block = TakeSubtree(topo, i);
            foreach (var r in block) r.depth--;
            topo.rules.InsertRange(topo.SubtreeEnd(p), block);
            SelectRuleRef(topo, rule);
        }

        void RemoveRule(TopologyData topo, int i)
        {
            if (i < 0 || i >= topo.rules.Count) return;
            int n = topo.SubtreeEnd(i) - i;
            if (n > 1 && !EditorUtility.DisplayDialog("删除规则", $"删除规则“{(string.IsNullOrEmpty(topo.rules[i].name) ? "未命名" : topo.rules[i].name)}”及其 {n - 1} 条子规则？", "删除", "取消"))
                return;
            bool wasSelected = SelectedRuleIndex >= i && SelectedRuleIndex < i + n;
            topo.rules.RemoveRange(i, n);
            if (wasSelected) SelectRule(Mathf.Min(i, topo.rules.Count - 1));
        }

        void CopyRule(TopologyData topo, int i)
        {
            var clip = new RuleClip();
            for (int j = i, end = topo.SubtreeEnd(i); j < end; j++) clip.rules.Add(topo.rules[j]);
            EditorGUIUtility.systemCopyBuffer = RulesClipPrefix + JsonUtility.ToJson(clip);
        }

        /// <summary>剪贴板中的规则（连同子规则）；兼容旧版单条规则</summary>
        static List<TopoRule> GetRuleClipboard()
        {
            var buf = EditorGUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(buf)) return null;
            try
            {
                if (buf.StartsWith(RulesClipPrefix))
                {
                    var clip = JsonUtility.FromJson<RuleClip>(buf.Substring(RulesClipPrefix.Length));
                    return clip?.rules != null && clip.rules.Count > 0 ? clip.rules : null;
                }
                if (buf.StartsWith(RuleClipPrefix))
                {
                    var r = JsonUtility.FromJson<TopoRule>(buf.Substring(RuleClipPrefix.Length));
                    if (r == null) return null;
                    r.depth = 0;
                    return new List<TopoRule> { r };
                }
            }
            catch
            {
                // 剪贴板内容不是规则
            }
            return null;
        }

        // ------------------------------------------------------------------ 第三栏：规则配置

        void DrawRuleDetail(TopoDatabase db, TopologyData topo)
        {
            EditorGUILayout.BeginVertical();
            m_DetailScroll = EditorGUILayout.BeginScrollView(m_DetailScroll);
            var rule = SelectedRule;
            if (topo == null || rule == null)
            {
                EditorGUILayout.EndScrollView();
                EditorGUILayout.EndVertical();
                return;
            }

            int ri = topo.rules.IndexOf(rule);
            float width = Mathf.Max(400, position.width - LeftW - MidW - 30);
            bool hasChildren = topo.HasChildren(ri);
            var inherited = new CellCondition[TopoGrid.CellCount];
            topo.InheritedCells(ri, inherited);
            // 继承的格子不能选中 / 修改
            if (Event.current.type == EventType.Layout)
            {
                for (int c = 0; c < TopoGrid.CellCount; c++)
                    if (inherited[c] != null && m_GridSel.Contains(c)) m_GridSel.Toggle(c);
            }

            TEGUI.SectionHeader("规则配置");
            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 60;
            rule.name = EditorGUILayout.TextField("规则名称", rule.name, GUILayout.MaxWidth(420));
            EditorGUIUtility.labelWidth = lw;

            // 父规则路径
            var path = new List<string>();
            for (int p = topo.ParentIndex(ri); p >= 0; p = topo.ParentIndex(p))
                path.Insert(0, string.IsNullOrEmpty(topo.rules[p].name) ? "未命名" : topo.rules[p].name);
            if (path.Count > 0)
                GUILayout.Label($"父规则：{string.Join(" / ", path)}    （继承的条件带锁，不能改动；本规则只能在其余格子上增加条件）", TEGUI.SmallGray);

            // 判定方式：本规则所在这一级（与同级规则共用），以及它的子规则这一级
            int parentIdx = topo.ParentIndex(ri);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("同级判定", "本规则和它的同级规则怎么判定\n" + OrderTooltip), GUILayout.Width(64));
            bool groupOrder = topo.GroupInOrder(ri);
            bool newGroupOrder = OrderToolbar(groupOrder, 100) == 1;
            if (newGroupOrder != groupOrder)
            {
                if (parentIdx < 0) topo.rulesInOrder = newGroupOrder;
                else topo.rules[parentIdx].childrenInOrder = newGroupOrder;
            }
            GUILayout.Label(parentIdx < 0 ? "（顶层规则）" : $"（“{(string.IsNullOrEmpty(topo.rules[parentIdx].name) ? "未命名" : topo.rules[parentIdx].name)}”的子规则）", TEGUI.SmallGray);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (hasChildren)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent("子规则判定", "本规则的子规则怎么判定\n" + OrderTooltip), GUILayout.Width(64));
                rule.childrenInOrder = OrderToolbar(rule.childrenInOrder, 100) == 1;
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
            }

            // 判定格子
            TEGUI.SectionHeader("判定格子");
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("预览缩放", GUILayout.Width(56));
            bool adaptive = GUILayout.Toggle(m_AdaptiveZoom, "自适应", GUILayout.Width(60));
            if (adaptive != m_AdaptiveZoom)
            {
                m_AdaptiveZoom = adaptive;
                GUIUtility.ExitGUI();
            }
            using (new EditorGUI.DisabledScope(m_AdaptiveZoom))
                m_CellSize = GUILayout.HorizontalSlider(m_CellSize, 40, 90, GUILayout.Width(120));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            float cs = m_AdaptiveZoom ? Mathf.Clamp((width - 2 * 24 - 3 * 8 - 10) / 9f, 40, 76) : m_CellSize;
            RuleGridDrawer.DrawEditable(rule, m_GridSel, db, cs, idx => ShowCellMenu(rule, idx), null, inherited);
            DrawLegend();
            GUILayout.Space(4);
            CellConditionGUI.Draw(rule, m_GridSel, db, this, width);

            // 旋转与镜像
            TEGUI.SectionHeader("旋转与镜像");
            DrawTransforms(rule, inherited, parentIdx >= 0, width);

            // 输出
            TEGUI.SectionHeader("输出 Prefab");
            if (hasChildren)
            {
                string note = "有子规则：本规则只作为条件，满足后判定子规则，自己不输出 Prefab。";
                if (rule.forward.entries.Count > 0 || rule.mirror.entries.Count > 0)
                    note += "\n之前配置的输出 Prefab 仍保留在配置中，删除全部子规则后恢复输出。";
                EditorGUILayout.HelpBox(note, MessageType.Info);
            }
            else
            {
                DrawOutputGroup(db, rule.forward, "正向 Prefab", false);
                // 自己勾了镜像，或父规则有镜像角度（叠加后为镜像）时，可以添加镜像 Prefab
                var finals = new HashSet<GridTransform>();
                topo.FinalTransforms(ri, finals);
                if (finals.Any(t => t.mirror) || rule.mirror.entries.Count > 0)
                {
                    GUILayout.Space(4);
                    if (!rule.AnyMirror && parentIdx >= 0)
                        GUILayout.Label("父规则有镜像角度：叠加后为镜像的角度使用下面的镜像 Prefab；不添加则这些角度不输出。",
                            new GUIStyle(TEGUI.SmallGray) { wordWrap = true });
                    DrawOutputGroup(db, rule.mirror, "镜像 Prefab", true);
                }
            }

            // 问题（只显示错误与警告）
            m_RuleIssues.Clear();
            TopoValidator.CheckRule(db, topo, ri, m_RuleIssues);
            m_RuleIssues.RemoveAll(x => x.level == IssueLevel.Info);
            if (m_RuleIssues.Count > 0)
            {
                GUILayout.Space(6);
                var sb = new System.Text.StringBuilder();
                foreach (var issue in m_RuleIssues)
                {
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(TEGUI.Colored(issue.level == IssueLevel.Error ? "● " : "▲ ", issue.level == IssueLevel.Error ? TEGUI.ColError : TEGUI.ColWarn)).Append(issue.message);
                }
                GUILayout.Label(sb.ToString(), new GUIStyle(EditorStyles.helpBox) { richText = true, fontSize = 11 });
            }
            GUILayout.Space(20);

            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();
        }

        static void DrawLegend()
        {
            var r = GUILayoutUtility.GetRect(10, 18, GUILayout.ExpandWidth(true));
            float x = r.x + 4;
            void Item(Color c, string label, bool border = false)
            {
                var sq = new Rect(x, r.y + 3, 12, 12);
                if (border) TEGUI.DrawBorder(sq, c, 2);
                else EditorGUI.DrawRect(sq, c);
                x += 15;
                var w = EditorStyles.miniLabel.CalcSize(new GUIContent(label)).x;
                GUI.Label(new Rect(x, r.y + 1, w, 16), label, EditorStyles.miniLabel);
                x += w + 10;
            }
            Item(TEGUI.ColIgnore, "无需判断");
            Item(TEGUI.ColEmpty, "为空");
            Item(TEGUI.ColNotEmpty, "不为空");
            Item(TEGUI.ColIs, "是");
            Item(TEGUI.ColNot, "不是");
            Item(TEGUI.ColSet, "集合");
            Item(TEGUI.ColCenter, "当前格", true);
            Item(TEGUI.ColSelect, "选中", true);
        }

        void ShowCellMenu(TopoRule rule, int idx)
        {
            var m = new GenericMenu();
            m.AddItem(new GUIContent("复制  Ctrl+C"), false, CopyCells);
            if (CellConditionGUI.GetClipboard() != null) m.AddItem(new GUIContent("粘贴  Ctrl+V"), false, () => { PasteCells(); Repaint(); });
            else m.AddDisabledItem(new GUIContent("粘贴  Ctrl+V"));
            m.AddItem(new GUIContent("重置  Del"), false, () => { ResetCells(); Repaint(); });
            m.AddSeparator("");
            m.AddItem(new GUIContent("设为/无需判断"), false, () => { CellConditionGUI.SetSelectionType(rule, m_GridSel, CellCondType.Ignore); Repaint(); });
            m.AddItem(new GUIContent("设为/为空"), false, () => { CellConditionGUI.SetSelectionType(rule, m_GridSel, CellCondType.Empty); Repaint(); });
            m.AddItem(new GUIContent("设为/不为空"), false, () => { CellConditionGUI.SetSelectionType(rule, m_GridSel, CellCondType.NotEmpty); Repaint(); });
            m.AddItem(new GUIContent("设为/是 自身ID"), false, () => { CellConditionGUI.QuickSelf(rule, m_GridSel, true); Repaint(); });
            m.AddItem(new GUIContent("设为/不是 自身ID"), false, () => { CellConditionGUI.QuickSelf(rule, m_GridSel, false); Repaint(); });
            m.AddSeparator("");
            int dy = TopoGrid.Offset(idx).y;
            m.AddItem(new GUIContent("选择/本层9格"), false, () =>
            {
                m_GridSel.Clear();
                for (int i = 0; i < TopoGrid.CellCount; i++) if (TopoGrid.Offset(i).y == dy) m_GridSel.Add(i);
                m_GridSel.primary = idx;
                Repaint();
            });
            m.AddItem(new GUIContent("选择/当前层周围8格"), false, () =>
            {
                m_GridSel.Clear();
                for (int i = 0; i < TopoGrid.CellCount; i++) if (TopoGrid.Offset(i).y == 0 && i != TopoGrid.CenterIndex) m_GridSel.Add(i);
                Repaint();
            });
            m.AddItem(new GUIContent("选择/全部27格"), false, () =>
            {
                m_GridSel.Clear();
                for (int i = 0; i < TopoGrid.CellCount; i++) m_GridSel.Add(i);
                m_GridSel.primary = idx;
                Repaint();
            });
            m.ShowAsContext();
        }

        void CopyCells()
        {
            var r = SelectedRule;
            if (r == null || m_GridSel.primary < 0) return;
            CellConditionGUI.Copy(r.cells[m_GridSel.primary]);
            ShowNotification(new GUIContent("已复制"), 0.5);
        }

        void PasteCells()
        {
            var r = SelectedRule;
            if (r == null || m_GridSel.Count == 0) return;
            CellConditionGUI.PasteToSelection(r, m_GridSel);
        }

        void ResetCells()
        {
            var r = SelectedRule;
            if (r == null || m_GridSel.Count == 0) return;
            CellConditionGUI.ResetSelection(r, m_GridSel);
        }

        // ------------------------------------------------------------------ 旋转/镜像

        /// <param name="inherited">子规则继承的条件（预览中保持父规则方向）；顶层规则为全 null</param>
        void DrawTransforms(TopoRule rule, CellCondition[] inherited, bool isChild, float width)
        {
            if (isChild)
                GUILayout.Label("子规则的角度叠加在父规则命中的角度上：父规则每命中一个角度，就把子规则勾选的角度全部判定一遍。\n" +
                                "父 0° 时 = 子规则自己的角度；父 90° 时，子规则 0° 相当于 90°；镜像同理。继承的条件保持父规则的方向。",
                    new GUIStyle(TEGUI.SmallGray) { wordWrap = true });
            EditorGUI.BeginChangeCheck();
            DrawAngleRow("旋转", rule.rotations);
            DrawAngleRow("镜像", rule.mirrorRotations);
            m_ShowTransformPreview = GUILayout.Toggle(m_ShowTransformPreview, isChild ? "变换预览（父规则 0° 时）" : "变换预览");
            if (EditorGUI.EndChangeCheck()) GUIUtility.ExitGUI();

            if (!m_ShowTransformPreview) return;

            rule.GetEnabledTransforms(m_Ts);
            if (m_Ts.Count == 0) return;
            const float mcs = 9f;
            var mini = RuleGridDrawer.MiniSize(mcs);
            float itemW = mini.x + 16, itemH = mini.y + 22;
            int perRow = Mathf.Max(1, Mathf.FloorToInt((width - 10) / itemW));
            int rows = Mathf.CeilToInt(m_Ts.Count / (float)perRow);
            var area = GUILayoutUtility.GetRect(width, rows * itemH + 4, GUILayout.ExpandWidth(false));
            for (int i = 0; i < m_Ts.Count; i++)
            {
                int row = i / perRow, col = i % perRow;
                var r = new Rect(area.x + col * itemW, area.y + row * itemH, itemW - 6, itemH - 4);
                EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.2f));
                var t = m_Ts[i];
                GUI.Label(new Rect(r.x + 4, r.y + 1, r.width, 16), TEGUI.Colored(t.DisplayName, t.mirror ? TEGUI.ColMulti : TEGUI.ColOk), TEGUI.RichLabel);
                RuleGridDrawer.DrawMini(new Rect(r.x + 5, r.y + 18, mini.x, mini.y), rule, t, mcs, isChild ? inherited : null);
            }
        }

        static void DrawAngleRow(string label, bool[] arr)
        {
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(36));
            for (int r = 0; r < 4; r++)
                arr[r] = GUILayout.Toggle(arr[r], GridTransform.AngleName(r), EditorStyles.miniButton, GUILayout.Width(48));
            GUILayout.Space(6);
            bool all = arr[0] && arr[1] && arr[2] && arr[3];
            if (GUILayout.Button(all ? "全不选" : "全选", EditorStyles.miniButton, GUILayout.Width(48)))
                for (int i = 0; i < 4; i++) arr[i] = !all;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ------------------------------------------------------------------ 输出

        void DrawOutputGroup(TopoDatabase db, OutputGroup g, string title, bool mirror)
        {
            var box = EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUI.BeginChangeCheck();

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent($"<b>{title}</b>", mirror ? "镜像角度命中时输出。列表为空时，镜像角度命中也不输出" : "正向角度命中时输出"), TEGUI.RichLabel, GUILayout.Width(90));
            g.random = GUILayout.Toggle(g.random, new GUIContent("随机（按权重）", "不勾选：输出列表中全部 Prefab\n勾选：按权重随机输出一个（同一格子结果固定）"));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            float total = 0;
            foreach (var e in g.entries) total += Mathf.Max(0, e.weight);
            for (int i = 0; i < g.entries.Count; i++) DrawEntry(db, g, i, total);

            if (GUILayout.Button("+", EditorStyles.miniButton, GUILayout.Width(40))) g.entries.Add(new OutputEntry());

            if (EditorGUI.EndChangeCheck()) GUIUtility.ExitGUI();
            EditorGUILayout.EndVertical();

            // 拖拽 Prefab 到整个区域即可添加（自动注册 Prefab ID）
            HandlePrefabDrop(box, pe => g.entries.Add(new OutputEntry { prefabId = pe.prefabId }));
        }

        void DrawEntry(TopoDatabase db, OutputGroup g, int i, float total)
        {
            var e = g.entries[i];
            var pe = db.GetPrefab(e.prefabId);
            var prefab = pe != null ? TEDB.LoadPrefab(pe.path) : null;

            EditorGUILayout.BeginHorizontal();
            var thumb = GUILayoutUtility.GetRect(36, 36, GUILayout.Width(36), GUILayout.Height(36));
            TEGUI.DrawIcon(thumb, prefab != null ? (AssetPreview.GetAssetPreview(prefab) ?? AssetPreview.GetMiniThumbnail(prefab)) : null);

            EditorGUILayout.BeginVertical();
            EditorGUILayout.BeginHorizontal();
            var np = (GameObject)EditorGUILayout.ObjectField(prefab, typeof(GameObject), false, GUILayout.Width(220));
            if (np != prefab)
            {
                if (np == null) e.prefabId = 0;
                else
                {
                    var reg = TEDB.RegisterPrefab(np);
                    if (reg != null) e.prefabId = reg.prefabId;
                }
            }
            GUILayout.Label(e.prefabId > 0 ? $"ID {e.prefabId}" : "", TEGUI.SmallGray, GUILayout.Width(48));
            if (g.random)
            {
                GUILayout.Label("权重", GUILayout.Width(28));
                e.weight = Mathf.Max(0, EditorGUILayout.FloatField(e.weight, GUILayout.Width(44)));
                GUILayout.Label(total > 0 ? $"{Mathf.Max(0, e.weight) / total:P0}" : "0%", TEGUI.SmallGray, GUILayout.Width(36));
            }
            int idx = i;
            if (GUILayout.Button("×", EditorStyles.miniButton, GUILayout.Width(22)))
                Defer(() => { if (idx < g.entries.Count) g.entries.RemoveAt(idx); });
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 材质：不勾选 = Prefab 默认材质；勾选后指定材质，生成时赋予该 Prefab 的所有网格
            EditorGUILayout.BeginHorizontal();
            bool use = GUILayout.Toggle(e.HasMaterial || m_MatPending.Contains(e), new GUIContent("材质",
                "不勾选：使用 Prefab 默认材质\n勾选：生成时把指定材质赋予该 Prefab 的所有网格（同一个 Prefab 可在不同物体的规则中用不同材质）"), GUILayout.Width(48));
            if (!use)
            {
                m_MatPending.Remove(e);
                if (e.HasMaterial) TEDB.SetEntryMaterial(e, null);
            }
            else
            {
                if (!e.HasMaterial) m_MatPending.Add(e);
                var mat = TEDB.LoadMaterial(e.material);
                var nm = (Material)EditorGUILayout.ObjectField(mat, typeof(Material), false, GUILayout.Width(220));
                if (nm != mat)
                {
                    TEDB.SetEntryMaterial(e, nm);
                    if (nm != null) m_MatPending.Remove(e);
                }
                if (e.HasMaterial && mat == null)
                    GUILayout.Label(new GUIContent("材质丢失", e.material), TEGUI.SmallGray);
                else if (!e.HasMaterial)
                    GUILayout.Label("未选择材质时使用默认材质", TEGUI.SmallGray);
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 偏移：勾选后沿 Y 轴偏移（米），正数向上
            EditorGUILayout.BeginHorizontal();
            e.useOffset = GUILayout.Toggle(e.useOffset, new GUIContent("偏移", "勾选后生成位置沿 Y 轴偏移，单位：米（正数向上，负数向下）"), GUILayout.Width(48));
            if (e.useOffset)
            {
                GUILayout.Label("高度", GUILayout.Width(28));
                e.offsetY = EditorGUILayout.FloatField(e.offsetY, GUILayout.Width(60));
                GUILayout.Label("米", TEGUI.SmallGray, GUILayout.Width(16));
            }
            GUILayout.Space(12);
            e.tileFace = GUILayout.Toggle(e.tileFace, new GUIContent("地砖面",
                "勾选：这一格铺了普通地砖时，把该 Prefab 的材质换成地砖的材质（例如地形顶面的通用片）。\n" +
                "地砖只能铺在输出了「地砖面」的地形上，例如水地形不勾，就不能铺地砖。\n" +
                "地砖的拓扑中勾选：只标识该 Prefab 是这块地砖自己的地砖面（如斜边地砖的 TwoTriangle），铺了这种地砖的格子不再生成地形的地砖面。"), GUILayout.Width(64));
            if (e.tileFace)
            {
                // 关联地砖：绘制地形时这一格自动铺上该地砖（地形 = 地形 + 地砖），材质和地砖拓扑随之更新
                var tile = e.tileId > 0 ? db.GetAsset(e.tileId) : null;
                bool bad = e.tileId > 0 && (tile == null || !tile.IsTile);
                GUILayout.Label(new GUIContent("关联地砖", "绘制地形时，这一格自动铺上该地砖（如草地地形 = 草地地形 + 草地地砖）。\n" +
                                                        "地砖面使用地砖的材质，地砖的拓扑同时更新。0 = 不自动铺"), GUILayout.Width(52));
                var oldBg = GUI.backgroundColor;
                if (bad) GUI.backgroundColor = new Color(1f, 0.45f, 0.45f);
                e.tileId = Mathf.Max(0, EditorGUILayout.DelayedIntField(e.tileId, GUILayout.Width(64)));
                GUI.backgroundColor = oldBg;
                var pr = GUILayoutUtility.GetRect(new GUIContent("…"), EditorStyles.miniButton, GUILayout.Width(22));
                if (GUI.Button(pr, "…", EditorStyles.miniButton))
                {
                    var target = e;
                    var items = PickerPopup.AssetItems().Where(it => db.GetAsset(it.id)?.IsTile == true).ToList();
                    PickerPopup.Show(pr, "关联地砖", items, false, new[] { e.tileId },
                        list => { if (list.Count > 0) target.tileId = list[0]; }, null, this);
                }
                GUILayout.Label(bad ? (tile == null ? "不在资产表中" : "不是地砖") : tile != null ? tile.name : "", TEGUI.SmallGray);
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>勾选了“材质”但还没选材质的条目（界面状态，不保存）</summary>
        readonly HashSet<OutputEntry> m_MatPending = new HashSet<OutputEntry>();

        /// <summary>处理 Prefab 拖拽：自动注册到 Prefab 配置</summary>
        static void HandlePrefabDrop(Rect drop, System.Action<PrefabEntry> onAdd)
        {
            var ev = Event.current;
            if ((ev.type != EventType.DragUpdated && ev.type != EventType.DragPerform) || !drop.Contains(ev.mousePosition)) return;
            bool any = DragAndDrop.objectReferences.Any(o => o is GameObject && AssetDatabase.Contains(o));
            if (!any) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (ev.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                foreach (var o in DragAndDrop.objectReferences)
                {
                    if (!(o is GameObject go) || !AssetDatabase.Contains(go)) continue;
                    var pe = TEDB.RegisterPrefab(go);
                    if (pe != null) onAdd(pe);
                }
            }
            ev.Use();
        }
    }
}
