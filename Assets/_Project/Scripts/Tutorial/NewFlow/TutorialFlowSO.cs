using UnityEngine;
using System.Collections.Generic;

namespace Spiro.Tutorial.NewFlow
{
    [CreateAssetMenu(fileName = "TutorialFlow", menuName = "Tutorial/New Flow/Tutorial Flow")]
    public class TutorialFlowSO : ScriptableObject
    {
        public string flowId;
        public List<TutorialModuleActionSO> modules = new List<TutorialModuleActionSO>();
    }
}
