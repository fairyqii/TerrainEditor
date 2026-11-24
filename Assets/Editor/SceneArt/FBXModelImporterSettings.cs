using UnityEditor;
using UnityEngine;

public class FBXModelImporterSettings : AssetPostprocessor
{
    void OnPreprocessModel()
    {
        // 获取当前正在导入的资源的导入器
        ModelImporter modelImporter = assetImporter as ModelImporter;
        
        // 检查该资源是否为FBX文件
        if (modelImporter != null && assetPath.ToLower().EndsWith(".fbx"))
        {
            // 设置 Bake Axis Conversion 为 true
            modelImporter.bakeAxisConversion = true;
            
            // 你可以在这里添加其他希望默认启用的设置
            // 例如: modelImporter.useFileScale = false;
            // 例如: modelImporter.importCameras = false;
        }
    }
}