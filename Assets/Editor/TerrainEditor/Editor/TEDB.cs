using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    public static class TEPaths
    {
        const string AsmName = "TerrainEditor.Editor";
        const string FallbackRoot = "Assets/TerrainEditor";
        static string s_Root;

        /// <summary>
        /// 工具根目录。不写死路径：按 TerrainEditor.Editor 程序集文件的位置推算
        /// （&lt;根目录&gt;/Editor/TerrainEditor.Editor.asmdef），整个文件夹移动到别处后无需改代码。
        /// </summary>
        public static string Root => s_Root ??= FindRoot();

        static string FindRoot()
        {
            try
            {
                var asmdef = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(AsmName);
                if (!string.IsNullOrEmpty(asmdef))
                {
                    var dir = Path.GetDirectoryName(Path.GetDirectoryName(asmdef));
                    if (!string.IsNullOrEmpty(dir)) return dir.Replace('\\', '/');
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[拓扑编辑器] 无法定位工具目录，使用默认路径：" + e.Message);
            }
            return FallbackRoot;
        }

        public static string ConfigDir => Root + "/Config";
        public static string TopologyDir => ConfigDir + "/Topology";
        /// <summary>资产表（xlsx：资产表 / 一级类型 / 二级类型 三个页签）</summary>
        public static string AssetTableFile => ConfigDir + "/AssetTable.xlsx";
        /// <summary>旧版单页 CSV，首次保存后转换为 xlsx 并删除</summary>
        public static string LegacyAssetTableCsv => ConfigDir + "/AssetTable.csv";
        public static string CollectionsFile => ConfigDir + "/Collections.json";
        public static string PrefabConfigFile => ConfigDir + "/PrefabConfig.json";
        public static string IconDir => Root + "/Icons";
        public static string SceneDataDir => Root + "/SceneData";

        public static string TopologyFile(int id) => $"{TopologyDir}/Topology_{id}.json";

        public static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName.Replace('\\', '/');
        public static string ToFull(string assetPath) => ProjectRoot + "/" + assetPath;

        public static string ToAssetPath(string fullPath)
        {
            fullPath = fullPath.Replace('\\', '/');
            var root = ProjectRoot + "/";
            return fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? fullPath.Substring(root.Length) : fullPath;
        }

        public static void EnsureDir(string assetDir)
        {
            var full = ToFull(assetDir);
            if (!Directory.Exists(full)) Directory.CreateDirectory(full);
        }
    }

    /// <summary>
    /// 编辑器数据中心：负责加载/保存所有配置文件，维护脏标记，缓存图标与Prefab。
    /// 拓扑编辑器与绘制编辑器共用同一份内存数据（未保存的修改也能立即在场景中预览）。
    /// </summary>
    [InitializeOnLoad]
    public static class TEDB
    {
        static TopoDatabase s_Db;
        static readonly Dictionary<object, string> s_Saved = new Dictionary<object, string>(new RefComparer());
        static readonly Dictionary<object, bool> s_DirtyCache = new Dictionary<object, bool>(new RefComparer());
        static readonly Dictionary<string, Texture2D> s_IconCache = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, GameObject> s_PrefabCache = new Dictionary<string, GameObject>();
        static readonly UTF8Encoding s_Utf8Bom = new UTF8Encoding(true);
        static readonly UTF8Encoding s_Utf8 = new UTF8Encoding(false);

        public static readonly List<string> LoadErrors = new List<string>();

        /// <summary>任意配置数据被修改/重新加载</summary>
        public static event Action Changed;
        /// <summary>配置被整体重新加载（引用全部失效）</summary>
        public static event Action Reloaded;

        static TEDB()
        {
            EditorApplication.projectChanged += () =>
            {
                s_IconCache.Clear();
                s_PrefabCache.Clear();
            };
            AssemblyReloadEvents.beforeAssemblyReload += StashDirty;
            // 一级类型名称取自资产表“一级类型”页签
            TEDefine.Type1NameProvider = id => s_Db?.assets.GetType1(id)?.name;
        }

        // ------------------------------------------------------------ 域重载时暂存未保存的修改

        const string StashKey = "TerrainEditor.TEDB.Stash";

        [Serializable]
        class StashItem
        {
            public string kind;
            public string path;
            public string text;
            /// <summary>暂存时磁盘上的内容；恢复时磁盘内容已变化（被外部修改）则不覆盖</summary>
            public string baseline;
        }

        [Serializable]
        class Stash
        {
            public List<StashItem> items = new List<StashItem>();
        }

        static void StashDirty()
        {
            if (s_Db == null) return;
            var st = new Stash();
            StashItem Item(string kind, object doc, string path = "") =>
                new StashItem { kind = kind, path = path, text = Serialize(doc), baseline = s_Saved.TryGetValue(doc, out var b) ? b : null };
            if (IsDirty(s_Db.assets)) st.items.Add(Item("assets", s_Db.assets));
            if (IsDirty(s_Db.collections)) st.items.Add(Item("collections", s_Db.collections));
            if (IsDirty(s_Db.prefabs)) st.items.Add(Item("prefabs", s_Db.prefabs));
            foreach (var t in s_Db.topologies)
                if (IsDirty(t)) st.items.Add(Item("topo", t, t.loadedPath ?? ""));
            if (st.items.Count > 0) SessionState.SetString(StashKey, JsonUtility.ToJson(st));
            else SessionState.EraseString(StashKey);
        }

        static void RestoreStash(TopoDatabase db)
        {
            var json = SessionState.GetString(StashKey, "");
            SessionState.EraseString(StashKey);
            if (string.IsNullOrEmpty(json)) return;
            Stash st;
            try { st = JsonUtility.FromJson<Stash>(json); }
            catch { return; }
            if (st?.items == null) return;
            int restored = 0;
            foreach (var it in st.items)
            {
                try
                {
                    // 磁盘文件在重编译期间被外部修改过 → 以磁盘为准
                    object current = it.kind == "assets" ? db.assets : it.kind == "collections" ? db.collections : it.kind == "prefabs" ? (object)db.prefabs
                        : string.IsNullOrEmpty(it.path) ? null : db.topologies.Find(x => x.loadedPath == it.path);
                    if (current != null && !string.IsNullOrEmpty(it.baseline) && Serialize(current) != it.baseline)
                    {
                        Debug.LogWarning($"[拓扑编辑器] {(it.kind == "topo" ? it.path : it.kind)} 已被外部修改，放弃恢复编辑器中未保存的修改");
                        continue;
                    }
                    restored++;
                    switch (it.kind)
                    {
                        case "assets": db.assets.CopyFrom(AssetTable.FromText(it.text)); break;
                        case "collections": JsonUtility.FromJsonOverwrite(it.text, db.collections); db.collections.Sanitize(); break;
                        case "prefabs": JsonUtility.FromJsonOverwrite(it.text, db.prefabs); db.prefabs.Sanitize(); break;
                        case "topo":
                        {
                            var t = string.IsNullOrEmpty(it.path) ? null : db.topologies.Find(x => x.loadedPath == it.path);
                            if (t == null)
                            {
                                t = new TopologyData();
                                db.topologies.Add(t);
                            }
                            JsonUtility.FromJsonOverwrite(it.text, t);
                            t.Sanitize();
                            t.loadedPath = string.IsNullOrEmpty(it.path) ? null : it.path;
                            break;
                        }
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[拓扑编辑器] 恢复未保存修改失败：" + e.Message);
                }
            }
            db.topologies.Sort((a, b) => a.topologyId.CompareTo(b.topologyId));
            if (restored > 0) Debug.Log($"[拓扑编辑器] 已恢复脚本重新编译前未保存的 {restored} 项配置修改");
        }

        class RefComparer : IEqualityComparer<object>
        {
            public new bool Equals(object a, object b) => ReferenceEquals(a, b);
            public int GetHashCode(object o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        public static TopoDatabase DB
        {
            get
            {
                if (s_Db == null) ReloadAll(true);
                return s_Db;
            }
        }

        public static bool Loaded => s_Db != null;

        // ================================================================== 加载

        /// <summary>从磁盘重新加载全部配置（丢弃内存中未保存的修改）</summary>
        public static void ReloadAll() => ReloadAll(false);

        static void ReloadAll(bool restoreStash)
        {
            if (!restoreStash) SessionState.EraseString(StashKey);
            LoadErrors.Clear();
            s_Saved.Clear();
            s_DirtyCache.Clear();
            s_IconCache.Clear();
            s_PrefabCache.Clear();

            var db = new TopoDatabase();

            // 资产表
            bool legacyCsv;
            try
            {
                db.assets = LoadAssetTableFromDisk(LoadErrors, out legacyCsv);
            }
            catch (Exception e)
            {
                LoadErrors.Add($"资产表读取失败：{e.Message}");
                db.assets = new AssetTable();
                db.assets.EnsureTypeDefs();
                legacyCsv = false;
            }

            // 集合
            db.collections = LoadJson<CollectionsData>(TEPaths.CollectionsFile) ?? new CollectionsData();
            db.collections.Sanitize();

            // Prefab配置
            db.prefabs = LoadJson<PrefabConfigData>(TEPaths.PrefabConfigFile) ?? new PrefabConfigData();
            db.prefabs.Sanitize();
            bool prefabFixed = FixPrefabPaths(db.prefabs);
            var assetsOnDisk = Serialize(db.assets);
            FixIconPaths(db.assets);

            // 拓扑文件
            var topoDir = TEPaths.ToFull(TEPaths.TopologyDir);
            if (Directory.Exists(topoDir))
            {
                foreach (var f in Directory.GetFiles(topoDir, "*.json"))
                {
                    try
                    {
                        var t = JsonUtility.FromJson<TopologyData>(ReadText(f));
                        if (t == null) continue;
                        t.Sanitize();
                        t.loadedPath = TEPaths.ToAssetPath(f);
                        if (db.topologies.Exists(x => x.topologyId == t.topologyId))
                        {
                            LoadErrors.Add($"拓扑ID重复：{t.topologyId}（{t.loadedPath}）已忽略");
                            continue;
                        }
                        db.topologies.Add(t);
                    }
                    catch (Exception e)
                    {
                        LoadErrors.Add($"拓扑文件解析失败：{f}\n{e.Message}");
                    }
                }
            }
            db.topologies.Sort((a, b) => a.topologyId.CompareTo(b.topologyId));

            s_Db = db;
            // 旧版 CSV 视为未保存，保存时转换为 xlsx
            s_Saved[db.assets] = legacyCsv ? "" : assetsOnDisk;
            s_Saved[db.collections] = Serialize(db.collections);
            s_Saved[db.prefabs] = prefabFixed ? "" : Serialize(db.prefabs);
            foreach (var t in db.topologies)
            {
                var onDisk = Serialize(t);
                bool matFixed = false;
                foreach (var r in t.rules)
                {
                    foreach (var e in r.forward.entries) matFixed |= FixEntryMaterial(e);
                    foreach (var e in r.mirror.entries) matFixed |= FixEntryMaterial(e);
                }
                // 修复了材质路径：标记为未保存，保存时写回
                s_Saved[t] = matFixed ? "" : onDisk;
            }
            if (restoreStash) RestoreStash(db);
            db.MarkDirty();

            foreach (var e in LoadErrors) Debug.LogWarning("[拓扑编辑器] " + e);
            Reloaded?.Invoke();
            Changed?.Invoke();
        }

        /// <summary>
        /// 图标路径失效（如文件夹被移动）时，到当前图标目录中按文件名查找并修正。
        /// 修正只在内存中，资产表显示为未保存，保存后写回文件。
        /// </summary>
        static bool FixIconPaths(AssetTable table)
        {
            int n = 0;
            foreach (var r in table.rows)
            {
                if (string.IsNullOrEmpty(r.icon) || File.Exists(TEPaths.ToFull(r.icon))) continue;
                var candidate = TEPaths.IconDir + "/" + Path.GetFileName(r.icon);
                if (!File.Exists(TEPaths.ToFull(candidate))) continue;
                r.icon = candidate;
                n++;
            }
            if (n > 0)
            {
                table.MarkDirty();
                Debug.Log($"[拓扑编辑器] {n} 个图标路径已失效，已按文件名在 {TEPaths.IconDir} 中找到并修正，保存资产表后生效");
            }
            return n > 0;
        }

        /// <summary>读取资产表：优先 xlsx（三个页签），没有时读取旧版 CSV</summary>
        public static AssetTable LoadAssetTableFromDisk(List<string> errors, out bool legacyCsv)
        {
            legacyCsv = false;
            var xlsx = TEPaths.ToFull(TEPaths.AssetTableFile);
            if (File.Exists(xlsx))
            {
                var book = XlsxUtil.Read(xlsx);
                List<List<string>> Get(string n) => book.TryGetValue(n, out var s) ? s : null;
                var main = Get(AssetTable.SheetMain);
                if (main == null)
                {
                    // 找不到“资产表”页签时，取第一个非枚举页签
                    foreach (var kv in book)
                    {
                        if (kv.Key == AssetTable.SheetType1 || kv.Key == AssetTable.SheetType2) continue;
                        main = kv.Value;
                        errors?.Add($"资产表中没有名为“{AssetTable.SheetMain}”的页签，已使用“{kv.Key}”");
                        break;
                    }
                }
                return AssetTable.FromSheets(main, Get(AssetTable.SheetType1), Get(AssetTable.SheetType2), errors);
            }

            var csv = TEPaths.ToFull(TEPaths.LegacyAssetTableCsv);
            if (File.Exists(csv))
            {
                legacyCsv = true;
                return AssetTable.FromCsv(ReadText(csv), errors);
            }

            var table = new AssetTable();
            table.EnsureTypeDefs();
            return table;
        }

        /// <summary>
        /// 读取文本并自动识别编码：带BOM → 按BOM；合法UTF-8 → UTF-8；否则按 GBK（Excel/WPS 另存的 CSV 默认是 GBK）
        /// </summary>
        public static string ReadText(string fullPath)
        {
            var bytes = File.ReadAllBytes(fullPath);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                try
                {
                    var text = Encoding.GetEncoding(936).GetString(bytes);
                    Debug.Log($"[拓扑编辑器] {TEPaths.ToAssetPath(fullPath)} 不是 UTF-8，已按 GBK 读取（从编辑器保存时会转为 UTF-8）");
                    return text;
                }
                catch (Exception)
                {
                    return Encoding.UTF8.GetString(bytes);
                }
            }
        }

        // ------------------------------------------------------------ 外部修改检测

        /// <summary>配置文件在磁盘上被外部修改（如 Excel 编辑 CSV）时自动重新加载</summary>
        public static void CheckExternalChanges()
        {
            if (s_Db == null) return;
            var changed = new List<string>();
            try
            {
                string Disk(string assetPath)
                {
                    var f = TEPaths.ToFull(assetPath);
                    return File.Exists(f) ? ReadText(f) : null;
                }
                bool Differs(object doc, string normalized) => normalized != null && (!s_Saved.TryGetValue(doc, out var saved) || saved != normalized);

                if (File.Exists(TEPaths.ToFull(TEPaths.AssetTableFile)) &&
                    Differs(s_Db.assets, Serialize(LoadAssetTableFromDisk(null, out _)))) changed.Add(TEPaths.AssetTableFile);

                var cj = Disk(TEPaths.CollectionsFile);
                if (cj != null)
                {
                    var c = JsonUtility.FromJson<CollectionsData>(cj);
                    c?.Sanitize();
                    if (c != null && Differs(s_Db.collections, Serialize(c))) changed.Add(TEPaths.CollectionsFile);
                }

                var pj = Disk(TEPaths.PrefabConfigFile);
                if (pj != null)
                {
                    var p = JsonUtility.FromJson<PrefabConfigData>(pj);
                    p?.Sanitize();
                    if (p != null && s_Saved.TryGetValue(s_Db.prefabs, out var ps) && ps != "" && ps != Serialize(p)) changed.Add(TEPaths.PrefabConfigFile);
                }

                var known = new HashSet<string>();
                foreach (var t in s_Db.topologies)
                    if (!string.IsNullOrEmpty(t.loadedPath)) known.Add(t.loadedPath);
                var dir = TEPaths.ToFull(TEPaths.TopologyDir);
                if (Directory.Exists(dir))
                {
                    foreach (var f in Directory.GetFiles(dir, "*.json"))
                    {
                        var ap = TEPaths.ToAssetPath(f);
                        var topo = s_Db.topologies.Find(x => x.loadedPath == ap);
                        if (topo == null) { changed.Add(ap); continue; }
                        known.Remove(ap);
                        var t = JsonUtility.FromJson<TopologyData>(ReadText(f));
                        t?.Sanitize();
                        if (t != null && Differs(topo, Serialize(t))) changed.Add(ap);
                    }
                }
                // 已保存过但文件被外部删除
                foreach (var ap in known)
                {
                    var topo = s_Db.topologies.Find(x => x.loadedPath == ap);
                    if (topo != null && s_Saved.ContainsKey(topo)) changed.Add(ap);
                }
            }
            catch (Exception e)
            {
                // 文件可能正被 Excel 占用，下次导入时会重新检测
                Debug.LogWarning("[拓扑编辑器] 检测配置文件修改失败：" + e.Message);
                return;
            }

            if (changed.Count == 0) return;
            if (AnyDirty())
            {
                Debug.LogWarning("[拓扑编辑器] 配置文件被外部修改，但编辑器中有未保存的修改，未自动重新加载：\n" + string.Join("\n", changed) +
                                 "\n请在拓扑编辑器中保存（覆盖外部修改）或点击“重新加载”（放弃编辑器中的修改）。");
                return;
            }
            Debug.Log("[拓扑编辑器] 检测到配置文件被外部修改，已重新加载：\n" + string.Join("\n", changed));
            ReloadAll();
        }

        static T LoadJson<T>(string assetPath) where T : class
        {
            var full = TEPaths.ToFull(assetPath);
            if (!File.Exists(full)) return null;
            try
            {
                return JsonUtility.FromJson<T>(ReadText(full));
            }
            catch (Exception e)
            {
                LoadErrors.Add($"{assetPath} 解析失败：{e.Message}");
                return null;
            }
        }

        /// <summary>路径失效但GUID有效时自动修复路径</summary>
        static bool FixPrefabPaths(PrefabConfigData data)
        {
            bool changed = false;
            foreach (var p in data.prefabs)
            {
                bool exists = !string.IsNullOrEmpty(p.path) && File.Exists(TEPaths.ToFull(p.path));
                if (!exists && !string.IsNullOrEmpty(p.guid))
                {
                    var np = AssetDatabase.GUIDToAssetPath(p.guid);
                    if (!string.IsNullOrEmpty(np) && File.Exists(TEPaths.ToFull(np)))
                    {
                        Debug.Log($"[拓扑编辑器] Prefab {p.prefabId} 路径已修复：{p.path} → {np}");
                        p.path = np;
                        changed = true;
                    }
                }
                else if (exists && string.IsNullOrEmpty(p.guid))
                {
                    p.guid = AssetDatabase.AssetPathToGUID(p.path);
                    changed = true;
                }
            }
            return changed;
        }

        // ================================================================== 序列化/脏标记

        public static string Serialize(object doc)
        {
            switch (doc)
            {
                case AssetTable t: return t.ToText();
                case null: return "";
                default: return JsonUtility.ToJson(doc, false);
            }
        }

        public static void Overwrite(object doc, string text)
        {
            switch (doc)
            {
                case AssetTable t:
                    t.CopyFrom(AssetTable.FromText(text));
                    break;
                case TopologyData topo:
                    JsonUtility.FromJsonOverwrite(text, topo);
                    topo.Sanitize();
                    break;
                case CollectionsData c:
                    JsonUtility.FromJsonOverwrite(text, c);
                    c.Sanitize();
                    break;
                case PrefabConfigData p:
                    JsonUtility.FromJsonOverwrite(text, p);
                    p.Sanitize();
                    break;
            }
            MarkModified(doc);
        }

        /// <summary>数据被修改后调用：刷新脏标记与索引，并广播</summary>
        public static void MarkModified(object doc)
        {
            if (doc == null) return;
            s_DirtyCache[doc] = !s_Saved.TryGetValue(doc, out var saved) || saved != Serialize(doc);
            s_Db?.MarkDirty();
            Changed?.Invoke();
        }

        public static bool IsDirty(object doc)
        {
            if (doc == null) return false;
            if (!s_DirtyCache.TryGetValue(doc, out var d))
            {
                d = !s_Saved.TryGetValue(doc, out var saved) || saved != Serialize(doc);
                s_DirtyCache[doc] = d;
            }
            return d;
        }

        public static bool AnyDirty()
        {
            if (s_Db == null) return false;
            if (IsDirty(s_Db.assets) || IsDirty(s_Db.collections) || IsDirty(s_Db.prefabs)) return true;
            foreach (var t in s_Db.topologies) if (IsDirty(t)) return true;
            return false;
        }

        // ================================================================== 保存

        public static bool Save(object doc)
        {
            if (doc == null) return false;
            try
            {
                string path;
                switch (doc)
                {
                    case AssetTable t:
                        path = TEPaths.AssetTableFile;
                        if (!SaveAssetTable(t)) return false;
                        break;
                    case CollectionsData c:
                        path = TEPaths.CollectionsFile;
                        WriteFile(path, JsonUtility.ToJson(c, true), false);
                        break;
                    case PrefabConfigData p:
                        path = TEPaths.PrefabConfigFile;
                        WriteFile(path, JsonUtility.ToJson(p, true), false);
                        break;
                    case TopologyData topo:
                        path = TEPaths.TopologyFile(topo.topologyId);
                        // 修改了拓扑ID → 删除旧文件（旧文件名未被其它拓扑占用时）
                        if (!string.IsNullOrEmpty(topo.loadedPath) && topo.loadedPath != path &&
                            !DB.topologies.Exists(x => x != topo && TEPaths.TopologyFile(x.topologyId) == topo.loadedPath))
                            AssetDatabase.DeleteAsset(topo.loadedPath);
                        WriteFile(path, JsonUtility.ToJson(topo, true), false);
                        topo.loadedPath = path;
                        break;
                    default: return false;
                }
                s_Saved[doc] = Serialize(doc);
                s_DirtyCache[doc] = false;
                Changed?.Invoke();
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[拓扑编辑器] 保存失败：" + e);
                return false;
            }
        }

        static bool SaveAssetTable(AssetTable t)
        {
            TEPaths.EnsureDir(TEPaths.ConfigDir);
            var full = TEPaths.ToFull(TEPaths.AssetTableFile);
            try
            {
                XlsxUtil.Write(full, new[]
                {
                    new XlsxUtil.SheetData { name = AssetTable.SheetMain, rows = t.MainSheet(), widths = AssetTable.ColWidth },
                    new XlsxUtil.SheetData { name = AssetTable.SheetType1, rows = t.Type1Sheet(), widths = AssetTable.T1Width },
                    new XlsxUtil.SheetData { name = AssetTable.SheetType2, rows = t.Type2Sheet(), widths = AssetTable.T2Width },
                });
            }
            catch (IOException e)
            {
                EditorUtility.DisplayDialog("保存资产表失败", $"{TEPaths.AssetTableFile} 可能正被 Excel / WPS 打开，请关闭后重试。\n\n{e.Message}", "确定");
                return false;
            }
            AssetDatabase.ImportAsset(TEPaths.AssetTableFile);
            // 旧版 CSV 已转换为 xlsx
            if (File.Exists(TEPaths.ToFull(TEPaths.LegacyAssetTableCsv)))
            {
                AssetDatabase.DeleteAsset(TEPaths.LegacyAssetTableCsv);
                Debug.Log($"[拓扑编辑器] 资产表已转换为 {TEPaths.AssetTableFile}，旧的 CSV 已删除");
            }
            return true;
        }

        static void WriteFile(string assetPath, string text, bool bom)
        {
            var dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir)) TEPaths.EnsureDir(dir);
            File.WriteAllText(TEPaths.ToFull(assetPath), text, bom ? s_Utf8Bom : s_Utf8);
            AssetDatabase.ImportAsset(assetPath);
        }

        public static void SaveAll()
        {
            if (s_Db == null) return;
            if (IsDirty(s_Db.assets)) Save(s_Db.assets);
            if (IsDirty(s_Db.collections)) Save(s_Db.collections);
            if (IsDirty(s_Db.prefabs)) Save(s_Db.prefabs);
            foreach (var t in s_Db.topologies) if (IsDirty(t)) Save(t);
        }

        // ================================================================== 拓扑管理

        public static int NextTopologyId()
        {
            int max = 0;
            foreach (var t in DB.topologies) max = Mathf.Max(max, t.topologyId);
            return max + 1;
        }

        public static TopologyData CreateTopology(string name, int id = 0)
        {
            if (id <= 0 || DB.GetTopology(id) != null) id = NextTopologyId();
            var t = new TopologyData { topologyId = id, name = name };
            t.Sanitize();
            DB.topologies.Add(t);
            DB.topologies.Sort((a, b) => a.topologyId.CompareTo(b.topologyId));
            MarkModified(t);
            return t;
        }

        public static void DeleteTopology(TopologyData t)
        {
            if (t == null) return;
            DB.topologies.Remove(t);
            var path = !string.IsNullOrEmpty(t.loadedPath) ? t.loadedPath : TEPaths.TopologyFile(t.topologyId);
            if (File.Exists(TEPaths.ToFull(path))) AssetDatabase.DeleteAsset(path);
            s_Saved.Remove(t);
            s_DirtyCache.Remove(t);
            DB.MarkDirty();
            Changed?.Invoke();
        }

        // ================================================================== 资源缓存

        public static Texture2D LoadIcon(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (s_IconCache.TryGetValue(path, out var t) && t != null) return t;
            t = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            s_IconCache[path] = t;
            return t;
        }

        /// <summary>资产图标；图标为空时回退为模型预览</summary>
        public static Texture GetAssetIcon(AssetRow row)
        {
            if (row == null) return null;
            var icon = LoadIcon(row.icon);
            if (icon != null) return icon;
            var prefab = LoadPrefab(row.modelPath);
            if (prefab != null) return AssetPreview.GetAssetPreview(prefab) ?? AssetPreview.GetMiniThumbnail(prefab);
            return null;
        }

        public static Texture GetAssetIcon(int id) => GetAssetIcon(DB.GetAsset(id));

        public static GameObject LoadPrefab(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (s_PrefabCache.TryGetValue(path, out var g) && g != null) return g;
            g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            s_PrefabCache[path] = g;
            return g;
        }

        public static GameObject LoadPrefab(int prefabId) => LoadPrefab(DB.GetPrefab(prefabId)?.path);

        public static Material LoadMaterial(string path)
        {
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        /// <summary>设置输出条目的材质（null = 使用 Prefab 默认材质）</summary>
        public static void SetEntryMaterial(OutputEntry e, Material mat)
        {
            var path = mat != null ? AssetDatabase.GetAssetPath(mat) : "";
            e.material = path;
            e.materialGuid = string.IsNullOrEmpty(path) ? "" : AssetDatabase.AssetPathToGUID(path);
        }

        /// <summary>材质路径失效时按 GUID 修复（材质被移动 / 改名），返回是否修改</summary>
        public static bool FixEntryMaterial(OutputEntry e)
        {
            if (!e.HasMaterial || string.IsNullOrEmpty(e.materialGuid) || LoadMaterial(e.material) != null) return false;
            var path = AssetDatabase.GUIDToAssetPath(e.materialGuid);
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadAssetAtPath<Material>(path) == null) return false;
            Debug.Log($"[拓扑编辑器] 输出材质路径已修复：{e.material} → {path}");
            e.material = path;
            return true;
        }

        public static PrefabEntry FindPrefabEntry(GameObject prefab)
        {
            if (prefab == null) return null;
            var path = AssetDatabase.GetAssetPath(prefab);
            return DB.prefabs.prefabs.Find(p => p.path == path);
        }

        /// <summary>注册 Prefab 到 Prefab 配置（已存在则直接返回）</summary>
        public static PrefabEntry RegisterPrefab(GameObject prefab)
        {
            if (prefab == null) return null;
            var path = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(path)) return null;
            var e = DB.prefabs.prefabs.Find(p => p.path == path);
            if (e != null) return e;
            e = new PrefabEntry
            {
                prefabId = DB.prefabs.NextId(),
                name = prefab.name,
                path = path,
                guid = AssetDatabase.AssetPathToGUID(path),
            };
            DB.prefabs.prefabs.Add(e);
            MarkModified(DB.prefabs);
            return e;
        }

        public static void ClearResourceCache()
        {
            s_IconCache.Clear();
            s_PrefabCache.Clear();
        }

        // ================================================================== 显示辅助

        public static string AssetLabel(int id)
        {
            var a = DB.GetAsset(id);
            return a != null ? $"{id} {a.name}" : $"{id} (缺失)";
        }

        public static string PrefabLabel(int prefabId)
        {
            var p = DB.GetPrefab(prefabId);
            return p != null ? $"{prefabId} {p.name}" : $"{prefabId} (未配置)";
        }

        public static string TopologyLabel(int topoId)
        {
            if (topoId <= 0) return "无";
            var t = DB.GetTopology(topoId);
            return t != null ? $"{topoId} {t.name}" : $"{topoId} (缺失)";
        }

        /// <summary>二级类型显示：“101 草地”；0 = 无</summary>
        public static string Type2Label(int type2)
        {
            if (type2 == 0) return "无";
            var n = DB.assets.Type2Name(type2);
            return string.IsNullOrEmpty(n) ? type2.ToString() : $"{type2} {n}";
        }
    }
}
