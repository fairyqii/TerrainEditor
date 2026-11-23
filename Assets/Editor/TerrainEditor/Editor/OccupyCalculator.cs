using System.Collections.Generic;
using UnityEngine;

namespace TerrainEditor.EditorTools
{
    /// <summary>根据模型网格的包围盒计算占据空间（单位：米，相对模型坐标原点）</summary>
    public static class OccupyCalculator
    {
        /// <summary>
        /// 合并模型下所有网格的包围盒（按各网格相对模型根节点的变换），
        /// 得到 box 中心相对原点的偏移和尺寸。例：原点在地面中心、高 3 米 → 中心 (0, 1.5, 0)，尺寸 (宽, 3, 深)。
        /// </summary>
        public static bool FromModel(GameObject model, out Vector3 center, out Vector3 size)
        {
            center = Vector3.zero;
            size = Vector3.zero;
            if (model == null) return false;

            var root = model.transform;
            // 摆放时会保留根节点的旋转和缩放（位置由格子决定），所以计算时只去掉根节点的位置
            var toRoot = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale) * root.worldToLocalMatrix;
            bool any = false;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;

            void Add(Bounds b, Matrix4x4 m)
            {
                var c = b.center;
                var e = b.extents;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                any = true;
            }

            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null || !mf.TryGetComponent<MeshRenderer>(out _)) continue;
                Add(mf.sharedMesh.bounds, toRoot * mf.transform.localToWorldMatrix);
            }
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.sharedMesh == null) continue;
                Add(smr.sharedMesh.bounds, toRoot * smr.transform.localToWorldMatrix);
            }
            if (!any) return false;

            center = Round((min + max) * 0.5f);
            size = Round(max - min);
            return true;
        }

        public static bool FromModel(GameObject model, List<float> occupy)
        {
            if (!FromModel(model, out var c, out var s)) return false;
            OccupyUtil.Write(new List<OccupyBox> { new OccupyBox { center = c, size = s } }, occupy);
            return true;
        }

        static Vector3 Round(Vector3 v) => new Vector3(OccupyUtil.Round(v.x), OccupyUtil.Round(v.y), OccupyUtil.Round(v.z));
    }
}
