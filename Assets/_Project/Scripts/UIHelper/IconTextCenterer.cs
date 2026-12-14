using UnityEngine;
using TMPro;

/// <summary>
/// Keeps an icon + TMP label visually centered as one group inside their parent,
/// based on the width of the RENDERED glyphs (textBounds), not the label's rect.
/// Works with TMP Auto Size: the label rect keeps its fixed width (so auto size
/// still shrinks long translations correctly); only positions are moved.
///
/// SETUP:
/// 1. Add this script to the parent (e.g. ButtonAddFriend) that holds Icon and Text.
/// 2. Assign Icon and Label. The icon is placed to the LEFT of the text.
/// 3. Give the label a fixed rect width = the max space the text may use
///    (parent width - icon - spacing - padding). Auto Size shrinks the font inside it.
/// 4. Tune Spacing (gap between the icon and the first glyph).
///
/// Any anchor setup works, since positions are applied in the parent's local space.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public class IconTextCenterer : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private RectTransform icon;
    [SerializeField] private TMP_Text label;

    [Header("Layout")]
    [Tooltip("Gap in pixels between the icon's right edge and the first visible glyph.")]
    [SerializeField] private float spacing = 12f;

    private RectTransform _rect;

    private void Awake()
    {
        _rect = (RectTransform)transform;
    }

    private void OnEnable()
    {
        TMPro_EventManager.TEXT_CHANGED_EVENT.Add(OnTextChanged);
        Realign();
    }

    private void OnDisable()
    {
        TMPro_EventManager.TEXT_CHANGED_EVENT.Remove(OnTextChanged);
    }

    private void OnRectTransformDimensionsChange()
    {
        if (isActiveAndEnabled)
            Realign();
    }

    /// <summary>Force a realign, e.g. after changing the text while this object is inactive.</summary>
    [ContextMenu("Realign")]
    public void Realign()
    {
        if (label == null)
            return;

        // Regenerating the mesh fires TEXT_CHANGED_EVENT; the handler below
        // does not force another update, so this cannot recurse.
        label.ForceMeshUpdate();
        ApplyPositions();
    }

    private void OnTextChanged(Object changed)
    {
        // Mesh is already up to date when this event fires — do NOT ForceMeshUpdate here
        // (that would fire the event again and loop forever).
        if (changed == label)
            ApplyPositions();
    }

    private void ApplyPositions()
    {
        if (_rect == null || label == null)
            return;

        bool hasIcon = icon != null && icon.gameObject.activeSelf;
        bool hasText = label.textInfo != null && label.textInfo.characterCount > 0;

        float iconWidth = hasIcon ? icon.rect.width : 0f;
        float gap = hasIcon && hasText ? spacing : 0f;
        Bounds textBounds = label.textBounds;
        float textWidth = hasText ? textBounds.size.x : 0f;

        float groupWidth = iconWidth + gap + textWidth;
        float groupLeft = _rect.rect.center.x - groupWidth / 2f;

        if (hasIcon)
        {
            // rect.xMin is the icon's left edge relative to its pivot.
            SetLocalX(icon, groupLeft - icon.rect.xMin);
        }

        if (hasText)
        {
            // textBounds.min.x is the first glyph's left edge relative to the label's pivot,
            // so this works regardless of the label's alignment or margins.
            float visibleTextLeft = groupLeft + iconWidth + gap;
            SetLocalX(label.rectTransform, visibleTextLeft - textBounds.min.x);
        }
    }

    private static void SetLocalX(Transform target, float x)
    {
        Vector3 pos = target.localPosition;
        target.localPosition = new Vector3(x, pos.y, pos.z);
    }
}
