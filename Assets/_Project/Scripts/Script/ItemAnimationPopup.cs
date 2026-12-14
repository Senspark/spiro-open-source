using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using DG.Tweening;
using Cysharp.Threading.Tasks;
using Spiro.Shared.UI;
using Spiro.Shop;
using Utilities;
using Random = UnityEngine.Random;

public class ItemAnimationPopup : MonoBehaviour
{
    [SerializeField] private IconConfig iconConfig;
    [SerializeField] private RectTransform leftSpawn;
    [SerializeField] private RectTransform rightSpawn;
    [SerializeField] private Image itemObject;

    [SerializeField] private RectTransform inventoryPos;
    [SerializeField] private RectTransform diamondPos;
    [SerializeField] private RectTransform starCorePos;
    [SerializeField] private RectTransform zenPointPos;

    [SerializeField] private RectTransform holder;
    [SerializeField] private RectTransform holderPos;
    private float holderTweenDuration = 0.5f;

    // All flying clones are instantiated under here; the popup closes once it empties.
    [SerializeField] private RectTransform itemParent;
    
    // ── Burst tracking ────────────────────────────────────────────────────────────────
    // Take-off and landing are reported to RewardFlowSequencer, which is what lets a currency
    // counter hold its count-up until the reward has visibly landed on it. Counting lives there
    // rather than here because a burst is often reserved long before this popup is even shown.
    // Tabs this popup still has icons in the air for, so a teardown mid-flight (scene swap) can
    // release exactly those holds — not a queued one whose burst hasn't started yet.
    private readonly HashSet<IconTab> _flyingTabs = new();

    private struct PendingFlyItem
    {
        public Image item;
        public RectTransform rectTransform;
        public IconTab tab;
        public RectTransform endPoint;
    }

    private readonly List<PendingFlyItem> _pendingFlyItems = new();
    private Action _onChestRewardComplete;

    private void OnDestroy()
    {
        foreach (var tab in _flyingTabs) RewardFlowSequencer.Release(tab);
        _flyingTabs.Clear();
    }

    private void OnDisable()
    {
        foreach (var p in _pendingFlyItems)
        {
            p.rectTransform.DOKill();
            if (p.item != null) Destroy(p.item.gameObject);
        }
        _pendingFlyItems.Clear();
    }

    private int _activeItems;
    private bool _holderShown;
    private bool isSpawnLeft = true;
    
    private float minRadiusRandom = 40f;
    private float maxRadiusRandom = 80f;
    private float scaleBegin = 100f;
    private float scaleMid   = 200f;
    private float scaleEnd   = 65f;
    private float timeBegin = 0.7f;
    private float timeEnd   = 0.9f;
    private float timeDelay = 0.5f;
    private float timeEndHold = 0.05f;
    private AnimationCurve curveBegin = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
    private Ease curveEnd = Ease.InCirc;

    // Slides the holder out to the left: from resting X (0), tweens one full width to -width (offscreen).
    public void ShowHolder()
    {
        if (holder == null) return;
        var width = holder.rect.width;
        holder.anchoredPosition = new Vector2(0f, holder.anchoredPosition.y);
        holder.DOAnchorPosX(-width, holderTweenDuration);
    }

    // Slides the holder in from the left: parks it at -width (offscreen), then tweens its X back to 0.
    public void HideHolder()
    {
        if (holder == null) return;
        var width = holder.rect.width;
        holder.anchoredPosition = new Vector2(-width, holder.anchoredPosition.y);
        holder.DOAnchorPosX(0f, holderTweenDuration);
    }

    public async UniTaskVoid Play(IconTab tab, int quantity, RectTransform endOverride = null)
    {
        var count = CalculateQuantity(tab, quantity);
        if (count <= 0)
        {
            // Nothing to fly. A counter reserved for this tab would otherwise sit on its old value
            // until the hold times out.
            RewardFlowSequencer.Release(tab);
            return;
        }

        var sprite = iconConfig != null ? iconConfig.Get(tab)?.icon : null;
        var scatter = count > 1;
        var spawn = isSpawnLeft || rightSpawn == null ? leftSpawn : rightSpawn;
        isSpawnLeft = !isSpawnLeft;
        
        var useHolder = endOverride == null && holder != null && holderPos != null;

        for (var i = 0; i < count; i++)
        {
            SpawnAndAnimate(sprite, scatter, tab, endOverride, spawn, useHolder);
            await UniTask.Delay(50);
        }
    }

    /// <summary>
    /// Chạy hiệu ứng thưởng mở rương:
    /// Các item xuất hiện ngay tại rương (chestAnchor) từ bên trong bung lên, sau đó tự động bay vào
    /// holder (đối với vật phẩm/cá) hoặc bay vào diamond target (đối với kim cương).
    /// </summary>
    public void PlayChestRewards(
        List<ShopItemResult> results,
        RectTransform chestAnchor = null,
        Vector2? customOffset = null,
        RectTransform diamondTarget = null,
        Action onComplete = null)
    {
        if (results == null || results.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        int diamondAmount = 0;
        int fishCount = 0;
        int tankCount = 0;
        int landscapeCount = 0;

        foreach (var item in results)
        {
            if (item == null) continue;
            switch (item.type)
            {
                case ShopItemType.Diamond:
                    diamondAmount += Mathf.RoundToInt(item.firstStat);
                    break;
                case ShopItemType.Fish:
                    fishCount++;
                    break;
                case ShopItemType.FishTank:
                    tankCount++;
                    break;
                case ShopItemType.Landscape:
                    landscapeCount++;
                    break;
                case ShopItemType.BoxFishTank:
                    tankCount += 5;
                    break;
                case ShopItemType.BoxFishLandscape:
                    fishCount += 5;
                    landscapeCount += 5;
                    break;
            }
        }

        var rewards = new List<(IconTab tab, int quantity)>();
        if (diamondAmount > 0) rewards.Add((IconTab.Diamond, diamondAmount));
        if (fishCount > 0) rewards.Add((IconTab.Fish, fishCount));
        if (tankCount > 0) rewards.Add((IconTab.FishTank, tankCount));
        if (landscapeCount > 0) rewards.Add((IconTab.Landscape, landscapeCount));

        if (rewards.Count == 0)
        {
            onComplete?.Invoke();
            return;
        }

        PlayChestRewardsInternal(rewards, chestAnchor, customOffset, diamondTarget, onComplete).Forget();
    }

    /// <summary>Overload tương thích ngược</summary>
    public void PlayRewardsWaitForClick(
        List<ShopItemResult> results,
        RectTransform chestAnchor = null,
        Vector2? customOffset = null,
        RectTransform diamondTarget = null,
        Action onComplete = null)
    {
        PlayChestRewards(results, chestAnchor, customOffset, diamondTarget, onComplete);
    }

    public void PlayRewardsWaitForClick(
        List<ShopItemResult> results,
        RectTransform chestAnchor,
        Vector2? customOffset,
        Action onComplete)
    {
        PlayChestRewards(results, chestAnchor, customOffset, null, onComplete);
    }

    private async UniTaskVoid PlayChestRewardsInternal(
        List<(IconTab tab, int quantity)> rewards,
        RectTransform chestAnchor,
        Vector2? customOffset,
        RectTransform diamondTarget,
        Action onComplete)
    {
        _onChestRewardComplete = onComplete;
        _pendingFlyItems.Clear();

        var parent = itemParent != null ? itemParent : (RectTransform)transform;

        // Điểm đặt phần thưởng tại rương (ngay vị trí nắp rương)
        Vector2 centerLocal = Vector2.zero;
        Vector2 chestPos = Vector2.zero;
        if (chestAnchor != null)
        {
            centerLocal = ToLocal(parent, chestAnchor);
            Vector2 offset = customOffset ?? new Vector2(0f, 450f);
            chestPos = centerLocal + offset;
        }

        int rewardTypeCount = rewards.Count;
        float spacing = rewardTypeCount > 2 ? 130f : 160f;
        float targetScale = rewardTypeCount > 1 ? 150f : 180f;

        bool hasHolderItems = false;
        for (int i = 0; i < rewardTypeCount; i++)
        {
            if (rewards[i].tab != IconTab.Diamond)
            {
                hasHolderItems = true;
                break;
            }
        }

        // Hiện holder trượt ra sẵn sàng đón item (chỉ hiện khi có item bay vào holder)
        if (hasHolderItems && holder != null && !_holderShown)
        {
            _holderShown = true;
            ShowHolder();
        }

        for (int i = 0; i < rewardTypeCount; i++)
        {
            var (tab, qty) = rewards[i];
            var sprite = iconConfig != null ? iconConfig.Get(tab)?.icon : null;

            var item = Instantiate(itemObject, parent);
            item.gameObject.SetActive(true);
            if (sprite != null) item.sprite = sprite;
            item.SetNativeSize();

            _activeItems++;
            _flyingTabs.Add(tab);
            RewardFlowSequencer.BurstSpawned(tab);

            var rt = item.rectTransform;

            // Vị trí xuất phát: từ bên trong lòng rương bắn lên
            Vector2 spawnLocal = centerLocal + new Vector2(0f, 20f);
            // Vị trí dừng chân: nổi ngay chỗ nắp rương, dàn đều theo chiều ngang
            Vector2 restLocal = chestPos + new Vector2(spacing * (i - (rewardTypeCount - 1) * 0.5f), 0f);

            rt.anchoredPosition = spawnLocal;
            rt.sizeDelta = Vector2.zero;

            RectTransform endPoint;
            if (tab == IconTab.Diamond)
            {
                endPoint = diamondTarget != null ? diamondTarget : diamondPos;
            }
            else
            {
                endPoint = (holder != null && holderPos != null) ? holderPos : inventoryPos;
            }

            _pendingFlyItems.Add(new PendingFlyItem
            {
                item = item,
                rectTransform = rt,
                tab = tab,
                endPoint = endPoint
            });

            // Hiệu ứng item nảy ra từ bên trong rương khi rương mở
            var seq = DOTween.Sequence();
            seq.Append(rt.DOAnchorPos(restLocal, 0.35f).SetEase(Ease.OutBack));
            seq.Join(rt.DOSizeDelta(Vector2.one * targetScale, 0.35f).SetEase(Ease.OutBack));
            seq.SetLink(item.gameObject);
        }

        // Tạm dừng một nhịp ngắn (350ms) để người chơi thấy rõ vật phẩm bung lên từ rương
        await UniTask.Delay(350);

        FlyPendingItemsToBag();
    }

    private void FlyPendingItemsToBag()
    {
        VibrationHelper.Vibrate();

        bool hasHolderItems = false;
        for (int i = 0; i < _pendingFlyItems.Count; i++)
        {
            if (_pendingFlyItems[i].endPoint == holderPos)
            {
                hasHolderItems = true;
                break;
            }
        }

        // Đảm bảo holder được mở ra đón các item bay vào (nếu có item bay vào holder)
        if (hasHolderItems && holder != null && !_holderShown)
        {
            _holderShown = true;
            ShowHolder();
        }

        var parent = itemParent != null ? itemParent : (RectTransform)transform;

        for (int i = 0; i < _pendingFlyItems.Count; i++)
        {
            var p = _pendingFlyItems[i];
            if (p.item == null || p.rectTransform == null) continue;

            p.rectTransform.DOKill();

            var rt = p.rectTransform;
            var tab = p.tab;
            var itemGo = p.item.gameObject;
            var endTarget = p.endPoint;
            float staggerDelay = i * 0.08f;

            var endLocal = GetTargetLocalPos(parent, endTarget);

            var seq = DOTween.Sequence();
            if (staggerDelay > 0f)
                seq.AppendInterval(staggerDelay);

            seq.Append(rt.DOAnchorPos(endLocal, 0.65f).SetEase(curveEnd));
            seq.Join(rt.DOSizeDelta(Vector2.one * scaleEnd, 0.65f).SetEase(curveEnd));
            seq.AppendInterval(timeEndHold);
            seq.OnComplete(() =>
            {
                if (itemGo != null) Destroy(itemGo);
                RewardFlowSequencer.BurstLanded(tab);
                if (!RewardFlowSequencer.IsFlying(tab)) _flyingTabs.Remove(tab);
                OnItemFinished();
            });
            seq.SetLink(itemGo);
        }

        _pendingFlyItems.Clear();
    }

    private Vector2 GetTargetLocalPos(RectTransform parent, RectTransform target)
    {
        if (target == null) return Vector2.zero;
        if (target == holderPos && holder != null)
        {
            float currentHolderX = holder.anchoredPosition.x;
            float finalHolderX = -holder.rect.width;
            float diff = finalHolderX - currentHolderX;
            Vector2 currentLocal = ToLocal(parent, target);
            return new Vector2(currentLocal.x + diff, currentLocal.y);
        }
        return ToLocal(parent, target);
    }

    // How many icons to spawn for a given raw amount.
    // Currencies (Diamond/StarCore/ZenPoint) scale by magnitude (1 → 1, ≤10 → 2, ≤100 → 3, ≤1000 → 4, >1000 → 5);
    // collectibles (Fish/FishTank/Landscape and anything else) just clamp the amount to a max of 5.
    private static int CalculateQuantity(IconTab tab, int quantity)
    {
        switch (tab)
        {
            case IconTab.Diamond:
            case IconTab.StarCore:
            case IconTab.ZenPoint:
                if (quantity <= 1)    return 1;
                if (quantity <= 10)   return 2;
                if (quantity <= 100)  return 3;
                if (quantity <= 1000) return 4;
                return 5;
            default:
                return Mathf.Min(quantity, 5);
        }
    }

    private void SpawnAndAnimate(Sprite sprite, bool scatter, IconTab tab, RectTransform endOverride, RectTransform spawn, bool useHolder)
    {
        var parent = itemParent != null ? itemParent : (RectTransform)transform;
        var item = Instantiate(itemObject, parent);
        item.gameObject.SetActive(true);
        if (sprite != null) item.sprite = sprite;
        _activeItems++;
        _flyingTabs.Add(tab);
        RewardFlowSequencer.BurstSpawned(tab);

        var rt = item.rectTransform;
        rt.anchoredPosition = ToLocal(parent, spawn);
        rt.sizeDelta = Vector2.one * scaleBegin;
        
        var endPoint = endOverride != null ? endOverride
            : useHolder ? holderPos
            : tab switch
            {
                IconTab.Fish or IconTab.FishTank or IconTab.Landscape => inventoryPos,
                IconTab.Diamond => diamondPos,
                IconTab.StarCore => starCorePos,
                IconTab.ZenPoint => zenPointPos,
                _ => inventoryPos,
            };
        
        var midLocal = scatter ? RandomPosition(Vector2.zero) : Vector2.zero;
        var seq = DOTween.Sequence();
        seq.Append(rt.DOAnchorPos(midLocal, timeBegin).SetEase(curveBegin));
        seq.Join(rt.DOSizeDelta(Vector2.one * scaleMid, timeBegin).SetEase(curveBegin));

        // Slide the holder in the instant the first item reaches center; it becomes the fly-to target.
        if (useHolder && !_holderShown)
        {
            _holderShown = true;
            seq.InsertCallback(timeBegin, ShowHolder);
        }

        seq.AppendInterval(timeDelay);

        if (useHolder)
        {
            seq.AppendCallback(() =>
            {
                var endLocal = ToLocal(parent, holderPos);
                rt.DOAnchorPos(endLocal, timeEnd).SetEase(curveEnd).SetLink(item.gameObject);
                rt.DOSizeDelta(Vector2.one * scaleEnd, timeEnd).SetEase(curveEnd).SetLink(item.gameObject);
            });
            seq.AppendInterval(timeEnd);
        }
        else
        {
            var endLocal = ToLocal(parent, endPoint);
            seq.Append(rt.DOAnchorPos(endLocal, timeEnd).SetEase(curveEnd));
            seq.Join(rt.DOSizeDelta(Vector2.one * scaleEnd, timeEnd).SetEase(curveEnd));
        }

        // Hold briefly at the end point so the landing is visible before the icon is destroyed.
        seq.AppendInterval(timeEndHold);
        seq.OnComplete(() =>
        {
            Destroy(item.gameObject);
            RewardFlowSequencer.BurstLanded(tab);
            if (!RewardFlowSequencer.IsFlying(tab)) _flyingTabs.Remove(tab);
            OnItemFinished();
        });
        seq.SetLink(item.gameObject);
    }

    // Called when one clone has finished flying and been destroyed. Once every clone under itemParent is
    // gone, the popup has nothing left to show, so it closes itself.
    private void OnItemFinished()
    {
        _activeItems--;
        if (_activeItems > 0) return;

        _activeItems = 0;
        CloseAsync().Forget();
    }

    // Closes the popup once every clone has landed. If the items flew into the holder, slide it back
    // out first and wait for that tween to finish before hiding, so it doesn't vanish mid-slide.
    private async UniTaskVoid CloseAsync()
    {
        // Fresh open should start from the left again.
        isSpawnLeft = true;

        var cb = _onChestRewardComplete;
        _onChestRewardComplete = null;

        if (_holderShown)
        {
            _holderShown = false;
            HideHolder();
            cb?.Invoke();
            await UniTask.Delay((int)(holderTweenDuration * 1000f));
        }
        else
        {
            cb?.Invoke();
        }

        gameObject.SetActive(false);
    }

    // Random point at a random direction and distance (minRadiusRandom..maxRadiusRandom) from center.
    private Vector2 RandomPosition(Vector2 center)
    {
        var dir  = new Vector2(UnityEngine.Random.Range(-1f, 1f), UnityEngine.Random.Range(-1f, 1f)).normalized;
        var dist = UnityEngine.Random.Range(minRadiusRandom, maxRadiusRandom);
        return dir * dist + center;
    }
    
    private static Vector2 ToLocal(RectTransform parent, RectTransform source)
    {
        var screen = RectTransformUtility.WorldToScreenPoint(CanvasCamera(source), source.position);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, CanvasCamera(parent), out var local);
        return local;
    }

    // The camera a RectTransform's canvas renders with, or null for a Screen Space - Overlay canvas.
    private static Camera CanvasCamera(RectTransform rt)
    {
        var canvas = rt.GetComponentInParent<Canvas>();
        return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
    }
}