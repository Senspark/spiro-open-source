using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Home;
using Spiro.Localization;
using Spiro.Shared;
using Utilities;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Displays a single comment item inside PopupComment:
    /// modular avatar (AvatarRenderer / AvatarCircle) or fallback image, author username (bold),
    /// relative timestamp ("now", "5m", "2h", "5d", etc.), and content.
    /// Supports automatic component binding if unassigned in inspector.
    /// </summary>
    public class CommentItemCell : MonoBehaviour
    {
        [Header("UI Elements")]
        [SerializeField] private AvatarRenderer avatarRenderer;
        [SerializeField] private Image avatarImage;
        [SerializeField] private Button avatarButton;
        [SerializeField] private TMP_Text usernameText;
        [SerializeField] private Button usernameButton;
        [SerializeField] private TMP_Text timeText;
        [SerializeField] private TMP_Text contentText;

        private LocalizedText _usernameLocalized;
        private LocalizedText _timeLocalized;
        private LocalizedText _contentLocalized;

        public CommentDto Data { get; private set; }

        private void Awake()
        {
            AutoResolveReferences();

            if (usernameText != null) _usernameLocalized = LocalizedText.GetOrAdd(usernameText);
            if (timeText != null) _timeLocalized = LocalizedText.GetOrAdd(timeText);
            if (contentText != null) _contentLocalized = LocalizedText.GetOrAdd(contentText);

            if (avatarButton != null)
                avatarButton.onClick.AddListener(OnProfileClicked);

            if (usernameButton != null)
                usernameButton.onClick.AddListener(OnProfileClicked);
        }

        private void AutoResolveReferences()
        {
            var rt = GetComponent<RectTransform>();
            if (rt != null)
            {
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
            }

            var hlg = GetComponent<HorizontalLayoutGroup>();
            if (hlg != null)
            {
                hlg.childAlignment = TextAnchor.UpperLeft;
                hlg.childControlWidth = false;
                hlg.childControlHeight = false;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = false;
                hlg.padding = new RectOffset(20, 20, 15, 15);
                hlg.spacing = 20f;
            }

            var textCol = transform.Find("TextCol");
            if (textCol is RectTransform textColRt)
            {
                textColRt.anchorMin = new Vector2(0f, 1f);
                textColRt.anchorMax = new Vector2(0f, 1f);
                textColRt.pivot = new Vector2(0f, 1f);
            }

            if (avatarRenderer == null)
                avatarRenderer = GetComponentInChildren<AvatarRenderer>(true);

            var avTrans = transform.Find("Avatar") ?? transform.Find("AvatarSlot") ?? (avatarRenderer != null ? avatarRenderer.transform : null);
            if (avatarImage == null && avTrans != null)
            {
                avatarImage = avTrans.GetComponent<Image>();
                if (avTrans is RectTransform avRt)
                {
                    avRt.anchorMin = new Vector2(0f, 1f);
                    avRt.anchorMax = new Vector2(0f, 1f);
                    avRt.pivot = new Vector2(0.5f, 1f);
                }
            }

            if (avatarButton == null && avTrans != null)
            {
                avatarButton = avTrans.GetComponent<Button>();
                if (avatarButton == null)
                {
                    var img = avTrans.GetComponent<Image>();
                    if (img == null)
                    {
                        img = avTrans.gameObject.AddComponent<Image>();
                    }
                    img.color = Color.clear;
                    img.raycastTarget = true;
                    avatarButton = avTrans.gameObject.AddComponent<Button>();
                    avatarButton.transition = Selectable.Transition.None;
                }
            }

            if (avatarRenderer != null)
            {
                // Vô hiệu hóa raycast trên các layer con của AvatarRenderer để raycast rơi trúng avatarButton
                foreach (var g in avatarRenderer.GetComponentsInChildren<Graphic>(true))
                {
                    if (avatarButton != null && g.gameObject == avatarButton.gameObject) continue;
                    g.raycastTarget = false;
                }
            }

            if (usernameText == null)
            {
                var t = transform.Find("TextCol/HeaderRow/Username") ?? transform.Find("TextCol/Username") ?? transform.Find("Username");
                usernameText = t != null ? t.GetComponent<TMP_Text>() : null;
            }
            if (usernameText != null)
            {
                if (usernameButton == null)
                {
                    usernameButton = usernameText.GetComponent<Button>();
                    if (usernameButton == null)
                    {
                        usernameButton = usernameText.gameObject.AddComponent<Button>();
                        usernameButton.transition = Selectable.Transition.None;
                    }
                }
                usernameText.raycastTarget = true;
            }

            if (timeText == null)
            {
                var t = transform.Find("TextCol/HeaderRow/Time") ?? transform.Find("TextCol/Time") ?? transform.Find("Time");
                timeText = t != null ? t.GetComponent<TMP_Text>() : null;
            }
            if (timeText != null) timeText.raycastTarget = false;

            if (contentText == null)
            {
                var t = transform.Find("TextCol/Content") ?? transform.Find("Content");
                contentText = t != null ? t.GetComponent<TMP_Text>() : null;
            }
            if (contentText != null) contentText.raycastTarget = false;

            if (avatarImage != null && (avatarButton == null || avatarImage.gameObject != avatarButton.gameObject))
            {
                avatarImage.raycastTarget = false;
            }
        }

        public void SetData(CommentDto comment)
        {
            Data = comment;
            if (comment == null) return;

            // Username (rút gọn nếu tên dài giống tác giả bài viết)
            if (usernameText != null)
            {
                string name = !string.IsNullOrEmpty(comment.author?.userName)
                    ? comment.author.userName
                    : (!string.IsNullOrEmpty(comment.author?.guestName)
                        ? comment.author.guestName
                        : (!string.IsNullOrEmpty(comment.author?.id) ? comment.author.id : (LocalizationService.Resolve("player", TextCaseOption.UpperFirst) ?? "Player")));
                string userStr = $"<b>{Helpers.TruncateName(name)}</b>";
                if (_usernameLocalized == null) _usernameLocalized = LocalizedText.GetOrAdd(usernameText);
                if (_usernameLocalized != null)
                {
                    _usernameLocalized.SetText(userStr);
                }
                else
                {
                    usernameText.text = userStr;
                }
            }

            // Timestamp relative string
            if (timeText != null)
            {
                string timeStr = comment.RelativeTimeString ?? string.Empty;
                if (_timeLocalized == null) _timeLocalized = LocalizedText.GetOrAdd(timeText);
                if (_timeLocalized != null)
                {
                    _timeLocalized.SetText(timeStr);
                }
                else
                {
                    timeText.text = timeStr;
                }
            }

            // Content
            if (contentText != null)
            {
                string contentStr = comment.content ?? string.Empty;
                if (_contentLocalized == null) _contentLocalized = LocalizedText.GetOrAdd(contentText);
                if (_contentLocalized != null)
                {
                    _contentLocalized.SetText(contentStr);
                }
                else
                {
                    contentText.text = contentStr;
                }
            }

            if (usernameText != null) usernameText.ForceMeshUpdate();
            if (contentText != null) contentText.ForceMeshUpdate();
            if (transform is RectTransform myRt)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(myRt);
            }

            // Modular avatar support (AvatarRenderer / AvatarCircle)
            if (avatarRenderer != null)
            {
                var avatarData = UserAvatarData.ParseFromServer(comment?.author?.avatar);
                avatarRenderer.SetAvatarData(avatarData);
            }
            else if (avatarImage != null)
            {
                avatarImage.color = Color.white;
            }
        }

        private void OnProfileClicked()
        {
            if (Data == null || Data.author == null) return;
            string guestName = !string.IsNullOrEmpty(Data.author.guestName)
                ? Data.author.guestName
                : Data.author.id;
            if (string.IsNullOrWhiteSpace(guestName)) return;

            VibrationHelper.Vibrate();
            PopupComment.Instance?.Hide();
            if (GameNavigationService.Instance != null)
            {
                GameNavigationService.Instance.GoToUserProfile(guestName);
            }
            else
            {
                LogManager.LogWarning("[CommentItemCell] OnProfileClicked – GameNavigationService.Instance is null.");
            }
        }
    }
}
