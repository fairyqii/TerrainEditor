using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEditor.Rendering.Universal;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace URPSetup
{
    /// <summary>
    /// 内置渲染管线 → URP 迁移。装好 URP 包后（还没有管线资源时）自动执行一次，也可以从 Tools → 渲染管线 重新执行（可重复执行）：
    /// 1. 创建 URP 管线资源 Assets/Settings/URP-Asset（+ URP-Renderer），阴影 / 抗锯齿 / 光源数按当前画质等级设置，并设为默认渲染管线
    /// 2. 工程中使用 Standard 等内置着色器的材质 → URP Lit
    /// 3. 重新导入内嵌材质仍是内置着色器的模型（URP 会把模型内嵌材质生成为 URP Lit）
    /// 4. Prefab / 场景里引用的 Unity 内置默认材质（Default-Material 等，URP 下显示为洋红色）→ URP 对应材质
    /// </summary>
    static class URPMigration
    {
        const string Title = "切换到 URP";
        const string Tag = "[URP]";
        const string SettingsDir = "Assets/Settings";
        const string AssetPath = SettingsDir + "/URP-Asset.asset";
        const string RendererPath = SettingsDir + "/URP-Renderer.asset";
        const string BuiltinExtraPath = "Resources/unity_builtin_extra";
        const string BuiltinExtraGuid = "0000000000000000f000000000000000";
        const string UrpMaterialDir = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/";

        /// <summary>Unity 内置的只读默认材质 → URP 包中对应的材质（与 URP 自带的 Readonly Material Converter 一致）</summary>
        static readonly Dictionary<string, string> s_ReadonlyMap = new Dictionary<string, string>
        {
            ["Default-Material"] = "Lit.mat",
            ["Default-Diffuse"] = "Lit.mat",
            ["Default-Particle"] = "ParticlesUnlit.mat",
            ["Default-ParticleSystem"] = "ParticlesUnlit.mat",
            ["Default-Terrain-Standard"] = "TerrainLit.mat",
            ["Default-Terrain-Diffuse"] = "TerrainLit.mat",
            ["Default-Terrain-Specular"] = "TerrainLit.mat",
        };

        class Report
        {
            public string pipeline;
            public readonly List<string> notes = new List<string>();
            public readonly List<string> materials = new List<string>();
            public int modelsReimported;
            public readonly List<string> modelsStillBuiltin = new List<string>();
            public readonly List<string> prefabs = new List<string>();
            public readonly List<string> scenesSaved = new List<string>();
            public readonly List<string> scenesUnsaved = new List<string>();
            public int renderersFixed;
            public readonly List<string> unconverted = new List<string>();
        }

        // ================================================================== 入口

        [InitializeOnLoadMethod]
        static void AutoRun()
        {
            // 只在第一次装好 URP、还没有管线资源时自动执行（团队其他人拉取后已有管线资源，不会再执行）
            if (Application.isBatchMode || !NeedsAutoRun()) return;
            EditorApplication.update += WaitAndRun;
        }

        static bool NeedsAutoRun() => GraphicsSettings.defaultRenderPipeline == null && !File.Exists(AssetPath);

        /// <summary>等编辑器空闲（不在播放、编译、导入中）再执行</summary>
        static void WaitAndRun()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            EditorApplication.update -= WaitAndRun;
            if (NeedsAutoRun()) Run();
        }

        [MenuItem("Tools/渲染管线/切换到 URP 并转换资源", priority = 40)]
        static void Menu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog(Title, "请先退出播放模式。", "确定");
                return;
            }
            if (!EditorUtility.DisplayDialog(Title,
                    "将执行（可重复执行，已完成的部分会跳过）：\n\n" +
                    "1. 创建 / 使用 URP 管线资源，并设为默认渲染管线\n" +
                    "2. Standard 等内置着色器的材质 → URP Lit\n" +
                    "3. 重新导入内嵌材质仍是内置着色器的模型\n" +
                    "4. Prefab / 场景中的内置默认材质 → URP 对应材质\n\n" +
                    "会修改材质、Prefab 和场景文件，建议先提交 Git。", "执行", "取消"))
                return;
            Run();
        }

        static void Run()
        {
            var rep = new Report();
            try
            {
                Progress("创建 URP 管线资源…", 0.02f);
                var asset = SetupPipeline(rep);
                if (asset == null)
                {
                    EditorUtility.ClearProgressBar();
                    EditorUtility.DisplayDialog(Title, "创建 URP 管线资源失败，详见 Console。", "确定");
                    return;
                }

                Progress("转换材质…", 0.1f);
                UpgradeMaterials(rep);

                ReimportModels(rep);
                FixPrefabs(rep);
                FixScenes(rep);

                Progress("保存…", 0.98f);
                AssetDatabase.SaveAssets();
                CollectUnconverted(rep);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                rep.notes.Add("执行中出错（已完成的部分保留）：" + e.Message);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            SceneView.RepaintAll();
            string summary = Summary(rep);
            Debug.Log($"{Tag} 切换到 URP 完成\n{summary}");
            EditorUtility.DisplayDialog(Title, summary, "确定");
        }

        static void Progress(string info, float t) => EditorUtility.DisplayProgressBar(Title, info, t);

        // ================================================================== 1. 管线资源

        static UniversalRenderPipelineAsset SetupPipeline(Report rep)
        {
            // 已经在用 URP 资源（例如手动指定过）就沿用
            var asset = GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset;
            if (asset == null) asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetPath);
            if (asset == null)
            {
                asset = CreatePipelineAsset();
                if (asset == null) return null;
                rep.pipeline = $"新建 {AssetPath}（按画质等级「{QualitySettings.names[QualitySettings.GetQualityLevel()]}」设置）";
            }
            else rep.pipeline = "使用 " + AssetDatabase.GetAssetPath(asset);

            if (GraphicsSettings.defaultRenderPipeline != asset)
            {
                GraphicsSettings.defaultRenderPipeline = asset;
                Debug.Log($"{Tag} 默认渲染管线 → {AssetDatabase.GetAssetPath(asset)}", asset);
            }

            // 画质等级上单独指定了其它管线的，会覆盖默认管线
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                var rp = QualitySettings.GetRenderPipelineAssetAt(i);
                if (rp != null && !(rp is UniversalRenderPipelineAsset))
                    rep.notes.Add($"画质等级「{QualitySettings.names[i]}」单独指定了渲染管线 {rp.name}，请在 Project Settings → Quality 中改为 URP 或清空");
            }

            AssetDatabase.SaveAssets();
            return asset;
        }

        static UniversalRenderPipelineAsset CreatePipelineAsset()
        {
            if (!AssetDatabase.IsValidFolder(SettingsDir)) AssetDatabase.CreateFolder("Assets", "Settings");

            // 渲染器（Forward）：与 Assets → Create → Rendering → URP Asset (with Universal Renderer) 相同
            var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<UniversalRendererData>();
                data.postProcessData = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                    UniversalRenderPipelineAsset.packagePath + "/Runtime/Data/PostProcessData.asset");
                AssetDatabase.CreateAsset(data, RendererPath);
                ResourceReloader.ReloadAllNullIn(data, UniversalRenderPipelineAsset.packagePath);
                EditorUtility.SetDirty(data);
            }

            var asset = UniversalRenderPipelineAsset.Create(data);
            if (asset == null)
            {
                Debug.LogError($"{Tag} 创建 URP 管线资源失败");
                return null;
            }
            ApplyQualitySettings(asset);
            AssetDatabase.CreateAsset(asset, AssetPath);
            Debug.Log($"{Tag} 新建 {AssetPath}、{RendererPath}", asset);
            return asset;
        }

        /// <summary>按当前画质等级的内置管线设置（阴影、抗锯齿、逐像素光源数）设置 URP 资源</summary>
        static void ApplyQualitySettings(UniversalRenderPipelineAsset asset)
        {
            asset.msaaSampleCount = Mathf.Max(1, QualitySettings.antiAliasing);
            asset.shadowDistance = QualitySettings.shadowDistance;
            asset.shadowCascadeCount = Mathf.Clamp(QualitySettings.shadowCascades, 1, 4);
            asset.maxAdditionalLightsCount = QualitySettings.pixelLightCount > 0 ? QualitySettings.pixelLightCount : 4;

            // 以下属性在 URP 中没有公开的 setter，通过序列化字段设置
            var so = new SerializedObject(asset);
            void Set(string name, Action<SerializedProperty> set)
            {
                var p = so.FindProperty(name);
                if (p != null) set(p);
                else Debug.LogWarning($"{Tag} URP 资源中找不到字段 {name}，保持默认值");
            }
            var shadows = QualitySettings.shadows;
            Set("m_MainLightShadowsSupported", p => p.boolValue = shadows != UnityEngine.ShadowQuality.Disable);
            Set("m_SoftShadowsSupported", p => p.boolValue = shadows == UnityEngine.ShadowQuality.All);
            Set("m_MainLightShadowmapResolution", p => p.intValue = ShadowResolution(QualitySettings.shadowResolution));
            Set("m_Cascade2Split", p => p.floatValue = QualitySettings.shadowCascade2Split);
            Set("m_Cascade4Split", p => p.vector3Value = QualitySettings.shadowCascade4Split);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static int ShadowResolution(UnityEngine.ShadowResolution r)
        {
            switch (r)
            {
                case UnityEngine.ShadowResolution.Low: return 1024;
                case UnityEngine.ShadowResolution.Medium: return 2048;
                default: return 4096;
            }
        }

        // ================================================================== 2. 材质

        static Dictionary<string, MaterialUpgrader> CreateUpgraders() => new Dictionary<string, MaterialUpgrader>
        {
            ["Standard"] = new StandardUpgrader("Standard"),
            ["Standard (Specular setup)"] = new StandardUpgrader("Standard (Specular setup)"),
            ["Autodesk Interactive"] = new AutodeskInteractiveUpgrader("Autodesk Interactive"),
            ["Particles/Standard Surface"] = new ParticleUpgrader("Particles/Standard Surface"),
            ["Particles/Standard Unlit"] = new ParticleUpgrader("Particles/Standard Unlit"),
            ["Particles/VertexLit Blended"] = new ParticleUpgrader("Particles/VertexLit Blended"),
            ["Nature/Terrain/Standard"] = new TerrainUpgrader("Nature/Terrain/Standard"),
        };

        /// <summary>只在内置管线下工作的光照着色器（URP 下显示为洋红色）</summary>
        static bool IsBuiltinLit(Shader s)
        {
            if (s == null) return false;
            string n = s.name;
            return n == "Standard" || n == "Standard (Specular setup)" || n == "Autodesk Interactive" || n == "VertexLit" ||
                   n.StartsWith("Legacy Shaders/", StringComparison.Ordinal) || n.StartsWith("Mobile/", StringComparison.Ordinal) ||
                   n.StartsWith("Nature/", StringComparison.Ordinal) || n.StartsWith("Particles/", StringComparison.Ordinal);
        }

        static IEnumerable<string> ProjectMaterials() =>
            AssetDatabase.FindAssets("t:Material", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => p.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                .Distinct();

        static void UpgradeMaterials(Report rep)
        {
            var upgraders = CreateUpgraders();
            bool legacy = false;
            foreach (var path in ProjectMaterials())
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null || m.shader == null) continue;
                if (upgraders.TryGetValue(m.shader.name, out var up))
                {
                    up.Upgrade(m, MaterialUpgrader.UpgradeFlags.None);
                    EditorUtility.SetDirty(m);
                    rep.materials.Add(path);
                }
                else if (IsBuiltinLit(m.shader)) legacy = true;
            }

            // Legacy Shaders/、Mobile/ 等：交给 URP 自带的转换器（它的转换器对这些着色器不公开）
            if (legacy)
            {
                var before = ProjectMaterials().Where(p => IsBuiltinLit(AssetDatabase.LoadAssetAtPath<Material>(p)?.shader)).ToList();
                Converters.RunInBatchMode(ConverterContainerId.BuiltInToURP, new List<ConverterId> { ConverterId.Material }, ConverterFilter.Inclusive);
                rep.materials.AddRange(before.Where(p => !IsBuiltinLit(AssetDatabase.LoadAssetAtPath<Material>(p)?.shader)));
            }

            if (rep.materials.Count > 0)
            {
                AssetDatabase.SaveAssets();
                Debug.Log($"{Tag} 转换材质 {rep.materials.Count} 个：\n" + string.Join("\n", rep.materials));
            }
        }

        // ================================================================== 3. 模型

        static Material ReadonlyReplacement(Material m)
        {
            if (m == null || !s_ReadonlyMap.TryGetValue(m.name, out var file) || AssetDatabase.GetAssetPath(m) != BuiltinExtraPath) return null;
            return AssetDatabase.LoadAssetAtPath<Material>(UrpMaterialDir + file);
        }

        /// <summary>模型的内嵌材质是内置着色器，或渲染器用的是内置默认材质（未导入材质的模型）</summary>
        static bool ModelHasBuiltinMaterials(string path)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is Material m && IsBuiltinLit(m.shader)) return true;
            var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (root == null) return false;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                foreach (var m in r.sharedMaterials)
                    if (ReadonlyReplacement(m) != null) return true;
            return false;
        }

        static void ReimportModels(Report rep)
        {
            var models = AssetDatabase.FindAssets("t:Model", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToList();
            var todo = new List<string>();
            for (int i = 0; i < models.Count; i++)
            {
                Progress("检查模型材质… " + Path.GetFileName(models[i]), 0.15f + 0.1f * i / Mathf.Max(1, models.Count));
                if (AssetImporter.GetAtPath(models[i]) is ModelImporter && ModelHasBuiltinMaterials(models[i])) todo.Add(models[i]);
            }
            if (todo.Count == 0) return;

            Progress($"重新导入 {todo.Count} 个模型…", 0.3f);
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in todo) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            rep.modelsReimported = todo.Count;
            rep.modelsStillBuiltin.AddRange(todo.Where(ModelHasBuiltinMaterials));
            Debug.Log($"{Tag} 重新导入模型 {todo.Count} 个：\n" + string.Join("\n", todo));
        }

        // ================================================================== 4. Prefab / 场景中的内置默认材质

        /// <summary>
        /// 把渲染器上的内置默认材质换成 URP 材质，返回修改的渲染器数。
        /// 与 Prefab / 模型源相同（没有覆盖）的材质不在这里改：Prefab 源会单独处理，模型源已重新导入，避免在实例上产生大量覆盖。
        /// </summary>
        static int FixRenderers(GameObject root)
        {
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                Material[] srcMats = null;
                if (PrefabUtility.IsPartOfPrefabInstance(r) && PrefabUtility.GetCorrespondingObjectFromSource(r) is Renderer src)
                    srcMats = src.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var rep = ReadonlyReplacement(mats[i]);
                    if (rep == null) continue;
                    if (srcMats != null && i < srcMats.Length && srcMats[i] == mats[i]) continue;
                    mats[i] = rep;
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = mats;
                n++;
            }
            return n;
        }

        /// <summary>快速筛选：文件中直接引用了内置资源里的材质（材质列表项，或 Prefab 实例上的材质覆盖）</summary>
        static bool MayReferenceBuiltinMaterial(string path)
        {
            string lastPropertyPath = "";
            foreach (var line in File.ReadLines(path))
            {
                var t = line.TrimStart();
                if (t.StartsWith("propertyPath:", StringComparison.Ordinal)) lastPropertyPath = t;
                if (!t.Contains(BuiltinExtraGuid)) continue;
                if (t.StartsWith("- {fileID:", StringComparison.Ordinal)) return true;
                if (t.StartsWith("objectReference:", StringComparison.Ordinal) && lastPropertyPath.Contains("m_Materials")) return true;
            }
            return false;
        }

        static void FixPrefabs(Report rep)
        {
            var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(MayReferenceBuiltinMaterial).ToList();
            // 基础 Prefab 先于变体 / 嵌套它的 Prefab（按依赖深度粗略排序：变体最后）
            prefabs.Sort((a, b) => IsVariant(a).CompareTo(IsVariant(b)));
            for (int i = 0; i < prefabs.Count; i++)
            {
                var path = prefabs[i];
                Progress("替换 Prefab 中的内置默认材质… " + Path.GetFileName(path), 0.45f + 0.2f * i / prefabs.Count);
                GameObject root = null;
                try
                {
                    root = PrefabUtility.LoadPrefabContents(path);
                    int n = FixRenderers(root);
                    if (n == 0) continue;
                    PrefabUtility.SaveAsPrefabAsset(root, path, out bool ok);
                    if (!ok)
                    {
                        rep.notes.Add("保存 Prefab 失败：" + path);
                        continue;
                    }
                    rep.prefabs.Add(path);
                    rep.renderersFixed += n;
                }
                catch (Exception e)
                {
                    rep.notes.Add($"处理 Prefab 失败：{path}（{e.Message}）");
                }
                finally
                {
                    if (root != null) PrefabUtility.UnloadPrefabContents(root);
                }
            }
        }

        static bool IsVariant(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return go != null && PrefabUtility.GetPrefabAssetType(go) == PrefabAssetType.Variant;
        }

        /// <summary>未打开的场景：打开 → 修改 → 保存 → 关闭；已打开的场景：只修改并标记为未保存，由用户自己保存</summary>
        static void FixScenes(Report rep)
        {
            var scenes = AssetDatabase.FindAssets("t:Scene", new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath).Distinct().ToList();
            for (int i = 0; i < scenes.Count; i++)
            {
                var path = scenes[i];
                Progress("检查场景中的内置默认材质… " + Path.GetFileName(path), 0.7f + 0.25f * i / scenes.Count);
                if (!MayReferenceBuiltinMaterial(path)) continue;

                var scene = SceneManager.GetSceneByPath(path);
                bool wasOpen = scene.IsValid() && scene.isLoaded;
                try
                {
                    if (!wasOpen) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    int n = scene.GetRootGameObjects().Sum(go => FixRenderers(go));
                    if (n == 0) continue;
                    rep.renderersFixed += n;
                    EditorSceneManager.MarkSceneDirty(scene);
                    if (wasOpen) rep.scenesUnsaved.Add(path);
                    else if (EditorSceneManager.SaveScene(scene)) rep.scenesSaved.Add(path);
                    else rep.notes.Add("保存场景失败：" + path);
                }
                catch (Exception e)
                {
                    rep.notes.Add($"处理场景失败：{path}（{e.Message}）");
                }
                finally
                {
                    if (!wasOpen && scene.IsValid()) EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        // ================================================================== 结果

        static void CollectUnconverted(Report rep)
        {
            foreach (var path in ProjectMaterials())
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m != null && IsBuiltinLit(m.shader)) rep.unconverted.Add($"{path}（{m.shader.name}）");
            }
        }

        static string Bullets(IReadOnlyList<string> items, int max = 8)
        {
            var s = string.Join("\n", items.Take(max).Select(x => "    " + x));
            if (items.Count > max) s += $"\n    …共 {items.Count} 个";
            return s;
        }

        static string Summary(Report r)
        {
            var lines = new List<string>
            {
                "管线资源：" + (r.pipeline ?? "未完成"),
                $"材质转换为 URP：{r.materials.Count} 个",
            };
            if (r.materials.Count > 0) lines.Add(Bullets(r.materials));
            lines.Add($"重新导入模型：{r.modelsReimported} 个");
            if (r.modelsStillBuiltin.Count > 0)
                lines.Add($"  其中仍有内置材质 {r.modelsStillBuiltin.Count} 个：\n" + Bullets(r.modelsStillBuiltin));
            lines.Add($"内置默认材质 → URP：{r.renderersFixed} 个渲染器（Prefab {r.prefabs.Count} 个，场景 {r.scenesSaved.Count + r.scenesUnsaved.Count} 个）");
            if (r.prefabs.Count > 0) lines.Add(Bullets(r.prefabs));
            if (r.scenesSaved.Count > 0) lines.Add("  已保存场景：\n" + Bullets(r.scenesSaved));
            if (r.scenesUnsaved.Count > 0) lines.Add("  已打开的场景已修改、尚未保存（请 Ctrl+S 保存）：\n" + Bullets(r.scenesUnsaved));
            if (r.unconverted.Count > 0)
                lines.Add($"仍使用内置着色器、需要手动处理的材质 {r.unconverted.Count} 个：\n" + Bullets(r.unconverted));
            lines.AddRange(r.notes.Select(n => "注意：" + n));
            return string.Join("\n", lines);
        }
    }
}
