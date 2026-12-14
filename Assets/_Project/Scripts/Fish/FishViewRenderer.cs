using UnityEngine;

public class FishViewRenderer : MonoBehaviour, IFishView
{
    private float smoothFactor;
    private float minRotationSpeed;
    private float rotationSmoothFactor;
    private float fishWidth;
    private float fishHeight;
    private const float FLIP_HYSTERESIS_DEGREES = 15f;
    private const float FLOCK_FLIP_HYSTERESIS_DEGREES = 25f;
    private const float FLIP_SMOOTH_FACTOR = 0.1f;

    [SerializeField] private Transform spriteNode;
    [SerializeField] private FishFeeding feeding;
    [SerializeField] private FishBuilder builder;
    [SerializeField] private bool useAnimation = true;
    [SerializeField] private bool allowFlip = true;

    public bool isDebug = false;
    
    private FishState? currentState = null;

    private bool freeRotate;
    private TailEffect tailEffect;
    private FinEffect finEffect;
    private FishAnimation fishAnimation;

    private Vector2 targetPosition;
    private float targetRotation;
    private Vector2 currentVelocity;
    private float lastValidRotation;
    private bool currentFlipState;
    private bool? forceFlip;
    private bool isSpawning = true;

    private float currentScaleX;
    private float targetScaleX;
    private bool hasNeighbors;

    void Awake()
    {
        if (!spriteNode)
        {
            LogManager.LogError("FishViewRenderer: Sprite Node not assigned!");
            return;
        }

        if (useAnimation)
        {
            fishAnimation = GetComponentInChildren<FishAnimation>();
            if (!fishAnimation)
                LogManager.LogWarning("FishViewRenderer: FishAnimation not found when useAnimation is true");
        }
        else
        {
            tailEffect = GetComponentInChildren<TailEffect>();
            finEffect = GetComponentInChildren<FinEffect>();
        }

        SetAnimFish(useAnimation);
    }

    private void SetAnimFish(bool useAnim)
    {
        if (useAnim)
        {
            if (builder) builder.gameObject.SetActive(false);
            if (fishAnimation) fishAnimation.gameObject.SetActive(true);
        }
        else
        {
            if (fishAnimation) fishAnimation.gameObject.SetActive(false);
            if (builder) builder.gameObject.SetActive(true);
        }
    }

    public void SetRenderingParameters(float smoothFactor, float minRotationSpeed,
        float rotationSmoothFactor, float fishWidth, float fishHeight)
    {
        this.smoothFactor = smoothFactor;
        this.minRotationSpeed = minRotationSpeed;
        this.rotationSmoothFactor = rotationSmoothFactor;
        this.fishWidth = fishWidth;
        this.fishHeight = fishHeight;

        // In Cocos, FishViewRenderer applies spriteNode.setScale(fishWidth, fishHeight).
        // fishWidth/fishHeight are scale multipliers on the renderer node.
        if (spriteNode)
            spriteNode.localScale = new Vector3(fishWidth, fishHeight, 1f);
        currentScaleX = fishWidth;
        targetScaleX = fishWidth;
    }

    public void SetStartRotation(float angle, bool isFlip)
    {
        if (!allowFlip) return;

        // Applied synchronously (not deferred a frame) so a subsequent WarmUpSimulation
        // pass — or the very first render if warm-up is skipped — starts from this pose
        // instead of having it overwritten by a delayed continuation after the group's
        // flip state has already converged.
        currentFlipState = isFlip;
        float clamped = ClampRotationForSideView(angle, currentFlipState);
        transform.localEulerAngles = new Vector3(0f, 0f, clamped);
        lastValidRotation = clamped;
        if (spriteNode)
        {
            currentScaleX = currentFlipState ? -fishWidth : fishWidth;
            targetScaleX = currentScaleX;
            spriteNode.localScale = new Vector3(currentScaleX, fishHeight, 1f);
        }
    }

    private int i = 0;
    public void SetViewData(FishViewData data)
    {
        targetPosition = data.position;
        targetRotation = data.rotation;
        currentVelocity = data.velocity;
        freeRotate = data.freeRotation;
        hasNeighbors = data.hasNeighbors;
        forceFlip = data.forceFlip;

        if (isDebug)
        {
            i++;
            if (i > 50)
            {
                LogManager.Log($"ViewData: state: {currentState} pos: {data.position}, rot: {data.rotation}, velocity: {data.velocity}");
                i = 0;
            }
        }
    }

    public void SetCurrentState(FishState state)
    {
        currentState = state;
    }

    public void UpdateDt(float dt)
    {
        if (!this || isSpawning) return;

        // Update effects
        if (!useAnimation)
        {
            if (tailEffect) tailEffect.CustomUpdate(dt);
            if (finEffect) finEffect.CustomUpdate(dt);
        }

        // Position interpolation
        var currentPos = (Vector2)transform.localPosition;
        float newX = Mathf.Lerp(currentPos.x, targetPosition.x, smoothFactor);
        float newY = Mathf.Lerp(currentPos.y, targetPosition.y, smoothFactor);
        transform.localPosition = new Vector3(newX, newY, transform.localPosition.z);

        float velocityMagnitude = currentVelocity.magnitude;

        if (tailEffect)
            tailEffect.SetFishSpeed(velocityMagnitude);

        if (freeRotate)
        {
            // Simple rotation mode
            float currentRot = transform.localEulerAngles.z;
            // Normalize to [-180, 180]
            if (currentRot > 180f) currentRot -= 360f;
            float newRot = LerpAngle(currentRot, targetRotation, rotationSmoothFactor);
            transform.localEulerAngles = new Vector3(0f, 0f, newRot);

            if (spriteNode)
            {
                targetScaleX = fishWidth;
                currentScaleX = Mathf.Lerp(currentScaleX, targetScaleX, FLIP_SMOOTH_FACTOR);
                spriteNode.localScale = new Vector3(currentScaleX, fishHeight, 1f);
            }
        }
        else
        {
            // Complex rotation with clamping and flipping
            if (allowFlip)
            {
                if (forceFlip.HasValue)
                {
                    // Group-level flip: all fish in the school share one decision.
                    currentFlipState = forceFlip.Value;
                }
                else
                {
                    float absAngle = Mathf.Abs(targetRotation);
                    if (hasNeighbors)
                    {
                        float H = FLOCK_FLIP_HYSTERESIS_DEGREES;
                        if (!currentFlipState && absAngle > 90f + H)
                            currentFlipState = true;
                        else if (currentFlipState && absAngle < 90f - H)
                            currentFlipState = false;
                    }
                    else
                    {
                        float H = FLIP_HYSTERESIS_DEGREES;
                        if (!currentFlipState && absAngle > 90f + H)
                            currentFlipState = true;
                        else if (currentFlipState && absAngle < 90f - H)
                            currentFlipState = false;
                    }
                }
            }

            if (velocityMagnitude >= minRotationSpeed && allowFlip)
            {
                float clampedTarget = ClampRotationForSideView(targetRotation, currentFlipState);
                float currentRot = transform.localEulerAngles.z;
                if (currentRot > 180f) currentRot -= 360f;
                float newRot = LerpAngle(currentRot, clampedTarget, rotationSmoothFactor);
                transform.localEulerAngles = new Vector3(0f, 0f, newRot);
                lastValidRotation = newRot;
            }
            else
            {
                transform.localEulerAngles = new Vector3(0f, 0f, lastValidRotation);
            }

            if (spriteNode && allowFlip)
            {
                targetScaleX = currentFlipState ? -fishWidth : fishWidth;
                currentScaleX = Mathf.Lerp(currentScaleX, targetScaleX, FLIP_SMOOTH_FACTOR);
                spriteNode.localScale = new Vector3(currentScaleX, fishHeight, 1f);
            }
        }
    }

    public Vector2 GetPosition() => (Vector2)transform.localPosition;

    public float GetRotation()
    {
        float z = transform.localEulerAngles.z;
        return z > 180f ? z - 360f : z;
    }

    public bool IsFacingLeft() => currentFlipState;

    // True when the sprite node is actually mirrored (negative X scale) right now — the exact,
    // mode-proof mirror state (freeRotate never flips, so this stays false there even if
    // currentFlipState is stale). Used to keep child overlays like the greeting icon readable.
    public bool IsSpriteMirrored() => spriteNode != null && spriteNode.localScale.x < 0f;

    public bool IsDebugEnabled() => isDebug;

    public FishFeeding GetFishFeeding() => feeding;
    public FishBuilder GetFishBuilder() => builder;

    // Current tap-hitbox size multiplier for this fish. Reads the feeding size buff's relative
    // multiplier (1 when unbuffed) rather than the absolute localScale, so a non-unit base scale on
    // the fish prefab never inflates the hitbox — only the buff does.
    public float GetTapHitScale()
    {
        var stack = GetComponent<FishFeedingSizeStack>();
        return stack != null ? stack.CurrentMultiplier : 1f;
    }

    // Sorting order of the first active renderer under this fish. FishBandController applies a unique
    // incrementing sortingOrder block per fish, so this is a stable front/back proxy. Reads an active
    // renderer (not builder.baseSprite, which is inactive — hence stale — on animation fish).
    public int GetSortingOrder()
    {
        var r = GetComponentInChildren<Renderer>();
        return r != null ? r.sortingOrder : 0;
    }

    private int _fishId = -1;
    public void SetFishId(int id) => _fishId = id;
    public int GetFishId() => _fishId;

    public void SetSpawningDone(Vector2 targetPos)
    {
        targetPosition = targetPos;
        transform.localPosition = new Vector3(targetPos.x, targetPos.y, transform.localPosition.z);
        isSpawning = false;
    }

    private float ClampRotationForSideView(float rotation, bool shouldFaceLeft)
    {
        if (!shouldFaceLeft)
            return Mathf.Clamp(rotation, -50f, 50f);

        float mapped = rotation >= 0f ? rotation - 180f : rotation + 180f;
        return Mathf.Clamp(mapped, -50f, 50f);
    }

    private float LerpAngle(float currentAngle, float targetAngle, float factor)
    {
        float diff = targetAngle - currentAngle;
        while (diff > 180f) diff -= 360f;
        while (diff < -180f) diff += 360f;
        float result = currentAngle + diff * factor;
        while (result > 180f) result -= 360f;
        while (result < -180f) result += 360f;
        return result;
    }
}
