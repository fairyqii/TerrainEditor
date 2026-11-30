using System.Collections;
using System.Collections.Generic;
using System.Xml.Serialization;
using UnityEngine;

public interface IInteractable 
{
    string Prompt {get; }

    bool CanInteract(GameObject who);

    void Interact(GameObject who);


}
