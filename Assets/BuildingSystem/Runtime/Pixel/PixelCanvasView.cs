using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModularBuilding.Pixel
{
    public enum PaintToolKind { Brush = 0, Eraser = 1, Bucket = 2, Rect = 3, RectFill = 4, Picker = 5 }

    /// <summary>
    /// 像素画布控件：显示当前帧（棋盘格表示透明），左键绘制，右键/中键拖动平移，滚轮以鼠标为中心缩放。
    /// 绘制时实时显示，松开鼠标时通知 OnStrokeEnd（用于撤销记录和刷新 3D 预览）。
    /// </summary>
    public class PixelCanvasView : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IDragHandler, IScrollHandler, IPointerMoveHandler, IPointerExitHandler
    {
        public PixelArt art;
        public int frameIndex;
        public PaintToolKind tool = PaintToolKind.Brush;
        public int brushSize = 1;
        public byte color = 1;
        public bool showGrid = true;

        /// <summary>开始一笔之前（用于记录撤销）</summary>
        public Action OnStrokeBegin;
        /// <summary>一笔结束</summary>
        public Action OnStrokeEnd;
        /// <summary>绘制过程中像素变化（用于实时刷新 3D 预览，调用方自行节流）</summary>
        public Action OnPixelsChanged;
        /// <summary>吸管取色</summary>
        public Action<byte> OnPick;
        /// <summary>鼠标所在像素（-1 表示不在画布上）</summary>
        public Action<Vector2Int> OnHover;

        RectTransform m_Viewport;
        RawImage m_Checker, m_Image, m_Grid, m_Preview;
        Texture2D m_Tex, m_CheckerTex, m_GridTex, m_PreviewTex;
        float m_Zoom = 8f;
        Vector2 m_Pan;
        bool m_Painting, m_Panning, m_NeedFit;
        Vector2Int m_Last, m_Start;
        byte[] m_Before;

        PixelFrame Frame => art != null && frameIndex >= 0 && frameIndex < art.frames.Count ? art.frames[frameIndex] : null;

        public float Zoom => m_Zoom;

        // ================================================================== 搭建

        public static PixelCanvasView Create(RectTransform parent)
        {
            var go = new GameObject("PixelCanvas", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0.16f, 0.17f, 0.19f);
            var v = go.AddComponent<PixelCanvasView>();
            v.m_Viewport = (RectTransform)go.transform;
            v.m_Checker = v.Layer("Checker");
            v.m_Image = v.Layer("Image");
            v.m_Grid = v.Layer("Grid");
            v.m_Preview = v.Layer("Preview");
            return v;
        }

        RawImage Layer(string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(transform, false);
            var ri = go.GetComponent<RawImage>();
            ri.raycastTarget = false;
            var rt = ri.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            return ri;
        }

        void OnDestroy()
        {
            foreach (var t in new[] { m_Tex, m_CheckerTex, m_GridTex, m_PreviewTex })
                if (t != null) Destroy(t);
        }

        // ================================================================== 显示

        /// <summary>重新绑定作品或尺寸变化后调用：重建贴图，并缩放到适合视口</summary>
        public void Bind(PixelArt a, int frame)
        {
            art = a;
            frameIndex = frame;
            EnsureTextures();
            FitToView();
            m_NeedFit = true;
            Refresh();
        }

        void Update()
        {
            // 首次打开时视口尺寸要等 UI 排版后才确定
            if (m_NeedFit && m_Viewport != null && m_Viewport.rect.width > 10)
            {
                m_NeedFit = false;
                FitToView();
            }
        }

        void EnsureTextures()
        {
            if (art == null) return;
            int w = art.width, h = art.height;
            if (m_Tex == null || m_Tex.width != w || m_Tex.height != h)
            {
                foreach (var t in new[] { m_Tex, m_CheckerTex, m_PreviewTex })
                    if (t != null) Destroy(t);
                m_Tex = NewTex(w, h);
                m_PreviewTex = NewTex(w, h);
                m_CheckerTex = NewTex(w, h);
                var c = new Color32[w * h];
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    c[y * w + x] = ((x + y) & 1) == 0 ? new Color32(70, 70, 74, 255) : new Color32(52, 52, 56, 255);
                m_CheckerTex.SetPixels32(c);
                m_CheckerTex.Apply();
                m_Checker.texture = m_CheckerTex;
                m_Image.texture = m_Tex;
                m_Preview.texture = m_PreviewTex;
                ClearPreview();
            }
            // 网格线：一像素一格，用重复贴图实现
            if (m_GridTex == null)
            {
                m_GridTex = new Texture2D(8, 8, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
                var g = new Color32[64];
                for (int i = 0; i < 64; i++)
                {
                    int x = i % 8, y = i / 8;
                    g[i] = x == 0 || y == 0 ? new Color32(0, 0, 0, 70) : new Color32(0, 0, 0, 0);
                }
                m_GridTex.SetPixels32(g);
                m_GridTex.Apply();
                m_Grid.texture = m_GridTex;
            }
        }

        static Texture2D NewTex(int w, int h) =>
            new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };

        /// <summary>当前帧像素 → 画布贴图</summary>
        public void Refresh()
        {
            var f = Frame;
            if (f == null || m_Tex == null) return;
            m_Tex.SetPixels32(PixelTools.ToColors(f));
            m_Tex.Apply(false);
            Layout();
        }

        void Layout()
        {
            if (art == null) return;
            var size = new Vector2(art.width, art.height) * m_Zoom;
            foreach (var ri in new[] { m_Checker, m_Image, m_Grid, m_Preview })
            {
                ri.rectTransform.sizeDelta = size;
                ri.rectTransform.anchoredPosition = m_Pan;
            }
            m_Grid.enabled = showGrid && m_Zoom >= 6;
            // 网格贴图 8×8，只有第 0 行/列是线：uv 重复 width 次 → 每个画布像素一格
            m_Grid.uvRect = new Rect(0, 0, art.width, art.height);
        }

        public void FitToView()
        {
            if (art == null || m_Viewport == null) return;
            var vs = m_Viewport.rect.size;
            if (vs.x < 10) vs = new Vector2(800, 500);
            m_Zoom = Mathf.Clamp(Mathf.Min((vs.x - 40) / art.width, (vs.y - 40) / art.height), 1, 64);
            m_Pan = Vector2.zero;
            Layout();
        }

        public void SetZoom(float z, Vector2 aroundLocal)
        {
            float nz = Mathf.Clamp(z, 1, 64);
            // 以 aroundLocal 为中心缩放：保持该点下的画布位置不变
            m_Pan = aroundLocal - (aroundLocal - m_Pan) * (nz / m_Zoom);
            m_Zoom = nz;
            Layout();
        }

        public void ZoomBy(float factor) => SetZoom(m_Zoom * factor, Vector2.zero);

        // ================================================================== 坐标

        bool ToPixel(PointerEventData e, out Vector2Int p, bool clamp = false)
        {
            p = default;
            if (art == null) return false;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(m_Viewport, e.position, e.pressEventCamera ?? e.enterEventCamera, out var local)) return false;
            var rel = (local - m_Pan) / m_Zoom + new Vector2(art.width, art.height) * 0.5f;
            int x = Mathf.FloorToInt(rel.x), y = Mathf.FloorToInt(rel.y);
            if (clamp)
            {
                x = Mathf.Clamp(x, 0, art.width - 1);
                y = Mathf.Clamp(y, 0, art.height - 1);
            }
            p = new Vector2Int(x, y);
            return PixelTools.In(art.width, art.height, x, y);
        }

        Vector2 LocalPoint(PointerEventData e)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(m_Viewport, e.position, e.pressEventCamera ?? e.enterEventCamera, out var local);
            return local;
        }

        // ================================================================== 输入

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left)
            {
                m_Panning = true;
                return;
            }
            var f = Frame;
            if (f == null) return;
            bool inside = ToPixel(e, out var p, tool == PaintToolKind.Rect || tool == PaintToolKind.RectFill);
            if (tool == PaintToolKind.Picker)
            {
                if (inside) OnPick?.Invoke(f.pixels[p.y * art.width + p.x]);
                return;
            }
            if (!inside && tool != PaintToolKind.Rect && tool != PaintToolKind.RectFill && tool != PaintToolKind.Brush && tool != PaintToolKind.Eraser) return;

            OnStrokeBegin?.Invoke();
            m_Before = (byte[])f.pixels.Clone();
            m_Painting = true;
            m_Start = m_Last = p;
            byte c = tool == PaintToolKind.Eraser ? (byte)PixelFrame.Transparent : color;
            switch (tool)
            {
                case PaintToolKind.Brush:
                case PaintToolKind.Eraser:
                    PixelTools.Stamp(f.pixels, art.width, art.height, p.x, p.y, brushSize, c);
                    Changed();
                    break;
                case PaintToolKind.Bucket:
                    if (inside && PixelTools.Fill(f.pixels, art.width, art.height, p.x, p.y, color) > 0) Changed();
                    m_Painting = false;
                    OnStrokeEnd?.Invoke();
                    break;
                case PaintToolKind.Rect:
                case PaintToolKind.RectFill:
                    DrawRectPreview(p);
                    break;
            }
        }

        public void OnDrag(PointerEventData e)
        {
            if (m_Panning)
            {
                m_Pan += e.delta / m_Viewport.lossyScale.x;
                Layout();
                return;
            }
            if (!m_Painting) return;
            var f = Frame;
            ToPixel(e, out var p, tool == PaintToolKind.Rect || tool == PaintToolKind.RectFill);
            OnHover?.Invoke(p);
            switch (tool)
            {
                case PaintToolKind.Brush:
                case PaintToolKind.Eraser:
                    if (p == m_Last) return;
                    PixelTools.Line(f.pixels, art.width, art.height, m_Last.x, m_Last.y, p.x, p.y, brushSize,
                        tool == PaintToolKind.Eraser ? (byte)PixelFrame.Transparent : color);
                    m_Last = p;
                    Changed();
                    break;
                case PaintToolKind.Rect:
                case PaintToolKind.RectFill:
                    DrawRectPreview(p);
                    m_Last = p;
                    break;
            }
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (m_Panning && e.button != PointerEventData.InputButton.Left)
            {
                m_Panning = false;
                return;
            }
            if (!m_Painting) return;
            m_Painting = false;
            var f = Frame;
            if (tool == PaintToolKind.Rect || tool == PaintToolKind.RectFill)
            {
                ClearPreview();
                PixelTools.Rect(f.pixels, art.width, art.height, m_Start.x, m_Start.y, m_Last.x, m_Last.y, brushSize, color, tool == PaintToolKind.RectFill);
                Changed();
            }
            OnStrokeEnd?.Invoke();
        }

        public void OnScroll(PointerEventData e)
        {
            float factor = e.scrollDelta.y > 0 ? 1.15f : 1f / 1.15f;
            SetZoom(m_Zoom * factor, LocalPoint(e));
        }

        public void OnPointerMove(PointerEventData e)
        {
            ToPixel(e, out var p);
            OnHover?.Invoke(PixelTools.In(art?.width ?? 0, art?.height ?? 0, p.x, p.y) ? p : new Vector2Int(-1, -1));
        }

        public void OnPointerExit(PointerEventData e) => OnHover?.Invoke(new Vector2Int(-1, -1));

        void Changed()
        {
            Refresh();
            OnPixelsChanged?.Invoke();
        }

        // ------------------------------------------------------------------ 矩形预览层

        void DrawRectPreview(Vector2Int p)
        {
            var px = new byte[art.width * art.height];
            for (int i = 0; i < px.Length; i++) px[i] = 255;
            PixelTools.Rect(px, art.width, art.height, m_Start.x, m_Start.y, p.x, p.y, brushSize, color, tool == PaintToolKind.RectFill);
            var c = new Color32[px.Length];
            var col = Frame.palette[color];
            if (color == PixelFrame.Transparent) col = new Color32(255, 255, 255, 120);
            for (int i = 0; i < px.Length; i++) c[i] = px[i] == 255 ? new Color32(0, 0, 0, 0) : new Color32(col.r, col.g, col.b, 200);
            m_PreviewTex.SetPixels32(c);
            m_PreviewTex.Apply(false);
            m_Preview.enabled = true;
        }

        void ClearPreview()
        {
            if (m_PreviewTex == null) return;
            m_PreviewTex.SetPixels32(new Color32[m_PreviewTex.width * m_PreviewTex.height]);
            m_PreviewTex.Apply(false);
            m_Preview.enabled = false;
        }
    }
}
