using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace CaptureTools
{
    public enum CaptureBackground { Transparent = 0, Sky = 1, White = 2, Custom = 3 }

    /// <summary>“正面”看到物体的哪一面</summary>
    public enum FrontFace { NegZ = 0, PosZ = 1, NegX = 2, PosX = 3 }

    /// <summary>拍屏设置（保存在 EditorPrefs，按项目区分）</summary>
    [Serializable]
    public class CaptureSettings
    {
        public int longSide = 1024;
        public bool square;
        [Range(0, 0.5f)] public float padding = 0.06f;
        public CaptureBackground background = CaptureBackground.Transparent;
        public Color customColor = new Color(0.3f, 0.3f, 0.3f, 1f);
        public FrontFace frontFace = FrontFace.NegZ;
        public float obliquePitch = 30f;
        public float obliqueYaw = 45f;
        public bool obliqueFromRight = true;
        public bool shadows = true;
        public bool combine;
        public bool openFolder = true;
        public string outDir = "";

        static string Key => "CaptureTool.Settings." + Application.dataPath;

        /// <summary>默认输出到 Assets/GameResources/UI/Icon（文件名 Icon_Prefab名.png）</summary>
        public const string DefaultOutDir = "Assets/GameResources/UI/Icon";

        public string OutDir => string.IsNullOrEmpty(outDir) ? DefaultOutDir : outDir;

        public Color BackgroundColor
        {
            get
            {
                switch (background)
                {
                    case CaptureBackground.Sky: return new Color(0.78f, 0.86f, 0.94f, 1f);
                    case CaptureBackground.White: return Color.white;
                    case CaptureBackground.Custom: return new Color(customColor.r, customColor.g, customColor.b, 1f);
                    default: return new Color(0, 0, 0, 0);
                }
            }
        }

        public static CaptureSettings Load()
        {
            var json = EditorPrefs.GetString(Key, "");
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var s = JsonUtility.FromJson<CaptureSettings>(json);
                    if (s != null) return s.Sanitized();
                }
                catch
                {
                    // 设置损坏时使用默认值
                }
            }
            return new CaptureSettings();
        }

        public void Save() => EditorPrefs.SetString(Key, JsonUtility.ToJson(Sanitized()));

        CaptureSettings Sanitized()
        {
            longSide = Mathf.Clamp(longSide, 64, 8192);
            padding = Mathf.Clamp(padding, 0, 0.5f);
            obliquePitch = Mathf.Clamp(obliquePitch, 5f, 85f);
            obliqueYaw = Mathf.Clamp(obliqueYaw, 0f, 90f);
            return this;
        }
    }

    /// <summary>拍屏设置与结果预览</summary>
    public class CaptureWindow : EditorWindow
    {
        static readonly string[] s_BgNames = { "透明", "天空色", "白色", "自定义" };
        static readonly string[] s_FrontNames = { "物体 -Z 面（相机朝 +Z 看）", "物体 +Z 面（相机朝 -Z 看）", "物体 -X 面（相机朝 +X 看）", "物体 +X 面（相机朝 -X 看）" };
        static readonly int[] s_Sizes = { 256, 512, 1024, 2048, 4096 };

        static readonly List<Texture2D> s_Results = new List<Texture2D>();
        static readonly List<string> s_Paths = new List<string>();

        CaptureSettings m_S;
        Vector2 m_Scroll;

        [MenuItem("Tools/拍屏/设置", priority = 1)]
        public static void Open()
        {
            var w = GetWindow<CaptureWindow>();
            w.titleContent = new GUIContent("拍屏");
            w.minSize = new Vector2(360, 420);
            w.Show();
        }

        /// <summary>拍摄完成后显示结果（只保留最近一批）</summary>
        public static void SetResults(List<Texture2D> textures, List<string> paths)
        {
            foreach (var t in s_Results)
                if (t != null) DestroyImmediate(t);
            s_Results.Clear();
            s_Paths.Clear();
            s_Results.AddRange(textures);
            s_Paths.AddRange(paths);
            foreach (var w in Resources.FindObjectsOfTypeAll<CaptureWindow>()) w.Repaint();
        }

        void OnEnable()
        {
            titleContent = new GUIContent("拍屏");
            m_S = CaptureSettings.Load();
        }

        void OnGUI()
        {
            m_S ??= CaptureSettings.Load();
            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            EditorGUI.BeginChangeCheck();
            float lw = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = 96;

            EditorGUILayout.LabelField("图片", EditorStyles.boldLabel);
            int si = Array.IndexOf(s_Sizes, m_S.longSide);
            int nsi = EditorGUILayout.Popup("长边像素", si < 0 ? 2 : si, Array.ConvertAll(s_Sizes, x => x.ToString()));
            if (nsi != si) m_S.longSide = s_Sizes[nsi];
            m_S.square = EditorGUILayout.Toggle(new GUIContent("正方形", "不勾选：按物体比例裁剪"), m_S.square);
            m_S.padding = EditorGUILayout.Slider(new GUIContent("留白", "四周留白占物体尺寸的比例"), m_S.padding, 0, 0.5f);
            m_S.background = (CaptureBackground)EditorGUILayout.Popup("背景", (int)m_S.background, s_BgNames);
            if (m_S.background == CaptureBackground.Custom) m_S.customColor = EditorGUILayout.ColorField("背景颜色", m_S.customColor);

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("角度", EditorStyles.boldLabel);
            m_S.frontFace = (FrontFace)EditorGUILayout.Popup(new GUIContent("正面", "正面拍摄时看到物体的哪一面（世界坐标）"), (int)m_S.frontFace, s_FrontNames);
            m_S.obliquePitch = EditorGUILayout.Slider(new GUIContent("斜视俯角", "30° 接近常见的等距视角"), m_S.obliquePitch, 5, 85);
            m_S.obliqueYaw = EditorGUILayout.Slider("斜视水平角", m_S.obliqueYaw, 0, 90);
            m_S.obliqueFromRight = EditorGUILayout.Popup("斜视方向", m_S.obliqueFromRight ? 0 : 1, new[] { "右前方", "左前方" }) == 0;

            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("其它", EditorStyles.boldLabel);
            m_S.shadows = EditorGUILayout.Toggle("阴影", m_S.shadows);
            m_S.combine = EditorGUILayout.Toggle(new GUIContent("多选合成一张", "不勾选：每个选中物体单独拍一张"), m_S.combine);
            m_S.openFolder = EditorGUILayout.Toggle(new GUIContent("拍完定位文件", "在 Project 窗口中高亮生成的图标"), m_S.openFolder);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PrefixLabel("输出文件夹");
            EditorGUILayout.SelectableLabel(m_S.OutDir, EditorStyles.textField, GUILayout.Height(18));
            if (GUILayout.Button("…", GUILayout.Width(24)))
            {
                var d = EditorUtility.OpenFolderPanel("选择输出文件夹", CaptureTool.ToFull(m_S.OutDir), "");
                if (!string.IsNullOrEmpty(d)) m_S.outDir = CaptureTool.ToAssetPathIfInside(d);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(100);
            if (GUILayout.Button("定位文件夹", EditorStyles.miniButtonLeft)) CaptureTool.Locate(m_S.OutDir);
            if (GUILayout.Button("恢复默认文件夹", EditorStyles.miniButtonRight)) m_S.outDir = "";
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.LabelField(" ", "文件名：Icon_Prefab名.png（同名覆盖）", EditorStyles.miniLabel);

            EditorGUIUtility.labelWidth = lw;
            if (EditorGUI.EndChangeCheck()) m_S.Save();

            // 拍摄当前选择
            EditorGUILayout.Space(8);
            var scene = CaptureTool.SceneSelection();
            var assets = CaptureTool.AssetSelection();
            bool useAssets = scene.Count == 0;
            int n = useAssets ? assets.Count : scene.Count;
            EditorGUILayout.LabelField(n > 0 ? $"拍摄当前选中（{n} 个{(useAssets ? "资源" : "场景物体")}）" : "拍摄当前选中（未选择物体）", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(n == 0))
            {
                EditorGUILayout.BeginHorizontal();
                void Btn(string label, CaptureView v)
                {
                    if (!GUILayout.Button(label, GUILayout.Height(26))) return;
                    if (useAssets) CaptureTool.CaptureAssetSelection(v);
                    else CaptureTool.CaptureSceneSelection(v);
                    GUIUtility.ExitGUI();
                }
                Btn("正面", CaptureView.Front);
                Btn("顶视图", CaptureView.Top);
                Btn("斜视图", CaptureView.Oblique);
                EditorGUILayout.EndHorizontal();
            }

            // 最近一次结果
            if (s_Results.Count > 0)
            {
                EditorGUILayout.Space(8);
                EditorGUILayout.LabelField($"最近一次（{s_Results.Count} 张）", EditorStyles.boldLabel);
                float width = position.width - 24;
                for (int i = 0; i < s_Results.Count; i++)
                {
                    var t = s_Results[i];
                    if (t == null) continue;
                    float h = Mathf.Min(width * t.height / t.width, 320);
                    var r = GUILayoutUtility.GetRect(width, h);
                    EditorGUI.DrawTextureTransparent(r, t, ScaleMode.ScaleToFit);
                    EditorGUILayout.BeginHorizontal();
                    GUILayout.Label($"{Path.GetFileName(s_Paths[i])}  {t.width}×{t.height}", EditorStyles.miniLabel);
                    if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40))) CaptureTool.Locate(s_Paths[i]);
                    EditorGUILayout.EndHorizontal();
                }
            }
            EditorGUILayout.EndScrollView();
        }

        void OnSelectionChange() => Repaint();
    }
}
