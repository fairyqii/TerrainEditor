using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ModularBuilding
{
    /// <summary>
    /// 预览相机：左键/右键拖动旋转，滚轮缩放，中键拖动平移。
    /// 左键按下时先询问 OnLeftPress：返回 true 表示这次按下被其它功能占用（如拖动组件），相机不旋转。
    /// 左键按下后几乎没有移动就松开，视为点击（OnClick）。
    /// </summary>
    public class OrbitCamera : MonoBehaviour
    {
        public Vector3 target = new Vector3(0, 3, 0);
        public float distance = 22f;
        public float yaw = -35f, pitch = 28f;
        public float minDistance = 4f, maxDistance = 80f;
        public float rotateSpeed = 0.3f, zoomSpeed = 0.12f;

        /// <summary>左键按下（不在 UI 上）：返回 true 表示被占用</summary>
        public Func<Vector2, bool> OnLeftPress;
        public event Action<Vector2> OnClick;

        Vector3 m_Down;
        bool m_Pressed, m_Dragging, m_StartedOnUI, m_Captured;
        int m_Button;

        static bool OverUI => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

        void LateUpdate()
        {
            for (int b = 0; b < 3; b++)
            {
                if (!Input.GetMouseButtonDown(b)) continue;
                m_Pressed = true;
                m_Dragging = false;
                m_Button = b;
                m_Down = Input.mousePosition;
                m_StartedOnUI = OverUI;
                m_Captured = b == 0 && !m_StartedOnUI && OnLeftPress != null && OnLeftPress(Input.mousePosition);
            }

            if (m_Pressed && !m_StartedOnUI && !m_Captured && Input.GetMouseButton(m_Button))
            {
                var delta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 10f;
                if (!m_Dragging && (Input.mousePosition - m_Down).sqrMagnitude > 25f) m_Dragging = true;
                if (m_Dragging)
                {
                    if (m_Button == 2)
                    {
                        float k = distance * 0.0025f;
                        target -= (transform.right * delta.x + transform.up * delta.y) * k;
                    }
                    else
                    {
                        yaw += delta.x * rotateSpeed;
                        pitch = Mathf.Clamp(pitch - delta.y * rotateSpeed, -5f, 85f);
                    }
                }
            }

            if (m_Pressed && Input.GetMouseButtonUp(m_Button))
            {
                if (!m_Dragging && !m_StartedOnUI && !m_Captured && m_Button == 0) OnClick?.Invoke(Input.mousePosition);
                m_Pressed = false;
                m_Dragging = false;
                m_Captured = false;
            }

            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f && !OverUI)
                distance = Mathf.Clamp(distance * (1f - wheel * zoomSpeed), minDistance, maxDistance);

            var rot = Quaternion.Euler(pitch, yaw, 0);
            transform.rotation = rot;
            transform.position = target - rot * Vector3.forward * distance;
        }

        /// <summary>按建筑大小调整观察距离</summary>
        public void Frame(Bounds b)
        {
            target = b.center;
            distance = Mathf.Clamp(b.extents.magnitude * 2.6f, minDistance, maxDistance);
        }
    }
}
