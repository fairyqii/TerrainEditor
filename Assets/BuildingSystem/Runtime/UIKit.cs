using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ModularBuilding
{
    /// <summary>纯代码搭建 UGUI 的小工具（基于 DefaultControls）</summary>
    public class UIKit
    {
        public const float RowH = 30f;
        public static readonly Color PanelColor = new Color(0.11f, 0.12f, 0.14f, 0.94f);
        public static readonly Color TextColor = new Color(0.92f, 0.92f, 0.92f);
        public static readonly Color SubTextColor = new Color(0.62f, 0.64f, 0.68f);
        public static readonly Color Accent = new Color(1f, 0.78f, 0.25f);
        public static readonly Color ErrorColor = new Color(1f, 0.45f, 0.4f);

        public readonly Font font;
        readonly DefaultControls.Resources m_Res = new DefaultControls.Resources();

        public UIKit()
        {
            font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "PingFang SC", "SimHei", "Noto Sans CJK SC", "Arial" }, 16);
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        // ------------------------------------------------------------------ 基础

        public static Canvas CreateCanvas(string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            if (UnityEngine.Object.FindObjectOfType<EventSystem>() == null)
                new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            return canvas;
        }

        void Fonts(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Text>(true)) t.font = font;
        }

        static T Add<T>(GameObject go, RectTransform parent) where T : Component
        {
            go.transform.SetParent(parent, false);
            return go.GetComponent<T>();
        }

        static void Size(GameObject go, float height, float width = -1, float flex = -1)
        {
            // 注意：编辑器中 GetComponent 找不到时返回“假 null”，不能用 ??
            if (!go.TryGetComponent<LayoutElement>(out var le)) le = go.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = height;
            if (width >= 0) le.minWidth = le.preferredWidth = width;
            if (flex >= 0) le.flexibleWidth = flex;
        }

        /// <summary>左侧固定宽度的竖向滚动面板，返回内容节点</summary>
        public RectTransform SidePanel(RectTransform parent, float width, bool left)
        {
            var sv = DefaultControls.CreateScrollView(m_Res);
            var rt = (RectTransform)sv.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(left ? 0 : 1, 0);
            rt.anchorMax = new Vector2(left ? 0 : 1, 1);
            rt.pivot = new Vector2(left ? 0 : 1, 0.5f);
            rt.sizeDelta = new Vector2(width, 0);
            rt.anchoredPosition = Vector2.zero;
            sv.GetComponent<Image>().color = PanelColor;
            var scroll = sv.GetComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 30;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            if (scroll.horizontalScrollbar) UnityEngine.Object.Destroy(scroll.horizontalScrollbar.gameObject);
            scroll.horizontalScrollbar = null;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;

            var content = scroll.content;
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = Vector2.zero;
            var vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.padding = new RectOffset(12, 12, 10, 16);
            vl.spacing = 4;
            vl.childControlWidth = vl.childControlHeight = true;
            vl.childForceExpandWidth = true;
            vl.childForceExpandHeight = false;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return content;
        }

        public static void Clear(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                var c = content.GetChild(i);
                c.SetParent(null, false);
                UnityEngine.Object.Destroy(c.gameObject);
            }
        }

        public RectTransform Row(RectTransform parent, float height = RowH)
        {
            var go = new GameObject("Row", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var hl = go.AddComponent<HorizontalLayoutGroup>();
            hl.spacing = 6;
            hl.childAlignment = TextAnchor.MiddleLeft;
            hl.childControlWidth = hl.childControlHeight = true;
            hl.childForceExpandWidth = false;
            hl.childForceExpandHeight = true;
            Size(go, height);
            // childForceExpandHeight 会让这一行对父级报告“可伸展”，在竖向面板中被拉高；固定为不伸展
            go.GetComponent<LayoutElement>().flexibleHeight = 0;
            return (RectTransform)go.transform;
        }

        // ------------------------------------------------------------------ 控件

        public Text Label(RectTransform parent, string text, int size = 14, Color? color = null, float width = -1, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var go = DefaultControls.CreateText(m_Res);
            var t = Add<Text>(go, parent);
            t.font = font;
            t.text = text;
            t.fontSize = size;
            t.color = color ?? TextColor;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            if (width >= 0) Size(go, RowH - 4, width, 0);
            else
            {
                var le = go.AddComponent<LayoutElement>();
                le.flexibleWidth = 1;
            }
            return t;
        }

        public void Header(RectTransform parent, string text)
        {
            var row = Row(parent, 34);
            var t = Label(row, text, 17, Accent);
            t.fontStyle = FontStyle.Bold;
            var line = new GameObject("Line", typeof(RectTransform), typeof(Image));
            line.transform.SetParent(parent, false);
            line.GetComponent<Image>().color = new Color(1, 1, 1, 0.12f);
            Size(line, 1);
        }

        /// <summary>一行：左侧标签 + 右侧控件区</summary>
        public RectTransform Field(RectTransform parent, string label, float labelWidth = 92)
        {
            var row = Row(parent);
            Label(row, label, 14, SubTextColor, labelWidth);
            return row;
        }

        public Button Button(RectTransform parent, string text, UnityAction onClick, float width = -1, Color? bg = null)
        {
            var go = DefaultControls.CreateButton(m_Res);
            var b = Add<Button>(go, parent);
            Fonts(go);
            var t = go.GetComponentInChildren<Text>();
            t.text = text;
            t.fontSize = 14;
            go.GetComponent<Image>().color = bg ?? new Color(0.85f, 0.86f, 0.88f);
            b.onClick.AddListener(onClick);
            Size(go, RowH - 2, width >= 0 ? width : 60, width >= 0 ? 0 : 1);
            return b;
        }

        public Dropdown Dropdown(RectTransform parent, IList<string> options, int value, Action<int> onChanged)
        {
            var go = DefaultControls.CreateDropdown(m_Res);
            var d = Add<Dropdown>(go, parent);
            Fonts(go);
            d.ClearOptions();
            var list = new List<Dropdown.OptionData>();
            foreach (var o in options) list.Add(new Dropdown.OptionData(o));
            d.AddOptions(list);
            d.SetValueWithoutNotify(Mathf.Clamp(value, 0, Mathf.Max(0, options.Count - 1)));
            d.captionText.fontSize = 14;
            d.itemText.fontSize = 14;
            // 选项较多时下拉框加高
            var tpl = d.template;
            tpl.sizeDelta = new Vector2(tpl.sizeDelta.x, Mathf.Min(300, options.Count * 22 + 8));
            d.onValueChanged.AddListener(v => onChanged(v));
            Size(go, RowH - 2, -1, 1);
            return d;
        }

        /// <summary>滑条 + 数值显示；step &gt; 0 时按步长取整</summary>
        public Slider Slider(RectTransform parent, float min, float max, float value, float step, string format, Action<float> onChanged)
        {
            var go = DefaultControls.CreateSlider(m_Res);
            var s = Add<Slider>(go, parent);
            s.minValue = min;
            s.maxValue = max;
            s.SetValueWithoutNotify(value);
            Size(go, 20, -1, 1);
            var lbl = Label(parent, Format(value, format), 14, TextColor, 52, TextAnchor.MiddleRight);
            s.onValueChanged.AddListener(v =>
            {
                if (step > 0)
                {
                    float q = Mathf.Round(v / step) * step;
                    if (Mathf.Abs(q - v) > 1e-4f)
                    {
                        s.SetValueWithoutNotify(q);
                        v = q;
                    }
                }
                lbl.text = Format(v, format);
                onChanged(v);
            });
            return s;
        }

        static string Format(float v, string f) => string.IsNullOrEmpty(f) ? v.ToString("0.##") : string.Format(f, v);

        /// <summary>数字加减控件：[−] 值 [+]，返回中间的数值文本</summary>
        public Text Stepper(RectTransform parent, string valueText, Action onMinus, Action onPlus)
        {
            Button(parent, "−", () => onMinus(), 34);
            var t = Label(parent, valueText, 15, TextColor, 70, TextAnchor.MiddleCenter);
            var bg = t.gameObject.AddComponent<Outline>();
            bg.effectColor = new Color(1, 1, 1, 0.08f);
            Button(parent, "+", () => onPlus(), 34);
            return t;
        }

        public Toggle Toggle(RectTransform parent, string label, bool value, Action<bool> onChanged)
        {
            var go = DefaultControls.CreateToggle(m_Res);
            var tg = Add<Toggle>(go, parent);
            Fonts(go);
            var t = go.GetComponentInChildren<Text>();
            t.text = label;
            t.color = TextColor;
            t.fontSize = 14;
            tg.SetIsOnWithoutNotify(value);
            tg.onValueChanged.AddListener(v => onChanged(v));
            Size(go, RowH - 4, -1, 1);
            return tg;
        }

        /// <summary>数字输入框：回车或失去焦点时提交；输入无效时恢复原值</summary>
        public InputField NumberField(RectTransform parent, float value, Action<float> onSubmit, float width = -1)
        {
            var go = DefaultControls.CreateInputField(m_Res);
            var f = Add<InputField>(go, parent);
            Fonts(go);
            f.contentType = InputField.ContentType.DecimalNumber;
            f.textComponent.fontSize = 14;
            f.textComponent.alignment = TextAnchor.MiddleCenter;
            if (f.placeholder is Text ph) ph.text = "";
            f.SetTextWithoutNotify(FormatNumber(value));
            f.onEndEdit.AddListener(s =>
            {
                if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v)) onSubmit(v);
                else f.SetTextWithoutNotify(FormatNumber(value));
            });
            Size(go, RowH - 2, width >= 0 ? width : 60, width >= 0 ? 0 : 1);
            return f;
        }

        public static string FormatNumber(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        public static void SetNumber(InputField f, float v)
        {
            if (f != null && !f.isFocused) f.SetTextWithoutNotify(FormatNumber(v));
        }

        /// <summary>鼠标移入/移出回调（不拦截滚轮，面板仍可滚动）</summary>
        public static void OnHover(Component target, Action<bool> callback)
        {
            var h = target.gameObject.AddComponent<HoverHandler>();
            h.callback = callback;
        }

        public RectTransform Space(RectTransform parent, float h)
        {
            var go = new GameObject("Space", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Size(go, h);
            return (RectTransform)go.transform;
        }

        /// <summary>文本输入框：回车或失去焦点时提交</summary>
        public InputField TextField(RectTransform parent, string value, Action<string> onSubmit, float width = -1)
        {
            var go = DefaultControls.CreateInputField(m_Res);
            var f = Add<InputField>(go, parent);
            Fonts(go);
            f.textComponent.fontSize = 14;
            if (f.placeholder is Text ph) ph.text = "";
            f.SetTextWithoutNotify(value);
            f.onEndEdit.AddListener(s => onSubmit(s));
            Size(go, RowH - 2, width >= 0 ? width : 60, width >= 0 ? 0 : 1);
            return f;
        }

        /// <summary>纯色块按钮（色盘格子）</summary>
        public Button Swatch(RectTransform parent, Color color, float size, UnityAction onClick)
        {
            var go = new GameObject("Swatch", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = color;
            var b = go.GetComponent<Button>();
            b.onClick.AddListener(onClick);
            Size(go, size, size, 0);
            return b;
        }

        /// <summary>空的容器面板，可选竖向/横向排列</summary>
        public static RectTransform Panel(RectTransform parent, string name, Color bg, bool vertical, int padding = 8, float spacing = 6)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = bg;
            HorizontalOrVerticalLayoutGroup g = vertical ? go.AddComponent<VerticalLayoutGroup>() : (HorizontalOrVerticalLayoutGroup)go.AddComponent<HorizontalLayoutGroup>();
            g.padding = new RectOffset(padding, padding, padding, padding);
            g.spacing = spacing;
            g.childControlWidth = g.childControlHeight = true;
            g.childForceExpandWidth = vertical;
            g.childForceExpandHeight = !vertical;
            g.childAlignment = vertical ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft;
            return (RectTransform)go.transform;
        }

        /// <summary>按锚点铺满父节点的指定区域（0~1）</summary>
        public static void Anchor(RectTransform rt, float xMin, float yMin, float xMax, float yMax)
        {
            rt.anchorMin = new Vector2(xMin, yMin);
            rt.anchorMax = new Vector2(xMax, yMax);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        public static void SetSize(Component c, float height, float width = -1, float flex = -1) => Size(c.gameObject, height, width, flex);
    }

    /// <summary>只处理鼠标移入/移出的组件</summary>
    public class HoverHandler : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<bool> callback;
        public void OnPointerEnter(PointerEventData e) => callback?.Invoke(true);
        public void OnPointerExit(PointerEventData e) => callback?.Invoke(false);
        void OnDisable() => callback?.Invoke(false);
    }
}
