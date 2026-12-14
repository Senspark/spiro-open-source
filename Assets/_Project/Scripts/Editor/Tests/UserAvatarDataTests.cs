using NUnit.Framework;
using Spiro.Home;

namespace Spiro.Editor.Tests
{
    /// <summary>
    /// EditMode tests for UserAvatarData.ParseFromServer — the parser shared by PullAvatar,
    /// leaderboard, and the community avatar fields (friend_profile / find_friend / follow_data).
    /// </summary>
    public class UserAvatarDataTests
    {
        private const string SampleAvatar =
            "1-2-0-3-4-0-FF0000-FFE0BD-000000-6B4423-00FF00-0000FF-FFFFFF-2E86C1-5";

        [Test]
        public void Parse_maps_every_segment_in_order()
        {
            var data = UserAvatarData.ParseFromServer(SampleAvatar);

            Assert.AreEqual(1, data.body);
            Assert.AreEqual(2, data.glasses);
            Assert.AreEqual(0, data.beard);
            Assert.AreEqual(3, data.emotion);
            Assert.AreEqual(4, data.hair);
            Assert.AreEqual(0, data.hat);
            Assert.AreEqual("#FF0000", data.clothesColor);
            Assert.AreEqual("#FFE0BD", data.skinColor);
            Assert.AreEqual("#000000", data.beardColor);
            Assert.AreEqual("#6B4423", data.hairColor);
            Assert.AreEqual("#00FF00", data.hatColor);
            Assert.AreEqual("#0000FF", data.glassesColor);
            Assert.AreEqual("#FFFFFF", data.backgroundColor);
            Assert.AreEqual("#2E86C1", data.eyeColor);
            Assert.AreEqual(5, data.background);
        }

        [Test]
        public void Parse_keeps_colors_that_already_have_hash()
        {
            var data = UserAvatarData.ParseFromServer(
                "0-0-0-0-0-0-#8B6BC4-#F6E5D7-#1C1C1C-#1C1C1C-#8B6BC4-#8B6BC7-#F2F2F2-#4A4A4A-0");

            Assert.AreEqual("#8B6BC4", data.clothesColor);
            Assert.AreEqual("#4A4A4A", data.eyeColor);
        }

        [TestCase(null)]
        [TestCase("")]
        public void Parse_null_or_empty_returns_default_avatar(string serverAvatar)
        {
            var data = UserAvatarData.ParseFromServer(serverAvatar);

            Assert.AreEqual(UserAvatarData.Default(), data);
        }

        [Test]
        public void Parse_missing_color_segments_fall_back_to_defaults()
        {
            var data = UserAvatarData.ParseFromServer("1-2-0-3-4-0");

            Assert.AreEqual(1, data.body);
            Assert.AreEqual(UserAvatarData.AvatarConstants.DEFAULT_CLOTHES_COLOR, data.clothesColor);
            Assert.AreEqual(UserAvatarData.AvatarConstants.DEFAULT_EYE_COLOR, data.eyeColor);
            Assert.AreEqual(0, data.background);
        }
    }
}
