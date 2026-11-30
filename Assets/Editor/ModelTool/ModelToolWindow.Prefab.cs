using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ModelTools
{
    /// <summary>
    /// 生成同名Prefab：选中 FBX，在指定文件夹生成同名 Prefab（根节点为空物体，FBX 作为子物体放在里面）。
    /// 文件夹：默认「FBX 所在文件夹的上一级/Prefab/」（如 Mountain/Mesh/a.fbx → Mountain/Prefab/），不存在就新建；可手动填写、选择或拖入文件夹；留空则生成在 FBX 所在文件夹。
    /// </summary>
    public partial class ModelToolWindow
    {
        enum PlanState { New, Exists, Conflict, Error }

        class PlanRow
        {
            public string src;  // FBX 路径
            public string dir;  // 目标文件夹（Assets/...）
            public string dst;  // 目标 Prefab 路径
            public PlanState state;
            public string msg;
        }

        static readonly string[] s_PrefabResultNames = { "已生成", "已跳过", "失败" };
        static readonly string[] s_ExistNames = { "跳过", "覆盖" };
        static readonly char[] s_BadChars = Path.GetInvalidFileNameChars();

        const string DirTooltip =
            "以 Assets 开头：生成到这个文件夹\n" +
            "相对路径（如 ../Prefab/、Prefab/）：相对于各 FBX 所在文件夹\n" +
            "留空：生成在 FBX 所在文件夹\n" +
            "文件夹不存在会自动新建";

        // 文件夹输入框：未手动修改时跟随选择自动填写「FBX 所在文件夹的上一级/Prefab/」
        [SerializeField] string m_DirText = "";
        [SerializeField] bool m_DirCustom;
        bool m_Overwrite;
        bool m_SelectCreated = true;

        readonly List<PlanRow> m_Plan = new List<PlanRow>();
        readonly List<string> m_PlanDirs = new List<string>();
        int m_PlanNewDirs;
        int m_IgnoredCount;
        bool m_PlanDirty = true;
        readonly List<Result> m_PrefabResults = new List<Result>();
        readonly List<string> m_Created = new List<string>();

        void LoadPrefabPrefs()
        {
            m_Overwrite = EditorPrefs.GetBool(Key("Overwrite"), false);
            m_SelectCreated = EditorPrefs.GetBool(Key("SelectCreated"), true);
        }

        void SavePrefabPrefs()
        {
            EditorPrefs.SetBool(Key("Overwrite"), m_Overwrite);
            EditorPrefs.SetBool(Key("SelectCreated"), m_SelectCreated);
        }

        // ================================================================== 路径

        /// <summary>默认文件夹（输入框显示）：所有 FBX 的默认文件夹相同时显示完整路径，否则显示相对路径 ../Prefab/</summary>
        static string AutoDirText(List<string> sources)
        {
            var dirs = sources.Select(DefaultDir).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return dirs.Count == 1 ? dirs[0] + "/" : "../" + DefaultFolderName + "/";
        }

        const string DefaultFolderName = "Prefab";

        /// <summary>上一级文件夹；Assets 没有上一级，返回 Assets</summary>
        static string ParentOf(string dir)
        {
            int i = dir.LastIndexOf('/');
            return i > 0 ? dir.Substring(0, i) : dir;
        }

        /// <summary>
        /// 默认生成文件夹：FBX 所在文件夹的上一级/Prefab（与 Mesh / Material / Prefab 并列的目录结构），
        /// 例如 Assets/Terrain/Mountain/Mesh/a.fbx → Assets/Terrain/Mountain/Prefab；FBX 直接在 Assets 下时为 Assets/Prefab
        /// </summary>
        static string DefaultDir(string src) => ParentOf(DirOf(src)) + "/" + DefaultFolderName;

        /// <summary>系统路径 → Assets/... 路径（必须在当前工程的 Assets 内）</summary>
        static bool TryToAssetPath(string fullPath, out string assetPath)
        {
            assetPath = null;
            string full;
            try
            {
                full = Path.GetFullPath(fullPath).Replace('\\', '/').TrimEnd('/');
            }
            catch (Exception)
            {
                return false;
            }
            string assets = ProjectRoot + "/Assets";
            if (string.Equals(full, assets, StringComparison.OrdinalIgnoreCase)) assetPath = "Assets";
            else if (full.StartsWith(assets + "/", StringComparison.OrdinalIgnoreCase)) assetPath = "Assets" + full.Substring(assets.Length);
            return assetPath != null;
        }

        /// <summary>把输入框内容解析为某个 FBX 的目标文件夹（规范化的 Assets/... 路径）</summary>
        static bool ResolveDir(string text, string src, out string dir, out string error)
        {
            dir = null;
            error = null;
            string t = (text ?? "").Trim().Replace('\\', '/');
            string combined;
            if (t.Length == 0) combined = DirOf(src);
            else if (t.Length >= 2 && t[1] == ':')
            {
                // 系统完整路径（例如从资源管理器复制的）
                if (!TryToAssetPath(t, out combined))
                {
                    error = "不在当前工程的 Assets 文件夹内";
                    return false;
                }
            }
            else
            {
                t = t.TrimStart('/');
                bool absolute = string.Equals(t, "Assets", StringComparison.OrdinalIgnoreCase) ||
                                t.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase);
                combined = absolute ? t : DirOf(src) + "/" + t;
            }

            var parts = new List<string>();
            foreach (var seg in combined.Split('/'))
            {
                string s = seg.Trim();
                if (s.Length == 0 || s == ".") continue;
                if (s == "..")
                {
                    if (parts.Count <= 1)
                    {
                        error = "超出了 Assets 文件夹";
                        return false;
                    }
                    parts.RemoveAt(parts.Count - 1);
                    continue;
                }
                if (s.IndexOfAny(s_BadChars) >= 0 || s.EndsWith("."))
                {
                    error = $"文件夹名「{s}」不合法";
                    return false;
                }
                if (s.StartsWith(".") || s.EndsWith("~"))
                {
                    error = $"文件夹「{s}」会被 Unity 忽略（以 . 开头或 ~ 结尾）";
                    return false;
                }
                parts.Add(s);
            }
            if (parts.Count == 0 || !string.Equals(parts[0], "Assets", StringComparison.OrdinalIgnoreCase))
            {
                error = "必须在 Assets 文件夹内";
                return false;
            }
            parts[0] = "Assets";
            dir = string.Join("/", parts);
            return true;
        }

        static bool FolderExists(string dir) => AssetDatabase.IsValidFolder(dir) || Directory.Exists(ToFull(dir));

        /// <summary>逐级确保文件夹存在（不存在就新建）；已有文件夹大小写不同时沿用已有的</summary>
        static bool EnsureFolder(string dir, out string real, out string error)
        {
            real = null;
            error = null;
            var parts = dir.Split('/');
            string cur = "Assets";
            for (int i = 1; i < parts.Length; i++)
            {
                string name = parts[i];
                string existing = AssetDatabase.GetSubFolders(cur)
                    .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    cur = existing;
                    continue;
                }
                string next = cur + "/" + name;
                if (File.Exists(ToFull(next)))
                {
                    error = $"已存在同名文件，不能新建文件夹：{next}";
                    return false;
                }
                if (Directory.Exists(ToFull(next)))
                {
                    // 在资源管理器里刚建的文件夹，Unity 还没导入
                    AssetDatabase.ImportAsset(next);
                    if (AssetDatabase.IsValidFolder(next))
                    {
                        cur = next;
                        continue;
                    }
                    error = $"文件夹存在但未被 Unity 导入：{next}";
                    return false;
                }
                string guid = AssetDatabase.CreateFolder(cur, name);
                string created = string.IsNullOrEmpty(guid) ? null : AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(created))
                {
                    error = $"无法新建文件夹：{next}";
                    return false;
                }
                Debug.Log($"{Tag} 新建文件夹 {created}");
                cur = created;
            }
            real = cur;
            return true;
        }

        // ================================================================== 生成计划

        void BuildPlan()
        {
            m_PlanDirty = false;
            m_Plan.Clear();
            m_PlanDirs.Clear();

            var sources = m_Targets.Where(t => t.kind == Kind.Model).Select(t => t.path).ToList();
            m_IgnoredCount = m_Targets.Count - sources.Count;
            if (!m_DirCustom) m_DirText = AutoDirText(sources);

            var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var src in sources)
            {
                var row = new PlanRow { src = src };
                m_Plan.Add(row);
                string err = null;
                // 默认：每个 FBX 各自的「上一级/Prefab」（不经过输入框文字，FBX 直接在 Assets 下时也不会出错）
                if (!m_DirCustom) row.dir = DefaultDir(src);
                else if (!ResolveDir(m_DirText, src, out row.dir, out err))
                {
                    row.state = PlanState.Error;
                    row.msg = err;
                    continue;
                }
                row.dst = row.dir + "/" + Path.GetFileNameWithoutExtension(src) + ".prefab";
                if (owner.TryGetValue(row.dst, out var other))
                {
                    row.state = PlanState.Conflict;
                    row.msg = $"与 {Path.GetFileName(other)} 同名，生成位置相同";
                    continue;
                }
                owner[row.dst] = src;
                row.state = File.Exists(ToFull(row.dst)) ? PlanState.Exists : PlanState.New;
                if (dirs.Add(row.dir)) m_PlanDirs.Add(row.dir);
            }
            m_PlanNewDirs = m_PlanDirs.Count(d => !FolderExists(d));
        }

        /// <summary>列表中显示的目标文件夹：相对 FBX 所在文件夹（同文件夹 / 子文件夹 / 上一级下的文件夹）或完整路径</summary>
        static string ShortDir(PlanRow r)
        {
            string srcDir = DirOf(r.src);
            if (string.Equals(r.dir, srcDir, StringComparison.OrdinalIgnoreCase)) return "FBX 同文件夹";
            if (r.dir.StartsWith(srcDir + "/", StringComparison.OrdinalIgnoreCase)) return "→ " + r.dir.Substring(srcDir.Length + 1) + "/";
            string parent = ParentOf(srcDir);
            if (parent != srcDir && r.dir.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase)) return "→ ../" + r.dir.Substring(parent.Length + 1) + "/";
            return "→ " + r.dir + "/";
        }

        // ================================================================== 生成

        void GeneratePrefabs()
        {
            BuildPlan();
            var todo = m_Plan.Where(r => r.state == PlanState.New || r.state == PlanState.Exists && m_Overwrite).ToList();
            if (todo.Count == 0) return;

            var overwrite = todo.Where(r => r.state == PlanState.Exists).ToList();
            if (overwrite.Count > 0)
            {
                var list = string.Join("\n", overwrite.Take(10).Select(r => "  " + r.dst));
                if (overwrite.Count > 10) list += $"\n  …共 {overwrite.Count} 个";
                if (!EditorUtility.DisplayDialog("生成同名Prefab",
                        $"以下 Prefab 已存在，将被覆盖：\n{list}\n\n覆盖会重新生成这些 Prefab，其中手动添加的内容会丢失（GUID 不变，已有引用不会断）。",
                        "覆盖", "取消"))
                    return;
            }

            m_PrefabResults.Clear();
            m_Created.Clear();

            // 1) 先建好所有目标文件夹
            var real = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dirErr = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in todo.Select(r => r.dir).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (EnsureFolder(d, out var rd, out var err)) real[d] = rd;
                else dirErr[d] = err;
            }

            // 2) 在预览场景中逐个生成，不影响当前打开的场景
            var created = new List<Object>();
            bool cancelled = false;
            int step = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                foreach (var r in m_Plan)
                {
                    var res = new Result { path = r.src };
                    m_PrefabResults.Add(res);
                    if (r.state == PlanState.Error || r.state == PlanState.Conflict)
                    {
                        res.status = Status.Failed;
                        res.msg = r.msg;
                        continue;
                    }
                    if (r.state == PlanState.Exists && !m_Overwrite)
                    {
                        res.status = Status.Unchanged;
                        res.path = r.dst;
                        res.msg = "已存在，跳过";
                        continue;
                    }
                    if (!cancelled && EditorUtility.DisplayCancelableProgressBar("生成同名Prefab", r.dst, (float)step++ / todo.Count))
                        cancelled = true;
                    if (cancelled)
                    {
                        res.status = Status.Unchanged;
                        res.msg = "已取消";
                        continue;
                    }
                    if (dirErr.TryGetValue(r.dir, out var de))
                    {
                        res.status = Status.Failed;
                        res.msg = de;
                        continue;
                    }

                    string dst = real[r.dir] + "/" + Path.GetFileName(r.dst);
                    bool existed = File.Exists(ToFull(dst));
                    if (existed && !m_Overwrite)
                    {
                        res.status = Status.Unchanged;
                        res.path = dst;
                        res.msg = "已存在，跳过";
                        continue;
                    }
                    var prefab = CreatePrefab(scene, r.src, dst, out var error);
                    if (prefab == null)
                    {
                        res.status = Status.Failed;
                        res.msg = error;
                        continue;
                    }
                    res.status = Status.Changed;
                    res.path = dst;
                    res.msg = (existed ? "覆盖：" : "新建：") + real[r.dir] + "/";
                    created.Add(prefab);
                    m_Created.Add(dst);
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                EditorSceneManager.ClosePreviewScene(scene);
            }

            int ok = m_PrefabResults.Count(r => r.status == Status.Changed);
            int skip = m_PrefabResults.Count(r => r.status == Status.Unchanged);
            int bad = m_PrefabResults.Count(r => r.status == Status.Failed);
            Debug.Log($"{Tag} 生成同名Prefab：生成 {ok} 个" + (skip > 0 ? $"，跳过 {skip} 个" : "") + (bad > 0 ? $"，失败 {bad} 个" : "") + (cancelled ? "（已取消）" : ""));
            foreach (var r in m_PrefabResults.Where(r => r.status == Status.Failed))
                Debug.LogWarning($"{Tag} 生成失败 {r.path}：{r.msg}", AssetDatabase.LoadMainAssetAtPath(r.path));

            if (created.Count > 0 && m_SelectCreated)
            {
                Selection.objects = created.ToArray();
                EditorGUIUtility.PingObject(created[created.Count - 1]);
            }
            ShowNotification(new GUIContent($"已生成 {ok} 个 Prefab" + (bad > 0 ? $"，失败 {bad} 个" : "")), 1.5);
            m_PlanDirty = true;
        }

        static GameObject CreatePrefab(Scene scene, string modelPath, string prefabPath, out string error)
        {
            error = null;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                error = "无法加载模型";
                return null;
            }

            var root = new GameObject(Path.GetFileNameWithoutExtension(modelPath));
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                // FBX 作为嵌套模型实例放在根节点下，保留模型自身的本地变换（导入时的轴向修正等）
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
                if (inst == null)
                {
                    error = "无法实例化模型";
                    return null;
                }
                inst.transform.SetParent(root.transform, false);

                var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok || prefab == null)
                {
                    error = "保存 Prefab 失败";
                    return null;
                }
                return prefab;
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // ================================================================== 界面

        void SetDir(string text)
        {
            // 输入框有焦点时不会刷新显示，先取消焦点
            GUI.FocusControl(null);
            GUIUtility.keyboardControl = 0;
            m_DirCustom = text != null;
            if (text != null) m_DirText = text;
            m_PlanDirty = true;
            Repaint();
        }

        void BrowseDir()
        {
            // 从当前目标文件夹（或最近的已存在上级）开始选
            string cand = m_Plan.FirstOrDefault(r => r.dir != null)?.dir ?? (m_Plan.Count > 0 ? DirOf(m_Plan[0].src) : "Assets");
            string start = ToFull(cand);
            while (!Directory.Exists(start) && start.Length > ProjectRoot.Length)
                start = Path.GetDirectoryName(start) ?? "";
            if (!Directory.Exists(start)) start = Application.dataPath;

            string picked = EditorUtility.OpenFolderPanel("选择 Prefab 生成文件夹", start, "");
            if (string.IsNullOrEmpty(picked)) return;
            if (!TryToAssetPath(picked, out var ap))
            {
                EditorUtility.DisplayDialog("选择文件夹", "请选择当前工程 Assets 文件夹内的文件夹。", "确定");
                return;
            }
            SetDir(ap + "/");
        }

        /// <summary>把 Project 窗口中的文件夹拖到输入框上</summary>
        void HandleFolderDrop(Rect rect)
        {
            var e = Event.current;
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform || !rect.Contains(e.mousePosition)) return;
            string folder = DragAndDrop.paths.FirstOrDefault(AssetDatabase.IsValidFolder);
            if (folder == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                SetDir(folder + "/");
            }
            e.Use();
        }

        void DrawPrefabTab()
        {
            if (Event.current.type == EventType.Layout && m_PlanDirty) BuildPlan();

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("Prefab 生成位置", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            string t = EditorGUILayout.TextField(new GUIContent("Prefab 文件夹", DirTooltip), m_DirText);
            if (EditorGUI.EndChangeCheck())
            {
                m_DirText = t;
                m_DirCustom = true;
                m_PlanDirty = true;
            }
            var fieldRect = GUILayoutUtility.GetLastRect();
            if (GUILayout.Button(new GUIContent("…", "选择文件夹"), EditorStyles.miniButtonLeft, GUILayout.Width(26)))
            {
                BrowseDir();
                GUIUtility.ExitGUI();
            }
            using (new EditorGUI.DisabledScope(!m_DirCustom))
            {
                if (GUILayout.Button(new GUIContent("默认", "恢复为「FBX 所在文件夹的上一级/Prefab/」"), EditorStyles.miniButtonRight, GUILayout.Width(40)))
                    SetDir(null);
            }
            EditorGUILayout.EndHorizontal();
            HandleFolderDrop(fieldRect);

            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(EditorGUIUtility.labelWidth + 2);
            GUILayout.Label("可手动填写、点「…」选择，或把文件夹拖到输入框；不存在会自动新建；留空则生成在 FBX 所在文件夹。默认为 FBX 所在文件夹的上一级/Prefab/；相对路径（如 ../Prefab/）相对于各 FBX 所在文件夹。", s_Hint);
            EditorGUILayout.EndHorizontal();

            if (m_PlanDirs.Count == 1)
            {
                bool isNew = m_PlanNewDirs > 0;
                EditorGUILayout.LabelField("生成到", m_PlanDirs[0] + "/" + (isNew ? "（不存在，将新建）" : ""), isNew ? s_Warn : EditorStyles.miniLabel);
            }
            else if (m_PlanDirs.Count > 1)
            {
                EditorGUILayout.LabelField("生成到", $"{m_PlanDirs.Count} 个文件夹（见下方每行）" + (m_PlanNewDirs > 0 ? $"，其中 {m_PlanNewDirs} 个将新建" : ""),
                    m_PlanNewDirs > 0 ? s_Warn : EditorStyles.miniLabel);
            }

            EditorGUI.BeginChangeCheck();
            m_Overwrite = EditorGUILayout.Popup(new GUIContent("已存在同名 Prefab", "覆盖：重新生成，Prefab 里手动添加的内容会丢失（GUID 不变，已有引用不会断）"),
                m_Overwrite ? 1 : 0, s_ExistNames) == 1;
            m_SelectCreated = EditorGUILayout.Toggle(new GUIContent("生成后选中 Prefab", "方便接着在「批量赋予材质」页给它们赋予材质"), m_SelectCreated);
            if (EditorGUI.EndChangeCheck()) SavePrefabPrefs();

            // 列表
            EditorGUILayout.Space(6);
            DrawListHeader($"选中的 FBX（{m_Plan.Count} 个）");
            m_Scroll[0] = EditorGUILayout.BeginScrollView(m_Scroll[0]);
            if (m_Plan.Count == 0)
            {
                EditorGUILayout.HelpBox("在 Project 窗口中选择 FBX（Ctrl / Shift 多选），也可以选文件夹（包含子文件夹中的模型）。" +
                                        (m_IgnoredCount > 0 ? $"\n当前选择中的 {m_IgnoredCount} 个 Prefab 已忽略。" : ""), MessageType.Info);
            }
            else
            {
                if (m_IgnoredCount > 0) GUILayout.Label($"已忽略选择中的 {m_IgnoredCount} 个 Prefab", s_Gray);
                if (m_FromFolder) GUILayout.Label("包含选中文件夹及其子文件夹中的模型", s_Gray);
            }
            float msgWidth = Mathf.Max(120, position.width * 0.45f);
            foreach (var r in m_Plan)
            {
                EditorGUILayout.BeginHorizontal();
                DrawAssetName(r.src, KindName(Kind.Model, r.src));
                GUILayout.FlexibleSpace();
                string state;
                GUIStyle style;
                switch (r.state)
                {
                    case PlanState.New: state = "新建"; style = s_Ok; break;
                    case PlanState.Exists: state = m_Overwrite ? "覆盖" : "已存在·跳过"; style = m_Overwrite ? s_Warn : s_Gray; break;
                    case PlanState.Conflict: state = "重名"; style = s_Bad; break;
                    default: state = "错误"; style = s_Bad; break;
                }
                bool ok = r.state == PlanState.New || r.state == PlanState.Exists;
                GUILayout.Label(new GUIContent(ok ? ShortDir(r) : r.msg, ok ? r.dst : r.msg), ok ? EditorStyles.miniLabel : s_Bad, GUILayout.MaxWidth(msgWidth));
                GUILayout.Label(state, style, GUILayout.Width(64));
                if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40)))
                    Ping(r.state == PlanState.Exists ? r.dst : r.src);
                EditorGUILayout.EndHorizontal();
            }

            if (m_PrefabResults.Count > 0)
            {
                DrawResults(m_PrefabResults, s_PrefabResultNames, () =>
                {
                    if (m_Created.Count == 0) return;
                    if (GUILayout.Button(new GUIContent("给它们赋予材质 →", "切换到「批量赋予材质」页，列表为刚生成的 Prefab"), EditorStyles.miniButton, GUILayout.Width(110)))
                    {
                        RefreshTargets(m_Created.ToList(), false);
                        SetTab(Tab.Material);
                        GUIUtility.ExitGUI();
                    }
                });
            }
            EditorGUILayout.EndScrollView();

            // 生成按钮
            EditorGUILayout.Space(4);
            int todo = m_Plan.Count(r => r.state == PlanState.New || r.state == PlanState.Exists && m_Overwrite);
            int exists = m_Plan.Count(r => r.state == PlanState.Exists);
            bool playing = EditorApplication.isPlayingOrWillChangePlaymode;
            using (new EditorGUI.DisabledScope(todo == 0 || playing))
            {
                string label = playing ? "播放模式下不可用"
                    : m_Plan.Count == 0 ? "请在 Project 窗口中选择 FBX"
                    : todo > 0 ? $"生成 {todo} 个同名 Prefab"
                    : exists > 0 ? "已全部存在（「已存在同名 Prefab」改为覆盖可重新生成）"
                    : "没有可生成的 FBX（见列表中的错误）";
                if (GUILayout.Button(label, GUILayout.Height(32)))
                {
                    GeneratePrefabs();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUILayout.Space(4);
        }
    }
}
