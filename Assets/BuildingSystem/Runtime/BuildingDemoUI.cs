using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace ModularBuilding
{
    /// <summary>左侧面板：建筑基本信息 / 结构组件 / 墙面 / 添加组件 / 选中组件</summary>
    public partial class BuildingDemoApp
    {
        static readonly string[] s_ShapeNames = { "矩形", "L形（左）", "L形（右）", "五边形（左）", "五边形（右）" };

        RectTransform P => m_Panel;

        void BuildUI()
        {
            if (m_Panel == null) return;
            string status = m_Status != null ? m_Status.text : "";
            bool statusErr = m_Status != null && m_Status.color == UIKit.ErrorColor;
            UIKit.Clear(m_Panel);

            m_UI.Label(P, "<b>模块化建筑</b>", 22, Color.white);
            BasicSection();
            StructureSection();
            WallSection();
            AddSection();
            ItemSection();

            m_UI.Space(P, 6);
            m_Status = m_UI.Label(P, status, 14, statusErr ? UIKit.ErrorColor : UIKit.SubTextColor);
        }

        // ------------------------------------------------------------------ 基本信息

        void IntField(string label, int value, int min, int max, Action<int> set)
        {
            var r = m_UI.Field(P, label);
            m_UI.Stepper(r, $"{value} m",
                () => { if (value > min) Apply(() => set(value - 1), true); },
                () => { if (value < max) Apply(() => set(value + 1), true); });
        }

        void SliderField(string label, float min, float max, float value, float step, string fmt, Action<float> set)
        {
            var r = m_UI.Field(P, label);
            m_UI.Slider(r, min, max, value, step, fmt, v => Apply(() => set(v)));
        }

        void BasicSection()
        {
            m_UI.Header(P, "建筑基本信息");
            var info = Info;
            var row = m_UI.Field(P, "形状");
            m_UI.Dropdown(row, s_ShapeNames, (int)info.shape, v =>
            {
                Apply(() =>
                {
                    Info.shape = (BuildingShape)v;
                    Info.indent1.Clear();
                    Info.indent2.Clear();
                }, true);
                FrameCamera();
            });

            const int max = BuildingInfo.MaxSize;
            switch (info.shape)
            {
                case BuildingShape.LLeft:
                case BuildingShape.LRight:
                    IntField("矩形A 宽", info.width, 4, max, x => Info.width = x);
                    IntField("矩形A 深", info.depth, 2, max, x => Info.depth = x);
                    IntField("矩形B 宽", info.widthB, 2, info.width - 2, x => Info.widthB = x);
                    IntField("矩形B 深", info.depthB, 2, max, x => Info.depthB = x);
                    break;
                case BuildingShape.PentaLeft:
                case BuildingShape.PentaRight:
                {
                    IntField("宽", info.width, 4, max, x => Info.width = x);
                    IntField("深", info.depth, 4, max, x => Info.depth = x);
                    float a = info.slantAngle * Mathf.Deg2Rad;
                    float smax = Mathf.Max(BuildingInfo.MinSlant, Mathf.Min((info.width - 2) / Mathf.Cos(a), (info.depth - 2) / Mathf.Sin(a)));
                    SliderField("斜边长度", BuildingInfo.MinSlant, smax, info.slant, 0.01f, "{0:0.00}", x => Info.slant = x);
                    SliderField("斜边角度", 30, 60, info.slantAngle, 5, "{0:0}°", x => Info.slantAngle = x);
                    break;
                }
                default:
                    IntField("宽", info.width, 2, max, x => Info.width = x);
                    IntField("深", info.depth, 2, max, x => Info.depth = x);
                    break;
            }

            row = m_UI.Field(P, "层数");
            m_UI.Stepper(row, $"{info.floors} 层",
                () => { if (Info.floors > 1) Apply(() => Info.floors--, true); },
                () => { if (Info.floors < 2) Apply(() => Info.floors++, true); });
            for (int f = 0; f < info.floors; f++)
            {
                int ff = f;
                SliderField($"{f + 1}楼层高", BuildingInfo.MinFloorHeight, BuildingInfo.MaxFloorHeight, info.FloorHeight(f), 0.1f, "{0:0.0} m",
                    x => Info.floorHeights[ff] = x);
            }

            row = m_UI.Row(P);
            m_UI.Button(row, "重置为基本框架", () =>
            {
                ResetFramework(Info);
                SetStatus("已按基本信息重新生成框架");
                m_UIDirty = true;
            });
            m_UI.Button(row, "视角复位", FrameCamera);
        }

        // ------------------------------------------------------------------ 结构组件

        void StyleField(string label, BuildingAssetType t, int id, bool deletable, Action<int> set)
        {
            var rows = m_Cfg.OfType(t);
            var r = m_UI.Field(P, label);
            int idx = rows.FindIndex(a => a.id == id);
            if (deletable) idx = id == 0 ? 0 : idx + 1;
            m_UI.Dropdown(r, Names(rows, deletable ? "无（删除）" : null), Mathf.Max(0, idx), v =>
            {
                int nid = deletable ? (v == 0 ? 0 : rows[v - 1].id) : rows[v].id;
                Apply(() => set(nid));
            });
        }

        void StructureSection()
        {
            m_UI.Header(P, "结构组件");
            var info = Info;
            StyleField("屋顶", BuildingAssetType.Roof, info.roofId, false, x => Info.roofId = x);
            StyleField("倒角", BuildingAssetType.Corner, info.cornerId, false, x => Info.cornerId = x);
            if (info.floors > 1)
                StyleField("夹层", BuildingAssetType.Mezzanine, info.mezzanineId, true, x => Info.mezzanineId = x);
            StyleField("踢脚线", BuildingAssetType.Baseboard, info.baseboardId, true, x => Info.baseboardId = x);
            if (info.floors > 1)
                StyleField("阳台围栏", BuildingAssetType.Balcony, info.balconyId, false, x => Info.balconyId = x);
            for (int f = 0; f < info.floors; f++)
            {
                int ff = f;
                StyleField($"{f + 1}楼墙纸", BuildingAssetType.Wallpaper, info.wallpaperIds[f], false, x => Info.wallpaperIds[ff] = x);
            }
        }

        // ------------------------------------------------------------------ 墙面缩进

        /// <summary>每面墙一行：一楼 / 二楼缩进。鼠标移到输入框上时在建筑上高亮对应墙面</summary>
        void WallSection()
        {
            m_UI.Header(P, "墙面缩进");
            var info = Info;
            int edges = BuildingInfo.EdgeCount(info.shape);
            var head = m_UI.Row(P, 22);
            m_UI.Label(head, "", 13, UIKit.SubTextColor, 92);
            m_UI.Label(head, "一楼", 13, UIKit.SubTextColor, -1, TextAnchor.MiddleCenter);
            if (info.floors > 1) m_UI.Label(head, "二楼（缩进生成阳台）", 13, UIKit.SubTextColor, -1, TextAnchor.MiddleCenter);

            for (int i = 0; i < edges; i++)
            {
                int ed = i;
                var e = Layout.Edge(0, i);
                var row = m_UI.Field(P, $"墙面{i + 1}" + (e != null ? $"  {e.length:0.#}m" : ""));
                for (int f = 0; f < info.floors; f++)
                {
                    int ff = f;
                    var field = m_UI.NumberField(row, info.Indents(f)[i], v =>
                    {
                        v = Mathf.Clamp(Mathf.Round(v / 0.05f) * 0.05f, 0, BuildingInfo.MaxIndent);
                        Apply(() => Info.Indents(ff)[ed] = v, true);
                    });
                    UIKit.OnHover(field, on =>
                    {
                        if (on) { m_HoverEdge = ed; m_HoverFloor = ff; }
                        else if (m_HoverEdge == ed && m_HoverFloor == ff) m_HoverEdge = -1;
                    });
                }
            }
            m_UI.Label(P, $"单位：米，0 ~ {BuildingInfo.MaxIndent}。鼠标移到输入框上会高亮对应墙面", 12, UIKit.SubTextColor);
        }

        // ------------------------------------------------------------------ 添加组件

        void AddSection()
        {
            m_UI.Header(P, "添加组件");
            var row = m_UI.Row(P);
            m_UI.Button(row, "门", () => AddItem(BuildingAssetType.Door, 0));
            m_UI.Button(row, "窗户", () => AddItem(BuildingAssetType.Window, Info.floors - 1));
            row = m_UI.Row(P);
            m_UI.Button(row, "橱窗", () => AddItem(BuildingAssetType.Showcase, 0));
            m_UI.Button(row, "装饰物", () => AddItem(BuildingAssetType.Decoration, 0));
            m_UI.Button(row, "广告牌", AddBillboard);
            m_UI.Label(P, "添加后放在面向镜头的墙面上（放不下时自动换到另一层）；按住组件拖动可移到任意墙面、一二楼之间随意移动", 12, UIKit.SubTextColor);
        }

        // ------------------------------------------------------------------ 选中组件

        InputField m_FieldU, m_FieldV;
        Text m_FieldEdge;

        void ItemSection()
        {
            m_FieldU = m_FieldV = null;
            m_FieldEdge = null;
            var it = Selected;
            var a = it != null ? m_Cfg.Get(it.assetId) : null;
            var e = it != null ? Layout.Edge(it.floor, it.edge) : null;
            if (it == null || a == null || e == null) return;

            m_UI.Header(P, $"选中：{m_Cfg.TypeName(a.Type)}");
            var rows = m_Cfg.OfType(a.Type);
            var row = m_UI.Field(P, "样式");
            m_UI.Dropdown(row, Names(rows), Mathf.Max(0, rows.FindIndex(x => x.id == a.id)), v =>
            {
                int nid = rows[v].id;
                if (!ChangeItem(it, x => x.assetId = nid))
                {
                    // 当前位置放不下：在同一面墙上就近找空位
                    var probe = it.Clone();
                    probe.assetId = nid;
                    if (Layout.FindSpotOnEdge(probe, it.u)) ChangeItem(it, x => CopyItem(probe, x));
                }
                m_UIDirty = true;
            });

            if (Info.floors > 1)
            {
                row = m_UI.Field(P, "楼层");
                for (int f = 0; f < Info.floors; f++)
                {
                    int ff = f;
                    var b = m_UI.Button(row, $"{f + 1}楼", () => { if (it.floor != ff) MoveItem(it, x => x.floor = ff); }, -1,
                        f == it.floor ? UIKit.Accent : (Color?)null);
                }
            }
            int edges = BuildingInfo.EdgeCount(Info.shape);
            row = m_UI.Field(P, "墙面");
            m_FieldEdge = m_UI.Stepper(row, $"{it.edge + 1} / {edges}",
                () => MoveItem(it, x => x.edge = (x.edge + edges - 1) % edges),
                () => MoveItem(it, x => x.edge = (x.edge + 1) % edges));

            float hw = a.sizeM / 2;
            row = m_UI.Field(P, "水平位置");
            m_FieldU = m_UI.NumberField(row, it.u, v => SetItemPos(it, v, it.v));
            m_UI.Label(row, $"{Layout.UMin + hw:0.##} ~ {Layout.UMax(e) - hw:0.##}", 12, UIKit.SubTextColor, 90, TextAnchor.MiddleRight);

            if (a.Type != BuildingAssetType.Door)
            {
                row = m_UI.Field(P, "离地高度");
                m_FieldV = m_UI.NumberField(row, it.v, v => SetItemPos(it, it.u, v));
                float vmin = Layout.VMin(it.floor), vmax = Mathf.Max(vmin, Layout.VMax(it.floor) - a.sizeN);
                m_UI.Label(row, $"{vmin:0.##} ~ {vmax:0.##}", 12, UIKit.SubTextColor, 90, TextAnchor.MiddleRight);
            }

            m_UI.Label(P, $"占据空间 {a.sizeM} × {a.sizeN} m    水平位置 = 组件中心到墙面起点的距离", 12, UIKit.SubTextColor);
            if (BuildingStyles.IsBillboard(a))
            {
                var px = Pixel.PixelArt.ForScreen(BuildingStyles.ScreenSize(a));
                var prow = m_UI.Row(P, 36);
                m_UI.Button(prow, "绘制广告牌", () => OpenBillboardPaint(it), -1, UIKit.Accent);
                m_UI.Label(P, $"屏幕 {px.width}×{px.height} 像素" + (it.art != null ? $"，{it.art.frames.Count} 帧" : "，未绘制"), 12, UIKit.SubTextColor);
            }
            row = m_UI.Row(P);
            m_UI.Button(row, "删除 (Delete)", DeleteSelected, -1, new Color(0.95f, 0.6f, 0.55f));
            m_UI.Button(row, "取消选中 (Esc)", () => { m_SelItem = 0; m_UIDirty = true; });
        }

        /// <summary>输入数值定位：超出范围时夹到范围内；与其它组件重叠时拒绝</summary>
        void SetItemPos(PlacedItem it, float u, float v)
        {
            if (!ChangeItem(it, x => { x.u = u; x.v = v; }))
            {
                RefreshItemFields(it);
                return;
            }
            RefreshItemFields(it);
        }

        /// <summary>拖动时同步面板上的数值</summary>
        void RefreshItemFields(PlacedItem it)
        {
            UIKit.SetNumber(m_FieldU, it.u);
            UIKit.SetNumber(m_FieldV, it.v);
            if (m_FieldEdge != null) m_FieldEdge.text = $"{it.edge + 1} / {BuildingInfo.EdgeCount(Info.shape)}";
        }

        /// <summary>换墙面 / 换楼层：先尝试原位置，放不下时在新墙面上就近找空位</summary>
        void MoveItem(PlacedItem it, Action<PlacedItem> change)
        {
            var probe = it.Clone();
            change(probe);
            Layout.Clamp(probe);
            if (!Layout.CanPlace(probe, out var reason) && !Layout.FindSpotOnEdge(probe, probe.u))
            {
                SetStatus($"目标墙面放不下：{reason}", true);
                return;
            }
            ChangeItem(it, x => CopyItem(probe, x), false);
            m_UIDirty = true;
        }
    }
}
