using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CaptureTools
{
    public enum CaptureView { Front = 0, Top = 1, Oblique = 2 }

    /// <summary>
    /// 拍屏：用正交相机在独立的预览场景中拍摄选中物体（只拍物体本身，不影响当前场景），白天光照，输出 PNG。
    /// 右键菜单：Hierarchy（场景物体）与 Project（Prefab / 模型）中的「拍屏」。
    /// </summary>
    public static class CaptureTool
    {
        const string Tag = "[拍屏]";

        public static string ViewName(CaptureView v) => v == CaptureView.Front ? "正面" : v == CaptureView.Top ? "顶视" : "斜视";

        // ================================================================== 清理旧版本残留

        /// <summary>
        /// 旧版拍屏用 ObjectFactory.CreateGameObject(预览场景, HideAndDontSave) 创建的父物体/灯光/相机实际不在预览场景中，
        /// 关闭预览场景后残留在编辑器里：Hierarchy 中看不到、选不中、删不掉，但仍会被渲染（父物体下挂着被拍的模型）。
        /// 这里按名称 + 组件 + 隐藏标记精确匹配这些残留物体并删除。
        /// </summary>
        [MenuItem("Tools/拍屏/清理残留物体", priority = 20)]
        static void CleanupMenu()
        {
            int n = CleanupLeaked();
            EditorUtility.DisplayDialog("清理残留物体", n > 0 ? $"已删除 {n} 个旧版拍屏残留的隐藏物体。" : "没有发现残留物体。", "确定");
        }

        public static int CleanupLeaked()
        {
            var leaked = new List<GameObject>();
            foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
            {
                if (go == null || EditorUtility.IsPersistent(go) || go.transform.parent != null) continue;
                if ((go.hideFlags & HideFlags.HideInHierarchy) == 0) continue;
                // 正在进行中的拍摄（物体在预览场景里）不动
                if (go.scene.IsValid() && EditorSceneManager.IsPreviewScene(go.scene)) continue;
                bool match = go.name == "CaptureRoot"
                             || go.name == "CaptureCamera" && go.TryGetComponent<Camera>(out _)
                             || (go.name == "Sun" || go.name == "Sky") && go.TryGetComponent<Light>(out var l) && l.type == LightType.Directional;
                if (match) leaked.Add(go);
            }
            foreach (var go in leaked) UnityEngine.Object.DestroyImmediate(go);
            if (leaked.Count > 0)
            {
                Debug.Log($"{Tag} 已清理旧版拍屏残留的隐藏物体 {leaked.Count} 个");
                SceneView.RepaintAll();
            }
            return leaked.Count;
        }

        [InitializeOnLoadMethod]
        static void AutoCleanup()
        {
            EditorApplication.delayCall += () =>
            {
                if (!EditorApplication.isPlayingOrWillChangePlaymode) CleanupLeaked();
            };
        }

        // ================================================================== 菜单：Hierarchy（场景物体）

        [MenuItem("GameObject/拍屏/正面", false, 0)] static void SceneFront() => CaptureSceneSelection(CaptureView.Front);
        [MenuItem("GameObject/拍屏/顶视图", false, 1)] static void SceneTop() => CaptureSceneSelection(CaptureView.Top);
        [MenuItem("GameObject/拍屏/斜视图", false, 2)] static void SceneOblique() => CaptureSceneSelection(CaptureView.Oblique);
        [MenuItem("GameObject/拍屏/设置…", false, 13)] static void SceneSettings() => CaptureWindow.Open();

        [MenuItem("GameObject/拍屏/正面", true)]
        [MenuItem("GameObject/拍屏/顶视图", true)]
        [MenuItem("GameObject/拍屏/斜视图", true)]
        static bool ValidateScene() => SceneSelection().Count > 0;

        // ================================================================== 菜单：Project（Prefab / 模型）

        [MenuItem("Assets/拍屏/正面", false, 1100)] static void AssetFront() => CaptureAssetSelection(CaptureView.Front);
        [MenuItem("Assets/拍屏/顶视图", false, 1101)] static void AssetTop() => CaptureAssetSelection(CaptureView.Top);
        [MenuItem("Assets/拍屏/斜视图", false, 1102)] static void AssetOblique() => CaptureAssetSelection(CaptureView.Oblique);
        [MenuItem("Assets/拍屏/设置…", false, 1113)] static void AssetSettings() => CaptureWindow.Open();

        [MenuItem("Assets/拍屏/正面", true)]
        [MenuItem("Assets/拍屏/顶视图", true)]
        [MenuItem("Assets/拍屏/斜视图", true)]
        static bool ValidateAssets() => AssetSelection().Count > 0;

        // ================================================================== 选择

        /// <summary>场景中选中的物体（父子都选中时只取父物体，避免重复）</summary>
        public static List<GameObject> SceneSelection() =>
            Selection.GetTransforms(SelectionMode.TopLevel | SelectionMode.ExcludePrefab)
                .Where(t => t != null && !EditorUtility.IsPersistent(t))
                .Select(t => t.gameObject).ToList();

        /// <summary>Project 中选中的 Prefab / 模型</summary>
        public static List<GameObject> AssetSelection() =>
            Selection.GetFiltered<GameObject>(SelectionMode.Assets).Where(AssetDatabase.Contains).ToList();

        public static void CaptureSceneSelection(CaptureView view) => Capture(SceneSelection(), false, view);
        public static void CaptureAssetSelection(CaptureView view) => Capture(AssetSelection(), true, view);

        // ================================================================== 路径

        static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName.Replace('\\', '/');

        public static bool IsAssetPath(string p) => p == "Assets" || p.StartsWith("Assets/");

        /// <summary>Assets 相对路径 → 完整路径（已经是完整路径则原样返回）</summary>
        public static string ToFull(string p) => IsAssetPath(p) ? ProjectRoot + "/" + p : p;

        /// <summary>完整路径在 Assets 内时转为 Assets 相对路径</summary>
        public static string ToAssetPathIfInside(string full)
        {
            full = full.Replace('\\', '/').TrimEnd('/');
            var root = ProjectRoot + "/";
            if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                var rel = full.Substring(root.Length);
                if (IsAssetPath(rel)) return rel;
            }
            return full;
        }

        /// <summary>创建输出文件夹；在 Assets 内时用 AssetDatabase 逐级创建（生成 .meta）</summary>
        static void EnsureFolder(string dir)
        {
            if (!IsAssetPath(dir))
            {
                Directory.CreateDirectory(dir);
                return;
            }
            var parts = dir.Split('/');
            var cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                var next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }

        /// <summary>定位文件 / 文件夹：在 Assets 内则在 Project 窗口中高亮，否则在资源管理器中打开</summary>
        public static void Locate(string path)
        {
            if (IsAssetPath(path))
            {
                var obj = AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path);
                if (obj != null)
                {
                    EditorGUIUtility.PingObject(obj);
                    return;
                }
            }
            EditorUtility.RevealInFinder(ToFull(path));
        }

        // ================================================================== 命名

        /// <summary>
        /// 图标名称：Prefab 资源用资源名；场景中的 Prefab 实例用其 Prefab 资源名（不受场景中改名、(1) 后缀影响）；
        /// 普通物体用物体名。
        /// </summary>
        public static string BaseName(GameObject go, bool isAsset)
        {
            if (!isAsset && PrefabUtility.IsAnyPrefabInstanceRoot(go))
            {
                var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if (!string.IsNullOrEmpty(path)) return Path.GetFileNameWithoutExtension(path);
            }
            return go.name;
        }

        /// <summary>命名规范：Icon_Prefab名.png</summary>
        public static string FileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return $"Icon_{name}.png";
        }

        // ================================================================== 拍摄

        public static void Capture(List<GameObject> sources, bool areAssets, CaptureView view)
        {
            if (sources.Count == 0) return;
            var s = CaptureSettings.Load();
            var groups = s.combine ? new List<List<GameObject>> { sources } : sources.Select(g => new List<GameObject> { g }).ToList();
            string dir = s.OutDir;
            EnsureFolder(dir);

            var saved = new List<string>();
            var created = new HashSet<string>();
            var warnings = new List<string>();
            var results = new List<Texture2D>();
            try
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    var g = groups[i];
                    string name = BaseName(g[0], areAssets) + (g.Count > 1 ? $"等{g.Count}个" : "");
                    if (EditorUtility.DisplayCancelableProgressBar("拍屏", name, i / (float)groups.Count)) break;
                    foreach (var (_, tex, err) in RenderGroup(g, areAssets, new[] { view }, s))
                    {
                        if (tex == null)
                        {
                            warnings.Add($"{name}：{err}");
                            continue;
                        }
                        var path = dir + "/" + FileName(name);
                        if (saved.Contains(path)) warnings.Add($"{Path.GetFileName(path)} 重名，被同一批拍摄中的另一个物体覆盖");
                        var full = ToFull(path);
                        if (!File.Exists(full)) created.Add(path);
                        File.WriteAllBytes(full, tex.EncodeToPNG());
                        saved.Remove(path);
                        saved.Add(path);
                        results.Add(tex);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (IsAssetPath(dir)) ImportIcons(saved, created);
            foreach (var w in warnings) Debug.LogWarning($"{Tag} {w}");
            CaptureWindow.SetResults(results, saved);
            if (saved.Count == 0) return;
            Debug.Log($"{Tag} 已保存 {saved.Count} 张（{ViewName(view)}）→ {dir}\n" + string.Join("\n", saved.Select(Path.GetFileName)));
            if (s.openFolder) Locate(saved[saved.Count - 1]);
        }

        /// <summary>导入到工程；新生成的图标设为 UI 用的 Sprite（已有图标保留原有导入设置，覆盖后 GUID 不变，引用不会断）</summary>
        static void ImportIcons(List<string> paths, HashSet<string> created)
        {
            foreach (var p in paths)
            {
                AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
                if (!created.Contains(p) || !(AssetImporter.GetAtPath(p) is TextureImporter ti)) continue;
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.SaveAndReimport();
            }
        }

        // ------------------------------------------------------------------ 渲染

        /// <summary>“正面”朝向对应的水平角：相机正面看向的方向 = Euler(0, yaw, 0) * Vector3.forward</summary>
        static float FrontYaw(CaptureSettings s)
        {
            switch (s.frontFace)
            {
                case FrontFace.PosZ: return 180f;
                case FrontFace.NegX: return 90f;
                case FrontFace.PosX: return -90f;
                default: return 0f; // 看到物体 -Z 一面
            }
        }

        public static Quaternion ViewRotation(CaptureView v, CaptureSettings s)
        {
            float yaw = FrontYaw(s);
            switch (v)
            {
                case CaptureView.Top: return Quaternion.Euler(90f, yaw, 0);  // 正面在画面下方
                case CaptureView.Oblique:
                    return Quaternion.Euler(s.obliquePitch, yaw + (s.obliqueFromRight ? -s.obliqueYaw : s.obliqueYaw), 0);
                default: return Quaternion.Euler(0, yaw, 0);
            }
        }

        static IEnumerable<(CaptureView, Texture2D, string)> RenderGroup(List<GameObject> sources, bool areAssets, IList<CaptureView> views, CaptureSettings s)
        {
            var list = new List<(CaptureView, Texture2D, string)>();
            var scene = EditorSceneManager.NewPreviewScene();
            float oldShadowDistance = ShadowDistance;
            bool lightingOverridden = false;
            try
            {
                // 复制物体到预览场景。
                // 注意：不能用 Instantiate(src, pos, rot, 预览场景中的父物体)，那样复制体不属于任何场景，相机拍不到；
                // 必须先复制再 MoveGameObjectToScene（实测不会把当前场景标记为已修改）。
                var clones = new List<GameObject>();
                foreach (var src in sources)
                {
                    if (src == null) continue;
                    GameObject clone;
                    if (areAssets)
                    {
                        clone = (GameObject)PrefabUtility.InstantiatePrefab(src, scene);
                        if (clone == null) continue;
                    }
                    else
                    {
                        var t = src.transform;
                        clone = UnityEngine.Object.Instantiate(src, t.position, t.rotation);
                        SceneManager.MoveGameObjectToScene(clone, scene);
                        clone.transform.localScale = t.lossyScale;
                        clone.SetActive(src.activeInHierarchy);
                    }
                    clones.Add(clone);
                    // 统一使用拍屏的白天光照：关闭物体自带的灯光和相机
                    foreach (var l in clone.GetComponentsInChildren<Light>(true)) l.enabled = false;
                    foreach (var c in clone.GetComponentsInChildren<Camera>(true)) c.enabled = false;
                }

                // 相机与灯光
                var cam = CreateInScene(scene, "CaptureCamera", typeof(Camera)).GetComponent<Camera>();
                cam.enabled = false;
                cam.scene = scene;
                cam.orthographic = true;
                cam.allowHDR = false;
                cam.allowMSAA = true;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = s.BackgroundColor;
                float yaw = FrontYaw(s);
                var sun = AddLight(scene, "Sun", new Color(1f, 0.96f, 0.88f), 0.95f, Quaternion.Euler(50f, yaw - 30f, 0));
                sun.shadows = s.shadows ? LightShadows.Soft : LightShadows.None;
                sun.shadowStrength = 0.6f;
                AddLight(scene, "Sky", new Color(0.72f, 0.82f, 1f), 0.25f, Quaternion.Euler(25f, yaw + 150f, 0));

                lightingOverridden = Unsupported.SetOverrideLightingSettings(scene);
                if (lightingOverridden)
                {
                    var ambient = new Color(0.36f, 0.38f, 0.42f);
                    RenderSettings.ambientMode = AmbientMode.Flat;
                    RenderSettings.ambientLight = ambient;
                    // URP 的环境光直接取自环境探针（球谐），预览场景中不会按 ambientLight 自动更新，这里同时设置
                    var sh = new SphericalHarmonicsL2();
                    sh.AddAmbientLight(QualitySettings.activeColorSpace == ColorSpace.Linear ? ambient.linear : ambient);
                    RenderSettings.ambientProbe = sh;
                    RenderSettings.fog = false;
                }

                var pts = BoundsPoints(clones);
                if (pts.Count == 0)
                {
                    foreach (var v in views) list.Add((v, null, "没有可见的模型（Renderer）"));
                    return list;
                }
                foreach (var v in views) list.Add((v, RenderView(cam, pts, v, s), null));
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                foreach (var v in views)
                    if (!list.Exists(x => x.Item1 == v)) list.Add((v, null, e.Message));
            }
            finally
            {
                if (lightingOverridden) Unsupported.RestoreOverrideLightingSettings();
                ShadowDistance = oldShadowDistance;
                EditorSceneManager.ClosePreviewScene(scene);
            }
            return list;
        }

        /// <summary>
        /// 阴影距离：内置管线在 QualitySettings 中；URP 在管线资源上（QualitySettings.shadowDistance 不生效）。
        /// 用反射访问管线资源的 shadowDistance，拍屏工具不依赖 URP 程序集。
        /// </summary>
        static float ShadowDistance
        {
            get
            {
                var p = PipelineShadowDistance(out var rp);
                return p != null ? (float)p.GetValue(rp) : QualitySettings.shadowDistance;
            }
            set
            {
                var p = PipelineShadowDistance(out var rp);
                if (p != null) p.SetValue(rp, value);
                else QualitySettings.shadowDistance = value;
            }
        }

        static PropertyInfo PipelineShadowDistance(out RenderPipelineAsset rp)
        {
            rp = GraphicsSettings.currentRenderPipeline;
            if (rp == null) return null;
            var p = rp.GetType().GetProperty("shadowDistance", BindingFlags.Public | BindingFlags.Instance);
            return p != null && p.PropertyType == typeof(float) && p.CanRead && p.CanWrite ? p : null;
        }

        /// <summary>
        /// 在预览场景中创建物体：与 Unity 自带预览（PreviewRenderUtility）相同，先创建再移入预览场景。
        /// 直接用 ObjectFactory.CreateGameObject(scene, ...) 创建的灯光实测不会照亮物体。
        /// </summary>
        static GameObject CreateInScene(Scene scene, string name, params Type[] types)
        {
            var go = EditorUtility.CreateGameObjectWithHideFlags(name, HideFlags.HideAndDontSave, types);
            SceneManager.MoveGameObjectToScene(go, scene);
            return go;
        }

        static Light AddLight(Scene scene, string name, Color color, float intensity, Quaternion rot)
        {
            var l = CreateInScene(scene, name, typeof(Light)).GetComponent<Light>();
            l.type = LightType.Directional;
            l.color = color;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.transform.rotation = rot;
            return l;
        }

        /// <summary>用于取景的点：网格包围盒按物体自身旋转变换后的 8 个角（比世界轴对齐包围盒贴合）</summary>
        static List<Vector3> BoundsPoints(List<GameObject> roots)
        {
            var pts = new List<Vector3>();
            void Box(Bounds b, Matrix4x4 m)
            {
                var c = b.center;
                var e = b.extents;
                for (int i = 0; i < 8; i++)
                    pts.Add(m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z)));
            }
            foreach (var r in roots.SelectMany(g => g.GetComponentsInChildren<Renderer>()))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh != null)
                    Box(mf.sharedMesh.bounds, r.transform.localToWorldMatrix);
                else
                    Box(r.bounds, Matrix4x4.identity);
            }
            return pts;
        }

        static Texture2D RenderView(Camera cam, List<Vector3> pts, CaptureView view, CaptureSettings s)
        {
            // 在相机坐标系中求包围范围
            var rot = ViewRotation(view, s);
            var inv = Quaternion.Inverse(rot);
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            foreach (var p in pts)
            {
                var q = inv * p;
                min = Vector3.Min(min, q);
                max = Vector3.Max(max, q);
            }
            var size = max - min;
            float margin = s.padding * Mathf.Max(size.x, size.y, 0.01f);
            float w = size.x + 2 * margin, h = size.y + 2 * margin;

            // 图片尺寸：长边固定，按物体比例（或正方形）
            float aspect = s.square ? 1f : Mathf.Clamp(w / Mathf.Max(h, 1e-4f), 0.2f, 5f);
            int pw, ph;
            if (aspect >= 1) { pw = s.longSide; ph = Mathf.Max(16, Mathf.RoundToInt(s.longSide / aspect)); }
            else { ph = s.longSide; pw = Mathf.Max(16, Mathf.RoundToInt(s.longSide * aspect)); }

            float depth = Mathf.Max(size.z, 0.01f);
            float dist = Mathf.Max(1f, depth * 0.1f);
            var center = (min + max) * 0.5f;
            cam.transform.rotation = rot;
            cam.transform.position = rot * new Vector3(center.x, center.y, min.z - dist);
            cam.orthographicSize = Mathf.Max(h * 0.5f, w * 0.5f / aspect);
            cam.nearClipPlane = dist * 0.5f;
            cam.farClipPlane = dist * 2 + depth;
            cam.aspect = pw / (float)ph;
            // 大物体也要有阴影：临时放大阴影距离（拍完恢复）
            ShadowDistance = Mathf.Max(ShadowDistance, cam.farClipPlane + 10f);

            var desc = new RenderTextureDescriptor(pw, ph, RenderTextureFormat.ARGB32, 24) { msaaSamples = 8, sRGB = true };
            var rt = RenderTexture.GetTemporary(desc);
            var resolved = RenderTexture.GetTemporary(pw, ph, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                cam.Render();
                Graphics.Blit(rt, resolved); // 解析多重采样（抗锯齿）
                RenderTexture.active = resolved;
                var tex = new Texture2D(pw, ph, TextureFormat.RGBA32, false, false) { name = ViewName(view) };
                tex.ReadPixels(new Rect(0, 0, pw, ph), 0, 0);
                if (s.background == CaptureBackground.Transparent) Unpremultiply(tex);
                tex.Apply(false);
                return tex;
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                RenderTexture.ReleaseTemporary(resolved);
            }
        }

        /// <summary>透明背景下抗锯齿边缘是与黑色混合的结果，去除预乘避免出现黑边</summary>
        static void Unpremultiply(Texture2D tex)
        {
            var px = tex.GetPixels32();
            for (int i = 0; i < px.Length; i++)
            {
                var c = px[i];
                if (c.a == 0 || c.a == 255) continue;
                float k = 255f / c.a;
                px[i] = new Color32((byte)Mathf.Min(255, c.r * k), (byte)Mathf.Min(255, c.g * k), (byte)Mathf.Min(255, c.b * k), c.a);
            }
            tex.SetPixels32(px);
        }
    }
}
