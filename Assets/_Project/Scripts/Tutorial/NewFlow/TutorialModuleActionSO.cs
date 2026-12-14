using UnityEngine;
using System;

namespace Spiro.Tutorial.NewFlow
{
    public abstract class TutorialModuleActionSO : ScriptableObject
    {
        public abstract void Execute(Action onComplete);
    }
}
