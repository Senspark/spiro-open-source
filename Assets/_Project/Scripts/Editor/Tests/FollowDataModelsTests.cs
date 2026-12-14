using Newtonsoft.Json;
using NUnit.Framework;
using Spiro.Shared;

namespace Spiro.Editor.Tests
{
    /// <summary>
    /// EditMode tests for the POST /api/community/follow_data request/response models. Serialisation
    /// goes through the same Newtonsoft path ServerApiCall.GetFollowData uses.
    /// </summary>
    public class FollowDataModelsTests
    {
        [Test]
        public void Request_serialises_snake_case_fields_for_own_profile_first_page()
        {
            var request = new FollowDataRequest { MyProfile = true };

            var json = JsonConvert.SerializeObject(request);

            Assert.AreEqual(
                "{\"my_profile\":true,\"target_guest_name\":null,\"following_cursor\":null,\"follower_cursor\":null}",
                json);
        }

        [Test]
        public void Request_serialises_target_and_cursors_for_next_page()
        {
            var request = new FollowDataRequest
            {
                MyProfile = false,
                TargetGuestName = "guest_abc",
                FollowingCursor = "eyJhIjoxfQ==",
                FollowerCursor = "opaque-2",
            };

            var json = JsonConvert.SerializeObject(request);

            Assert.AreEqual(
                "{\"my_profile\":false,\"target_guest_name\":\"guest_abc\",\"following_cursor\":\"eyJhIjoxfQ==\",\"follower_cursor\":\"opaque-2\"}",
                json);
        }

        [Test]
        public void Response_deserialises_lists_totals_and_cursors()
        {
            const string json = @"{
                ""following"": [
                    { ""user_name"": ""Alice"", ""guest_name"": ""guest_a"", ""mutual_friends"": 3, ""is_following"": true, ""is_follow_me"": false }
                ],
                ""follower"": [
                    { ""user_name"": ""Bob"", ""guest_name"": ""guest_b"", ""mutual_friends"": 0, ""is_following"": false, ""is_follow_me"": true }
                ],
                ""following_total"": 12,
                ""follower_total"": 34,
                ""has_more_following"": true,
                ""has_more_follower"": false,
                ""next_following_cursor"": ""abc==/123"",
                ""next_follower_cursor"": null
            }";

            var result = JsonConvert.DeserializeObject<FollowDataResult>(json);

            Assert.AreEqual(1, result.Following.Count);
            Assert.AreEqual("Alice", result.Following[0].UserName);
            Assert.AreEqual("guest_a", result.Following[0].GuestName);
            Assert.AreEqual(3, result.Following[0].MutualFriends);
            Assert.IsTrue(result.Following[0].IsFollowing);
            Assert.IsFalse(result.Following[0].IsFollowMe);

            Assert.AreEqual(1, result.Follower.Count);
            Assert.AreEqual("guest_b", result.Follower[0].GuestName);
            Assert.IsTrue(result.Follower[0].IsFollowMe);

            Assert.AreEqual(12, result.FollowingTotal);
            Assert.AreEqual(34, result.FollowerTotal);
            Assert.IsTrue(result.HasMoreFollowing);
            Assert.IsFalse(result.HasMoreFollower);
        }

        [Test]
        public void Response_keeps_cursor_as_opaque_string_and_null_as_null()
        {
            const string json = @"{ ""next_following_cursor"": ""abc==/123"", ""next_follower_cursor"": null }";

            var result = JsonConvert.DeserializeObject<FollowDataResult>(json);

            Assert.AreEqual("abc==/123", result.NextFollowingCursor);
            Assert.IsNull(result.NextFollowerCursor);
        }

        [Test]
        public void Response_with_missing_lists_defaults_to_empty_lists()
        {
            const string json = @"{ ""following_total"": 0, ""follower_total"": 0 }";

            var result = JsonConvert.DeserializeObject<FollowDataResult>(json);

            Assert.IsNotNull(result.Following);
            Assert.IsNotNull(result.Follower);
            Assert.AreEqual(0, result.Following.Count);
            Assert.AreEqual(0, result.Follower.Count);
        }

        [Test]
        public void Profile_deserialises_all_fields_including_overview()
        {
            const string json = @"{
                ""user_name"": ""abc"",
                ""guest_name"": ""guest_abvvcvd"",
                ""following"": 4,
                ""follower"": 3,
                ""mutual_friends"": 10,
                ""is_following"": false,
                ""is_follow_me"": true,
                ""avatar"": ""1-2-0-3-4-0-FF0000-FFE0BD-000000-6B4423-00FF00-0000FF-FFFFFF-2E86C1-5"",
                ""session"": 12,
                ""overview"": { ""streak"": 7, ""zen_point"": 120, ""star_core"": 45, ""total_playtime"": 93 }
            }";

            var result = JsonConvert.DeserializeObject<UserProfileResult>(json);

            Assert.AreEqual("abc", result.UserName);
            Assert.AreEqual("guest_abvvcvd", result.GuestName);
            Assert.AreEqual(4, result.Following);
            Assert.AreEqual(3, result.Follower);
            Assert.AreEqual(10, result.MutualFriends);
            Assert.IsFalse(result.IsFollowing);
            Assert.IsTrue(result.IsFollowMe);
            Assert.AreEqual("1-2-0-3-4-0-FF0000-FFE0BD-000000-6B4423-00FF00-0000FF-FFFFFF-2E86C1-5", result.Avatar);
            Assert.AreEqual(12, result.Session);
            Assert.IsNotNull(result.Overview);
            Assert.AreEqual(7, result.Overview.Streak);
            Assert.AreEqual(120, result.Overview.ZenPoint);
            Assert.AreEqual(45, result.Overview.StarCore);
            Assert.AreEqual(93, result.Overview.TotalPlaytime);
        }

        [Test]
        public void Profile_without_overview_leaves_overview_null()
        {
            const string json = @"{ ""user_name"": ""Alice"", ""guest_name"": ""guest_a"" }";

            var result = JsonConvert.DeserializeObject<UserProfileResult>(json);

            Assert.IsNull(result.Overview);
        }

        [Test]
        public void Profile_deserialises_have_benefit()
        {
            const string json = @"{ ""user_name"": ""Alice"", ""guest_name"": ""guest_a"", ""have_benefit"": true }";

            var result = JsonConvert.DeserializeObject<UserProfileResult>(json);

            Assert.IsTrue(result.HaveBenefit);
        }

        [Test]
        public void Profile_without_have_benefit_defaults_to_false()
        {
            const string json = @"{ ""user_name"": ""Alice"", ""guest_name"": ""guest_a"" }";

            var result = JsonConvert.DeserializeObject<UserProfileResult>(json);

            Assert.IsFalse(result.HaveBenefit);
        }
    }
}
