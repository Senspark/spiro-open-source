using System.Collections.Generic;
using TMPro;
using UnityEngine;
using Spiro.Home;
using Spiro.Localization;

namespace Spiro.NewsFeed
{
    /// <summary>
    /// Component hiển thị danh sách người đã like bài viết:
    /// - Tối đa 3 avatars tròn xếp đè lên nhau (overlap)
    /// - Text định dạng: <b>[User]</b> liked hoặc <b>[User]</b> and <b>others</b> liked
    /// - Tự động tìm và gán các slot avatar / summary text nếu chưa gán trong Inspector.
    /// Khớp 100% với ảnh chụp màn hình thiết kế thực tế.
    /// </summary>
    public class NewsFeedLikeDisplay : MonoBehaviour
    {
        [Header("Avatar Slots (Tối đa 3 avatars xếp chồng)")]
        [SerializeField] private RectTransform avatarsStack;
        [SerializeField] private List<AvatarRenderer> avatarSlots = new List<AvatarRenderer>();

        [Header("Text Format")]
        [SerializeField] private TextMeshProUGUI likeSummaryText;
        private LocalizedText _likeSummaryLocalized;

        private void Awake()
        {
            AutoResolveReferences();
            if (likeSummaryText != null)
            {
                _likeSummaryLocalized = LocalizedText.GetOrAdd(likeSummaryText);
            }
        }

        private void AutoResolveReferences()
        {
            if (avatarsStack == null)
            {
                avatarsStack = transform.Find("AvatarsStack") as RectTransform;
            }

            if (likeSummaryText == null)
            {
                likeSummaryText = transform.Find("SummaryText")?.GetComponent<TextMeshProUGUI>()
                               ?? GetComponentInChildren<TextMeshProUGUI>(true);
            }

            if (avatarSlots == null || avatarSlots.Count == 0)
            {
                var stack = avatarsStack != null ? avatarsStack : (transform.Find("AvatarsStack") ?? transform);
                var renderers = stack.GetComponentsInChildren<AvatarRenderer>(true);
                if (renderers != null && renderers.Length > 0)
                {
                    avatarSlots = new List<AvatarRenderer>(renderers);
                }
            }
        }

        public void SetLikes(int likeCount, List<FeedUserDto> topLikedUsers)
        {
            if (likeSummaryText == null || avatarSlots == null || avatarSlots.Count == 0 || avatarsStack == null)
            {
                AutoResolveReferences();
            }

            // Nếu không có like thì không hiện
            if (likeCount <= 0 || topLikedUsers == null || topLikedUsers.Count == 0)
            {
                gameObject.SetActive(false);
                return;
            }

            gameObject.SetActive(true);

            // Số avatar hiển thị:
            // - likeCount == 1: hiện avatar đầu
            // - likeCount == 2: hiện 2 avatar
            // - likeCount >= 3: hiện tối đa 3 avatar
            int targetSlotCount = Mathf.Clamp(likeCount, 1, 3);
            targetSlotCount = Mathf.Min(targetSlotCount, topLikedUsers.Count);
            if (avatarSlots != null && avatarSlots.Count > 0)
            {
                targetSlotCount = Mathf.Min(targetSlotCount, avatarSlots.Count);
            }

            // 1. Cập nhật AvatarsStack container children (AvatarSlot1, AvatarSlot2, AvatarSlot3)
            var stack = avatarsStack != null ? avatarsStack : (transform.Find("AvatarsStack") as RectTransform);
            if (stack != null)
            {
                for (int i = 0; i < stack.childCount; i++)
                {
                    var child = stack.GetChild(i);
                    if (child.name.StartsWith("AvatarSlot") || child.GetComponentInChildren<AvatarRenderer>(true) != null)
                    {
                        child.gameObject.SetActive(i < targetSlotCount);
                    }
                }

                // Co giãn kích thước AvatarsStack vừa khít với số lượng avatar đang hiển thị
                float stackWidth = 77f;
                if (targetSlotCount > 0 && targetSlotCount <= stack.childCount)
                {
                    var slotRt = stack.GetChild(targetSlotCount - 1) as RectTransform;
                    if (slotRt != null)
                    {
                        float childW = slotRt.rect.width > 0 ? slotRt.rect.width : (slotRt.sizeDelta.x > 0 ? slotRt.sizeDelta.x : 32.54f);
                        stackWidth = slotRt.anchoredPosition.x + (childW * (1f - slotRt.pivot.x));
                    }
                }
                else if (targetSlotCount == 1)
                {
                    stackWidth = 32.54f;
                }
                else if (targetSlotCount == 2)
                {
                    stackWidth = 54.77f;
                }

                if (stack is RectTransform stackRt)
                {
                    stackRt.sizeDelta = new Vector2(stackWidth, stackRt.sizeDelta.y);
                }

                var le = stack.GetComponent<UnityEngine.UI.LayoutElement>();
                if (le == null) le = stack.gameObject.AddComponent<UnityEngine.UI.LayoutElement>();
                le.minWidth = stackWidth;
                le.preferredWidth = stackWidth;
                le.flexibleWidth = 0f;
            }

            // Cập nhật từng AvatarRenderer
            if (avatarSlots != null)
            {
                for (int i = 0; i < avatarSlots.Count; i++)
                {
                    bool show = i < targetSlotCount;
                    if (avatarSlots[i] != null)
                    {
                        avatarSlots[i].gameObject.SetActive(show);
                        if (avatarSlots[i].transform.parent != null && 
                            avatarSlots[i].transform.parent.name.StartsWith("AvatarSlot"))
                        {
                            avatarSlots[i].transform.parent.gameObject.SetActive(show);
                        }

                        if (show && i < topLikedUsers.Count)
                        {
                            var avatarData = UserAvatarData.ParseFromServer(topLikedUsers[i]?.avatar);
                            avatarSlots[i].SetAvatarData(avatarData);
                        }
                    }
                }
            }

            // 2. Định dạng text hiển thị (bold tên người đầu và "others", rút gọn nếu tên dài)
            string rawName = !string.IsNullOrEmpty(topLikedUsers[0]?.userName)
                ? topLikedUsers[0].userName
                : (!string.IsNullOrEmpty(topLikedUsers[0]?.guestName) ? topLikedUsers[0].guestName : "Someone");
            string firstName = Helpers.TruncateName(rawName);

            string key = likeCount == 1 ? "newsfeed_like_one" : "newsfeed_like_others";
            if (_likeSummaryLocalized == null && likeSummaryText != null)
            {
                _likeSummaryLocalized = LocalizedText.GetOrAdd(likeSummaryText);
            }

            if (_likeSummaryLocalized != null)
            {
                _likeSummaryLocalized.SetText(key, TextCaseOption.UpperFirst, firstName);
            }
            else if (likeSummaryText != null)
            {
                likeSummaryText.text = LocalizationService.Format(key, TextCaseOption.UpperFirst, firstName);
            }

            if (likeSummaryText != null)
            {
                likeSummaryText.ForceMeshUpdate();
            }

            if (transform is RectTransform myRt)
            {
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(myRt);
            }
        }
    }
}
