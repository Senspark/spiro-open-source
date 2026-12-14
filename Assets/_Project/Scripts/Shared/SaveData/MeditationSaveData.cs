using System;

namespace Spiro.Shared
{
    [Serializable]
    public class MeditationSaveData : SaveData
    {
        public override string FileName => "meditation.sav";

        public string sportMode = "Running";
        public ManualConfigData manualConfig = new();
        public string playMode = "0";
        // Meditate screen's play-mode button selection (PlayMode enum as int; 0 = Shuffle).
        // Distinct from `playMode` above, which is MeditationAudioService's playlist-mode string.
        public int lastPlayMode = 0;
    }
}
