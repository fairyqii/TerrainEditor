using UnityEditor;

namespace TerrainEditor.EditorTools
{
    /// <summary>监听配置目录的文件变化（外部编辑 CSV/JSON 后切回 Unity 自动重新加载）</summary>
    class TEConfigWatcher : AssetPostprocessor
    {
        static bool s_Pending;

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (!TEDB.Loaded || s_Pending) return;
            if (!Relevant(imported) && !Relevant(deleted) && !Relevant(moved) && !Relevant(movedFrom)) return;
            s_Pending = true;
            EditorApplication.delayCall += () =>
            {
                s_Pending = false;
                TEDB.CheckExternalChanges();
            };
        }

        static bool Relevant(string[] paths)
        {
            foreach (var p in paths)
            {
                if (!p.StartsWith(TEPaths.ConfigDir + "/")) continue;
                if (System.IO.Path.GetFileName(p).StartsWith("~$")) continue; // Excel 打开时的锁文件
                if (p.EndsWith(".xlsx") || p.EndsWith(".csv") || p.EndsWith(".json")) return true;
            }
            return false;
        }
    }
}
