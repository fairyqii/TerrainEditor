using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainEditor.EditorTools
{
    /// <summary>场景数据的序列化/反序列化（JSON）。保存Unity场景时自动保存数据文件。</summary>
    [InitializeOnLoad]
    public static class WorldSerializer
    {
        static WorldSerializer()
        {
            EditorSceneManager.sceneSaving += OnSceneSaving;
        }

        static void OnSceneSaving(Scene scene, string path)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var map in root.GetComponentsInChildren<TopoWorldMap>(true))
                {
                    if (!map.autoSaveOnSceneSave) continue;
                    var dataPath = GetDataPath(map, path);
                    // 场景保存回调中避免立即触发资源导入
                    var json = BuildJson(map, Path.GetFileNameWithoutExtension(path));
                    WriteText(dataPath, json);
                    EditorApplication.delayCall += () => AssetDatabase.ImportAsset(dataPath);
                }
            }
        }

        public static string GetDataPath(TopoWorldMap map, string scenePath = null)
        {
            if (!string.IsNullOrEmpty(map.dataPath)) return map.dataPath;
            scenePath ??= map.gameObject.scene.path;
            var name = string.IsNullOrEmpty(scenePath) ? "Untitled" : Path.GetFileNameWithoutExtension(scenePath);
            return $"{TEPaths.SceneDataDir}/{name}.json";
        }

        public static string BuildJson(TopoWorldMap map, string sceneName)
        {
            var data = new WorldSaveData
            {
                sceneName = sceneName ?? map.gameObject.scene.name,
                saveTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                cellSize = map.cellSize,
                layerHeight = map.layerHeight,
            };
            foreach (var p in map.Objects) data.objects.Add(p.Clone());
            data.objects.Sort((a, b) =>
            {
                int c = a.layer.CompareTo(b.layer);
                if (c != 0) return c;
                c = a.z.CompareTo(b.z);
                if (c != 0) return c;
                c = a.x.CompareTo(b.x);
                return c != 0 ? c : a.slot.CompareTo(b.slot);
            });

            foreach (var root in new[] { map.terrainRoot, map.itemRoot })
            {
                if (root == null) continue;
                foreach (var inst in root.GetComponentsInChildren<TopoInstance>(true))
                {
                    var t = inst.transform;
                    data.instances.Add(new BakedInstance
                    {
                        prefabId = inst.prefabId,
                        path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(inst.gameObject) ?? "",
                        assetId = inst.assetId,
                        x = inst.cell.x,
                        layer = inst.cell.y,
                        z = inst.cell.z,
                        slot = inst.slot,
                        position = map.transform.InverseTransformPoint(t.position),
                        rotY = t.localEulerAngles.y,
                        flipX = t.localScale.x < 0,
                    });
                }
            }
            return JsonUtility.ToJson(data, true);
        }

        static void WriteText(string assetPath, string text)
        {
            var dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir)) TEPaths.EnsureDir(dir);
            File.WriteAllText(TEPaths.ToFull(assetPath), text, new UTF8Encoding(false));
        }

        public static bool Save(TopoWorldMap map, string assetPath = null)
        {
            if (map == null) return false;
            assetPath ??= GetDataPath(map);
            WriteText(assetPath, BuildJson(map, null));
            AssetDatabase.ImportAsset(assetPath);
            Debug.Log($"[拓扑世界] 已保存 {map.Count} 个物体 → {assetPath}");
            return true;
        }

        public static bool SaveAs(TopoWorldMap map)
        {
            TEPaths.EnsureDir(TEPaths.SceneDataDir);
            var path = EditorUtility.SaveFilePanelInProject("保存场景数据", map.gameObject.scene.name, "json", "选择保存位置", TEPaths.SceneDataDir);
            if (string.IsNullOrEmpty(path)) return false;
            Undo.RecordObject(map, "设置数据路径");
            map.dataPath = path;
            return Save(map, path);
        }

        public static bool HasDataFile(TopoWorldMap map) => File.Exists(TEPaths.ToFull(GetDataPath(map)));

        /// <summary>保存 Unity 场景，同时导出场景数据（json）</summary>
        public static bool SaveScene(TopoWorldMap map)
        {
            if (map == null) return false;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("保存场景", "运行中（Play 模式）无法保存场景，请先退出 Play。", "确定");
                return false;
            }
            var scene = map.gameObject.scene;
            string path = scene.path;
            if (string.IsNullOrEmpty(path))
            {
                path = EditorUtility.SaveFilePanelInProject("保存场景", "NewScene", "unity", "选择场景保存位置", "Assets/Scenes");
                if (string.IsNullOrEmpty(path)) return false;
            }
            if (!EditorSceneManager.SaveScene(scene, path)) return false;
            // 保存场景时 sceneSaving 回调会自动导出数据；关闭了自动导出时这里手动导出
            if (!map.autoSaveOnSceneSave) Save(map);
            else Debug.Log($"[拓扑世界] 场景已保存，数据 → {GetDataPath(map)}");
            return true;
        }

        /// <summary>从数据文件加载：替换全部数据并重新执行拓扑生成实例</summary>
        /// <param name="interactive">false 时不弹窗、不记录撤销、数据为空时不加载（用于场景自动初始化）</param>
        public static bool Load(TopoWorldMap map, string assetPath = null, bool interactive = true)
        {
            if (map == null) return false;
            assetPath ??= GetDataPath(map);
            var full = TEPaths.ToFull(assetPath);
            if (!File.Exists(full))
            {
                if (interactive) EditorUtility.DisplayDialog("加载失败", $"数据文件不存在：\n{assetPath}", "确定");
                return false;
            }

            WorldSaveData data;
            try
            {
                data = JsonUtility.FromJson<WorldSaveData>(File.ReadAllText(full, Encoding.UTF8));
            }
            catch (Exception e)
            {
                if (interactive) EditorUtility.DisplayDialog("加载失败", "数据解析失败：\n" + e.Message, "确定");
                else Debug.LogWarning($"[拓扑世界] 数据解析失败 {assetPath}：{e.Message}");
                return false;
            }
            if (data == null || data.objects == null) return false;
            if (!interactive && data.objects.Count == 0) return false;

            var db = TEDB.DB;
            int missing = 0;
            foreach (var p in data.objects)
            {
                var a = db.GetAsset(p.assetId);
                if (a == null) missing++;
                else p.slot = a.Slot; // 以资产表为准
            }

            if (interactive) Undo.RecordObject(map, "加载场景数据");
            map.cellSize = data.cellSize > 0 ? data.cellSize : TEDefine.DefaultCellSize;
            map.layerHeight = data.layerHeight > 0 ? data.layerHeight : TEDefine.DefaultLayerHeight;
            map.SetAll(data.objects);
            WorldBuilder.RefreshAll(map, true);

            Debug.Log($"[拓扑世界] 已加载 {data.objects.Count} 个物体 ← {assetPath}" + (missing > 0 ? $"（{missing} 个ID不在资产表中）" : ""));
            if (missing > 0 && interactive)
                EditorUtility.DisplayDialog("加载完成", $"有 {missing} 个物体的ID不在资产表中，将不会显示。", "确定");
            return true;
        }

        public static bool LoadFrom(TopoWorldMap map)
        {
            TEPaths.EnsureDir(TEPaths.SceneDataDir);
            var full = EditorUtility.OpenFilePanel("加载场景数据", TEPaths.ToFull(TEPaths.SceneDataDir), "json");
            if (string.IsNullOrEmpty(full)) return false;
            var path = TEPaths.ToAssetPath(full);
            Undo.RecordObject(map, "设置数据路径");
            map.dataPath = path;
            return Load(map, path);
        }
    }
}
