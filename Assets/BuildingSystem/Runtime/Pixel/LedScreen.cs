using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>
    /// 广告牌的 LED 屏幕：根据 PixelArt 生成贴图（像素风 / xBR 柔化）和发光遮罩，按帧时长播放帧动画，
    /// 并把效果参数传给 LED Shader。挂在广告牌物体上，屏幕是网格的第 screenSubMesh 个子网格。
    /// </summary>
    public class LedScreen : MonoBehaviour
    {
        public const string ShaderName = "ModularBuilding/LED Screen";
        /// <summary>xBR 放大后最多的像素数（超过时少放大一次，避免卡顿）</summary>
        const int MaxSmoothPixels = 512 * 512;

        public int screenSubMesh = 4;
        public Color screenColor = new Color(0.035f, 0.035f, 0.04f, 1f);

        PixelArt m_Art;
        Material m_Mat;
        readonly List<Texture2D> m_Main = new List<Texture2D>();
        readonly List<Texture2D> m_Glow = new List<Texture2D>();
        int m_Frame;
        float m_FrameTime;

        /// <summary>true：自动播放帧动画；false：固定显示 HoldFrame</summary>
        public bool playing = true;
        public int HoldFrame { get; set; }

        public PixelArt Art => m_Art;
        public int CurrentFrame => m_Frame;

        static readonly int s_MainTex = Shader.PropertyToID("_MainTex");
        static readonly int s_GlowTex = Shader.PropertyToID("_GlowTex");

        // ================================================================== 材质

        Material Mat
        {
            get
            {
                if (m_Mat != null) return m_Mat;
                var shader = Shader.Find(ShaderName);
                if (shader == null)
                {
                    Debug.LogError($"[LED] 找不到 Shader：{ShaderName}");
                    shader = BuildingStyles.LitShader;
                }
                m_Mat = new Material(shader) { name = "LED Screen (Instance)" };
                var r = GetComponent<Renderer>();
                if (r != null)
                {
                    var mats = r.sharedMaterials;
                    if (screenSubMesh < mats.Length)
                    {
                        mats[screenSubMesh] = m_Mat;
                        r.sharedMaterials = mats;
                    }
                }
                return m_Mat;
            }
        }

        public static Material DefaultScreenMaterial(Color screenColor)
        {
            var shader = Shader.Find(ShaderName);
            var m = new Material(shader != null ? shader : BuildingStyles.LitShader) { name = "LED Screen (Empty)" };
            m.SetColor("_ScreenColor", screenColor);
            m.SetFloat("_GlowMode", 0);
            return m;
        }

        // ================================================================== 数据

        /// <summary>设置整幅作品：重建所有帧的贴图</summary>
        public void SetArt(PixelArt art)
        {
            m_Art = art;
            RebuildAll();
            ApplyEffect();
        }

        public void RebuildAll()
        {
            ClearTextures();
            if (m_Art == null) return;
            for (int i = 0; i < m_Art.frames.Count; i++)
            {
                m_Main.Add(null);
                m_Glow.Add(null);
                BuildFrame(i);
            }
            m_Frame = Mathf.Clamp(m_Frame, 0, m_Art.frames.Count - 1);
            ShowFrame(playing ? m_Frame : HoldFrame);
        }

        /// <summary>只重建一帧（绘制时实时预览）。smooth=false 时即使风格为柔化也先用像素图，加快响应</summary>
        public void RebuildFrame(int index, bool allowSmooth = true)
        {
            if (m_Art == null || index < 0 || index >= m_Art.frames.Count) return;
            while (m_Main.Count < m_Art.frames.Count) { m_Main.Add(null); m_Glow.Add(null); }
            while (m_Main.Count > m_Art.frames.Count)
            {
                Destroy(m_Main[m_Main.Count - 1]);
                Destroy(m_Glow[m_Glow.Count - 1]);
                m_Main.RemoveAt(m_Main.Count - 1);
                m_Glow.RemoveAt(m_Glow.Count - 1);
            }
            BuildFrame(index, allowSmooth);
            ShowFrame(playing ? m_Frame : HoldFrame);
        }

        void BuildFrame(int i, bool allowSmooth = true)
        {
            var f = m_Art.frames[i];
            int w = m_Art.width, h = m_Art.height;
            var main = PixelTools.ToColors(f);
            var glow = PixelTools.GlowMask(f);
            bool smooth = allowSmooth && m_Art.effect.style == PixelStyle.Smooth;
            if (smooth)
            {
                int times = w * h * 16 <= MaxSmoothPixels ? 2 : 1;
                main = XbrScaler.Scale(main, w, h, times, out int ow, out int oh);
                glow = XbrScaler.Scale(glow, w, h, times, out _, out _);
                w = ow;
                h = oh;
            }
            m_Main[i] = Upload(m_Main[i], main, w, h, smooth);
            m_Glow[i] = Upload(m_Glow[i], glow, w, h, smooth);
        }

        static Texture2D Upload(Texture2D tex, Color32[] px, int w, int h, bool smooth)
        {
            if (tex == null || tex.width != w || tex.height != h)
            {
                if (tex != null) Destroy(tex);
                tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
            }
            tex.filterMode = smooth ? FilterMode.Bilinear : FilterMode.Point;
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        void ClearTextures()
        {
            foreach (var t in m_Main) if (t != null) Destroy(t);
            foreach (var t in m_Glow) if (t != null) Destroy(t);
            m_Main.Clear();
            m_Glow.Clear();
        }

        /// <summary>效果参数 → Shader</summary>
        public void ApplyEffect()
        {
            var m = Mat;
            var e = m_Art?.effect ?? new LedEffect();
            m.SetColor("_ScreenColor", screenColor);
            m.SetFloat("_GlowMode", m_Art == null ? 0 : (int)e.glowMode);
            m.SetFloat("_GlowAnim", (int)e.glowAnim);
            m.SetFloat("_GlowIntensity", e.glowIntensity);
            m.SetFloat("_GlowSpeed", e.glowSpeed);
            m.SetFloat("_ScrollSpeed", e.scroll == ScrollDir.Left ? e.scrollSpeed : e.scroll == ScrollDir.Right ? -e.scrollSpeed : 0);
            if (m_Art != null) m.SetVector("_PixelCount", new Vector4(m_Art.width, m_Art.height, 0, 0));
        }

        void ShowFrame(int i)
        {
            if (m_Main.Count == 0) return;
            i = Mathf.Clamp(i, 0, m_Main.Count - 1);
            m_Frame = i;
            Mat.SetTexture(s_MainTex, m_Main[i]);
            Mat.SetTexture(s_GlowTex, m_Glow[i]);
        }

        // ================================================================== 播放

        void Update()
        {
            if (m_Art == null || m_Main.Count == 0) return;
            if (!playing || m_Art.frames.Count < 2)
            {
                if (m_Frame != HoldFrame) ShowFrame(HoldFrame);
                return;
            }
            m_FrameTime += Time.unscaledDeltaTime * 1000f;
            int dur = m_Art.frames[Mathf.Clamp(m_Frame, 0, m_Art.frames.Count - 1)].durationMs;
            if (m_FrameTime < dur) return;
            m_FrameTime = 0;
            ShowFrame((m_Frame + 1) % m_Main.Count);
        }

        public void Restart()
        {
            m_FrameTime = 0;
            ShowFrame(0);
        }

        void OnDestroy()
        {
            ClearTextures();
            if (m_Mat != null) Destroy(m_Mat);
        }
    }
}
