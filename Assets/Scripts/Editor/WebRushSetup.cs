using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// WebRush - Editor setup tool (Milestones 1-4, including mobile controls)
///
/// This script only runs inside the Unity Editor (it lives in a folder called "Editor").
/// It adds a "WebRush" menu to the top menu bar with these items:
///
///   WebRush > 1. Apply Project Settings
///       Sets the product name, landscape orientation for mobile and the physics layers.
///
///   WebRush > 2. Build Prototype Scene
///       Creates placeholder sprites, prefabs and the MAIN scene
///       Assets/Scenes/WebRush_Main.unity: player, camera, parallax city background and
///       a RooftopGenerator that builds endless rooftops with gaps (Milestone 3).
///
///   WebRush > 3. Upgrade Player Prefab
///       Updates an EXISTING Player prefab without losing your Inspector changes:
///       moves the sprite onto a child called "Visual" (so it can squash while sliding)
///       and adds the PlayerInputHandler, WebSwing and WebAimIndicator components.
///       Safe to run more than once.
///
///   WebRush > 4. Build Movement Test Scene
///       Creates Assets/Scenes/WebRush_MovementTest.unity: the Milestone 2 flat floor with
///       a hurdle / overhead bar / long tunnel course, for testing jumping and sliding.
///
///   WebRush > 5. Build Swing Test Scene (Milestone 4)
///       Creates Assets/Scenes/WebRush_SwingTest.unity: fixed rooftops with wide gaps and web
///       anchors (single swings, a two-anchor chain, a blocked line of sight, an anchor over a
///       roof) for tuning web swinging before it goes into the endless level.
///
///   WebRush > 6. Add Mobile Controls to Open Scene (Milestone 4, stage 4C)
///       Adds the on-screen controls to the scene that is open now: floating Web aim
///       joystick (bottom-left), Jump and Slide buttons (bottom-right), plus an EventSystem.
///       Scenes built with menus 2, 4 and 5 get these controls automatically.
///
///   WebRush > 7. Connect Web Anchors to Rooftop Generator (Milestone 4, stage 4D)
///       For an EXISTING WebRush_Main: gives its Rooftop Generator the web anchor prefab and
///       the player's WebSwing, so it spawns anchors and swing gaps. (Menu 2 does this too.)
///
///   WebRush > 8. Add Checkpoints to Open Scene
///       For an EXISTING WebRush_Main: adds (or replaces) the spawn / checkpoint / respawn /
///       Game Over setup: Player Spawn Point, CheckpointManager, on-screen messages, lives,
///       respawn fade, Game Over screen with Restart, and checkpoint flags in the Rooftop
///       Generator. (Menu 2 does this too.)
///
///   WebRush > Open Prototype Scene / Open Movement Test Scene / Open Swing Test Scene
///       Opens those scenes.
///
/// Why a setup tool instead of a hand-made scene?
///   Scenes and prefabs are big auto-generated files. Generating them from code means
///   the setup is repeatable, easy to read and easy to rebuild if something breaks.
///
/// Safety rules this tool follows:
///   - Existing placeholder sprites are NEVER overwritten.
///   - An existing Player prefab is only ever ADDED to (missing parts), never replaced.
///     (Delete it yourself if you want the tool to regenerate it from scratch.)
///   - Existing obstacle prefabs are never overwritten.
///   - It asks before replacing an existing scene.
///   - It never touches SampleScene.
/// </summary>
public static class WebRushSetup
{
    // Where generated files go.
    private const string SpriteFolder = "Assets/Sprites/Placeholders";
    private const string PrefabFolder = "Assets/Prefabs";
    private const string PhysicsFolder = "Assets/Physics";
    private const string ObstaclePrefabFolder = PrefabFolder + "/Obstacles";
    private const string ScenePath = "Assets/Scenes/WebRush_Main.unity";
    private const string TestScenePath = "Assets/Scenes/WebRush_MovementTest.unity";
    private const string PlayerPrefabPath = PrefabFolder + "/Player.prefab";
    private const string HurdlePrefabPath = ObstaclePrefabFolder + "/Hurdle.prefab";
    private const string OverheadBarPrefabPath = ObstaclePrefabFolder + "/OverheadBar.prefab";
    private const string WebPrefabFolder = PrefabFolder + "/Web";
    private const string WebAnchorPrefabPath = WebPrefabFolder + "/WebAnchor.prefab";
    private const string SwingTestScenePath = "Assets/Scenes/WebRush_SwingTest.unity";
    private const string CheckpointPrefabPath = PrefabFolder + "/Checkpoint.prefab";

    // 32 pixels = 1 Unity unit for every placeholder sprite.
    private const int PixelsPerUnit = 32;

    // The movement test scene uses one long, flat test floor.
    private const float GroundLength = 300f;
    private const float GroundThickness = 2f;

    // Layer numbers. These match ProjectSettings/TagManager.asset.
    private const int GroundLayer = 6;
    private const int PlayerLayer = 7;
    private const int ObstacleLayer = 8;
    private const int WebAnchorLayer = 9;
    private const int CollectibleLayer = 10;
    private const int LevelTriggerLayer = 11;   // Gap triggers and checkpoint triggers (ignored by all movement/web checks).

    // ----------------------------------------------------------------------
    // Menu items
    // ----------------------------------------------------------------------

    [MenuItem("WebRush/1. Apply Project Settings", false, 1)]
    public static void ApplyProjectSettings()
    {
        PlayerSettings.productName = "WebRush";

        // Endless runners are played in landscape. Allow both landscape directions
        // so the game works whichever way the phone is held.
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;

        EnsureLayer(GroundLayer, "Ground");
        EnsureLayer(PlayerLayer, "Player");
        EnsureLayer(ObstacleLayer, "Obstacle");
        EnsureLayer(WebAnchorLayer, "WebAnchor");
        EnsureLayer(CollectibleLayer, "Collectible");
        EnsureLayer(LevelTriggerLayer, "LevelTrigger");

        AssetDatabase.SaveAssets();
        Debug.Log("WebRush: project settings applied (product name, landscape orientation, layers).");
    }

    [MenuItem("WebRush/2. Build Prototype Scene", false, 2)]
    public static void BuildPrototypeScene()
    {
        if (!PrepareNewScene(ScenePath))
        {
            return;
        }

        PlaceholderArt art = CreatePlaceholderArt();
        PhysicsMaterial2D noFriction = GetOrCreateNoFrictionMaterial();
        GameObject hurdlePrefab = GetOrCreateObstaclePrefab(HurdlePrefabPath, "Hurdle", art.obstacle, new Vector2(0.8f, 1f));
        GameObject barPrefab = GetOrCreateObstaclePrefab(OverheadBarPrefabPath, "Overhead Bar", art.obstacle, new Vector2(2f, 1f));
        GameObject anchorPrefab = GetOrCreateWebAnchorPrefab(art.anchor, art.support);   // Same prefab as the swing test scene.

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject player = CreatePlayer(art.player, noFriction);
        GameObject camera = CreateCamera(player.transform);
        RooftopGenerator generator = CreateRooftopGenerator(player, camera.transform, art, hurdlePrefab, barPrefab);
        ConnectWebAnchors(generator, anchorPrefab, player.GetComponent<WebSwing>());
        CheckpointManager checkpointManager = CreateCheckpointManager(player, camera);
        ConnectCheckpoints(generator, GetOrCreateCheckpointPrefab(art.support), checkpointManager);
        CreateMobileControls(player);
        CreateParallaxBackground(camera.transform, art.skyline);

        EditorSceneManager.SaveScene(scene, ScenePath);
        AddSceneToBuildSettings(ScenePath, 0);

        Selection.activeGameObject = player;
        Debug.Log("WebRush: endless rooftop scene built at " + ScenePath + ". Press Play to test.");
    }

    [MenuItem("WebRush/4. Build Movement Test Scene", false, 4)]
    public static void BuildMovementTestScene()
    {
        if (!PrepareNewScene(TestScenePath))
        {
            return;
        }

        PlaceholderArt art = CreatePlaceholderArt();
        PhysicsMaterial2D noFriction = GetOrCreateNoFrictionMaterial();

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject player = CreatePlayer(art.player, noFriction);
        CreateGround(art.ground);
        CreateBackground(art.building);
        CreateTestObstacles(art.obstacle);
        CreateCamera(player.transform);
        CreateMobileControls(player);

        EditorSceneManager.SaveScene(scene, TestScenePath);
        AddSceneToBuildSettings(TestScenePath, 1);

        Selection.activeGameObject = player;
        Debug.Log("WebRush: movement test scene built at " + TestScenePath + ". Press Play to test.");
    }

    /// <summary>Asks before replacing a scene, saves the open scene, applies settings and makes folders.</summary>
    private static bool PrepareNewScene(string scenePath)
    {
        if (File.Exists(scenePath))
        {
            bool rebuild = EditorUtility.DisplayDialog(
                "Rebuild scene?",
                scenePath + " already exists and will be replaced.\n\n" +
                "Your scripts, sprites and prefabs will NOT be changed.",
                "Rebuild", "Cancel");

            if (!rebuild)
            {
                return false;
            }
        }

        // Give the user a chance to save whatever scene is currently open.
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            return false;
        }

        ApplyProjectSettings();

        EnsureFolder(SpriteFolder);
        EnsureFolder(PrefabFolder);
        EnsureFolder(ObstaclePrefabFolder);
        EnsureFolder(WebPrefabFolder);
        EnsureFolder(PhysicsFolder);
        return true;
    }

    /// <summary>All placeholder sprites (simple coloured rectangles, NOT final artwork).</summary>
    private struct PlaceholderArt
    {
        public Sprite player, ground, building, obstacle, rooftop, edgeMarker, skyline, anchor, support;
    }

    private static PlaceholderArt CreatePlaceholderArt()
    {
        PlaceholderArt art;
        art.player = GetOrCreatePlaceholderSprite("Player_Placeholder", 32, 48,
            new Color(0.85f, 0.15f, 0.20f), new Color(0.35f, 0.05f, 0.08f), true);
        art.ground = GetOrCreatePlaceholderSprite("Ground_Placeholder", 32, 32,
            new Color(0.40f, 0.40f, 0.45f), new Color(0.22f, 0.22f, 0.25f), false);
        art.building = GetOrCreatePlaceholderSprite("Building_Placeholder", 32, 32,
            new Color(0.25f, 0.30f, 0.42f), new Color(0.18f, 0.21f, 0.30f), false);
        art.obstacle = GetOrCreatePlaceholderSprite("Obstacle_Placeholder", 32, 32,
            new Color(0.95f, 0.55f, 0.10f), new Color(0.45f, 0.22f, 0.02f), false);
        art.rooftop = GetOrCreatePlaceholderSprite("Rooftop_Placeholder", 32, 32,
            new Color(0.32f, 0.33f, 0.38f), new Color(0.20f, 0.20f, 0.24f), false);
        art.edgeMarker = GetOrCreateStripeSprite("EdgeMarker_Placeholder", 32, 16,
            new Color(1f, 0.85f, 0.1f), new Color(0.1f, 0.1f, 0.1f));
        art.skyline = GetOrCreatePlaceholderSprite("Skyline_Placeholder", 32, 32,
            new Color(0.85f, 0.88f, 0.95f), new Color(0.75f, 0.78f, 0.86f), false);
        art.anchor = GetOrCreatePlaceholderSprite("WebAnchor_Placeholder", 16, 16,
            Color.white, new Color(0.15f, 0.3f, 0.4f), false);
        art.support = GetOrCreatePlaceholderSprite("Support_Placeholder", 8, 32,
            new Color(0.22f, 0.24f, 0.28f), new Color(0.14f, 0.15f, 0.18f), false);
        return art;
    }

    [MenuItem("WebRush/5. Build Swing Test Scene", false, 5)]
    public static void BuildSwingTestScene()
    {
        if (!PrepareNewScene(SwingTestScenePath))
        {
            return;
        }

        PlaceholderArt art = CreatePlaceholderArt();
        PhysicsMaterial2D noFriction = GetOrCreateNoFrictionMaterial();
        GameObject anchorPrefab = GetOrCreateWebAnchorPrefab(art.anchor, art.support);

        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        GameObject player = CreatePlayer(art.player, noFriction);
        GameObject camera = CreateCamera(player.transform);
        CreateParallaxBackground(camera.transform, art.skyline);
        CreateMobileControls(player);

        // Fixed course (all roofs at height 0, buildings 30 units deep).
        // Design rule (found while tuning stage 4A): put a swing anchor above the MIDDLE of the
        // gap, about 6.5-7 units above the roofs. A pendulum swings symmetrically around the
        // anchor, so an anchor over the middle carries the player from one edge to the other.
        // An anchor close to the take-off edge leaves almost no downswing.
        Transform course = new GameObject("Swing Test Course").transform;

        // 1. Run-up, then a 9-unit gap with one anchor (too wide to jump: max jump about 5).
        CreateStaticRooftop(course, art, -10f, 30f, 0f, "Roof 1 (start)");
        PlaceAnchor(anchorPrefab, course, new Vector2(24.5f, 6.5f), "Anchor A (9-unit gap)");

        // 2. Roof with an anchor straight above it (tests attaching from the ground and
        //    letting go / auto-detaching after landing past the anchor).
        CreateStaticRooftop(course, art, 29f, 16f, 0f, "Roof 2");
        PlaceAnchor(anchorPrefab, course, new Vector2(38f, 5.5f), "Anchor B (over a roof)");

        // 3. An 11-unit gap with a slightly higher anchor.
        PlaceAnchor(anchorPrefab, course, new Vector2(50.5f, 7f), "Anchor C (11-unit gap)");
        CreateStaticRooftop(course, art, 56f, 16f, 0f, "Roof 3");

        // 4. An 18-unit gap that needs TWO swings in a row (chaining anchors).
        PlaceAnchor(anchorPrefab, course, new Vector2(76f, 6.5f), "Anchor D1 (chain, first)");
        PlaceAnchor(anchorPrefab, course, new Vector2(84.5f, 7f), "Anchor D2 (chain, second)");
        CreateStaticRooftop(course, art, 90f, 45f, 0f, "Roof 4 (long)");

        // 5. Line-of-sight test: a billboard (Ground layer, the player runs underneath it)
        //    hides Anchor E until the player has passed under it.
        //    Its bottom is 2 units up, so a standing player (1.5 tall) runs underneath.
        CreateBillboard(course, art.rooftop, new Vector2(111f, 5.5f), new Vector2(2f, 7f));
        PlaceAnchor(anchorPrefab, course, new Vector2(114f, 6f), "Anchor E (behind billboard)");

        // 6. One more 9-unit gap, then a long finishing roof.
        PlaceAnchor(anchorPrefab, course, new Vector2(139.5f, 6.5f), "Anchor F (9-unit gap)");
        CreateStaticRooftop(course, art, 144f, 80f, 0f, "Roof 5 (finish)");

        EditorSceneManager.SaveScene(scene, SwingTestScenePath);
        AddSceneToBuildSettings(SwingTestScenePath, 2);

        Selection.activeGameObject = player;
        Debug.Log("WebRush: swing test scene built at " + SwingTestScenePath + ". Press Play and use J (hold, release, press).");
    }

    [MenuItem("WebRush/6. Add Mobile Controls to Open Scene", false, 6)]
    public static void AddMobileControlsToOpenScene()
    {
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        if (player == null)
        {
            EditorUtility.DisplayDialog("WebRush", "No Player (PlayerController) found in the open scene.", "OK");
            return;
        }

        if (GameObject.Find("Mobile Controls") != null)
        {
            EditorUtility.DisplayDialog("WebRush",
                "This scene already has a 'Mobile Controls' object.\nDelete it first if you want to recreate the controls.", "OK");
            return;
        }

        // Make sure the player has the newest components (aim indicator etc.).
        if (File.Exists(PlayerPrefabPath) && PrefabUtility.IsPartOfPrefabInstance(player.gameObject))
        {
            UpgradePlayerPrefab();
        }
        else
        {
            UpgradePlayerObject(player.gameObject);
        }

        CreateMobileControls(player.gameObject);
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Debug.Log("WebRush: mobile controls added. Save the scene (Ctrl+S).");
    }

    [MenuItem("WebRush/7. Connect Web Anchors to Rooftop Generator", false, 7)]
    public static void ConnectWebAnchorsInOpenScene()
    {
        RooftopGenerator generator = Object.FindObjectOfType<RooftopGenerator>();
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        if (generator == null || player == null)
        {
            EditorUtility.DisplayDialog("WebRush",
                "Open WebRush_Main first: this scene has no Rooftop Generator or no Player.", "OK");
            return;
        }

        // The Player needs WebSwing (and the aim line) for anchors to be usable.
        if (File.Exists(PlayerPrefabPath) && PrefabUtility.IsPartOfPrefabInstance(player.gameObject))
        {
            UpgradePlayerPrefab();
        }
        else
        {
            UpgradePlayerObject(player.gameObject);
        }

        EnsureFolder(SpriteFolder);
        EnsureFolder(WebPrefabFolder);
        PlaceholderArt art = CreatePlaceholderArt();
        GameObject anchorPrefab = GetOrCreateWebAnchorPrefab(art.anchor, art.support);

        ConnectWebAnchors(generator, anchorPrefab, player.GetComponent<WebSwing>());
        int tiersFilled = FillDefaultAnchorChances(generator);
        EditorSceneManager.MarkSceneDirty(generator.gameObject.scene);
        if (tiersFilled > 0)
        {
            Debug.Log("WebRush: filled in default web-anchor chances for " + tiersFilled + " difficulty tier(s) " +
                      "that had none (scene made before web anchors existed).");
        }
        Selection.activeObject = generator;
        Debug.Log("WebRush: Rooftop Generator now spawns web anchors (prefab " + WebAnchorPrefabPath + "). Save the scene (Ctrl+S).");
    }

    [MenuItem("WebRush/8. Add Checkpoints to Open Scene", false, 8)]
    public static void AddCheckpointsToOpenScene()
    {
        RooftopGenerator generator = Object.FindObjectOfType<RooftopGenerator>();
        PlayerController player = Object.FindObjectOfType<PlayerController>();
        if (generator == null || player == null)
        {
            EditorUtility.DisplayDialog("WebRush",
                "Open WebRush_Main first: this scene has no Rooftop Generator or no Player.", "OK");
            return;
        }

        CheckpointManager existing = Object.FindObjectOfType<CheckpointManager>();
        if (existing != null)
        {
            bool replace = EditorUtility.DisplayDialog("WebRush",
                "This scene already has a Checkpoint Manager. Replace it (and its message, Game Over screen and " +
                "spawn point) with the latest version?", "Replace", "Cancel");
            if (!replace)
            {
                return;
            }

            // Remove the old setup so nothing is duplicated.
            foreach (string objectName in new[] { "Checkpoint Manager", "Checkpoint Message", "Game Over", "Player Spawn Point" })
            {
                GameObject old = GameObject.Find(objectName);
                if (old != null)
                {
                    Undo.DestroyObjectImmediate(old);
                }
            }
        }

        ApplyProjectSettings();   // Makes sure the LevelTrigger layer exists.
        Camera mainCamera = Camera.main;
        CheckpointManager manager = CreateCheckpointManager(player.gameObject, mainCamera != null ? mainCamera.gameObject : null);

        EnsureFolder(SpriteFolder);
        EnsureFolder(PrefabFolder);
        PlaceholderArt art = CreatePlaceholderArt();
        ConnectCheckpoints(generator, GetOrCreateCheckpointPrefab(art.support), manager);

        EditorSceneManager.MarkSceneDirty(generator.gameObject.scene);
        Selection.activeObject = manager;
        Debug.Log("WebRush: spawn point, checkpoints, respawn and Game Over added (checkpoint prefab " + CheckpointPrefabPath +
                  "). Make sure this scene is in File > Build Settings (needed for Restart), then save (Ctrl+S).");
    }

    [MenuItem("WebRush/Open Swing Test Scene", false, 22)]
    public static void OpenSwingTestScene()
    {
        if (!File.Exists(SwingTestScenePath))
        {
            EditorUtility.DisplayDialog("WebRush",
                "The swing test scene does not exist yet.\nUse WebRush > 5. Build Swing Test Scene first.", "OK");
            return;
        }

        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            EditorSceneManager.OpenScene(SwingTestScenePath);
        }
    }

    [MenuItem("WebRush/3. Upgrade Player Prefab", false, 3)]
    public static void UpgradePlayerPrefabMenu()
    {
        if (!File.Exists(PlayerPrefabPath))
        {
            EditorUtility.DisplayDialog("WebRush",
                "No Player prefab found at " + PlayerPrefabPath + ".\n" +
                "Use WebRush > 2. Build Prototype Scene instead; it creates an up-to-date player.", "OK");
            return;
        }

        bool changed = UpgradePlayerPrefab();
        Debug.Log(changed
            ? "WebRush: Player prefab upgraded (Visual child, PlayerInputHandler, WebSwing, WebAimIndicator)."
            : "WebRush: Player prefab was already up to date.");
    }

    [MenuItem("WebRush/Open Prototype Scene", false, 20)]
    public static void OpenPrototypeScene()
    {
        if (!File.Exists(ScenePath))
        {
            EditorUtility.DisplayDialog("WebRush",
                "The prototype scene does not exist yet.\nUse WebRush > 2. Build Prototype Scene first.", "OK");
            return;
        }

        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            EditorSceneManager.OpenScene(ScenePath);
        }
    }

    [MenuItem("WebRush/Open Movement Test Scene", false, 21)]
    public static void OpenMovementTestScene()
    {
        if (!File.Exists(TestScenePath))
        {
            EditorUtility.DisplayDialog("WebRush",
                "The movement test scene does not exist yet.\nUse WebRush > 4. Build Movement Test Scene first.", "OK");
            return;
        }

        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            EditorSceneManager.OpenScene(TestScenePath);
        }
    }

    // ----------------------------------------------------------------------
    // Scene objects
    // ----------------------------------------------------------------------

    /// <summary>
    /// Web anchor prefab: the WebAnchor component at the exact attach point, a diamond
    /// marker, and a thin support beam going up (as if hanging from a crane arm or frame).
    /// Created only if it does not exist yet.
    /// </summary>
    private static GameObject GetOrCreateWebAnchorPrefab(Sprite anchorSprite, Sprite supportSprite)
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(WebAnchorPrefabPath);
        if (existing != null)
        {
            return existing;
        }

        GameObject root = new GameObject("WebAnchor");
        root.layer = WebAnchorLayer;
        root.AddComponent<WebAnchor>();

        GameObject marker = new GameObject("Visual");
        marker.layer = WebAnchorLayer;
        marker.transform.SetParent(root.transform, false);
        marker.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);   // Square turned into a diamond.
        marker.transform.localScale = new Vector3(1.2f, 1.2f, 1f);
        SpriteRenderer markerRenderer = marker.AddComponent<SpriteRenderer>();
        markerRenderer.sprite = anchorSprite;
        markerRenderer.sortingOrder = 8;

        GameObject support = new GameObject("Support");
        support.layer = WebAnchorLayer;
        support.transform.SetParent(root.transform, false);
        support.transform.localPosition = new Vector3(0f, 4.25f, 0f);
        SpriteRenderer supportRenderer = support.AddComponent<SpriteRenderer>();
        supportRenderer.sprite = supportSprite;
        supportRenderer.drawMode = SpriteDrawMode.Tiled;
        supportRenderer.size = new Vector2(0.25f, 8f);
        supportRenderer.sortingOrder = 7;   // Decoration only: no collider, so it never blocks the rope.

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, WebAnchorPrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    private static void PlaceAnchor(GameObject prefab, Transform parent, Vector2 position, string objectName)
    {
        GameObject anchor = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        anchor.name = objectName;
        anchor.transform.position = position;
    }

    /// <summary>A fixed rooftop for test scenes, built like the generated ones (tall building, edge markers).</summary>
    private static void CreateStaticRooftop(Transform parent, PlaceholderArt art, float left, float width, float surfaceY, string objectName)
    {
        const float depth = 30f;

        GameObject rooftop = new GameObject(objectName);
        rooftop.layer = GroundLayer;
        rooftop.transform.SetParent(parent);
        rooftop.transform.position = new Vector3(left + width * 0.5f, surfaceY - depth * 0.5f, 0f);

        SpriteRenderer renderer = rooftop.AddComponent<SpriteRenderer>();
        renderer.sprite = art.rooftop;
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = new Vector2(width, depth);

        BoxCollider2D collider = rooftop.AddComponent<BoxCollider2D>();
        collider.size = new Vector2(width, depth);

        foreach (float x in new[] { left + 0.25f, left + width - 0.25f })
        {
            GameObject marker = new GameObject("Edge Marker");
            marker.transform.SetParent(rooftop.transform);
            marker.transform.position = new Vector3(x, surfaceY - 0.15f, 0f);
            SpriteRenderer markerRenderer = marker.AddComponent<SpriteRenderer>();
            markerRenderer.sprite = art.edgeMarker;
            markerRenderer.drawMode = SpriteDrawMode.Tiled;
            markerRenderer.size = new Vector2(0.5f, 0.3f);
            markerRenderer.sortingOrder = 1;
        }
    }

    /// <summary>A floating solid block (Ground layer) that the rope cannot pass through.</summary>
    private static void CreateBillboard(Transform parent, Sprite sprite, Vector2 centre, Vector2 size)
    {
        GameObject board = new GameObject("Billboard (blocks the web)");
        board.layer = GroundLayer;
        board.transform.SetParent(parent);
        board.transform.position = centre;

        SpriteRenderer renderer = board.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.color = new Color(0.7f, 0.5f, 0.8f);
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = size;
        renderer.sortingOrder = 2;

        BoxCollider2D collider = board.AddComponent<BoxCollider2D>();
        collider.size = size;
    }

    // ----------------------------------------------------------------------
    // Mobile controls (Milestone 4, stage 4C)
    // ----------------------------------------------------------------------

    /// <summary>
    /// On-screen controls for phones, scaled for any screen size by a Canvas Scaler
    /// (designed for 1920 x 1080 landscape):
    ///   - Web button, bottom-left: hold to show the floating aim joystick, drag to aim,
    ///     release to shoot; press while swinging to let go (WebAimJoystick).
    ///   - Jump button and Slide button, bottom-right (MobileActionButton).
    /// Also adds an EventSystem (needed for UI touches) if the scene has none.
    /// </summary>
    private static void CreateMobileControls(GameObject player)
    {
        EnsureFolder(SpriteFolder);
        Sprite circle = GetOrCreateCircleSprite("UI_Circle_Placeholder", 128, 0);
        Sprite ring = GetOrCreateCircleSprite("UI_Ring_Placeholder", 128, 10);

        if (Object.FindObjectOfType<EventSystem>() == null)
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        GameObject canvasObject = new GameObject("Mobile Controls",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(MobileControls));
        canvasObject.layer = LayerMask.NameToLayer("UI");

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        Transform root = canvasObject.transform;

        // --- Web button (bottom-left) with the floating joystick ---
        RectTransform webButton = CreateUIImage("Web Button", root, circle, new Color(1f, 1f, 1f, 0.28f),
            new Vector2(260f, 260f), new Vector2(0f, 0f), new Vector2(200f, 200f), true);
        CreateUILabel(webButton, "WEB", 46);
        WebAimJoystick joystick = webButton.gameObject.AddComponent<WebAimJoystick>();

        // --- Jump and Slide buttons (bottom-right) ---
        RectTransform jumpButton = CreateUIImage("Jump Button", root, circle, new Color(1f, 1f, 1f, 0.28f),
            new Vector2(240f, 240f), new Vector2(1f, 0f), new Vector2(-190f, 200f), true);
        CreateUILabel(jumpButton, "JUMP", 42);
        SetActionButton(jumpButton.gameObject.AddComponent<MobileActionButton>(), MobileActionButton.ButtonAction.Jump, player);

        RectTransform slideButton = CreateUIImage("Slide Button", root, circle, new Color(1f, 1f, 1f, 0.28f),
            new Vector2(200f, 200f), new Vector2(1f, 0f), new Vector2(-460f, 150f), true);
        CreateUILabel(slideButton, "SLIDE", 38);
        SetActionButton(slideButton.gameObject.AddComponent<MobileActionButton>(), MobileActionButton.ButtonAction.Slide, player);

        // --- Joystick visuals (hidden until the Web button is pressed; drawn on top; never block touches) ---
        RectTransform joystickBase = CreateUIImage("Web Joystick Base", root, ring, new Color(1f, 1f, 1f, 0.7f),
            new Vector2(260f, 260f), new Vector2(0.5f, 0.5f), Vector2.zero, false);
        RectTransform thumb = CreateUIImage("Thumb", joystickBase, circle, new Color(0.2f, 1f, 1f, 0.85f),
            new Vector2(110f, 110f), new Vector2(0.5f, 0.5f), Vector2.zero, false);
        joystickBase.gameObject.SetActive(false);

        SerializedObject joystickSettings = new SerializedObject(joystick);
        joystickSettings.FindProperty("webSwing").objectReferenceValue = player.GetComponent<WebSwing>();
        joystickSettings.FindProperty("joystickBase").objectReferenceValue = joystickBase;
        joystickSettings.FindProperty("thumb").objectReferenceValue = thumb;
        joystickSettings.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetActionButton(MobileActionButton button, MobileActionButton.ButtonAction action, GameObject player)
    {
        SerializedObject settings = new SerializedObject(button);
        settings.FindProperty("action").enumValueIndex = (int)action;
        settings.FindProperty("player").objectReferenceValue = player.GetComponent<PlayerController>();
        settings.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>A UI Image. Only images with receivesTouches = true can be pressed (and block screen gestures).</summary>
    private static RectTransform CreateUIImage(string objectName, Transform parent, Sprite sprite, Color colour,
                                               Vector2 size, Vector2 anchor, Vector2 anchoredPosition, bool receivesTouches)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        imageObject.layer = LayerMask.NameToLayer("UI");

        RectTransform rect = imageObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = anchoredPosition;

        Image image = imageObject.GetComponent<Image>();
        image.sprite = sprite;
        image.color = colour;
        image.preserveAspect = true;
        image.raycastTarget = receivesTouches;
        return rect;
    }

    private static void CreateUILabel(RectTransform parent, string label, int fontSize)
    {
        GameObject textObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
        textObject.layer = LayerMask.NameToLayer("UI");

        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        Text text = textObject.GetComponent<Text>();
        text.text = label;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");   // Unity 2022's built-in UI font.
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 1f, 1f, 0.9f);
        text.raycastTarget = false;   // The button image receives the touch, not the text.
    }

    /// <summary>
    /// Smooth white circle (thickness 0) or ring (thickness in pixels) for UI. Created once and reused.
    /// </summary>
    private static Sprite GetOrCreateCircleSprite(string name, int size, int ringThickness)
    {
        string path = SpriteFolder + "/" + name + ".png";

        if (!File.Exists(path))
        {
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[size * size];
            float centre = (size - 1) * 0.5f;
            float outer = size * 0.5f - 1f;
            float inner = ringThickness > 0 ? outer - ringThickness : -1f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - centre) * (x - centre) + (y - centre) * (y - centre));
                    // Soft 1-pixel edges for a clean look at any size.
                    float alpha = Mathf.Clamp01(outer - d + 0.5f);
                    if (inner > 0f)
                    {
                        alpha *= Mathf.Clamp01(d - inner + 0.5f);
                    }
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            AssetDatabase.ImportAsset(path);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.filterMode = FilterMode.Bilinear;   // Smooth edges (UI), unlike the pixel-art placeholders.
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>Creates the object that generates endless rooftops and gaps (Milestone 3).</summary>
    private static RooftopGenerator CreateRooftopGenerator(GameObject player, Transform camera, PlaceholderArt art,
                                                           GameObject hurdlePrefab, GameObject barPrefab)
    {
        GameObject generatorObject = new GameObject("Rooftop Generator");
        RooftopGenerator generator = generatorObject.AddComponent<RooftopGenerator>();

        SerializedObject serialized = new SerializedObject(generator);
        serialized.FindProperty("player").objectReferenceValue = player.GetComponent<PlayerController>();
        serialized.FindProperty("cameraTransform").objectReferenceValue = camera;
        serialized.FindProperty("rooftopSprite").objectReferenceValue = art.rooftop;
        serialized.FindProperty("edgeMarkerSprite").objectReferenceValue = art.edgeMarker;

        // Both obstacle types appear from tier 1 (Easy). Hurdle: 1 unit tall, standing on the roof
        // (centre 0.5 above it). Overhead bar: 1 unit thick with a 1-unit gap underneath (centre 1.5).
        SerializedProperty obstacles = serialized.FindProperty("obstacles");
        obstacles.arraySize = 2;
        SetObstacleOption(obstacles.GetArrayElementAtIndex(0), hurdlePrefab, RooftopGenerator.ObstacleType.JumpOver, 0.5f, 1);
        SetObstacleOption(obstacles.GetArrayElementAtIndex(1), barPrefab, RooftopGenerator.ObstacleType.SlideUnder, 1.5f, 1);

        serialized.ApplyModifiedPropertiesWithoutUndo();
        return generator;
    }

    /// <summary>
    /// Scenes built before stage 4D store their difficulty tiers without the anchor fields, so those
    /// load as 0 (no anchors). For every tier whose three anchor values are all 0, copy the default
    /// values for that tier position (Intro / Easy / Medium; later tiers use the last default).
    /// Tiers the developer already edited are left alone. Returns how many tiers were filled in.
    /// </summary>
    private static int FillDefaultAnchorChances(RooftopGenerator generator)
    {
        RooftopGenerator.DifficultyTier[] defaults = RooftopGenerator.CreateDefaultTiers();
        SerializedObject serialized = new SerializedObject(generator);
        SerializedProperty tiers = serialized.FindProperty("tiers");
        int filled = 0;

        for (int i = 0; i < tiers.arraySize; i++)
        {
            SerializedProperty tier = tiers.GetArrayElementAtIndex(i);
            SerializedProperty anchorChance = tier.FindPropertyRelative("anchorChance");
            SerializedProperty swingGapChance = tier.FindPropertyRelative("swingGapChance");
            SerializedProperty maxSwingGapWidth = tier.FindPropertyRelative("maxSwingGapWidth");

            if (anchorChance.floatValue > 0f || swingGapChance.floatValue > 0f || maxSwingGapWidth.floatValue > 0f)
            {
                continue;
            }

            RooftopGenerator.DifficultyTier source = defaults[Mathf.Min(i, defaults.Length - 1)];
            anchorChance.floatValue = source.anchorChance;
            swingGapChance.floatValue = source.swingGapChance;
            maxSwingGapWidth.floatValue = source.maxSwingGapWidth;
            filled++;
        }

        serialized.ApplyModifiedPropertiesWithoutUndo();
        return filled;
    }

    // ----------------------------------------------------------------------
    // Checkpoints
    // ----------------------------------------------------------------------

    /// <summary>
    /// Checkpoint flag prefab: the Checkpoint component at the flag's foot (on the roof surface),
    /// a pole and a flag (placeholder art, recoloured when activated). No colliders.
    /// Created only if it does not exist yet.
    /// </summary>
    private static GameObject GetOrCreateCheckpointPrefab(Sprite poleSprite)
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(CheckpointPrefabPath);
        if (existing != null)
        {
            return existing;
        }

        Sprite flagSprite = GetOrCreatePlaceholderSprite("Flag_Placeholder", 16, 12,
            Color.white, new Color(0.8f, 0.8f, 0.8f), false);

        GameObject root = new GameObject("Checkpoint");
        Checkpoint checkpoint = root.AddComponent<Checkpoint>();

        GameObject pole = new GameObject("Pole");
        pole.transform.SetParent(root.transform, false);
        pole.transform.localPosition = new Vector3(0f, 1.2f, 0f);
        SpriteRenderer poleRenderer = pole.AddComponent<SpriteRenderer>();
        poleRenderer.sprite = poleSprite;
        poleRenderer.drawMode = SpriteDrawMode.Tiled;
        poleRenderer.size = new Vector2(0.15f, 2.4f);
        poleRenderer.sortingOrder = 4;

        GameObject flag = new GameObject("Flag");
        flag.transform.SetParent(root.transform, false);
        flag.transform.localPosition = new Vector3(0.45f, 2.1f, 0f);
        SpriteRenderer flagRenderer = flag.AddComponent<SpriteRenderer>();
        flagRenderer.sprite = flagSprite;
        flagRenderer.drawMode = SpriteDrawMode.Tiled;
        flagRenderer.size = new Vector2(0.9f, 0.55f);
        flagRenderer.sortingOrder = 5;

        SerializedObject settings = new SerializedObject(checkpoint);
        settings.FindProperty("flag").objectReferenceValue = flagRenderer;
        settings.ApplyModifiedPropertiesWithoutUndo();

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, CheckpointPrefabPath);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>
    /// The spawn / checkpoint / respawn / Game Over setup:
    ///   - "Player Spawn Point" at the player's start position (on the start rooftop);
    ///   - "Checkpoint Manager";
    ///   - "Checkpoint Message" canvas: message text, lives text and the full-screen respawn fade.
    ///     It has no raycaster and Raycast Target is off, so it never blocks touches;
    ///   - "Game Over" canvas (with a raycaster): hidden panel with summary text and RESTART button.
    /// Also makes sure an EventSystem exists (needed for the Restart button).
    /// </summary>
    private static CheckpointManager CreateCheckpointManager(GameObject player, GameObject camera)
    {
        if (Object.FindObjectOfType<EventSystem>() == null)
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        // --- Initial spawn point ---
        GameObject spawn = new GameObject("Player Spawn Point", typeof(SpawnPoint));
        spawn.transform.position = player.transform.position;

        GameObject managerObject = new GameObject("Checkpoint Manager");
        CheckpointManager manager = managerObject.AddComponent<CheckpointManager>();

        // --- Messages, lives and fade (never block touches) ---
        Transform hud = CreateOverlayCanvas("Checkpoint Message", 20, false);
        RectTransform fade = CreateUIImage("Respawn Fade", hud, null, new Color(0f, 0f, 0f, 0f),
            Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, false);
        fade.anchorMin = Vector2.zero;
        fade.anchorMax = Vector2.one;
        fade.offsetMin = Vector2.zero;
        fade.offsetMax = Vector2.zero;
        fade.GetComponent<Image>().preserveAspect = false;
        fade.gameObject.SetActive(false);

        Text message = CreateHudText("Message", hud, "CHECKPOINT SAVED", 64, new Color(0.3f, 1f, 0.45f, 1f),
            new Vector2(0.5f, 1f), new Vector2(0f, -110f), new Vector2(1000f, 120f), TextAnchor.MiddleCenter);
        message.gameObject.SetActive(false);

        Text lives = CreateHudText("Lives", hud, "LIVES 3", 44, new Color(1f, 1f, 1f, 0.9f),
            new Vector2(0f, 1f), new Vector2(170f, -60f), new Vector2(300f, 80f), TextAnchor.MiddleLeft);

        // --- Game Over screen (receives clicks/touches) ---
        Transform gameOverCanvas = CreateOverlayCanvas("Game Over", 30, true);
        GameOverScreen gameOver = gameOverCanvas.gameObject.AddComponent<GameOverScreen>();

        RectTransform panel = CreateUIImage("Panel", gameOverCanvas, null, new Color(0f, 0f, 0f, 0.75f),
            Vector2.zero, new Vector2(0.5f, 0.5f), Vector2.zero, true);   // Full screen: blocks touches to the game.
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.one;
        panel.offsetMin = Vector2.zero;
        panel.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().preserveAspect = false;

        CreateHudText("Title", panel, "GAME OVER", 110, new Color(1f, 0.35f, 0.35f, 1f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, 250f), new Vector2(1200f, 160f), TextAnchor.MiddleCenter);
        Text summary = CreateHudText("Summary", panel, "Distance: 0\nCheckpoints: 0", 48, Color.white,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1000f, 160f), TextAnchor.MiddleCenter);

        RectTransform buttonRect = CreateUIImage("Restart Button", panel, null, new Color(0.2f, 0.8f, 1f, 1f),
            new Vector2(460f, 140f), new Vector2(0.5f, 0.5f), new Vector2(0f, -160f), true);
        buttonRect.GetComponent<Image>().preserveAspect = false;
        Button button = buttonRect.gameObject.AddComponent<Button>();
        button.targetGraphic = buttonRect.GetComponent<Image>();
        CreateUILabel(buttonRect, "RESTART", 56);
        CreateHudText("Hint", panel, "Tap / click RESTART, or press R or Enter", 34, new Color(1f, 1f, 1f, 0.7f),
            new Vector2(0.5f, 0.5f), new Vector2(0f, -290f), new Vector2(1200f, 80f), TextAnchor.MiddleCenter);
        panel.gameObject.SetActive(false);

        SerializedObject gameOverSettings = new SerializedObject(gameOver);
        gameOverSettings.FindProperty("panel").objectReferenceValue = panel.gameObject;
        gameOverSettings.FindProperty("summaryText").objectReferenceValue = summary;
        gameOverSettings.FindProperty("restartButton").objectReferenceValue = button;
        gameOverSettings.ApplyModifiedPropertiesWithoutUndo();

        SerializedObject settings = new SerializedObject(manager);
        settings.FindProperty("player").objectReferenceValue = player.GetComponent<PlayerController>();
        settings.FindProperty("webSwing").objectReferenceValue = player.GetComponent<WebSwing>();
        settings.FindProperty("cameraFollow").objectReferenceValue = camera != null ? camera.GetComponent<CameraFollow>() : null;
        settings.FindProperty("spawnPoint").objectReferenceValue = spawn.transform;
        settings.FindProperty("messageText").objectReferenceValue = message;
        settings.FindProperty("livesText").objectReferenceValue = lives;
        settings.FindProperty("fadeImage").objectReferenceValue = fade.GetComponent<Image>();
        settings.FindProperty("gameOverScreen").objectReferenceValue = gameOver;
        settings.FindProperty("solidLayers").intValue = (1 << GroundLayer) | (1 << ObstacleLayer);
        settings.ApplyModifiedPropertiesWithoutUndo();
        return manager;
    }

    /// <summary>A screen-space canvas scaled for 1920 x 1080. 'receivesInput' adds a GraphicRaycaster.</summary>
    private static Transform CreateOverlayCanvas(string objectName, int sortingOrder, bool receivesInput)
    {
        GameObject canvasObject = receivesInput
            ? new GameObject(objectName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))
            : new GameObject(objectName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        canvasObject.layer = LayerMask.NameToLayer("UI");

        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;
        return canvasObject.transform;
    }

    private static Text CreateHudText(string objectName, Transform parent, string content, int fontSize, Color colour,
                                      Vector2 anchor, Vector2 anchoredPosition, Vector2 size, TextAnchor alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        textObject.layer = LayerMask.NameToLayer("UI");
        RectTransform rect = textObject.GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = anchoredPosition;
        rect.sizeDelta = size;

        Text text = textObject.GetComponent<Text>();
        text.text = content;
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = fontSize;
        text.fontStyle = FontStyle.Bold;
        text.alignment = alignment;
        text.color = colour;
        text.raycastTarget = false;
        return text;
    }

    /// <summary>Gives the Rooftop Generator the checkpoint prefab and the CheckpointManager.</summary>
    private static void ConnectCheckpoints(RooftopGenerator generator, GameObject checkpointPrefab, CheckpointManager manager)
    {
        SerializedObject serialized = new SerializedObject(generator);
        serialized.FindProperty("checkpointPrefab").objectReferenceValue = checkpointPrefab;
        serialized.FindProperty("checkpointManager").objectReferenceValue = manager;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Gives the Rooftop Generator the web anchor prefab and the player's WebSwing (Milestone 4).</summary>
    private static void ConnectWebAnchors(RooftopGenerator generator, GameObject anchorPrefab, WebSwing webSwing)
    {
        SerializedObject serialized = new SerializedObject(generator);
        serialized.FindProperty("webAnchorPrefab").objectReferenceValue = anchorPrefab;
        serialized.FindProperty("webSwing").objectReferenceValue = webSwing;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetObstacleOption(SerializedProperty option, GameObject prefab,
                                          RooftopGenerator.ObstacleType type, float heightAboveRooftop, int firstTier)
    {
        option.FindPropertyRelative("prefab").objectReferenceValue = prefab;
        option.FindPropertyRelative("type").enumValueIndex = (int)type;
        option.FindPropertyRelative("heightAboveRooftop").floatValue = heightAboveRooftop;
        option.FindPropertyRelative("firstTier").intValue = firstTier;
    }

    /// <summary>Creates an obstacle prefab (orange block on the Obstacle layer) if it does not exist yet.</summary>
    private static GameObject GetOrCreateObstaclePrefab(string path, string objectName, Sprite sprite, Vector2 size)
    {
        GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null)
        {
            return existing;
        }

        GameObject temp = new GameObject(objectName);
        temp.layer = ObstacleLayer;

        SpriteRenderer renderer = temp.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = size;
        renderer.sortingOrder = 5;

        BoxCollider2D collider = temp.AddComponent<BoxCollider2D>();
        collider.size = size;

        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(temp, path);
        Object.DestroyImmediate(temp);
        return prefab;
    }

    /// <summary>
    /// Two looping background layers of city buildings. The far layer moves almost with the
    /// camera (looks distant); the near layer moves more slowly (looks closer). The sky is the
    /// camera background colour.
    /// </summary>
    private static void CreateParallaxBackground(Transform camera, Sprite skylineSprite)
    {
        GameObject background = new GameObject("Parallax Background");
        CreateParallaxLayer(background.transform, "Far Skyline", camera, skylineSprite,
            new Color(0.62f, 0.70f, 0.82f), 0.85f, 0.9f, -30, 6f, 13f, 1);
        CreateParallaxLayer(background.transform, "Near Skyline", camera, skylineSprite,
            new Color(0.38f, 0.45f, 0.60f), 0.55f, 0.75f, -20, 3f, 8f, 2);
    }

    private static void CreateParallaxLayer(Transform parent, string layerName, Transform camera, Sprite sprite,
                                            Color colour, float followFactor, float verticalFollow, int sortingOrder,
                                            float minHeight, float maxHeight, int seed)
    {
        const float tileWidth = 40f;      // The building pattern repeats every 40 units.
        const float depthBelow = 40f;     // Buildings reach far down so falling never shows their bottom quickly.

        GameObject layer = new GameObject(layerName);
        layer.transform.SetParent(parent);
        layer.transform.position = new Vector3(camera.position.x, 0f, 0f);

        ParallaxLayer parallax = layer.AddComponent<ParallaxLayer>();
        SerializedObject serialized = new SerializedObject(parallax);
        serialized.FindProperty("cameraTransform").objectReferenceValue = camera;
        serialized.FindProperty("followFactor").floatValue = followFactor;
        serialized.FindProperty("verticalFollowFactor").floatValue = verticalFollow;
        serialized.FindProperty("tileWidth").floatValue = tileWidth;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // Make one 40-unit pattern of buildings, then copy it three times side by side
        // (left, middle, right) so the camera always sees buildings while the layer loops.
        System.Random random = new System.Random(seed);
        List<Vector2> pattern = new List<Vector2>();   // x = width, y = height
        List<float> positions = new List<float>();
        float x = 0f;
        while (true)
        {
            float width = 2f + (float)random.NextDouble() * 3f;
            float spacing = 0.3f + (float)random.NextDouble() * 1.2f;
            if (x + width > tileWidth)
            {
                break;
            }

            float height = minHeight + (float)random.NextDouble() * (maxHeight - minHeight);
            pattern.Add(new Vector2(width, height));
            positions.Add(x);
            x += width + spacing;
        }

        for (int copy = -1; copy <= 1; copy++)
        {
            for (int i = 0; i < pattern.Count; i++)
            {
                float width = pattern[i].x;
                float height = pattern[i].y;
                float totalHeight = height + depthBelow;

                GameObject building = new GameObject("Building");
                building.transform.SetParent(layer.transform, false);
                building.transform.localPosition = new Vector3(
                    copy * tileWidth + positions[i] + width * 0.5f, height - totalHeight * 0.5f, 0f);

                SpriteRenderer renderer = building.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.color = colour;
                renderer.drawMode = SpriteDrawMode.Tiled;
                renderer.size = new Vector2(width, totalHeight);
                renderer.sortingOrder = sortingOrder;
            }
        }
    }

    private static GameObject CreatePlayer(Sprite sprite, PhysicsMaterial2D noFriction)
    {
        Vector3 spawnPosition = new Vector3(0f, 1f, 0f);

        // If the prefab already exists, use it so we keep any changes the user made.
        // It is upgraded first, in case it was made before Milestone 2.
        GameObject existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if (existingPrefab != null)
        {
            UpgradePlayerPrefab();
            existingPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(existingPrefab);
            instance.transform.position = spawnPosition;
            return instance;
        }

        GameObject player = new GameObject("Player");
        player.layer = PlayerLayer;
        player.transform.position = spawnPosition;

        SpriteRenderer renderer = player.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingOrder = 10;

        Rigidbody2D body = player.AddComponent<Rigidbody2D>();
        body.gravityScale = 3f;                     // Heavier than default = less floaty.
        body.freezeRotation = true;                 // Never tip over.
        body.interpolation = RigidbodyInterpolation2D.Interpolate;              // Smooth on screen.
        body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;      // No tunnelling at speed.

        BoxCollider2D collider = player.AddComponent<BoxCollider2D>();
        collider.size = sprite.bounds.size;         // 1 x 1.5 units.
        collider.sharedMaterial = noFriction;       // Stops the player sticking to walls.

        PlayerController controller = player.AddComponent<PlayerController>();

        // Private [SerializeField] fields are set through SerializedObject.
        SerializedObject serialized = new SerializedObject(controller);
        serialized.FindProperty("groundLayer").intValue = 1 << GroundLayer;
        serialized.FindProperty("solidLayers").intValue = (1 << GroundLayer) | (1 << ObstacleLayer);
        serialized.ApplyModifiedPropertiesWithoutUndo();

        // Milestone 2 parts: move the sprite to a "Visual" child and add input handling.
        // (The same code upgrades old prefabs, so new and upgraded players are identical.)
        UpgradePlayerObject(player);

        // Save as a prefab and keep the scene object linked to it.
        // IMPORTANT: SaveAsPrefabAssetAndConnect returns the prefab ASSET (in the Project
        // window), not the object in the scene. We must return the scene object, otherwise
        // the camera would follow the asset, which never moves (bug fixed after Milestone 1).
        PrefabUtility.SaveAsPrefabAssetAndConnect(player, PlayerPrefabPath, InteractionMode.AutomatedAction);
        return player;
    }

    /// <summary>Opens the Player prefab, adds anything missing for Milestone 2 and saves it.</summary>
    private static bool UpgradePlayerPrefab()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
        try
        {
            bool changed = UpgradePlayerObject(root);
            if (changed)
            {
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
            }
            return changed;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>
    /// Adds the Milestone 2 parts to a player object if they are missing:
    ///   1. A child called "Visual" that holds the SpriteRenderer. The root keeps the
    ///      physics (Rigidbody2D + collider), so the sprite can be squashed during a
    ///      slide without changing the physics shape by accident.
    ///   2. The PlayerInputHandler component (reads touch + keyboard).
    ///   3. PlayerController's "Visual" field pointing at that child.
    /// Existing settings are kept. Returns true if anything changed.
    /// </summary>
    private static bool UpgradePlayerObject(GameObject root)
    {
        bool changed = false;

        Transform visual = root.transform.Find("Visual");
        if (visual == null)
        {
            GameObject visualObject = new GameObject("Visual");
            visualObject.layer = root.layer;
            visualObject.transform.SetParent(root.transform, false);
            visual = visualObject.transform;
            changed = true;
        }

        // Move the sprite from the root to the child (copying all its settings).
        SpriteRenderer rootRenderer = root.GetComponent<SpriteRenderer>();
        if (rootRenderer != null)
        {
            SpriteRenderer childRenderer = visual.GetComponent<SpriteRenderer>();
            if (childRenderer == null)
            {
                childRenderer = visual.gameObject.AddComponent<SpriteRenderer>();
            }

            childRenderer.sprite = rootRenderer.sprite;
            childRenderer.color = rootRenderer.color;
            childRenderer.flipX = rootRenderer.flipX;
            childRenderer.flipY = rootRenderer.flipY;
            childRenderer.sharedMaterial = rootRenderer.sharedMaterial;
            childRenderer.sortingLayerID = rootRenderer.sortingLayerID;
            childRenderer.sortingOrder = rootRenderer.sortingOrder;
            childRenderer.drawMode = rootRenderer.drawMode;
            childRenderer.size = rootRenderer.size;

            Object.DestroyImmediate(rootRenderer);
            changed = true;
        }

        if (root.GetComponent<PlayerInputHandler>() == null)
        {
            root.AddComponent<PlayerInputHandler>();
            changed = true;
        }

        // Milestone 4: web swinging. The rope joint itself is created by WebSwing at runtime.
        if (root.GetComponent<WebSwing>() == null)
        {
            WebSwing web = root.AddComponent<WebSwing>();
            SerializedObject webSettings = new SerializedObject(web);
            webSettings.FindProperty("blockingLayers").intValue = (1 << GroundLayer) | (1 << ObstacleLayer);
            webSettings.ApplyModifiedPropertiesWithoutUndo();
            changed = true;
        }

        // Aim line and target ring shown while aiming (joystick or J key).
        if (root.GetComponent<WebAimIndicator>() == null)
        {
            root.AddComponent<WebAimIndicator>();
            changed = true;
        }

        PlayerController controller = root.GetComponent<PlayerController>();
        if (controller != null)
        {
            SerializedObject serialized = new SerializedObject(controller);
            SerializedProperty visualField = serialized.FindProperty("visual");
            if (visualField != null && visualField.objectReferenceValue == null)
            {
                visualField.objectReferenceValue = visual;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>
    /// Milestone 2 test course: orange blocks on the Obstacle layer, repeated along the floor.
    ///   - Hurdle:      1 unit high  -> JUMP over it.
    ///   - Overhead bar: gap of 1 unit under it -> SLIDE under it (standing player is 1.5 tall).
    ///   - Long tunnel: 10 units long with a 1-unit gap -> longer than one slide, so it tests
    ///                  that the player cannot stand up inside it.
    /// These are temporary test objects; real obstacles and chunks come in Milestone 3.
    /// </summary>
    private static void CreateTestObstacles(Sprite sprite)
    {
        GameObject parent = new GameObject("TestObstacles (Milestone 2)");

        const float gapUnderBar = 1.0f;   // Bigger than slide height (0.75), smaller than standing height (1.5).
        const float barThickness = 1.0f;
        int pattern = 0;

        for (float x = 20f; x < GroundLength - 40f; x += 25f)
        {
            switch (pattern % 3)
            {
                case 0:
                    CreateObstacleBlock(parent.transform, "Hurdle (jump)", sprite,
                        new Vector2(x, 0.5f), new Vector2(0.8f, 1f));
                    break;
                case 1:
                    CreateObstacleBlock(parent.transform, "Overhead Bar (slide)", sprite,
                        new Vector2(x, gapUnderBar + barThickness * 0.5f), new Vector2(2f, barThickness));
                    break;
                default:
                    CreateObstacleBlock(parent.transform, "Long Tunnel (slide, stay down)", sprite,
                        new Vector2(x + 5f, gapUnderBar + barThickness * 0.5f), new Vector2(10f, barThickness));
                    break;
            }

            pattern++;
        }
    }

    private static void CreateObstacleBlock(Transform parent, string name, Sprite sprite, Vector2 centre, Vector2 size)
    {
        GameObject block = new GameObject(name);
        block.layer = ObstacleLayer;
        block.transform.SetParent(parent);
        block.transform.position = centre;

        SpriteRenderer renderer = block.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.drawMode = SpriteDrawMode.Tiled;
        renderer.size = size;
        renderer.sortingOrder = 5;

        BoxCollider2D collider = block.AddComponent<BoxCollider2D>();
        collider.size = size;
    }

    private static void CreateGround(Sprite sprite)
    {
        GameObject ground = new GameObject("Ground");
        ground.layer = GroundLayer;

        // Top surface of the ground sits at y = 0. It starts a little behind the player.
        float startX = -10f;
        ground.transform.position = new Vector3(startX + GroundLength * 0.5f, -GroundThickness * 0.5f, 0f);

        SpriteRenderer renderer = ground.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.drawMode = SpriteDrawMode.Tiled;  // Repeats the 1x1 tile instead of stretching it.
        renderer.size = new Vector2(GroundLength, GroundThickness);
        renderer.sortingOrder = 0;

        BoxCollider2D collider = ground.AddComponent<BoxCollider2D>();
        collider.size = new Vector2(GroundLength, GroundThickness);
    }

    private static void CreateBackground(Sprite sprite)
    {
        // Simple building silhouettes so the player can SEE that they are moving.
        // No colliders: purely decoration. Parallax scrolling comes in Milestone 3.
        GameObject parent = new GameObject("Background");

        // A fixed seed gives the same "random" skyline every time the scene is rebuilt.
        System.Random random = new System.Random(42);

        for (float x = -10f; x < GroundLength; x += 4f)
        {
            float width = 2f + (float)random.NextDouble() * 1.5f;   // 2 - 3.5 units
            float height = 3f + (float)random.NextDouble() * 6f;    // 3 - 9 units

            GameObject building = new GameObject("Building");
            building.transform.SetParent(parent.transform);
            building.transform.position = new Vector3(x, height * 0.5f, 0f);

            SpriteRenderer renderer = building.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            renderer.drawMode = SpriteDrawMode.Tiled;
            renderer.size = new Vector2(width, height);
            renderer.sortingOrder = -10;  // Behind everything else.
        }
    }

    private static GameObject CreateCamera(Transform player)
    {
        GameObject cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";
        cameraObject.transform.position = new Vector3(4f, 2.75f, -10f);

        Camera camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true;
        camera.orthographicSize = 5f;                 // Shows 10 units of height.
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.55f, 0.70f, 0.85f);  // Placeholder sky colour.

        cameraObject.AddComponent<AudioListener>();

        CameraFollow follow = cameraObject.AddComponent<CameraFollow>();
        SerializedObject serialized = new SerializedObject(follow);
        serialized.FindProperty("target").objectReferenceValue = player;
        serialized.ApplyModifiedPropertiesWithoutUndo();

        return cameraObject;
    }

    // ----------------------------------------------------------------------
    // Helpers
    // ----------------------------------------------------------------------

    /// <summary>
    /// Creates a simple rectangle sprite with a border and saves it as a PNG.
    /// If the PNG already exists it is reused (so replacing it with real art is safe).
    /// </summary>
    private static Sprite GetOrCreatePlaceholderSprite(string name, int width, int height,
                                                       Color fill, Color border, bool markFront)
    {
        string path = SpriteFolder + "/" + name + ".png";

        if (!File.Exists(path))
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    bool isBorder = x < 2 || y < 2 || x >= width - 2 || y >= height - 2;
                    Color colour = isBorder ? border : fill;

                    // A white "visor" stripe on the right side shows which way the player faces.
                    if (markFront && x >= width - 12 && x < width - 3 && y >= height - 16 && y < height - 10)
                    {
                        colour = Color.white;
                    }

                    pixels[y * width + x] = colour;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            ConfigureSpriteImport(path);
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    /// <summary>Imports a generated PNG as a crisp, tileable sprite at 32 pixels per unit.</summary>
    private static void ConfigureSpriteImport(string path)
    {
        AssetDatabase.ImportAsset(path);

        TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spritePixelsPerUnit = PixelsPerUnit;
        importer.filterMode = FilterMode.Point;                       // Crisp pixels.
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.mipmapEnabled = false;

        // "Full Rect" mesh is required for Tiled draw mode to work without warnings.
        TextureImporterSettings settings = new TextureImporterSettings();
        importer.ReadTextureSettings(settings);
        settings.spriteMeshType = SpriteMeshType.FullRect;
        importer.SetTextureSettings(settings);

        importer.SaveAndReimport();
    }

    /// <summary>Diagonal warning stripes (used to mark rooftop edges). Reused if it already exists.</summary>
    private static Sprite GetOrCreateStripeSprite(string name, int width, int height, Color colourA, Color colourB)
    {
        string path = SpriteFolder + "/" + name + ".png";

        if (!File.Exists(path))
        {
            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color[] pixels = new Color[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // Stripes 8 pixels wide, slanted by adding y to x.
                    bool stripeA = ((x + y) / 8) % 2 == 0;
                    pixels[y * width + x] = stripeA ? colourA : colourB;
                }
            }

            texture.SetPixels(pixels);
            texture.Apply();
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);

            ConfigureSpriteImport(path);
        }

        return AssetDatabase.LoadAssetAtPath<Sprite>(path);
    }

    private static PhysicsMaterial2D GetOrCreateNoFrictionMaterial()
    {
        string path = PhysicsFolder + "/PlayerNoFriction.physicsMaterial2D";
        PhysicsMaterial2D material = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(path);

        if (material == null)
        {
            material = new PhysicsMaterial2D("PlayerNoFriction") { friction = 0f, bounciness = 0f };
            AssetDatabase.CreateAsset(material, path);
        }

        return material;
    }

    /// <summary>Creates a folder (and its parents) inside Assets if it does not exist.</summary>
    private static void EnsureFolder(string folderPath)
    {
        if (AssetDatabase.IsValidFolder(folderPath))
        {
            return;
        }

        string parent = Path.GetDirectoryName(folderPath).Replace('\\', '/');
        string child = Path.GetFileName(folderPath);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, child);
    }

    /// <summary>Names a user layer if that slot is empty. Never renames a layer that is in use.</summary>
    private static void EnsureLayer(int index, string layerName)
    {
        Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0)
        {
            Debug.LogError("WebRush: could not open TagManager.asset to set layers.");
            return;
        }

        SerializedObject tagManager = new SerializedObject(assets[0]);
        SerializedProperty layer = tagManager.FindProperty("layers").GetArrayElementAtIndex(index);

        if (layer.stringValue == layerName)
        {
            return;
        }

        if (!string.IsNullOrEmpty(layer.stringValue))
        {
            Debug.LogWarning("WebRush: layer " + index + " is already called '" + layer.stringValue +
                             "'. Expected '" + layerName + "'. It was not changed.");
            return;
        }

        layer.stringValue = layerName;
        tagManager.ApplyModifiedPropertiesWithoutUndo();
    }

    /// <summary>Adds the scene to File > Build Settings. Index 0 is the scene that loads when the game starts.</summary>
    private static void AddSceneToBuildSettings(string scenePath, int preferredIndex)
    {
        List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        scenes.RemoveAll(s => s.path == scenePath);
        scenes.Insert(Mathf.Clamp(preferredIndex, 0, scenes.Count), new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }
}
