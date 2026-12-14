using DG.Tweening;
using UnityEngine;

namespace Utilities
{
    public enum VibrationStrength
    {
        Light,
        Medium,
        Strong
    }
    
    public static class VibrationHelper
    {
        // Milliseconds per strength (Android)
        private static readonly long LightMs  = 20;
        private static readonly long MediumMs = 60;
        private static readonly long StrongMs = 150;

        // Amplitude per strength (Android API 26+, 1–255)
        private static readonly int LightAmp  = 80;
        private static readonly int MediumAmp = 160;
        private static readonly int StrongAmp = 255;

        public static void Vibrate(VibrationStrength strength = VibrationStrength.Medium)
        {
            if (Application.isEditor)
            {
                LogManager.Log($"[VIBRATION] calling {strength}");
                return;
            }

            switch (strength)
            {
                case VibrationStrength.Light:  VibrateInternal(LightMs,  LightAmp);  break;
                case VibrationStrength.Medium: VibrateInternal(MediumMs, MediumAmp); break;
                case VibrationStrength.Strong: VibrateInternal(StrongMs, StrongAmp); break;
            }
        }

        public static void VibrateDetail(long millisec, int amp)
        {
            if (Application.isEditor)
            {
                return;
            }

            VibrateInternal(millisec, amp);
        }

        /// <summary>
        /// Vibrate continuously for <paramref name="seconds"/>. Android fires a single one-shot of the
        /// full duration; iOS only has discrete impact haptics, so it repeats short impacts across the
        /// duration so the buzz actually lasts the requested time.
        /// </summary>
        public static void VibrateForSeconds(float seconds, VibrationStrength strength = VibrationStrength.Medium)
        {
            if (seconds <= 0f) return;

            if (Application.isEditor)
            {
                LogManager.Log($"[VIBRATION] calling {strength} for {seconds}s");  
                
                return;
            }

            int amp = strength == VibrationStrength.Light  ? LightAmp
                    : strength == VibrationStrength.Strong ? StrongAmp
                    : MediumAmp;

#if UNITY_IOS
            VibrateIOSForSeconds(seconds, amp);
#elif UNITY_ANDROID
            VibrateAndroid((long)(seconds * 1000f), amp);
#endif
        }
        
        private static void VibrateInternal(long milliseconds, int amplitude)
        {
#if UNITY_IOS
            VibrateIOS(amplitude);
#elif UNITY_ANDROID
            VibrateAndroid(milliseconds, amplitude);
#endif
        }

        // ─── iOS ────────────────────────────────────────────────────────────────
#if UNITY_IOS
        private static void VibrateIOS(int amplitude)
        {
            // UIImpactFeedbackGenerator — best haptic API on iOS 10+
            // Style: 0 = Light, 1 = Medium, 2 = Heavy
            int style = amplitude <= 80 ? 0 : amplitude <= 160 ? 1 : 2;

            #if !UNITY_EDITOR
            TriggerImpactFeedback(style);
            #endif
        }

        private static void VibrateIOSForSeconds(float seconds, int amplitude)
        {
            int style = amplitude <= 80 ? 0 : amplitude <= 160 ? 1 : 2;

            #if !UNITY_EDITOR
            // No sustained-vibration API on iOS, so repeat short impacts across the duration.
            const float interval = 0.1f;
            int count = Mathf.Max(1, Mathf.RoundToInt(seconds / interval));
            for (int i = 0; i < count; i++)
                DOVirtual.DelayedCall(i * interval, () => TriggerImpactFeedback(style));
            #endif
        }

        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern void TriggerImpactFeedback(int style);
#endif

        // ─── Android ────────────────────────────────────────────────────────────
#if UNITY_ANDROID
        private static void VibrateAndroid(long milliseconds, int amplitude)
        {
            AndroidJavaClass  unityPlayer     = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            AndroidJavaObject currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
            AndroidJavaObject vibrator        = currentActivity.Call<AndroidJavaObject>("getSystemService", "vibrator");

            if (vibrator == null || !vibrator.Call<bool>("hasVibrator")) return;

            if (GetAndroidVersion() >= 26)
            {
                // Check amplitude control support
                bool hasAmplitudeControl = vibrator.Call<bool>("hasAmplitudeControl");

                AndroidJavaClass  effectClass = new AndroidJavaClass("android.os.VibrationEffect");
                AndroidJavaObject effect;

                if (hasAmplitudeControl)
                {
                    // Full control: duration + amplitude
                    effect = effectClass.CallStatic<AndroidJavaObject>(
                        "createOneShot", milliseconds, amplitude);
                }
                else
                {
                    // Fallback: duration only, default amplitude
                    effect = effectClass.CallStatic<AndroidJavaObject>(
                        "createOneShot", milliseconds, -1); // -1 = DEFAULT_AMPLITUDE
                }

                vibrator.Call("vibrate", effect);
            }
            else
            {
                // Legacy API < 26
                vibrator.Call("vibrate", milliseconds);
            }
        }

        private static int GetAndroidVersion()
        {
            AndroidJavaClass buildVersion = new AndroidJavaClass("android.os.Build$VERSION");
            return buildVersion.GetStatic<int>("SDK_INT");
        }
#endif
    }
}