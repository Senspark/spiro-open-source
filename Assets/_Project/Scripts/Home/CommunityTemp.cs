using System;
using UnityEngine;

public class CommunityTemp : MonoBehaviour
{
    private void OnEnable()
    {
        if (Spiro.Shared.ScenePrefabNavigator.Instance != null && Spiro.Shared.ScenePrefabNavigator.Instance.CurrentScene != "CommunityScene")
            return;

        FunnelTrackingService.Instance.SetSceneName("community_scene");
    }
}
