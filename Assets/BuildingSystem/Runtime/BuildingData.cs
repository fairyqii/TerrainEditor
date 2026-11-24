using System;
using System.Collections.Generic;
using UnityEngine;

namespace ModularBuilding
{
    /// <summary>建筑形状。L形：凸出部分在左/右；五边形：斜边在右下/左下</summary>
    public enum BuildingShape
    {
        Rect = 0,
        LLeft = 1,
        LRight = 2,
        PentaLeft = 3,
        PentaRight = 4,
    }

    /// <summary>墙面上的可添加组件：门、窗、橱窗、装饰物</summary>
    [Serializable]
    public class PlacedItem
    {
        public int uid;
        public int assetId;
        /// <summary>楼层 0=一楼 1=二楼</summary>
        public int floor;
        /// <summary>墙面编号（外轮廓的第几条边）</summary>
        public int edge;
        /// <summary>沿墙面的中心位置（从墙面起点量起）</summary>
        public float u;
        /// <summary>底边离本层地面的高度</summary>
        public float v;
        /// <summary>广告牌 LED 屏幕的绘制内容（其它组件为空）</summary>
        public Pixel.PixelArt art;

        public PlacedItem Clone()
        {
            var c = (PlacedItem)MemberwiseClone();
            c.art = art?.Clone();
            return c;
        }
    }

    /// <summary>建筑基本信息 + 玩家的修改（完整描述一栋建筑，可序列化）</summary>
    [Serializable]
    public class BuildingInfo
    {
        public const int MinSize = 2, MaxSize = 30;
        public const float MinFloorHeight = 2f, MaxFloorHeight = 6f;
        public const float MaxIndent = 3f;
        public static readonly float MinSlant = 2f * Mathf.Sqrt(2f);

        public BuildingShape shape = BuildingShape.Rect;
        /// <summary>矩形 / 五边形的尺寸；L 形时为矩形 A（上方横向矩形）</summary>
        public int width = 8, depth = 6;
        /// <summary>L 形的矩形 B（下方矩形，靠左或靠右对齐）</summary>
        public int widthB = 3, depthB = 4;
        /// <summary>五边形斜边长度（≥ 2√2）</summary>
        public float slant = 2.83f;
        /// <summary>五边形斜边与底边夹角，默认 45°</summary>
        public float slantAngle = 45f;

        /// <summary>层数 1~2</summary>
        public int floors = 2;
        public List<float> floorHeights = new List<float> { 3.5f, 3f };
        /// <summary>一楼 / 二楼各墙面向内缩进距离</summary>
        public List<float> indent1 = new List<float>();
        public List<float> indent2 = new List<float>();

        public int roofId;
        public int cornerId;
        /// <summary>0 = 已删除</summary>
        public int mezzanineId;
        /// <summary>0 = 已删除</summary>
        public int baseboardId;
        public int balconyId;
        /// <summary>每层的墙纸</summary>
        public List<int> wallpaperIds = new List<int> { 0, 0 };

        public List<PlacedItem> items = new List<PlacedItem>();
        public int nextUid = 1;

        public List<float> Indents(int floor) => floor == 0 ? indent1 : indent2;
        public float FloorHeight(int f) => floorHeights[Mathf.Clamp(f, 0, floorHeights.Count - 1)];
        public float FloorBase(int f) => f <= 0 ? 0 : FloorHeight(0);
        public float TotalHeight => FloorBase(floors - 1) + FloorHeight(floors - 1);

        public PlacedItem FindItem(int uid) => items.Find(i => i.uid == uid);

        public BuildingInfo Clone()
        {
            var c = (BuildingInfo)MemberwiseClone();
            c.floorHeights = new List<float>(floorHeights);
            c.indent1 = new List<float>(indent1);
            c.indent2 = new List<float>(indent2);
            c.wallpaperIds = new List<int>(wallpaperIds);
            c.items = items.ConvertAll(i => i.Clone());
            return c;
        }

        /// <summary>五边形斜边在底边 / 侧边上的投影长度</summary>
        public void SlantLegs(out float cx, out float cz)
        {
            float a = slantAngle * Mathf.Deg2Rad;
            cx = slant * Mathf.Cos(a);
            cz = slant * Mathf.Sin(a);
        }

        /// <summary>修正所有数值到合法范围（不依赖配置）</summary>
        public void Sanitize()
        {
            width = Mathf.Clamp(width, MinSize, MaxSize);
            depth = Mathf.Clamp(depth, MinSize, MaxSize);
            switch (shape)
            {
                case BuildingShape.LLeft:
                case BuildingShape.LRight:
                    // 矩形 B 比 A 窄，台阶处至少留 2 米墙面
                    width = Mathf.Max(width, 4);
                    widthB = Mathf.Clamp(widthB, MinSize, width - 2);
                    depthB = Mathf.Clamp(depthB, MinSize, MaxSize);
                    break;
                case BuildingShape.PentaLeft:
                case BuildingShape.PentaRight:
                {
                    width = Mathf.Max(width, 4);
                    depth = Mathf.Max(depth, 4);
                    slantAngle = Mathf.Clamp(slantAngle, 30f, 60f);
                    // 斜边两端各至少留 2 米直墙
                    float a = slantAngle * Mathf.Deg2Rad;
                    float max = Mathf.Min((width - 2) / Mathf.Cos(a), (depth - 2) / Mathf.Sin(a));
                    slant = Mathf.Clamp(slant, MinSlant, Mathf.Max(MinSlant, max));
                    if (slant > max) // 尺寸太小放不下最短斜边：把尺寸放大
                    {
                        SlantLegs(out float cx, out float cz);
                        width = Mathf.Max(width, Mathf.CeilToInt(cx + 2));
                        depth = Mathf.Max(depth, Mathf.CeilToInt(cz + 2));
                    }
                    break;
                }
            }

            floors = Mathf.Clamp(floors, 1, 2);
            while (floorHeights.Count < 2) floorHeights.Add(3f);
            for (int i = 0; i < floorHeights.Count; i++)
                floorHeights[i] = Mathf.Clamp(floorHeights[i], MinFloorHeight, MaxFloorHeight);
            while (wallpaperIds.Count < 2) wallpaperIds.Add(0);

            int edges = EdgeCount(shape);
            Resize(indent1, edges);
            Resize(indent2, edges);
            for (int i = 0; i < edges; i++)
            {
                indent1[i] = Mathf.Clamp(indent1[i], 0, MaxIndent);
                indent2[i] = Mathf.Clamp(indent2[i], 0, MaxIndent);
            }

            items.RemoveAll(it => it == null || it.floor < 0 || it.floor >= floors || it.edge < 0 || it.edge >= edges);
        }

        static void Resize(List<float> l, int n)
        {
            while (l.Count < n) l.Add(0);
            if (l.Count > n) l.RemoveRange(n, l.Count - n);
        }

        public static int EdgeCount(BuildingShape s)
        {
            switch (s)
            {
                case BuildingShape.LLeft:
                case BuildingShape.LRight: return 6;
                case BuildingShape.PentaLeft:
                case BuildingShape.PentaRight: return 5;
                default: return 4;
            }
        }

        /// <summary>结构组件改为配置中的默认样式（可删除的组件也恢复）</summary>
        public void ApplyDefaultStyles(BuildingConfig cfg)
        {
            roofId = cfg.Default(BuildingAssetType.Roof)?.id ?? 0;
            cornerId = cfg.Default(BuildingAssetType.Corner)?.id ?? 0;
            mezzanineId = cfg.Default(BuildingAssetType.Mezzanine)?.id ?? 0;
            baseboardId = cfg.Default(BuildingAssetType.Baseboard)?.id ?? 0;
            balconyId = cfg.Default(BuildingAssetType.Balcony)?.id ?? 0;
            int wp = cfg.Default(BuildingAssetType.Wallpaper)?.id ?? 0;
            for (int i = 0; i < wallpaperIds.Count; i++) wallpaperIds[i] = wp;
        }

        /// <summary>配置中不存在的样式改回默认（已删除的可删除组件保持删除）</summary>
        public void ValidateStyles(BuildingConfig cfg)
        {
            int Fix(int id, BuildingAssetType t, bool deletable)
            {
                if (deletable && id == 0) return 0;
                return cfg.GetOrDefault(id, t)?.id ?? 0;
            }
            roofId = Fix(roofId, BuildingAssetType.Roof, false);
            cornerId = Fix(cornerId, BuildingAssetType.Corner, false);
            mezzanineId = Fix(mezzanineId, BuildingAssetType.Mezzanine, true);
            baseboardId = Fix(baseboardId, BuildingAssetType.Baseboard, true);
            balconyId = Fix(balconyId, BuildingAssetType.Balcony, false);
            for (int i = 0; i < wallpaperIds.Count; i++) wallpaperIds[i] = Fix(wallpaperIds[i], BuildingAssetType.Wallpaper, false);
            items.RemoveAll(it => cfg.Get(it.assetId) == null);
        }
    }
}
