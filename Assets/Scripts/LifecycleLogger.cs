using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class LifecycleLogger : MonoBehaviour
{
    private int frame;
    private float timer;

    void Awake()
    {
        Debug.Log($"[{name}] Awake");
    }

    void OnEnable()
    {
        Debug.Log($"[{name}] OnEnable");
    }

    void Start()
    {
        Debug.Log($"[{name}] Start");
        StartCoroutine(CoroutineTick());

    }

    void FixedUpdate()
    {
        if (frame < 3)
            Debug.Log($"[{name}] FixedUpdate");
    }

    void Update()
    {
        timer+= Time.deltaTime;
        if (timer >= 1f)
            timer -= 1f;
            Debug.Log($"[{name}] Update 第{frame}帧，已经过了{timer}");
        frame++;

    }

    IEnumerator CoroutineTick()
    {
        while (true)
        {
            yield return new WaitForSeconds(1f);
            Debug.Log($"[{name}] 协程在运行");
        }
    }

    void LateUpdate()
    {
      if (frame <3)
            Debug.Log($"[{name}] LateUpdate");
    }

    void OnDisable()
    {
        Debug.Log($"[{name}] OnDisable");
    }

    void OnDestroy()
    {
        Debug.Log($"[{name}] OnDestroy");
    }


}
