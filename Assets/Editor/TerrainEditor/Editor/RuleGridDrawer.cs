using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>规则格子选择状态</summary>
    [Serializable]
    public class RuleGridSelection
    {
        public List<int> selected = new List<int>();
        public int primary = -1;

        public bool Contains(int i) => selected.Contains(i);
        public int Count => selected.Count;

        public void Clear()
        {
            selected.Clear();
            primary = -1;
        }

        public void Set(int i)
        {
            selected.Clear();
            selected.Add(i);
            primary = i;
        }

        public void Toggle(int i)
        {
            if (selected.Remove(i))
            {
                if (primary == i) primary = selected.Count > 0 ? selected[selected.Count - 1] : -1;
            }
            else
            {
                selected.Add(i);
                primary = i;
            }
        }

        public void Add(int i)
        {
            if (!selected.Contains(i)) selected.Add(i);
            primary = i;
        }
    }

    /// <summary>绘制 上层/当前层/下层 三个 3x3 格子</summary>
    public static class RuleGridDrawer
    {
        /// <summary>从左到右：上层、当前层、下层</summary>
        public static readonly int[] LayerOrder = { 1, 0, -1 };
        public static readonly string[] LayerTitles = { "上层", "当前层", "下层" };

        const float Gap = 24f;
        const float TitleH = 20f;
        const float Pad = 4f;

        public static Vector2 CalcSize(float cs) => new Vector2(3 * (cs * 3 + Pad * 2) + 2 * Gap, TitleH + cs * 3 + Pad * 2);

        /// <summary>
        /// 可编辑的规则网格。onContext(index) 右键回调。
        /// inherited：从父规则继承的条件（非 null 的格子显示继承的条件，带锁，不能选中修改）
        /// </summary>
        public static void DrawEditable(TopoRule rule, RuleGridSelection sel, TopoDatabase db, float cs,
            Action<int> onContext, Action onSelectionChanged, CellCondition[] inherited = null)
        {
            var size = CalcSize(cs);
            var area = GUILayoutUtility.GetRect(size.x, size.y, GUILayout.ExpandWidth(false));
            var e = Event.current;
            bool clicked = false;
            int contextIdx = -1;

            for (int li = 0; li < 3; li++)
            {
                int dy = LayerOrder[li];
                float gx = area.x + li * (cs * 3 + Pad * 2 + Gap);
                var titleRect = new Rect(gx, area.y, cs * 3 + Pad * 2, TitleH);
                GUI.Label(titleRect, dy == 0 ? TEGUI.Colored(LayerTitles[li], TEGUI.ColCenter) : LayerTitles[li],
                    new GUIStyle(dy == 0 ? TEGUI.Header : TEGUI.Bold) { alignment = TextAnchor.MiddleCenter });

                float ox = gx + Pad, oy = area.y + TitleH + Pad;
                EditorGUI.DrawRect(new Rect(ox - 2, oy - 2, cs * 3 + 4, cs * 3 + 4), new Color(0, 0, 0, 0.35f));

                for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                {
                    int dx = col - 1, dz = 1 - row;
                    int idx = TopoGrid.Index(dx, dy, dz);
                    var r = new Rect(ox + col * cs + 1, oy + row * cs + 1, cs - 2, cs - 2);
                    var locked = inherited?[idx];
                    DrawCell(r, locked ?? rule.cells[idx], idx, sel, db);
                    if (locked != null)
                    {
                        // 继承自父规则：变暗 + 锁，不能选中
                        EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.35f));
                        GUI.Label(new Rect(r.xMax - 16, r.yMax - 16, 16, 16), new GUIContent("🔒", "继承自父规则，只能在父规则中修改"), TEGUI.CellTag);
                        continue;
                    }

                    if (e.type == EventType.MouseDown && r.Contains(e.mousePosition))
                    {
                        if (e.button == 0)
                        {
                            if (EditorGUI.actionKey) sel.Toggle(idx);
                            else if (e.shift) sel.Add(idx);
                            else sel.Set(idx);
                            clicked = true;
                        }
                        else if (e.button == 1)
                        {
                            if (!sel.Contains(idx)) sel.Set(idx);
                            clicked = true;
                            contextIdx = idx;
                        }
                    }
                }
            }

            if (clicked)
            {
                // 选择变化会改变下方面板的控件结构，结束本帧GUI避免布局错乱
                GUI.FocusControl(null);
                e.Use();
                onSelectionChanged?.Invoke();
                if (contextIdx >= 0) onContext?.Invoke(contextIdx);
                GUIUtility.ExitGUI();
            }
        }

        static void DrawCell(Rect r, CellCondition c, int idx, RuleGridSelection sel, TopoDatabase db)
        {
            bool isCenter = idx == TopoGrid.CenterIndex;
            EditorGUI.DrawRect(r, TEGUI.CondColor(c));

            if (c.type == CellCondType.Ignore)
            {
                GUI.Label(r, TEGUI.Colored("·", new Color(1, 1, 1, 0.3f)), TEGUI.CenterLabel);
            }
            else
            {
                // ID 模式显示第一个ID的图标
                if (c.IsMatch && c.field == MatchField.Id && c.values.Count > 0)
                {
                    var tex = TEDB.GetAssetIcon(c.values[0]);
                    if (tex != null)
                    {
                        float s = r.width * 0.55f;
                        var old = GUI.color;
                        GUI.color = new Color(1, 1, 1, 0.45f);
                        GUI.DrawTexture(new Rect(r.center.x - s / 2, r.center.y - s / 2, s, s), tex, ScaleMode.ScaleToFit);
                        GUI.color = old;
                    }
                }

                GUI.Label(new Rect(r.x + 1, r.y + 8, r.width - 2, r.height - 14), TEGUI.CondShort(db, c), TEGUI.CellText);

                if (c.IsMatch)
                    GUI.Label(new Rect(r.x, r.y, 30, 12), TEGUI.FieldShort(c.field), TEGUI.CellTag);
                if (c.scope != SlotScope.SameType)
                {
                    var tag = TEGUI.ScopeShort[(int)c.scope];
                    var sz = TEGUI.CellTag.CalcSize(new GUIContent(tag));
                    EditorGUI.DrawRect(new Rect(r.xMax - sz.x - 1, r.yMax - 12, sz.x, 12), new Color(0, 0, 0, 0.45f));
                    GUI.Label(new Rect(r.xMax - sz.x - 1, r.yMax - 13, sz.x, 12), tag, TEGUI.CellTag);
                }
                if (c.IsMatch && c.field == MatchField.Id && c.sets.Count > 0)
                {
                    var sr = new Rect(r.xMax - 13, r.y + 1, 12, 12);
                    EditorGUI.DrawRect(sr, TEGUI.ColSet);
                    GUI.Label(sr, "集", TEGUI.CellTag);
                }
            }

            if (isCenter)
            {
                TEGUI.DrawBorder(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), TEGUI.ColCenter, 2);
                GUI.Label(new Rect(r.x + 2, r.yMax - 13, 40, 12), TEGUI.Colored("★当前", TEGUI.ColCenter), new GUIStyle(TEGUI.CellTag) { richText = true });
            }

            if (sel.primary == idx) TEGUI.DrawBorder(new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2), TEGUI.ColSelect, 3);
            else if (sel.Contains(idx)) TEGUI.DrawBorder(r, TEGUI.ColMulti, 2);
            else TEGUI.DrawBorder(r, TEGUI.ColBorder, 1);

            GUI.Label(r, new GUIContent("", TopoGrid.CellName(idx) + "\n" + TEGUI.CondLong(db, c, isCenter)));
        }

        // ------------------------------------------------------------ 迷你变换预览

        static readonly int[] s_Inv = new int[TopoGrid.CellCount];
        static readonly CellCondition s_IgnoreCell = new CellCondition();

        public static Vector2 MiniSize(float cs) => new Vector2(3 * cs * 3 + 2 * 4, cs * 3);

        /// <summary>
        /// 绘制规则在某个变换下的实际判定样子（只读）。
        /// inherited：子规则继承的条件，保持父规则的方向不变换（子规则在这些格子上的条件不生效）
        /// </summary>
        public static void DrawMini(Rect area, TopoRule rule, GridTransform t, float cs, CellCondition[] inherited = null)
        {
            for (int o = 0; o < TopoGrid.CellCount; o++) s_Inv[TopoGrid.Index(t.Apply(TopoGrid.Offset(o)))] = o;

            for (int li = 0; li < 3; li++)
            {
                int dy = LayerOrder[li];
                float ox = area.x + li * (cs * 3 + 4);
                EditorGUI.DrawRect(new Rect(ox - 1, area.y - 1, cs * 3 + 2, cs * 3 + 2), new Color(0, 0, 0, 0.5f));
                for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                {
                    int dx = col - 1, dz = 1 - row;
                    int viewIdx = TopoGrid.Index(dx, dy, dz);
                    int src = s_Inv[viewIdx];
                    var c = inherited?[viewIdx] ?? (inherited?[src] != null ? s_IgnoreCell : rule.cells[src]);
                    var r = new Rect(ox + col * cs, area.y + row * cs, cs - 1, cs - 1);
                    EditorGUI.DrawRect(r, TEGUI.CondColor(c));
                    if (viewIdx == TopoGrid.CenterIndex)
                    {
                        TEGUI.DrawBorder(r, TEGUI.ColCenter, 1);
                        string arrow = t.rot == 0 ? "↑" : t.rot == 1 ? "→" : t.rot == 2 ? "↓" : "←";
                        GUI.Label(new Rect(r.x - 3, r.y - 3, r.width + 6, r.height + 6), arrow, new GUIStyle(TEGUI.CellTag) { alignment = TextAnchor.MiddleCenter, fontSize = 8 });
                    }
                }
            }
        }
    }

    /// <summary>格子条件编辑面板</summary>
    public static class CellConditionGUI
    {
        static readonly string[] s_TypeNames = { "无需判断", "为空", "不为空", "是", "不是" };
        static readonly string[] s_FieldNames = { "ID", "一级类型", "二级类型" };

        /// <summary>剪贴板</summary>
        public static CellCondition Clipboard;

        public static void Copy(CellCondition c)
        {
            Clipboard = c.Clone();
            EditorGUIUtility.systemCopyBuffer = "TECELL:" + JsonUtility.ToJson(c);
        }

        public static CellCondition GetClipboard()
        {
            var buf = EditorGUIUtility.systemCopyBuffer;
            if (!string.IsNullOrEmpty(buf) && buf.StartsWith("TECELL:"))
            {
                try
                {
                    var c = JsonUtility.FromJson<CellCondition>(buf.Substring(7));
                    c.Sanitize();
                    return c;
                }
                catch
                {
                    // ignore
                }
            }
            return Clipboard;
        }

        /// <summary>把主选格子的配置同步到所有选中格子</summary>
        public static void SyncSelection(TopoRule rule, RuleGridSelection sel)
        {
            if (sel.primary < 0 || sel.Count <= 1) return;
            var src = rule.cells[sel.primary];
            foreach (var i in sel.selected)
                if (i != sel.primary) rule.cells[i].CopyFrom(src);
        }

        static void SetType(CellCondition c, CellCondType type)
        {
            bool keep = c.IsMatch && (type == CellCondType.Is || type == CellCondType.IsNot);
            c.type = type;
            if (!keep) c.ClearValues();
        }

        public static void Draw(TopoRule rule, RuleGridSelection sel, TopoDatabase db, EditorWindow owner, float width)
        {
            if (sel.primary < 0 || sel.primary >= rule.cells.Count) return;

            var c = rule.cells[sel.primary];
            const float lw = 36;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            GUILayout.Label($"<b>{TopoGrid.CellName(sel.primary)}</b>" + (sel.Count > 1 ? TEGUI.Colored($"   已选 {sel.Count} 格", TEGUI.ColMulti) : ""), TEGUI.RichLabel);

            // 判定类型
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("判定", GUILayout.Width(lw));
            var newType = (CellCondType)GUILayout.Toolbar((int)c.type, s_TypeNames, GUILayout.Height(22), GUILayout.MaxWidth(380));
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            if (newType != c.type)
            {
                SetType(c, newType);
                SyncSelection(rule, sel);
                GUIUtility.ExitGUI();
            }

            if (c.type != CellCondType.Ignore)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label(new GUIContent("槽位", "检查格子中哪个槽位的内容（地形/地砖/地毯/家具）。\n当前格判断的是绘制前的内容，自动排除自身所在槽位。"), GUILayout.Width(lw));
                var ns = (SlotScope)EditorGUILayout.Popup((int)c.scope, TEGUI.ScopeNames, GUILayout.Width(120));
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                if (ns != c.scope)
                {
                    c.scope = ns;
                    SyncSelection(rule, sel);
                }
            }

            if (c.IsMatch)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Label("字段", GUILayout.Width(lw));
                var nf = (MatchField)GUILayout.Toolbar((int)c.field, s_FieldNames, GUILayout.Width(240));
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndHorizontal();
                if (nf != c.field)
                {
                    if (!c.HasValues || EditorUtility.DisplayDialog("切换字段", "切换字段会清空已填写的值，是否继续？", "继续", "取消"))
                    {
                        c.field = nf;
                        c.ClearValues();
                        SyncSelection(rule, sel);
                    }
                    GUIUtility.ExitGUI();
                }

                DrawValues(rule, sel, db, c, owner, width, lw);
            }
            EditorGUILayout.EndVertical();
        }

        static void DrawValues(TopoRule rule, RuleGridSelection sel, TopoDatabase db, CellCondition c, EditorWindow owner, float width, float lw)
        {
            var color = c.type == CellCondType.Is ? TEGUI.ColIs : TEGUI.ColNot;

            EditorGUILayout.BeginHorizontal();
            GUILayout.Label("值", GUILayout.Width(lw));
            switch (c.field)
            {
                case MatchField.Id:
                {
                    var r = GUILayoutUtility.GetRect(new GUIContent("+ 选择ID"), EditorStyles.miniButtonLeft, GUILayout.Width(70));
                    if (GUI.Button(r, "+ 选择ID", EditorStyles.miniButtonLeft))
                    {
                        var target = c.values;
                        PickerPopup.Show(r, "选择物体ID", PickerPopup.AssetItems(), true, c.values, list =>
                        {
                            target.Clear();
                            target.AddRange(list);
                            SyncSelection(rule, sel);
                        }, PickerPopup.AssetCategories, owner);
                    }
                    var r2 = GUILayoutUtility.GetRect(new GUIContent("+ 物体集合"), EditorStyles.miniButtonRight, GUILayout.Width(70));
                    if (GUI.Button(r2, "+ 物体集合", EditorStyles.miniButtonRight))
                    {
                        var target = c.sets;
                        PickerPopup.Show(r2, "选择物体集合", PickerPopup.SetItems(true), true, c.sets, list =>
                        {
                            target.Clear();
                            target.AddRange(list);
                            SyncSelection(rule, sel);
                        }, null, owner);
                    }
                    break;
                }
                case MatchField.Type1:
                {
                    for (int t = 1; t <= TEDefine.SlotCount; t++)
                    {
                        bool on = c.values.Contains(t);
                        bool non = GUILayout.Toggle(on, $"{t} {TEDefine.Type1Name(t)}", EditorStyles.miniButton, GUILayout.Width(62));
                        if (non != on)
                        {
                            if (non) c.values.Add(t);
                            else c.values.Remove(t);
                            SyncSelection(rule, sel);
                            GUIUtility.ExitGUI();
                        }
                    }
                    break;
                }
                case MatchField.Type2:
                {
                    var r = GUILayoutUtility.GetRect(new GUIContent("+ 选择"), EditorStyles.miniButton, GUILayout.Width(56));
                    if (GUI.Button(r, "+ 选择", EditorStyles.miniButton))
                    {
                        var target = c.values;
                        PickerPopup.Show(r, "选择二级类型", PickerPopup.Type2Items(), true, c.values, list =>
                        {
                            target.Clear();
                            target.AddRange(list);
                            SyncSelection(rule, sel);
                        }, PickerPopup.AssetCategories, owner);
                    }
                    break;
                }
            }
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();

            // 值 chip（Type1 已用开关表示）
            if (c.field == MatchField.Type1) return;
            int total = c.values.Count + (c.field == MatchField.Id ? c.sets.Count : 0);
            if (total == 0) return;

            var flow = new FlowLayout(width - 20);
            flow.Begin();
            GUILayout.Space(lw + 4);
            for (int i = 0; i < c.values.Count; i++)
            {
                string label = TEGUI.ValueLabel(db, c.field, c.values[i]);
                bool missing = c.field == MatchField.Id && db.GetAsset(c.values[i]) == null;
                flow.Next(TEGUI.ChipWidth(label));
                if (TEGUI.ChipButton(label, missing ? Color.red : color * 1.6f, missing ? "资产表中不存在此ID" : null))
                {
                    c.values.RemoveAt(i);
                    SyncSelection(rule, sel);
                    GUIUtility.ExitGUI();
                }
            }
            if (c.field == MatchField.Id)
            {
                for (int i = 0; i < c.sets.Count; i++)
                {
                    string label = "集合[" + db.SetName(c.sets[i]) + "]";
                    flow.Next(TEGUI.ChipWidth(label));
                    if (TEGUI.ChipButton(label, db.SetExists(c.sets[i]) ? TEGUI.ColSet * 1.6f : Color.red))
                    {
                        c.sets.RemoveAt(i);
                        SyncSelection(rule, sel);
                        GUIUtility.ExitGUI();
                    }
                }
            }
            flow.End();
        }

        public static void PasteToSelection(TopoRule rule, RuleGridSelection sel)
        {
            var clip = GetClipboard();
            if (clip == null) return;
            foreach (var i in sel.selected) rule.cells[i].CopyFrom(clip);
        }

        public static void ResetSelection(TopoRule rule, RuleGridSelection sel)
        {
            foreach (var i in sel.selected) rule.cells[i].Reset();
        }

        public static void SetSelectionType(TopoRule rule, RuleGridSelection sel, CellCondType type)
        {
            foreach (var i in sel.selected) SetType(rule.cells[i], type);
        }

        /// <summary>设为 是/不是 自身ID</summary>
        public static void QuickSelf(TopoRule rule, RuleGridSelection sel, bool isList)
        {
            var type = isList ? CellCondType.Is : CellCondType.IsNot;
            foreach (var i in sel.selected)
            {
                var c = rule.cells[i];
                if (c.type != type || c.field != MatchField.Id)
                {
                    c.Reset();
                    c.type = type;
                    c.field = MatchField.Id;
                }
                if (!c.sets.Contains(CollectionsData.SelfSetId)) c.sets.Add(CollectionsData.SelfSetId);
            }
        }
    }
}
