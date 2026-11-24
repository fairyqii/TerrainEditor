using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class NPCShout : MonoBehaviour
{
    
    string[] shouts = new string[]{"Hello", "Hey", "Hi", "Yo", "What's up"};
    Coroutine loopRoutine;
    void OnEnable()
    {
        loopRoutine = StartCoroutine(ShoutLoop());
    }

    void OnDisable()
    {
        if (loopRoutine != null)
        {
            StopCoroutine(loopRoutine);
        }
    }
    IEnumerator ShoutLoop()
    {
        while(true)
        {
            float interval = Random.Range(1f, 5f);
            yield return new WaitForSeconds(interval);
             Debug.Log($"NPC Shouts:{shouts[Random.Range(0, shouts.Length)]}");
        }
    }

}
