using System.IO;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>根据模型渲染生成资产图标 PNG（保存在 工具目录/Icons/{ID}.png）</summary>
    public static class IconGenerator
    {
        public const int Size = 128;

        /// <summary>找到用于生成图标的模型：模型路径 → 拓扑第一条规则的第一个输出Prefab</summary>
        public static GameObject FindSourcePrefab(AssetRow row)
        {
            var go = TEDB.LoadPrefab(row.modelPath);
            if (go != null) return go;
            var topo = TEDB.DB.GetTopology(row.topologyId);
            if (topo == null) return null;
            for (int i = 0; i < topo.rules.Count; i++)
            {
                if (topo.HasChildren(i)) continue; // 有子规则的规则不输出
                foreach (var e in topo.rules[i].forward.entries)
                {
                    go = TEDB.LoadPrefab(e.prefabId);
                    if (go != null) return go;
                }
            }
            return null;
        }

        /// <summary>生成图标并写入 row.icon，返回是否成功</summary>
        public static bool Generate(AssetRow row)
        {
            var prefab = FindSourcePrefab(row);
            if (prefab == null) return false;
            var tex = Render(prefab, Size);
            if (tex == null) return false;

            TEPaths.EnsureDir(TEPaths.IconDir);
            var path = $"{TEPaths.IconDir}/{row.id}.png";
            File.WriteAllBytes(TEPaths.ToFull(path), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            if (AssetImporter.GetAtPath(path) is TextureImporter imp)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = false;
                imp.SaveAndReimport();
            }
            row.icon = path;
            TEDB.ClearResourceCache();
            return true;
        }

        public static Texture2D Render(GameObject prefab, int size)
        {
            var pru = new PreviewRenderUtility();
            try
            {
                var go = pru.InstantiatePrefabInScene(prefab);
                var bounds = new Bounds(go.transform.position, Vector3.zero);
                bool has = false;
                foreach (var r in go.GetComponentsInChildren<Renderer>())
                {
                    if (!has) { bounds = r.bounds; has = true; }
                    else bounds.Encapsulate(r.bounds);
                }
                if (!has) bounds = new Bounds(go.transform.position, Vector3.one);

                float radius = Mathf.Max(0.01f, bounds.extents.magnitude);
                var cam = pru.camera;
                cam.fieldOfView = 30f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.2f, 0.22f, 0.25f, 1f);
                var rot = Quaternion.Euler(35f, -135f, 0f);
                float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.05f;
                cam.transform.rotation = rot;
                cam.transform.position = bounds.center - rot * Vector3.forward * dist;
                cam.nearClipPlane = Mathf.Max(0.01f, dist - radius * 2f);
                cam.farClipPlane = dist + radius * 2f;

                pru.lights[0].intensity = 1.2f;
                pru.lights[0].transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                pru.lights[1].intensity = 0.7f;
                pru.lights[1].transform.rotation = Quaternion.Euler(-20f, 150f, 0f);
                pru.ambientColor = new Color(0.35f, 0.35f, 0.38f);

                pru.BeginStaticPreview(new Rect(0, 0, size, size));
                pru.Render(true);
                return pru.EndStaticPreview();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[拓扑编辑器] 生成图标失败：" + e.Message);
                return null;
            }
            finally
            {
                pru.Cleanup();
            }
        }
    }
}
