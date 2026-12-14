using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Spiro.Home;

namespace Spiro.Leaderboard
{
    public class LeaderboardItem : MonoBehaviour
    {
        [Header("Rank")]
        [SerializeField] private Image    rankIcon1;
        [SerializeField] private Image    rankIcon2;
        [SerializeField] private Image    rankIcon3; 
        [SerializeField] private TMP_Text rankText;

        [Header("Player")]
        [SerializeField] private AvatarRenderer avatarRenderer;
        [SerializeField] private TMP_Text playerName;

        [Header("Star Core")]
        [SerializeField] private TMP_Text starCoreText;

        [Header("Interaction")]
        [SerializeField] private Button rowButton;

        private RankingListInfo _data;
        private Action<RankingListInfo> _onRowClicked;

        private void Awake()
        {
            // Rows show other users' avatars — never let own-avatar edits overwrite them.
            if (avatarRenderer != null) avatarRenderer.AutoRefreshOnAvatarChanged = false;

            rowButton = EnsureRowButton(gameObject, rowButton);
            if (rowButton != null)
                rowButton.onClick.AddListener(HandleRowClicked);
        }

        private void OnDestroy()
        {
            if (rowButton != null)
                rowButton.onClick.RemoveListener(HandleRowClicked);
        }

        /// <summary>Register callback invoked when the row is tapped.</summary>
        public void SetOnRowClicked(Action<RankingListInfo> callback)
        {
            _onRowClicked = callback;
        }

        /// <summary>
        /// Resolve (or attach at runtime) a click-only <see cref="Button"/> on the row root
        /// so prefabs work without manual Inspector wiring.
        /// </summary>
        internal static Button EnsureRowButton(GameObject targetObj, Button existing)
        {
            if (existing != null) return existing;
            if (targetObj == null) return null;

            var btn = targetObj.GetComponent<Button>();
            if (btn != null) return btn;

            var graphic = targetObj.GetComponent<Graphic>();
            if (graphic == null)
            {
                var img = targetObj.AddComponent<Image>();
                img.color = Color.clear;
                img.raycastTarget = true;
            }
            else
            {
                graphic.raycastTarget = true;
            }

            btn = targetObj.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            return btn;
        }
        
        public void SetData(RankingListInfo data)
        {
            _data = data;
            if (data == null) return;
            
            SetRank(data.rank);
            SetPlayerName(data.userName);
            SetStarCore(data.starCore);
            SetAvatar(data.avatar);
        }

        private void HandleRowClicked()
        {
            if (_data == null) return;
            _onRowClicked?.Invoke(_data);
        }

        private void SetRank(int rank)
        {
            var isMedal = rank >= 1 && rank <= 3;

            rankIcon1.gameObject.SetActive(isMedal && rank == 1);
            rankIcon2.gameObject.SetActive(isMedal && rank == 2);
            rankIcon3.gameObject.SetActive(isMedal && rank == 3);

            rankText.gameObject.SetActive(!isMedal);
            rankText.text = rank <= 0 ? "-" : rank.ToString();
        }

        private void SetPlayerName(string name)
        {
            playerName.text = Helpers.TruncateName(name);
        }

        private void SetStarCore(long amount)
        {
            starCoreText.text = amount.ToString();
        }
        
        private void SetAvatar(string serverAvatar)
        {
            var avatarData = UserAvatarData.ParseFromServer(serverAvatar);
            avatarRenderer.SetAvatarData(avatarData);
        }
    }
}

