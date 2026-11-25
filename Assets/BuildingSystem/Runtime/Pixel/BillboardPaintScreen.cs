using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// 广告牌绘制界面：左侧实景预览（镜头拉近到广告牌），右侧画布，下方工具 / 色盘 / 效果 / 帧动画。
    /// 编辑的是作品的副本，点“保存”才写回建筑数据；点“退出”回到建筑界面（有未保存修改时提示）。
    /// </summary>
    public partial class BillboardPaintScreen : MonoBehaviour
    {
        UIKit m_UI;
        RectTransform m_Root;
        Camera m_PreviewCam;
        RenderTexture m_PreviewRT;
        RawImage m_PreviewImage;
        Text m_Title, m_Status, m_HoverLabel;

        PixelCanvasView m_Canvas;
        LedScreen m_Screen;
        Transform m_Target;
        Vector2 m_ScreenMeters;

        PixelArt m_Art;        // 正在编辑的副本
        PixelArt m_Saved;      // 上次保存的内容（判断是否有未保存修改）
        Action<PixelArt> m_OnSave;
        Action m_OnExit;
        int m_Frame;
        bool m_Dirty3D, m_Full3D;
        float m_Next3D;

        readonly List<byte[]> m_Undo = new List<byte[]>();
        readonly List<byte[]> m_Redo = new List<byte[]>();
        readonly List<int> m_UndoFrame = new List<int>();
        readonly List<int> m_RedoFrame = new List<int>();

        PixelFrame Frame => m_Art.frames[m_Frame];

        // ================================================================== 打开 / 关闭

        /// <summary>
        /// 打开绘制界面。target：广告牌物体（用于拉近镜头）；screen：广告牌上的 LED 组件（实时预览）；
        /// art：已有作品（null 时新建）；screenMeters：屏幕尺寸（米，1 米 = 32 像素）。
        /// </summary>
        public static BillboardPaintScreen Open(UIKit ui, RectTransform canvasRoot, Transform target, LedScreen screen, PixelArt art,
            Vector2 screenMeters, Action<PixelArt> onSave, Action onExit)
        {
            var go = new GameObject("BillboardPaint", typeof(RectTransform));
            go.transform.SetParent(canvasRoot, false);
            UIKit.Anchor((RectTransform)go.transform, 0, 0, 1, 1);
            var s = go.AddComponent<BillboardPaintScreen>();
            s.m_UI = ui;
            s.m_Root = (RectTransform)go.transform;
            s.m_Target = target;
            s.m_Screen = screen;
            s.m_ScreenMeters = screenMeters;
            s.m_OnSave = onSave;
            s.m_OnExit = onExit;

            var size = PixelArt.ForScreen(screenMeters);
            s.m_Art = art != null ? art.Clone() : size;
            s.m_Art.Resize(size.width, size.height);
            s.m_Art.Sanitize();
            s.m_Saved = s.m_Art.Clone();
            s.Build();
            s.SetupPreviewCamera();
            s.SelectFrame(0);
            s.Push3D(true);
            return s;
        }

        void Exit()
        {
            if (!Same(m_Art, m_Saved))
            {
                Confirm("有未保存的修改，退出后会丢失。确定退出？", "退出", () => Close(false));
                return;
            }
            Close(false);
        }

        void Close(bool keep)
        {
            // 预览恢复为已保存的内容
            if (m_Screen != null)
            {
                m_Screen.playing = true;
                if (m_Saved != null && HasContent(m_Saved)) m_Screen.SetArt(m_Saved);
                else m_Screen.SetArt(null);
            }
            SetNight(false);
            if (m_PreviewCam != null) Destroy(m_PreviewCam.gameObject);
            if (m_PreviewRT != null) { m_PreviewRT.Release(); Destroy(m_PreviewRT); }
            Destroy(gameObject);
            m_OnExit?.Invoke();
        }

        void Save()
        {
            m_Saved = m_Art.Clone();
            m_OnSave?.Invoke(m_Saved.Clone());
            SetStatus("已保存");
        }

        static bool HasContent(PixelArt a)
        {
            foreach (var f in a.frames)
                foreach (var p in f.pixels)
                    if (p != PixelFrame.Transparent) return true;
            return false;
        }

        static bool Same(PixelArt a, PixelArt b) => JsonUtility.ToJson(a) == JsonUtility.ToJson(b);

        // ================================================================== 实景预览相机

        void SetupPreviewCamera()
        {
            var go = new GameObject("BillboardPreviewCamera");
            m_PreviewCam = go.AddComponent<Camera>();
            var main = Camera.main;
            if (main != null)
            {
                m_PreviewCam.clearFlags = main.clearFlags;
                m_PreviewCam.backgroundColor = main.backgroundColor;
            }
            m_PreviewCam.fieldOfView = 35;
            m_PreviewCam.nearClipPlane = 0.05f;
            m_PreviewRT = new RenderTexture(1024, 1024, 24) { antiAliasing = 4 };
            m_PreviewCam.targetTexture = m_PreviewRT;
            m_PreviewImage.texture = m_PreviewRT;
            FramePreview(0);
        }

        float m_PreviewYaw;
        /// <summary>预览缩放：1 = 最近（广告牌占满画面），数值越大镜头越远</summary>
        float m_PreviewZoom = 1f;
        public const float PreviewZoomMax = 4f;

        /// <summary>镜头拉近：正对广告牌（可左右转一点角度观察发光效果）</summary>
        void FramePreview(float yaw)
        {
            if (m_Target == null || m_PreviewCam == null) return;
            m_PreviewYaw = yaw;
            var r = m_Target.GetComponent<Renderer>();
            var b = r != null ? r.bounds : new Bounds(m_Target.position, Vector3.one);
            // 广告牌局部 -Z 为朝外方向
            var outDir = -m_Target.forward;
            float size = Mathf.Max(m_ScreenMeters.x, m_ScreenMeters.y) + 0.8f;
            float dist = size * 0.5f / Mathf.Tan(m_PreviewCam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f * m_PreviewZoom;
            var dir = Quaternion.AngleAxis(yaw, Vector3.up) * outDir;
            m_PreviewCam.transform.position = b.center + dir * dist + Vector3.up * size * 0.08f * m_PreviewZoom;
            m_PreviewCam.transform.LookAt(b.center);
            m_PreviewCam.farClipPlane = Mathf.Max(200f, dist * 4f);
            if (m_PreviewZoomLabel != null) m_PreviewZoomLabel.text = $"{100f / m_PreviewZoom:0}%";
        }

        /// <summary>缩放预览：最近为初始画面（100%），最远拉远到 1/4</summary>
        void ZoomPreview(float factor)
        {
            m_PreviewZoom = Mathf.Clamp(m_PreviewZoom * factor, 1f, PreviewZoomMax);
            FramePreview(m_PreviewYaw);
        }

        // ------------------------------------------------------------------ 夜晚

        bool m_Night;
        Light m_Sun;
        float m_SunIntensity;
        Color m_SunColor;
        Color m_Ambient;
        UnityEngine.Rendering.AmbientMode m_AmbientMode;
        Color m_CamBg;
        CameraClearFlags m_CamClear;
        Light m_StreetLight;

        /// <summary>
        /// 夜晚：调暗太阳光和环境光、天空变成深蓝，便于观察发光效果。
        /// 修改的是场景光照，所以主相机也会变暗；退出绘制时恢复。
        /// </summary>
        void SetNight(bool night)
        {
            if (night == m_Night) return;
            m_Night = night;
            if (night)
            {
                m_Sun = RenderSettings.sun;
                if (m_Sun == null)
                    foreach (var l in FindObjectsOfType<Light>())
                        if (l.type == LightType.Directional) { m_Sun = l; break; }
                if (m_Sun != null)
                {
                    m_SunIntensity = m_Sun.intensity;
                    m_SunColor = m_Sun.color;
                    m_Sun.intensity = 0.06f;
                    m_Sun.color = new Color(0.55f, 0.65f, 1f);
                }
                m_AmbientMode = RenderSettings.ambientMode;
                m_Ambient = RenderSettings.ambientLight;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.05f, 0.06f, 0.1f);
                m_CamClear = m_PreviewCam.clearFlags;
                m_CamBg = m_PreviewCam.backgroundColor;
                m_PreviewCam.clearFlags = CameraClearFlags.SolidColor;
                m_PreviewCam.backgroundColor = new Color(0.02f, 0.03f, 0.07f);
                // 一盏柔和的月光补光，让墙面不至于全黑
                if (m_Target != null)
                {
                    var go = new GameObject("NightFill");
                    m_StreetLight = go.AddComponent<Light>();
                    m_StreetLight.type = LightType.Point;
                    m_StreetLight.color = new Color(0.45f, 0.55f, 0.9f);
                    m_StreetLight.range = Mathf.Max(m_ScreenMeters.x, m_ScreenMeters.y) * 4f + 4f;
                    var offset = -m_Target.forward * 3f + Vector3.up * 2f;
                    go.transform.position = m_Target.position + offset;
                    m_StreetLight.intensity = FillIntensity(0.35f, offset.sqrMagnitude, m_StreetLight.range);
                }
            }
            else
            {
                if (m_Sun != null)
                {
                    m_Sun.intensity = m_SunIntensity;
                    m_Sun.color = m_SunColor;
                }
                RenderSettings.ambientMode = m_AmbientMode;
                RenderSettings.ambientLight = m_Ambient;
                if (m_PreviewCam != null)
                {
                    m_PreviewCam.clearFlags = m_CamClear;
                    m_PreviewCam.backgroundColor = m_CamBg;
                }
                if (m_StreetLight != null) Destroy(m_StreetLight.gameObject);
            }
            if (m_NightToggle != null) m_NightToggle.SetIsOnWithoutNotify(night);
        }

        /// <summary>
        /// 点光源强度：intensity 是内置管线下的效果。URP 的点光源按距离平方衰减（内置管线按范围柔和衰减 1/(1+25·(d/r)²)），
        /// 同样的强度在几米外会暗很多，这里按光源到屏幕的距离换算，使屏幕处的亮度与内置管线一致。
        /// </summary>
        static float FillIntensity(float intensity, float distSqr, float range)
        {
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null) return intensity;
            return intensity * distSqr / (1f + 25f * distSqr / (range * range));
        }

        // ================================================================== 实时刷新

        /// <summary>
        /// 把编辑中的作品推到广告牌上。full=false：只快速刷新当前帧（绘制中，像素风，节流）；
        /// full=true：立即完整重建所有帧（含 xBR 柔化）。
        /// </summary>
        void Push3D(bool full = false)
        {
            m_Dirty3D = true;
            if (full)
            {
                m_Full3D = true;
                m_Next3D = 0;
            }
        }

        void Update()
        {
            if (m_Dirty3D && Time.unscaledTime >= m_Next3D && m_Screen != null)
            {
                m_Dirty3D = false;
                m_Next3D = Time.unscaledTime + 0.08f;
                m_Screen.playing = m_Playing;
                m_Screen.HoldFrame = m_Frame;
                if (m_Full3D || m_Screen.Art != m_Art)
                {
                    m_Full3D = false;
                    m_Screen.SetArt(m_Art);
                }
                else
                {
                    m_Screen.RebuildFrame(m_Frame, false);
                    m_Screen.ApplyEffect();
                }
            }
            if (m_Playing) UpdatePlayback();
            HandleShortcuts();
        }

        void HandleShortcuts()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            if (es != null && es.currentSelectedGameObject != null && es.currentSelectedGameObject.GetComponent<InputField>() != null) return;
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (ctrl && Input.GetKeyDown(KeyCode.Z)) { if (Input.GetKey(KeyCode.LeftShift)) Redo(); else Undo(); }
            if (ctrl && Input.GetKeyDown(KeyCode.Y)) Redo();
            if (ctrl && Input.GetKeyDown(KeyCode.S)) Save();
            if (!ctrl)
            {
                if (Input.GetKeyDown(KeyCode.B)) SetTool(PaintToolKind.Brush);
                if (Input.GetKeyDown(KeyCode.E)) SetTool(PaintToolKind.Eraser);
                if (Input.GetKeyDown(KeyCode.G)) SetTool(PaintToolKind.Bucket);
                if (Input.GetKeyDown(KeyCode.R)) SetTool(PaintToolKind.Rect);
                if (Input.GetKeyDown(KeyCode.I)) SetTool(PaintToolKind.Picker);
                if (Input.GetKeyDown(KeyCode.LeftBracket)) SetBrush(m_Canvas.brushSize - 1);
                if (Input.GetKeyDown(KeyCode.RightBracket)) SetBrush(m_Canvas.brushSize + 1);
            }
        }

        // ================================================================== 撤销

        void RecordUndo()
        {
            m_Undo.Add((byte[])Frame.pixels.Clone());
            m_UndoFrame.Add(m_Frame);
            if (m_Undo.Count > 60) { m_Undo.RemoveAt(0); m_UndoFrame.RemoveAt(0); }
            m_Redo.Clear();
            m_RedoFrame.Clear();
        }

        void Undo()
        {
            if (m_Undo.Count == 0) return;
            int i = m_Undo.Count - 1;
            int f = m_UndoFrame[i];
            if (f >= m_Art.frames.Count) { m_Undo.RemoveAt(i); m_UndoFrame.RemoveAt(i); return; }
            m_Redo.Add((byte[])m_Art.frames[f].pixels.Clone());
            m_RedoFrame.Add(f);
            m_Art.frames[f].pixels = m_Undo[i];
            m_Undo.RemoveAt(i);
            m_UndoFrame.RemoveAt(i);
            SelectFrame(f);
            Push3D(true);
        }

        void Redo()
        {
            if (m_Redo.Count == 0) return;
            int i = m_Redo.Count - 1;
            int f = m_RedoFrame[i];
            if (f >= m_Art.frames.Count) { m_Redo.RemoveAt(i); m_RedoFrame.RemoveAt(i); return; }
            m_Undo.Add((byte[])m_Art.frames[f].pixels.Clone());
            m_UndoFrame.Add(f);
            m_Art.frames[f].pixels = m_Redo[i];
            m_Redo.RemoveAt(i);
            m_RedoFrame.RemoveAt(i);
            SelectFrame(f);
            Push3D(true);
        }

        // ================================================================== 提示

        void SetStatus(string msg, bool error = false)
        {
            if (m_Status == null) return;
            m_Status.text = msg;
            m_Status.color = error ? UIKit.ErrorColor : UIKit.SubTextColor;
        }

        /// <summary>弹窗：全屏半透明遮罩 + 居中的固定尺寸面板（面板内自动排版），返回 (遮罩, 面板)</summary>
        (RectTransform mask, RectTransform box) Dialog(string name, Vector2 size)
        {
            var mask = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            mask.SetParent(m_Root, false);
            mask.GetComponent<Image>().color = new Color(0, 0, 0, 0.6f);
            UIKit.Anchor(mask, 0, 0, 1, 1);
            var box = UIKit.Panel(mask, "Box", UIKit.PanelColor, true, 18, 10);
            box.anchorMin = box.anchorMax = new Vector2(0.5f, 0.5f);
            box.pivot = new Vector2(0.5f, 0.5f);
            box.sizeDelta = size;
            box.anchoredPosition = Vector2.zero;
            var vl = box.GetComponent<VerticalLayoutGroup>();
            vl.childForceExpandHeight = false;
            return (mask, box);
        }

        /// <summary>简单确认框</summary>
        void Confirm(string message, string ok, Action onOk)
        {
            var (mask, box) = Dialog("Confirm", new Vector2(440, 150));
            m_UI.Label(box, message, 16, Color.white);
            var row = m_UI.Row(box);
            m_UI.Space(row, 1).gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
            m_UI.Button(row, "取消", () => Destroy(mask.gameObject), 90);
            m_UI.Button(row, ok, () => { Destroy(mask.gameObject); onOk(); }, 90, new Color(0.95f, 0.6f, 0.55f));
        }
    }
}
