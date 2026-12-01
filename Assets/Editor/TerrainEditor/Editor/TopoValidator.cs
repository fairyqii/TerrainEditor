using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    public enum IssueLevel { Info, Warning, Error }

    public class ValidationIssue
    {
        public IssueLevel level;
        public string category;
        public string message;
        /// <summary>定位：资产ID / 拓扑ID / 规则下标 / 集合ID / PrefabID</summary>
        public int assetId, topologyId, ruleIndex = -1, setId, prefabId;
    }

    /// <summary>数据安全检查</summary>
    public static class TopoValidator
    {
        // ------------------------------------------------------------ 变体检查

        /// <summary>检查变体是否合法：存在、不是自身、无循环。返回错误信息（null=合法）及警告。</summary>
        public static string CheckVariant(TopoDatabase db, TopologyData topo, out string warning, out string chainText)
        {
            warning = null;
            chainText = null;
            if (topo == null || topo.variantId <= 0) return null;

            var variant = db.GetAsset(topo.variantId);
            if (variant == null) return $"变体ID {topo.variantId} 不在资产表中";

            var owners = new List<AssetRow>();
            db.AssetsUsingTopology(topo.topologyId, owners);
            if (owners.Exists(a => a.id == topo.variantId)) return "变体不能是使用本拓扑的物体自身";
            if (variant.topologyId == topo.topologyId) return "变体物体使用的也是本拓扑，会造成循环";

            // 沿变体链检测循环
            var chain = new List<string> { $"拓扑{topo.topologyId}" };
            var visitedTopo = new HashSet<int> { topo.topologyId };
            var visitedAsset = new HashSet<int>();
            var cur = variant;
            int guard = 0;
            while (cur != null && guard++ < 64)
            {
                chain.Add($"{cur.id}{cur.name}");
                if (!visitedAsset.Add(cur.id))
                {
                    chainText = string.Join(" → ", chain);
                    return "变体链存在循环：" + chainText;
                }
                if (cur.topologyId <= 0) break;
                if (!visitedTopo.Add(cur.topologyId))
                {
                    chainText = string.Join(" → ", chain);
                    return "变体链回到了已访问的拓扑（循环）：" + chainText;
                }
                var t = db.GetTopology(cur.topologyId);
                if (t == null || t.variantId <= 0) break;
                cur = db.GetAsset(t.variantId);
                if (cur == null)
                {
                    warning = $"变体链中的变体ID {t.variantId} 不存在";
                    break;
                }
            }
            chainText = string.Join(" → ", chain);

            if (owners.Count > 0 && owners[0].type1 != variant.type1)
                warning = $"变体的一级类型({TEDefine.Type1Name(variant.type1)})与本拓扑物体({TEDefine.Type1Name(owners[0].type1)})不同";
            if (variant.topologyId <= 0 && string.IsNullOrEmpty(variant.modelPath))
                warning = "变体物体既没有拓扑也没有模型路径，将不会输出任何内容";
            return null;
        }

        // ------------------------------------------------------------ 规则检查

        public static void CheckRule(TopoDatabase db, TopologyData topo, int ruleIndex, List<ValidationIssue> issues)
        {
            var rule = topo.rules[ruleIndex];
            void Add(IssueLevel lv, string msg) => issues.Add(new ValidationIssue
            {
                level = lv, category = "规则", message = msg, topologyId = topo.topologyId, ruleIndex = ruleIndex,
            });

            var ts = new List<GridTransform>();
            rule.GetEnabledTransforms(ts);
            bool hasChildren = topo.HasChildren(ruleIndex);
            if (ts.Count == 0) Add(IssueLevel.Error, "没有勾选任何旋转/镜像角度，规则永远不会生效");
            if (hasChildren)
            {
                if (rule.forward.entries.Count > 0 || rule.mirror.entries.Count > 0)
                    Add(IssueLevel.Info, "有子规则，配置的输出 Prefab 不会生成");
            }
            else
            {
                // 按最终角度检查：父规则有镜像时，子规则的正向角度叠加后也是镜像
                var finals = new HashSet<GridTransform>();
                topo.FinalTransforms(ruleIndex, finals);
                if (rule.forward.entries.Count == 0 && finals.Any(t => !t.mirror)) Add(IssueLevel.Warning, "正向输出Prefab列表为空");
                if (rule.mirror.entries.Count == 0 && finals.Any(t => t.mirror))
                    Add(IssueLevel.Warning, rule.AnyMirror
                        ? "勾选了镜像角度，但镜像Prefab列表为空：镜像角度命中时不会输出"
                        : "父规则有镜像角度，叠加后为镜像时使用本规则的镜像Prefab，但列表为空：这些角度命中时不会输出");
            }

            // 子规则在继承的格子上写的条件不生效
            var inherited = new CellCondition[TopoGrid.CellCount];
            topo.InheritedCells(ruleIndex, inherited);
            for (int i = 0; i < TopoGrid.CellCount; i++)
                if (inherited[i] != null && rule.cells[i].type != CellCondType.Ignore)
                    Add(IssueLevel.Warning, $"{TopoGrid.CellName(i)}：由父规则决定，本规则在这一格的条件不生效");

            void CheckEntries(OutputGroup g, string name)
            {
                foreach (var e in g.entries)
                {
                    var pe = db.GetPrefab(e.prefabId);
                    if (pe == null) Add(IssueLevel.Error, $"{name}Prefab ID {e.prefabId} 未在Prefab配置中");
                    else if (string.IsNullOrEmpty(pe.path) || !File.Exists(TEPaths.ToFull(pe.path)))
                        Add(IssueLevel.Error, $"{name}Prefab {e.prefabId} 文件不存在：{pe.path}");
                    if (g.random && e.weight <= 0) Add(IssueLevel.Warning, $"{name}Prefab {e.prefabId} 权重<=0，永远不会被随机到");
                    if (e.HasMaterial && TEDB.LoadMaterial(e.material) == null)
                        Add(IssueLevel.Error, $"{name}Prefab {e.prefabId} 的材质不存在：{e.material}");
                    if (e.tileFace && e.tileId > 0)
                    {
                        var tile = db.GetAsset(e.tileId);
                        if (tile == null) Add(IssueLevel.Error, $"{name}Prefab {e.prefabId} 的关联地砖 {e.tileId} 不在资产表中");
                        else if (!tile.IsTile) Add(IssueLevel.Error, $"{name}Prefab {e.prefabId} 的关联地砖 {e.tileId} {tile.name} 不是地砖（一级类型应为 2）");
                    }
                }
            }
            CheckEntries(rule.forward, "正向");
            CheckEntries(rule.mirror, "镜像");

            for (int i = 0; i < rule.cells.Count; i++)
            {
                var c = rule.cells[i];
                if (!c.IsMatch) continue;
                string cell = TopoGrid.CellName(i);
                if (!c.HasValues) Add(IssueLevel.Warning, $"{cell}：“{(c.type == CellCondType.Is ? "是" : "不是")}”未填写任何值");
                if (c.field == MatchField.Id)
                {
                    foreach (var v in c.values) if (db.GetAsset(v) == null) Add(IssueLevel.Warning, $"{cell}：ID {v} 不在资产表中");
                    foreach (var s in c.sets) if (!db.SetExists(s)) Add(IssueLevel.Error, $"{cell}：集合 {s} 不存在");
                }
                else if (c.field == MatchField.Type1)
                {
                    foreach (var v in c.values) if (!TEDefine.IsValidType1(v)) Add(IssueLevel.Warning, $"{cell}：一级类型 {v} 不在1~4范围");
                }
            }

            // 子规则只判定自己加的条件（继承的条件已由父规则在它的角度上判定）
            var own = new List<CellCondition>();
            for (int i = 0; i < TopoGrid.CellCount; i++) own.Add(inherited[i] != null ? new CellCondition() : rule.cells[i]);
            var dup = FindDuplicateTransforms(new TopoRule { rotations = rule.rotations, mirrorRotations = rule.mirrorRotations, cells = own });
            if (dup != null) Add(IssueLevel.Warning, dup);
        }

        /// <summary>检测启用的变换中判定条件完全相同的组合（会在同一格重复输出）</summary>
        public static string FindDuplicateTransforms(TopoRule rule)
        {
            var ts = new List<GridTransform>();
            rule.GetEnabledTransforms(ts);
            if (ts.Count < 2) return null;
            var keys = new Dictionary<string, GridTransform>();
            var dups = new List<string>();
            foreach (var t in ts)
            {
                var key = TransformedKey(rule, t);
                if (keys.TryGetValue(key, out var other)) dups.Add($"{other.DisplayName}={t.DisplayName}");
                else keys[key] = t;
            }
            return dups.Count > 0 ? "以下角度判定条件完全相同，命中时会在同一格重复输出：" + string.Join("，", dups) : null;
        }

        public static string TransformedKey(TopoRule rule, GridTransform t)
        {
            var arr = new string[TopoGrid.CellCount];
            for (int i = 0; i < TopoGrid.CellCount; i++)
            {
                int j = TopoGrid.Index(t.Apply(TopoGrid.Offset(i)));
                arr[j] = rule.cells[i].Key();
            }
            return string.Join("/", arr);
        }

        // ------------------------------------------------------------ 全量检查

        public static List<ValidationIssue> ValidateAll(TopoDatabase db)
        {
            var issues = new List<ValidationIssue>();

            // 资产表
            var ids = new HashSet<int>();
            foreach (var r in db.assets.rows)
            {
                void Add(IssueLevel lv, string msg) => issues.Add(new ValidationIssue { level = lv, category = "资产表", message = $"[{r.id} {r.name}] {msg}", assetId = r.id });
                if (r.id <= 0) Add(IssueLevel.Error, "ID 必须为正整数");
                if (!ids.Add(r.id)) Add(IssueLevel.Error, "ID 重复");
                if (string.IsNullOrEmpty(r.icon)) Add(IssueLevel.Error, "图标列不能为空");
                else if (!File.Exists(TEPaths.ToFull(r.icon))) Add(IssueLevel.Error, $"图标文件不存在：{r.icon}");
                if (!string.IsNullOrEmpty(r.modelPath) && !File.Exists(TEPaths.ToFull(r.modelPath))) Add(IssueLevel.Error, $"模型文件不存在：{r.modelPath}");
                if (!TEDefine.IsValidType1(r.type1)) Add(IssueLevel.Error, $"一级类型 {r.type1} 无效（应为1~4）");
                if (r.occupy.Count % 6 != 0) Add(IssueLevel.Error, $"占据空间数量({r.occupy.Count})不是6的倍数");
                if (r.stack < 1) Add(IssueLevel.Error, $"物品堆叠 {r.stack} 无效（至少为 1）");
                if (r.topologyId > 0 && db.GetTopology(r.topologyId) == null) Add(IssueLevel.Error, $"拓扑ID {r.topologyId} 不存在");
                if (r.topologyId <= 0 && string.IsNullOrEmpty(r.modelPath) && !(r.IsTile && r.HasMaterial))
                    Add(IssueLevel.Warning, "既没有拓扑ID也没有模型路径，绘制后不会显示");
                if (r.HasMaterial && TEDB.LoadMaterial(r.material) == null) Add(IssueLevel.Error, $"材质不存在：{r.material}");
                if (r.IsTile && !r.HasMaterial && string.IsNullOrEmpty(r.modelPath))
                {
                    var topo = r.topologyId > 0 ? db.GetTopology(r.topologyId) : null;
                    if (topo == null || !topo.rules.Any(x => x.forward.entries.Concat(x.mirror.entries).Any(e => e.tileFace)))
                        Add(IssueLevel.Warning, "地砖没有材质，拓扑中也没有勾选「地砖面」的输出：铺上后地形的地砖面保持原样。普通地砖请填材质");
                }
                if (r.type2 != 0)
                {
                    var t2 = db.assets.GetType2(r.type2);
                    if (t2 == null) Add(IssueLevel.Warning, $"二级类型 {r.type2} 未在“二级类型”页签中定义");
                    else if (t2.type1 != r.type1) Add(IssueLevel.Warning, $"二级类型 {r.type2} {t2.name} 属于一级类型 {TEDefine.Type1Name(t2.type1)}，与资产的一级类型 {TEDefine.Type1Name(r.type1)} 不一致");
                }
            }

            // 二级类型页签
            var t2Ids = new HashSet<int>();
            foreach (var t in db.assets.type2Defs)
            {
                void Add(IssueLevel lv, string msg) => issues.Add(new ValidationIssue { level = lv, category = "二级类型", message = $"[{t.id} {t.name}] {msg}" });
                if (!t2Ids.Add(t.id)) Add(IssueLevel.Error, "ID 重复");
                if (t.id <= 0) Add(IssueLevel.Error, "ID 必须为正整数");
                if (!TEDefine.IsValidType1(t.type1)) Add(IssueLevel.Error, $"所属一级类型 {t.type1} 无效（只能是 1~4）");
                if (string.IsNullOrEmpty(t.name)) Add(IssueLevel.Warning, "名称为空");
            }

            // 拓扑
            foreach (var t in db.topologies)
            {
                var err = CheckVariant(db, t, out var warn, out _);
                if (err != null) issues.Add(new ValidationIssue { level = IssueLevel.Error, category = "变体", message = $"[拓扑{t.topologyId} {t.name}] {err}", topologyId = t.topologyId });
                if (warn != null) issues.Add(new ValidationIssue { level = IssueLevel.Warning, category = "变体", message = $"[拓扑{t.topologyId} {t.name}] {warn}", topologyId = t.topologyId });
                if (t.rules.Count == 0) issues.Add(new ValidationIssue { level = IssueLevel.Warning, category = "拓扑", message = $"[拓扑{t.topologyId} {t.name}] 没有任何规则", topologyId = t.topologyId });
                var owners = new List<AssetRow>();
                db.AssetsUsingTopology(t.topologyId, owners);
                if (owners.Count == 0) issues.Add(new ValidationIssue { level = IssueLevel.Info, category = "拓扑", message = $"[拓扑{t.topologyId} {t.name}] 没有资产使用此拓扑", topologyId = t.topologyId });
                var ruleIssues = new List<ValidationIssue>();
                for (int i = 0; i < t.rules.Count; i++) CheckRule(db, t, i, ruleIssues);
                foreach (var ri in ruleIssues) ri.message = $"[拓扑{t.topologyId} {t.name} / #{ri.ruleIndex + 1} {t.rules[ri.ruleIndex].name}] {ri.message}";
                issues.AddRange(ruleIssues);
            }

            // 集合
            var setIds = new HashSet<int>();
            foreach (var c in db.collections.collections)
            {
                if (!setIds.Add(c.id)) issues.Add(new ValidationIssue { level = IssueLevel.Error, category = "集合", message = $"[集合{c.id} {c.name}] ID重复", setId = c.id });
                foreach (var id in c.ids)
                    if (db.GetAsset(id) == null) issues.Add(new ValidationIssue { level = IssueLevel.Warning, category = "集合", message = $"[集合{c.id} {c.name}] ID {id} 不在资产表中", setId = c.id });
            }

            // Prefab
            var pids = new HashSet<int>();
            foreach (var p in db.prefabs.prefabs)
            {
                if (!pids.Add(p.prefabId)) issues.Add(new ValidationIssue { level = IssueLevel.Error, category = "Prefab", message = $"[Prefab {p.prefabId}] ID重复", prefabId = p.prefabId });
                if (string.IsNullOrEmpty(p.path) || !File.Exists(TEPaths.ToFull(p.path)))
                    issues.Add(new ValidationIssue { level = IssueLevel.Error, category = "Prefab", message = $"[Prefab {p.prefabId} {p.name}] 文件不存在：{p.path}", prefabId = p.prefabId });
            }

            issues.Sort((a, b) => b.level.CompareTo(a.level));
            return issues;
        }
    }
}
