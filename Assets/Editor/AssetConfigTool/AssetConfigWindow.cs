using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CaptureTools;
using TerrainEditor;
using TerrainEditor.EditorTools;
using UnityEditor;
using UnityEngine;

namespace AssetConfigTools
{
    /// <summary>
    /// 资产配表工具：拖入 Prefab → 自动填好 ID（顺延）、模型路径、图标路径（Icon_Prefab名）、占据空间（按模型包围盒）、
    /// 一级类型 4 / 二级类型 401 → 按需填写名称、修改 → 一键写入资产表（AssetTable.xlsx）。
    /// </summary>
    public class AssetConfigWindow : EditorWindow
    {
        [Serializable]
        class PendingRow
        {
            public GameObject prefab;
            public int id;
            public string name = "";
            public int type1 = DefaultType1;
            public int type2 = DefaultType2;
            public int stack = AssetRow.DefaultStack;
            public bool hasOccupy;
            public Vector3 center;
            public Vector3 size;
            public string iconPath = "";
        }

        const int DefaultType1 = 4;
        const int DefaultType2 = 401;
        const string Tag = "[资产配表]";

        [SerializeField] List<PendingRow> m_Rows = new List<PendingRow>();
        [SerializeField] CaptureView m_IconView = CaptureView.Oblique;
        Vector2 m_Scroll;
        string m_Message = "";
        bool m_MessageError;

        static readonly string[] s_ViewNames = { "正面", "顶视图", "斜视图" };
        static readonly float[] W = { 48, 84, 150, 96, 130, 72, 230, 0, 0, 26 };

        // ================================================================== 打开

        [MenuItem("Tools/拓扑地形编辑器/资产配表工具", priority = 3)]
        public static AssetConfigWindow Open()
        {
            var w = GetWindow<AssetConfigWindow>();
            w.titleContent = new GUIContent("资产配表");
            w.minSize = new Vector2(1000, 360);
            w.Show();
            return w;
        }

        [MenuItem("Assets/添加到资产配表", false, 1150)]
        static void AddSelectedMenu() => Open().AddObjects(Selection.objects);

        [MenuItem("Assets/添加到资产配表", true)]
        static bool ValidateAddSelected() => Selection.objects.OfType<GameObject>().Any(AssetDatabase.Contains);

        void OnEnable()
        {
            titleContent = new GUIContent("资产配表");
            TEDB.Changed += Repaint;
        }

        void OnDisable() => TEDB.Changed -= Repaint;

        // ================================================================== 添加

        void AddObjects(IEnumerable<UnityEngine.Object> objects)
        {
            int added = 0;
            var skipped = new List<string>();
            foreach (var o in objects)
            {
                if (!(o is GameObject go)) continue;
                // 从场景里拖进来的 Prefab 实例：使用对应的 Prefab 资源
                if (!AssetDatabase.Contains(go))
                {
                    var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                    go = string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (go == null)
                    {
                        skipped.Add($"{o.name}：不是 Prefab");
                        continue;
                    }
                }
                var type = PrefabUtility.GetPrefabAssetType(go);
                if (type == PrefabAssetType.Model)
                {
                    skipped.Add($"{go.name}：是模型文件，请先右键「生成同名Prefab」");
                    continue;
                }
                if (type != PrefabAssetType.Regular && type != PrefabAssetType.Variant)
                {
                    skipped.Add($"{go.name}：不是 Prefab");
                    continue;
                }
                if (m_Rows.Exists(r => r.prefab == go))
                {
                    skipped.Add($"{go.name}：已在列表中");
                    continue;
                }

                var row = new PendingRow { prefab = go, id = NextId() };
                row.hasOccupy = OccupyCalculator.FromModel(go, out row.center, out row.size);
                row.iconPath = FindIcon(go.name);
                m_Rows.Add(row);
                added++;
            }
            SetMessage(added > 0 ? $"已添加 {added} 个" + (skipped.Count > 0 ? $"，跳过 {skipped.Count} 个：{string.Join("；", skipped)}" : "")
                : skipped.Count > 0 ? "没有添加：" + string.Join("；", skipped) : "", added == 0 && skipped.Count > 0);
            Repaint();
        }

        /// <summary>ID 顺延：资产表和待写入列表中最大的 ID + 1</summary>
        int NextId()
        {
            int max = 0;
            foreach (var r in TEDB.DB.assets.rows) max = Mathf.Max(max, r.id);
            foreach (var r in m_Rows) max = Mathf.Max(max, r.id);
            return max > 0 ? max + 1 : TEDefine.IdBaseOfType1(DefaultType1) + 1;
        }

        void RenumberIds()
        {
            int max = 0;
            foreach (var r in TEDB.DB.assets.rows) max = Mathf.Max(max, r.id);
            if (max == 0) max = TEDefine.IdBaseOfType1(DefaultType1);
            foreach (var r in m_Rows) r.id = ++max;
        }

        /// <summary>搜索图标：Icon_Prefab名，优先拍屏工具的输出文件夹</summary>
        static string FindIcon(string prefabName)
        {
            string target = "Icon_" + prefabName;
            string outDir = CaptureSettings.Load().OutDir + "/";
            string found = "";
            foreach (var guid in AssetDatabase.FindAssets(target + " t:Texture2D"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), target, StringComparison.OrdinalIgnoreCase)) continue;
                if (path.StartsWith(outDir, StringComparison.OrdinalIgnoreCase)) return path;
                if (found.Length == 0) found = path;
            }
            return found;
        }

        void RefreshIcons()
        {
            foreach (var r in m_Rows)
                if (r.prefab != null) r.iconPath = FindIcon(r.prefab.name);
        }

        /// <summary>用拍屏工具为这些行生成图标，生成后重新搜索</summary>
        void CaptureIcons(List<PendingRow> rows)
        {
            var prefabs = rows.Where(r => r.prefab != null).Select(r => r.prefab).ToList();
            if (prefabs.Count == 0) return;
            CaptureTool.Capture(prefabs, true, m_IconView);
            RefreshIcons();
            Repaint();
        }

        // ================================================================== 检查与写入

        List<string> RowErrors(PendingRow r, out List<string> warnings)
        {
            var errors = new List<string>();
            warnings = new List<string>();
            var table = TEDB.DB.assets;
            if (r.prefab == null)
            {
                errors.Add("Prefab 丢失");
                return errors;
            }
            if (r.id <= 0) errors.Add("ID 必须为正整数");
            else if (table.Contains(r.id)) errors.Add($"ID {r.id} 已在资产表中");
            else if (m_Rows.Count(x => x.id == r.id) > 1) errors.Add($"ID {r.id} 重复");
            if (string.IsNullOrEmpty(r.iconPath)) errors.Add($"未找到图标 Icon_{r.prefab.name}");
            if (!TEDefine.IsValidType1(r.type1)) errors.Add("一级类型无效");
            if (r.stack < 1) errors.Add("物品堆叠至少为 1");
            if (r.type2 != 0 && table.GetType2(r.type2) == null) warnings.Add($"二级类型 {r.type2} 未定义");
            if (!r.hasOccupy) warnings.Add("模型没有网格，占据空间为空（默认 1 格）");
            var path = AssetDatabase.GetAssetPath(r.prefab);
            var exist = table.rows.Find(a => a.modelPath == path);
            if (exist != null) warnings.Add($"该 Prefab 已在资产表中（{exist.id} {exist.name}）");
            return errors;
        }

        void WriteToTable()
        {
            var problems = new List<string>();
            foreach (var r in m_Rows)
            {
                var errs = RowErrors(r, out _);
                if (errs.Count > 0) problems.Add($"{(r.prefab != null ? r.prefab.name : "?")}：{string.Join("、", errs)}");
            }
            if (problems.Count > 0)
            {
                EditorUtility.DisplayDialog("写入资产表", "以下行还有问题，请先处理：\n\n" + string.Join("\n", problems.Take(15)), "确定");
                return;
            }

            var table = TEDB.DB.assets;
            if (TEDB.IsDirty(table) &&
                !EditorUtility.DisplayDialog("写入资产表", "资产表在拓扑编辑器中还有未保存的修改，写入时会一起保存。是否继续？", "继续", "取消"))
                return;

            var added = new List<AssetRow>();
            foreach (var r in m_Rows)
            {
                var a = new AssetRow
                {
                    id = r.id,
                    name = (r.name ?? "").Trim(),
                    icon = r.iconPath,
                    modelPath = AssetDatabase.GetAssetPath(r.prefab),
                    topologyId = 0,
                    type1 = r.type1,
                    type2 = r.type2,
                    stack = r.stack,
                };
                if (r.hasOccupy) OccupyUtil.Write(new List<OccupyBox> { new OccupyBox { center = r.center, size = r.size } }, a.occupy);
                for (int i = 0; i < table.extraName.Count; i++) a.extra.Add("");
                table.rows.Add(a);
                added.Add(a);
            }
            table.MarkDirty();
            TEDB.MarkModified(table);

            if (!TEDB.Save(table))
            {
                // 保存失败（如表格被 Excel 打开）：撤回，保留待写入列表
                foreach (var a in added) table.rows.Remove(a);
                table.MarkDirty();
                TEDB.MarkModified(table);
                SetMessage("写入失败，资产表未修改", true);
                return;
            }

            Debug.Log($"{Tag} 已写入 {added.Count} 条 → {TEPaths.AssetTableFile}\n" + string.Join("\n", added.Select(a => $"{a.id} {a.name}  {a.modelPath}")));
            SetMessage($"已写入 {added.Count} 条：{added.First().id} ~ {added.Last().id}", false);
            m_Rows.Clear();
        }

        void SetMessage(string msg, bool error)
        {
            m_Message = msg;
            m_MessageError = error;
        }

        // ================================================================== 界面

        void OnGUI()
        {
            HandleDrop(new Rect(0, 0, position.width, position.height));
            DrawToolbar();

            if (m_Rows.Count == 0)
            {
                var r = GUILayoutUtility.GetRect(10, 140, GUILayout.ExpandWidth(true));
                r = new Rect(r.x + 10, r.y + 10, r.width - 20, r.height - 20);
                GUI.Box(r, "把 Prefab 拖到这里\n（也可以在 Project 中选中后点「添加选中」，或右键「添加到资产配表」）",
                    new GUIStyle(EditorStyles.helpBox) { alignment = TextAnchor.MiddleCenter, fontSize = 13 });
            }
            else
            {
                DrawHeader();
                m_Scroll = EditorGUILayout.BeginScrollView(m_Scroll);
                for (int i = 0; i < m_Rows.Count; i++)
                    if (DrawRow(i)) break;
                EditorGUILayout.EndScrollView();
            }

            GUILayout.FlexibleSpace();
            DrawFooter();
        }

        void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("添加选中", EditorStyles.toolbarButton, GUILayout.Width(64))) AddObjects(Selection.objects);
            GUILayout.Space(8);
            using (new EditorGUI.DisabledScope(m_Rows.Count == 0))
            {
                if (GUILayout.Button(new GUIContent("重新顺延ID", "从资产表最大 ID 开始依次编号"), EditorStyles.toolbarButton, GUILayout.Width(72))) RenumberIds();
                if (GUILayout.Button(new GUIContent("重新搜索图标", "重新按 Icon_Prefab名 搜索图标"), EditorStyles.toolbarButton, GUILayout.Width(84))) RefreshIcons();
                var missing = m_Rows.Where(r => r.prefab != null && string.IsNullOrEmpty(r.iconPath)).ToList();
                using (new EditorGUI.DisabledScope(missing.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent($"为缺图标的行拍屏 ({missing.Count})", "用拍屏工具生成 Icon_Prefab名.png"), EditorStyles.toolbarButton, GUILayout.Width(130)))
                    {
                        CaptureIcons(missing);
                        GUIUtility.ExitGUI();
                    }
                }
                m_IconView = (CaptureView)EditorGUILayout.Popup((int)m_IconView, s_ViewNames, EditorStyles.toolbarPopup, GUILayout.Width(64));
                GUILayout.Space(8);
                if (GUILayout.Button("清空列表", EditorStyles.toolbarButton, GUILayout.Width(60)) &&
                    EditorUtility.DisplayDialog("清空列表", "清空待写入的列表？（资产表不受影响）", "清空", "取消"))
                    m_Rows.Clear();
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(TEPaths.AssetTableFile, EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        static float Flex(float width) => Mathf.Max(140, (width - W.Sum() - 40) / 2);

        void DrawHeader()
        {
            var r = GUILayoutUtility.GetRect(10, 20, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.18f));
            float flex = Flex(position.width);
            string[] titles = { "图标", "ID", "名称", "一级类型", "二级类型", "物品堆叠", "占据空间（米）", "模型路径", "图标路径", "" };
            float x = r.x + 6;
            for (int i = 0; i < titles.Length; i++)
            {
                float w = W[i] > 0 ? W[i] : flex;
                GUI.Label(new Rect(x, r.y + 2, w, 18), titles[i], EditorStyles.boldLabel);
                x += w + 4;
            }
        }

        /// <summary>绘制一行，返回 true 表示列表被修改（删除了行）</summary>
        bool DrawRow(int index)
        {
            var row = m_Rows[index];
            var table = TEDB.DB.assets;
            var errors = RowErrors(row, out var warnings);
            float flex = Flex(position.width);

            var rect = EditorGUILayout.BeginHorizontal(GUILayout.Height(48));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(rect, index % 2 == 0 ? new Color(0, 0, 0, 0.12f) : new Color(0, 0, 0, 0.04f));
                var bar = errors.Count > 0 ? new Color(1f, 0.35f, 0.3f) : warnings.Count > 0 ? new Color(1f, 0.8f, 0.3f) : new Color(0.4f, 0.85f, 0.4f);
                EditorGUI.DrawRect(new Rect(rect.x, rect.y, 3, rect.height), bar);
            }
            GUILayout.Space(6);

            // 图标
            var iconRect = GUILayoutUtility.GetRect(44, 44, GUILayout.Width(W[0]), GUILayout.Height(44));
            var icon = !string.IsNullOrEmpty(row.iconPath) ? AssetDatabase.LoadAssetAtPath<Texture2D>(row.iconPath) : null;
            Texture tex = icon != null ? icon : row.prefab != null ? AssetPreview.GetAssetPreview(row.prefab) : null;
            EditorGUI.DrawRect(iconRect, new Color(0.15f, 0.15f, 0.15f));
            if (tex != null) GUI.DrawTexture(iconRect, tex, ScaleMode.ScaleToFit);

            // ID
            Cell(1, () => row.id = EditorGUILayout.IntField(row.id), errors.Any(e => e.Contains("ID")));

            // 名称（选填）
            Cell(2, () =>
            {
                row.name = EditorGUILayout.TextField(row.name);
                GUILayout.Label(row.prefab != null ? row.prefab.name : "", EditorStyles.miniLabel);
            }, false);

            // 一级类型
            Cell(3, () =>
            {
                var values = new[] { 1, 2, 3, 4 };
                var names = values.Select(v => $"{v} {TEDefine.Type1Name(v)}").ToArray();
                int nt = EditorGUILayout.IntPopup(row.type1, names, values);
                if (nt != row.type1)
                {
                    row.type1 = nt;
                    var cur = table.GetType2(row.type2);
                    if (cur == null || cur.type1 != nt) row.type2 = table.type2Defs.Find(d => d.type1 == nt)?.id ?? 0;
                }
            }, false);

            // 二级类型（只列出属于该一级类型的）
            Cell(4, () =>
            {
                var defs = table.type2Defs.Where(d => d.type1 == row.type1).ToList();
                var values = new List<int> { 0 };
                var names = new List<string> { "0 无" };
                foreach (var d in defs)
                {
                    values.Add(d.id);
                    names.Add($"{d.id} {d.name}");
                }
                if (!values.Contains(row.type2))
                {
                    values.Insert(1, row.type2);
                    names.Insert(1, $"{row.type2} 未定义");
                }
                row.type2 = EditorGUILayout.IntPopup(row.type2, names.ToArray(), values.ToArray());
            }, row.type2 != 0 && table.GetType2(row.type2) == null);

            // 物品堆叠
            Cell(5, () => row.stack = EditorGUILayout.IntField(row.stack), row.stack < 1);

            // 占据空间
            Cell(6, () =>
            {
                float lw = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = 30;
                var c = EditorGUILayout.Vector3Field("中心", row.center);
                var s = Vector3.Max(EditorGUILayout.Vector3Field("尺寸", row.size), Vector3.zero);
                EditorGUIUtility.labelWidth = lw;
                if (c != row.center || s != row.size)
                {
                    row.center = c;
                    row.size = s;
                    row.hasOccupy = true;
                }
            }, false);

            // 模型路径（只读）
            Cell(7, () =>
            {
                var path = row.prefab != null ? AssetDatabase.GetAssetPath(row.prefab) : "Prefab 丢失";
                EditorGUILayout.SelectableLabel(path, EditorStyles.miniLabel, GUILayout.Height(16));
                if (GUILayout.Button("定位", EditorStyles.miniButton, GUILayout.Width(40)) && row.prefab != null) EditorGUIUtility.PingObject(row.prefab);
            }, row.prefab == null, flex);

            // 图标路径（只读）+ 拍屏
            Cell(8, () =>
            {
                if (string.IsNullOrEmpty(row.iconPath))
                    GUILayout.Label($"未找到 Icon_{(row.prefab != null ? row.prefab.name : "")}", new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = new Color(1f, 0.45f, 0.4f) } });
                else
                    EditorGUILayout.SelectableLabel(row.iconPath, EditorStyles.miniLabel, GUILayout.Height(16));
                EditorGUILayout.BeginHorizontal();
                using (new EditorGUI.DisabledScope(row.prefab == null))
                {
                    if (GUILayout.Button(new GUIContent(string.IsNullOrEmpty(row.iconPath) ? "拍屏" : "重拍", $"用拍屏工具生成（{s_ViewNames[(int)m_IconView]}）"), EditorStyles.miniButtonLeft, GUILayout.Width(40)))
                    {
                        CaptureIcons(new List<PendingRow> { row });
                        GUIUtility.ExitGUI();
                    }
                }
                using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(row.iconPath)))
                {
                    if (GUILayout.Button("定位", EditorStyles.miniButtonRight, GUILayout.Width(40)))
                        EditorGUIUtility.PingObject(AssetDatabase.LoadAssetAtPath<Texture2D>(row.iconPath));
                }
                EditorGUILayout.EndHorizontal();
            }, string.IsNullOrEmpty(row.iconPath), flex);

            // 删除
            bool removed = false;
            EditorGUILayout.BeginVertical(GUILayout.Width(W[9]));
            GUILayout.Space(4);
            if (GUILayout.Button(new GUIContent("×", "从列表移除"), EditorStyles.miniButton, GUILayout.Width(22)))
            {
                m_Rows.RemoveAt(index);
                removed = true;
            }
            EditorGUILayout.EndVertical();
            EditorGUILayout.EndHorizontal();

            if (!removed && (errors.Count > 0 || warnings.Count > 0))
            {
                var msg = string.Join("   ", errors.Select(e => "● " + e).Concat(warnings.Select(w => "▲ " + w)));
                var style = new GUIStyle(EditorStyles.miniLabel) { normal = { textColor = errors.Count > 0 ? new Color(1f, 0.5f, 0.45f) : new Color(1f, 0.8f, 0.4f) } };
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(W[0] + 14);
                GUILayout.Label(msg, style);
                EditorGUILayout.EndHorizontal();
            }
            GUILayout.Space(2);
            return removed;
        }

        static void Cell(int col, Action draw, bool bad, float width = -1)
        {
            float w = width > 0 ? width : W[col];
            var r = EditorGUILayout.BeginVertical(GUILayout.Width(w));
            if (bad && Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, new Color(1f, 0.25f, 0.2f, 0.18f));
            GUILayout.Space(4);
            draw();
            EditorGUILayout.EndVertical();
            GUILayout.Space(4);
        }

        void DrawFooter()
        {
            var r = EditorGUILayout.BeginHorizontal(GUILayout.Height(34));
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(r, new Color(0, 0, 0, 0.2f));
            GUILayout.Space(8);
            int bad = m_Rows.Count(x => RowErrors(x, out _).Count > 0);
            var style = new GUIStyle(EditorStyles.label) { richText = true, alignment = TextAnchor.MiddleLeft };
            string summary = m_Rows.Count == 0 ? "" : bad > 0 ? $"<color=#FF7A70>{m_Rows.Count} 行，{bad} 行有问题</color>" : $"{m_Rows.Count} 行，全部可以写入";
            if (!string.IsNullOrEmpty(m_Message)) summary += (summary.Length > 0 ? "    " : "") + (m_MessageError ? $"<color=#FF7A70>{m_Message}</color>" : $"<color=#8FE08F>{m_Message}</color>");
            GUILayout.Label(summary, style, GUILayout.Height(32));
            GUILayout.FlexibleSpace();
            using (new EditorGUI.DisabledScope(m_Rows.Count == 0 || bad > 0))
            {
                var old = GUI.backgroundColor;
                GUI.backgroundColor = new Color(0.45f, 0.85f, 0.45f);
                if (GUILayout.Button($"确认写入配置表（{m_Rows.Count}）", GUILayout.Width(180), GUILayout.Height(28)))
                {
                    WriteToTable();
                    GUIUtility.ExitGUI();
                }
                GUI.backgroundColor = old;
            }
            GUILayout.Space(8);
            EditorGUILayout.EndHorizontal();
        }

        void HandleDrop(Rect area)
        {
            var e = Event.current;
            if ((e.type != EventType.DragUpdated && e.type != EventType.DragPerform) || !area.Contains(e.mousePosition)) return;
            if (!DragAndDrop.objectReferences.Any(o => o is GameObject)) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                AddObjects(DragAndDrop.objectReferences);
            }
            e.Use();
        }
    }
}
