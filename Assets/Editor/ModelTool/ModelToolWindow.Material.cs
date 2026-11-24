using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace ModelTools
{
    /// <summary>
    /// 批量赋予材质：先选材质球，再多选 Prefab / FBX（也可以选文件夹），点「应用」。
    /// - FBX：在模型导入设置的 Materials 页把所有材质槽 Remap 到该材质（和在 Inspector 里手动拖材质效果一样）。
    /// - Prefab（修改 Prefab）：把 Prefab 里来自 FBX 的 MeshRenderer / SkinnedMeshRenderer 的所有材质槽设为该材质，只影响这个 Prefab。
    /// - Prefab（修改 FBX）：改 Prefab 引用的 FBX 的材质映射，并清除 Prefab 里对这些渲染器材质的覆盖，让 FBX 的材质生效。
    /// 直接修改资源文件，不支持 Ctrl+Z。
    /// </summary>
    public partial class ModelToolWindow
    {
        enum PrefabMode { EditPrefab = 0, EditFbx = 1 }

        const int MaxInfoTargets = 300;
        static readonly string[] s_ModeNames = { "修改 Prefab（只影响该 Prefab）", "修改 FBX（所有用到该 FBX 的地方都会变）" };
        static readonly string[] s_MatResultNames = { "已修改", "无变化", "跳过" };

        Material m_Mat;
        PrefabMode m_Mode;
        bool m_OnlyModel = true;
        bool m_InfoDirty = true;
        List<Target> m_MatView = new List<Target>();
        readonly List<Result> m_MatResults = new List<Result>();

        void LoadMaterialPrefs()
        {
            m_Mat = null;
            if (GlobalObjectId.TryParse(EditorPrefs.GetString(Key("Material"), ""), out var id))
                m_Mat = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) as Material;
            m_Mode = (PrefabMode)Mathf.Clamp(EditorPrefs.GetInt(Key("Mode"), 0), 0, 1);
            m_OnlyModel = EditorPrefs.GetBool(Key("OnlyModel"), true);
        }

        void SaveMaterialPrefs()
        {
            EditorPrefs.SetString(Key("Material"), m_Mat != null ? GlobalObjectId.GetGlobalObjectIdSlow(m_Mat).ToString() : "");
            EditorPrefs.SetInt(Key("Mode"), (int)m_Mode);
            EditorPrefs.SetBool(Key("OnlyModel"), m_OnlyModel);
        }

        void SetMaterial(Material m)
        {
            if (m == m_Mat) return;
            m_Mat = m;
            SaveMaterialPrefs();
            Repaint();
        }

        // ================================================================== 列表信息

        void RefreshInfo()
        {
            m_InfoDirty = false;
            m_MatView = m_Targets.ToList();
            bool tooMany = m_MatView.Count > MaxInfoTargets;
            foreach (var t in m_MatView)
            {
                t.warn = false;
                t.info = "";
                if (tooMany) continue;

                if (t.kind == Kind.Model)
                {
                    if (!(AssetImporter.GetAtPath(t.path) is ModelImporter mi)) continue;
                    if (mi.materialImportMode == ModelImporterMaterialImportMode.None)
                        t.info = "未导入材质（应用时自动开启）";
                    else if (mi.materialLocation == ModelImporterMaterialLocation.External)
                        t.info = "旧版外部材质（应用时改为材质映射）";
                    else
                    {
                        int n = SourceMaterialNames(t.path, mi).Count;
                        t.info = n > 0 ? $"{n} 个材质槽" : "没有材质槽";
                        t.warn = n == 0;
                    }
                }
                else
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(t.path);
                    var rs = go != null ? TargetRenderers(go, m_OnlyModel) : new List<Renderer>();
                    if (rs.Count == 0)
                    {
                        t.info = m_OnlyModel ? "没有来自 FBX 的渲染器" : "没有渲染器";
                        t.warn = true;
                    }
                    else if (m_Mode == PrefabMode.EditFbx)
                    {
                        int fbx = rs.Select(ModelPathOf).Where(p => p != null).Distinct().Count();
                        t.info = $"{rs.Count} 个渲染器 · 引用 {fbx} 个 FBX";
                    }
                    else t.info = $"{rs.Count} 个渲染器";
                }
            }
        }

        // ================================================================== 渲染器 / 模型工具

        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer smr) return smr.sharedMesh;
            return r.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
        }

        static int SubMeshCount(Renderer r)
        {
            var m = MeshOf(r);
            return m != null ? m.subMeshCount : 0;
        }

        /// <summary>渲染器的网格来自哪个模型文件（FBX 等）；不是模型网格时返回 null</summary>
        static string ModelPathOf(Renderer r)
        {
            var m = MeshOf(r);
            if (m == null) return null;
            var p = AssetDatabase.GetAssetPath(m);
            return !string.IsNullOrEmpty(p) && AssetImporter.GetAtPath(p) is ModelImporter ? p : null;
        }

        /// <summary>要处理的渲染器：MeshRenderer / SkinnedMeshRenderer（可只取网格来自模型文件的）</summary>
        static List<Renderer> TargetRenderers(GameObject root, bool onlyModel)
        {
            var list = new List<Renderer>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                if (onlyModel && ModelPathOf(r) == null) continue;
                list.Add(r);
            }
            return list;
        }

        static bool AllSlots(Renderer r, Material mat)
        {
            var mats = r.sharedMaterials;
            if (mats.Length < Mathf.Max(SubMeshCount(r), 1)) return false;
            foreach (var m in mats)
                if (m != mat) return false;
            return true;
        }

        /// <summary>所有材质槽都设为 mat（槽数 = 原槽数与子网格数取大）</summary>
        static Material[] Filled(Renderer r, Material mat)
        {
            int n = Mathf.Max(r.sharedMaterials.Length, SubMeshCount(r), 1);
            var arr = new Material[n];
            for (int i = 0; i < n; i++) arr[i] = mat;
            return arr;
        }

        /// <summary>清除 Prefab 实例上对材质的覆盖，返回材质是否因此改变</summary>
        static bool TryRevertMaterials(Renderer r)
        {
            if (!PrefabUtility.IsPartOfPrefabInstance(r)) return false;
            var before = r.sharedMaterials;
            var so = new SerializedObject(r);
            var p = so.FindProperty("m_Materials");
            if (p == null) return false;
            PrefabUtility.RevertPropertyOverride(p, InteractionMode.AutomatedAction);
            return !before.SequenceEqual(r.sharedMaterials);
        }

        /// <summary>模型的源材质名：内嵌的材质子资源 + 已有的材质映射</summary>
        static List<string> SourceMaterialNames(string path, ModelImporter mi)
        {
            var names = new List<string>();
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Material m && !names.Contains(m.name)) names.Add(m.name);
            foreach (var kv in mi.GetExternalObjectMap())
                if (kv.Key.type == typeof(Material) && !names.Contains(kv.Key.name)) names.Add(kv.Key.name);
            return names;
        }

        static string CheckWritable(string path, Material mat)
        {
            if (!path.StartsWith("Assets/", StringComparison.Ordinal)) return "不在 Assets 目录下（只读）";
            if (AssetDatabase.GetAssetPath(mat) == path) return "材质球就在这个文件里，不能赋予给自己";
            return null;
        }

        // ================================================================== 应用

        void ApplyMaterial()
        {
            var mat = m_Mat;
            if (mat == null || m_MatView.Count == 0) return;

            var prefabs = m_MatView.Where(t => t.kind != Kind.Model).Select(t => t.path).ToList();
            var models = m_MatView.Where(t => t.kind == Kind.Model).Select(t => t.path).ToList();

            // 修改 FBX 模式：Prefab 引用的 FBX 也要改
            var referenced = new List<string>();
            if (m_Mode == PrefabMode.EditFbx)
            {
                foreach (var p in prefabs)
                {
                    var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                    if (go == null) continue;
                    foreach (var r in TargetRenderers(go, true))
                    {
                        var mp = ModelPathOf(r);
                        if (mp != null && !models.Contains(mp) && !referenced.Contains(mp)) referenced.Add(mp);
                    }
                }
            }

            string msg = $"把材质「{mat.name}」赋予：\n\n" +
                         (prefabs.Count > 0 ? $"· {prefabs.Count} 个 Prefab（{(m_Mode == PrefabMode.EditPrefab ? "修改 Prefab" : "修改它引用的 FBX")}）\n" : "") +
                         (models.Count > 0 ? $"· {models.Count} 个 FBX\n" : "") +
                         (referenced.Count > 0 ? $"· Prefab 引用的 {referenced.Count} 个 FBX（用到这些 FBX 的其它地方也会变）\n" : "") +
                         (m_FromFolder ? "\n（选中了文件夹，包含其中及子文件夹的所有 Prefab / 模型）\n" : "") +
                         "\n会直接修改资源文件，无法用 Ctrl+Z 撤销，建议先提交 Git。";
            if (!EditorUtility.DisplayDialog("批量赋予材质", msg, "应用", "取消")) return;

            m_MatResults.Clear();
            int total = models.Count + referenced.Count + prefabs.Count;
            int step = 0;
            bool cancelled = false;
            try
            {
                RemapModels(models.Concat(referenced).ToList(), new HashSet<string>(referenced), mat, ref step, total, ref cancelled);
                if (!cancelled)
                {
                    foreach (var p in prefabs)
                    {
                        if (EditorUtility.DisplayCancelableProgressBar("批量赋予材质", Path.GetFileName(p), (float)step++ / total))
                        {
                            cancelled = true;
                            break;
                        }
                        m_MatResults.Add(ApplyPrefab(p, mat, m_Mode == PrefabMode.EditFbx));
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                AssetDatabase.SaveAssets();
            }

            int ok = m_MatResults.Count(r => r.status == Status.Changed);
            int same = m_MatResults.Count(r => r.status == Status.Unchanged);
            int bad = m_MatResults.Count(r => r.status == Status.Failed);
            string summary = $"已修改 {ok} 个，无需修改 {same} 个，跳过 {bad} 个" + (cancelled ? "（已取消，剩余未处理）" : "");
            Debug.Log($"{Tag} 材质「{mat.name}」：{summary}");
            foreach (var r in m_MatResults.Where(r => r.status == Status.Failed))
                Debug.LogWarning($"{Tag} 跳过 {r.path}：{r.msg}", AssetDatabase.LoadMainAssetAtPath(r.path));

            RefreshTargets(m_MatView.Select(t => t.path).ToList(), m_FromFolder);
            EditorUtility.DisplayDialog("批量赋予材质", summary + (bad > 0 ? "\n\n跳过的原因见窗口下方或 Console。" : ""), "确定");
        }

        /// <summary>FBX：把所有材质槽映射（Remap）到 mat</summary>
        void RemapModels(List<string> paths, HashSet<string> referenced, Material mat, ref int step, int total, ref bool cancelled)
        {
            if (paths.Count == 0) return;
            string Note(string p) => referenced.Contains(p) ? "（Prefab 引用）" : "";

            // 1) 先修正导入设置：未导入材质 → 开启；旧版外部材质 → 改为内嵌 + 映射。修正后需要重新导入才能拿到材质槽
            var valid = new List<string>();
            var fixedSettings = new HashSet<string>();
            var toReimport = new List<ModelImporter>();
            foreach (var p in paths)
            {
                string err = CheckWritable(p, mat);
                if (err == null && !(AssetImporter.GetAtPath(p) is ModelImporter)) err = "不是模型文件";
                if (err != null)
                {
                    m_MatResults.Add(new Result { path = p, status = Status.Failed, msg = err + Note(p) });
                    continue;
                }
                var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                bool fix = false;
                if (mi.materialImportMode == ModelImporterMaterialImportMode.None)
                {
                    mi.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
                    fix = true;
                }
                if (mi.materialLocation == ModelImporterMaterialLocation.External)
                {
                    mi.materialLocation = ModelImporterMaterialLocation.InPrefab;
                    fix = true;
                }
                if (fix)
                {
                    fixedSettings.Add(p);
                    toReimport.Add(mi);
                }
                valid.Add(p);
            }
            if (toReimport.Count > 0)
            {
                EditorUtility.DisplayProgressBar("批量赋予材质", "修正模型导入设置…", (float)step / total);
                AssetDatabase.StartAssetEditing();
                try
                {
                    foreach (var mi in toReimport) mi.SaveAndReimport();
                }
                finally
                {
                    AssetDatabase.StopAssetEditing();
                }
            }

            // 2) 映射材质，统一重新导入
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in valid)
                {
                    if (EditorUtility.DisplayCancelableProgressBar("批量赋予材质", Path.GetFileName(p), (float)step++ / total))
                    {
                        cancelled = true;
                        break;
                    }
                    var mi = (ModelImporter)AssetImporter.GetAtPath(p);
                    var names = SourceMaterialNames(p, mi);
                    if (names.Count == 0)
                    {
                        m_MatResults.Add(new Result { path = p, status = Status.Failed, msg = "模型里没有材质槽" + Note(p) });
                        continue;
                    }

                    var map = mi.GetExternalObjectMap();
                    int changed = 0;
                    foreach (var n in names)
                    {
                        var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), n);
                        if (map.TryGetValue(id, out var cur) && cur == mat) continue;
                        mi.RemoveRemap(id);
                        mi.AddRemap(id, mat);
                        changed++;
                    }

                    if (changed == 0 && !fixedSettings.Contains(p))
                    {
                        m_MatResults.Add(new Result { path = p, status = Status.Unchanged, msg = "已经是该材质" + Note(p) });
                        continue;
                    }
                    mi.SaveAndReimport();
                    m_MatResults.Add(new Result { path = p, status = Status.Changed, msg = $"映射 {names.Count} 个材质槽" + Note(p) });
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
        }

        /// <summary>Prefab：设置渲染器材质；revertOverrides = 先清除对 FBX 材质的覆盖（修改 FBX 模式）</summary>
        Result ApplyPrefab(string path, Material mat, bool revertOverrides)
        {
            var res = new Result { path = path };
            string err = CheckWritable(path, mat);
            if (err != null)
            {
                res.status = Status.Failed;
                res.msg = err;
                return res;
            }

            GameObject root = null;
            try
            {
                root = PrefabUtility.LoadPrefabContents(path);
                var renderers = TargetRenderers(root, m_OnlyModel);
                if (renderers.Count == 0)
                {
                    res.status = Status.Failed;
                    res.msg = m_OnlyModel ? "没有来自 FBX 的渲染器" : "没有渲染器";
                    return res;
                }

                int set = 0, reverted = 0;
                foreach (var r in renderers)
                {
                    if (revertOverrides && TryRevertMaterials(r)) reverted++;
                    if (AllSlots(r, mat)) continue;
                    r.sharedMaterials = Filled(r, mat);
                    set++;
                }

                if (set + reverted == 0)
                {
                    res.status = Status.Unchanged;
                    res.msg = "已经是该材质";
                    return res;
                }

                PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
                if (!success)
                {
                    res.status = Status.Failed;
                    res.msg = "保存 Prefab 失败";
                    return res;
                }
                res.status = Status.Changed;
                var parts = new List<string>();
                if (set > 0) parts.Add($"设置 {set} 个渲染器");
                if (reverted > 0) parts.Add($"清除 {reverted} 个材质覆盖");
                res.msg = string.Join("，", parts);
                return res;
            }
            catch (Exception e)
            {
                res.status = Status.Failed;
                res.msg = e.Message;
                return res;
            }
            finally
            {
                if (root != null) PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // ================================================================== 界面

        void DrawMaterialTab()
        {
            if (Event.current.type == EventType.Layout && m_InfoDirty) RefreshInfo();

            // ① 材质球
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("① 要赋予的材质球", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            var pr = GUILayoutUtility.GetRect(48, 48, GUILayout.Width(48), GUILayout.Height(48));
            Texture2D preview = null;
            if (m_Mat != null)
            {
                preview = AssetPreview.GetAssetPreview(m_Mat);
                if (preview == null && AssetPreview.IsLoadingAssetPreview(m_Mat.GetInstanceID())) Repaint();
            }
            if (preview != null) GUI.DrawTexture(pr, preview, ScaleMode.ScaleToFit);
            else EditorGUI.DrawRect(pr, new Color(0f, 0f, 0f, 0.15f));
            EditorGUILayout.BeginVertical();
            GUILayout.Space(4);
            var nm = (Material)EditorGUILayout.ObjectField(m_Mat, typeof(Material), false);
            if (nm != m_Mat) SetMaterial(nm);
            GUILayout.Label("拖入材质球，或在 Project 窗口中单选一个材质球", s_Gray);
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            // ② 目标
            EditorGUILayout.Space(8);
            DrawListHeader($"② 要被赋予的 Prefab / FBX（{m_MatView.Count} 个）");

            EditorGUI.BeginChangeCheck();
            m_Mode = (PrefabMode)EditorGUILayout.Popup(new GUIContent("Prefab 处理方式",
                "修改 Prefab：直接设置 Prefab 里渲染器的材质，只影响这个 Prefab。\n" +
                "修改 FBX：改 Prefab 引用的 FBX 的材质映射，并清除 Prefab 里的材质覆盖；所有用到该 FBX 的地方都会变。\n" +
                "直接选中的 FBX 总是修改 FBX 的材质映射。"), (int)m_Mode, s_ModeNames);
            m_OnlyModel = EditorGUILayout.Toggle(new GUIContent("只改 FBX 模型",
                "只处理网格来自 FBX 等模型文件的渲染器，不动文字、ProBuilder、代码生成的网格等其它渲染器"), m_OnlyModel);
            if (EditorGUI.EndChangeCheck())
            {
                SaveMaterialPrefs();
                m_InfoDirty = true;
            }

            m_Scroll[1] = EditorGUILayout.BeginScrollView(m_Scroll[1]);
            if (m_MatView.Count == 0)
                EditorGUILayout.HelpBox("在 Project 窗口中多选 Prefab 或 FBX（Ctrl / Shift 多选）。\n也可以选文件夹，会包含其中（含子文件夹）所有 Prefab 和 FBX。", MessageType.Info);
            else if (m_MatView.Count > MaxInfoTargets)
                EditorGUILayout.HelpBox($"数量较多（超过 {MaxInfoTargets} 个），不显示渲染器 / 材质槽统计。", MessageType.None);
            else if (m_FromFolder)
                GUILayout.Label("包含选中文件夹及其子文件夹中的 Prefab / 模型", s_Gray);
            foreach (var t in m_MatView)
            {
                EditorGUILayout.BeginHorizontal();
                DrawAssetName(t.path, KindName(t.kind, t.path));
                GUILayout.FlexibleSpace();
                GUILayout.Label(t.info ?? "", t.warn ? s_Warn : EditorStyles.miniLabel);
                if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40))) Ping(t.path);
                EditorGUILayout.EndHorizontal();
            }

            if (m_MatResults.Count > 0) DrawResults(m_MatResults, s_MatResultNames, null);
            EditorGUILayout.EndScrollView();

            // ③ 应用
            EditorGUILayout.Space(4);
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            using (new EditorGUI.DisabledScope(m_Mat == null || m_MatView.Count == 0 || playing))
            {
                string label = playing ? "播放模式下不可用"
                    : m_Mat == null ? "请先选择材质球"
                    : m_MatView.Count == 0 ? "请在 Project 窗口中选择 Prefab / FBX"
                    : $"③ 应用：把「{m_Mat.name}」赋予 {m_MatView.Count} 个资源";
                if (GUILayout.Button(label, GUILayout.Height(32)))
                {
                    ApplyMaterial();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.Space(4);
        }
    }
}
