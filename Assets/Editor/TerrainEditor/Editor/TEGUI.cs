using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>编辑器通用样式与绘制工具</summary>
    public static class TEGUI
    {
        // ------------------------------------------------------------ 颜色
        public static readonly Color ColIgnore = new Color(0.26f, 0.26f, 0.26f);
        public static readonly Color ColEmpty = new Color(0.07f, 0.07f, 0.09f);
        public static readonly Color ColNotEmpty = new Color(0.55f, 0.45f, 0.75f);
        public static readonly Color ColIs = new Color(0.18f, 0.55f, 0.28f);
        public static readonly Color ColNot = new Color(0.68f, 0.2f, 0.2f);
        public static readonly Color ColSelect = new Color(1f, 0.85f, 0.1f);
        public static readonly Color ColMulti = new Color(0.2f, 0.85f, 1f);
        public static readonly Color ColCenter = new Color(1f, 0.55f, 0.1f);
        public static readonly Color ColBorder = new Color(0.08f, 0.08f, 0.08f);
        public static readonly Color ColSet = new Color(0.25f, 0.45f, 0.8f);
        public static readonly Color ColHeaderBg = new Color(0f, 0f, 0f, 0.18f);
        public static readonly Color ColRowSel = new Color(0.24f, 0.48f, 0.9f, 0.45f);
        public static readonly Color ColRowHover = new Color(1f, 1f, 1f, 0.05f);
        public static readonly Color ColError = new Color(1f, 0.35f, 0.3f);
        public static readonly Color ColWarn = new Color(1f, 0.8f, 0.3f);
        public static readonly Color ColOk = new Color(0.45f, 0.9f, 0.45f);

        public static readonly Color[] SlotColors =
        {
            new Color(0.35f, 0.75f, 0.3f), // 地形
            new Color(0.85f, 0.65f, 0.35f), // 地砖
            new Color(0.85f, 0.35f, 0.6f), // 地毯
            new Color(0.35f, 0.6f, 0.95f), // 家具
        };

        // ------------------------------------------------------------ 样式（懒加载）
        static GUIStyle s_Center, s_CenterSmall, s_CellText, s_CellTag, s_Bold, s_Header, s_Chip, s_RichLabel, s_SmallGray,
            s_BigTitle, s_IconLabel, s_ToolbarBtn, s_WrapLabel;

        public static GUIStyle CenterLabel => s_Center ??= new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true };
        public static GUIStyle CenterSmall => s_CenterSmall ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true };

        public static GUIStyle CellText => s_CellText ??= new GUIStyle(EditorStyles.miniLabel)
        {
            alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true, fontSize = 10, clipping = TextClipping.Clip,
            normal = { textColor = Color.white },
        };

        public static GUIStyle CellTag => s_CellTag ??= new GUIStyle(EditorStyles.miniLabel)
        {
            fontSize = 9, padding = new RectOffset(2, 2, 0, 0), normal = { textColor = new Color(1, 1, 1, 0.85f) },
        };

        public static GUIStyle Bold => s_Bold ??= new GUIStyle(EditorStyles.boldLabel) { richText = true };
        public static GUIStyle Header => s_Header ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 13, richText = true };
        public static GUIStyle BigTitle => s_BigTitle ??= new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, richText = true };
        public static GUIStyle RichLabel => s_RichLabel ??= new GUIStyle(EditorStyles.label) { richText = true, wordWrap = false };
        public static GUIStyle WrapLabel => s_WrapLabel ??= new GUIStyle(EditorStyles.label) { richText = true, wordWrap = true };

        public static GUIStyle SmallGray => s_SmallGray ??= new GUIStyle(EditorStyles.miniLabel)
        {
            richText = true, wordWrap = true, normal = { textColor = new Color(0.65f, 0.65f, 0.65f) },
        };

        public static GUIStyle Chip => s_Chip ??= new GUIStyle(EditorStyles.miniButton)
        {
            richText = true, fixedHeight = 20, padding = new RectOffset(6, 6, 2, 2), alignment = TextAnchor.MiddleLeft,
        };

        public static GUIStyle IconLabel => s_IconLabel ??= new GUIStyle(EditorStyles.miniLabel)
        {
            alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip, fontSize = 9,
        };

        public static GUIStyle ToolbarBtn => s_ToolbarBtn ??= new GUIStyle(EditorStyles.toolbarButton) { richText = true };

        // ------------------------------------------------------------ 绘制

        public static void DrawBorder(Rect r, Color c, float w = 1f)
        {
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, w), c);
            EditorGUI.DrawRect(new Rect(r.x, r.yMax - w, r.width, w), c);
            EditorGUI.DrawRect(new Rect(r.x, r.y, w, r.height), c);
            EditorGUI.DrawRect(new Rect(r.xMax - w, r.y, w, r.height), c);
        }

        public static void Separator(float space = 4)
        {
            GUILayout.Space(space);
            var r = GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.35f));
            GUILayout.Space(space);
        }

        public static void SectionHeader(string title, string hint = null)
        {
            GUILayout.Space(6);
            var r = GUILayoutUtility.GetRect(10, 22, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(r, ColHeaderBg);
            EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), ColSelect);
            GUI.Label(new Rect(r.x + 8, r.y + 2, r.width - 8, r.height), title, Header);
            if (!string.IsNullOrEmpty(hint))
            {
                var size = SmallGray.CalcSize(new GUIContent(hint));
                GUI.Label(new Rect(r.xMax - size.x - 6, r.y + 4, size.x, r.height), hint, SmallGray);
            }
            GUILayout.Space(2);
        }

        public static void DrawIcon(Rect r, Texture tex, string fallbackText = null)
        {
            if (tex != null)
            {
                GUI.DrawTexture(r, tex, ScaleMode.ScaleToFit);
            }
            else
            {
                EditorGUI.DrawRect(r, new Color(0.15f, 0.15f, 0.15f));
                if (!string.IsNullOrEmpty(fallbackText)) GUI.Label(r, fallbackText, CenterSmall);
            }
        }

        public static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        public static string Colored(string s, Color c) => $"<color=#{Hex(c)}>{s}</color>";

        /// <summary>带颜色的小标签按钮（chip），返回 true 表示点击了删除</summary>
        public static bool ChipButton(string text, Color bg, string tooltip = null, float maxWidth = 220)
        {
            var content = new GUIContent(text + "  ×", tooltip);
            var size = Chip.CalcSize(content);
            var r = GUILayoutUtility.GetRect(content, Chip, GUILayout.Width(Mathf.Min(size.x, maxWidth)));
            var old = GUI.backgroundColor;
            GUI.backgroundColor = bg;
            bool click = GUI.Button(r, content, Chip);
            GUI.backgroundColor = old;
            return click;
        }

        public static float ChipWidth(string text, float maxWidth = 220)
        {
            return Mathf.Min(Chip.CalcSize(new GUIContent(text + "  ×")).x, maxWidth) + 4;
        }

        // ------------------------------------------------------------ 条件描述

        public static Color CondColor(CellCondition c)
        {
            switch (c.type)
            {
                case CellCondType.Empty: return ColEmpty;
                case CellCondType.NotEmpty: return ColNotEmpty;
                case CellCondType.Is: return c.HasValues ? ColIs : ColIs * 0.6f;
                case CellCondType.IsNot: return c.HasValues ? ColNot : ColNot * 0.6f;
                default: return ColIgnore;
            }
        }

        public static string FieldShort(MatchField f) => f == MatchField.Id ? "ID" : f == MatchField.Type1 ? "一级" : "二级";
        public static string FieldName(MatchField f) => f == MatchField.Id ? "ID" : f == MatchField.Type1 ? "一级类型" : "二级类型";

        /// <summary>槽位名称（一级类型名称取自资产表“一级类型”页签）</summary>
        public static string[] ScopeNames => new[]
        {
            "同类型槽位", "任意槽位",
            TEDefine.Type1Name(1) + "槽位", TEDefine.Type1Name(2) + "槽位", TEDefine.Type1Name(3) + "槽位", TEDefine.Type1Name(4) + "槽位",
        };

        public static string[] ScopeShort => new[] { "", "任意", TEDefine.Type1Name(1), TEDefine.Type1Name(2), TEDefine.Type1Name(3), TEDefine.Type1Name(4) };

        public static string ValueLabel(TopoDatabase db, MatchField f, int v, bool withName = true)
        {
            switch (f)
            {
                case MatchField.Type1: return $"{v}{(withName ? " " + TEDefine.Type1Name(v) : "")}";
                case MatchField.Type2:
                {
                    if (!withName) return v.ToString();
                    var n = db.assets.Type2Name(v);
                    return n == null ? $"{v}(未定义)" : string.IsNullOrEmpty(n) ? v.ToString() : $"{v} {n}";
                }
                default:
                    if (!withName) return v.ToString();
                    var a = db.GetAsset(v);
                    return a != null ? $"{v} {a.name}" : $"{v}(缺失)";
            }
        }

        static void CollectParts(TopoDatabase db, CellCondition c, List<string> parts, bool withName)
        {
            foreach (var v in c.values) parts.Add(ValueLabel(db, c.field, v, withName));
            if (c.field == MatchField.Id)
                foreach (var s in c.sets) parts.Add("[" + db.SetName(s) + "]");
        }

        /// <summary>格子内简短显示文本</summary>
        public static string CondShort(TopoDatabase db, CellCondition c)
        {
            switch (c.type)
            {
                case CellCondType.Ignore: return "";
                case CellCondType.Empty: return "<b>为空</b>";
                case CellCondType.NotEmpty: return "<b>不为空</b>";
            }
            var parts = new List<string>();
            CollectParts(db, c, parts, false);
            var sb = new StringBuilder();
            sb.Append("<b>").Append(c.type == CellCondType.Is ? "是" : "不是").Append("</b>").Append('\n');
            if (parts.Count == 0) sb.Append("(未填写)");
            else
            {
                sb.Append(parts[0]);
                if (parts.Count > 1) sb.Append($" +{parts.Count - 1}");
            }
            return sb.ToString();
        }

        /// <summary>完整的可读描述（tooltip）</summary>
        public static string CondLong(TopoDatabase db, CellCondition c, bool isCenter)
        {
            string scope = ScopeNames[(int)c.scope];
            string head = isCenter ? "当前格(绘制前,排除自身)" : "该格";
            switch (c.type)
            {
                case CellCondType.Ignore: return "无需判断此格";
                case CellCondType.Empty: return $"{head}[{scope}] 为空";
                case CellCondType.NotEmpty: return $"{head}[{scope}] 不为空";
            }
            var parts = new List<string>();
            CollectParts(db, c, parts, true);
            if (parts.Count == 0) return $"{head}[{scope}]：未填写任何值";
            return c.type == CellCondType.Is
                ? $"{head}[{scope}] 的{FieldName(c.field)} 是 {string.Join(" 或 ", parts)}"
                : $"{head}[{scope}] 的{FieldName(c.field)} 不是 {string.Join(" / ", parts)}";
        }
    }

    /// <summary>简单的流式布局（自动换行），用于 chip 列表</summary>
    public class FlowLayout
    {
        readonly float m_MaxWidth;
        float m_X;
        bool m_Open;

        public FlowLayout(float maxWidth)
        {
            m_MaxWidth = Mathf.Max(100, maxWidth);
        }

        public void Begin()
        {
            EditorGUILayout.BeginHorizontal();
            m_Open = true;
            m_X = 0;
        }

        public void Next(float width)
        {
            if (m_X > 0 && m_X + width > m_MaxWidth)
            {
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                m_X = 0;
            }
            m_X += width;
        }

        public void End()
        {
            if (!m_Open) return;
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            m_Open = false;
        }
    }

    // ==================================================================== 选择弹窗

    public class PickerItem
    {
        public int id;
        public string label;
        public string search;
        public Func<Texture> icon;
        public int category;
        public string tooltip;
    }

    /// <summary>通用搜索选择弹窗（支持单选/多选、图标、分类筛选），选择后立即回调</summary>
    public class PickerPopup : PopupWindowContent
    {
        readonly string m_Title;
        readonly List<PickerItem> m_Items;
        readonly bool m_Multi;
        readonly HashSet<int> m_Selected;
        readonly Action<List<int>> m_OnChanged;
        readonly string[] m_Categories;
        readonly EditorWindow m_Owner;
        string m_Search = "";
        int m_Category; // 0 = 全部
        Vector2 m_Scroll;
        bool m_FocusSearch = true;

        public PickerPopup(string title, List<PickerItem> items, bool multi, IEnumerable<int> selected,
            Action<List<int>> onChanged, string[] categories, EditorWindow owner)
        {
            m_Title = title;
            m_Items = items;
            m_Multi = multi;
            m_Selected = selected != null ? new HashSet<int>(selected) : new HashSet<int>();
            m_OnChanged = onChanged;
            m_Categories = categories;
            m_Owner = owner;
        }

        public static void Show(Rect activator, string title, List<PickerItem> items, bool multi, IEnumerable<int> selected,
            Action<List<int>> onChanged, string[] categories = null, EditorWindow owner = null)
        {
            PopupWindow.Show(activator, new PickerPopup(title, items, multi, selected, onChanged, categories, owner));
        }

        public override Vector2 GetWindowSize() => new Vector2(340, 440);

        public override void OnGUI(Rect rect)
        {
            GUILayout.Label(m_Title + (m_Multi ? "（可多选，点击即生效）" : ""), EditorStyles.boldLabel);
            GUI.SetNextControlName("PickerSearch");
            m_Search = EditorGUILayout.TextField(m_Search, EditorStyles.toolbarSearchField);
            if (m_FocusSearch)
            {
                EditorGUI.FocusTextInControl("PickerSearch");
                m_FocusSearch = false;
            }

            if (m_Categories != null && m_Categories.Length > 1)
                m_Category = GUILayout.Toolbar(m_Category, m_Categories, EditorStyles.miniButton);

            m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
            var lower = m_Search.Trim().ToLowerInvariant();
            int shown = 0;
            foreach (var it in m_Items)
            {
                if (m_Category > 0 && it.category != m_Category) continue;
                if (lower.Length > 0 && !(it.search ?? it.label).ToLowerInvariant().Contains(lower)) continue;
                shown++;
                if (shown > 500) { GUILayout.Label("结果过多，请输入关键字筛选…", EditorStyles.miniLabel); break; }

                var r = GUILayoutUtility.GetRect(10, 26, GUILayout.ExpandWidth(true));
                bool sel = m_Selected.Contains(it.id);
                if (sel) EditorGUI.DrawRect(r, TEGUI.ColRowSel);
                else if (r.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(r, TEGUI.ColRowHover);

                float x = r.x + 2;
                if (m_Multi)
                {
                    GUI.Toggle(new Rect(x, r.y + 5, 16, 16), sel, GUIContent.none);
                    x += 18;
                }
                if (it.icon != null)
                {
                    TEGUI.DrawIcon(new Rect(x, r.y + 1, 24, 24), it.icon());
                    x += 28;
                }
                GUI.Label(new Rect(x, r.y + 4, r.xMax - x, 18), new GUIContent(it.label, it.tooltip));

                if (Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition))
                {
                    if (m_Multi)
                    {
                        if (!m_Selected.Remove(it.id)) m_Selected.Add(it.id);
                        m_OnChanged?.Invoke(new List<int>(m_Selected));
                    }
                    else
                    {
                        m_OnChanged?.Invoke(new List<int> { it.id });
                        editorWindow.Close();
                    }
                    m_Owner?.Repaint();
                    Event.current.Use();
                }
            }
            if (shown == 0) GUILayout.Label("没有匹配项", EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndScrollView();

            if (m_Multi)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label($"已选 {m_Selected.Count} 项", EditorStyles.miniLabel);
                if (GUILayout.Button("清空", EditorStyles.miniButton, GUILayout.Width(50)))
                {
                    m_Selected.Clear();
                    m_OnChanged?.Invoke(new List<int>());
                    m_Owner?.Repaint();
                }
                if (GUILayout.Button("完成", EditorStyles.miniButton, GUILayout.Width(50))) editorWindow.Close();
                EditorGUILayout.EndHorizontal();
            }

            if (Event.current.type == EventType.MouseMove) editorWindow.Repaint();
        }

        // ------------------------------------------------------------ 常用数据源

        /// <summary>按一级类型分类：全部 / 1 / 2 / 3 / 4</summary>
        public static string[] AssetCategories => new[] { "全部", TEDefine.Type1Name(1), TEDefine.Type1Name(2), TEDefine.Type1Name(3), TEDefine.Type1Name(4) };

        /// <summary>二级类型（来自资产表“二级类型”页签），按所属一级类型分类</summary>
        public static List<PickerItem> Type2Items()
        {
            var db = TEDB.DB;
            var list = new List<PickerItem>();
            foreach (var t in db.assets.type2Defs)
            {
                list.Add(new PickerItem
                {
                    id = t.id,
                    label = $"{t.id}  {t.name}   <{TEDefine.Type1Name(t.type1)}>",
                    search = $"{t.id} {t.name} {TEDefine.Type1Name(t.type1)} {t.desc}",
                    category = t.type1,
                    tooltip = t.desc,
                });
            }
            return list;
        }

        public static List<PickerItem> AssetItems()
        {
            var db = TEDB.DB;
            var list = new List<PickerItem>();
            foreach (var r in db.assets.rows)
            {
                var row = r;
                list.Add(new PickerItem
                {
                    id = row.id,
                    label = $"{row.id}  {row.name}   <{TEDefine.Type1Name(row.type1)} / {TEDB.Type2Label(row.type2)}>",
                    search = $"{row.id} {row.name} {TEDefine.Type1Name(row.type1)} {TEDB.Type2Label(row.type2)}",
                    icon = () => TEDB.GetAssetIcon(row),
                    category = row.type1,
                    tooltip = row.modelPath,
                });
            }
            return list;
        }

        public static List<PickerItem> SetItems(bool includeSelf)
        {
            var db = TEDB.DB;
            var list = new List<PickerItem>();
            if (includeSelf)
                list.Add(new PickerItem { id = CollectionsData.SelfSetId, label = "★ 自身ID（当前绘制物体；执行变体时为变体ID）", search = "自身 self 变体" });
            foreach (var c in db.collections.collections)
            {
                var names = new List<string>();
                foreach (var id in c.ids) names.Add(TEDB.AssetLabel(id));
                list.Add(new PickerItem
                {
                    id = c.id,
                    label = $"[{c.id}] {c.name}  ({c.ids.Count}个)",
                    search = $"{c.id} {c.name}",
                    tooltip = string.Join("\n", names),
                });
            }
            return list;
        }

        public static List<PickerItem> PrefabItems()
        {
            var list = new List<PickerItem>();
            foreach (var p in TEDB.DB.prefabs.prefabs)
            {
                var pe = p;
                list.Add(new PickerItem
                {
                    id = pe.prefabId,
                    label = $"{pe.prefabId}  {pe.name}",
                    search = $"{pe.prefabId} {pe.name} {pe.path}",
                    icon = () =>
                    {
                        var go = TEDB.LoadPrefab(pe.path);
                        return go != null ? AssetPreview.GetAssetPreview(go) ?? AssetPreview.GetMiniThumbnail(go) : null;
                    },
                    tooltip = pe.path,
                });
            }
            return list;
        }

        public static List<PickerItem> TopologyItems()
        {
            var list = new List<PickerItem> { new PickerItem { id = 0, label = "0  无拓扑（直接使用模型路径）", search = "0 无" } };
            foreach (var t in TEDB.DB.topologies)
                list.Add(new PickerItem { id = t.topologyId, label = $"{t.topologyId}  {t.name}", search = $"{t.topologyId} {t.name}" });
            return list;
        }
    }
}
