using UnityEngine;
using UnityEngine.UI;

namespace Assets.Unity.Script.Shared
{
    [RequireComponent(typeof(Image))]
    public class SpinnerEffect : MonoBehaviour
    {
        public enum ColorMode
        {
            Rainbow,
            Palette
        }

        [Header("Rotation")]
        public bool Rotation = true;
        [Range(-10, 10), Tooltip("Value in Hz (revolutions per second).")]
        public float RotationSpeed = 1;
        public AnimationCurve RotationAnimationCurve = AnimationCurve.Linear(0, 0, 1, 1);

        [Header("Color")]
        public ColorMode Mode = ColorMode.Palette;
        [Range(-10, 10), Tooltip("Value in Hz (revolutions per second).")]
        public float ColorSpeed = 0.5f;
        [Range(0, 1)]
        public float RainbowSaturation = 1f;
        public AnimationCurve ColorAnimationCurve = AnimationCurve.Linear(0, 0, 1, 1);

        [Tooltip("Colors used when Mode is Palette. The spinner smoothly transitions between them in order, looping back to the first.")]
        public Color[] PaletteColors = new Color[]
        {
            Color.blue,
            Color.green,
            new Color(0.5f, 0f, 0.5f) // purple
        };

        [Header("Options")]
        public bool RandomPeriod = true;

        private Image _image;
        private float _period;

        public void Start()
        {
            _image = GetComponent<Image>();
            _period = RandomPeriod ? Random.Range(0f, 1f) : 0;
        }

        public void Update()
        {
            if (Rotation)
            {
                transform.localEulerAngles = new Vector3(0, 0, -360 * RotationAnimationCurve.Evaluate((RotationSpeed * Time.time + _period) % 1));
            }

            float t = ColorAnimationCurve.Evaluate((ColorSpeed * Time.time + _period) % 1);

            if (Mode == ColorMode.Rainbow)
            {
                _image.color = Color.HSVToRGB(t, RainbowSaturation, 1);
            }
            else if (PaletteColors != null && PaletteColors.Length > 0)
            {
                _image.color = EvaluatePalette(t);
            }
        }

        private Color EvaluatePalette(float t)
        {
            int count = PaletteColors.Length;
            if (count == 1)
            {
                return PaletteColors[0];
            }

            float segment = t * count;
            int index = Mathf.FloorToInt(segment) % count;
            int nextIndex = (index + 1) % count;
            float frac = segment - Mathf.Floor(segment);

            return Color.Lerp(PaletteColors[index], PaletteColors[nextIndex], frac);
        }
    }
}
