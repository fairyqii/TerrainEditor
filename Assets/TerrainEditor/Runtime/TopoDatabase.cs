using System.Collections.Generic;

namespace TerrainEditor
{
    /// <summary>所有配置数据的容器：资产表、拓扑、物体集合、Prefab配置</summary>
    public class TopoDatabase
    {
        public AssetTable assets = new AssetTable();
        public List<TopologyData> topologies = new List<TopologyData>();
        public CollectionsData collections = new CollectionsData();
        public PrefabConfigData prefabs = new PrefabConfigData();

        Dictionary<int, TopologyData> m_TopoMap;
        Dictionary<int, HashSet<int>> m_SetMap;
        Dictionary<int, PrefabEntry> m_PrefabMap;
        bool m_Dirty = true;

        /// <summary>任何数据修改后调用，查找索引会在下次访问时重建</summary>
        public void MarkDirty()
        {
            m_Dirty = true;
            assets.MarkDirty();
        }

        void EnsureIndex()
        {
            if (!m_Dirty) return;
            m_TopoMap = new Dictionary<int, TopologyData>();
            foreach (var t in topologies)
                if (t != null && !m_TopoMap.ContainsKey(t.topologyId)) m_TopoMap.Add(t.topologyId, t);

            m_SetMap = new Dictionary<int, HashSet<int>>();
            foreach (var c in collections.collections)
                if (c != null && !m_SetMap.ContainsKey(c.id)) m_SetMap.Add(c.id, new HashSet<int>(c.ids));

            m_PrefabMap = new Dictionary<int, PrefabEntry>();
            foreach (var p in prefabs.prefabs)
                if (p != null && !m_PrefabMap.ContainsKey(p.prefabId)) m_PrefabMap.Add(p.prefabId, p);

            m_Dirty = false;
        }

        public AssetRow GetAsset(int id) => assets.Get(id);

        public TopologyData GetTopology(int id)
        {
            EnsureIndex();
            return m_TopoMap.TryGetValue(id, out var t) ? t : null;
        }

        public PrefabEntry GetPrefab(int id)
        {
            EnsureIndex();
            return m_PrefabMap.TryGetValue(id, out var p) ? p : null;
        }

        public bool SetExists(int setId)
        {
            if (setId == CollectionsData.SelfSetId) return true;
            EnsureIndex();
            return m_SetMap.ContainsKey(setId);
        }

        public bool SetContains(int setId, int assetId)
        {
            EnsureIndex();
            return m_SetMap.TryGetValue(setId, out var s) && s.Contains(assetId);
        }

        public string SetName(int setId)
        {
            if (setId == CollectionsData.SelfSetId) return "自身ID";
            var c = collections.Get(setId);
            return c != null ? c.name : $"缺失集合{setId}";
        }

        public void AssetsUsingTopology(int topoId, List<AssetRow> result)
        {
            result.Clear();
            if (topoId <= 0) return;
            foreach (var r in assets.rows)
                if (r.topologyId == topoId) result.Add(r);
        }
    }
}
