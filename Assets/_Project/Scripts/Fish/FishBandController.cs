using System;
using UnityEngine;

public class BandProbabilities
{
    public float bg;
    public float mg;
    public float fg;
}

public class FishBandController : MonoBehaviour
{
    private BandProbabilities probabilities = new() { bg = 0.25f, mg = 0.4f, fg = 0.35f };
    private bool allowMidgroundBand = true;
    private int currentBand = ZIndexConfig.BAND_FG;
    private Func<int, bool> isBandVisible = _ => true;
    private float fishHalfW = 0.35f;
    private float fishHalfH = 0.25f;
    private bool initialized;

    public void Init(
        BandProbabilities probabilities,
        Func<int, bool> isBandVisible = null,
        bool allowMidgroundBand = true,
        float fishHalfW = 0.35f,
        float fishHalfH = 0.25f)
    {
        this.probabilities = probabilities;
        this.allowMidgroundBand = allowMidgroundBand;
        this.isBandVisible = isBandVisible ?? (_ => true);
        this.fishHalfW = fishHalfW;
        this.fishHalfH = fishHalfH;
        currentBand = SampleBandFromDistribution();
        ApplyBand(currentBand);
        initialized = true;
        if (gameObject.activeInHierarchy)
            FishBandRerollManager.Register(transform, this, this.fishHalfW, this.fishHalfH);
    }

    public int GetCurrentBand() => currentBand;

    public void RollNewBand()
    {
        currentBand = SampleBandFromDistribution();
        ApplyBand(currentBand);
    }

    void OnEnable()
    {
        if (initialized) FishBandRerollManager.Register(transform, this, fishHalfW, fishHalfH);
    }

    void OnDisable()
    {
        FishBandRerollManager.Unregister(transform);
        FishLayerRegistry.Release(transform);
    }

    private int SampleBandFromDistribution()
    {
        float bg = probabilities.bg;
        float fg = probabilities.fg;
        float mg = allowMidgroundBand ? probabilities.mg : 0f;
        float total = bg + mg + fg;
        if (total <= 0f) return ZIndexConfig.BAND_FG;

        float roll = UnityEngine.Random.Range(0f, total);
        if (roll < bg) return ZIndexConfig.BAND_BG;
        if (roll < bg + mg) return ZIndexConfig.BAND_MG;
        return ZIndexConfig.BAND_FG;
    }

    private void ApplyBand(int band)
    {
        int rendererCount = GetComponentsInChildren<Renderer>().Length;
        var slot = FishLayerRegistry.Reserve(band, transform, rendererCount);
        // A fully-booked band spills into another (slot.band), so adopt whatever band the slot came
        // from — keeps visibility and any band-based logic consistent with where the fish draws.
        currentBand = slot.band;
        ZIndexConfig.ApplySortingOrder(gameObject, slot.sortingOrder);

        // Draw order is governed entirely by sortingOrder now (every fish gets a unique one scene-wide),
        // so keep all fish coplanar at z=0 — there is no per-fish z nudge anymore. Re-applying a band
        // also clears any stale z left over from the old overlap-offset scheme.
        var lp = transform.localPosition;
        if (!Mathf.Approximately(lp.z, 0f))
        {
            lp.z = 0f;
            transform.localPosition = lp;
        }

        bool visible = isBandVisible(currentBand);
        foreach (var r in GetComponentsInChildren<Renderer>())
            r.enabled = visible;
    }
}
