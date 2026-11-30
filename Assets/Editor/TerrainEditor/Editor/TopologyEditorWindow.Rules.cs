using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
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
        ReorderableList m_RuleList;
        List<TopoRule> m_RuleListSource;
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
            m_RuleList = null;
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
            EnsureRuleList(topo);
            m_RuleList.index = SelectedRuleIndex;
            m_RuleList.DoLayoutList();
            var listRect = GUILayoutUtility.GetLastRect();
            var ev = Event.current;
            if (ev.type == EventType.MouseDown && ev.button == 1 && listRect.Contains(ev.mousePosition))
            {
                ShowRuleMenu(topo, topo.rules.Count - 1, false);
                ev.Use();
            }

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

        void EnsureRuleList(TopologyData topo)
        {
            if (m_RuleList != null && m_RuleListSource == topo.rules) return;
            m_RuleListSource = topo.rules;
            m_RuleList = new ReorderableList(topo.rules, typeof(TopoRule), true, false, true, false)
            {
                elementHeight = 22,
                headerHeight = 2,
                drawElementCallback = (r, i, active, focused) => DrawRuleElement(topo, r, i),
                drawNoneElementCallback = r => { },
                onSelectCallback = l =>
                {
                    int idx = l.index;
                    Defer(() => SelectRule(idx));
                },
                onAddCallback = l => Defer(() => InsertRule(topo, new TopoRule(), topo.rules.Count)),
            };
        }

        void DrawRuleElement(TopologyData topo, Rect r, int i)
        {
            if (i < 0 || i >= topo.rules.Count) return;
            var rule = topo.rules[i];
            var e = Event.current;

            bool active = GUI.Toggle(new Rect(r.x, r.y + 3, 18, 16), !rule.hidden, new GUIContent("", "生效"));
            if (active == rule.hidden) rule.hidden = !active;

            GUI.Label(new Rect(r.x + 20, r.y + 2, r.width - 46, r.height - 2), RuleDisplayName(rule), TEGUI.RichLabel);

            if (GUI.Button(new Rect(r.xMax - 22, r.y + 2, 20, 17), new GUIContent("×", "删除规则"), EditorStyles.miniButton))
            {
                int idx = i;
                Defer(() => RemoveRule(topo, idx));
            }

            if (e.type == EventType.MouseDown && e.button == 1 && r.Contains(e.mousePosition))
            {
                int idx = i;
                m_RuleList.index = idx;
                Defer(() => SelectRule(idx));
                ShowRuleMenu(topo, idx, true);
                e.Use();
            }
        }

        void ShowRuleMenu(TopologyData topo, int index, bool onRule)
        {
            var m = new GenericMenu();
            if (onRule && index >= 0 && index < topo.rules.Count)
            {
                var rule = topo.rules[index];
                m.AddItem(new GUIContent("复制"), false, () => EditorGUIUtility.systemCopyBuffer = RuleClipPrefix + JsonUtility.ToJson(rule));
            }
            else m.AddDisabledItem(new GUIContent("复制"));

            var clip = GetRuleClipboard();
            if (clip != null) m.AddItem(new GUIContent("粘贴"), false, () => { InsertRule(topo, clip, index + 1); Repaint(); });
            else m.AddDisabledItem(new GUIContent("粘贴"));
            m.ShowAsContext();
        }

        static TopoRule GetRuleClipboard()
        {
            var buf = EditorGUIUtility.systemCopyBuffer;
            if (string.IsNullOrEmpty(buf) || !buf.StartsWith(RuleClipPrefix)) return null;
            try
            {
                var r = JsonUtility.FromJson<TopoRule>(buf.Substring(RuleClipPrefix.Length));
                r?.Sanitize();
                return r;
            }
            catch
            {
                return null;
            }
        }

        void InsertRule(TopologyData topo, TopoRule rule, int index)
        {
            rule.Sanitize();
            index = Mathf.Clamp(index, 0, topo.rules.Count);
            topo.rules.Insert(index, rule);
            m_SelRuleRef = rule;
            m_SelRule = index;
            m_GridSel.Clear();
            GUI.FocusControl(null);
        }

        void RemoveRule(TopologyData topo, int idx)
        {
            if (idx < 0 || idx >= topo.rules.Count) return;
            bool wasSelected = SelectedRuleIndex == idx;
            topo.rules.RemoveAt(idx);
            if (wasSelected) SelectRule(Mathf.Min(idx, topo.rules.Count - 1));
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

            TEGUI.SectionHeader("规则配置");
            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 60;
            rule.name = EditorGUILayout.TextField("规则名称", rule.name, GUILayout.MaxWidth(420));
            EditorGUIUtility.labelWidth = lw;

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
            RuleGridDrawer.DrawEditable(rule, m_GridSel, db, cs, idx => ShowCellMenu(rule, idx), null);
            DrawLegend();
            GUILayout.Space(4);
            CellConditionGUI.Draw(rule, m_GridSel, db, this, width);

            // 旋转与镜像
            TEGUI.SectionHeader("旋转与镜像");
            DrawTransforms(rule, width);

            // 输出
            TEGUI.SectionHeader("输出 Prefab");
            DrawOutputGroup(db, rule.forward, "正向 Prefab", false);
            if (rule.AnyMirror)
            {
                GUILayout.Space(4);
                DrawOutputGroup(db, rule.mirror, "镜像 Prefab", true);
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

        void DrawTransforms(TopoRule rule, float width)
        {
            EditorGUI.BeginChangeCheck();
            DrawAngleRow("旋转", rule.rotations);
            DrawAngleRow("镜像", rule.mirrorRotations);
            m_ShowTransformPreview = GUILayout.Toggle(m_ShowTransformPreview, "变换预览");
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
                RuleGridDrawer.DrawMini(new Rect(r.x + 5, r.y + 18, mini.x, mini.y), rule, t, mcs);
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
            GUILayout.Label(new GUIContent($"<b>{title}</b>", mirror ? "镜像命中时输出。列表为空时使用正向 Prefab 沿 X 轴翻转" : "正向命中时输出"), TEGUI.RichLabel, GUILayout.Width(90));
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
                "地砖只能铺在输出了「地砖面」的地形上，例如水地形不勾，就不能铺地砖。"), GUILayout.Width(64));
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
