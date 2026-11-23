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
        /// <summary>是否需要 X 轴翻转缩放（镜像回退）</summary>
        public bool flipX;
    }

    /// <summary>求解过程信息（用于编辑器显示/调试）</summary>
    public class ResolveInfo
    {
        public readonly List<string> hits = new List<string>();
        public readonly List<int> variantChain = new List<int>();
        public string source = "";
        public string warning = "";

        public void Clear()
        {
            hits.Clear();
            variantChain.Clear();
            source = "";
            warning = "";
        }

        public override string ToString()
        {
            var s = source;
            if (variantChain.Count > 0) s += "  变体链: " + string.Join("→", variantChain);
            if (hits.Count > 0) s += "\n命中: " + string.Join(", ", hits);
            if (!string.IsNullOrEmpty(warning)) s += "\n⚠ " + warning;
            return s;
        }
    }

    /// <summary>
    /// 拓扑求解器：根据周围 3x3x3 格子与规则计算一个格子应输出的 Prefab。
    /// 流程：按顺序判定未隐藏的规则 → 每条规则对勾选的旋转/镜像角度分别判定 → 命中则输出对应角度的 Prefab；
    /// 所有规则都未命中 → 执行变体（变体ID的拓扑，带循环保护）→ 仍未命中则使用资产表模型路径。
    /// </summary>
    public static class TopologyResolver
    {
        static readonly List<int> s_Contents = new List<int>(4);
        static readonly List<GridTransform> s_Transforms = new List<GridTransform>(8);

        public static void Resolve(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int assetId, int placeRot,
            List<TopoOutput> outputs, ResolveInfo info = null)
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

                if (EvaluateTopology(db, world, cell, assetId, selfSlot, topo, outputs, info))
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
                info?.variantChain.Add(v);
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

        static bool EvaluateTopology(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            TopologyData topo, List<TopoOutput> outputs, ResolveInfo info)
        {
            bool any = false;
            for (int ri = 0; ri < topo.rules.Count; ri++)
            {
                var rule = topo.rules[ri];
                if (rule == null || rule.hidden) continue;

                // 所有生效规则都参与判定；勾选的每个角度命中都会输出
                rule.GetEnabledTransforms(s_Transforms);
                for (int k = 0; k < s_Transforms.Count; k++)
                {
                    var t = s_Transforms[k];
                    if (!Match(db, world, cell, selfId, selfSlot, rule, t)) continue;
                    any = true;
                    Emit(db, topo, rule, ri, t, cell, outputs);
                    info?.hits.Add($"{(string.IsNullOrEmpty(rule.name) ? "规则" + (ri + 1) : rule.name)}[{t.DisplayName}]");
                }
            }
            return any;
        }

        /// <summary>判定规则在某个变换下是否命中</summary>
        public static bool Match(TopoDatabase db, ITopoWorldQuery world, Vector3Int cell, int selfId, int selfSlot,
            TopoRule rule, GridTransform t)
        {
            for (int i = 0; i < TopoGrid.CellCount; i++)
            {
                var c = rule.cells[i];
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
            OutputGroup group;
            bool flip = false;
            if (t.mirror)
            {
                if (rule.mirror != null && rule.mirror.entries.Count > 0) group = rule.mirror;
                else { group = rule.forward; flip = true; } // 镜像列表为空：正向Prefab沿X轴翻转
            }
            else group = rule.forward;

            if (group == null || group.entries.Count == 0) return;

            if (group.random)
            {
                uint h = Hash(cell.x, cell.y, cell.z, topo.topologyId, ruleIndex, t.Index);
                var e = WeightedPick(group.entries, h);
                if (e != null) Add(db, e, t, flip, outputs);
            }
            else
            {
                foreach (var e in group.entries) Add(db, e, t, flip, outputs);
            }
        }

        static void Add(TopoDatabase db, OutputEntry e, GridTransform t, bool flip, List<TopoOutput> outputs)
        {
            var pe = db.GetPrefab(e.prefabId);
            outputs.Add(new TopoOutput
            {
                prefabId = e.prefabId,
                prefabPath = pe != null ? pe.path : null,
                localPos = Vector3.zero,
                rotY = t.AngleY,
                flipX = flip,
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
