using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    public partial class TopologyEditorWindow
    {
        [SerializeField] int m_SelSetId = -1;
        [SerializeField] string m_SetSearch = "";
        Vector2 m_SetListScroll, m_SetDetailScroll;

        struct SetRef
        {
            public TopologyData topo;
            public int ruleIndex;
            public int cellIndex;
            public bool isList;
        }

        // ================================================================== 物体集合

        void DrawCollectionsTab(TopoDatabase db)
        {
            var cols = db.collections;
            EditorGUILayout.BeginHorizontal();

            // 左：集合列表
            EditorGUILayout.BeginVertical(GUILayout.Width(250));
            TEGUI.SectionHeader("物体集合", $"{cols.collections.Count} 个");
            var ns = EditorGUILayout.TextField(m_SetSearch, EditorStyles.toolbarSearchField);
            if (ns != m_SetSearch)
            {
                m_SetSearch = ns;
                GUIUtility.ExitGUI();
            }
            m_SetListScroll = EditorGUILayout.BeginScrollView(m_SetListScroll);
            var search = m_SetSearch.Trim();
            foreach (var c in cols.collections)
            {
                if (search.Length > 0 && !$"{c.id} {c.name}".Contains(search)) continue;
                var r = GUILayoutUtility.GetRect(10, 24, GUILayout.ExpandWidth(true));
                if (c.id == m_SelSetId) EditorGUI.DrawRect(r, TEGUI.ColRowSel);
                else if (r.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(r, TEGUI.ColRowHover);
                EditorGUI.DrawRect(new Rect(r.x + 2, r.y + 6, 10, 10), TEGUI.ColSet);
                GUI.Label(new Rect(r.x + 16, r.y + 3, r.width - 60, 18), $"[{c.id}] {c.name}");
                GUI.Label(new Rect(r.xMax - 44, r.y + 4, 42, 18), $"{c.ids.Count}个", TEGUI.SmallGray);
                if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
                {
                    int id = c.id;
                    Defer(() => { m_SelSetId = id; GUI.FocusControl(null); });
                    Event.current.Use();
                }
            }
            if (cols.collections.Count == 0) GUILayout.Label("还没有集合，点击下方“新建”", TEGUI.SmallGray);
            EditorGUILayout.EndScrollView();

            var sel = cols.Get(m_SelSetId);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("新建", EditorStyles.miniButtonLeft))
            {
                Defer(() =>
                {
                    var c = new ObjectCollection { id = cols.NextId(), name = "新集合" };
                    cols.collections.Add(c);
                    m_SelSetId = c.id;
                });
            }
            using (new EditorGUI.DisabledScope(sel == null))
            {
                if (GUILayout.Button("复制", EditorStyles.miniButtonMid))
                {
                    Defer(() =>
                    {
                        var c = new ObjectCollection { id = cols.NextId(), name = sel.name + "_副本", desc = sel.desc, ids = new List<int>(sel.ids) };
                        cols.collections.Add(c);
                        m_SelSetId = c.id;
                    });
                }
                if (GUILayout.Button("删除", EditorStyles.miniButtonRight)) Defer(() => DeleteSet(db, sel));
            }
            EditorGUILayout.EndHorizontal();
            GUILayout.Space(4);
            EditorGUILayout.EndVertical();

            DrawVLine();

            // 右：集合详情
            EditorGUILayout.BeginVertical();
            m_SetDetailScroll = EditorGUILayout.BeginScrollView(m_SetDetailScroll);
            if (sel == null)
            {
                GUILayout.Space(20);
                EditorGUILayout.HelpBox("物体集合：把常用的多个ID打组并命名。\n在规则格子的“是 / 不是”中点击“+ 物体集合…”即可直接选择集合，" +
                                        "避免反复填写相同的ID列表。集合中的ID在资产表中索引。\n\n" +
                                        "另有内置特殊集合“★自身ID”，代表当前正在绘制的物体ID（执行变体的拓扑时代表变体ID）。", MessageType.Info);
            }
            else
            {
                DrawSetDetail(db, sel);
            }
            EditorGUILayout.EndScrollView();
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        void DrawSetDetail(TopoDatabase db, ObjectCollection set)
        {
            float width = position.width - 270;
            TEGUI.SectionHeader($"集合 [{set.id}] {set.name}", TEDB.IsDirty(db.collections) ? "未保存 *" : "");
            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 60;
            int newId = EditorGUILayout.DelayedIntField("集合ID", set.id, GUILayout.Width(220));
            if (newId != set.id) Defer(() => ChangeSetId(db, set, newId));
            set.name = EditorGUILayout.TextField("名称", set.name, GUILayout.Width(400));
            set.desc = EditorGUILayout.TextField("备注", set.desc);
            EditorGUIUtility.labelWidth = lw;

            TEGUI.SectionHeader("成员", $"{set.ids.Count} 个 · ID在资产表中索引");
            EditorGUILayout.BeginHorizontal();
            var addRect = GUILayoutUtility.GetRect(new GUIContent("+ 添加物体…"), EditorStyles.miniButtonLeft, GUILayout.Width(90));
            if (GUI.Button(addRect, "+ 添加物体…", EditorStyles.miniButtonLeft))
            {
                var target = set;
                PickerPopup.Show(addRect, $"编辑集合成员：{set.name}", PickerPopup.AssetItems(), true, set.ids, list =>
                {
                    // 保留原顺序，追加新成员
                    target.ids.RemoveAll(id => !list.Contains(id));
                    foreach (var id in list) if (!target.ids.Contains(id)) target.ids.Add(id);
                }, PickerPopup.AssetCategories, this);
            }
            var typeRect = GUILayoutUtility.GetRect(new GUIContent("+ 按一级类型添加 ▼"), EditorStyles.miniButtonMid, GUILayout.Width(120));
            if (GUI.Button(typeRect, "+ 按一级类型添加 ▼", EditorStyles.miniButtonMid))
            {
                var m = new GenericMenu();
                for (int t = 1; t <= TEDefine.SlotCount; t++)
                {
                    int type = t;
                    int n = db.assets.rows.Count(r => r.type1 == type);
                    m.AddItem(new GUIContent($"{TEDefine.Type1Name(t)} ({n})"), false, () =>
                    {
                        foreach (var r in db.assets.rows) if (r.type1 == type && !set.ids.Contains(r.id)) set.ids.Add(r.id);
                        Repaint();
                    });
                }
                m.DropDown(typeRect);
            }
            if (GUILayout.Button("排序", EditorStyles.miniButtonMid, GUILayout.Width(40))) set.ids.Sort();
            if (GUILayout.Button("清空", EditorStyles.miniButtonRight, GUILayout.Width(40)) &&
                EditorUtility.DisplayDialog("清空集合", "确定清空所有成员？", "清空", "取消")) set.ids.Clear();
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 成员网格（单个矩形内手动绘制，避免布局数量变化）
            const float tileW = 86, tileH = 92;
            int perRow = Mathf.Max(1, Mathf.FloorToInt((width - 10) / tileW));
            int rows = Mathf.Max(1, Mathf.CeilToInt(set.ids.Count / (float)perRow));
            var area = GUILayoutUtility.GetRect(width, rows * tileH + 6, GUILayout.ExpandWidth(false));
            if (set.ids.Count == 0) GUI.Label(area, "（空集合）", TEGUI.CenterLabel);
            for (int i = 0; i < set.ids.Count; i++)
            {
                int id = set.ids[i];
                var a = db.GetAsset(id);
                var r = new Rect(area.x + (i % perRow) * tileW + 2, area.y + (i / perRow) * tileH + 2, tileW - 6, tileH - 6);
                EditorGUI.DrawRect(r, a == null ? new Color(0.5f, 0.1f, 0.1f, 0.6f) : new Color(0, 0, 0, 0.25f));
                if (a != null) EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 3), TEGUI.SlotColors[a.Slot]);
                TEGUI.DrawIcon(new Rect(r.x + (r.width - 48) / 2, r.y + 6, 48, 48), TEDB.GetAssetIcon(a), a == null ? "缺失" : "?");
                GUI.Label(new Rect(r.x, r.y + 56, r.width, 30), a != null ? $"{id}\n{a.name}" : $"{id}\n(不在资产表)", TEGUI.IconLabel);
                if (GUI.Button(new Rect(r.xMax - 18, r.y + 4, 16, 16), "×", EditorStyles.miniButton))
                {
                    int idx = i;
                    Defer(() => { if (idx < set.ids.Count) set.ids.RemoveAt(idx); });
                }
                GUI.Label(r, new GUIContent("", a != null ? $"{a.id} {a.name}\n{TEDefine.Type1Name(a.type1)} / {TEDB.Type2Label(a.type2)}" : "资产表中不存在此ID"));
            }

            // 拖拽：从其它集合/资产不方便，这里支持输入ID快速添加
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("快速添加ID（可粘贴多个，用逗号/空格分隔）", GUILayout.Width(250));
            m_SetQuickInput = EditorGUILayout.TextField(m_SetQuickInput);
            if (GUILayout.Button("添加", EditorStyles.miniButton, GUILayout.Width(50)))
            {
                foreach (var id in CsvUtil.ParseIntList(m_SetQuickInput)) if (!set.ids.Contains(id)) set.ids.Add(id);
                m_SetQuickInput = "";
                GUI.FocusControl(null);
            }
            EditorGUILayout.EndHorizontal();

            // 引用
            var refs = FindSetRefs(db, set.id);
            TEGUI.SectionHeader("引用", $"{refs.Count} 处规则格子使用此集合");
            if (refs.Count == 0) GUILayout.Label("没有规则引用此集合", TEGUI.SmallGray);
            foreach (var rf in refs.Take(100))
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label($"拓扑[{rf.topo.topologyId}] {rf.topo.name}  /  #{rf.ruleIndex + 1} {rf.topo.rules[rf.ruleIndex].name}  /  {TopoGrid.CellName(rf.cellIndex)}  ({(rf.isList ? "是" : "不是")})");
                if (GUILayout.Button("跳转", EditorStyles.miniButton, GUILayout.Width(44)))
                {
                    var x = rf;
                    Defer(() =>
                    {
                        m_Tab = Tab.Rules;
                        SelectTopologyRef(x.topo);
                        SelectRule(x.ruleIndex);
                        m_GridSel.Set(x.cellIndex);
                    });
                }
                EditorGUILayout.EndHorizontal();
            }
        }

        [SerializeField] string m_SetQuickInput = "";

        static List<SetRef> FindSetRefs(TopoDatabase db, int setId)
        {
            var list = new List<SetRef>();
            foreach (var t in db.topologies)
                for (int ri = 0; ri < t.rules.Count; ri++)
                {
                    var rule = t.rules[ri];
                    for (int ci = 0; ci < rule.cells.Count; ci++)
                    {
                        var c = rule.cells[ci];
                        if (c.IsMatch && c.field == MatchField.Id && c.sets.Contains(setId))
                            list.Add(new SetRef { topo = t, ruleIndex = ri, cellIndex = ci, isList = c.type == CellCondType.Is });
                    }
                }
            return list;
        }

        void ChangeSetId(TopoDatabase db, ObjectCollection set, int newId)
        {
            if (newId <= 0 || db.collections.collections.Exists(c => c != set && c.id == newId))
            {
                EditorUtility.DisplayDialog("修改集合ID", newId <= 0 ? "集合ID必须为正整数" : $"集合ID {newId} 已存在", "确定");
                return;
            }
            var refs = FindSetRefs(db, set.id);
            int old = set.id;
            bool update = refs.Count > 0 && EditorUtility.DisplayDialog("修改集合ID", $"有 {refs.Count} 处规则引用集合 {old}，是否同步更新引用？", "同步更新", "不更新");
            set.id = newId;
            m_SelSetId = newId;
            if (update)
            {
                foreach (var rf in refs)
                {
                    var c = rf.topo.rules[rf.ruleIndex].cells[rf.cellIndex];
                    int i = c.sets.IndexOf(old);
                    if (i >= 0) c.sets[i] = newId;
                    TEDB.MarkModified(rf.topo);
                }
            }
        }

        void DeleteSet(TopoDatabase db, ObjectCollection set)
        {
            if (set == null) return;
            var refs = FindSetRefs(db, set.id);
            int choice = refs.Count > 0
                ? EditorUtility.DisplayDialogComplex("删除集合", $"集合 [{set.id}] {set.name} 被 {refs.Count} 处规则格子引用，删除后这些引用将失效。", "删除并移除引用", "取消", "仅删除")
                : (EditorUtility.DisplayDialog("删除集合", $"确定删除集合 [{set.id}] {set.name}？", "删除", "取消") ? 2 : 1);
            if (choice == 1) return;
            if (choice == 0)
            {
                foreach (var rf in refs)
                {
                    var c = rf.topo.rules[rf.ruleIndex].cells[rf.cellIndex];
                    c.sets.Remove(set.id);
                    TEDB.MarkModified(rf.topo);
                }
            }
            db.collections.collections.Remove(set);
            m_SelSetId = db.collections.collections.Count > 0 ? db.collections.collections[0].id : -1;
        }

        // ================================================================== Prefab 配置

        [SerializeField] string m_PrefabSearch = "";
        Vector2 m_PrefabScroll;

        void DrawPrefabsTab(TopoDatabase db)
        {
            var cfg = db.prefabs;
            var refCount = CountPrefabRefs(db);
            var dupIds = new HashSet<int>(cfg.prefabs.GroupBy(p => p.prefabId).Where(g => g.Count() > 1).Select(g => g.Key));

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("+ 新增", EditorStyles.toolbarButton, GUILayout.Width(56)))
                Defer(() => cfg.prefabs.Add(new PrefabEntry { prefabId = cfg.NextId(), name = "新Prefab" }));
            if (GUILayout.Button(new GUIContent("添加选中资源", "把 Project 窗口中选中的 Prefab/模型 注册到配置"), EditorStyles.toolbarButton, GUILayout.Width(84)))
            {
                Defer(() =>
                {
                    int n = 0;
                    foreach (var o in Selection.objects)
                        if (o is GameObject go && AssetDatabase.Contains(go) && TEDB.FindPrefabEntry(go) == null && TEDB.RegisterPrefab(go) != null) n++;
                    ShowNotification(new GUIContent($"新注册 {n} 个Prefab"));
                });
            }
            if (GUILayout.Button("从文件夹导入…", EditorStyles.toolbarButton, GUILayout.Width(90))) Defer(() => ImportPrefabFolder());
            if (GUILayout.Button("按ID排序", EditorStyles.toolbarButton, GUILayout.Width(60))) cfg.prefabs.Sort((a, b) => a.prefabId.CompareTo(b.prefabId));
            if (GUILayout.Button("保存", EditorStyles.toolbarButton, GUILayout.Width(40))) Defer(() => TEDB.Save(cfg));
            GUILayout.Space(10);
            m_PrefabSearch = EditorGUILayout.TextField(m_PrefabSearch, EditorStyles.toolbarSearchField, GUILayout.Width(200));
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{cfg.prefabs.Count} 个Prefab{(TEDB.IsDirty(cfg) ? "  未保存*" : "")}", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();

            GUILayout.Label("拓扑规则通过 Prefab ID 引用模型；场景数据中烘焙的实例也记录 Prefab ID。在规则输出中直接拖入 Prefab 也会自动注册。", TEGUI.SmallGray);

            // 表头
            var hr = GUILayoutUtility.GetRect(10, 20, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(hr, TEGUI.ColHeaderBg);
            float[] w = { 48, 70, 150, 190, 0, 210, 50, 30 };
            string[] heads = { "预览", "Prefab ID", "名称", "Prefab", "路径", "轴心偏移", "引用", "" };
            float fixedW = w.Sum();
            w[4] = Mathf.Max(120, hr.width - fixedW - 10);
            float x = hr.x + 4;
            for (int i = 0; i < heads.Length; i++)
            {
                GUI.Label(new Rect(x, hr.y + 2, w[i], 18), heads[i], EditorStyles.boldLabel);
                x += w[i];
            }

            m_PrefabScroll = EditorGUILayout.BeginScrollView(m_PrefabScroll);
            var search = m_PrefabSearch.Trim().ToLowerInvariant();
            const float rowH = 46;
            var visible = cfg.prefabs.Where(p => search.Length == 0 || $"{p.prefabId} {p.name} {p.path}".ToLowerInvariant().Contains(search)).ToList();
            var area = GUILayoutUtility.GetRect(10, visible.Count * rowH + 4, GUILayout.ExpandWidth(true));
            for (int i = 0; i < visible.Count; i++)
            {
                var p = visible[i];
                var r = new Rect(area.x, area.y + i * rowH, area.width, rowH - 2);
                // 只绘制可见区域
                if (r.yMax < m_PrefabScroll.y - 50 || r.y > m_PrefabScroll.y + position.height) continue;
                bool exists = !string.IsNullOrEmpty(p.path) && System.IO.File.Exists(TEPaths.ToFull(p.path));
                EditorGUI.DrawRect(r, i % 2 == 0 ? new Color(0, 0, 0, 0.12f) : new Color(0, 0, 0, 0.04f));
                if (!exists || dupIds.Contains(p.prefabId)) EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), TEGUI.ColError);

                var go = exists ? TEDB.LoadPrefab(p.path) : null;
                x = r.x + 4;
                TEGUI.DrawIcon(new Rect(x, r.y + 2, 42, 42), go != null ? (AssetPreview.GetAssetPreview(go) ?? AssetPreview.GetMiniThumbnail(go)) : null, "缺失");
                x += w[0];
                float cy = r.y + 13;
                int nid = EditorGUI.DelayedIntField(new Rect(x, cy, w[1] - 8, 18), p.prefabId);
                if (nid != p.prefabId)
                {
                    var target = p;
                    Defer(() => ChangePrefabId(db, target, nid));
                }
                if (dupIds.Contains(p.prefabId)) GUI.Label(new Rect(x, cy + 17, w[1], 14), TEGUI.Colored("ID重复", TEGUI.ColError), TEGUI.SmallGray);
                x += w[1];
                p.name = EditorGUI.TextField(new Rect(x, cy, w[2] - 8, 18), p.name);
                x += w[2];
                var ng = (GameObject)EditorGUI.ObjectField(new Rect(x, cy, w[3] - 8, 18), go, typeof(GameObject), false);
                if (ng != go && ng != null)
                {
                    p.path = AssetDatabase.GetAssetPath(ng);
                    p.guid = AssetDatabase.AssetPathToGUID(p.path);
                    if (string.IsNullOrEmpty(p.name) || p.name == "新Prefab") p.name = ng.name;
                }
                x += w[3];
                GUI.Label(new Rect(x, cy, w[4] - 8, 18), new GUIContent(exists ? p.path : TEGUI.Colored(string.IsNullOrEmpty(p.path) ? "(未设置)" : "缺失: " + p.path, TEGUI.ColError), p.path), TEGUI.RichLabel);
                x += w[4];
                p.offset = EditorGUI.Vector3Field(new Rect(x, cy, w[5] - 8, 18), GUIContent.none, p.offset);
                x += w[5];
                refCount.TryGetValue(p.prefabId, out int rc);
                GUI.Label(new Rect(x, cy, w[6], 18), rc > 0 ? rc.ToString() : TEGUI.Colored("0", Color.gray), TEGUI.RichLabel);
                x += w[6];
                if (GUI.Button(new Rect(x, cy, 22, 18), "×", EditorStyles.miniButton))
                {
                    var target = p;
                    int count = rc;
                    Defer(() =>
                    {
                        if (EditorUtility.DisplayDialog("删除Prefab配置", count > 0
                                ? $"Prefab {target.prefabId} {target.name} 被 {count} 处规则输出引用，删除后这些输出将失效。确定删除？"
                                : $"确定删除 Prefab {target.prefabId} {target.name}？", "删除", "取消"))
                            cfg.prefabs.Remove(target);
                    });
                }
            }
            EditorGUILayout.EndScrollView();

            var drop = GUILayoutUtility.GetRect(10, 36, GUILayout.ExpandWidth(true));
            GUI.Box(drop, "拖拽 Prefab / 模型 / 文件夹 到这里批量注册", EditorStyles.helpBox);
            var ev = Event.current;
            if ((ev.type == EventType.DragUpdated || ev.type == EventType.DragPerform) && drop.Contains(ev.mousePosition))
            {
                DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
                if (ev.type == EventType.DragPerform)
                {
                    DragAndDrop.AcceptDrag();
                    var paths = DragAndDrop.paths.ToList();
                    Defer(() =>
                    {
                        int n = 0;
                        foreach (var path in paths)
                        {
                            if (AssetDatabase.IsValidFolder(path)) n += ImportFolder(path);
                            else
                            {
                                var g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                                if (g != null && TEDB.FindPrefabEntry(g) == null && TEDB.RegisterPrefab(g) != null) n++;
                            }
                        }
                        ShowNotification(new GUIContent($"新注册 {n} 个Prefab"));
                    });
                }
                ev.Use();
            }
        }

        static Dictionary<int, int> CountPrefabRefs(TopoDatabase db)
        {
            var d = new Dictionary<int, int>();
            foreach (var t in db.topologies)
            foreach (var r in t.rules)
            {
                foreach (var e in r.forward.entries) d[e.prefabId] = d.TryGetValue(e.prefabId, out var n) ? n + 1 : 1;
                foreach (var e in r.mirror.entries) d[e.prefabId] = d.TryGetValue(e.prefabId, out var n) ? n + 1 : 1;
            }
            return d;
        }

        void ImportPrefabFolder()
        {
            var full = EditorUtility.OpenFolderPanel("选择包含 Prefab 的文件夹", Application.dataPath, "");
            if (string.IsNullOrEmpty(full)) return;
            var path = TEPaths.ToAssetPath(full);
            if (!path.StartsWith("Assets"))
            {
                EditorUtility.DisplayDialog("导入Prefab", "请选择工程 Assets 目录下的文件夹", "确定");
                return;
            }
            int n = ImportFolder(path);
            ShowNotification(new GUIContent($"新注册 {n} 个Prefab"));
        }

        static int ImportFolder(string folder)
        {
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            {
                var g = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
                if (g != null && TEDB.FindPrefabEntry(g) == null && TEDB.RegisterPrefab(g) != null) n++;
            }
            return n;
        }

        static void ChangePrefabId(TopoDatabase db, PrefabEntry p, int newId)
        {
            if (newId <= 0)
            {
                EditorUtility.DisplayDialog("修改Prefab ID", "Prefab ID必须为正整数", "确定");
                return;
            }
            if (db.prefabs.prefabs.Exists(x => x != p && x.prefabId == newId))
            {
                EditorUtility.DisplayDialog("修改Prefab ID", $"Prefab ID {newId} 已存在", "确定");
                return;
            }
            int old = p.prefabId;
            var refs = CountPrefabRefs(db);
            refs.TryGetValue(old, out int rc);
            bool update = rc > 0 && EditorUtility.DisplayDialog("修改Prefab ID", $"有 {rc} 处规则输出引用 Prefab {old}，是否同步更新？", "同步更新", "不更新");
            p.prefabId = newId;
            if (!update) return;
            foreach (var t in db.topologies)
            {
                bool changed = false;
                foreach (var r in t.rules)
                {
                    foreach (var e in r.forward.entries) if (e.prefabId == old) { e.prefabId = newId; changed = true; }
                    foreach (var e in r.mirror.entries) if (e.prefabId == old) { e.prefabId = newId; changed = true; }
                }
                if (changed) TEDB.MarkModified(t);
            }
        }

        // ================================================================== 数据检查

        List<ValidationIssue> m_Issues;
        Vector2 m_CheckScroll;
        [SerializeField] bool m_ShowErr = true, m_ShowWarn = true, m_ShowInfo = true;

        void DrawCheckTab(TopoDatabase db)
        {
            if (m_Issues == null) m_Issues = TopoValidator.ValidateAll(db);
            int ne = m_Issues.Count(i => i.level == IssueLevel.Error);
            int nw = m_Issues.Count(i => i.level == IssueLevel.Warning);
            int ni = m_Issues.Count(i => i.level == IssueLevel.Info);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("重新检查", EditorStyles.toolbarButton, GUILayout.Width(70))) Defer(() => m_Issues = TopoValidator.ValidateAll(TEDB.DB));
            GUILayout.Space(10);
            m_ShowErr = GUILayout.Toggle(m_ShowErr, new GUIContent($" {ne}", EditorGUIUtility.IconContent("console.erroricon.sml").image), EditorStyles.toolbarButton, GUILayout.Width(50));
            m_ShowWarn = GUILayout.Toggle(m_ShowWarn, new GUIContent($" {nw}", EditorGUIUtility.IconContent("console.warnicon.sml").image), EditorStyles.toolbarButton, GUILayout.Width(50));
            m_ShowInfo = GUILayout.Toggle(m_ShowInfo, new GUIContent($" {ni}", EditorGUIUtility.IconContent("console.infoicon.sml").image), EditorStyles.toolbarButton, GUILayout.Width(50));
            GUILayout.FlexibleSpace();
            GUILayout.Label("检查：资产表(ID/图标/模型/占据/拓扑) · 变体安全(存在/自身/循环) · 规则(角度/输出/集合/ID) · 集合 · Prefab", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
            if (EditorGUI.EndChangeCheck()) GUIUtility.ExitGUI();

            m_CheckScroll = EditorGUILayout.BeginScrollView(m_CheckScroll);
            if (m_Issues.Count == 0)
            {
                GUILayout.Space(20);
                GUILayout.Label(TEGUI.Colored("✓ 所有数据检查通过", TEGUI.ColOk), new GUIStyle(TEGUI.Header) { alignment = TextAnchor.MiddleCenter });
            }
            int row = 0;
            foreach (var issue in m_Issues)
            {
                if (issue.level == IssueLevel.Error && !m_ShowErr) continue;
                if (issue.level == IssueLevel.Warning && !m_ShowWarn) continue;
                if (issue.level == IssueLevel.Info && !m_ShowInfo) continue;
                var r = EditorGUILayout.BeginHorizontal();
                if (Event.current.type == EventType.Repaint && row++ % 2 == 0) EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.1f));
                var icon = issue.level == IssueLevel.Error ? "console.erroricon.sml" : issue.level == IssueLevel.Warning ? "console.warnicon.sml" : "console.infoicon.sml";
                GUILayout.Label(EditorGUIUtility.IconContent(icon), GUILayout.Width(20), GUILayout.Height(18));
                GUILayout.Label(issue.category, TEGUI.Bold, GUILayout.Width(56));
                GUILayout.Label(issue.message, TEGUI.WrapLabel);
                if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40)))
                {
                    var x = issue;
                    Defer(() => Locate(x));
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndScrollView();
        }

        void Locate(ValidationIssue issue)
        {
            var db = TEDB.DB;
            if (issue.topologyId > 0 && db.GetTopology(issue.topologyId) != null)
            {
                m_Tab = Tab.Rules;
                SelectTopology(issue.topologyId);
                if (issue.ruleIndex >= 0) SelectRule(issue.ruleIndex);
            }
            else if (issue.setId > 0)
            {
                m_Tab = Tab.Collections;
                m_SelSetId = issue.setId;
            }
            else if (issue.prefabId > 0)
            {
                m_Tab = Tab.Prefabs;
                m_PrefabSearch = issue.prefabId.ToString();
            }
            else if (issue.assetId != 0)
            {
                m_Tab = Tab.Assets;
                m_SelAssetId = issue.assetId;
                m_AssetSearch = issue.assetId.ToString();
            }
        }
    }
}
