using UnityEngine;

/// <summary>
/// 斜向俯视的跟随相机。
///   相机始终跟着目标（玩家），从斜上方看下去
///   鼠标左右移动 → 绕着玩家水平转，不限制角度，可以一直转圈
///   鼠标上下移动 → 调整俯视角度，以默认角度为中心，上下各 45°（Pitch Range 可以改）
///   按住 Alt    → 镜头不再跟着鼠标转，鼠标指针放出来；松开后恢复
///   滚轮        → 拉近拉远
///   鼠标灵敏度可以在 Inspector 里调，也可以在游戏里通过 Sensitivity 属性修改（比如设置界面的滑动条）
///
/// 挂在哪：Main Camera 上。Target 拖玩家（轴心在脚底的那个物体）。
/// 鼠标指针由这个脚本统一管理：
///   转镜头时锁定并隐藏；按住 Alt、或者 InputLocked 为 true（打开背包、对话）时放出来，可以点 UI
///   其他脚本只需要设置 InputLocked，不要再自己改 Cursor
/// </summary>
public class FollowCamera : MonoBehaviour
{
    // 鼠标控制方式。enum 在 Inspector 里显示成下拉框
    public enum RotateMode
    {
        Always,          // 鼠标一动就转镜头，指针锁在屏幕中央并隐藏（第三人称动作游戏常用）
        HoldRightMouse,  // 按住右键拖动才转，平时指针可见、可以点东西（俯视角 RPG 常用）
    }

    // ================================================================ 可配置参数

    [Header("跟随目标")]
    [Tooltip("跟随谁。拖玩家进来（轴心在脚底的那个物体）")]
    [SerializeField] private Transform target;

    [Tooltip("相机看向的点相对目标的偏移，米。(0, 1.2, 0) = 看向玩家胸口附近")]
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 1.2f, 0f);

    [Tooltip("跟随的平滑程度。越大跟得越紧，0 = 完全不平滑（硬跟随）")]
    [SerializeField] private float followSmoothing = 12f;

    [Header("俯视角度（度）")]
    [Tooltip("默认的俯视角度，也是鼠标上下转动的中心。0 = 水平看，90 = 从正上方往下看。斜向俯视一般 40～60")]
    [SerializeField, Range(MinSafePitch, MaxSafePitch)] private float startPitch = 45f;

    [Tooltip("以 Start Pitch 为中心，鼠标往上、往下各能转多少度。超出 0～89° 的部分会被截掉")]
    [SerializeField, Range(0f, 90f)] private float pitchRange = 45f;

    [Header("鼠标")]
    [SerializeField] private RotateMode rotateMode = RotateMode.Always;

    [Tooltip("鼠标灵敏度。越大转得越快")]
    [SerializeField, Range(MinSensitivity, MaxSensitivity)] private float mouseSensitivity = 3f;

    [Tooltip("鼠标上下移动时是否调整俯视角度。关掉后角度固定在 Start Pitch")]
    [SerializeField] private bool allowPitch = true;

    [Tooltip("上下反转：勾选后鼠标往上推 = 更俯视")]
    [SerializeField] private bool invertY = false;

    [Tooltip("按住其中任意一个键：镜头不再跟着鼠标转，鼠标指针放出来，可以点 UI 或场景里的东西；松开后恢复")]
    [SerializeField] private KeyCode[] freeCursorKeys = { KeyCode.LeftAlt, KeyCode.RightAlt };

    [Tooltip("转镜头、缩放的平滑程度。越大越跟手，0 = 完全不平滑")]
    [SerializeField] private float viewSmoothing = 20f;

    [Header("滚轮缩放（米）")]
    [SerializeField] private bool enableZoom = true;
    [Tooltip("开局时相机离看向点多远")]
    [SerializeField] private float startDistance = 10f;
    [SerializeField] private float minDistance = 5f;
    [SerializeField] private float maxDistance = 18f;
    [Tooltip("滚轮滚一格，拉近或拉远多少米")]
    [SerializeField] private float zoomStep = 1.5f;

    // const：编译时就确定、永远不变的常量。上面的 Range 和下面的代码共用，范围只写一处
    public const float MinSensitivity = 0.1f;
    public const float MaxSensitivity = 10f;

    // 俯视角度的安全范围：不管 Start Pitch 和 Pitch Range 怎么填，都不会超出
    public const float MinSafePitch = 0f;    // 水平。再往下，相机会降到看向点以下，钻进地里（地面没有碰撞体，挡不住相机）
    public const float MaxSafePitch = 89f;   // 接近正上方。到 90° 以上画面会翻过去

    // ================================================================ 运行时状态

    // "目标值"由鼠标和滚轮直接修改；"当前值"每帧往目标值靠近一点，这样画面是平滑的
    private float targetYaw, currentYaw;            // 水平角，度。0 = 相机看向世界 +z 方向
    private float targetPitch, currentPitch;        // 俯视角，度
    private float targetDistance, currentDistance;  // 距离，米
    private Vector3 currentFocus;                   // 当前看向的点（平滑跟随用）
    private bool cursorLocked;                      // 鼠标指针当前是否锁定，用来判断状态有没有变
    private int skipMouseFrames;                    // 指针重新锁定后，还要忽略几帧鼠标移动（原因见 SetCursorLocked）

    // 鼠标上下能转到的最小、最大角度。=> 表示每次读取都重新计算，在 Inspector 里改了参数马上生效
    // Mathf.Max / Mathf.Min：取较大 / 较小的值，用来把范围截在安全范围以内
    private float MinPitch => Mathf.Max(MinSafePitch, startPitch - pitchRange);
    private float MaxPitch => Mathf.Min(MaxSafePitch, startPitch + pitchRange);

    // ================================================================ 对外接口

    /// <summary>为 true 时：鼠标和滚轮不再控制镜头，鼠标指针放出来。打开背包、对话时由别的脚本设置</summary>
    public bool InputLocked { get; set; }

    /// <summary>
    /// 鼠标灵敏度。设置界面的滑动条可以直接改它，超出范围会被限制在 0.1～10。
    /// 写法说明：get 返回字段的值；set 里的 value 是赋进来的值，先 Clamp 再存
    /// </summary>
    public float Sensitivity
    {
        get => mouseSensitivity;
        set => mouseSensitivity = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
    }

    /// <summary>当前跟随的目标</summary>
    public Transform Target => target;

    /// <summary>
    /// 换一个跟随目标，比如玩家是运行时生成的。
    /// snap = true：镜头立刻跳到新目标；false：平滑地移过去
    /// </summary>
    public void SetTarget(Transform newTarget, bool snap = true)
    {
        target = newTarget;
        if (snap) Snap();
    }

    /// <summary>
    /// 立刻跳到目标位置和目标角度，跳过平滑。
    /// 玩家传送、切换场景后调用，否则镜头会从旧位置"飞"过去
    /// </summary>
    public void Snap()
    {
        currentYaw = targetYaw;
        currentPitch = targetPitch;
        currentDistance = targetDistance;
        if (target != null) currentFocus = target.position + targetOffset;
        ApplyTransform();
    }

    // ================================================================ 生命周期

    void Start()
    {
        // 开局让相机在玩家身后：水平角取玩家的朝向
        // transform.eulerAngles.y：物体绕 y 轴转了多少度（就是 Inspector 里 Rotation 的 Y）
        targetYaw = target != null ? target.eulerAngles.y : transform.eulerAngles.y;
        targetPitch = Mathf.Clamp(startPitch, MinPitch, MaxPitch);
        targetDistance = Mathf.Clamp(startDistance, minDistance, maxDistance);
        Snap();

        // 按当前状态设置一次鼠标指针。第二个参数 true = 不管状态有没有变都强制设置
        SetCursorLocked(ShouldRotate(), true);
    }

    // LateUpdate：所有 Update 之后执行。玩家在 Update 里移动完，相机再跟上，画面不会抖
    void LateUpdate()
    {
        if (target == null) return;

        // ---------- 1. 这一帧要不要转镜头 ----------
        bool rotating = ShouldRotate();
        SetCursorLocked(rotating);   // 转镜头时锁定指针，不转时（比如按住 Alt）放出来

        // ---------- 2. 鼠标 → 目标角度 ----------
        if (rotating)
        {
            if (skipMouseFrames > 0)
            {
                skipMouseFrames--;   // 指针刚重新锁定，这一帧的鼠标移动不算
            }
            else
            {
                ReadMouse();
            }
        }

        // ---------- 3. 滚轮 → 目标距离 ----------
        // 按住 Alt 时滚轮照常可以缩放，只有 InputLocked（背包、对话）时不行
        if (enableZoom && !InputLocked)
        {
            // Input.mouseScrollDelta.y：这一帧滚轮滚了几格，往前滚为正，没滚是 0
            // 往前滚 = 拉近 = 距离变小，所以用减号
            targetDistance -= Input.mouseScrollDelta.y * zoomStep;
            targetDistance = Mathf.Clamp(targetDistance, minDistance, maxDistance);
        }

        // ---------- 4. 当前值往目标值靠近（平滑） ----------
        float tView = SmoothFactor(viewSmoothing);
        // Mathf.Lerp(a, b, t)：在 a 和 b 之间按比例 t 取值。t = 0 得 a，t = 1 得 b
        currentYaw = Mathf.Lerp(currentYaw, targetYaw, tView);
        currentPitch = Mathf.Lerp(currentPitch, targetPitch, tView);
        currentDistance = Mathf.Lerp(currentDistance, targetDistance, tView);

        // Vector3.Lerp：向量版的 Lerp，看向的点平滑地追上玩家
        // 按住 Alt 时镜头照样跟着玩家走，只是不再跟着鼠标转
        Vector3 desiredFocus = target.position + targetOffset;
        currentFocus = Vector3.Lerp(currentFocus, desiredFocus, SmoothFactor(followSmoothing));

        // ---------- 5. 算出相机的位置和朝向 ----------
        ApplyTransform();
    }

    // ================================================================ 内部方法

    /// <summary>读取这一帧的鼠标移动，修改目标角度。左右不限制，上下限制在 MinPitch～MaxPitch</summary>
    private void ReadMouse()
    {
        // Input.GetAxis("Mouse X")：这一帧鼠标水平移动了多少，往右为正
        //   鼠标移动量本身就是"这一帧的量"，不用乘 Time.deltaTime
        // 左右只累加、不限制，所以可以绕着玩家一直转圈
        targetYaw += Input.GetAxis("Mouse X") * mouseSensitivity;

        if (!allowPitch) return;

        // Input.GetAxis("Mouse Y")：往上为正
        // 默认：鼠标往上推 → 角度变小 → 视线变平（像抬头）。invertY 反过来
        float dy = Input.GetAxis("Mouse Y") * mouseSensitivity;
        targetPitch += invertY ? dy : -dy;

        // 上下限制：默认 Start Pitch 45、Pitch Range 45 → 0°（水平）～89°（接近正上方）
        targetPitch = Mathf.Clamp(targetPitch, MinPitch, MaxPitch);
    }

    /// <summary>
    /// 用当前的角度、距离、看向点，摆好相机。
    ///
    ///   侧面看：      相机 ●
    ///                       ╲   看的方向（由 pitch、yaw 决定）
    ///                        ╲  长度 = distance
    ///                         ● 看向点 = 玩家位置 + targetOffset
    ///
    /// 相机位置 = 看向点 - 看的方向 × 距离（从看向点沿视线往回退）
    /// </summary>
    private void ApplyTransform()
    {
        // Quaternion.Euler(x, y, z)：绕 x 轴转 pitch（俯视），绕 y 轴转 yaw（水平方向），不绕 z 轴（不歪头）
        Quaternion rotation = Quaternion.Euler(currentPitch, currentYaw, 0f);

        // rotation * Vector3.forward：把"正前方"按这个旋转转过去，得到相机看的方向（长度 1）
        transform.position = currentFocus - rotation * Vector3.forward * currentDistance;
        transform.rotation = rotation;
    }

    /// <summary>这一帧鼠标该不该控制镜头</summary>
    private bool ShouldRotate()
    {
        if (InputLocked) return false;            // 背包、对话打开着
        if (IsFreeCursorKeyHeld()) return false;  // 按住了 Alt
        if (rotateMode == RotateMode.Always) return true;
        // Input.GetMouseButton(1)：右键按住期间每帧为 true。0 = 左键，1 = 右键，2 = 中键
        return Input.GetMouseButton(1);
    }

    /// <summary>是否按住了 freeCursorKeys 里的任意一个键（默认左 Alt、右 Alt）</summary>
    private bool IsFreeCursorKeyHeld()
    {
        if (freeCursorKeys == null) return false;

        // foreach 遍历数组里的每一个键。Input.GetKey(键)：按住期间每帧为 true
        foreach (KeyCode key in freeCursorKeys)
        {
            if (Input.GetKey(key)) return true;   // 有一个按住了就够了，不用再看后面的
        }
        return false;
    }

    /// <summary>
    /// 锁定或放开鼠标指针。只在状态变化时才真正设置。
    /// 为什么不每帧都设置：编辑器里按 Esc 可以临时放出鼠标，每帧强制锁定的话就放不出来了
    /// </summary>
    private void SetCursorLocked(bool locked, bool force = false)
    {
        if (!force && locked == cursorLocked) return;
        cursorLocked = locked;

        // Cursor.lockState：Locked = 锁在屏幕中央（移动鼠标只产生移动量，不会移出窗口）；None = 普通鼠标
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        // Cursor.visible：指针是否显示
        Cursor.visible = !locked;

        // 松开 Alt 时，指针从屏幕上某个位置被拉回中央。有的平台会把这一下算成一次很大的鼠标移动，
        // 镜头会猛地甩一下。所以重新锁定后，先忽略 2 帧鼠标输入（大约 0.03 秒，感觉不出来）
        if (locked) skipMouseFrames = 2;
    }

    /// <summary>
    /// 把"平滑程度"换算成这一帧的插值比例，和帧率无关。
    /// 直接写 Lerp(a, b, 0.1f) 的话，帧率越高追得越快；用这个公式，每秒追上的比例是固定的
    /// </summary>
    private static float SmoothFactor(float smoothing)
    {
        if (smoothing <= 0f) return 1f;   // 0 = 不平滑，直接到位
        // Mathf.Exp(x)：e 的 x 次方
        return 1f - Mathf.Exp(-smoothing * Time.deltaTime);
    }

    // OnValidate：在 Inspector 里改数值时调用（只在编辑器里）。防止最小距离填得比最大距离还大
    void OnValidate()
    {
        if (maxDistance < minDistance) maxDistance = minDistance;
    }

    // 选中相机时，在 Scene 视图里画一条线连到看向点，方便调 targetOffset
    void OnDrawGizmosSelected()
    {
        if (target == null) return;
        Gizmos.color = Color.yellow;
        Vector3 focus = target.position + targetOffset;
        Gizmos.DrawLine(transform.position, focus);
        Gizmos.DrawWireSphere(focus, 0.2f);
    }
}
