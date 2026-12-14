using Spiro.Shared;
using Spiro.Shop;
using UnityEngine;
using TMPro;
using Utilities;

public class PedestalController : MonoBehaviour
{
    [SerializeField] private GameObject handAnimation;
    [SerializeField] private GameObject unequip;
    [SerializeField] private Transform decorPosition;
    [SerializeField] private Collider2D collider;

    [SerializeField, Tooltip("Show debug circle with radius 5 to visualize pedestal influence area")]
    private bool showDebugCircle = true;

    [SerializeField, Tooltip("Label to display the current z-index of this node")]
    private TextMeshProUGUI zIndexLabel;

    public bool enabledDrag;

    private int index = -1;
    private float labelUpdateTimer;
    private int zIndex = -1;
    
    private float lastTapTime;
    private float doubleTapThreshold = 0.3f;
    
    private const float LABEL_UPDATE_INTERVAL = 2f;

    private void Awake()
    {
        DisableAllChildButtons();
    }

    private void Start()
    {
        Vector2 worldPos = transform.position;
        var local = WorldLayerProvider.WorldToLocal(worldPos);
        zIndex = ZIndexConfig.GetZIndexPedestal(local.y);

        ZIndexConfig.ApplySortingOrder(gameObject, zIndex);

        SceneElementRegistry.Register(gameObject.GetInstanceID().ToString(), local);
    }

    private void OnDestroy()
    {
        SceneElementRegistry.Unregister(gameObject.GetInstanceID().ToString());
    }

    private void Update()
    {
        labelUpdateTimer += Time.deltaTime;
        if (labelUpdateTimer >= LABEL_UPDATE_INTERVAL)
        {
            UpdateZIndexLabel();
            labelUpdateTimer = 0f;
        }
    }

    private void UpdateZIndexLabel()
    {
        if (zIndexLabel)
        {
            int zIndex = transform.GetSiblingIndex();
            zIndexLabel.text = zIndex.ToString();
        }
    }

    public void EnableHandAnimation(bool enable)
    {
        if (!handAnimation) return;
        if (decorPosition && decorPosition.childCount > 0) return;
        handAnimation.SetActive(enable);
    }

    public void RemoveOldLandscape()
    {
        if (!decorPosition) return;
        for (int i = decorPosition.childCount - 1; i >= 0; i--)
            Destroy(decorPosition.GetChild(i).gameObject);
    }

    public void EnableUnequipButton(bool enable)
    {
        if (!unequip) return;
        if (decorPosition && decorPosition.childCount > 0)
            unequip.SetActive(enable);
        else
            unequip.SetActive(false);
    }

    public Transform GetDecorPosition()
    {
        return decorPosition ? decorPosition : transform;
    }

    public void SetIndex(int idx) => index = idx;

    public void EquipButton()
    {
        // VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.PedestalEquip, index);
        
        // Tutorial check
        if (UserService.Instance != null && UserService.Instance.TutorialSubState < TutorialSubState.ToManage2)
        {
            TutorialStepAnalytics.RegisterTap();
            EventManager.Instance.Emit(EventKey.TutorialNext);
        }
    }

    public void UnequipButton()
    {
        // Tutorial check
        if (UserService.Instance != null && UserService.Instance.TutorialSubState < TutorialSubState.ToManage2)
            return;
        
        VibrationHelper.Vibrate();
        EventManager.Instance.Emit(EventKey.PedestalUnequip, index);
    }

    private void DisableAllChildButtons()
    {
        // Currently no-op in TS source as well (commented out)
    }
    
    void OnMouseDown()
    {
        if (GameNavigationService.Instance.GamePlayIsDecor)
        {
            if (!handAnimation.activeInHierarchy && !unequip.activeInHierarchy)
                return;
        }

        if (decorPosition.childCount > 0)
        {
            float now = Time.time;
            if (now - lastTapTime <= doubleTapThreshold)
            {
                // Block double-click unequip until the main tutorial is finished.
                if (UserService.Instance != null && UserService.Instance.TutorialMainState != TutorialMainState.Done)
                    return;

                // Double click
                UnequipButton();
                lastTapTime = 0f;
            }
            else
            {
                lastTapTime = now;
            }

            if (SubscriptionService.Current.AllowInteractLandscape)
            {
                VibrationHelper.Vibrate();
                var fishHomeBehavior = decorPosition.GetComponentInChildren<FishHomeBehavior>();
                if (fishHomeBehavior) fishHomeBehavior.MoveToHome();
            }
        }
        else
        {
            EquipButton();
        }
    }

    public void UpdateSortingOrder()
    {
        ZIndexConfig.ApplySortingOrder(gameObject, zIndex);
    }
}
