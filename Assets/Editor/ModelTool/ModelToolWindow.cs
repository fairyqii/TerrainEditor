using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ModelTools
{
    /// <summary>
    /// 模型工具（Tools → 模型工具，或 Project 窗口右键）：
    /// - 生成同名Prefab：选中 FBX，在指定文件夹生成同名 Prefab（默认「FBX 所在文件夹的上一级/Prefab/」，没有就新建）。
    /// - 批量赋予材质：选材质球，多选 Prefab / FBX，点应用。
    /// 两页共用 Project 窗口的当前选择（选中文件夹 = 其中所有 Prefab 和模型，含子文件夹）。
    /// </summary>
    public partial class ModelToolWindow : EditorWindow
    {
        enum Tab { Prefab = 0, Material = 1 }
        enum Kind { Prefab = 0, Variant = 1, Model = 2 }
        enum Status { Changed = 0, Unchanged = 1, Failed = 2 }

        class Target
        {
            public string path;
            public Kind kind;
            public string info; // 赋予材质页显示的统计
            public bool warn;
        }

        class Result
        {
            public string path;
            public Status status;
            public string msg;
        }

        const string Title = "模型工具";
        const string Tag = "[模型工具]";
        static readonly string[] s_TabNames = { "生成同名Prefab", "批量赋予材质" };

        Tab m_Tab;
        bool m_Lock;
        bool m_FromFolder;
        readonly List<Target> m_Targets = new List<Target>();
        readonly Vector2[] m_Scroll = new Vector2[2];

        static GUIStyle s_Warn, s_Ok, s_Gray, s_Bad, s_Hint;

        static string Key(string k) => $"ModelTool.{k}:{Application.dataPath}";
        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/');
        static string ToFull(string assetPath) => ProjectRoot + "/" + assetPath;
        static string DirOf(string assetPath) => (Path.GetDirectoryName(assetPath) ?? "Assets").Replace('\\', '/');

        // ================================================================== 入口

        [MenuItem("Tools/模型工具/生成同名Prefab", priority = 30)]
        static void MenuPrefab() => Open(Tab.Prefab, false);

        [MenuItem("Tools/模型工具/批量赋予材质", priority = 31)]
        static void MenuMaterial() => Open(Tab.Material, false);

        // Project 窗口右键：打开窗口并使用当前选择
        [MenuItem("Assets/生成同名Prefab", true)]
        static bool ValidateAssetsPrefab()
        {
            foreach (var guid in Selection.assetGUIDs)
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(p)) continue;
                if (AssetDatabase.IsValidFolder(p) || AssetImporter.GetAtPath(p) is ModelImporter) return true;
            }
            return false;
        }

        [MenuItem("Assets/生成同名Prefab", false, 20)]
        static void AssetsPrefab() => Open(Tab.Prefab, true);

        [MenuItem("Assets/批量赋予材质…", false, 21)]
        static void AssetsMaterial() => Open(Tab.Material, true);

        static void Open(Tab tab, bool useSelection)
        {
            var w = GetWindow<ModelToolWindow>();
            w.titleContent = new GUIContent(Title);
            w.minSize = new Vector2(440, 420);
            w.SetTab(tab);
            if (useSelection) w.UseSelection();
            w.Show();
            w.Focus();
        }

        void OnEnable()
        {
            titleContent = new GUIContent(Title);
            m_Tab = (Tab)Mathf.Clamp(EditorPrefs.GetInt(Key("Tab"), 0), 0, 1);
            LoadPrefabPrefs();
            LoadMaterialPrefs();
            RefreshTargets(SelectedPaths(out var fromFolder), fromFolder);
        }

        void SetTab(Tab t)
        {
            m_Tab = t;
            EditorPrefs.SetInt(Key("Tab"), (int)t);
            Repaint();
        }

        static bool IsSingleMaterial(out Material mat)
        {
            var objs = Selection.objects;
            mat = objs.Length == 1 ? objs[0] as Material : null;
            return mat != null && EditorUtility.IsPersistent(mat);
        }

        /// <summary>右键菜单打开：单选材质球 → 设为要赋予的材质；否则用当前选择作为列表（无视锁定）</summary>
        void UseSelection()
        {
            if (IsSingleMaterial(out var m)) SetMaterial(m);
            else RefreshTargets(SelectedPaths(out var fromFolder), fromFolder);
        }

        void OnSelectionChange()
        {
            // 单选材质球：设为要赋予的材质，列表保持不变（先选材质、再选目标，或反过来都可以）
            if (IsSingleMaterial(out var m)) SetMaterial(m);
            // 选中的是场景物体（Hierarchy）时保持列表
            else if (!m_Lock && !(Selection.assetGUIDs.Length == 0 && Selection.objects.Length > 0))
                RefreshTargets(SelectedPaths(out var fromFolder), fromFolder);
            Repaint();
        }

        void OnProjectChange()
        {
            // 资源新建 / 删除 / 移动后重新检查（例如生成后「已存在」状态）
            RefreshTargets(m_Targets.Select(t => t.path).ToList(), m_FromFolder);
            Repaint();
        }

        // ================================================================== 选中的资源

        /// <summary>Project 窗口当前选中的资源路径；选中文件夹时展开为其中所有 Prefab 和模型（含子文件夹）</summary>
        static List<string> SelectedPaths(out bool fromFolder)
        {
            fromFolder = false;
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in Selection.assetGUIDs)
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(p)) continue;
                if (AssetDatabase.IsValidFolder(p))
                {
                    fromFolder = true;
                    foreach (var g in AssetDatabase.FindAssets("t:Prefab t:Model", new[] { p }))
                    {
                        var c = AssetDatabase.GUIDToAssetPath(g);
                        if (seen.Add(c)) list.Add(c);
                    }
                }
                else if (seen.Add(p)) list.Add(p);
            }
            return list;
        }

        static bool TryClassify(string path, out Kind kind)
        {
            kind = Kind.Model;
            if (path.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) return false;
                kind = PrefabUtility.GetPrefabAssetType(go) == PrefabAssetType.Variant ? Kind.Variant : Kind.Prefab;
                return true;
            }
            return AssetImporter.GetAtPath(path) is ModelImporter;
        }

        /// <summary>更新列表；各页的显示数据在下一次 Layout 事件中重建（避免绘制途中控件数量变化）</summary>
        void RefreshTargets(List<string> paths, bool fromFolder)
        {
            m_FromFolder = fromFolder;
            m_Targets.Clear();
            foreach (var p in paths)
                if (TryClassify(p, out var kind))
                    m_Targets.Add(new Target { path = p, kind = kind });
            // Prefab → 变体 → 模型，各自按路径排序（赋予材质时基础 Prefab 先于变体）
            m_Targets.Sort((a, b) => a.kind != b.kind ? a.kind.CompareTo(b.kind) : string.CompareOrdinal(a.path, b.path));
            m_PlanDirty = true;
            m_InfoDirty = true;
        }

        // ================================================================== 界面

        static void InitStyles()
        {
            if (s_Warn != null) return;
            GUIStyle Mini(Color c) => new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = c } };
            s_Warn = Mini(new Color(1f, 0.65f, 0.3f));
            s_Ok = Mini(new Color(0.45f, 0.85f, 0.45f));
            s_Gray = Mini(new Color(0.6f, 0.6f, 0.6f));
            s_Bad = Mini(new Color(1f, 0.45f, 0.4f));
            s_Hint = new GUIStyle(s_Gray) { wordWrap = true };
        }

        void OnGUI()
        {
            InitStyles();
            EditorGUILayout.Space(4);
            int t = GUILayout.Toolbar((int)m_Tab, s_TabNames, GUILayout.Height(24));
            if (t != (int)m_Tab)
            {
                SetTab((Tab)t);
                GUIUtility.ExitGUI();
            }

            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 110;
            try
            {
                if (m_Tab == Tab.Prefab) DrawPrefabTab();
                else DrawMaterialTab();
            }
            finally
            {
                EditorGUIUtility.labelWidth = lw;
            }
        }

        /// <summary>列表标题 + 锁定按钮</summary>
        void DrawListHeader(string title)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            bool l = GUILayout.Toggle(m_Lock, new GUIContent("锁定列表", "锁定后列表不再跟随 Project 窗口的选择"), EditorStyles.miniButton, GUILayout.Width(64));
            EditorGUILayout.EndHorizontal();
            if (l == m_Lock) return;
            m_Lock = l;
            if (!m_Lock)
            {
                RefreshTargets(SelectedPaths(out var fromFolder), fromFolder);
                GUIUtility.ExitGUI();
            }
        }

        static string KindName(Kind kind, string path) => kind switch
        {
            Kind.Prefab => "Prefab",
            Kind.Variant => "变体",
            _ => Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),
        };

        /// <summary>图标 + 名称（悬停显示完整路径）+ 类型</summary>
        static void DrawAssetName(string path, string kind)
        {
            GUILayout.Label(AssetDatabase.GetCachedIcon(path), GUILayout.Width(18), GUILayout.Height(18));
            GUILayout.Label(new GUIContent(Path.GetFileNameWithoutExtension(path), path), GUILayout.MinWidth(80));
            GUILayout.Label(kind, s_Gray, GUILayout.Width(40));
        }

        static void Ping(string path)
        {
            var o = AssetDatabase.LoadMainAssetAtPath(path);
            if (o != null) EditorGUIUtility.PingObject(o);
        }

        void DrawResults(List<Result> results, string[] names, Action extraButtons)
        {
            EditorGUILayout.Space(8);
            var c = new int[3];
            foreach (var r in results) c[(int)r.status]++;
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"上次结果：{names[0]} {c[0]} · {names[1]} {c[1]} · {names[2]} {c[2]}", EditorStyles.boldLabel);
            extraButtons?.Invoke();
            bool clear = GUILayout.Button("清除", EditorStyles.miniButton, GUILayout.Width(40));
            EditorGUILayout.EndHorizontal();
            if (clear)
            {
                results.Clear();
                GUIUtility.ExitGUI();
            }

            float msgWidth = Mathf.Max(120, position.width * 0.5f);
            foreach (var r in results)
            {
                EditorGUILayout.BeginHorizontal();
                var style = r.status == Status.Changed ? s_Ok : r.status == Status.Unchanged ? s_Gray : s_Bad;
                GUILayout.Label(names[(int)r.status], style, GUILayout.Width(44));
                GUILayout.Label(new GUIContent(Path.GetFileName(r.path), r.path), GUILayout.MinWidth(80));
                GUILayout.FlexibleSpace();
                GUILayout.Label(new GUIContent(r.msg ?? "", r.msg), r.status == Status.Failed ? s_Bad : EditorStyles.miniLabel, GUILayout.MaxWidth(msgWidth));
                if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40))) Ping(r.path);
                EditorGUILayout.EndHorizontal();
            }
        }
    }
}
