#if UNITY_EDITOR
using System;

public enum TmpAssetSourceType
{
    Scene,
    Prefab
}

[Serializable]
public class TmpAuditEntry
{
    public string assetPath;
    public TmpAssetSourceType sourceType;
    public string hierarchyPath;
    public string componentType;
    public bool autoSizeWasEnabled;
    public float fontSizeAtScanTime;
    public float fontSizeMin;
    public float fontSizeMax;
    public bool wasFixed;
    public bool isNestedPrefabInstance;
    public string notes;
}
#endif
