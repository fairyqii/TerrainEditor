using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// 拓扑编辑器：拓扑规则 / 物体集合 / Prefab配置 / 资产表 / 数据检查
    /// </summary>
    public partial class TopologyEditorWindow : EditorWindow
    {
        enum Tab { Rules, Collections, Prefabs, Assets, Check }

        static readonly string[] s_TabNames = { "拓扑规则", "物体集合", "Prefab配置", "资产表", "数据检查" };

        [SerializeField] Tab m_Tab;
        [SerializeField] bool m_LivePreview = true;

        class UndoStack
        {
            public readonly List<string> undo = new List<string>();
            public readonly List<string> redo = new List<string>();
            public string baseline;
        }

        readonly Dictionary<object, UndoStack> m_Undo = new Dictionary<object, UndoStack>();
        readonly List<Action> m_Deferred = new List<Action>();
        double m_PreviewAt = -1;

        // ================================================================== 打开

        [MenuItem("Tools/拓扑地形编辑器/拓扑编辑器", priority = 1)]
        public static TopologyEditorWindow Open()
        {
            var w = GetWindow<TopologyEditorWindow>();
            w.titleContent = new GUIContent("拓扑编辑器");
            w.Show();
            return w;
        }

        public static void OpenTopology(int topoId, int ruleIndex = -1)
        {
            var w = Open();
            w.m_Tab = Tab.Rules;
            w.SelectTopology(topoId);
            if (ruleIndex >= 0) w.SelectRule(ruleIndex);
            w.Repaint();
        }

        [MenuItem("Tools/拓扑地形编辑器/重新加载全部配置", priority = 30)]
        static void MenuReload()
        {
            if (TEDB.Loaded && TEDB.AnyDirty() &&
                !EditorUtility.DisplayDialog("重新加载", "有未保存的修改，重新加载会丢失这些修改。是否继续？", "重新加载", "取消"))
                return;
            TEDB.ReloadAll();
        }

        void OnEnable()
        {
            titleContent = new GUIContent("拓扑编辑器");
            minSize = new Vector2(1100, 640);
            wantsMouseMove = true;
            TEDB.Reloaded += OnReloaded;
            TEDB.Changed += Repaint;
            EditorApplication.update += OnUpdate;
        }

        void OnDisable()
        {
            TEDB.Reloaded -= OnReloaded;
            TEDB.Changed -= Repaint;
            EditorApplication.update -= OnUpdate;
        }

        void OnDestroy()
        {
            if (TEDB.Loaded && TEDB.AnyDirty())
            {
                if (EditorUtility.DisplayDialog("拓扑编辑器", "有未保存的配置修改，是否保存？\n（不保存的修改仍保留在内存中，直到重新加载）", "保存全部", "暂不保存"))
                    SaveAllWithCheck();
            }
        }

        void OnReloaded()
        {
            m_Undo.Clear();
            m_RuleList = null;
            m_RuleListSource = null;
            m_Issues = null;
            Repaint();
        }

        void OnUpdate()
        {
            if (m_PreviewAt > 0 && EditorApplication.timeSinceStartup >= m_PreviewAt)
            {
                m_PreviewAt = -1;
                var map = WorldBuilder.FindWorld();
                if (map != null) WorldBuilder.RefreshAll(map, false);
            }
        }

        public void Defer(Action a) => m_Deferred.Add(a);

        // ================================================================== OnGUI

        void OnGUI()
        {
            var db = TEDB.DB;
            HandleShortcuts();
            try
            {
                DrawToolbar();
                if (TEDB.LoadErrors.Count > 0)
                {
                    EditorGUILayout.HelpBox("加载配置时出现问题：\n" + string.Join("\n", TEDB.LoadErrors), MessageType.Warning);
                }
                switch (m_Tab)
                {
                    case Tab.Rules: DrawRulesTab(db); break;
                    case Tab.Collections: DrawCollectionsTab(db); break;
                    case Tab.Prefabs: DrawPrefabsTab(db); break;
                    case Tab.Assets: DrawAssetsTab(db); break;
                    case Tab.Check: DrawCheckTab(db); break;
                }
            }
            finally
            {
                if (m_Deferred.Count > 0)
                {
                    var list = new List<Action>(m_Deferred);
                    m_Deferred.Clear();
                    foreach (var a in list) a();
                    Repaint();
                }
                if (Event.current.type != EventType.Layout) TrackChanges();
            }
        }

        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            var newTab = (Tab)GUILayout.Toolbar((int)m_Tab, s_TabNames, EditorStyles.toolbarButton, GUILayout.Width(460));
            if (newTab != m_Tab)
            {
                m_Tab = newTab;
                GUI.FocusControl(null);
            }

            GUILayout.Space(12);
            var st = CurrentStack();
            using (new EditorGUI.DisabledScope(st == null || st.undo.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("撤销", "Ctrl+Z（当前页面）"), EditorStyles.toolbarButton, GUILayout.Width(44))) Defer(DoUndo);
            }
            using (new EditorGUI.DisabledScope(st == null || st.redo.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("重做", "Ctrl+Y / Ctrl+Shift+Z"), EditorStyles.toolbarButton, GUILayout.Width(44))) Defer(DoRedo);
            }

            GUILayout.Space(12);
            m_LivePreview = GUILayout.Toggle(m_LivePreview, new GUIContent("实时刷新场景", "修改拓扑/Prefab配置后，自动刷新场景中已绘制的物体（无需保存）"), EditorStyles.toolbarButton);
            if (GUILayout.Button(new GUIContent("刷新场景", "用当前配置重新计算场景中全部拓扑"), EditorStyles.toolbarButton))
            {
                var map = WorldBuilder.FindWorld();
                if (map != null) WorldBuilder.RefreshAll(map, true);
            }

            GUILayout.FlexibleSpace();

            int dirty = CountDirty();
            var saveLabel = dirty > 0 ? $"<b>保存全部 ({dirty})</b>" : "保存全部";
            if (GUILayout.Button(new GUIContent(saveLabel, "Ctrl+S"), TEGUI.ToolbarBtn, GUILayout.Width(100))) Defer(() => SaveAllWithCheck());
            if (GUILayout.Button("重新加载", EditorStyles.toolbarButton, GUILayout.Width(64))) Defer(MenuReload);
            if (GUILayout.Button("打开绘制编辑器", EditorStyles.toolbarButton, GUILayout.Width(96))) WorldPaintWindow.Open();
            EditorGUILayout.EndHorizontal();
        }

        static int CountDirty()
        {
            var db = TEDB.DB;
            int n = 0;
            if (TEDB.IsDirty(db.assets)) n++;
            if (TEDB.IsDirty(db.collections)) n++;
            if (TEDB.IsDirty(db.prefabs)) n++;
            foreach (var t in db.topologies) if (TEDB.IsDirty(t)) n++;
            return n;
        }

        // ================================================================== 保存

        public static bool SaveAllWithCheck()
        {
            var db = TEDB.DB;
            if (TEDB.IsDirty(db.assets) && !CheckAssetTableBeforeSave(db)) return false;
            TEDB.SaveAll();
            return true;
        }

        /// <summary>图标列不能为空：保存资产表前检查</summary>
        static bool CheckAssetTableBeforeSave(TopoDatabase db)
        {
            var empty = db.assets.rows.FindAll(r => string.IsNullOrEmpty(r.icon));
            if (empty.Count == 0) return true;
            var names = string.Join("\n", empty.ConvertAll(r => $"  {r.id} {r.name}").GetRange(0, Mathf.Min(10, empty.Count)));
            int c = EditorUtility.DisplayDialogComplex("图标不能为空",
                $"以下 {empty.Count} 行的图标为空：\n{names}{(empty.Count > 10 ? "\n  ..." : "")}\n\n可以根据模型自动生成图标。",
                "自动生成后保存", "取消", "仍然保存");
            if (c == 1) return false;
            if (c == 0)
            {
                int fail = 0;
                foreach (var r in empty) if (!IconGenerator.Generate(r)) fail++;
                TEDB.MarkModified(db.assets);
                if (fail > 0)
                {
                    EditorUtility.DisplayDialog("图标不能为空", $"{fail} 行没有可用的模型（模型路径和拓扑输出都为空），无法生成，请手动指定图标。资产表未保存。", "确定");
                    return false;
                }
            }
            return true;
        }

        // ================================================================== 撤销

        object CurrentDoc()
        {
            var db = TEDB.DB;
            switch (m_Tab)
            {
                case Tab.Rules: return SelectedTopology;
                case Tab.Collections: return db.collections;
                case Tab.Prefabs: return db.prefabs;
                case Tab.Assets: return db.assets;
                default: return null;
            }
        }

        UndoStack CurrentStack()
        {
            var doc = CurrentDoc();
            return doc != null && m_Undo.TryGetValue(doc, out var st) ? st : null;
        }

        void TrackChanges()
        {
            var doc = CurrentDoc();
            if (doc == null) return;
            if (!m_Undo.TryGetValue(doc, out var st))
            {
                st = new UndoStack();
                m_Undo[doc] = st;
            }
            var now = TEDB.Serialize(doc);
            if (st.baseline == null)
            {
                st.baseline = now;
                return;
            }
            if (now == st.baseline) return;

            st.undo.Add(st.baseline);
            if (st.undo.Count > 200) st.undo.RemoveAt(0);
            st.redo.Clear();
            st.baseline = now;
            OnDocModified(doc);
        }

        void OnDocModified(object doc)
        {
            TEDB.MarkModified(doc);
            m_Issues = null;
            if (m_LivePreview && (doc is TopologyData || doc is PrefabConfigData || doc is AssetTable || doc is CollectionsData))
                m_PreviewAt = EditorApplication.timeSinceStartup + 0.35;
        }

        void DoUndo()
        {
            var doc = CurrentDoc();
            var st = CurrentStack();
            if (doc == null || st == null || st.undo.Count == 0) return;
            st.redo.Add(st.baseline);
            st.baseline = st.undo[st.undo.Count - 1];
            st.undo.RemoveAt(st.undo.Count - 1);
            TEDB.Overwrite(doc, st.baseline);
            AfterUndoRedo(doc);
        }

        void DoRedo()
        {
            var doc = CurrentDoc();
            var st = CurrentStack();
            if (doc == null || st == null || st.redo.Count == 0) return;
            st.undo.Add(st.baseline);
            st.baseline = st.redo[st.redo.Count - 1];
            st.redo.RemoveAt(st.redo.Count - 1);
            TEDB.Overwrite(doc, st.baseline);
            AfterUndoRedo(doc);
        }

        void AfterUndoRedo(object doc)
        {
            GUI.FocusControl(null);
            OnDocModified(doc);
            if (doc is TopologyData t) m_SelRule = Mathf.Clamp(m_SelRule, -1, t.rules.Count - 1);
            Repaint();
        }

        // ================================================================== 快捷键

        void HandleShortcuts()
        {
            var e = Event.current;
            bool editingText = EditorGUIUtility.editingTextField;

            if (e.type == EventType.KeyDown && EditorGUI.actionKey)
            {
                switch (e.keyCode)
                {
                    case KeyCode.S:
                        GUI.FocusControl(null);
                        Defer(() => SaveAllWithCheck());
                        e.Use();
                        return;
                    case KeyCode.Z when !editingText:
                        if (e.shift) Defer(DoRedo);
                        else Defer(DoUndo);
                        e.Use();
                        return;
                    case KeyCode.Y when !editingText:
                        Defer(DoRedo);
                        e.Use();
                        return;
                }
            }

            if (m_Tab != Tab.Rules || editingText) return;
            var rule = SelectedRule;
            if (rule == null) return;

            if (e.type == EventType.KeyDown)
            {
                if (EditorGUI.actionKey && e.keyCode == KeyCode.C) { CopyCells(); e.Use(); }
                else if (EditorGUI.actionKey && e.keyCode == KeyCode.V) { Defer(PasteCells); e.Use(); }
                else if (e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) { Defer(ResetCells); e.Use(); }
                else if (e.keyCode == KeyCode.Escape) { Defer(() => m_GridSel.Clear()); e.Use(); }
            }
            else if (e.type == EventType.ValidateCommand)
            {
                if (e.commandName == "Copy" || e.commandName == "Paste" || e.commandName == "Delete" || e.commandName == "SoftDelete")
                    e.Use();
            }
            else if (e.type == EventType.ExecuteCommand)
            {
                switch (e.commandName)
                {
                    case "Copy": CopyCells(); e.Use(); break;
                    case "Paste": Defer(PasteCells); e.Use(); break;
                    case "Delete":
                    case "SoftDelete": Defer(ResetCells); e.Use(); break;
                }
            }
        }
    }
}
