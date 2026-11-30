using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class PlayerController : MonoBehaviour
{
    [Header("移动")]
    [SerializeField] private float walkSpeed = 3f;
    [SerializeField] private float runSpeed = 6f;
    [SerializeField] private float rotateSpeed = 720f;

    [Header("跳跃与重力")]
    [SerializeField] private float gravity = -20f;
    [SerializeField] private float jumpHeight = 1.2f;

    [Header("引用")]
    [SerializeField] private Transform cameraTransform;
    [SerializeField] private GridNavData nav;

    [Header("体型")]
    [SerializeField] private float bodyRadius = 0.3f;

    private Animator anim;
    private float verticalVelocity;

    public bool InputLocked {get; set;}
    public bool IsGrounded {get; set;}

    private static readonly int SpeedHash = Animator.StringToHash("Speed");

    void Awake()
    {
        // cc = GetComponent<CharacterController>();
        anim = GetComponentInChildren<Animator>();
        if(cameraTransform == null)
        {
            cameraTransform = Camera.main.transform;
        }

        if (nav == null)
        {
            nav = FindObjectOfType<GridNavData>();

        }
        if (nav ==null)
        {
            Debug.LogError("没有找到GridNavData，请在场景中添加一个");            
        }

    }



    void Start()
    {
        if (nav != null && nav.TryGetGroundHeight(transform.position + Vector3.up * 0.5f, out float groundHeight))
        {
            Vector3 p = transform.position;
            p.y = groundHeight;
            transform.position = p;
            IsGrounded = true;
        }
    }

    void Update()
    {
        // 读取输入
        Vector2 input = Vector2.zero;
        if (!InputLocked)
        {
            input = new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));
        }
        input = Vector2.ClampMagnitude(input,1f);

        // 把输入转换成 相对相机 的方向
        Vector3 cameraForward = cameraTransform.forward;
        cameraForward.y = 0;           
        cameraForward.Normalize();    

        Vector3 cameraRight = cameraTransform.right;
        cameraRight.y = 0;
        cameraRight.Normalize();

        Vector3 moveDir = cameraForward * input.y + cameraRight * input.x;

        // 转向移动方向
        if (moveDir.sqrMagnitude > 0.001f)
        {
            Quaternion target = Quaternion.LookRotation(moveDir);
            transform.rotation = Quaternion.RotateTowards(transform.rotation,target,rotateSpeed *Time.deltaTime);

        }



        // shift快速移动
        float speed = Input.GetKey(KeyCode.LeftShift) ? runSpeed:walkSpeed;
        Vector3 horizontalMotion = moveDir * speed *Time.deltaTime;
        int feetLayer = nav.WorldYToLayer(transform.position.y);
        Vector3 pos = transform.position;
        if (horizontalMotion.x != 0f && CanStep(pos, new Vector3(horizontalMotion.x,0f,0f), feetLayer))
        {
            pos.x += horizontalMotion.x;
        }

        if(horizontalMotion.z != 0f && CanStep(pos, new Vector3(0f,0f,horizontalMotion.z),feetLayer))
        {
            pos.z += horizontalMotion.z;
        }

        float groundy = nav.TryGetGroundHeight(pos + Vector3.up * 0.01f, out float g)?g:float.NegativeInfinity;

        if (IsGrounded && !InputLocked && Input.GetButtonDown("Jump"))
        {
            verticalVelocity = Mathf.Sqrt(jumpHeight * -2f *gravity);
            IsGrounded = false;
        }

        if (!IsGrounded)
        {
            verticalVelocity += gravity * Time.deltaTime;

        }
        pos.y += verticalVelocity * Time.deltaTime;


        if (pos.y <= groundy)
        {
            pos.y = groundy;
            verticalVelocity = 0f;
            IsGrounded = true;            
        }
        else
        {
            IsGrounded = false;            
        }
        transform.position = pos;



        // 更新动画
        if (anim != null)
        {
            anim.SetFloat(SpeedHash, moveDir.magnitude * speed);
        }
    }

    private bool CanStep(Vector3 pos, Vector3 delta, int feetLayer)
    {
        Vector3 probe = pos + delta + delta.normalized * bodyRadius;
        return nav.CanEnter(probe,feetLayer);

    }
}
