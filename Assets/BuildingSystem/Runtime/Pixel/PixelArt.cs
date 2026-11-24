using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding.Pixel
{
    /// <summary>发光模式</summary>
    public enum GlowMode { None = 0, Full = 1, GlowPaint = 2 }

    /// <summary>发光动态：常亮 / 呼吸 / 闪烁</summary>
    public enum GlowAnim { Steady = 0, Breath = 1, Blink = 2 }

    /// <summary>滚动方向</summary>
    public enum ScrollDir { None = 0, Left = 1, Right = 2 }

    /// <summary>显示风格</summary>
    public enum PixelStyle { Pixel = 0, Smooth = 1 }

    /// <summary>
    /// 一帧像素图：最多 16 色调色板（索引 0 固定为透明色），每个像素只存一个颜色索引（0~15）。
    /// 每帧有自己的调色板和时长。
    /// </summary>
    [Serializable]
    public class PixelFrame
    {
        public const int MaxColors = 16;
        public const int Transparent = 0;

        /// <summary>调色板，长度 16。[0] 为透明色（固定，不可修改）</summary>
        public Color32[] palette = DefaultPalette();
        /// <summary>每个颜色是否为“发光颜料”</summary>
        public bool[] glow = new bool[MaxColors];
        /// <summary>像素颜色索引，按行存储，行 0 在最下面（与 Unity 纹理一致）</summary>
        public byte[] pixels;
        /// <summary>帧时长（毫秒）</summary>
        public int durationMs = 200;

        public PixelFrame() { pixels = new byte[0]; }

        public PixelFrame(int w, int h)
        {
            pixels = new byte[w * h];
        }

        public PixelFrame Clone()
        {
            var f = (PixelFrame)MemberwiseClone();
            f.palette = (Color32[])palette.Clone();
            f.glow = (bool[])glow.Clone();
            f.pixels = (byte[])pixels.Clone();
            return f;
        }

        public static Color32[] DefaultPalette() => new[]
        {
            new Color32(0, 0, 0, 0),         // 0 透明
            new Color32(255, 255, 255, 255), // 1 白
            new Color32(0, 0, 0, 255),       // 2 黑
            new Color32(230, 41, 55, 255),   // 3 红
            new Color32(255, 140, 26, 255),  // 4 橙
            new Color32(255, 214, 0, 255),   // 5 黄
            new Color32(120, 220, 40, 255),  // 6 黄绿
            new Color32(0, 170, 80, 255),    // 7 绿
            new Color32(0, 200, 200, 255),   // 8 青
            new Color32(0, 120, 255, 255),   // 9 蓝
            new Color32(40, 40, 160, 255),   // 10 深蓝
            new Color32(150, 60, 220, 255),  // 11 紫
            new Color32(255, 105, 180, 255), // 12 粉
            new Color32(140, 90, 50, 255),   // 13 棕
            new Color32(128, 128, 128, 255), // 14 灰
            new Color32(200, 200, 200, 255), // 15 浅灰
        };
    }

    /// <summary>LED 屏幕的显示效果参数</summary>
    [Serializable]
    public class LedEffect
    {
        public PixelStyle style = PixelStyle.Pixel;
        public GlowMode glowMode = GlowMode.Full;
        public GlowAnim glowAnim = GlowAnim.Steady;
        [Range(0, 8)] public float glowIntensity = 1.5f;
        /// <summary>呼吸 / 闪烁的频率（次/秒）</summary>
        [Range(0.1f, 10)] public float glowSpeed = 1f;
        public ScrollDir scroll = ScrollDir.None;
        /// <summary>滚动速度（屏幕宽度/秒）</summary>
        [Range(0, 2)] public float scrollSpeed = 0.2f;

        public LedEffect Clone() => (LedEffect)MemberwiseClone();
    }

    /// <summary>一块广告牌屏幕的完整绘制数据（多帧 + 效果参数）</summary>
    [Serializable]
    public class PixelArt
    {
        /// <summary>1 米对应的像素数</summary>
        public const int PixelsPerMeter = 32;
        public const int MaxFrames = 15;

        public int width;
        public int height;
        public List<PixelFrame> frames = new List<PixelFrame>();
        public LedEffect effect = new LedEffect();

        public PixelArt() { }

        public PixelArt(int w, int h)
        {
            width = Mathf.Max(1, w);
            height = Mathf.Max(1, h);
            frames.Add(new PixelFrame(width, height));
        }

        /// <summary>按屏幕的米尺寸创建（1 米 = 32 像素）</summary>
        public static PixelArt ForScreen(Vector2 meters) =>
            new PixelArt(Mathf.Max(1, Mathf.RoundToInt(meters.x * PixelsPerMeter)), Mathf.Max(1, Mathf.RoundToInt(meters.y * PixelsPerMeter)));

        public bool IsAnimated => frames.Count > 1;

        public PixelArt Clone()
        {
            var a = (PixelArt)MemberwiseClone();
            a.frames = frames.ConvertAll(f => f.Clone());
            a.effect = effect.Clone();
            return a;
        }

        /// <summary>尺寸改变时（广告牌换样式）按左下角对齐裁剪/补齐像素</summary>
        public void Resize(int w, int h)
        {
            w = Mathf.Max(1, w);
            h = Mathf.Max(1, h);
            if (w == width && h == height) return;
            foreach (var f in frames)
            {
                var np = new byte[w * h];
                int cw = Mathf.Min(w, width), ch = Mathf.Min(h, height);
                for (int y = 0; y < ch; y++)
                    Array.Copy(f.pixels, y * width, np, y * w, cw);
                f.pixels = np;
            }
            width = w;
            height = h;
        }

        public void Sanitize()
        {
            width = Mathf.Max(1, width);
            height = Mathf.Max(1, height);
            frames ??= new List<PixelFrame>();
            if (frames.Count == 0) frames.Add(new PixelFrame(width, height));
            if (frames.Count > MaxFrames) frames.RemoveRange(MaxFrames, frames.Count - MaxFrames);
            foreach (var f in frames)
            {
                if (f.palette == null || f.palette.Length != PixelFrame.MaxColors)
                {
                    var p = PixelFrame.DefaultPalette();
                    if (f.palette != null) Array.Copy(f.palette, p, Mathf.Min(f.palette.Length, p.Length));
                    f.palette = p;
                }
                f.palette[PixelFrame.Transparent] = new Color32(0, 0, 0, 0);
                if (f.glow == null || f.glow.Length != PixelFrame.MaxColors) f.glow = new bool[PixelFrame.MaxColors];
                if (f.pixels == null || f.pixels.Length != width * height) f.pixels = new byte[width * height];
                for (int i = 0; i < f.pixels.Length; i++)
                    if (f.pixels[i] >= PixelFrame.MaxColors) f.pixels[i] = 0;
                f.durationMs = Mathf.Clamp(f.durationMs, 20, 10000);
            }
            effect ??= new LedEffect();
        }
    }
}
