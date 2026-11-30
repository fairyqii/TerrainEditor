using System.Collections.Generic;
using TerrainEditor;                // TopoWorldMap、PlacedObject
using TerrainEditor.EditorTools;    // TEDB：地形编辑器的数据中心，资产表在这里
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 烘焙行走数据：读取地图里的地形、地砖、家具，算出每个地面格子能不能走，存进 GridNavData。
/// 用法：打开场景 → 菜单 Tools → 寻路 → 烘焙行走数据 → 保存场景。
/// 什么时候要重新烘焙：改了地图、改了资产表的二级类型、改了 GridNavData 上的烘焙规则之后。
///
/// 放在 Editor 文件夹里：Unity 只在编辑器里编译它，打包后的游戏里没有这段代码。
/// </summary>
public static class GridNavBaker
{
    // 槽位编号，和地形编辑器一致：0 地形、1 地砖、2 地毯、3 家具
    private const int SlotTerrain = 0;
    private const int SlotTile = 1;
    private const int SlotFurniture = 3;

    // [MenuItem("菜单路径")]：在 Unity 顶部菜单里加一个按钮，点击时调用下面的方法
    [MenuItem("Tools/寻路/烘焙行走数据")]
    public static void Bake()
    {
        // 1. 找到场景里的地图
        TopoWorldMap map = Object.FindObjectOfType<TopoWorldMap>();
        if (map == null)
        {
            EditorUtility.DisplayDialog("烘焙行走数据", "当前场景里没有 TopoWorldMap（地形编辑器的地图）。", "好");
            return;
        }

        // 2. 找到或添加 GridNavData。Undo.AddComponent：添加组件，并且可以用 Ctrl+Z 撤销
        GridNavData nav = map.GetComponent<GridNavData>();
        if (nav == null) nav = Undo.AddComponent<GridNavData>(map.gameObject);

        // 3. 准备地图的查询缓存。传入资产表，多格家具（比如房子）才能算出占据了哪些格子
        TopoDatabase db = TEDB.DB;
        map.EnsureCache(db);

        // 4. 收集所有地面格子：地形和地砖占据的格子。地砖会覆盖同一格的地形
        var groundAsset = new Dictionary<Vector3Int, int>();   // 格子 → 这一格地面的资产 ID
        foreach (PlacedObject p in map.Objects)
        {
            if (p.slot != SlotTerrain && p.slot != SlotTile) continue;

            // 一个物体可能占好几格（比如 2×2 的石板），每一格都算地面
            List<Vector3Int> occupied = map.GetOccupiedCells(p);
            if (occupied == null) occupied = new List<Vector3Int> { p.Cell };
            foreach (Vector3Int c in occupied)
            {
                if (p.slot == SlotTile || !groundAsset.ContainsKey(c))
                    groundAsset[c] = p.assetId;
            }
        }

        // 5. 判断每个地面格子能不能走
        var blockedType2 = new HashSet<int>(nav.BlockedType2);
        var walkableFurniture = new HashSet<int>(nav.WalkableFurnitureIds);
        var result = new List<GridNavData.NavCell>(groundAsset.Count);
        int walkableCount = 0, waterCount = 0, furnitureCount = 0, coveredCount = 0;

        foreach (var pair in groundAsset)
        {
            Vector3Int c = pair.Key;
            bool walkable = true;

            // ① 头顶上一层还有地面：这一格被埋在下面，站不进去
            if (groundAsset.ContainsKey(c + Vector3Int.up))
            {
                walkable = false;
                coveredCount++;
            }
            // ② 地面是不能走的二级类型（比如水）
            else if (blockedType2.Contains(GetType2(db, pair.Value)))
            {
                walkable = false;
                waterCount++;
            }
            // ③ 有家具挡路（GetOwner 能查到多格家具的每一格）
            else if (nav.FurnitureBlocks)
            {
                PlacedObject furniture = map.GetOwner(c, SlotFurniture);
                if (furniture != null && !walkableFurniture.Contains(furniture.assetId))
                {
                    walkable = false;
                    furnitureCount++;
                }
            }

            if (walkable) walkableCount++;
            result.Add(new GridNavData.NavCell { cell = c, walkable = walkable });
        }

        // 6. 写入结果。Undo.RecordObject：记录修改前的状态，可以 Ctrl+Z 撤销
        Undo.RecordObject(nav, "烘焙行走数据");
        nav.SetBakedData(result, System.DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        EditorUtility.SetDirty(nav);                              // 告诉 Unity 这个组件改过了
        EditorSceneManager.MarkSceneDirty(map.gameObject.scene);  // 场景标题出现 *，提醒你保存

        Debug.Log($"烘焙完成：地面 {result.Count} 格，可走 {walkableCount} 格；" +
                  $"不可走：水等 {waterCount} 格、家具 {furnitureCount} 格、被上层覆盖 {coveredCount} 格。记得保存场景。", nav);
        Selection.activeGameObject = map.gameObject;   // 选中它，Scene 视图里就能看到绿色/红色格子
    }

    // 资产的二级类型。资产表里查不到时返回 0
    private static int GetType2(TopoDatabase db, int assetId)
    {
        AssetRow row = db.GetAsset(assetId);
        return row != null ? row.type2 : 0;
    }
}
