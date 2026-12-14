using UnityEngine;

[CreateAssetMenu(fileName = "NewFishBoidSetting", menuName = "Spiro/Fish Boid Setting")]
public class FishBoidSetting2 : ScriptableObject
{
    [SerializeField] private FishName fishName = FishName.Fish1;
    [SerializeField] private bool isForeground = true;
    [SerializeField] private bool allowMidgroundBand = true;
    [SerializeField] private GameObject fishPrefab;

    public int fishCount;
    public float speedMultiplier = 0.85f;
    public float maxSpeed = 4f;
    public float maxForce = 1.5f;

    [SerializeField] private float fishWidth = 0.7f;
    [SerializeField] private float fishHeight = 0.5f;

    [SerializeField] private float fishViewSmoothFactor = 0.15f;
    public float fishViewMinRotationSpeed = 0.3f;
    public float fishViewRotationSmoothFactor = 0.2f;

    [SerializeField] private float perceptionRadius = 1.2f;
    [SerializeField] private float separationRadius = 0.6f;
    [SerializeField] private float separationWeight = 4.0f;
    [SerializeField] private float cohesionWeight = 0.3f;
    public float alignmentWeight = 1.5f;
    [SerializeField] private float targetWeight = 0.2f;
    [SerializeField] private float boundaryWeight = 1.5f;

    // Public accessors
    public FishName FishNameValue => fishName;
    public bool IsForeground => isForeground;
    public bool AllowMidgroundBand => allowMidgroundBand;
    public GameObject FishPrefab => fishPrefab;
    public float FishWidth => fishWidth;
    public float FishHeight => fishHeight;
    public float FishViewSmoothFactor => fishViewSmoothFactor;
    public float PerceptionRadius => perceptionRadius;
    public float SeparationRadius => separationRadius;
    public float SeparationWeight => separationWeight;
    public float CohesionWeight => cohesionWeight;
    public float AlignmentWeight => alignmentWeight;
    public float TargetWeight => targetWeight;
    public float BoundaryWeight => boundaryWeight;
}
