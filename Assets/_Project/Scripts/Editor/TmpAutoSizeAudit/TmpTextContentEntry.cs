#if UNITY_EDITOR
using System;

[Serializable]
public class TmpTextContentEntry
{
    public string assetPath;
    public TmpAssetSourceType sourceType;
    public string hierarchyPath;
    public string objectName;
    public string componentType;
    public string text;
    public bool isNestedPrefabInstance;
    public string notes;
}
#endif
