using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;
using Utilities;

public class TimerController : MonoBehaviour
{
    [SerializeField] private RectTransform handle;
    [SerializeField] private TextMeshProUGUI labelTime;

    private float radius = 310f;
    private Vector2 center;
    private float lastAngle = 270f;
    public int currentMinute;

    private void OnEnable()
    {
        // Calculate center in screen space
        center = (Vector2)transform.position;

        int startMinute = 5;
        currentMinute = startMinute;
        MoveHandleToMinute(startMinute, false);

        MeditationManager.Instance.meditateTime = currentMinute;
    }

    // Called from EventTrigger Drag event on the handle
    public void OnHandleDrag(BaseEventData data)
    {
        var pointerData = data as PointerEventData;
        if (pointerData == null) return;

        Vector2 touchPos = pointerData.position;
        Vector2 dir = touchPos - center;
        float angleRad = Mathf.Atan2(dir.y, dir.x);
        float angleDegRaw = -angleRad * Mathf.Rad2Deg;
        float angleDeg = (angleDegRaw + 360f + 90f) % 360f;

        int newMinute = Mathf.RoundToInt(angleDeg / 360f * 60f);
        if (newMinute == 0) newMinute = 1;
        if (newMinute > 60) newMinute = 60;

        newMinute = ApplySnapZones(newMinute, currentMinute);

        float diff = ((angleDeg - lastAngle + 540f) % 360f) - 180f;
        bool rotatingClockwise = diff > 0;

        if (currentMinute == 1 && !rotatingClockwise && newMinute == 60)
        { /* loop from 1 to 60 — OK */ }
        else if (currentMinute == 60 && rotatingClockwise && newMinute == 1)
        { /* loop from 60 to 1 — OK */ }
        else if (newMinute == currentMinute)
            return;

        float finalAngleRad = CalculateAngleRadForMinute(newMinute);
        float x = center.x + radius * Mathf.Cos(finalAngleRad);
        float y = center.y + radius * Mathf.Sin(finalAngleRad);

        // Convert screen position to local position
        Vector2 localPos;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            transform as RectTransform, new Vector2(x, y), null, out localPos);
        handle.anchoredPosition = localPos;

        float degreesFromTop = (newMinute / 60f) * 360f;
        lastAngle = degreesFromTop;
        currentMinute = newMinute;
        if (labelTime) labelTime.text = currentMinute.ToString();
        MeditationManager.Instance.meditateTime = currentMinute;
    }

    // Called from EventTrigger EndDrag event on the handle
    public void OnHandleEndDrag(BaseEventData data)
    {
        VibrationHelper.Vibrate();
    }

    private float CalculateAngleRadForMinute(int minute)
    {
        int clampedMinute = Mathf.Clamp(minute, 1, 60);
        float degreesFromTop = (clampedMinute / 60f) * 360f;
        float standardAngleDeg = 90f - degreesFromTop;
        return standardAngleDeg * Mathf.Deg2Rad;
    }

    private void MoveHandleToMinute(int minute, bool vibrate = true)
    {
        if (vibrate) VibrationHelper.Vibrate();

        int clampedMinute = Mathf.Clamp(minute, 1, 60);
        float angleRad = CalculateAngleRadForMinute(clampedMinute);
        float x = center.x + radius * Mathf.Cos(angleRad);
        float y = center.y + radius * Mathf.Sin(angleRad);

        Vector2 localPos;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(
            transform as RectTransform, new Vector2(x, y), null, out localPos);
        handle.anchoredPosition = localPos;

        currentMinute = clampedMinute;
        float degreesFromTop = (clampedMinute / 60f) * 360f;
        lastAngle = degreesFromTop;
        if (labelTime) labelTime.text = currentMinute.ToString();
        MeditationManager.Instance.meditateTime = currentMinute;
    }

    private int ApplySnapZones(int newMinute, int current)
    {
        int[] snapValues = { 5, 15, 30, 45, 60 };
        int snapThreshold = 1;

        bool isCurrentAtSnapZone = System.Array.Exists(snapValues, v => v == current);

        if (isCurrentAtSnapZone)
        {
            int movementDistance = Mathf.Abs(newMinute - current);
            if (movementDistance < snapThreshold)
                return current;
            if (movementDistance >= snapThreshold)
                return newMinute;
        }

        foreach (int snapValue in snapValues)
        {
            if (Mathf.Abs(newMinute - snapValue) <= 0.5f)
                return snapValue;
        }

        return newMinute;
    }

    public void OnButtonClick(string customData)
    {
        if (int.TryParse(customData, out int minute) && minute >= 1 && minute <= 60)
            MoveHandleToMinute(minute);
        else
            LogManager.LogError($"Invalid minute value: {customData}. Must be a number between 1 and 60.");
    }
}
