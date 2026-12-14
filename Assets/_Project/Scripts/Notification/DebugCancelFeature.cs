using UnityEngine;
using Spiro.Notification;
using Spiro.Shared;
using System.Collections.Generic;

public class DebugCancelFeature : MonoBehaviour
{
    void OnGUI()
    {
        if (GUI.Button(new Rect(10, 10, 200, 100), "FORCE CANCEL ALL"))
        {
            NotificationManager.Instance?.SuspendAllFeatureEvents();
        }
    }
}
