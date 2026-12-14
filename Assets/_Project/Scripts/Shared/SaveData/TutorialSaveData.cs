using System;

namespace Spiro.Shared
{
    [Serializable]
    public class TutorialSaveData : SaveData
    {
        public override string FileName => "tutorial.sav";

        public FusionTutorialMainState fusionMainState;
        public FusionTutorialSubState  fusionSubState;
        public TutorialMainState       mainState;
        public TutorialSubState        subState;
        public WalkingTutorialState    walkingState;
        public StarCoreTutorialState   starCoreState;
        public KcalTutorialState       kcalState;
        public TutorialV2SubState      v2SubState;
        public FtueV3SubState          v3SubState;
        public FtueV4SubState          v4SubState;

        // True when a push_tutorial failed and this tutorial state is still unsynced. Persisted
        // (rather than kept only in UserService._hasPendingPush) so the retry survives the app being
        // killed — on the next launch the flag is reloaded and the push is retried after login.
        public bool hasPendingPush;
    }
}
