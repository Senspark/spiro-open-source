using System.Collections.Generic;
using UnityEngine;

namespace Spiro.Config
{
    [System.Serializable]
    public struct MockLandscapeConfig
    {
        public string name;
        public string creatureName;
        public Rarity rarity;
    }

    [System.Serializable]
    public struct TutorialV2PremiumSetup
    {
        public string backgroundPath;
        public Rarity rarity;
        public int pedestalId;
        public List<MockLandscapeConfig> landscapes;
        public List<FishName> fishNames;
    }

    [CreateAssetMenu(fileName = "TutorialV2Config", menuName = "Config/TutorialV2 Config")]
    public class TutorialV2Config : ScriptableObject
    {
        [Tooltip("If true, forces the selection of a specific setup by index (for testing).")]
        public bool forceIndex = false;

        public int forcedIndex = 0;

        public List<TutorialV2PremiumSetup> options;
    }
}
