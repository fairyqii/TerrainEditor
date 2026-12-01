using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>拓扑求解时对世界的查询接口</summary>
    public interface ITopoWorldQuery
    {
        /// <summary>返回占据 (cell, slot) 的物体资产ID，没有则返回0（包含多格物体的占据空间）</summary>
        int GetAssetAt(Vector3Int cell, int slot);
    }

    /// <summary>拓扑求解的一个输出实例</summary>
    public struct TopoOutput
    {
        /// <summary>Prefab配置ID；0 表示直接使用资产表的模型路径</summary>
        public int prefabId;
        public string prefabPath;
        /// <summary>相对格子中心的位置</summary>
        public Vector3 localPos;
        public float rotY;
        /// <summary>赋予的材质路径；为空 = Prefab 默认材质</summary>
        public string material;
        /// <summary>地砖面：所在格铺了普通地砖时换成地砖材质</summary>
        public bool tileFace;
        /// <summary>地砖面的关联地砖ID（绘制地形时自动铺上）</summary>
        public int tileId;
        /// <summary>按材质槽赋予的材质（特殊地砖用）；null 或某项为空 = 该槽保持默认材质</summary>
        public string[] slotMaterials;
    }

    /// <summary>求解过程信息（用于编辑器显示/调试）</summary>
    public class ResolveInfo
    {
        public readonly List<string> hits = new List<string>();
        public string source = "";
        public string warning = "";

        public void Clear()
        {
            hits.Clear();
            source = "";
            warning = "";
        }

        public override string ToString()
        {
            var s = source;
            if (hits.Count > 0) s += "\n命中: " + string.Join(", ", hits);
            if (!string.IsNullOrEmpty(warning)) s += "\n⚠ " + warning;
            return s;
        }
    }

    /// <summary>
    /// 拓扑求解器：根据周围 3x3x3 格子与规则计算一个格子应输出的 Prefab。
    /// 流程：按规则树判定（同一级可选平级 / 顺序，见 EvaluateGroup）→ 每条规则对勾选的旋转/镜像角度分别判定 → 命中则输出对应角度的 Prefab；
    /// 所有规则都未命中 → 执行变体（变体ID的拓扑，带循环保护；此时规则中的「自身ID」指变体ID）→ 仍未命中则使用资产表模型路径。
    /// </summary>
    public static class TopologyResolver
    {
        static readonly List<int> s_Contents = new List<int>(4);
        static readonly List<TopoOutput> s_TmpOutputs = new List<TopoOutput>();

        /// <summary>
        /// 这一格应放的ID：自身拓扑有规则命中（或没有拓扑）→ 自身；没有命中 → 沿变体链找第一个有规则命中的ID；
        /// 都没有命中且变体为空 → 0，表示这一格不发生任何改变。
        /// 普通地砖（填了材质）总是可以放：它的拓扑只是额外生成 Prefab（如包边），不影响铺设
        /// </summary>
        public static int PlaceableId(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int assetId)
        {
            var origin = db.GetAsset(assetId);
            if (origin == null) return 0;
            if (origin.IsTile && origin.HasMaterial) return assetId;
            var visited = new HashSet<int>();
            for (var a = origin; a != null && visited.Add(a.id); )
            {
                var topo = a.topologyId > 0 ? db.GetTopology(a.topologyId) : null;
                if (topo == null) return a.id;
                s_TmpOutputs.Clear();
                if (EvaluateTopology(db, world, cell, a.id, origin.Slot, topo, s_TmpOutputs, null)) return a.id;
                a = topo.variantId > 0 ? db.GetAsset(topo.variantId) : null;
            }
            return 0;
        }

        public static void Resolve(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int assetId, int placeRot,
            List<TopoOutput> outputs, ResolveInfo info = null)
        {
            ResolveOutputs(db, world, cell, assetId, placeRot, outputs, info);
            ApplyTileMaterials(db, world, cell, db.GetAsset(assetId), placeRot, outputs);
        }

        // ================================================================== 地砖

        static readonly int TerrainSlot = TEDefine.SlotOfType1((int)ObjectType1.Terrain);
        static readonly int TileSlot = TEDefine.SlotOfType1((int)ObjectType1.Tile);

        // 特殊地砖两个材质槽对应的相邻格（未旋转时；俯视 上=+Z 左=-X 右=+X 下=-Z）
        static readonly Vector3Int s_Up = new Vector3Int(0, 0, 1), s_Left = new Vector3Int(-1, 0, 0);
        static readonly Vector3Int s_Right = new Vector3Int(1, 0, 0), s_Down = new Vector3Int(0, 0, -1);

        /// <summary>格子里普通地砖的材质；没有地砖或是特殊地砖返回 null</summary>
        static string TileMaterialAt(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell)
        {
            var t = db.GetAsset(world.GetAssetAt(cell, TileSlot));
            return t != null && t.IsTile && t.HasMaterial ? t.material : null;
        }

        /// <summary>两条边的地砖材质相同时返回该材质，否则 null（保持默认）</summary>
        static string EdgeMaterial(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int rot, Vector3Int a, Vector3Int b)
        {
            var ma = TileMaterialAt(db, world, cell + OccupyUtil.Rotate(a, rot));
            return ma != null && ma == TileMaterialAt(db, world, cell + OccupyUtil.Rotate(b, rot)) ? ma : null;
        }

        /// <summary>
        /// 地砖材质：
        /// - 勾了「地砖面」的输出：所在格铺了普通地砖（填了材质）→ 换成该地砖的材质；
        ///   铺了特殊地砖 → 不生成（由特殊地砖的模型代替，避免两层面片重叠）
        /// - 特殊地砖（地砖未填材质）的模型：材质槽0 = 上+左两格地砖材质相同时的材质，材质槽1 = 右+下；随摆放旋转。
        ///   材质槽按模型中网格的顺序编号：第一个网格（FBX）为槽0，第二个为槽1（一个网格有多个材质时依次编号）
        /// </summary>
        static void ApplyTileMaterials(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, AssetRow self, int placeRot, List<TopoOutput> outputs)
        {
            if (self == null || outputs.Count == 0) return;
            AssetRow tile = null;
            bool tileChecked = false;
            string[] slots = self.IsTile && !self.HasMaterial
                ? new[] { EdgeMaterial(db, world, cell, placeRot, s_Up, s_Left), EdgeMaterial(db, world, cell, placeRot, s_Right, s_Down) }
                : null;
            for (int i = outputs.Count - 1; i >= 0; i--)
            {
                var o = outputs[i];
                if (o.tileFace)
                {
                    if (!tileChecked)
                    {
                        var t = db.GetAsset(world.GetAssetAt(cell, TileSlot));
                        tile = t != null && t.IsTile ? t : null;
                        tileChecked = true;
                    }
                    if (tile != null && !tile.HasMaterial)
                    {
                        outputs.RemoveAt(i);
                        continue;
                    }
                    if (tile != null) o.material = tile.material;
                }
                if (slots != null && o.prefabId == 0) o.slotMaterials = slots;
                outputs[i] = o;
            }
        }

        /// <summary>地砖只能铺在输出了「地砖面」的地形上（水地形等没勾地砖面的不能铺）</summary>
        public static bool CanLayTile(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell) => TileFaceOf(db, world, cell, out _);

        /// <summary>
        /// 这一格地形的地砖面：返回是否有地砖面输出；tileId = 地形自己拓扑中地砖面的关联地砖ID（没有为 0）。
        /// 关联地砖不沿变体链继承：斜边地形没有填关联地砖时，不会使用方地形的关联地砖
        /// </summary>
        public static bool TileFaceOf(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, out int tileId)
        {
            tileId = 0;
            var terrain = db.GetAsset(world.GetAssetAt(cell, TerrainSlot));
            if (terrain == null) return false;
            var topo = terrain.topologyId > 0 ? db.GetTopology(terrain.topologyId) : null;
            s_TmpOutputs.Clear();
            bool own = topo != null && EvaluateTopology(db, world, cell, terrain.id, terrain.Slot, topo, s_TmpOutputs, null);
            if (!own) ResolveOutputs(db, world, cell, terrain.id, 0, s_TmpOutputs, null); // 只用来判断有没有地砖面
            bool face = false;
            foreach (var o in s_TmpOutputs)
            {
                if (!o.tileFace) continue;
                face = true;
                if (own && tileId == 0 && o.tileId > 0) tileId = o.tileId;
            }
            return face;
        }

        /// <summary>地砖是不是这种地形自己的关联地砖（只看地形自己的拓扑，不看变体）</summary>
        public static bool IsDefaultTileOf(TopoDatabase db, int terrainId, int tileId)
        {
            var a = db.GetAsset(terrainId);
            var topo = a != null && a.topologyId > 0 ? db.GetTopology(a.topologyId) : null;
            if (topo == null) return false;
            foreach (var r in topo.rules)
            {
                foreach (var e in r.forward.entries) if (e.tileFace && e.tileId == tileId) return true;
                foreach (var e in r.mirror.entries) if (e.tileFace && e.tileId == tileId) return true;
            }
            return false;
        }

        // ================================================================== 拓扑

        static void ResolveOutputs(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int assetId, int placeRot,
            List<TopoOutput> outputs, ResolveInfo info)
        {
            outputs.Clear();
            info?.Clear();

            var origin = db.GetAsset(assetId);
            if (origin == null)
            {
                if (info != null) info.warning = $"资产表中不存在ID {assetId}";
                return;
            }

            int selfSlot = origin.Slot;
            var visited = new HashSet<int> { assetId };
            var cur = origin;

            while (true)
            {
                var topo = cur.topologyId > 0 ? db.GetTopology(cur.topologyId) : null;
                if (topo == null)
                {
                    if (cur.topologyId > 0 && info != null) info.warning = $"拓扑 {cur.topologyId} 不存在";
                    break;
                }

                // 「自身ID」= 当前执行的拓扑所属物体：原物体，执行变体时为变体ID
                // （槽位仍按原物体：格子里实际放的是原物体，判定当前格时排除的是它所在的槽位）
                if (EvaluateTopology(db, world, cell, cur.id, selfSlot, topo, outputs, info))
                {
                    if (info != null) info.source = $"拓扑[{topo.topologyId}]{topo.name}";
                    return;
                }

                int v = topo.variantId;
                if (v <= 0) break;
                var next = db.GetAsset(v);
                if (next == null)
                {
                    if (info != null) info.warning = $"变体ID {v} 不在资产表中";
                    break;
                }
                if (!visited.Add(v))
                {
                    if (info != null) info.warning = $"变体出现循环（{v}）已中断";
                    break;
                }
                cur = next;
            }

            // 回退：变体链末端的模型路径 → 原物体的模型路径
            var model = !string.IsNullOrEmpty(cur.modelPath) ? cur : (!string.IsNullOrEmpty(origin.modelPath) ? origin : null);
            if (model != null)
            {
                outputs.Add(new TopoOutput
                {
                    prefabId = 0,
                    prefabPath = model.modelPath,
                    localPos = Vector3.zero,
                    rotY = (placeRot & 3) * 90f,
                });
                if (info != null) info.source = $"模型路径({model.id})";
            }
            else if (info != null)
            {
                info.source = "无输出";
            }
        }

        static readonly CellCondition[] s_Eff = new CellCondition[TopoGrid.CellCount];
        static readonly List<TopoRule> s_Ancestors = new List<TopoRule>(8);
        static readonly List<CellCondition[]> s_OwnBuf = new List<CellCondition[]>();
        static readonly List<bool[]> s_LockBuf = new List<bool[]>();
        static readonly HashSet<int> s_Emitted = new HashSet<int>();

        static T[] DepthBuf<T>(List<T[]> list, int depth)
        {
            while (list.Count <= depth) list.Add(new T[TopoGrid.CellCount]);
            return list[depth];
        }

        /// <summary>
        /// 判定拓扑的规则树，返回是否有输出规则（没有子规则的规则）命中。
        /// - 同一级规则：平级 = 全部判定；顺序 = 从上到下判定，一条满足后同级其后的规则不再判定（类似 if / else if）。
        /// - 有子规则的规则只作为条件：在它命中的每个角度上，依次判定它的子规则（子规则的角度都判定完，再回到父规则的下一个角度），自己不输出。
        /// - 子规则的角度叠加在父规则命中的角度上（父 0° 时 = 子规则自己的角度；父 90° 时，子规则 0° 相当于旋转 90°；镜像同理）。
        ///   继承的条件已由父规则在它的角度上判定，子规则只判定自己加的条件。
        /// - 同一条规则叠加后得到相同的最终角度时只输出一次。
        /// </summary>
        static bool EvaluateTopology(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            TopologyData topo, List<TopoOutput> outputs, ResolveInfo info)
        {
            s_Ancestors.Clear();
            s_Emitted.Clear();
            var rootLock = DepthBuf(s_LockBuf, 0);
            for (int c = 0; c < TopoGrid.CellCount; c++) rootLock[c] = false;
            return EvaluateGroup(db, world, cell, selfId, selfSlot, topo, 0, topo.rules.Count, topo.rulesInOrder, 0,
                GridTransform.Identity, outputs, info);
        }

        static bool EvaluateGroup(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            TopologyData topo, int start, int end, bool inOrder, int depth, GridTransform baseT, List<TopoOutput> outputs, ResolveInfo info)
        {
            bool any = false;
            var locked = DepthBuf(s_LockBuf, depth); // 这一级继承的格子（祖先已判定）
            var own = DepthBuf(s_OwnBuf, depth);
            for (int ri = start; ri < end;)
            {
                var rule = topo.rules[ri];
                int next = Mathf.Min(topo.SubtreeEnd(ri), end);
                if (rule.hidden)
                {
                    ri = next;
                    continue;
                }

                // 自己的条件：继承的格子以父规则为准，不再判定
                for (int c = 0; c < TopoGrid.CellCount; c++) own[c] = locked[c] ? null : rule.cells[c];
                bool hasChildren = next > ri + 1;
                if (hasChildren)
                {
                    var childLock = DepthBuf(s_LockBuf, depth + 1);
                    for (int c = 0; c < TopoGrid.CellCount; c++) childLock[c] = locked[c] || rule.cells[c].type != CellCondType.Ignore;
                }

                bool matched = false;
                for (int k = 0; k < 8; k++)
                {
                    var self = GridTransform.FromIndex(k);
                    if (!rule.IsTransformEnabled(self)) continue;
                    var t = GridTransform.Compose(baseT, self); // 叠加在父规则命中的角度上
                    if (!MatchCells(db, world, cell, selfId, selfSlot, own, t)) continue;
                    matched = true;
                    if (hasChildren)
                    {
                        // 在这个角度上判定全部子规则，再回到下一个角度
                        s_Ancestors.Add(rule);
                        any |= EvaluateGroup(db, world, cell, selfId, selfSlot, topo, ri + 1, next, rule.childrenInOrder, depth + 1, t, outputs, info);
                        s_Ancestors.RemoveAt(s_Ancestors.Count - 1);
                        continue;
                    }
                    // 勾选的每个角度命中都会输出；叠加后角度重复的只输出一次
                    any = true;
                    if (!s_Emitted.Add(ri * 8 + t.Index)) continue;
                    Emit(db, topo, rule, ri, t, cell, outputs);
                    info?.hits.Add($"{RulePath(rule, ri)}[{t.DisplayName}]");
                }
                if (matched && inOrder) break; // 顺序判断：这一条满足，同级其后的规则不再判定
                ri = next;
            }
            return any;
        }

        static string RuleName(TopoRule r, int index) => string.IsNullOrEmpty(r.name) ? "规则" + (index + 1) : r.name;

        static string RulePath(TopoRule rule, int index)
        {
            if (s_Ancestors.Count == 0) return RuleName(rule, index);
            var sb = new System.Text.StringBuilder();
            foreach (var a in s_Ancestors) sb.Append(string.IsNullOrEmpty(a.name) ? "规则" : a.name).Append('/');
            return sb.Append(RuleName(rule, index)).ToString();
        }

        /// <summary>判定一条规则（只用它自己的格子条件）在某个变换下是否命中</summary>
        public static bool Match(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            TopoRule rule, GridTransform t)
        {
            for (int i = 0; i < TopoGrid.CellCount; i++) s_Eff[i] = rule.cells[i];
            return MatchCells(db, world, cell, selfId, selfSlot, s_Eff, t);
        }

        static bool MatchCells(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            CellCondition[] cells, GridTransform t)
        {
            for (int i = 0; i < TopoGrid.CellCount; i++)
            {
                var c = cells[i];
                if (c == null || c.type == CellCondType.Ignore) continue;
                var target = cell + t.Apply(TopoGrid.Offset(i));
                if (!CheckCell(db, world, target, i == TopoGrid.CenterIndex, selfId, selfSlot, c)) return false;
            }
            return true;
        }

        static void ScopeRange(SlotScope scope, int selfSlot, out int min, out int max)
        {
            switch (scope)
            {
                case SlotScope.AnySlot: min = 0; max = TEDefine.SlotCount - 1; break;
                case SlotScope.Terrain: min = max = 0; break;
                case SlotScope.Tile: min = max = 1; break;
                case SlotScope.Carpet: min = max = 2; break;
                case SlotScope.Furniture: min = max = 3; break;
                default: min = max = selfSlot; break;
            }
        }

        static bool CheckCell(TopoDatabase db, ITopoWorldQuery world, Vector3Int target, bool isCenter, int selfId,
            int selfSlot, CellCondition c)
        {
            s_Contents.Clear();
            ScopeRange(c.scope, selfSlot, out int min, out int max);
            for (int s = min; s <= max; s++)
            {
                // 当前格：判断的是绘制前的内容，排除物体自身所在槽位
                if (isCenter && s == selfSlot) continue;
                int id = world.GetAssetAt(target, s);
                if (id != 0) s_Contents.Add(id);
            }

            switch (c.type)
            {
                case CellCondType.Empty: return s_Contents.Count == 0;
                case CellCondType.NotEmpty: return s_Contents.Count > 0;
                case CellCondType.Is:
                {
                    if (!c.HasValues) return true;
                    foreach (var id in s_Contents)
                        if (MatchList(db, c, id, selfId)) return true;
                    return false;
                }
                case CellCondType.IsNot:
                {
                    foreach (var id in s_Contents)
                        if (MatchList(db, c, id, selfId)) return false;
                    return true;
                }
                default: return true;
            }
        }

        static bool MatchList(TopoDatabase db, CellCondition c, int assetId, int selfId)
        {
            int v;
            switch (c.field)
            {
                case MatchField.Type1:
                {
                    var a = db.GetAsset(assetId);
                    if (a == null) return false;
                    v = a.type1;
                    break;
                }
                case MatchField.Type2:
                {
                    var a = db.GetAsset(assetId);
                    if (a == null) return false;
                    v = a.type2;
                    break;
                }
                default: v = assetId; break;
            }

            if (c.values.Contains(v)) return true;

            if (c.field == MatchField.Id)
            {
                foreach (var s in c.sets)
                {
                    if (s == CollectionsData.SelfSetId ? assetId == selfId : db.SetContains(s, assetId)) return true;
                }
            }
            return false;
        }

        static void Emit(TopoDatabase db, TopologyData topo, TopoRule rule, int ruleIndex, GridTransform t, Vector3Int cell,
            List<TopoOutput> outputs)
        {
            // 正向角度命中 → 正向 Prefab；镜像角度命中 → 镜像 Prefab（列表为空时不输出）
            var group = t.mirror ? rule.mirror : rule.forward;
            if (group == null || group.entries.Count == 0) return;

            if (group.random)
            {
                uint h = Hash(cell.x, cell.y, cell.z, topo.topologyId, ruleIndex, t.Index);
                var e = WeightedPick(group.entries, h);
                if (e != null) Add(db, e, t, outputs);
            }
            else
            {
                foreach (var e in group.entries) Add(db, e, t, outputs);
            }
        }

        static void Add(TopoDatabase db, OutputEntry e, GridTransform t, List<TopoOutput> outputs)
        {
            var pe = db.GetPrefab(e.prefabId);
            outputs.Add(new TopoOutput
            {
                prefabId = e.prefabId,
                prefabPath = pe != null ? pe.path : null,
                localPos = new Vector3(0, e.OffsetY, 0),
                rotY = t.AngleY,
                material = e.HasMaterial ? e.material : null,
                tileFace = e.tileFace,
                tileId = e.tileFace ? e.tileId : 0,
            });
        }

        /// <summary>按权重随机；使用位置哈希保证同一位置结果稳定（重新拓扑/加载场景不会跳变）</summary>
        public static OutputEntry WeightedPick(List<OutputEntry> entries, uint hash)
        {
            float total = 0;
            foreach (var e in entries) total += Mathf.Max(0, e.weight);
            if (total <= 0) return entries.Count > 0 ? entries[0] : null;
            float r = (hash / (float)uint.MaxValue) * total;
            foreach (var e in entries)
            {
                float w = Mathf.Max(0, e.weight);
                if (r < w) return e;
                r -= w;
            }
            return entries[entries.Count - 1];
        }

        public static uint Hash(int a, int b, int c, int d, int e, int f)
        {
            unchecked
            {
                uint h = 2166136261;
                h = (h ^ (uint)a) * 16777619;
                h = (h ^ (uint)b) * 16777619;
                h = (h ^ (uint)c) * 16777619;
                h = (h ^ (uint)d) * 16777619;
                h = (h ^ (uint)e) * 16777619;
                h = (h ^ (uint)f) * 16777619;
                h ^= h >> 13;
                h *= 0x5bd1e995;
                h ^= h >> 15;
                return h;
            }
        }
    }
}
