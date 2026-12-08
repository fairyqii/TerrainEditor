using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// 根据世界数据 + 拓扑求解结果，在场景中生成/刷新 Prefab 实例。
    /// 地形、地砖放入 Terrain 节点；地毯、家具放入 Item 节点。
    /// </summary>
    [InitializeOnLoad]
    public static class WorldBuilder
    {
        public const string WorldName = "TopoWorld";
        public const string TerrainName = "Terrain";
        public const string ItemName = "Item";

        class Group
        {
            public int assetId;
            public int rot;
            public string signature;
            public readonly List<GameObject> objects = new List<GameObject>();
        }

        class Index
        {
            /// <summary>锚点格 + 槽位 + 资产ID → 实例组（同一格同槽位可以有多个占据不重叠的物体）</summary>
            public readonly Dictionary<(CellSlot cellSlot, int assetId), Group> groups = new Dictionary<(CellSlot cellSlot, int assetId), Group>();
            /// <summary>有数据但没有生成任何实例的格子（无输出或Prefab缺失）</summary>
            public readonly HashSet<(CellSlot cellSlot, int assetId)> missing = new HashSet<(CellSlot cellSlot, int assetId)>();
        }

        static readonly Dictionary<int, Index> s_Index = new Dictionary<int, Index>();
        static readonly List<TopoOutput> s_Outputs = new List<TopoOutput>();
        static readonly List<PlacedObject> s_AnchorTmp = new List<PlacedObject>();

        /// <summary>隐藏高于该层的实例（int.MaxValue=不隐藏）</summary>
        public static int HideAboveLayer = int.MaxValue;

        static WorldBuilder()
        {
            Undo.undoRedoPerformed += OnUndoRedo;
            EditorSceneManager.sceneOpened += (s, m) => s_Index.Clear();
            EditorSceneManager.sceneClosed += s => s_Index.Clear();
            // 配置重新加载（资产表/拓扑被外部修改等）后，按新配置刷新场景
            TEDB.Reloaded += () => EditorApplication.delayCall += RefreshAllWorlds;
        }

        static void RefreshAllWorlds()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var map in Object.FindObjectsOfType<TopoWorldMap>()) RefreshAll(map, false);
        }

        // ================================================================== 世界对象

        public static TopoWorldMap FindWorld()
        {
            return Object.FindObjectOfType<TopoWorldMap>();
        }

        /// <summary>查找或创建世界：TopoWorld/Terrain、TopoWorld/Item</summary>
        /// <param name="undo">是否记录撤销（场景自动初始化时不记录，避免 Ctrl+Z 删掉世界节点）</param>
        public static TopoWorldMap EnsureWorld(bool undo = true)
        {
            var map = FindWorld();
            if (map == null)
            {
                var go = new GameObject(WorldName);
                if (undo) Undo.RegisterCreatedObjectUndo(go, "创建拓扑世界");
                map = go.AddComponent<TopoWorldMap>();
            }
            EnsureRoots(map, undo);
            return map;
        }

        public static void EnsureRoots(TopoWorldMap map, bool undo = true)
        {
            if (map.terrainRoot == null) map.terrainRoot = FindOrCreateChild(map.transform, TerrainName, undo);
            if (map.itemRoot == null) map.itemRoot = FindOrCreateChild(map.transform, ItemName, undo);
        }

        static Transform FindOrCreateChild(Transform parent, string name, bool undo)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            if (undo) Undo.RegisterCreatedObjectUndo(go, "创建节点");
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        // ================================================================== 实例索引

        static Index GetIndex(TopoWorldMap map)
        {
            int key = map.GetInstanceID();
            if (s_Index.TryGetValue(key, out var idx)) return idx;
            idx = new Index();
            s_Index[key] = idx;
            Scan(map, idx);
            return idx;
        }

        static void Scan(TopoWorldMap map, Index idx)
        {
            idx.groups.Clear();
            idx.missing.Clear();
            foreach (var root in new[] { map.terrainRoot, map.itemRoot })
            {
                if (root == null) continue;
                foreach (var inst in root.GetComponentsInChildren<TopoInstance>(true))
                {
                    var k = (new CellSlot(inst.cell, inst.slot), inst.assetId);
                    if (!idx.groups.TryGetValue(k, out var g))
                    {
                        g = new Group { assetId = inst.assetId, rot = inst.rot, signature = inst.signature };
                        idx.groups[k] = g;
                    }
                    g.objects.Add(inst.gameObject);
                }
            }
        }

        public static void InvalidateIndex(TopoWorldMap map)
        {
            if (map != null) s_Index.Remove(map.GetInstanceID());
        }

        public static IEnumerable<(CellSlot cellSlot, int assetId)> MissingCells(TopoWorldMap map) => GetIndex(map).missing;

        public static List<GameObject> GetInstances(TopoWorldMap map, CellSlot key, int assetId)
        {
            return GetIndex(map).groups.TryGetValue((key, assetId), out var g) ? g.objects : null;
        }

        // ================================================================== 刷新

        /// <summary>刷新这些格子及其周围 3x3x3 范围内所有物体的拓扑</summary>
        public static void RefreshAround(TopoWorldMap map, IEnumerable<Vector3Int> changedCells)
        {
            if (map == null) return;
            var db = TEDB.DB;
            map.EnsureCache(db);
            EnsureRoots(map);
            var idx = GetIndex(map);

            var targets = new HashSet<(CellSlot cellSlot, int assetId)>();
            foreach (var c in changedCells)
            {
                for (int s = 0; s < TEDefine.SlotCount; s++)
                {
                    // 锚点就在这一格的物体
                    map.GetAnchors(c, s, s_AnchorTmp);
                    foreach (var p in s_AnchorTmp) targets.Add(p.AnchorKey);
                    // 占据这一格的物体：锚点可能在别处（如中空物体，锚点格本身不被占据）
                    var owner = map.GetOwner(c, s);
                    if (owner != null) targets.Add(owner.AnchorKey);
                }
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var n = c + new Vector3Int(dx, dy, dz);
                    for (int s = 0; s < TEDefine.SlotCount; s++)
                    {
                        map.GetAnchors(n, s, s_AnchorTmp);
                        foreach (var p in s_AnchorTmp) targets.Add(p.AnchorKey);
                    }
                }
            }

            // 已有实例分布在变化格子上的，也一并刷新（数据里已经没有的物体在这里清掉）
            var changedSet = new HashSet<Vector3Int>(changedCells);
            foreach (var kv in idx.groups)
                if (changedSet.Contains(kv.Key.cellSlot.cell)) targets.Add(kv.Key);

            foreach (var k in targets) RefreshOne(map, db, idx, k, false);
            MarkDirty(map);
        }

        /// <summary>
        /// 变体：物体自身拓扑没有任何规则命中时，把这一格的物体直接换成变体链上第一个有规则命中的ID，
        /// 并重新检查它周围的格子，直到没有变化；变体链上都没有命中 → 这一格不变。被换掉的格子会追加到 changedCells。
        /// </summary>
        public static void ApplyVariants(TopoWorldMap map, TopoDatabase db, List<Vector3Int> changedCells)
        {
            var queue = new Queue<Vector3Int>();
            var queued = new HashSet<Vector3Int>();
            var tried = new HashSet<(Vector3Int, int)>(); // 循环保护：同一格不会再换成已经换过的ID

            void Enqueue(Vector3Int c)
            {
                if (queued.Add(c)) queue.Enqueue(c);
            }

            void EnqueueAround(Vector3Int c)
            {
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                    Enqueue(c + new Vector3Int(dx, dy, dz));
            }

            // 先检查绘制 / 删除的格子，再检查它们周围
            foreach (var c in changedCells) Enqueue(c);
            foreach (var c in changedCells) EnqueueAround(c);

            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                queued.Remove(c);
                for (int s = 0; s < TEDefine.SlotCount; s++)
                {
                    // 同一格同槽位可能有多个物体（如棚子和它下面的箱子），逐个处理
                    map.GetAnchors(c, s, s_AnchorTmp);
                    if (s_AnchorTmp.Count == 0) continue;
                    var anchors = new List<PlacedObject>(s_AnchorTmp);
                    foreach (var p in anchors)
                    {
                        int id = TopologyResolver.PlaceableId(db, map, c, p.assetId);
                        if (id == 0 || id == p.assetId) continue; // 不变
                        var v = db.GetAsset(id);
                        // 忽略被换掉的物体本身，其它物体（含同格的不同物体）不能重叠
                        if (!tried.Add((c, v.id)) || !map.CanPlace(db, c, v, p.rot, null, p)) continue;
                        int rot = p.rot, oldId = p.assetId;
                        map.Remove(p, changedCells);
                        map.Place(db, c, v, rot, false, changedCells);
                        if (s == TerrainSlot) SyncTile(map, db, c, oldId, changedCells);
                        EnqueueAround(c);
                    }
                }
            }
        }

        static readonly int TerrainSlot = TEDefine.SlotOfType1((int)ObjectType1.Terrain);
        static readonly int TileSlot = TEDefine.SlotOfType1((int)ObjectType1.Tile);

        /// <summary>
        /// 地形变化后同步这一格的地砖（地形 = 地形 + 关联地砖，地形也可以没有关联地砖）：
        /// - 没有地形，或地形没有地砖面（如水）→ 删除这一格的地砖
        /// - 原地形的关联地砖 → 换成新地形的关联地砖；新地形没有关联地砖时删除
        /// - 手动铺的其它地砖保留；空的格子铺上新地形的关联地砖
        /// oldTerrainId：变化前的地形（新画的格子为 0）。被修改的格子追加到 changedCells
        /// </summary>
        public static void SyncTile(TopoWorldMap map, TopoDatabase db, Vector3Int cell, int oldTerrainId, List<Vector3Int> changedCells)
        {
            var tile = map.GetAnchor(cell, TileSlot);
            int tileId = 0;
            bool hasFace = map.GetAnchor(cell, TerrainSlot) != null && TopologyResolver.TileFaceOf(db, map, cell, out tileId);
            if (!hasFace)
            {
                if (tile != null) map.Remove(tile, changedCells);
                return;
            }
            if (tile != null)
            {
                if (tile.assetId == tileId || !TopologyResolver.IsDefaultTileOf(db, oldTerrainId, tile.assetId)) return; // 相同 / 手动铺的地砖保留
                map.Remove(tile, changedCells);
            }
            var assoc = tileId > 0 ? db.GetAsset(tileId) : null;
            if (assoc != null && assoc.IsTile) map.Place(db, cell, assoc, 0, true, changedCells);
        }

        /// <summary>刷新全部物体；force=true 时销毁重建所有实例</summary>
        public static void RefreshAll(TopoWorldMap map, bool force)
        {
            if (map == null) return;
            var db = TEDB.DB;
            map.InvalidateCache();
            map.EnsureCache(db);
            EnsureRoots(map);

            if (force)
            {
                DestroyAllInstances(map);
                InvalidateIndex(map);
            }
            var idx = GetIndex(map);

            var keys = new HashSet<(CellSlot cellSlot, int assetId)>();
            foreach (var p in map.Objects) keys.Add(p.AnchorKey);
            foreach (var k in idx.groups.Keys) keys.Add(k);

            bool changed = force || map.DataFixed;
            map.DataFixed = false;
            int i = 0, total = keys.Count;
            try
            {
                foreach (var k in keys)
                {
                    if (total > 2000 && (i++ % 500) == 0)
                        EditorUtility.DisplayProgressBar("拓扑刷新", $"正在刷新 {i}/{total}", i / (float)total);
                    changed |= RefreshOne(map, db, idx, k, force);
                }
            }
            finally
            {
                if (total > 2000) EditorUtility.ClearProgressBar();
            }
            if (HideAboveLayer != int.MaxValue) ApplyLayerVisibility(map);
            // 没有任何变化时不标记场景已修改
            if (changed) MarkDirty(map);
        }

        /// <summary>撤销/重做后：比较数据与实例的差异，只刷新变化的部分</summary>
        public static void SyncWithData(TopoWorldMap map)
        {
            if (map == null) return;
            var db = TEDB.DB;
            map.InvalidateCache();
            map.EnsureCache(db);
            var idx = GetIndex(map);

            var changed = new List<Vector3Int>();
            foreach (var kv in idx.groups)
            {
                var p = map.GetAnchor(kv.Key.cellSlot.cell, kv.Key.cellSlot.slot, kv.Key.assetId);
                if (p == null || p.rot != kv.Value.rot) changed.Add(kv.Key.cellSlot.cell);
            }
            foreach (var p in map.Objects)
            {
                if (!idx.groups.ContainsKey(p.AnchorKey)) changed.Add(p.Cell);
            }
            if (changed.Count > 0) RefreshAround(map, changed);
        }

        static void OnUndoRedo()
        {
            if (!TEDB.Loaded) return;
            foreach (var map in Object.FindObjectsOfType<TopoWorldMap>())
            {
                // 实例可能被 Unity 撤销系统删除/恢复，重新扫描
                InvalidateIndex(map);
                SyncWithData(map);
            }
        }

        /// <summary>刷新一个物体（锚点格 + 槽位 + 资产）的实例，返回场景是否有改动</summary>
        static bool RefreshOne(TopoWorldMap map, TopoDatabase db, Index idx, (CellSlot cellSlot, int assetId) key, bool force)
        {
            var cell = key.cellSlot.cell;
            var p = map.GetAnchor(cell, key.cellSlot.slot, key.assetId);
            idx.groups.TryGetValue(key, out var group);

            if (p == null)
            {
                idx.missing.Remove(key);
                if (group == null) return false;
                DestroyGroup(idx, key, group);
                return true;
            }

            TopologyResolver.Resolve(db, map, cell, p.assetId, p.rot, s_Outputs);
            string sig = Signature(db, p, s_Outputs);
            var parent = TEDefine.SlotInTerrainRoot(key.cellSlot.slot) ? map.terrainRoot : map.itemRoot;

            if (!force && group != null && group.signature == sig && group.objects.TrueForAll(o => o != null))
            {
                group.assetId = p.assetId;
                group.rot = p.rot;
                // 结果没变，但所在节点不对（地形/地砖 → Terrain，地毯/家具 → Item）时移动过去
                bool moved = false;
                foreach (var o in group.objects)
                {
                    if (o.transform.parent == parent) continue;
                    o.transform.SetParent(parent, false);
                    moved = true;
                }
                return moved;
            }

            if (group != null) DestroyGroup(idx, key, group);
            group = new Group { assetId = p.assetId, rot = p.rot, signature = sig };
            idx.groups[key] = group;

            var basePos = map.CellToLocal(cell);
            foreach (var o in s_Outputs)
            {
                var prefab = TEDB.LoadPrefab(o.prefabPath);
                if (prefab == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                if (go == null) continue;

                var rot = Quaternion.Euler(0, o.rotY, 0);
                var scale = prefab.transform.localScale;
                var pivotFix = Vector3.zero;
                var pe = o.prefabId > 0 ? db.GetPrefab(o.prefabId) : null;
                if (pe != null) pivotFix = rot * pe.offset;

                var t = go.transform;
                t.localPosition = basePos + o.localPos + pivotFix;
                t.localRotation = rot * prefab.transform.localRotation;
                t.localScale = scale;
                go.name = $"{prefab.name}_{cell.x}_{cell.y}_{cell.z}";
                ApplyMaterials(go, o);

                var inst = go.AddComponent<TopoInstance>();
                inst.cell = cell;
                inst.slot = key.cellSlot.slot;
                inst.assetId = p.assetId;
                inst.rot = p.rot;
                inst.prefabId = o.prefabId;
                inst.signature = sig;
                group.objects.Add(go);

                if (cell.y > HideAboveLayer) SceneVisibilityManager.instance.Hide(go, true);
            }

            if (group.objects.Count == 0) idx.missing.Add(key);
            else idx.missing.Remove(key);
            return true;
        }

        /// <summary>赋予材质：所有材质槽换成 material（只改实例的 sharedMaterials，不创建材质副本）；为空 = Prefab 默认材质</summary>
        static void ApplyMaterials(GameObject go, TopoOutput o)
        {
            var mat = TEDB.LoadMaterial(o.material);
            if (mat == null) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
            }
        }

        static string Signature(TopoDatabase db, PlacedObject p, List<TopoOutput> outputs)
        {
            var sb = new StringBuilder();
            sb.Append(p.assetId).Append(':').Append(p.rot);
            foreach (var o in outputs)
            {
                sb.Append('|').Append(o.prefabId).Append(',').Append(o.prefabPath)
                    .Append(',').Append(o.localPos.x.ToString("F3")).Append(',').Append(o.localPos.y.ToString("F3")).Append(',').Append(o.localPos.z.ToString("F3"))
                    .Append(',').Append(o.rotY.ToString("F1"))
                    .Append(',').Append(o.material);
                if (o.prefabId > 0)
                {
                    var pe = db.GetPrefab(o.prefabId);
                    if (pe != null) sb.Append(',').Append(pe.offset.ToString("F3"));
                }
            }
            return sb.ToString();
        }

        static void DestroyGroup(Index idx, (CellSlot cellSlot, int assetId) key, Group g)
        {
            foreach (var go in g.objects)
                if (go != null) Object.DestroyImmediate(go);
            idx.groups.Remove(key);
        }

        static void DestroyAllInstances(TopoWorldMap map)
        {
            foreach (var root in new[] { map.terrainRoot, map.itemRoot })
            {
                if (root == null) continue;
                var list = root.GetComponentsInChildren<TopoInstance>(true);
                foreach (var inst in list)
                    if (inst != null) Object.DestroyImmediate(inst.gameObject);
            }
        }

        /// <summary>清空世界的全部数据与实例</summary>
        public static void ClearWorld(TopoWorldMap map)
        {
            Undo.RecordObject(map, "清空拓扑世界");
            map.ClearAll();
            DestroyAllInstances(map);
            InvalidateIndex(map);
            MarkDirty(map);
        }

        // ================================================================== 显示

        public static void ApplyLayerVisibility(TopoWorldMap map)
        {
            if (map == null) return;
            var idx = GetIndex(map);
            var svm = SceneVisibilityManager.instance;
            var hide = new List<GameObject>();
            var show = new List<GameObject>();
            foreach (var kv in idx.groups)
            {
                var list = kv.Key.cellSlot.cell.y > HideAboveLayer ? hide : show;
                foreach (var go in kv.Value.objects)
                    if (go != null) list.Add(go);
            }
            if (hide.Count > 0) svm.Hide(hide.ToArray(), true);
            if (show.Count > 0) svm.Show(show.ToArray(), true);
        }

        static void MarkDirty(TopoWorldMap map)
        {
            if (map != null && !Application.isPlaying) EditorSceneManager.MarkSceneDirty(map.gameObject.scene);
        }

        /// <summary>求解某格的信息（用于悬停提示）</summary>
        public static string Describe(TopoWorldMap map, Vector3Int cell, int slot)
        {
            var db = TEDB.DB;
            map.EnsureCache(db);
            var owner = map.GetOwner(cell, slot);
            if (owner == null) return null;
            var info = new ResolveInfo();
            var outs = new List<TopoOutput>();
            TopologyResolver.Resolve(db, map, owner.Cell, owner.assetId, owner.rot, outs, info);
            var anchorNote = owner.Cell != cell ? $"（被 {owner.Cell} 的多格物体占据）" : "";
            return $"{TEDB.AssetLabel(owner.assetId)}{anchorNote}  输出{outs.Count}个  {info}";
        }
    }
}
