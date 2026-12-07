using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// WebRush - RooftopGenerator (Milestone 3)
///
/// Builds an endless line of city rooftops with GAPS between them, ahead of the camera,
/// and removes rooftops that are far behind. Falling into a gap is real gameplay:
/// the player drops with gravity and nothing resets them.
///
/// How one step of generation works:
///   1. Pick the difficulty tier for the current distance (Intro -> Easy -> Medium ...).
///   2. Pick the height of the next rooftop (a small step up or down, or the same).
///   3. Ask PlayerController how far a jump really goes for that height change, subtract a
///      safety "timing window", and choose a gap no wider than that. -> No impossible gaps.
///   4. Pick the rooftop width and build it (sprite + collider on the Ground layer),
///      with yellow edge markers so the gap is easy to see.
///   5. Maybe place obstacles on the rooftop, keeping clear space after landing and
///      before the next edge, so the player is never asked to do two things at once.
///      If a rooftop is chosen to carry obstacles, it is made long enough to fit them.
///      At start-up every obstacle type is checked against the player's real jump and
///      slide, and any type the player could not get past is switched off with a warning.
///
/// Rooftops are built from code (not prefabs) because their width and height change
/// every time. Obstacles ARE prefabs, so you can edit how they look and their size.
///
/// Milestone 4 - WEB ANCHORS: the same WebAnchor prefab used in the swing test scene is
/// spawned over gaps, so WebSwing finds them exactly like hand-placed anchors.
///   - SWING GAPS: some gaps are made too wide to jump, with an anchor over the middle.
///   - OPTIONAL ANCHORS: some ordinary (jumpable) gaps also get an anchor, so the player can
///     choose to jump or swing.
/// Before placing any anchor the generator checks that it can be reached from the roof,
/// is not inside or behind a building/obstacle, and - using SwingPlanner, a quick swing
/// simulation - that letting go at the right moment lands on the next roof. If not, the
/// anchor is not placed (and a swing gap falls back to a normal jumpable gap).
/// Each anchor is a child of the roof before its gap, so it is removed with that roof.
///
/// GAP TRIGGERS: every gap (normal or swing gap) gets a GapTrigger zone that reports a fall
/// as soon as the player drops into it. It starts below the roof surface, so running, jumping
/// and swinging over the gap never touch it. It is a child of the rooftop before the gap.
///
/// CHECKPOINTS: every few rooftops (3-4 by default) a Checkpoint flag is placed on a SAFE
/// rooftop (no obstacles, long enough) a little after its landing edge. Checkpoints activate
/// automatically (see Checkpoint / CheckpointManager). Rooftops from the current respawn
/// point onwards are never removed, so the player always respawns onto existing ground with
/// the level still in place ahead of them.
/// </summary>
public class RooftopGenerator : MonoBehaviour
{
    /// <summary>Settings for one difficulty stage. Edit these in the Inspector.</summary>
    [Serializable]
    public class DifficultyTier
    {
        [Tooltip("Name shown in the Inspector and in the Console log.")]
        public string name = "Tier";

        [Tooltip("This tier starts when the level has been generated this far from the start (units).")]
        public float startDistance = 0f;

        [Tooltip("Narrowest gap in this tier (units).")]
        [Min(0.5f)] public float minGap = 1.5f;

        [Tooltip("Widest gap you would LIKE in this tier. The generator lowers it automatically " +
                 "if the player's jump cannot safely cover it.")]
        [Min(0.5f)] public float maxGap = 2.5f;

        [Tooltip("Spare time (seconds) the player has to press jump. Bigger = easier, smaller gaps. " +
                 "The gap is limited to: jump distance - (timing window x run speed).")]
        [Range(0.05f, 0.6f)] public float timingWindow = 0.35f;

        [Tooltip("Shortest rooftop in this tier (units).")]
        [Min(4f)] public float minRooftopWidth = 14f;

        [Tooltip("Longest rooftop in this tier (units).")]
        [Min(4f)] public float maxRooftopWidth = 20f;

        [Tooltip("Largest step up or down between rooftops (units). 0 = all rooftops at the same height.")]
        [Min(0f)] public float maxHeightChange = 0f;

        [Tooltip("Chance (0-1) that a rooftop gets obstacles.")]
        [Range(0f, 1f)] public float obstacleChance = 0f;

        [Tooltip("Most obstacles on one rooftop.")]
        [Min(0)] public int maxObstaclesPerRooftop = 0;

        [Tooltip("Chance (0-1) that an ordinary, jumpable gap also gets an OPTIONAL web anchor above it.")]
        [Range(0f, 1f)] public float anchorChance = 0f;

        [Tooltip("Chance (0-1) that a gap becomes a SWING GAP: too wide to jump, with a web anchor above it. " +
                 "A swing gap is only made if the swing check says it can be crossed.")]
        [Range(0f, 1f)] public float swingGapChance = 0f;

        [Tooltip("Widest swing gap in this tier (units). The narrowest is always just wider than a jump.")]
        [Min(0f)] public float maxSwingGapWidth = 0f;
    }

    /// <summary>How the player gets past an obstacle.</summary>
    public enum ObstacleType
    {
        JumpOver,     // e.g. a hurdle standing on the roof
        SlideUnder    // e.g. an overhead bar with a gap underneath
    }

    /// <summary>An obstacle prefab and where it sits relative to the rooftop surface.</summary>
    [Serializable]
    public class ObstacleOption
    {
        [Tooltip("Obstacle prefab (on the Obstacle layer, with a BoxCollider2D).")]
        public GameObject prefab;

        [Tooltip("How the player gets past it. Used to check the obstacle is passable with the current jump/slide settings.")]
        public ObstacleType type = ObstacleType.JumpOver;

        [Tooltip("Height of the prefab's pivot above the rooftop surface. " +
                 "Hurdle 1 unit tall = 0.5. Overhead bar with a 1-unit gap underneath = 1.5.")]
        public float heightAboveRooftop = 0.5f;

        [Tooltip("Used from this tier number onwards (0 = first tier).")]
        [Min(0)] public int firstTier = 1;
    }

    // ----------------------------------------------------------------------
    // Inspector settings
    // ----------------------------------------------------------------------

    [Header("References")]
    [Tooltip("The player. Its jump settings decide how wide gaps can be.")]
    [SerializeField] private PlayerController player;

    [Tooltip("The camera. Rooftops are created ahead of it and removed behind it. " +
             "If empty, the Main Camera is used.")]
    [SerializeField] private Transform cameraTransform;

    [Tooltip("Sprite for rooftops (tiled to fit). Placeholder art.")]
    [SerializeField] private Sprite rooftopSprite;

    [Tooltip("Sprite for the warning markers at each rooftop edge. Placeholder art.")]
    [SerializeField] private Sprite edgeMarkerSprite;

    [Header("Generation Range")]
    [Tooltip("Keep rooftops generated at least this far to the right of the camera (units).")]
    [SerializeField, Min(10f)] private float generateAhead = 40f;

    [Tooltip("Remove rooftops that end this far to the left of the camera (units).")]
    [SerializeField, Min(10f)] private float removeBehind = 30f;

    [Header("Start Rooftop")]
    [Tooltip("Left edge of the first rooftop. The player should start above it.")]
    [SerializeField] private float startX = -10f;

    [Tooltip("Width of the first rooftop: a safe run-up with no gap or obstacle.")]
    [SerializeField, Min(5f)] private float startRooftopWidth = 30f;

    [Header("Rooftop Shape")]
    [Tooltip("Height of the first rooftop surface.")]
    [SerializeField] private float startHeight = 0f;

    [Tooltip("Rooftop surfaces never go lower than this. Keep it above the player's 'Fallen Below Y' " +
             "and the camera's 'Fall Follow Below Y'.")]
    [SerializeField] private float lowestRooftop = -1f;

    [Tooltip("Rooftop surfaces never go higher than this.")]
    [SerializeField] private float highestRooftop = 2f;

    [Tooltip("How far down the buildings go below their roof (units). Deep buildings make the gaps look like real drops.")]
    [SerializeField, Min(2f)] private float buildingDepth = 30f;

    [Tooltip("Height changes are rounded to this step (units) so the skyline looks tidy.")]
    [SerializeField, Min(0.1f)] private float heightStep = 0.5f;

    [Header("Obstacles")]
    [Tooltip("Obstacle prefabs that can appear on rooftops, and from which tier.")]
    [SerializeField] private ObstacleOption[] obstacles = new ObstacleOption[0];

    [Tooltip("Clear space after landing on a rooftop before the first obstacle (units).")]
    [SerializeField, Min(0f)] private float clearAfterLanding = 5f;

    [Tooltip("Clear space between the last obstacle and the rooftop edge (units), so jumping " +
             "an obstacle never lands you in a gap.")]
    [SerializeField, Min(0f)] private float clearBeforeEdge = 6f;

    [Tooltip("Minimum distance between the centres of two obstacles on the same rooftop (units). " +
             "8 units at run speed 7 gives about 0.6 s to react between them.")]
    [SerializeField, Min(1f)] private float obstacleSpacing = 8f;

    [Header("Web Anchors (Milestone 4)")]
    [Tooltip("The web anchor prefab (Prefabs/Web/WebAnchor). The same prefab as in the swing test scene.")]
    [SerializeField] private GameObject webAnchorPrefab;

    [Tooltip("The player's WebSwing. Its range and rules decide where anchors can go. If empty, it is taken from the Player.")]
    [SerializeField] private WebSwing webSwing;

    [Tooltip("Spawn web anchors at all (optional anchors and swing gaps).")]
    [SerializeField] private bool spawnWebAnchors = true;

    [Tooltip("Allow swing gaps (gaps too wide to jump). Untick to only place optional anchors over jumpable gaps.")]
    [SerializeField] private bool generateSwingGaps = true;

    [Tooltip("How high anchors are placed above the higher of the two roofs (units). " +
             "About 6.5 keeps them on screen and gives a good swing.")]
    [SerializeField, Min(2f)] private float anchorHeightAboveRoof = 6.5f;

    [Tooltip("An anchor is only placed if the swing check finds at least this many seconds of 'let go' timing " +
             "that land on the next roof. Higher = easier swings, fewer anchors.")]
    [SerializeField, Range(0.05f, 1f)] private float minReleaseWindow = 0.25f;

    [Tooltip("The anchor must be reachable this far (units) before the roof edge, so the player has time to aim and attach.")]
    [SerializeField, Min(0.5f)] private float minAttachDistance = 3f;

    [Header("Gap Triggers")]
    [Tooltip("Create a fall-detection trigger zone in every gap.")]
    [SerializeField] private bool createGapTriggers = true;

    [Tooltip("How far (units) below the LOWER roof surface the trigger zone starts. Keep it deeper than the " +
             "bottom of a swing (about 1.25 below the roof) so swinging never triggers it.")]
    [SerializeField, Min(0.5f)] private float gapTriggerDepthBelowRoof = 2f;

    [Tooltip("Height (units) of the trigger zone, measured downwards.")]
    [SerializeField, Min(1f)] private float gapTriggerHeight = 30f;

    [Header("Checkpoints")]
    [Tooltip("The checkpoint flag prefab (Prefabs/Checkpoint). If empty, no checkpoints are placed.")]
    [SerializeField] private GameObject checkpointPrefab;

    [Tooltip("The scene's CheckpointManager. If empty, the first one in the scene is used. " +
             "Without one, no checkpoints are placed and falling works as before.")]
    [SerializeField] private CheckpointManager checkpointManager;

    [Tooltip("Place checkpoints at all.")]
    [SerializeField] private bool spawnCheckpoints = true;

    [Tooltip("Fewest rooftops between two checkpoints.")]
    [SerializeField, Min(1)] private int minRooftopsBetweenCheckpoints = 3;

    [Tooltip("Most rooftops between two checkpoints (if a rooftop is not safe, the next safe one is used).")]
    [SerializeField, Min(1)] private int maxRooftopsBetweenCheckpoints = 4;

    [Tooltip("Distance (units) from the rooftop's left (landing) edge to the checkpoint flag.")]
    [SerializeField, Min(0.5f)] private float checkpointDistanceFromEdge = 2.5f;

    [Tooltip("Clear rooftop needed after the flag (units), so a respawned player can get up to speed before the next gap.")]
    [SerializeField, Min(2f)] private float checkpointRunway = 6f;

    [Header("Difficulty (easiest first)")]
    [SerializeField] private DifficultyTier[] tiers = CreateDefaultTiers();

    [Header("Randomness and Debugging")]
    [Tooltip("Tick to get the same level every time (useful for testing).")]
    [SerializeField] private bool useFixedSeed = false;

    [Tooltip("Seed used when 'Use Fixed Seed' is ticked.")]
    [SerializeField] private int seed = 12345;

    [Tooltip("Print every generated gap and obstacle in the Console.")]
    [SerializeField] private bool logGaps = false;

    // ----------------------------------------------------------------------
    // Private state
    // ----------------------------------------------------------------------

    // A built rooftop and where it ends, so we know when to remove it.
    private struct Rooftop
    {
        public GameObject root;
        public float rightEdge;
    }

    private readonly Queue<Rooftop> rooftops = new Queue<Rooftop>();
    private Transform levelParent;
    private float nextLeftEdge;     // Right edge of the last rooftop = where the next gap starts.
    private float currentHeight;    // Surface height of the last rooftop.
    private int rooftopCount;
    private int lastTierIndex = -1;

    // Web anchors: ready once the prefab and WebSwing are found; values for the swing check.
    private bool anchorsReady;
    private SwingPlanner.Settings swingSettings;
    private Transform lastRooftop;   // The roof the player takes off from at the next gap.
    private int anchorCount;

    // Checkpoints.
    private bool checkpointsReady;
    private int rooftopsSinceCheckpoint;
    private int nextCheckpointInterval;
    private int checkpointCount;

    // Obstacle types that passed the start-up check, and the widest one's half width.
    private readonly List<ObstacleOption> usableObstacles = new List<ObstacleOption>();
    private float widestObstacleHalfWidth = 0.5f;
    private ObstacleOption lastPlacedObstacle;

    // ======================================================================
    // Unity messages
    // ======================================================================

    private void Start()
    {
        if (player == null)
        {
            player = FindObjectOfType<PlayerController>();
        }

        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        if (player == null || cameraTransform == null || rooftopSprite == null)
        {
            Debug.LogError("RooftopGenerator: Player, Camera and Rooftop Sprite must be assigned. " +
                           "Rebuild the scene with WebRush > 2. Build Prototype Scene.", this);
            enabled = false;
            return;
        }

        if (useFixedSeed)
        {
            UnityEngine.Random.InitState(seed);
        }

        CheckObstacles();
        SetUpWebAnchors();
        SetUpCheckpoints();

        levelParent = new GameObject("Level (generated)").transform;

        // The first rooftop is always wide, flat and empty: a safe start.
        currentHeight = startHeight;
        BuildRooftop(startX, startRooftopWidth, currentHeight, "Start Rooftop");
        nextLeftEdge = startX + startRooftopWidth;

        GenerateAhead();
    }

    private void Update()
    {
        GenerateAhead();
        RemoveOldRooftops();
    }

    // ======================================================================
    // Generation
    // ======================================================================

    private void GenerateAhead()
    {
        // Safety limit so a bad setting can never freeze Unity in an endless loop.
        int safety = 0;
        while (nextLeftEdge < cameraTransform.position.x + generateAhead && safety < 50)
        {
            GenerateNextRooftop();
            safety++;
        }
    }

    private void GenerateNextRooftop()
    {
        float distance = nextLeftEdge - startX;
        int tierIndex = GetTierIndex(distance);
        DifficultyTier tier = tiers[tierIndex];

        if (tierIndex != lastTierIndex)
        {
            lastTierIndex = tierIndex;
            Debug.Log("RooftopGenerator: difficulty '" + tier.name + "' from distance " + distance.ToString("0") + ".", this);
        }

        // ---- 1. Height of the next rooftop ----
        float change = UnityEngine.Random.Range(-tier.maxHeightChange, tier.maxHeightChange);
        change = Mathf.Round(change / heightStep) * heightStep;
        float nextHeight = Mathf.Clamp(currentHeight + change, lowestRooftop, highestRooftop);

        // ---- 2. A gap the player can definitely clear ----
        float safeGap = SafeGapFor(nextHeight - currentHeight, tier);

        if (safeGap < tier.minGap)
        {
            // That step up is too hard with these settings: stay at the same height instead.
            nextHeight = currentHeight;
            safeGap = SafeGapFor(0f, tier);
        }

        float widestGap = Mathf.Min(tier.maxGap, safeGap);
        float narrowestGap = Mathf.Min(tier.minGap, widestGap);
        float gap = UnityEngine.Random.Range(narrowestGap, widestGap);
        gap = Mathf.Max(gap, 0.5f);   // Never let rooftops overlap, even with broken settings.

        if (widestGap < tier.minGap)
        {
            Debug.LogWarning("RooftopGenerator: the player's jump can only safely clear " + widestGap.ToString("0.00") +
                             " units, less than tier '" + tier.name + "' Min Gap (" + tier.minGap +
                             "). Using the smaller gap. Check Jump Height / Run Speed.", this);
        }

        // ---- 2b. Web anchor over this gap (Milestone 4) ----
        Transform takeoffRooftop = lastRooftop;
        bool placeAnchor = false;
        bool isSwingGap = false;
        Vector2 anchorPosition = Vector2.zero;
        float releaseWindow = 0f;

        if (anchorsReady && generateSwingGaps && UnityEngine.Random.value < tier.swingGapChance &&
            TryPlanSwingGap(tier, ref nextHeight, out float swingGap, out anchorPosition, out releaseWindow))
        {
            gap = swingGap;
            placeAnchor = true;
            isSwingGap = true;
        }
        else if (anchorsReady && UnityEngine.Random.value < tier.anchorChance &&
                 TryFindAnchorPosition(gap, nextHeight, out anchorPosition, out releaseWindow))
        {
            placeAnchor = true;   // Optional anchor: the gap can still be jumped.
        }

        if (placeAnchor)
        {
            SpawnAnchor(anchorPosition, takeoffRooftop, isSwingGap, gap, releaseWindow);
        }

        // ---- 2c. Fall-detection trigger inside the gap ----
        if (createGapTriggers)
        {
            CreateGapTrigger(takeoffRooftop, nextLeftEdge, nextLeftEdge + gap, Mathf.Min(currentHeight, nextHeight));
        }

        // ---- 3. Build the rooftop (long enough for its obstacles) ----
        int obstacleCount = ChooseObstacleCount(tier, tierIndex);
        float width = UnityEngine.Random.Range(tier.minRooftopWidth, Mathf.Max(tier.minRooftopWidth, tier.maxRooftopWidth));
        if (obstacleCount > 0)
        {
            width = Mathf.Max(width, WidthNeededFor(obstacleCount));
        }

        float left = nextLeftEdge + gap;
        GameObject rooftop = BuildRooftop(left, width, nextHeight, "Rooftop " + rooftopCount);

        if (logGaps)
        {
            Debug.Log("RooftopGenerator: gap " + gap.ToString("0.00") +
                      (isSwingGap ? " (SWING GAP - too wide to jump)" : " (safe jump max " + safeGap.ToString("0.00") + ")") +
                      (placeAnchor ? " with web anchor" : "") + ", height change " + (nextHeight - currentHeight).ToString("+0.0;-0.0;0") +
                      ", rooftop width " + width.ToString("0.0") + ", tier '" + tier.name + "'.", rooftop);
        }

        // ---- 4. Obstacles ----
        if (obstacleCount > 0)
        {
            PlaceObstacles(rooftop.transform, left, width, nextHeight, obstacleCount, tierIndex);
        }

        // ---- 5. Checkpoint every few rooftops, on a safe rooftop ----
        TryPlaceCheckpoint(rooftop.transform, left, width, nextHeight, obstacleCount);

        nextLeftEdge = left + width;
        currentHeight = nextHeight;
    }

    /// <summary>
    /// Widest gap that leaves the player 'timingWindow' seconds of spare time to press jump.
    /// Uses the player's real jump physics, so changing jump settings keeps gaps fair.
    /// </summary>
    private float SafeGapFor(float heightDifference, DifficultyTier tier)
    {
        float jumpDistance = player.CalculateJumpDistance(heightDifference);
        return jumpDistance - tier.timingWindow * player.RunSpeed;
    }

    private int GetTierIndex(float distance)
    {
        int index = 0;
        for (int i = 0; i < tiers.Length; i++)
        {
            if (distance >= tiers[i].startDistance)
            {
                index = i;
            }
        }
        return index;
    }

    // ======================================================================
    // Building objects
    // ======================================================================

    /// <summary>Creates one rooftop: a tall building whose top surface is at 'surfaceY'.</summary>
    private GameObject BuildRooftop(float left, float width, float surfaceY, string objectName)
    {
        GameObject rooftop = new GameObject(objectName);
        rooftop.transform.SetParent(levelParent);

        // Rooftops must be on the Ground layer so the player can stand on them and jump.
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer >= 0)
        {
            rooftop.layer = groundLayer;
        }
        else
        {
            Debug.LogError("RooftopGenerator: there is no 'Ground' layer. Run WebRush > 1. Apply Project Settings.", this);
        }

        Vector2 size = new Vector2(width, buildingDepth);
        rooftop.transform.position = new Vector3(left + width * 0.5f, surfaceY - buildingDepth * 0.5f, 0f);

        SpriteRenderer renderer = rooftop.AddComponent<SpriteRenderer>();
        renderer.sprite = rooftopSprite;
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = size;
        renderer.sortingOrder = 0;

        // One collider per rooftop (not one per tile) avoids the player catching on seams.
        BoxCollider2D collider = rooftop.AddComponent<BoxCollider2D>();
        collider.size = size;

        // Yellow markers on both top corners make the edge of the gap easy to see.
        if (edgeMarkerSprite != null)
        {
            AddEdgeMarker(rooftop.transform, left + 0.25f, surfaceY);
            AddEdgeMarker(rooftop.transform, left + width - 0.25f, surfaceY);
        }

        rooftops.Enqueue(new Rooftop { root = rooftop, rightEdge = left + width });
        rooftopCount++;
        lastRooftop = rooftop.transform;
        return rooftop;
    }

    private void AddEdgeMarker(Transform parent, float x, float surfaceY)
    {
        GameObject marker = new GameObject("Edge Marker");
        marker.transform.SetParent(parent);
        marker.transform.position = new Vector3(x, surfaceY - 0.15f, 0f);

        SpriteRenderer renderer = marker.AddComponent<SpriteRenderer>();
        renderer.sprite = edgeMarkerSprite;
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = new Vector2(0.5f, 0.3f);
        renderer.sortingOrder = 1;   // Drawn over the rooftop. No collider: decoration only.
    }

    // ======================================================================
    // Gap triggers
    // ======================================================================

    /// <summary>
    /// A trigger box filling the gap between 'left' and 'right', starting below the lower roof.
    /// A child of the take-off rooftop, so it is created and removed together with the level.
    /// </summary>
    private void CreateGapTrigger(Transform takeoffRooftop, float left, float right, float lowerRoofY)
    {
        GameObject zone = new GameObject("Gap Trigger");
        zone.transform.SetParent(takeoffRooftop != null ? takeoffRooftop : levelParent, false);

        zone.AddComponent<BoxCollider2D>();
        GapTrigger trigger = zone.AddComponent<GapTrigger>();   // Makes the collider a trigger on the LevelTrigger layer.
        trigger.Setup(left, right, lowerRoofY - gapTriggerDepthBelowRoof, gapTriggerHeight);
    }

    // ======================================================================
    // Checkpoints
    // ======================================================================

    private void SetUpCheckpoints()
    {
        checkpointsReady = false;
        if (!spawnCheckpoints)
        {
            return;
        }

        if (checkpointManager == null)
        {
            checkpointManager = FindObjectOfType<CheckpointManager>();
        }

        if (checkpointManager == null)
        {
            Debug.LogWarning("RooftopGenerator: no CheckpointManager in the scene, so no checkpoints are placed. " +
                             "Use WebRush > 8. Add Checkpoints to Open Scene.", this);
            return;
        }

        if (checkpointPrefab == null || checkpointPrefab.GetComponent<Checkpoint>() == null)
        {
            Debug.LogWarning("RooftopGenerator: no Checkpoint Prefab (with a Checkpoint component) assigned, so no " +
                             "checkpoints are placed. Use WebRush > 8. Add Checkpoints to Open Scene.", this);
            return;
        }

        checkpointsReady = true;
        rooftopsSinceCheckpoint = 0;
        nextCheckpointInterval = ChooseCheckpointInterval();
    }

    private int ChooseCheckpointInterval()
    {
        int lowest = Mathf.Max(1, minRooftopsBetweenCheckpoints);
        int highest = Mathf.Max(lowest, maxRooftopsBetweenCheckpoints);
        return UnityEngine.Random.Range(lowest, highest + 1);
    }

    /// <summary>
    /// Counts rooftops and, once enough have passed, places a checkpoint on the first SAFE one:
    /// no obstacles, and long enough for the flag plus a run-up before the next gap.
    /// </summary>
    private void TryPlaceCheckpoint(Transform rooftop, float left, float width, float surfaceY, int obstacleCount)
    {
        if (!checkpointsReady)
        {
            return;
        }

        rooftopsSinceCheckpoint++;
        if (rooftopsSinceCheckpoint < nextCheckpointInterval)
        {
            return;
        }

        bool safe = obstacleCount == 0 && width >= checkpointDistanceFromEdge + checkpointRunway;
        if (!safe)
        {
            return;   // Try again on the next rooftop.
        }

        Vector3 position = new Vector3(left + checkpointDistanceFromEdge, surfaceY, 0f);
        GameObject flagObject = Instantiate(checkpointPrefab, position, Quaternion.identity, rooftop);
        flagObject.name = "Checkpoint " + checkpointCount;
        checkpointCount++;

        Checkpoint checkpoint = flagObject.GetComponent<Checkpoint>();
        checkpoint.Setup(checkpointManager, surfaceY, left + width, player.StandingHeight * 0.5f);

        rooftopsSinceCheckpoint = 0;
        nextCheckpointInterval = ChooseCheckpointInterval();

        if (logGaps)
        {
            Debug.Log("RooftopGenerator: checkpoint placed at x " + position.x.ToString("0.0") + " on '" + rooftop.name + "'.", flagObject);
        }
    }

    // ======================================================================
    // Web anchors (Milestone 4)
    // ======================================================================

    /// <summary>Runs once at start-up: finds the prefab and WebSwing and copies the values the swing check needs.</summary>
    private void SetUpWebAnchors()
    {
        anchorsReady = false;
        if (!spawnWebAnchors)
        {
            return;
        }

        if (webSwing == null)
        {
            webSwing = player.GetComponent<WebSwing>();
        }

        if (webAnchorPrefab == null || webAnchorPrefab.GetComponent<WebAnchor>() == null)
        {
            Debug.LogWarning("RooftopGenerator: no Web Anchor Prefab (with a WebAnchor component) assigned, so no anchors " +
                             "are spawned. Use WebRush > 7. Connect Web Anchors to Rooftop Generator, or drag " +
                             "Prefabs/Web/WebAnchor into the 'Web Anchor Prefab' field.", this);
            return;
        }

        if (webSwing == null)
        {
            Debug.LogWarning("RooftopGenerator: the Player has no WebSwing component, so no anchors are spawned. " +
                             "Use WebRush > 3. Upgrade Player Prefab.", this);
            return;
        }

        Vector2 playerSize = new Vector2(player.StandingWidth, player.StandingHeight);
        swingSettings = new SwingPlanner.Settings
        {
            swingGravity = player.SwingGravity,
            riseGravity = player.RiseGravity,
            fallGravity = player.FallGravity,
            maxFallSpeed = player.MaxFallSpeed,
            runSpeed = player.RunSpeed,
            runAcceleration = player.RunAcceleration,
            swingAssist = webSwing.SwingAssist,
            maxSwingSpeed = webSwing.MaxSwingSpeed,
            minRopeLength = webSwing.MinRopeLength,
            detachBelowAnchorHeight = webSwing.DetachBelowAnchorHeight,
            handOffset = webSwing.RopeOriginOffset,
            halfSize = playerSize * 0.5f,
            groundCheckHalfWidth = playerSize.x * 0.45f   // The ground check is 90% of the player's width.
        };

        bool anyChance = false;
        foreach (DifficultyTier tier in tiers)
        {
            anyChance |= tier.anchorChance > 0f || (generateSwingGaps && tier.swingGapChance > 0f);
        }

        if (!anyChance)
        {
            Debug.LogWarning("RooftopGenerator: every difficulty tier has Anchor Chance and Swing Gap Chance at 0 " +
                             "(probably a scene made before web anchors existed), so no anchors will appear. " +
                             "Use WebRush > 7. Connect Web Anchors to Rooftop Generator to fill in the default values.", this);
        }

        anchorsReady = true;
        Debug.Log("RooftopGenerator: web anchors enabled (" + (generateSwingGaps ? "swing gaps + optional anchors" :
                  "optional anchors only") + ", height " + anchorHeightAboveRoof + " above the roofs).", this);
    }

    /// <summary>
    /// Tries to turn the next gap into a SWING GAP: wider than any jump, with an anchor over the
    /// middle that the swing check says can be crossed. Pendulums cannot climb, so the next roof
    /// is never higher than the take-off roof. Tries narrower widths before giving up.
    /// </summary>
    private bool TryPlanSwingGap(DifficultyTier tier, ref float nextHeight, out float gap, out Vector2 anchor, out float window)
    {
        gap = 0f;
        anchor = Vector2.zero;
        window = 0f;

        float landingHeight = Mathf.Min(nextHeight, currentHeight);
        float narrowest = player.CalculateJumpDistance(landingHeight - currentHeight) + 0.5f;   // Too wide to jump.
        float widest = tier.maxSwingGapWidth;
        if (widest < narrowest)
        {
            return false;
        }

        float first = UnityEngine.Random.Range(narrowest, widest);
        for (float width = first; width >= narrowest - 0.001f; width -= 0.5f)
        {
            if (TryFindAnchorPosition(width, landingHeight, out anchor, out window))
            {
                gap = width;
                nextHeight = landingHeight;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Anchor over the middle of a gap of 'gapWidth' that starts at the current roof edge.
    /// Returns false if the anchor would be out of reach, inside/behind something solid,
    /// or if the swing check finds no safe moment to let go.
    /// </summary>
    private bool TryFindAnchorPosition(float gapWidth, float landingHeight, out Vector2 anchor, out float window)
    {
        float edge = nextLeftEdge;
        float takeoffHeight = currentHeight;
        anchor = new Vector2(edge + gapWidth * 0.5f, Mathf.Max(takeoffHeight, landingHeight) + anchorHeightAboveRoof);
        window = 0f;

        // a) Reachable from the take-off roof, with enough run-up to aim and attach.
        float handY = takeoffHeight + swingSettings.halfSize.y + swingSettings.handOffset.y;
        float rise = anchor.y - handY;
        float range = webSwing.WebRange - 0.25f;   // Small margin inside the web range.
        if (rise < webSwing.MinAnchorHeightAbovePlayer + 0.25f || rise >= range)
        {
            return false;
        }

        float reach = Mathf.Sqrt(range * range - rise * rise);            // Horizontal reach at roof height.
        float handAtEdgeX = edge + swingSettings.groundCheckHalfWidth + swingSettings.handOffset.x;
        float firstAttachX = anchor.x - reach;                             // Earliest hand position in range.
        if (handAtEdgeX - firstAttachX < minAttachDistance)
        {
            return false;
        }

        // b) Not inside or behind a building or obstacle (seen from where the player attaches).
        Physics2D.SyncTransforms();   // Make sure just-created rooftops and obstacles are included.
        LayerMask solid = webSwing.BlockingLayers;
        if (Physics2D.OverlapCircle(anchor, 0.6f, solid) != null)
        {
            return false;
        }

        Vector2 attachEarly = new Vector2(handAtEdgeX - minAttachDistance, handY);
        Vector2 attachAtEdge = new Vector2(handAtEdgeX, handY);
        if (Physics2D.Linecast(attachEarly, anchor, solid).collider != null ||
            Physics2D.Linecast(attachAtEdge, anchor, solid).collider != null)
        {
            return false;
        }

        // c) The swing check: is there a safe moment to let go?
        SwingPlanner.Gap swingGap = new SwingPlanner.Gap
        {
            takeoffEdgeX = edge,
            takeoffY = takeoffHeight,
            landingLeftX = edge + gapWidth,
            landingY = landingHeight
        };

        window = SwingPlanner.ReleaseWindow(swingSettings, swingGap, anchor, minReleaseWindow);
        return window >= minReleaseWindow;
    }

    private void SpawnAnchor(Vector2 position, Transform takeoffRooftop, bool isSwingGap, float gapWidth, float window)
    {
        // Child of the take-off roof: it is destroyed together with that roof (well behind the camera).
        GameObject anchorObject = Instantiate(webAnchorPrefab, position, Quaternion.identity, takeoffRooftop);
        anchorObject.name = (isSwingGap ? "Web Anchor (swing gap) " : "Web Anchor (optional) ") + anchorCount;
        anchorCount++;

        if (logGaps)
        {
            Debug.Log("RooftopGenerator: " + (isSwingGap ? "SWING GAP" : "optional anchor over a jumpable gap") +
                      " - gap " + gapWidth.ToString("0.0") + ", anchor at " + position.ToString("0.0") +
                      ", estimated release window at least " + window.ToString("0.00") + " s.", anchorObject);
        }
    }

    // ======================================================================
    // Obstacles
    // ======================================================================

    /// <summary>
    /// Runs once at start-up. Keeps only obstacle types the player can actually get past
    /// with the CURRENT jump and slide settings, and logs what is available.
    /// </summary>
    private void CheckObstacles()
    {
        usableObstacles.Clear();
        widestObstacleHalfWidth = 0.5f;

        for (int i = 0; i < obstacles.Length; i++)
        {
            ObstacleOption option = obstacles[i];
            if (option == null || option.prefab == null)
            {
                Debug.LogWarning("RooftopGenerator: obstacle slot " + i + " has no prefab, so it is skipped. " +
                                 "Rebuild the scene or drag a prefab into the slot.", this);
                continue;
            }

            BoxCollider2D box = option.prefab.GetComponent<BoxCollider2D>();
            if (box == null)
            {
                Debug.LogWarning("RooftopGenerator: obstacle '" + option.prefab.name + "' has no BoxCollider2D, so it is skipped.", this);
                continue;
            }

            Vector3 scale = option.prefab.transform.localScale;
            float halfWidth = box.size.x * Mathf.Abs(scale.x) * 0.5f;
            float halfHeight = box.size.y * Mathf.Abs(scale.y) * 0.5f;
            float centreAboveRoof = option.heightAboveRooftop + box.offset.y * Mathf.Abs(scale.y);
            float bottom = centreAboveRoof - halfHeight;
            float top = centreAboveRoof + halfHeight;

            string problem = null;
            if (option.type == ObstacleType.JumpOver)
            {
                // The feet must get above the top, and the jump must be longer than the obstacle.
                float reachOverTop = player.CalculateJumpDistance(top + 0.1f);
                if (reachOverTop <= halfWidth * 2f + player.StandingWidth)
                {
                    problem = "the jump cannot clear its top (" + top.ToString("0.00") + " units). Increase Jump Height or lower the obstacle.";
                }
            }
            else
            {
                // The sliding player must fit under it, and a standing player must hit it (otherwise it is not an obstacle).
                if (bottom <= player.SlideHeight + 0.05f)
                {
                    problem = "the gap underneath (" + bottom.ToString("0.00") + ") is not taller than the sliding player (" +
                              player.SlideHeight.ToString("0.00") + "). Raise 'Height Above Rooftop' or lower Slide Height Ratio.";
                }
                else if (bottom >= player.StandingHeight)
                {
                    Debug.LogWarning("RooftopGenerator: '" + option.prefab.name + "' is higher than the standing player, " +
                                     "so it never needs a slide.", this);
                }
            }

            if (problem != null)
            {
                Debug.LogWarning("RooftopGenerator: obstacle '" + option.prefab.name + "' is switched off because " + problem, this);
                continue;
            }

            usableObstacles.Add(option);
            widestObstacleHalfWidth = Mathf.Max(widestObstacleHalfWidth, halfWidth);
        }

        if (usableObstacles.Count == 0)
        {
            Debug.LogWarning("RooftopGenerator: no usable obstacles, so rooftops will have gaps only.", this);
            return;
        }

        string summary = "RooftopGenerator: " + usableObstacles.Count + " obstacle type(s) ready:";
        foreach (ObstacleOption option in usableObstacles)
        {
            string tierName = option.firstTier < tiers.Length ? tiers[option.firstTier].name : "tier " + option.firstTier;
            summary += " '" + option.prefab.name + "' (" + option.type + ", from '" + tierName + "')";
        }
        Debug.Log(summary, this);
    }

    /// <summary>How many obstacles the next rooftop gets (0 = none), using the tier's chance and maximum.</summary>
    private int ChooseObstacleCount(DifficultyTier tier, int tierIndex)
    {
        if (tier.maxObstaclesPerRooftop <= 0 || !AnyObstacleAllowed(tierIndex))
        {
            return 0;
        }

        if (UnityEngine.Random.value > tier.obstacleChance)
        {
            return 0;
        }

        return UnityEngine.Random.Range(1, tier.maxObstaclesPerRooftop + 1);
    }

    private bool AnyObstacleAllowed(int tierIndex)
    {
        foreach (ObstacleOption option in usableObstacles)
        {
            if (option.firstTier <= tierIndex)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Rooftop width needed for 'count' obstacles plus the clear areas at both ends.</summary>
    private float WidthNeededFor(int count)
    {
        return clearAfterLanding + clearBeforeEdge + 2f * widestObstacleHalfWidth + (count - 1) * obstacleSpacing + 0.5f;
    }

    private void PlaceObstacles(Transform rooftop, float left, float width, float surfaceY, int count, int tierIndex)
    {
        List<ObstacleOption> allowed = new List<ObstacleOption>();
        foreach (ObstacleOption option in usableObstacles)
        {
            if (option.firstTier <= tierIndex)
            {
                allowed.Add(option);
            }
        }

        if (allowed.Count == 0)
        {
            return;
        }

        // Usable stretch of roof for obstacle CENTRES. The obstacle's own half width is
        // included, so even its edge keeps the full clear distance from the rooftop edges.
        float firstX = left + clearAfterLanding + widestObstacleHalfWidth;
        float lastX = left + width - clearBeforeEdge - widestObstacleHalfWidth;
        if (lastX < firstX)
        {
            return;   // Should not happen: the rooftop was made wide enough.
        }

        int fit = 1 + Mathf.FloorToInt((lastX - firstX) / obstacleSpacing);
        count = Mathf.Min(count, fit);

        // Spread the obstacles out with at least 'obstacleSpacing' between them.
        float spare = (lastX - firstX) - (count - 1) * obstacleSpacing;
        float x = firstX + UnityEngine.Random.Range(0f, Mathf.Max(0f, spare));

        for (int i = 0; i < count; i++)
        {
            ObstacleOption option = PickObstacle(allowed);
            Vector3 position = new Vector3(x, surfaceY + option.heightAboveRooftop, 0f);
            GameObject obstacle = Instantiate(option.prefab, position, Quaternion.identity, rooftop);

            if (logGaps)
            {
                Debug.Log("RooftopGenerator: placed '" + option.prefab.name + "' at x " + x.ToString("0.0") +
                          " on '" + rooftop.name + "' (" + (i + 1) + " of " + count + ").", obstacle);
            }

            x += obstacleSpacing;
        }
    }

    /// <summary>Random obstacle, but not the same type twice in a row when there is a choice (more variety).</summary>
    private ObstacleOption PickObstacle(List<ObstacleOption> allowed)
    {
        ObstacleOption choice = allowed[UnityEngine.Random.Range(0, allowed.Count)];
        if (allowed.Count > 1 && choice == lastPlacedObstacle)
        {
            choice = allowed[(allowed.IndexOf(choice) + 1 + UnityEngine.Random.Range(0, allowed.Count - 1)) % allowed.Count];
        }

        lastPlacedObstacle = choice;
        return choice;
    }

    private void RemoveOldRooftops()
    {
        float removeBefore = cameraTransform.position.x - removeBehind;

        // Keep the rooftop the player would respawn on, and everything after it.
        if (checkpointManager != null && checkpointManager.isActiveAndEnabled)
        {
            removeBefore = Mathf.Min(removeBefore, checkpointManager.RespawnPosition.x);
        }

        // Rooftops are queued left to right, so we only ever need to look at the oldest one.
        while (rooftops.Count > 0 && rooftops.Peek().rightEdge < removeBefore)
        {
            Rooftop old = rooftops.Dequeue();
            if (old.root != null)
            {
                Destroy(old.root);
            }
        }
    }

    // ======================================================================
    // Defaults
    // ======================================================================

    /// <summary>
    /// Starting difficulty curve. Gaps start small and flat, then height changes and
    /// obstacles are added. The real maximum gap is always limited by the player's jump.
    /// </summary>
    public static DifficultyTier[] CreateDefaultTiers()
    {
        return new[]
        {
            new DifficultyTier
            {
                name = "Intro: small flat gaps", startDistance = 0f,
                minGap = 1.5f, maxGap = 2.5f, timingWindow = 0.35f,
                minRooftopWidth = 14f, maxRooftopWidth = 20f,
                maxHeightChange = 0f, obstacleChance = 0f, maxObstaclesPerRooftop = 0,
                anchorChance = 0.5f, swingGapChance = 0f, maxSwingGapWidth = 0f
            },
            new DifficultyTier
            {
                name = "Easy: wider gaps, small steps, single obstacles", startDistance = 150f,
                minGap = 2f, maxGap = 3.5f, timingWindow = 0.3f,
                minRooftopWidth = 12f, maxRooftopWidth = 18f,
                maxHeightChange = 1f, obstacleChance = 0.4f, maxObstaclesPerRooftop = 1,
                anchorChance = 0.3f, swingGapChance = 0.2f, maxSwingGapWidth = 8f
            },
            new DifficultyTier
            {
                name = "Medium: combinations", startDistance = 400f,
                minGap = 2.5f, maxGap = 4.5f, timingWindow = 0.22f,
                minRooftopWidth = 10f, maxRooftopWidth = 20f,
                maxHeightChange = 1.5f, obstacleChance = 0.6f, maxObstaclesPerRooftop = 2,
                anchorChance = 0.25f, swingGapChance = 0.3f, maxSwingGapWidth = 10f
            }
        };
    }

    // ======================================================================
    // Debug drawing
    // ======================================================================

    // Shows the generation and removal lines in the Scene view when selected.
    private void OnDrawGizmosSelected()
    {
        Transform cam = cameraTransform != null ? cameraTransform : (Camera.main != null ? Camera.main.transform : null);
        if (cam == null)
        {
            return;
        }

        Gizmos.color = Color.cyan;
        Vector3 ahead = new Vector3(cam.position.x + generateAhead, cam.position.y, 0f);
        Gizmos.DrawLine(ahead + Vector3.up * 10f, ahead + Vector3.down * 10f);

        Gizmos.color = Color.magenta;
        Vector3 behind = new Vector3(cam.position.x - removeBehind, cam.position.y, 0f);
        Gizmos.DrawLine(behind + Vector3.up * 10f, behind + Vector3.down * 10f);
    }
}
