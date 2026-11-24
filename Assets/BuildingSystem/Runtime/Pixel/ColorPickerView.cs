using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModularBuilding.Pixel
{
    /// <summary>简易 HSV 取色器：左侧饱和度/亮度方块，右侧色相条，下方 HEX 输入</summary>
    public class ColorPickerView : MonoBehaviour
    {
        public Action<Color32> OnChanged;

        float m_H, m_S, m_V;
        RawImage m_SV, m_Hue;
        RectTransform m_SVCursor, m_HueCursor;
        Image m_Swatch;
        InputField m_Hex;
        Texture2D m_SVTex, m_HueTex;

        public static ColorPickerView Create(UIKit ui, RectTransform parent)
        {
            var row = ui.Row(parent, 150);
            var v = row.gameObject.AddComponent<ColorPickerView>();
            v.m_SV = v.Square(row, 150, 150, out v.m_SVCursor, (p, size) =>
            {
                v.m_S = Mathf.Clamp01(p.x / size.x);
                v.m_V = Mathf.Clamp01(p.y / size.y);
                v.Changed();
            });
            v.m_Hue = v.Square(row, 24, 150, out v.m_HueCursor, (p, size) =>
            {
                v.m_H = Mathf.Clamp01(p.y / size.y);
                v.RebuildSV();
                v.Changed();
            });

            var col = new GameObject("Info", typeof(RectTransform));
            col.transform.SetParent(row, false);
            var vl = col.AddComponent<VerticalLayoutGroup>();
            vl.spacing = 6;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandHeight = false;
            col.AddComponent<LayoutElement>().flexibleWidth = 1;
            var sw = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
            sw.transform.SetParent(col.transform, false);
            sw.AddComponent<LayoutElement>().preferredHeight = 60;
            v.m_Swatch = sw.GetComponent<Image>();
            ui.Label((RectTransform)col.transform, "HEX", 13, UIKit.SubTextColor);
            v.m_Hex = ui.TextField((RectTransform)col.transform, "", s =>
            {
                if (!s.StartsWith("#")) s = "#" + s;
                if (ColorUtility.TryParseHtmlString(s, out var c)) v.Set(c, true);
            });

            v.m_HueTex = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < 64; i++) v.m_HueTex.SetPixel(0, i, Color.HSVToRGB(i / 63f, 1, 1));
            v.m_HueTex.Apply();
            v.m_Hue.texture = v.m_HueTex;
            v.m_SVTex = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            v.m_SV.texture = v.m_SVTex;
            return v;
        }

        RawImage Square(RectTransform parent, float w, float h, out RectTransform cursor, Action<Vector2, Vector2> onDrag)
        {
            var go = new GameObject("Area", typeof(RectTransform), typeof(RawImage));
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = le.minWidth = w;
            le.preferredHeight = h;
            var drag = go.AddComponent<DragArea>();
            drag.onDrag = onDrag;
            var c = new GameObject("Cursor", typeof(RectTransform), typeof(Image));
            c.transform.SetParent(go.transform, false);
            cursor = (RectTransform)c.transform;
            cursor.sizeDelta = new Vector2(8, 8);
            cursor.anchorMin = cursor.anchorMax = Vector2.zero;
            c.GetComponent<Image>().raycastTarget = false;
            c.AddComponent<Outline>().effectColor = Color.black;
            return go.GetComponent<RawImage>();
        }

        void OnDestroy()
        {
            if (m_SVTex != null) Destroy(m_SVTex);
            if (m_HueTex != null) Destroy(m_HueTex);
        }

        public void Set(Color32 c, bool notify = false)
        {
            Color.RGBToHSV(c, out m_H, out m_S, out m_V);
            RebuildSV();
            UpdateView();
            if (notify) OnChanged?.Invoke(Current);
        }

        Color32 Current => Color.HSVToRGB(m_H, m_S, m_V);

        void Changed()
        {
            UpdateView();
            OnChanged?.Invoke(Current);
        }

        void RebuildSV()
        {
            var px = new Color[32 * 32];
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
                px[y * 32 + x] = Color.HSVToRGB(m_H, x / 31f, y / 31f);
            m_SVTex.SetPixels(px);
            m_SVTex.Apply();
        }

        void UpdateView()
        {
            m_SVCursor.anchorMin = m_SVCursor.anchorMax = new Vector2(m_S, m_V);
            m_SVCursor.anchoredPosition = Vector2.zero;
            m_HueCursor.anchorMin = m_HueCursor.anchorMax = new Vector2(0.5f, m_H);
            m_HueCursor.anchoredPosition = Vector2.zero;
            m_Swatch.color = Current;
            m_Hex.SetTextWithoutNotify(ColorUtility.ToHtmlStringRGB(Current));
        }

        class DragArea : MonoBehaviour, IPointerDownHandler, IDragHandler
        {
            public Action<Vector2, Vector2> onDrag;

            void Handle(PointerEventData e)
            {
                var rt = (RectTransform)transform;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out var p)) return;
                var r = rt.rect;
                onDrag?.Invoke(p - r.min, r.size);
            }

            public void OnPointerDown(PointerEventData e) => Handle(e);
            public void OnDrag(PointerEventData e) => Handle(e);
        }
    }
}
