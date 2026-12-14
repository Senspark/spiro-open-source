using System;
using System.Reflection;
using UnityEditor;

/// <summary>
/// Unity 6 changed DragAndDrop.Drop to invoke hierarchy drop handlers with an
/// EntityId (UInt64) argument, but spine-unity still registers a legacy
/// DragAndDrop.HierarchyDropHandler (int dropTargetInstanceID, ...). The
/// resulting reflection Invoke throws "Object of type 'System.UInt64' cannot
/// be converted to type 'System.Int32'" on every Hierarchy drag-and-drop.
/// Remove spine-unity's legacy handler so normal Hierarchy reparenting works.
/// </summary>
[InitializeOnLoad]
internal static class SpineHierarchyDropHandlerFix
{
    static SpineHierarchyDropHandlerFix()
    {
        // Defer twice: spine-unity registers its handler via its own
        // delayCall during the same domain reload, so wait one extra tick.
        EditorApplication.delayCall += () => EditorApplication.delayCall += RemoveBrokenHandler;
    }

    private static void RemoveBrokenHandler()
    {
        var handlerType = Type.GetType("Spine.Unity.Editor.SpineEditorUtilities+HierarchyHandler, spine-unity-editor");
        if (handlerType == null) return;

        var method = handlerType.GetMethod(
            "HandleDragAndDrop",
            BindingFlags.NonPublic | BindingFlags.Static,
            null,
            new[] { typeof(int), typeof(HierarchyDropFlags), typeof(UnityEngine.Transform), typeof(bool) },
            null);
        if (method == null) return;

        var handler = (DragAndDrop.HierarchyDropHandler)Delegate.CreateDelegate(typeof(DragAndDrop.HierarchyDropHandler), method);
        DragAndDrop.RemoveDropHandler(handler);
    }
}
