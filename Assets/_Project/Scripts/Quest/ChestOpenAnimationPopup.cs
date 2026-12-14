using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Spine;
using Spine.Unity;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Utilities;
using Spiro.Shop;
using Spiro.Shared;
using Spiro.Shared.UI;

namespace Spiro.Quest
{
    /// <summary>
    /// Popup / Overlay hiển thị animation mở rương Spine (ICON_All_CHEST).
    /// Chuỗi animation:
    ///   1. 02-Enter (1.0s): Rương rơi xuống và nảy đàn hồi (bounce).
    ///   2. 04-Open (2.0s): Rương rung và bật nắp nổ ánh sáng (vibrate on 'HIT' event @0.833s).
    ///   3. 05-Idle_Open: Rương mở tỏa sáng lấp lánh (looping).
    /// Tapping skip:
    ///   - Nếu tap trong lúc Enter: tua thẳng sang 04-Open.
    ///   - Nếu tap trong lúc Open / Idle_Open: nếu có phần thưởng thì hiện phần thưởng ngay tại rương; nếu không thì đóng rương.
    /// Hỗ trợ 3 skins:
    ///   - 01-CHEST_Fish_And_Landscape
    ///   - 02-CHEST_Fish_TANK
    ///   - 03-CHEST_Diamond
    /// Có thể dùng trong QuestScene (nhận rương daily/monthly) và tái sử dụng cho Daily / Shop.
    /// </summary>
    public class ChestOpenAnimationPopup : MonoBehaviour
    {
        [Header("Spine Graphic")]
        [SerializeField] private SkeletonGraphic skeletonGraphic;
        [SerializeField] private SkeletonDataAsset defaultSkeletonData;

        [Header("Controls")]
        [SerializeField] private Button skipButton;
        [SerializeField] private CanvasGroup canvasGroup;
        [SerializeField] private TMP_Text hintText;

        [Header("Animation Settings")]
        [SerializeField] private string enterAnimationName = "02-Enter";
        [SerializeField] private string openAnimationName = "04-Open";
        [SerializeField] private string idleOpenAnimationName = "05-Idle_Open";
        [SerializeField] private float autoCloseDelayAfterOpen = 0.5f;
        [SerializeField] private float chestScale = 0.5f;
        [SerializeField] private Vector2 rewardItemOffset = new Vector2(0f, 450f);

        private enum ChestPhase
        {
            None,
            Entering,
            Opening,
            Opened
        }

        private Action _onCompleted;
        private Coroutine _autoCloseCoroutine;
        private ChestPhase _phase = ChestPhase.None;
        private bool _isClosing;

        private List<ShopItemResult> _rewardResults;
        private string _rewardSource;
        private RectTransform _diamondTarget;
        private bool _hasTriggeredRewards;
        private GameObject _overlayTokenClone;
        private TokenDisplay _sourceTokenDisplay;
        private bool _isDismissing;
        private Tween _dismissFallbackTween;

        public const string SkinFishAndLandscape = "01-CHEST_Fish_And_Landscape";
        public const string SkinFishTank = "02-CHEST_Fish_TANK";
        public const string SkinDiamond = "03-CHEST_Diamond";

        private void Awake()
        {
            if (skipButton != null)
                skipButton.onClick.AddListener(OnSkipClicked);

            if (skeletonGraphic == null)
                skeletonGraphic = GetComponentInChildren<SkeletonGraphic>(true);

            if (canvasGroup == null)
                canvasGroup = GetComponent<CanvasGroup>();

            ApplyChestScale();
        }

        private void OnEnable()
        {
            transform.SetAsLastSibling();
            ApplyChestScale();
        }

        private void OnDisable()
        {
            _isDismissing = false;
            _dismissFallbackTween?.Kill();
            HideOverlayToken();
            _hasTriggeredRewards = false;
            _rewardResults = null;
            _rewardSource = null;
            _diamondTarget = null;
            _isClosing = false;
            _phase = ChestPhase.None;
            if (_autoCloseCoroutine != null)
            {
                StopCoroutine(_autoCloseCoroutine);
                _autoCloseCoroutine = null;
            }
        }

        private void ApplyChestScale()
        {
            if (skeletonGraphic == null)
                skeletonGraphic = GetComponentInChildren<SkeletonGraphic>(true);

            if (skeletonGraphic != null && chestScale > 0f)
            {
                skeletonGraphic.transform.localScale = new Vector3(chestScale, chestScale, 1f);
            }
        }

        private void OnDestroy()
        {
            HideOverlayToken();
            if (skipButton != null)
                skipButton.onClick.RemoveListener(OnSkipClicked);
        }

        /// <summary>
        /// Chạy animation mở rương có kèm kết quả phần thưởng (overload không có diamondTarget).
        /// </summary>
        public void PlayWithRewards(string skinName, List<ShopItemResult> results, string source, Action onCompleted)
        {
            PlayWithRewards(skinName, results, source, null, onCompleted);
        }

        /// <summary>
        /// Chạy animation mở rương có kèm kết quả phần thưởng.
        /// Khi rương nổ nắp mở (event HIT @0.833s), các item phần thưởng sẽ xuất hiện ngay tại rương và tự động bay vào holder / diamond target.
        /// </summary>
        public void PlayWithRewards(string skinName, List<ShopItemResult> results, string source, RectTransform diamondTarget = null, Action onCompleted = null)
        {
            _rewardResults = results;
            _rewardSource = source;
            _diamondTarget = diamondTarget;
            _hasTriggeredRewards = false;

            Play(skinName, onCompleted, diamondTarget);
        }

        /// <summary>
        /// Chạy animation mở rương với skin chỉ định và gọi callback sau khi mở xong.
        /// </summary>
        public void Play(string skinName, Action onCompleted = null, RectTransform diamondTarget = null)
        {
            if (diamondTarget != null)
                _diamondTarget = diamondTarget;

            _onCompleted = onCompleted;
            _isClosing = false;
            _isDismissing = false;
            _dismissFallbackTween?.Kill();
            _phase = ChestPhase.Entering;

            transform.SetAsLastSibling();

            if (_autoCloseCoroutine != null)
            {
                StopCoroutine(_autoCloseCoroutine);
                _autoCloseCoroutine = null;
            }

            if (skeletonGraphic != null)
                skeletonGraphic.transform.DOKill();
            if (canvasGroup != null)
                canvasGroup.DOKill();

            gameObject.SetActive(true);
            ApplyChestScale();
            ShowOverlayToken(_diamondTarget);

            if (canvasGroup != null)
            {
                canvasGroup.alpha = 1f;
                canvasGroup.blocksRaycasts = true;
            }

            if (string.IsNullOrEmpty(skinName))
                skinName = SkinDiamond;

            if (skeletonGraphic != null)
            {
                if (chestScale > 0f)
                    skeletonGraphic.transform.localScale = new Vector3(chestScale, chestScale, 1f);

                if (skeletonGraphic.skeletonDataAsset == null && defaultSkeletonData != null)
                    skeletonGraphic.skeletonDataAsset = defaultSkeletonData;

                skeletonGraphic.initialSkinName = skinName;
                skeletonGraphic.startingAnimation = enterAnimationName;
                skeletonGraphic.startingLoop = false;

                skeletonGraphic.Initialize(true);

                if (skeletonGraphic.Skeleton != null)
                {
                    skeletonGraphic.Skeleton.SetSkin(skinName);
                    skeletonGraphic.Skeleton.SetSlotsToSetupPose();
                }

                if (skeletonGraphic.AnimationState != null)
                {
                    skeletonGraphic.AnimationState.ClearTracks();

                    // Phase 1: 02-Enter (rương rơi xuống màn hình, 1.0s)
                    var enterTrack = skeletonGraphic.AnimationState.SetAnimation(0, enterAnimationName, false);

                    // Phase 2: 04-Open (rương rung & bật nắp, 2.0s)
                    var openTrack = skeletonGraphic.AnimationState.AddAnimation(0, openAnimationName, false, 0f);

                    // Phase 3: 05-Idle_Open (rương mở tỏa sáng lấp lánh)
                    skeletonGraphic.AnimationState.AddAnimation(0, idleOpenAnimationName, true, 0f);

                    enterTrack.Complete += (t) =>
                    {
                        _phase = ChestPhase.Opening;
                    };

                    openTrack.Start += (t) =>
                    {
                        _phase = ChestPhase.Opening;
                    };

                    openTrack.Event += OnSpineEvent;
                    openTrack.Complete += OnOpenAnimationComplete;
                }
            }

            VibrationHelper.Vibrate();
        }

        /// <summary>
        /// Xác định skin phù hợp dựa vào chuỗi rewardStr hoặc danh sách item kết quả.
        /// </summary>
        public static string ResolveSkin(string rewardStr, List<ShopItemResult> results = null)
        {
            if (results != null)
            {
                foreach (var r in results)
                {
                    if (r.type == ShopItemType.FishTank)
                        return SkinFishTank;
                    if (r.type == ShopItemType.Landscape || r.type == ShopItemType.Fish)
                        return SkinFishAndLandscape;
                }
            }

            if (!string.IsNullOrEmpty(rewardStr))
            {
                if (rewardStr.IndexOf("FishTank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rewardStr.IndexOf("Fish_Tank", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rewardStr.IndexOf("Tank", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return SkinFishTank;
                }

                if (rewardStr.IndexOf("Landscape", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    rewardStr.IndexOf("Fish", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return SkinFishAndLandscape;
                }
            }

            return SkinDiamond;
        }

        private void OnSpineEvent(TrackEntry trackEntry, Spine.Event e)
        {
            // Event 'HIT' nổ khi nắp rương bật mở ở thời điểm ~0.833s
            if (e != null && string.Equals(e.Data?.Name, "HIT", StringComparison.OrdinalIgnoreCase))
            {
                VibrationHelper.Vibrate();
                if (_rewardResults != null && _rewardResults.Count > 0)
                {
                    TriggerRewardAnimation();
                }
            }
        }

        private void OnOpenAnimationComplete(TrackEntry trackEntry)
        {
            if (_isClosing) return;
            _phase = ChestPhase.Opened;

            if (_rewardResults != null && _rewardResults.Count > 0)
            {
                // Fallback nếu event HIT không trigger
                TriggerRewardAnimation();
                // Giữ rương ở trạng thái 05-Idle_Open, không tự động đóng
                return;
            }

            // Nếu không có phần thưởng đi kèm (chế độ preview/old), đợi autoCloseDelayAfterOpen rồi đóng
            if (gameObject.activeInHierarchy)
            {
                _autoCloseCoroutine = StartCoroutine(AutoCloseRoutine());
            }
            else
            {
                FinishAndClose();
            }
        }

        private void TriggerRewardAnimation()
        {
            if (_hasTriggeredRewards) return;
            _hasTriggeredRewards = true;

            if (_rewardResults == null || _rewardResults.Count == 0) return;

            PopupManager.Instance?.ShowChestItemAnimation(
                _rewardResults,
                _rewardSource,
                chestAnchor: skeletonGraphic != null ? skeletonGraphic.rectTransform : (RectTransform)transform,
                customOffset: rewardItemOffset,
                diamondTarget: _diamondTarget,
                onComplete: () =>
                {
                    PlayCloseAndDismiss();
                });
        }

        private void PlayCloseAndDismiss()
        {
            if (_isClosing) return;
            _isClosing = true;
            _phase = ChestPhase.None;

            if (_autoCloseCoroutine != null)
            {
                StopCoroutine(_autoCloseCoroutine);
                _autoCloseCoroutine = null;
            }

            _dismissFallbackTween?.Kill();

            if (skeletonGraphic != null && skeletonGraphic.AnimationState != null)
            {
                skeletonGraphic.AnimationState.ClearTracks();
                var closeTrack = skeletonGraphic.AnimationState.SetAnimation(0, openAnimationName, false);
                closeTrack.Reverse = true;
                closeTrack.TimeScale = 2.0f; // Đóng nắp dứt khoát trong ~0.5s

                closeTrack.Complete += (t) =>
                {
                    _dismissFallbackTween?.Kill();
                    AnimateDismiss();
                };

                // Fallback nếu event complete của track Reverse không bắn
                _dismissFallbackTween = DOVirtual.DelayedCall(1.2f, () =>
                {
                    if (gameObject.activeInHierarchy)
                        AnimateDismiss();
                }).SetLink(gameObject);
            }
            else
            {
                AnimateDismiss();
            }
        }

        private void AnimateDismiss()
        {
            if (_isDismissing) return;
            _isDismissing = true;
            _dismissFallbackTween?.Kill();

            if (!gameObject.activeInHierarchy)
            {
                FinishAndClose();
                return;
            }

            var seq = DOTween.Sequence();
            if (skeletonGraphic != null)
            {
                seq.Join(skeletonGraphic.transform.DOScale(0f, 0.25f).SetEase(Ease.InBack));
            }
            if (canvasGroup != null)
            {
                seq.Join(canvasGroup.DOFade(0f, 0.25f));
            }
            seq.OnComplete(FinishAndClose);
            seq.SetLink(gameObject);
        }

        private IEnumerator AutoCloseRoutine()
        {
            yield return new WaitForSeconds(autoCloseDelayAfterOpen);
            PlayCloseAndDismiss();
        }

        private void OnSkipClicked()
        {
            if (_isClosing) return;

            // Nếu đang ở giai đoạn Enter (đang rơi xuống): click màn hình để nhảy sang Open ngay
            if (_phase == ChestPhase.Entering)
            {
                _phase = ChestPhase.Opening;
                if (skeletonGraphic != null && skeletonGraphic.AnimationState != null)
                {
                    skeletonGraphic.AnimationState.ClearTracks();
                    var openTrack = skeletonGraphic.AnimationState.SetAnimation(0, openAnimationName, false);
                    skeletonGraphic.AnimationState.AddAnimation(0, idleOpenAnimationName, true, 0f);

                    openTrack.Event += OnSpineEvent;
                    openTrack.Complete += OnOpenAnimationComplete;
                }

                VibrationHelper.Vibrate();
                return;
            }

            // Nếu đang Open và có phần thưởng: skip thẳng tới Idle_Open và hiện item ngay tại rương
            if (_phase == ChestPhase.Opening && _rewardResults != null && _rewardResults.Count > 0)
            {
                _phase = ChestPhase.Opened;
                if (skeletonGraphic != null && skeletonGraphic.AnimationState != null)
                {
                    skeletonGraphic.AnimationState.ClearTracks();
                    skeletonGraphic.AnimationState.SetAnimation(0, idleOpenAnimationName, true);
                }
                TriggerRewardAnimation();
                VibrationHelper.Vibrate();
                return;
            }

            // Nếu không có phần thưởng, click để đóng ngay
            VibrationHelper.Vibrate();
            PlayCloseAndDismiss();
        }

        private void FinishAndClose()
        {
            _isDismissing = false;
            _dismissFallbackTween?.Kill();
            HideOverlayToken();
            _isClosing = true;
            _phase = ChestPhase.None;

            if (_autoCloseCoroutine != null)
            {
                StopCoroutine(_autoCloseCoroutine);
                _autoCloseCoroutine = null;
            }

            gameObject.SetActive(false);

            ApplyChestScale();
            if (canvasGroup != null)
                canvasGroup.alpha = 1f;

            var cb = _onCompleted;
            _onCompleted = null;
            _rewardResults = null;
            cb?.Invoke();
        }

        private void ShowOverlayToken(RectTransform target)
        {
            HideOverlayToken();

            if (target == null)
            {
                var activeToken = FindFirstObjectByType<TokenDisplay>();
                if (activeToken != null)
                    target = activeToken.GetComponent<RectTransform>();
            }

            if (target == null) return;

            var sourceToken = target.GetComponent<TokenDisplay>() ?? target.GetComponentInParent<TokenDisplay>();
            if (sourceToken == null) return;

            _sourceTokenDisplay = sourceToken;

            // Instantiate a visual clone of the scene's TokenDisplay as a child of this popup
            _overlayTokenClone = Instantiate(sourceToken.gameObject, transform, false);
            _overlayTokenClone.name = "OverlayTokenClone";

            var cloneRect = _overlayTokenClone.GetComponent<RectTransform>();
            var parentRect = (RectTransform)transform;

            var srcCanvas = sourceToken.GetComponentInParent<Canvas>();
            Camera srcCam = (srcCanvas != null && srcCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? srcCanvas.worldCamera : null;
            Vector2 screenPos = RectTransformUtility.WorldToScreenPoint(srcCam, sourceToken.transform.position);

            var popupCanvas = GetComponentInParent<Canvas>();
            Camera popupCam = (popupCanvas != null && popupCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? popupCanvas.worldCamera : null;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRect, screenPos, popupCam, out Vector2 localPoint);

            // Round to exact integer pixel coordinates to avoid sub-pixel misalignment with sourceToken
            localPoint.x = Mathf.Round(localPoint.x);
            localPoint.y = Mathf.Round(localPoint.y);

            cloneRect.anchorMin = new Vector2(0.5f, 0.5f);
            cloneRect.anchorMax = new Vector2(0.5f, 0.5f);
            cloneRect.pivot = new Vector2(0.5f, 0.5f);
            cloneRect.anchoredPosition = localPoint;
            cloneRect.sizeDelta = ((RectTransform)sourceToken.transform).sizeDelta;
            cloneRect.localScale = sourceToken.transform.localScale;

            // CRITICAL: ignoreParentGroups ensures this clone stays at 100% opacity when the popup CanvasGroup fades out.
            // That way, the dark background fades away beneath it without darkening the token,
            // and the token transitions seamlessly to sourceToken with ZERO flicker or flash!
            var cg = _overlayTokenClone.GetComponent<CanvasGroup>();
            if (cg == null) cg = _overlayTokenClone.AddComponent<CanvasGroup>();
            cg.ignoreParentGroups = true;
            cg.alpha = 1f;

            // Disable buttons and raycast targets so clicks pass through to skipButton
            var buttons = _overlayTokenClone.GetComponentsInChildren<Button>(true);
            foreach (var b in buttons) b.enabled = false;
            var graphics = _overlayTokenClone.GetComponentsInChildren<Graphic>(true);
            foreach (var g in graphics) g.raycastTarget = false;

            _overlayTokenClone.transform.SetAsLastSibling();
            _overlayTokenClone.SetActive(true);
        }

        private void HideOverlayToken()
        {
            if (_sourceTokenDisplay != null)
            {
                if (_sourceTokenDisplay.AmountLabel != null)
                {
                    _sourceTokenDisplay.AmountLabel.DOKill();
                    _sourceTokenDisplay.AmountLabel.SetNumberInstant(BalancesManager.Instance.Get(_sourceTokenDisplay.TokenType));
                }
                _sourceTokenDisplay = null;
            }

            if (_overlayTokenClone != null)
            {
                _overlayTokenClone.SetActive(false);
                Destroy(_overlayTokenClone);
                _overlayTokenClone = null;
            }
        }
    }
}
