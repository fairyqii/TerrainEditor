using System;
using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor
{
    /// <summary>挂在拓扑生成的 Prefab 实例上的标记，记录它属于哪个格子/槽位</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("")]
    public class TopoInstance : MonoBehaviour
    {
        public Vector3Int cell;
        public int slot;
        public int assetId;
        public int rot;
        public int prefabId;
        [HideInInspector] public string signature;
    }

    /// <summary>场景数据文件（JSON）</summary>
    [Serializable]
    public class WorldSaveData
    {
        public int version = 1;
        public string sceneName = "";
        public string saveTime = "";
        public float cellSize = TEDefine.DefaultCellSize;
        public float layerHeight = TEDefine.DefaultLayerHeight;
        /// <summary>逻辑数据（权威数据，加载时据此重新执行拓扑）</summary>
        public List<PlacedObject> objects = new List<PlacedObject>();
        /// <summary>烘焙后的实例（运行时可直接按 prefabId 实例化，无需再求解拓扑）</summary>
        public List<BakedInstance> instances = new List<BakedInstance>();
    }

    [Serializable]
    public class BakedInstance
    {
        public int prefabId;
        public string path = "";
        public int assetId;
        public int x, layer, z;
        public int slot;
        public Vector3 position;
        public float rotY;
        public bool flipX;
    }
}
