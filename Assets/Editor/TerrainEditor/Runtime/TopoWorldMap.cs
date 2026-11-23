using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>场景中摆放的一个逻辑物体（只记录数据，表现由拓扑求解生成）</summary>
    [Serializable]
    public class PlacedObject
    {
        public int x;
        /// <summary>层（高度 = layer * 层高）</summary>
        public int layer;
        public int z;
        public int assetId;
        /// <summary>槽位 0地形 1地砖 2地毯 3家具（= 一级类型-1）</summary>
        public int slot;
        /// <summary>摆放旋转 0..3（×90°），仅对无拓扑的物体生效，同时影响占据空间</summary>
        public int rot;

        public Vector3Int Cell => new Vector3Int(x, layer, z);
        public CellSlot Key => new CellSlot(Cell, slot);

        public PlacedObject Clone() => (PlacedObject)MemberwiseClone();
    }

    /// <summary>
    /// 拓扑世界数据组件。保存所有摆放数据，并维护占据空间缓存，供拓扑求解查询。
    /// 场景层级：TopoWorld / Terrain（地形+地砖） 、 TopoWorld / Item（地毯+家具）
    /// </summary>
    [DisallowMultipleComponent]
    public class TopoWorldMap : MonoBehaviour, ITopoWorldQuery
    {
        [Tooltip("水平网格尺寸")] public float cellSize = TEDefine.DefaultCellSize;
        [Tooltip("层高：每1.5为一层")] public float layerHeight = TEDefine.DefaultLayerHeight;
        public Transform terrainRoot;
        public Transform itemRoot;
        [Tooltip("场景数据文件（Assets相对路径），为空时使用 SceneData/<场景名>.json")]
        public string dataPath = "";
        [Tooltip("保存Unity场景时自动保存数据文件")]
        public bool autoSaveOnSceneSave = true;

        [SerializeField] List<PlacedObject> objects = new List<PlacedObject>();

        [NonSerialized] Dictionary<CellSlot, PlacedObject> m_Anchors;
        [NonSerialized] Dictionary<CellSlot, PlacedObject> m_Occupy;
        [NonSerialized] Dictionary<PlacedObject, List<Vector3Int>> m_OccCells;
        [NonSerialized] bool m_CacheValid;
        [NonSerialized] TopoDatabase m_CacheDb;

        static readonly List<Vector3Int> s_Cells = new List<Vector3Int>();

        public IReadOnlyList<PlacedObject> Objects => objects;

        /// <summary>重建缓存时修正过数据（槽位/重复项），需要标记场景已修改</summary>
        [NonSerialized] public bool DataFixed;
        public int Count => objects.Count;

        // ------------------------------------------------------------ 坐标

        public Vector3 CellToLocal(Vector3Int c) => new Vector3(c.x * cellSize, c.y * layerHeight, c.z * cellSize);
        public Vector3 CellToWorld(Vector3Int c) => transform.TransformPoint(CellToLocal(c));
        public float LayerToWorldY(int layer) => transform.position.y + layer * layerHeight;

        public Vector3Int WorldToCell(Vector3 world, int layer)
        {
            var l = transform.InverseTransformPoint(world);
            return new Vector3Int(Mathf.RoundToInt(l.x / cellSize), layer, Mathf.RoundToInt(l.z / cellSize));
        }

        // ------------------------------------------------------------ 缓存

        public void InvalidateCache() => m_CacheValid = false;

        public void EnsureCache(TopoDatabase db)
        {
            if (m_CacheValid && m_CacheDb == db && m_Anchors != null) return;
            m_CacheDb = db;
            m_Anchors = new Dictionary<CellSlot, PlacedObject>();
            m_Occupy = new Dictionary<CellSlot, PlacedObject>();
            m_OccCells = new Dictionary<PlacedObject, List<Vector3Int>>();

            for (int i = objects.Count - 1; i >= 0; i--)
            {
                var p = objects[i];
                if (p == null) { objects.RemoveAt(i); continue; }
                // 槽位以资产表的一级类型为准（资产表修改了一级类型后自动修正）
                var a = db?.GetAsset(p.assetId);
                if (a != null && TEDefine.IsValidType1(a.type1) && a.Slot != p.slot)
                {
                    p.slot = a.Slot;
                    DataFixed = true;
                }
                // 去掉重复锚点（异常数据保护）
                if (m_Anchors.ContainsKey(p.Key)) { objects.RemoveAt(i); DataFixed = true; continue; }
                m_Anchors.Add(p.Key, p);
            }
            foreach (var p in objects) AddOccupy(db, p);
            m_CacheValid = true;
        }

        void AddOccupy(TopoDatabase db, PlacedObject p)
        {
            var asset = db?.GetAsset(p.assetId);
            var cells = new List<Vector3Int>();
            if (asset != null) OccupyUtil.GetCells(asset.occupy, p.Cell, p.rot, cellSize, layerHeight, cells);
            else cells.Add(p.Cell);
            m_OccCells[p] = cells;
            foreach (var c in cells)
            {
                var k = new CellSlot(c, p.slot);
                if (!m_Occupy.ContainsKey(k)) m_Occupy[k] = p;
            }
        }

        void RemoveOccupy(PlacedObject p)
        {
            if (!m_OccCells.TryGetValue(p, out var cells)) return;
            foreach (var c in cells)
            {
                var k = new CellSlot(c, p.slot);
                if (m_Occupy.TryGetValue(k, out var o) && o == p) m_Occupy.Remove(k);
            }
            m_OccCells.Remove(p);
        }

        // ------------------------------------------------------------ 查询

        public int GetAssetAt(Vector3Int cell, int slot)
        {
            if (m_Occupy == null) return 0;
            return m_Occupy.TryGetValue(new CellSlot(cell, slot), out var p) ? p.assetId : 0;
        }

        /// <summary>获取占据该格该槽位的物体（可能是多格物体的非锚点格）</summary>
        public PlacedObject GetOwner(Vector3Int cell, int slot)
        {
            if (m_Occupy == null) return null;
            return m_Occupy.TryGetValue(new CellSlot(cell, slot), out var p) ? p : null;
        }

        public PlacedObject GetAnchor(Vector3Int cell, int slot)
        {
            if (m_Anchors == null) return null;
            return m_Anchors.TryGetValue(new CellSlot(cell, slot), out var p) ? p : null;
        }

        public List<Vector3Int> GetOccupiedCells(PlacedObject p)
        {
            return m_OccCells != null && m_OccCells.TryGetValue(p, out var c) ? c : null;
        }

        /// <summary>检查放置冲突（同槽位被其它物体占据）</summary>
        public bool CanPlace(TopoDatabase db, Vector3Int cell, AssetRow asset, int rot, List<PlacedObject> conflicts)
        {
            EnsureCache(db);
            conflicts?.Clear();
            int slot = asset.Slot;
            OccupyUtil.GetCells(asset.occupy, cell, rot, cellSize, layerHeight, s_Cells);
            bool ok = true;
            foreach (var c in s_Cells)
            {
                if (!m_Occupy.TryGetValue(new CellSlot(c, slot), out var owner)) continue;
                // 同锚点同槽位视为替换
                if (owner.Cell == cell) continue;
                ok = false;
                if (conflicts != null && !conflicts.Contains(owner)) conflicts.Add(owner);
            }
            return ok;
        }

        // ------------------------------------------------------------ 修改（调用前请 Undo.RecordObject）

        /// <summary>
        /// 放置物体。返回 null 表示被占据冲突阻止（forceReplace=false 时）。
        /// changedCells 输出所有受影响的格子（用于刷新周围拓扑）。
        /// </summary>
        public PlacedObject Place(TopoDatabase db, Vector3Int cell, AssetRow asset, int rot, bool forceReplace,
            List<Vector3Int> changedCells)
        {
            EnsureCache(db);
            int slot = asset.Slot;
            var existing = GetAnchor(cell, slot);
            if (existing != null && existing.assetId == asset.id && existing.rot == (rot & 3)) return existing;

            var conflicts = new List<PlacedObject>();
            if (!CanPlace(db, cell, asset, rot, conflicts))
            {
                if (!forceReplace) return null;
                foreach (var c in conflicts) Remove(c, changedCells);
            }
            if (existing != null) Remove(existing, changedCells);

            var p = new PlacedObject { x = cell.x, layer = cell.y, z = cell.z, assetId = asset.id, slot = slot, rot = rot & 3 };
            objects.Add(p);
            m_Anchors[p.Key] = p;
            AddOccupy(db, p);
            if (changedCells != null) changedCells.AddRange(m_OccCells[p]);
            return p;
        }

        public bool Remove(PlacedObject p, List<Vector3Int> changedCells)
        {
            if (p == null) return false;
            if (m_OccCells != null && m_OccCells.TryGetValue(p, out var cells) && changedCells != null)
                changedCells.AddRange(cells);
            else changedCells?.Add(p.Cell);
            RemoveOccupy(p);
            m_Anchors?.Remove(p.Key);
            return objects.Remove(p);
        }

        public bool RemoveAt(TopoDatabase db, Vector3Int cell, int slot, List<Vector3Int> changedCells)
        {
            EnsureCache(db);
            return Remove(GetOwner(cell, slot), changedCells);
        }

        public void ClearAll()
        {
            objects.Clear();
            InvalidateCache();
        }

        public void SetAll(List<PlacedObject> list)
        {
            objects = new List<PlacedObject>();
            if (list != null) foreach (var p in list) if (p != null) objects.Add(p.Clone());
            InvalidateCache();
        }

        /// <summary>最上层的物体（家具 > 地毯 > 地砖 > 地形）</summary>
        public PlacedObject GetTopmost(Vector3Int cell)
        {
            for (int s = TEDefine.SlotCount - 1; s >= 0; s--)
            {
                var p = GetOwner(cell, s);
                if (p != null) return p;
            }
            return null;
        }

        void OnValidate() => InvalidateCache();
    }
}
