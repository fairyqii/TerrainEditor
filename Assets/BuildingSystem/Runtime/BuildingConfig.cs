using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>资产类型（与配置表“资产类型”页签一一对应）</summary>
    public enum BuildingAssetType
    {
        None = 0,
        Roof = 1,        // 屋顶
        Corner = 2,      // 倒角 / 柱子
        Mezzanine = 3,   // 夹层
        Window = 4,      // 窗户
        Door = 5,        // 门
        Baseboard = 6,   // 踢脚线
        Showcase = 7,    // 橱窗
        Balcony = 8,     // 阳台（围栏）
        Decoration = 9,  // 装饰物
        Wallpaper = 10,  // 墙纸
    }

    /// <summary>建筑资产表的一行</summary>
    [Serializable]
    public class BuildingAssetRow
    {
        public int id;
        public string name = "";
        public int type;
        /// <summary>占据空间 m：沿墙方向的宽度（拉伸类组件 = M 模块长度）</summary>
        public float sizeM = 1;
        /// <summary>占据空间 n：高度</summary>
        public float sizeN = 1;
        /// <summary>1 = 该类型的默认资产</summary>
        public int isDefault;
        /// <summary>程序化样式编号（没有美术资源时用程序网格表现）</summary>
        public int style;
        public string color = "#FFFFFF";
        /// <summary>类型参数，含义见“资产类型”页签</summary>
        public float param;
        /// <summary>美术资源路径（可空，预留）</summary>
        public string modelPath = "";

        public BuildingAssetType Type => (BuildingAssetType)type;
        public Color Color => ColorUtility.TryParseHtmlString(color, out var c) ? c : Color.white;
    }

    /// <summary>资产类型枚举表的一行</summary>
    [Serializable]
    public class BuildingAssetTypeRow
    {
        public int id;
        public string name = "";
        public string key = "";
        /// <summary>1 = 可删除</summary>
        public int deletable;
        /// <summary>0 不拉伸，1 水平拉伸（C+M），2 竖直拉伸</summary>
        public int stretch;
        /// <summary>1 = 需要在墙面上扣洞</summary>
        public int cutHole;
        public string paramDesc = "";
    }

    [Serializable]
    public class BuildingConfigData
    {
        public List<BuildingAssetRow> assets = new List<BuildingAssetRow>();
        public List<BuildingAssetTypeRow> types = new List<BuildingAssetTypeRow>();
    }

    /// <summary>建筑资产配置（由编辑器从 xlsx 导出到 Resources/BuildingAssetConfig.json）</summary>
    public class BuildingConfig
    {
        public const string ResourceName = "BuildingAssetConfig";
        public const string SheetAssets = "建筑资产";
        public const string SheetTypes = "资产类型";

        /// <summary>拐角 C 组件半径</summary>
        public const float CRadius = 0.5f;
        /// <summary>墙体厚度</summary>
        public const float WallThickness = 0.2f;

        public readonly BuildingConfigData data;
        readonly Dictionary<int, BuildingAssetRow> m_Map = new Dictionary<int, BuildingAssetRow>();

        public BuildingConfig(BuildingConfigData data)
        {
            this.data = data;
            foreach (var a in data.assets)
                if (a != null && !m_Map.ContainsKey(a.id)) m_Map.Add(a.id, a);
        }

        public static BuildingConfig Load()
        {
            BuildingConfigData d = null;
            var ta = Resources.Load<TextAsset>(ResourceName);
            if (ta != null)
            {
                try
                {
                    d = JsonUtility.FromJson<BuildingConfigData>(ta.text);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[建筑] 配置解析失败，使用内置默认配置：" + e.Message);
                }
            }
            var def = DefaultData();
            if (d == null || d.assets == null || d.assets.Count == 0) d = def;
            if (d.types == null || d.types.Count == 0) d.types = def.types;
            return new BuildingConfig(d);
        }

        public BuildingAssetRow Get(int id) => m_Map.TryGetValue(id, out var a) ? a : null;

        public List<BuildingAssetRow> OfType(BuildingAssetType t) => data.assets.FindAll(a => a.Type == t);

        public BuildingAssetRow Default(BuildingAssetType t)
        {
            var list = OfType(t);
            var d = list.Find(a => a.isDefault == 1);
            return d ?? (list.Count > 0 ? list[0] : null);
        }

        /// <summary>id 存在且类型正确则返回该资产，否则返回该类型的默认资产</summary>
        public BuildingAssetRow GetOrDefault(int id, BuildingAssetType t)
        {
            var a = Get(id);
            return a != null && a.Type == t ? a : Default(t);
        }

        public BuildingAssetTypeRow TypeRow(BuildingAssetType t) => data.types.Find(x => x.id == (int)t);

        public string TypeName(BuildingAssetType t)
        {
            var r = TypeRow(t);
            return r != null && !string.IsNullOrEmpty(r.name) ? r.name : t.ToString();
        }

        // ================================================================== 默认数据（同时用于生成配置表）

        public static BuildingConfigData DefaultData()
        {
            var d = new BuildingConfigData();
            void T(BuildingAssetType t, string name, int del, int stretch, int hole, string desc) =>
                d.types.Add(new BuildingAssetTypeRow { id = (int)t, name = name, key = t.ToString(), deletable = del, stretch = stretch, cutHole = hole, paramDesc = desc });
            void A(int id, string name, BuildingAssetType t, float m, float n, int def, int style, string color, float param) =>
                d.assets.Add(new BuildingAssetRow { id = id, name = name, type = (int)t, sizeM = m, sizeN = n, isDefault = def, style = style, color = color, param = param });

            T(BuildingAssetType.Roof, "屋顶", 0, 1, 0, "m=M模块长度，n=檐口高度，参数=挑出距离");
            T(BuildingAssetType.Corner, "倒角", 0, 2, 0, "m=倒角厚度，参数=凸出墙面距离");
            T(BuildingAssetType.Mezzanine, "夹层", 1, 1, 0, "m=M模块长度，n=夹层高度，参数=挑出距离");
            T(BuildingAssetType.Window, "窗户", 1, 0, 1, "m×n=洞口尺寸，参数=默认离地高度");
            T(BuildingAssetType.Door, "门", 1, 0, 1, "m×n=洞口尺寸");
            T(BuildingAssetType.Baseboard, "踢脚线", 1, 1, 0, "m=M模块长度，n=高度，参数=凸出距离");
            T(BuildingAssetType.Showcase, "橱窗", 1, 0, 1, "m×n=洞口尺寸，参数=默认离地高度");
            T(BuildingAssetType.Balcony, "阳台", 0, 1, 0, "m=M模块长度，n=围栏高度，参数=围栏厚度");
            T(BuildingAssetType.Decoration, "装饰物", 1, 0, 0, "m×n=占据空间，参数=默认挂点高度");
            T(BuildingAssetType.Wallpaper, "墙纸", 0, 0, 0, "m×n=贴图平铺尺寸");

            A(100001, "平檐屋顶", BuildingAssetType.Roof, 1, 0.45f, 1, 0, "#8C8C8C", 0.35f);
            A(100002, "女儿墙屋顶", BuildingAssetType.Roof, 1, 0.9f, 0, 1, "#B5A48F", 0.08f);
            A(100003, "叠涩檐口", BuildingAssetType.Roof, 1, 0.6f, 0, 2, "#6E5A4A", 0.4f);

            A(200001, "方柱", BuildingAssetType.Corner, 0.25f, 0.25f, 1, 0, "#E8E2D6", 0.05f);
            A(200002, "砖柱", BuildingAssetType.Corner, 0.3f, 0.3f, 0, 1, "#A0522D", 0.06f);
            A(200003, "细线倒角", BuildingAssetType.Corner, 0.15f, 0.15f, 0, 0, "#5A5A5A", 0.02f);

            A(300001, "平腰线", BuildingAssetType.Mezzanine, 1, 0.3f, 1, 0, "#CFC8BA", 0.12f);
            A(300002, "双线腰线", BuildingAssetType.Mezzanine, 1, 0.4f, 0, 1, "#8B7D6B", 0.15f);

            A(400001, "十字窗", BuildingAssetType.Window, 1.0f, 1.4f, 1, 0, "#FFFFFF", 0.9f);
            A(400002, "长窗", BuildingAssetType.Window, 0.8f, 1.8f, 0, 1, "#3C3C3C", 0.6f);
            A(400003, "宽窗", BuildingAssetType.Window, 1.8f, 1.2f, 0, 0, "#6B4F3A", 1.0f);

            A(500001, "木门", BuildingAssetType.Door, 1.0f, 2.1f, 1, 0, "#7A5230", 0);
            A(500002, "双开门", BuildingAssetType.Door, 1.6f, 2.2f, 0, 1, "#2F4F4F", 0);
            A(500003, "玻璃门", BuildingAssetType.Door, 1.2f, 2.2f, 0, 2, "#444444", 0);

            A(600001, "石材踢脚线", BuildingAssetType.Baseboard, 1, 0.25f, 1, 0, "#6E6E6E", 0.05f);
            A(600002, "高踢脚线", BuildingAssetType.Baseboard, 1, 0.45f, 0, 1, "#4A4A4A", 0.06f);

            A(700001, "落地橱窗", BuildingAssetType.Showcase, 2.4f, 2.4f, 1, 0, "#2B2B2B", 0.15f);
            A(700002, "小橱窗", BuildingAssetType.Showcase, 1.6f, 1.6f, 0, 1, "#8B5A2B", 0.6f);

            A(800001, "铁艺栏杆", BuildingAssetType.Balcony, 1, 1.0f, 1, 0, "#2E2E2E", 0.05f);
            A(800002, "实墙栏板", BuildingAssetType.Balcony, 1, 0.9f, 0, 1, "#D8D0C0", 0.12f);

            A(900001, "绿植", BuildingAssetType.Decoration, 0.7f, 1.1f, 1, 0, "#3C8D2F", 0);
            A(900002, "招牌", BuildingAssetType.Decoration, 1.8f, 0.6f, 0, 1, "#B22222", 2.3f);
            A(900003, "壁灯", BuildingAssetType.Decoration, 0.3f, 0.4f, 0, 2, "#F2C14E", 2.0f);
            // 广告牌（style 3）：m×n 为外框尺寸，屏幕 = 外框四周各缩进 0.1 米；1 米 = 32 像素
            A(900004, "小广告牌 1×1", BuildingAssetType.Decoration, 1.2f, 1.2f, 0, 3, "#2B2B2B", 1.8f);
            A(900005, "横幅广告牌 2×1", BuildingAssetType.Decoration, 2.2f, 1.2f, 0, 3, "#2B2B2B", 1.8f);
            A(900006, "大广告牌 3×2", BuildingAssetType.Decoration, 3.2f, 2.2f, 0, 3, "#2B2B2B", 1.2f);
            A(900007, "竖幅广告牌 1×2", BuildingAssetType.Decoration, 1.2f, 2.2f, 0, 3, "#2B2B2B", 1.0f);

            A(1000001, "米白涂料", BuildingAssetType.Wallpaper, 1, 1, 1, 0, "#EFE6D2", 0);
            A(1000002, "红砖", BuildingAssetType.Wallpaper, 1, 1, 0, 1, "#B5523B", 0);
            A(1000003, "灰色石材", BuildingAssetType.Wallpaper, 1.2f, 1.2f, 0, 2, "#8A8D91", 0);
            A(1000004, "木板", BuildingAssetType.Wallpaper, 1, 1, 0, 3, "#A67B5B", 0);
            return d;
        }
    }
}
