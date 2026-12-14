using UnityEngine;
using System;
using System.Collections.Generic;

namespace Spiro.Tutorial.NewFlow.Data
{
    [Serializable]
    public class QuestionFTUEOptionData
    {
        public string optionID;

        [Header("Localization")]
        [Tooltip("Localization key for the option text. If empty, falls back to optionText.")]
        public string optionKey;

        [Tooltip("Raw text (used as fallback when optionKey is empty or unresolved).")]
        public string optionText;

        [Header("Duration (Q05 only)")]
        [Tooltip("For duration options: the numeric value to substitute into the localized template (e.g. 5, 10, 15, 20). Leave 0 for non-duration options.")]
        public int durationValue;

        public Sprite icon;
        
        [Header("Điểm cộng Mode")]
        public int calmPoints;
        public int relaxPoints;
        public int focusPoints;
        public int sleepPoints;
    }

    [Serializable]
    public class QuestionFTUEQuestionData
    {
        public string questionID;

        [Header("Localization")]
        [Tooltip("Localization key for the question text. If empty, falls back to questionText.")]
        public string questionKey;

        [Tooltip("Raw text (used as fallback when questionKey is empty or unresolved).")]
        public string questionText;

        public string dataCategory;
        public bool isMultiSelect;
        public List<QuestionFTUEOptionData> options;
    }

    [CreateAssetMenu(fileName = "QuestionFTUEList", menuName = "Tutorial/New Flow/Question FTUE List")]
    public class QuestionFTUEListSO : ScriptableObject
    {
        public List<QuestionFTUEQuestionData> questions;
    }
}
