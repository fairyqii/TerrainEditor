using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ModularBuilding
{
    /// <summary>
    /// 各类组件的程序化外观（没有美术资源时使用），按资产的 style 编号区分样式。
    /// 门窗/装饰物局部坐标：原点在占据矩形底边中点、墙外表面上；+X 沿墙，+Y 向上，+Z 指向室内。
    /// </summary>
    public static class BuildingStyles
    {
        // 子网格编号
        public const int SubMain = 0, SubGlass = 1, SubDark = 2, SubMetal = 3, SubScreen = 4;

        /// <summary>广告牌外框到屏幕的边距（米）</summary>
        public const float BillboardBorder = 0.1f;

        public static bool IsBillboard(BuildingAssetRow a) => a != null && a.Type == BuildingAssetType.Decoration && a.style == 3;

        /// <summary>广告牌屏幕尺寸（米）</summary>
        public static Vector2 ScreenSize(BuildingAssetRow a) =>
            new Vector2(Mathf.Max(0.1f, a.sizeM - 2 * BillboardBorder), Mathf.Max(0.1f, a.sizeN - 2 * BillboardBorder));

        // ------------------------------------------------------------------ 拉伸组件

        public static SweepStyle Sweep(BuildingAssetRow a, float t)
        {
            float h = Mathf.Max(0.05f, a.sizeN);
            float p = Mathf.Clamp(a.param, 0, 0.45f);
            var P = new List<Vector2>();
            void Add(float o, float y) => P.Add(new Vector2(o, y));
            switch (a.Type)
            {
                case BuildingAssetType.Roof:
                    if (a.style == 1) { Add(-0.15f, 0); Add(p, 0); Add(p, h); Add(-0.15f, h); }
                    else if (a.style == 2)
                    {
                        Add(-t, 0); Add(p * 0.4f, 0); Add(p * 0.4f, h * 0.35f); Add(p * 0.75f, h * 0.35f);
                        Add(p * 0.75f, h * 0.7f); Add(p, h * 0.7f); Add(p, h); Add(-t, h);
                    }
                    else { Add(-t, 0); Add(p, 0); Add(p, h); Add(-t, h); }
                    break;
                case BuildingAssetType.Mezzanine:
                    if (a.style == 1)
                    {
                        Add(-t, -h / 2); Add(p, -h / 2); Add(p, -h / 6); Add(p * 0.4f, -h / 6);
                        Add(p * 0.4f, h / 6); Add(p, h / 6); Add(p, h / 2); Add(-t, h / 2);
                    }
                    else { Add(-t, -h / 2); Add(p, -h / 2); Add(p, h / 2); Add(-t, h / 2); }
                    break;
                case BuildingAssetType.Baseboard:
                    if (a.style == 1) { Add(-0.02f, 0); Add(p, 0); Add(p, h * 0.85f); Add(p * 0.3f, h); Add(-0.02f, h); }
                    else { Add(-0.02f, 0); Add(p, 0); Add(p, h); Add(-0.02f, h); }
                    break;
                case BuildingAssetType.Balcony:
                    if (a.style == 0) return new RailingSweep(h, Mathf.Max(0.03f, a.param));
                    float th = Mathf.Clamp(a.param, 0.05f, 0.25f);
                    Add(-th - 0.02f, 0); Add(-0.02f, 0); Add(-0.02f, h); Add(-th - 0.02f, h);
                    break;
                default:
                    Add(0, 0); Add(0.1f, 0); Add(0.1f, 0.1f); Add(0, 0.1f);
                    break;
            }
            return new ProfileSweep(P);
        }

        /// <summary>屋顶面相对屋顶底部的高度</summary>
        public static float RoofCapHeight(BuildingAssetRow a) => a.style == 1 ? 0.12f : Mathf.Max(0.05f, a.sizeN) - 0.01f;

        // ------------------------------------------------------------------ 门 / 窗 / 橱窗

        public static Mesh Opening(BuildingAssetRow a, float t)
        {
            var k = new MeshKit();
            float w = a.sizeM, h = a.sizeN, f = 0.06f;
            float zc = t * 0.5f;
            void Frame(bool bottom, float fw)
            {
                k.Box(new Vector3(-w / 2 + fw / 2, h / 2, zc), new Vector3(fw, h, t * 0.6f));
                k.Box(new Vector3(w / 2 - fw / 2, h / 2, zc), new Vector3(fw, h, t * 0.6f));
                k.Box(new Vector3(0, h - fw / 2, zc), new Vector3(w, fw, t * 0.6f));
                if (bottom) k.Box(new Vector3(0, fw / 2, zc), new Vector3(w, fw, t * 0.6f));
            }
            void Glass(float y0, float y1, float x0, float x1) =>
                k.Box(new Vector3((x0 + x1) / 2, (y0 + y1) / 2, zc), new Vector3(x1 - x0, y1 - y0, 0.01f), SubGlass);
            void Sill(float ext) => k.Box(new Vector3(0, -0.03f, -ext / 2 + 0.02f), new Vector3(w + 0.12f, 0.06f, ext), SubMain);

            switch (a.Type)
            {
                case BuildingAssetType.Window:
                    Frame(true, f);
                    Glass(f, h - f, -w / 2 + f, w / 2 - f);
                    if (a.style == 1)
                    {
                        for (int i = 1; i < 3; i++) k.Box(new Vector3(0, h * i / 3f, zc), new Vector3(w, f * 0.6f, 0.04f));
                    }
                    else
                    {
                        k.Box(new Vector3(0, h / 2, zc), new Vector3(f * 0.7f, h, 0.04f));
                        k.Box(new Vector3(0, h * 0.6f, zc), new Vector3(w, f * 0.7f, 0.04f));
                    }
                    Sill(0.14f);
                    break;

                case BuildingAssetType.Door:
                    Frame(false, f * 1.3f);
                    float dw = w - 2 * f * 1.3f, dh = h - f * 1.3f;
                    if (a.style == 2)
                    {
                        Glass(0, dh, -dw / 2, dw / 2);
                        k.Box(new Vector3(0, dh / 2, zc - 0.02f), new Vector3(0.05f, dh, 0.04f));
                        k.Box(new Vector3(0, 1.0f, zc - 0.06f), new Vector3(dw * 0.6f, 0.04f, 0.04f), SubMetal);
                    }
                    else if (a.style == 1)
                    {
                        float lw = dw / 2 - 0.005f;
                        k.Box(new Vector3(-dw / 4, dh / 2, t * 0.3f), new Vector3(lw, dh, 0.05f), SubDark);
                        k.Box(new Vector3(dw / 4, dh / 2, t * 0.3f), new Vector3(lw, dh, 0.05f), SubDark);
                        k.Box(new Vector3(-0.08f, 1.0f, t * 0.3f - 0.05f), new Vector3(0.03f, 0.3f, 0.04f), SubMetal);
                        k.Box(new Vector3(0.08f, 1.0f, t * 0.3f - 0.05f), new Vector3(0.03f, 0.3f, 0.04f), SubMetal);
                    }
                    else
                    {
                        k.Box(new Vector3(0, dh / 2, t * 0.3f), new Vector3(dw, dh, 0.05f), SubDark);
                        k.Box(new Vector3(dw / 2 - 0.12f, 1.0f, t * 0.3f - 0.05f), new Vector3(0.12f, 0.03f, 0.05f), SubMetal);
                        // 门板装饰线
                        k.Box(new Vector3(0, dh * 0.72f, t * 0.3f - 0.03f), new Vector3(dw * 0.7f, dh * 0.35f, 0.02f), SubMain);
                        k.Box(new Vector3(0, dh * 0.28f, t * 0.3f - 0.03f), new Vector3(dw * 0.7f, dh * 0.35f, 0.02f), SubMain);
                    }
                    break;

                case BuildingAssetType.Showcase:
                    Frame(true, f * 1.2f);
                    Glass(f, h - f, -w / 2 + f, w / 2 - f);
                    int cols = Mathf.Max(1, Mathf.RoundToInt(w / 1.2f));
                    for (int i = 1; i < cols; i++)
                        k.Box(new Vector3(-w / 2 + w * i / cols, h / 2, zc), new Vector3(f, h, 0.05f));
                    if (a.style == 1)
                    {
                        // 外挑展示台
                        k.Box(new Vector3(0, -0.04f, -0.15f), new Vector3(w + 0.2f, 0.08f, 0.4f), SubDark);
                    }
                    else
                    {
                        // 顶部雨棚
                        k.Box(new Vector3(0, h + 0.12f, -0.3f), new Vector3(w + 0.3f, 0.06f, 0.6f), SubDark);
                        Sill(0.1f);
                    }
                    break;
            }
            return k.ToMesh(a.name);
        }

        // ------------------------------------------------------------------ 装饰物

        public static Mesh Decoration(BuildingAssetRow a)
        {
            var k = new MeshKit();
            float w = a.sizeM, h = a.sizeN;
            switch (a.style)
            {
                case 1: // 招牌
                    k.Box(new Vector3(0, h / 2, -0.08f), new Vector3(w, h, 0.08f), SubMain);
                    k.Box(new Vector3(0, h / 2, -0.125f), new Vector3(w - 0.12f, h - 0.12f, 0.01f), SubDark);
                    k.Box(new Vector3(-w / 2 + 0.15f, h / 2, -0.02f), new Vector3(0.05f, h * 0.6f, 0.06f), SubMetal);
                    k.Box(new Vector3(w / 2 - 0.15f, h / 2, -0.02f), new Vector3(0.05f, h * 0.6f, 0.06f), SubMetal);
                    break;
                case 3: // 广告牌：外框 + 背板 + 支架，屏幕为子网格 4（UV 0~1 覆盖整个屏幕）
                {
                    const float depth = 0.12f, standOff = 0.15f;
                    float b = BillboardBorder, z = -standOff - depth / 2;
                    // 外框四边
                    k.Box(new Vector3(0, h - b / 2, z), new Vector3(w, b, depth), SubMain);
                    k.Box(new Vector3(0, b / 2, z), new Vector3(w, b, depth), SubMain);
                    k.Box(new Vector3(-w / 2 + b / 2, h / 2, z), new Vector3(b, h - 2 * b, depth), SubMain);
                    k.Box(new Vector3(w / 2 - b / 2, h / 2, z), new Vector3(b, h - 2 * b, depth), SubMain);
                    // 背板
                    k.Box(new Vector3(0, h / 2, -standOff - 0.01f), new Vector3(w - 2 * b, h - 2 * b, 0.02f), SubDark);
                    // 墙上支架
                    k.Box(new Vector3(-w / 2 + 0.25f, h / 2, -standOff / 2), new Vector3(0.06f, h * 0.5f, standOff), SubMetal);
                    k.Box(new Vector3(w / 2 - 0.25f, h / 2, -standOff / 2), new Vector3(0.06f, h * 0.5f, standOff), SubMetal);
                    // 屏幕（朝外 -Z），略凹进外框。从墙外看时局部 +X 在观察者右手边 → u 从左(-X)到右(+X)
                    float sz = -standOff - depth + 0.02f, sw = w - 2 * b, sh = h - 2 * b;
                    k.Quad(new Vector3(-sw / 2, b, sz), new Vector3(sw / 2, b, sz), new Vector3(sw / 2, b + sh, sz), new Vector3(-sw / 2, b + sh, sz),
                        Vector3.back, SubScreen, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
                    break;
                }
                case 2: // 壁灯
                    k.Box(new Vector3(0, h * 0.3f, -0.02f), new Vector3(w * 0.5f, h * 0.5f, 0.04f), SubMetal);
                    k.Box(new Vector3(0, h * 0.35f, -0.12f), new Vector3(0.03f, 0.03f, 0.2f), SubMetal);
                    k.Sphere(new Vector3(0, h * 0.55f, -0.22f), Mathf.Min(w, h) * 0.4f, SubMain);
                    break;
                default: // 绿植：花盆 + 叶团，放在墙前地面
                {
                    float r = w * 0.32f, z = -w * 0.5f, potH = h * 0.32f;
                    var fp = new List<Vector2>();
                    for (int i = 0; i < 8; i++)
                    {
                        float ang = -i * Mathf.PI / 4;
                        fp.Add(new Vector2(Mathf.Cos(ang) * r, z + Mathf.Sin(ang) * r));
                    }
                    k.Prism(fp, 0, potH, SubDark);
                    float fr = w * 0.42f;
                    k.Sphere(new Vector3(0, potH + fr * 0.8f, z), fr, SubMain);
                    k.Sphere(new Vector3(-fr * 0.4f, potH + fr * 1.5f, z + 0.05f), fr * 0.7f, SubMain);
                    k.Sphere(new Vector3(fr * 0.35f, potH + fr * 1.6f, z - 0.05f), fr * 0.65f, SubMain);
                    break;
                }
            }
            return k.ToMesh(a.name);
        }

        // ------------------------------------------------------------------ 材质

        static readonly Dictionary<string, Material> s_Mats = new Dictionary<string, Material>();
        static readonly Dictionary<int, Texture2D> s_Tex = new Dictionary<int, Texture2D>();
        static Shader s_Shader;

        /// <summary>当前渲染管线的标准光照着色器：URP → Universal Render Pipeline/Lit，内置管线 → Standard</summary>
        public static Shader LitShader => s_Shader ? s_Shader : (s_Shader = FindLitShader());

        static Shader FindLitShader()
        {
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                var urp = Shader.Find("Universal Render Pipeline/Lit");
                if (urp != null) return urp;
            }
            return Shader.Find("Standard") ?? Shader.Find("Legacy Shaders/Diffuse");
        }

        public static Material Mat(Color c, float smooth = 0.15f, Texture tex = null)
        {
            string key = $"{ColorUtility.ToHtmlStringRGBA(c)}_{smooth:F2}_{(tex ? tex.GetInstanceID() : 0)}";
            if (s_Mats.TryGetValue(key, out var m) && m) return m;
            // color / mainTexture 在 URP Lit 中对应 _BaseColor / _BaseMap
            m = new Material(LitShader) { color = c, name = key, mainTexture = tex };
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);  // URP
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);  // 内置管线
            s_Mats[key] = m;
            return m;
        }

        public static Material Glass => Mat(new Color(0.22f, 0.32f, 0.42f), 0.92f);
        public static Material Metal => Mat(new Color(0.25f, 0.25f, 0.27f), 0.7f);
        public static Material Interior => Mat(new Color(0.82f, 0.8f, 0.76f));
        public static Material Slab => Mat(new Color(0.62f, 0.6f, 0.57f));

        /// <summary>门窗 / 装饰物的材质数组（与子网格编号对应）</summary>
        public static Material[] ItemMaterials(BuildingAssetRow a)
        {
            var c = a.Color;
            var mats = new[] { Mat(c), Glass, Mat(c * 0.6f + new Color(0, 0, 0, 0.4f)), Metal };
            if (!IsBillboard(a)) return mats;
            s_EmptyScreen ??= Pixel.LedScreen.DefaultScreenMaterial(ScreenColor);
            return new[] { mats[0], mats[1], mats[2], mats[3], s_EmptyScreen };
        }

        static Material s_EmptyScreen;

        /// <summary>LED 屏幕本身的颜色（像素画透明处显示的颜色）</summary>
        public static readonly Color ScreenColor = new Color(0.035f, 0.035f, 0.04f, 1f);

        /// <summary>墙纸材质：按样式程序生成贴图（涂料 / 红砖 / 石材 / 木板）</summary>
        public static Material Wallpaper(BuildingAssetRow a)
        {
            if (a == null) return Mat(new Color(0.9f, 0.88f, 0.82f));
            if (!s_Tex.TryGetValue(a.id, out var tex) || !tex)
            {
                tex = WallpaperTexture(a.style, a.Color);
                s_Tex[a.id] = tex;
            }
            return Mat(Color.white, 0.1f, tex);
        }

        static Texture2D WallpaperTexture(int style, Color baseColor)
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color[S * S];
            var mortar = Color.Lerp(baseColor, Color.white, 0.6f);
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float n = Hash(x, y) * 0.08f - 0.04f;
                Color c = baseColor;
                switch (style)
                {
                    case 1: // 红砖：每米 4 行，砖长 0.5 米，隔行错缝
                    {
                        int row = y / (S / 4);
                        int bx = (x + (row % 2) * (S / 4)) % (S / 2);
                        bool joint = y % (S / 4) < 3 || bx < 3;
                        c = joint ? mortar : baseColor * (0.9f + 0.2f * Hash(row, (x + (row % 2) * (S / 4)) / (S / 2)));
                        break;
                    }
                    case 2: // 石材：2×2 块
                    {
                        bool joint = x % (S / 2) < 2 || y % (S / 2) < 2;
                        c = joint ? baseColor * 0.7f : baseColor * (0.92f + 0.16f * Hash(x / (S / 2), y / (S / 2)));
                        break;
                    }
                    case 3: // 竖向木板
                    {
                        int plank = x / (S / 6);
                        bool joint = x % (S / 6) < 2;
                        float grain = Mathf.Sin((x * 0.6f + Hash(plank, 7) * 10f) + y * 0.05f) * 0.05f;
                        c = joint ? baseColor * 0.6f : baseColor * (0.92f + 0.12f * Hash(plank, 3) + grain);
                        break;
                    }
                }
                c.r += n;
                c.g += n;
                c.b += n;
                c.a = 1;
                px[y * S + x] = c;
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177;
                return (h & 0xFFFF) / 65535f;
            }
        }
    }
}
