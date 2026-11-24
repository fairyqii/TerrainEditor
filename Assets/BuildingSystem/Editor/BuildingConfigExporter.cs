using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using TerrainEditor.EditorTools;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ModularBuilding.EditorTools
{
    /// <summary>
    /// 建筑资产配置表：Assets/BuildingSystem/Config/BuildingAssets.xlsx（“建筑资产”“资产类型”两个页签）。
    /// 表格修改后自动导出为 Resources/BuildingAssetConfig.json 供游戏读取。
    /// </summary>
    [InitializeOnLoad]
    public static class BuildingConfigExporter
    {
        public const string XlsxPath = "Assets/BuildingSystem/Config/BuildingAssets.xlsx";
        public const string JsonPath = "Assets/BuildingSystem/Resources/BuildingAssetConfig.json";
        public const string ScenePath = "Assets/BuildingSystem/Scenes/BuildingDemo.unity";

        static readonly string[] AssetDesc = { "ID", "资产名称", "资产类型", "占据空间m", "占据空间n", "设为默认", "样式", "颜色", "参数", "模型路径" };
        static readonly string[] AssetName = { "id", "name", "type", "sizeM", "sizeN", "isDefault", "style", "color", "param", "modelPath" };
        static readonly string[] AssetType = { "int", "string", "enum", "float", "float", "int", "int", "string", "float", "string" };
        static readonly float[] AssetWidth = { 10, 14, 10, 11, 11, 9, 7, 10, 8, 30 };

        static readonly string[] TypeDesc = { "类型ID", "类型名称", "枚举名", "可删除", "拉伸方式(0无/1水平C+M/2竖直)", "扣洞", "参数说明" };
        static readonly string[] TypeName = { "id", "name", "key", "deletable", "stretch", "cutHole", "paramDesc" };
        static readonly string[] TypeType = { "int", "string", "string", "int", "int", "int", "string" };
        static readonly float[] TypeWidth = { 8, 10, 12, 8, 26, 6, 44 };

        static string Full(string assetPath) => Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath);

        static BuildingConfigExporter()
        {
            EditorApplication.delayCall += EnsureFiles;
        }

        /// <summary>配置表不存在时生成默认表；json 不存在或比表旧时重新导出</summary>
        static void EnsureFiles()
        {
            if (!File.Exists(Full(XlsxPath)))
            {
                WriteDefaultXlsx();
                AssetDatabase.ImportAsset(XlsxPath);
                Debug.Log($"[建筑] 已生成默认配置表 {XlsxPath}");
            }
            AddMissingDefaultRows();
            var json = Full(JsonPath);
            if (!File.Exists(json) || File.GetLastWriteTimeUtc(json) < File.GetLastWriteTimeUtc(Full(XlsxPath)))
                Export(false);
        }

        /// <summary>
        /// 版本升级时新增的默认资产（如广告牌）补进已有的配置表：只补表中没有的 ID，已有数据不动；
        /// 每个版本只补一次（之后策划删掉也不会再加回来）。
        /// </summary>
        static void AddMissingDefaultRows()
        {
            const int version = 1; // 1：广告牌 900004~900007
            string key = "BuildingConfig.DefaultRowsVersion." + Application.dataPath;
            if (EditorPrefs.GetInt(key, 0) >= version) return;
            try
            {
                var book = XlsxUtil.Read(Full(XlsxPath));
                if (!book.TryGetValue(BuildingConfig.SheetAssets, out var rows) || rows.Count < 3) return;
                var cols = Columns(rows[1]);
                var ids = new HashSet<int>();
                for (int r = 3; r < rows.Count; r++)
                    if (int.TryParse(Cell(rows[r], cols, "id"), out int id)) ids.Add(id);

                var added = new List<string>();
                foreach (var a in BuildingConfig.DefaultData().assets)
                {
                    if (a.Type != BuildingAssetType.Decoration || a.style != 3 || ids.Contains(a.id)) continue;
                    var values = new Dictionary<string, string>
                    {
                        ["id"] = a.id.ToString(), ["name"] = a.name, ["type"] = a.type.ToString(), ["sizeM"] = F(a.sizeM), ["sizeN"] = F(a.sizeN),
                        ["isDefault"] = a.isDefault.ToString(), ["style"] = a.style.ToString(), ["color"] = a.color, ["param"] = F(a.param), ["modelPath"] = a.modelPath ?? "",
                    };
                    int width = rows[1].Count;
                    var line = new List<string>(new string[width]);
                    for (int c = 0; c < width; c++) line[c] = "";
                    foreach (var kv in values)
                        if (cols.TryGetValue(kv.Key, out int c)) line[c] = kv.Value;
                    rows.Add(line);
                    added.Add($"{a.id} {a.name}");
                }
                if (added.Count > 0)
                {
                    XlsxUtil.Write(Full(XlsxPath), new[] { new XlsxUtil.SheetData { name = BuildingConfig.SheetAssets, rows = rows, widths = AssetWidth } });
                    AssetDatabase.ImportAsset(XlsxPath);
                    Debug.Log($"[建筑] 配置表已补充新增的默认资产：{string.Join("、", added)}");
                }
                EditorPrefs.SetInt(key, version);
            }
            catch (IOException e)
            {
                // 表格被 Excel/WPS 打开：下次启动再补
                Debug.LogWarning($"[建筑] 补充默认资产失败（配置表可能被打开）：{e.Message}");
            }
        }

        // ------------------------------------------------------------------ 菜单

        [MenuItem("Tools/建筑系统/打开演示场景", priority = 1)]
        public static void OpenDemoScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (File.Exists(Full(ScenePath)))
            {
                EditorSceneManager.OpenScene(ScenePath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(Full(ScenePath)));
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            new GameObject("BuildingDemo").AddComponent<BuildingDemoApp>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log($"[建筑] 已创建演示场景 {ScenePath}，点击 Play 运行");
        }

        [MenuItem("Tools/建筑系统/导出建筑配置", priority = 20)]
        public static void ExportMenu() => Export(true);

        [MenuItem("Tools/建筑系统/打开配置表", priority = 21)]
        public static void OpenXlsx()
        {
            EnsureFiles();
            EditorUtility.OpenWithDefaultApp(Full(XlsxPath));
        }

        [MenuItem("Tools/建筑系统/重置为默认配置表", priority = 40)]
        static void ResetXlsx()
        {
            if (!EditorUtility.DisplayDialog("重置建筑配置表", $"用默认数据覆盖 {XlsxPath} 中的两个页签？", "覆盖", "取消")) return;
            WriteDefaultXlsx();
            AssetDatabase.ImportAsset(XlsxPath);
            Export(true);
        }

        // ------------------------------------------------------------------ 生成默认表

        static List<List<string>> Header(string[] d, string[] n, string[] t) =>
            new List<List<string>> { new List<string>(d), new List<string>(n), new List<string>(t) };

        static string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        public static void WriteDefaultXlsx()
        {
            var data = BuildingConfig.DefaultData();
            var assets = Header(AssetDesc, AssetName, AssetType);
            foreach (var a in data.assets)
                assets.Add(new List<string>
                {
                    a.id.ToString(), a.name, a.type.ToString(), F(a.sizeM), F(a.sizeN), a.isDefault.ToString(),
                    a.style.ToString(), a.color, F(a.param), a.modelPath ?? "",
                });
            var types = Header(TypeDesc, TypeName, TypeType);
            foreach (var t in data.types)
                types.Add(new List<string>
                {
                    t.id.ToString(), t.name, t.key, t.deletable.ToString(), t.stretch.ToString(), t.cutHole.ToString(), t.paramDesc,
                });
            Directory.CreateDirectory(Path.GetDirectoryName(Full(XlsxPath)));
            XlsxUtil.Write(Full(XlsxPath), new[]
            {
                new XlsxUtil.SheetData { name = BuildingConfig.SheetAssets, rows = assets, widths = AssetWidth },
                new XlsxUtil.SheetData { name = BuildingConfig.SheetTypes, rows = types, widths = TypeWidth },
            });
        }

        // ------------------------------------------------------------------ 导出

        public static bool Export(bool interactive)
        {
            var errors = new List<string>();
            BuildingConfigData data;
            try
            {
                data = Parse(XlsxUtil.Read(Full(XlsxPath)), errors);
            }
            catch (IOException e)
            {
                if (interactive) EditorUtility.DisplayDialog("导出建筑配置", $"读取失败（表格可能正被 Excel 打开）：\n{e.Message}", "确定");
                else Debug.LogWarning("[建筑] 读取配置表失败：" + e.Message);
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Full(JsonPath)));
            File.WriteAllText(Full(JsonPath), JsonUtility.ToJson(data, true), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(JsonPath);

            string msg = $"[建筑] 已导出 {data.assets.Count} 个资产、{data.types.Count} 个类型 → {JsonPath}";
            if (errors.Count > 0)
            {
                Debug.LogWarning(msg + "\n配置表问题：\n" + string.Join("\n", errors));
                if (interactive) EditorUtility.DisplayDialog("导出建筑配置", $"已导出，但有 {errors.Count} 个问题：\n\n" + string.Join("\n", errors.GetRange(0, Mathf.Min(12, errors.Count))), "确定");
            }
            else
            {
                Debug.Log(msg);
                if (interactive) EditorUtility.DisplayDialog("导出建筑配置", msg.Replace("[建筑] ", ""), "确定");
            }
            return true;
        }

        static Dictionary<string, int> Columns(List<string> nameRow)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; nameRow != null && i < nameRow.Count; i++)
            {
                var n = nameRow[i].Trim();
                if (n.Length > 0 && !d.ContainsKey(n)) d[n] = i;
            }
            return d;
        }

        static string Cell(List<string> line, Dictionary<string, int> cols, string name) =>
            cols.TryGetValue(name, out int c) && c < line.Count ? line[c].Trim() : "";

        static int I(string s, int def = 0) =>
            int.TryParse(s, out int v) ? v : float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? Mathf.RoundToInt(f) : def;

        static float Fl(string s, float def = 0) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : def;

        public static BuildingConfigData Parse(Dictionary<string, List<List<string>>> book, List<string> errors)
        {
            var data = new BuildingConfigData();
            var def = BuildingConfig.DefaultData();

            // 资产类型页签
            if (book.TryGetValue(BuildingConfig.SheetTypes, out var ts) && ts.Count >= 3)
            {
                var cols = Columns(ts[1]);
                for (int r = 3; r < ts.Count; r++)
                {
                    var l = ts[r];
                    if (l.TrueForAll(string.IsNullOrWhiteSpace)) continue;
                    data.types.Add(new BuildingAssetTypeRow
                    {
                        id = I(Cell(l, cols, "id")), name = Cell(l, cols, "name"), key = Cell(l, cols, "key"),
                        deletable = I(Cell(l, cols, "deletable")), stretch = I(Cell(l, cols, "stretch")),
                        cutHole = I(Cell(l, cols, "cutHole")), paramDesc = Cell(l, cols, "paramDesc"),
                    });
                }
            }
            else
            {
                errors.Add($"缺少“{BuildingConfig.SheetTypes}”页签，使用默认类型");
                data.types = def.types;
            }
            foreach (BuildingAssetType t in Enum.GetValues(typeof(BuildingAssetType)))
                if (t != BuildingAssetType.None && !data.types.Exists(x => x.id == (int)t))
                    errors.Add($"资产类型页签缺少 {(int)t} {t}");

            // 建筑资产页签
            if (!book.TryGetValue(BuildingConfig.SheetAssets, out var rows) || rows.Count < 3)
            {
                errors.Add($"缺少“{BuildingConfig.SheetAssets}”页签");
                return data;
            }
            var ac = Columns(rows[1]);
            var ids = new HashSet<int>();
            for (int r = 3; r < rows.Count; r++)
            {
                var l = rows[r];
                if (l.TrueForAll(string.IsNullOrWhiteSpace)) continue;
                var idText = Cell(l, ac, "id");
                if (!int.TryParse(idText, out int id))
                {
                    errors.Add($"第{r + 1}行 ID 不是整数：'{idText}'");
                    continue;
                }
                // 资产类型：填类型ID，也可以直接填类型名称（如“门”）
                var typeText = Cell(l, ac, "type");
                int type = I(typeText, -1);
                if (type < 0)
                {
                    var tr = data.types.Find(x => x.name == typeText || string.Equals(x.key, typeText, StringComparison.OrdinalIgnoreCase));
                    type = tr?.id ?? 0;
                }
                var a = new BuildingAssetRow
                {
                    id = id, name = Cell(l, ac, "name"), type = type,
                    sizeM = Fl(Cell(l, ac, "sizeM"), 1), sizeN = Fl(Cell(l, ac, "sizeN"), 1),
                    isDefault = I(Cell(l, ac, "isDefault")), style = I(Cell(l, ac, "style")),
                    color = string.IsNullOrEmpty(Cell(l, ac, "color")) ? "#FFFFFF" : Cell(l, ac, "color"),
                    param = Fl(Cell(l, ac, "param")), modelPath = Cell(l, ac, "modelPath"),
                };
                if (!ids.Add(id)) errors.Add($"ID {id} 重复");
                if (!Enum.IsDefined(typeof(BuildingAssetType), type) || type == 0) errors.Add($"{id} {a.name}：资产类型 '{typeText}' 无效");
                if (a.sizeM <= 0 || a.sizeN <= 0) errors.Add($"{id} {a.name}：占据空间必须大于 0");
                if (!ColorUtility.TryParseHtmlString(a.color, out _)) errors.Add($"{id} {a.name}：颜色 '{a.color}' 无效（例：#FFAA00）");
                data.assets.Add(a);
            }

            foreach (BuildingAssetType t in Enum.GetValues(typeof(BuildingAssetType)))
            {
                if (t == BuildingAssetType.None) continue;
                var list = data.assets.FindAll(x => x.type == (int)t);
                if (list.Count == 0) errors.Add($"没有任何“{t}”类型的资产");
                else if (list.FindAll(x => x.isDefault == 1).Count > 1) errors.Add($"“{t}”类型有多个默认资产，使用第一个");
            }
            return data;
        }
    }

    /// <summary>配置表在外部保存后自动重新导出</summary>
    class BuildingConfigWatcher : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (var p in imported)
            {
                if (p != BuildingConfigExporter.XlsxPath) continue;
                EditorApplication.delayCall += () => BuildingConfigExporter.Export(false);
                return;
            }
        }
    }
}
