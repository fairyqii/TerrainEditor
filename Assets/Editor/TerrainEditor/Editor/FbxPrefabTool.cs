using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// Project 窗口中选中一个或多个 FBX 模型 → 右键「生成同名Prefab」：
    /// 在 FBX 所在目录生成同名 Prefab，Prefab 根节点为空物体，FBX 作为子物体（嵌套模型实例）放在里面。
    /// </summary>
    public static class FbxPrefabTool
    {
        const string MenuPath = "Assets/生成同名Prefab";
        const string LogTag = "[生成同名Prefab]";

        [MenuItem(MenuPath, true)]
        static bool Validate() => GetSelectedModels().Count > 0;

        [MenuItem(MenuPath, false, 20)]
        static void Generate()
        {
            var models = GetSelectedModels();
            if (models.Count == 0) return;

            // 已存在同名 Prefab：跳过 / 覆盖
            var existing = models.Where(p => File.Exists(TEPaths.ToFull(PrefabPath(p)))).ToList();
            bool overwrite = false;
            if (existing.Count > 0)
            {
                var list = string.Join("\n", existing.Take(10).Select(p => "  " + PrefabPath(p)));
                if (existing.Count > 10) list += $"\n  …共 {existing.Count} 个";
                int c = EditorUtility.DisplayDialogComplex("生成同名Prefab",
                    $"以下 Prefab 已存在：\n{list}\n\n覆盖会重新生成这些 Prefab，其中手动添加的内容会丢失（GUID 不变，已有引用不会断）。",
                    "跳过已存在", "取消", "覆盖");
                if (c == 1) return;
                overwrite = c == 2;
            }

            var created = new List<Object>();
            int skipped = 0, failed = 0;
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                for (int i = 0; i < models.Count; i++)
                {
                    var src = models[i];
                    var dst = PrefabPath(src);
                    if (EditorUtility.DisplayCancelableProgressBar("生成同名Prefab", dst, i / (float)models.Count)) break;
                    if (!overwrite && File.Exists(TEPaths.ToFull(dst)))
                    {
                        skipped++;
                        continue;
                    }
                    var prefab = CreatePrefab(scene, src, dst);
                    if (prefab != null) created.Add(prefab);
                    else failed++;
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                EditorSceneManager.ClosePreviewScene(scene);
            }

            if (created.Count > 0)
            {
                Selection.objects = created.ToArray();
                EditorGUIUtility.PingObject(created[created.Count - 1]);
            }
            Debug.Log($"{LogTag} 生成 {created.Count} 个" + (skipped > 0 ? $"，跳过已存在 {skipped} 个" : "") + (failed > 0 ? $"，失败 {failed} 个" : ""));
        }

        /// <summary>选中的模型文件（FBX 等由 ModelImporter 导入的文件），选中模型内部的子资源也算选中该模型</summary>
        static List<string> GetSelectedModels()
        {
            var list = new List<string>();
            foreach (var guid in Selection.assetGUIDs)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || list.Contains(path)) continue;
                if (AssetImporter.GetAtPath(path) is ModelImporter) list.Add(path);
            }
            return list;
        }

        /// <summary>同目录同名：Assets/xx/Grass_C.fbx → Assets/xx/Grass_C.prefab</summary>
        static string PrefabPath(string modelPath) => Path.ChangeExtension(modelPath, ".prefab");

        static GameObject CreatePrefab(Scene scene, string modelPath, string prefabPath)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (model == null)
            {
                Debug.LogError($"{LogTag} 无法加载模型：{modelPath}");
                return null;
            }

            // 在预览场景中搭建，不影响当前打开的场景
            var root = new GameObject(Path.GetFileNameWithoutExtension(modelPath));
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                // FBX 作为嵌套模型实例放在根节点下，保留模型自身的本地变换（导入时的轴向修正等）
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
                if (inst == null)
                {
                    Debug.LogError($"{LogTag} 无法实例化模型：{modelPath}");
                    return null;
                }
                inst.transform.SetParent(root.transform, false);

                var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath, out bool ok);
                if (!ok || prefab == null)
                {
                    Debug.LogError($"{LogTag} 保存失败：{prefabPath}");
                    return null;
                }
                return prefab;
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
