using System;
using System.Collections.Generic;
using TerrainEditor;   // 你的地形编辑器的命名空间，TopoWorldMap 在这里
using UnityEngine;

/// <summary>
/// 行走数据：记录地图上每个"地面格子"能不能站人。
///
/// 数据从哪来：编辑器菜单 Tools → 寻路 → 烘焙行走数据（代码在 Editor/GridNavBaker.cs）。
///             烘焙时读取地图里的地形、地砖、家具，以及资产表里的二级类型，算好以后保存在场景里。
/// 谁会用：    角色移动（PlayerController）、以后的 A* 寻路，都只读这里，完全不需要碰撞体。
/// 挂在哪：    和 TopoWorldMap 同一个物体上（场景里的 TopoWorld）。第一次烘焙时会自动添加。
///
/// 坐标约定（和地形编辑器一致）：
///   格子坐标 Vector3Int(x, 层, z)。x、z 是水平第几格，y 是第几层
///   一个地面格子的"站立高度" = 这一层的底面高度，比如第 0 层是 y = 0，第 1 层是 y = 1.5
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TopoWorldMap))]
public class GridNavData : MonoBehaviour
{
    // [Serializable]：让这个结构体能保存进场景（烘焙结果要存下来）
    [Serializable]
    public struct NavCell
    {
        public Vector3Int cell;   // 格子坐标
        public bool walkable;     // 能不能站人
    }

    // ============ 烘焙规则：改完要重新烘焙才生效 ============
    [Header("烘焙规则（修改后要重新烘焙）")]
    [Tooltip("踩上去算不能走的二级类型 ID（资产表的二级类型列）。默认 102 = 水")]
    [SerializeField] private List<int> blockedType2 = new List<int> { 102 };

    [Tooltip("格子上有家具时是否挡路。地毯永远可以走")]
    [SerializeField] private bool furnitureBlocks = true;

    [Tooltip("可以穿过去的家具资产 ID，比如矮草、花")]
    [SerializeField] private List<int> walkableFurnitureIds = new List<int>();

    // ============ 运行时参数 ============
    [Header("运行时")]
    [Tooltip("从脚下往下最多找几层地面。超过这个层数还没找到，就当作下面是悬空的")]
    [SerializeField] private int maxFallLayers = 20;

    [Header("调试显示")]
    [Tooltip("选中这个物体时，在 Scene 视图里画出格子：绿色能走，红色不能走")]
    [SerializeField] private bool showGizmos = true;
    [Tooltip("只画 Scene 相机周围多少米以内的格子，格子太多时全画会卡")]
    [SerializeField] private float gizmoRange = 25f;

    // ============ 烘焙结果：由烘焙菜单写入，不要手动改 ============
    [Header("烘焙结果（只读）")]
    [SerializeField] private string bakeTime = "";
    [SerializeField, HideInInspector] private List<NavCell> cells = new List<NavCell>();

    private TopoWorldMap map;
    // 格子坐标 → 能不能走。List 适合保存，Dictionary 适合按坐标快速查
    // 不在字典里 = 这个格子没有地面
    private Dictionary<Vector3Int, bool> lookup;
    private BoundsInt bounds;   // 所有地面格子的范围，和 lookup 一起在第一次查询时算好

    // ---------------- 给烘焙工具用 ----------------
    public IReadOnlyList<int> BlockedType2 => blockedType2;
    public bool FurnitureBlocks => furnitureBlocks;
    public IReadOnlyList<int> WalkableFurnitureIds => walkableFurnitureIds;

    /// <summary>烘焙工具调用：写入新的烘焙结果</summary>
    public void SetBakedData(List<NavCell> newCells, string time)
    {
        cells = newCells;
        bakeTime = time;
        lookup = null;   // 旧的查询表和范围作废，下次查询时重建
    }

    // ---------------- 基本信息 ----------------
    public bool IsBaked => cells.Count > 0;
    public int CellCount => cells.Count;
    public IReadOnlyList<NavCell> Cells => cells;

    /// <summary>地图组件。用属性懒加载，这样编辑器里没运行时（画 Gizmos）也能用</summary>
    public TopoWorldMap Map
    {
        get
        {
            if (map == null) map = GetComponent<TopoWorldMap>();
            return map;
        }
    }

    public float CellSize => Map.cellSize;        // 一格多宽，米
    public float LayerHeight => Map.layerHeight;  // 一层多高，米

    void Awake()
    {
        if (!IsBaked)
            Debug.LogWarning("GridNavData 还没有烘焙：菜单 Tools → 寻路 → 烘焙行走数据。没烘焙时角色会认为脚下没有地面", this);
    }

    // 第一次查询时，把 List 转成 Dictionary，顺便算出所有格子的范围
    private void EnsureLookup()
    {
        if (lookup != null) return;
        lookup = new Dictionary<Vector3Int, bool>(cells.Count);
        if (cells.Count == 0)
        {
            bounds = new BoundsInt();
            return;
        }

        Vector3Int min = cells[0].cell, max = cells[0].cell;
        foreach (var c in cells)
        {
            lookup[c.cell] = c.walkable;
            // Vector3Int.Min / Max：每个分量分别取较小 / 较大的值
            min = Vector3Int.Min(min, c.cell);
            max = Vector3Int.Max(max, c.cell);
        }
        // BoundsInt(起点, 尺寸)：尺寸是"个数"，比如 x 从 -3 到 5 一共 9 格，所以 max - min 还要 + 1
        bounds = new BoundsInt(min, max - min + Vector3Int.one);
    }

    /// <summary>
    /// 所有地面格子的范围（格子坐标）。A* 网格按这个范围设置大小。
    /// bounds.xMin / xMax：x 方向第一格 / 最后一格的下一格（xMax 不包含在内），z、y 同理。没烘焙时返回空范围
    /// </summary>
    public BoundsInt GetCellBounds()
    {
        EnsureLookup();
        return bounds;
    }

    /// <summary>
    /// 从地图最高层往下找：这个水平位置最上面的地面在哪一格。
    /// 给 A* 用：A* 的普通网格（Grid Graph）每个位置只有一层，所以取最上面的地面。
    /// 返回 false：这个位置没有任何地面。找到以后用 IsWalkable(groundCell) 判断它能不能站人。
    /// </summary>
    public bool TryFindTopGround(Vector3 world, out Vector3Int groundCell)
    {
        EnsureLookup();
        for (int layer = bounds.yMax - 1; layer >= bounds.yMin; layer--)
        {
            Vector3Int c = Map.WorldToCell(world, layer);
            if (lookup.ContainsKey(c))
            {
                groundCell = c;
                return true;
            }
        }
        groundCell = default;
        return false;
    }

    // ================================================================ 查询格子

    /// <summary>这个格子有没有地面（地形或地砖）</summary>
    public bool HasGround(Vector3Int cell)
    {
        EnsureLookup();
        return lookup.ContainsKey(cell);
    }

    /// <summary>这个格子能不能站人：有地面，并且不是水、没被家具挡住、头顶没被封住</summary>
    public bool IsWalkable(Vector3Int cell)
    {
        EnsureLookup();
        return lookup.TryGetValue(cell, out bool walkable) && walkable;
    }

    // ================================================================ 坐标换算

    /// <summary>世界高度 → 第几层（往下取整）。层高 1.5 时：y = 0 是第 0 层，y = 2 是第 1 层</summary>
    public int WorldYToLayer(float worldY)
    {
        // + 0.001f：站在 y = 1.5 时，浮点误差可能算出 0.99999，加一点点避免被算到下一层
        return Mathf.FloorToInt((worldY - Map.transform.position.y) / Map.layerHeight + 0.001f);
    }

    /// <summary>世界坐标 → 格子坐标（层号按 y 计算）</summary>
    public Vector3Int WorldToCell(Vector3 world) => Map.WorldToCell(world, WorldYToLayer(world.y));

    /// <summary>世界坐标 → 格子坐标（层号直接指定）</summary>
    public Vector3Int WorldToCell(Vector3 world, int layer) => Map.WorldToCell(world, layer);

    /// <summary>格子坐标 → 世界坐标：格子水平方向的中心点，高度是这一格的站立高度</summary>
    public Vector3 CellToWorld(Vector3Int cell) => Map.CellToWorld(cell);

    /// <summary>某一层的站立高度（世界坐标 y）</summary>
    public float LayerToWorldY(int layer) => Map.LayerToWorldY(layer);

    // ================================================================ 给角色移动用

    /// <summary>
    /// 从 fromLayer 这一层开始往下找，找到这个位置下面第一个有地面的格子。
    /// 返回 false：一直到 maxFallLayers 层都没找到，说明下面是悬空的（比如地图边缘外面）。
    /// </summary>
    public bool TryFindGround(Vector3 world, int fromLayer, out Vector3Int groundCell)
    {
        for (int layer = fromLayer; layer >= fromLayer - maxFallLayers; layer--)
        {
            Vector3Int c = Map.WorldToCell(world, layer);
            if (HasGround(c))
            {
                groundCell = c;
                return true;
            }
        }
        groundCell = default;   // default：类型的默认值，Vector3Int 就是 (0, 0, 0)
        return false;
    }

    /// <summary>这个位置脚下的地面高度。从这个位置所在的层开始往下找</summary>
    public bool TryGetGroundHeight(Vector3 world, out float groundY)
    {
        if (TryFindGround(world, WorldYToLayer(world.y), out Vector3Int g))
        {
            groundY = LayerToWorldY(g.y);
            return true;
        }
        groundY = 0f;
        return false;
    }

    /// <summary>
    /// 脚在 feetLayer 层的角色，能不能走进 world 这个位置。
    /// 不能走的三种情况：
    ///   ① 前面那一格的上一层有地面 → 是一堵比脚高的墙（层高 1.5 米，跨不上去）
    ///   ② 往下一直没有地面 → 悬空，比如地图边缘外面
    ///   ③ 找到的地面不能站人 → 水、家具挡路
    /// 其他情况可以走；如果前面的地面比脚低，走过去以后会掉下去
    /// </summary>
    public bool CanEnter(Vector3 world, int feetLayer)
    {
        Vector3Int c = Map.WorldToCell(world, feetLayer);
        if (HasGround(c + Vector3Int.up)) return false;                   // ①
        if (!TryFindGround(world, feetLayer, out Vector3Int g)) return false;   // ②
        return IsWalkable(g);                                                   // ③
    }

    // ================================================================ 调试显示

    // 选中这个物体时，在 Scene 视图里画出 Scene 相机附近的格子
    void OnDrawGizmosSelected()
    {
        if (!showGizmos || cells.Count == 0) return;

        // Camera.current：在 OnDrawGizmos 里，它就是 Scene 视图的相机
        Camera cam = Camera.current;
        if (cam == null) return;
        Vector3 center = cam.transform.position;
        float rangeSqr = gizmoRange * gizmoRange;

        Vector3 size = new Vector3(CellSize * 0.9f, 0.05f, CellSize * 0.9f);   // 扁平的方块，略小于格子
        foreach (var c in cells)
        {
            Vector3 p = CellToWorld(c.cell);
            float dx = p.x - center.x, dz = p.z - center.z;
            if (dx * dx + dz * dz > rangeSqr) continue;   // 太远的不画

            Gizmos.color = c.walkable ? new Color(0f, 1f, 0f, 0.35f) : new Color(1f, 0f, 0f, 0.6f);
            Gizmos.DrawCube(p + Vector3.up * 0.03f, size);   // 往上抬一点，免得和地面重叠看不见
        }
    }
}
