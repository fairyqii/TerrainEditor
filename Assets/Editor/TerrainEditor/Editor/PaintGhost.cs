using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace TerrainEditor.EditorTools
{
    /// <summary>
    /// 绘制时鼠标位置的模型半透明预览（“幽灵”）。
    /// 不在场景中创建任何物体：直接用 Graphics.DrawMesh 把网格画进 Scene 视图相机，场景不会被修改，也不会残留。
    /// 拓扑资产按当前周围格子求解出的 Prefab 预览；无拓扑资产按模型路径 + 摆放旋转预览。
    /// </summary>
    public static class PaintGhost
    {
        struct Part
        {
            public Mesh mesh;
            public int subMeshCount;
            public Matrix4x4 local; // 网格相对 Prefab 根节点（含根节点旋转缩放，不含位置）
        }

        static readonly Dictionary<GameObject, List<Part>> s_Parts = new Dictionary<GameObject, List<Part>>();
        static readonly List<TopoOutput> s_Outputs = new List<TopoOutput>();
        static Material s_Mat;
        static MaterialPropertyBlock s_Block;

        static readonly int s_ColorId = Shader.PropertyToID("_Color");

        /// <summary>半透明预览材质（内置 GUI 着色器：不受光照、自带透明混合、所有渲染管线可用）</summary>
        static Material Mat
        {
            get
            {
                if (s_Mat != null) return s_Mat;
                var shader = Shader.Find("Hidden/Internal-Colored");
                s_Mat = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, name = "PaintGhost" };
                s_Mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                s_Mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                s_Mat.SetInt("_Cull", (int)CullMode.Back);
                s_Mat.SetInt("_ZWrite", 0);
                s_Mat.SetInt("_ZTest", (int)CompareFunction.LessEqual);
                return s_Mat;
            }
        }

        public static void ClearCache() => s_Parts.Clear();

        static List<Part> PartsOf(GameObject prefab)
        {
            if (s_Parts.TryGetValue(prefab, out var parts)) return parts;
            parts = new List<Part>();
            var root = prefab.transform;
            var toRoot = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale) * root.worldToLocalMatrix;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || !mf.TryGetComponent<MeshRenderer>(out var mr) || !mr.enabled) continue;
                parts.Add(new Part { mesh = mf.sharedMesh, subMeshCount = mf.sharedMesh.subMeshCount, local = toRoot * mf.transform.localToWorldMatrix });
            }
            foreach (var smr in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null || !smr.enabled) continue;
                parts.Add(new Part { mesh = smr.sharedMesh, subMeshCount = smr.sharedMesh.subMeshCount, local = toRoot * smr.transform.localToWorldMatrix });
            }
            s_Parts[prefab] = parts;
            return parts;
        }

        /// <summary>在 Scene 视图中画出资产放在 cell 时的半透明模型</summary>
        public static void Draw(TopoWorldMap map, TopoDatabase db, AssetRow asset, Vector3Int cell, int rot, float cs, float lh, Color color, Camera camera)
        {
            if (asset == null || camera == null) return;
            var mapMatrix = map != null ? map.transform.localToWorldMatrix : Matrix4x4.identity;
            var basePos = new Vector3(cell.x * cs, cell.y * lh, cell.z * cs);

            if (map != null)
            {
                map.EnsureCache(db);
                TopologyResolver.Resolve(db, map, cell, asset.id, rot, s_Outputs);
            }
            else
            {
                s_Outputs.Clear();
                if (!string.IsNullOrEmpty(asset.modelPath))
                    s_Outputs.Add(new TopoOutput { prefabPath = asset.modelPath, rotY = (rot & 3) * 90f });
            }

            s_Block ??= new MaterialPropertyBlock();
            s_Block.SetColor(s_ColorId, color);
            foreach (var o in s_Outputs)
            {
                var prefab = TEDB.LoadPrefab(o.prefabPath);
                if (prefab == null) continue;
                var r = Quaternion.Euler(0, o.rotY, 0);
                var pivotFix = Vector3.zero;
                var pe = o.prefabId > 0 ? db.GetPrefab(o.prefabId) : null;
                if (pe != null) pivotFix = r * Vector3.Scale(pe.offset, o.flipX ? new Vector3(-1, 1, 1) : Vector3.one);
                var flip = o.flipX ? Matrix4x4.Scale(new Vector3(-1, 1, 1)) : Matrix4x4.identity;
                var placement = mapMatrix * Matrix4x4.TRS(basePos + o.localPos + pivotFix, r, Vector3.one) * flip;
                foreach (var p in PartsOf(prefab))
                    for (int s = 0; s < p.subMeshCount; s++)
                        Graphics.DrawMesh(p.mesh, placement * p.local, Mat, 0, camera, s, s_Block, ShadowCastingMode.Off, false);
            }
        }
    }
}
