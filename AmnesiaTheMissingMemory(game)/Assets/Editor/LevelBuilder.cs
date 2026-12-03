using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// builds the levels (the night and day scene of a level get the same layout):
//  - the player spawns in the bottom left corner, the camp is in another corner
//  - a sign at the spawn says "camping spot this way"
//  - a winding route to the camp with no trees on it (the markings are a texture on the trees)
//  - a camp with 2 tents and a campfire (burning at night, burnt out in the day)
//  - moves the victim / body to the fire and the collectible next to a tent
//  - level 1: the knife is stuck in a tree by the camp
//  - level 2: an axe stuck in a stump by the camp, with a second person chopping wood there
//  - day: a police car (placeholder) parked next to the spawn
//  - night: short view distance and thick dark fog for that old horror game feel
//  - a pine forest made from the 2 pine models already in the scene, with a wall of pines around the edge
//    and invisible walls behind it so you can't walk off the map
// run it from the Tools menu. running it again rebuilds it all.
// everything it makes goes inside the "Level Generated" object.
public static class LevelBuilder
{
    // ---- the levels ----

    struct Level
    {
        public string name;
        public string[] scenes;
        public Vector2 campCorner; // (-1 or 1, -1 or 1): left/right, bottom/top
        public int seed;           // same number = same layout every time
        public bool axeAndStump;   // false = knife in a tree, true = axe in a stump + a second person chopping wood
    }

    static readonly Level Level1 = new Level
    {
        name = "Level 1",
        scenes = new[] { "Assets/Scenes/Level1(night).unity", "Assets/Scenes/Level1(day).unity" },
        campCorner = new Vector2(1, 1), // top right
        seed = 1234,
    };

    static readonly Level Level2 = new Level
    {
        name = "Level 2",
        scenes = new[] { "Assets/Scenes/Level2(night).unity", "Assets/Scenes/Level2(day).unity" },
        campCorner = new Vector2(1, -1), // bottom right
        seed = 5678,
        axeAndStump = true,
    };

    static readonly Vector2 SpawnCorner = new Vector2(-1, -1); // bottom left in every level

    // ---- settings ----

    const string GeneratedName = "Level Generated";
    const float GroundSize = 100f;       // every level's ground gets this big (meters)

    const float CornerMargin = 14f;      // how far from the edge the spawn and camp are
    const float RouteWiggle = 7f;        // how much the route bends left and right
    const float RouteClearWidth = 3.5f;  // no trees this close to the middle of the route

    const float SpawnClearRadius = 5f;   // no trees this close to the spawn
    const float CampClearRadius = 8f;    // no trees this close to the campfire

    const float TreesPer100m2 = 2f;      // how thick the forest is
    const float TreeSpacing = 2.5f;      // min distance between trees
    const float TrunkRadius = 0.3f;      // size of the invisible collider around each trunk
    const float BarrierInset = 2f;       // the wall of pines is this far in from the edge
    const float BarrierSpacing = 2.2f;   // gap between the pines in the wall
    const float InnerMargin = 4.5f;      // normal trees stay inside the wall

    // night look (old horror games: you can only see a little bit in front of you)
    const float NightViewDistance = 35f;     // the camera doesn't draw anything further than this
    const float NightFogDensity = 0.09f;     // higher = thicker fog, things fade out sooner
    static readonly Color NightFogColor = new Color(0.01f, 0.012f, 0.02f);
    static readonly Color NightAmbient = new Color(0.07f, 0.075f, 0.11f);
    const float NightMoonlight = 0.15f;      // directional light strength at night

    static System.Random random;
    static float Range(float min, float max) => min + (float)random.NextDouble() * (max - min);

    // ---- menu ----

    [MenuItem("Tools/Build Level 1")] public static void BuildLevel1() => Build(Level1);
    [MenuItem("Tools/Build Level 2")] public static void BuildLevel2() => Build(Level2);
    [MenuItem("Tools/Build All Levels")] public static void BuildAll() { Build(Level1); Build(Level2); }

    static void Build(Level level)
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string wasOpen = EditorSceneManager.GetActiveScene().path;

        foreach (string path in level.scenes)
        {
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            BuildScene(level, path.Contains("(night)"));
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(wasOpen)) EditorSceneManager.OpenScene(wasOpen, OpenSceneMode.Single);
    }

    static void BuildScene(Level level, bool night)
    {
        random = new System.Random(level.seed); // reset so night and day come out the same

        GameObject ground = GameObject.Find("ground");
        GameObject player = GameObject.Find("Player");
        if (ground == null || player == null) { Debug.LogError("[LevelBuilder] Need objects called 'ground' and 'Player'"); return; }

        // make the ground the same size in every level
        ground.transform.localScale = new Vector3(GroundSize, ground.transform.localScale.y, GroundSize);
        Physics.SyncTransforms();
        Bounds area = ground.GetComponent<Collider>().bounds;
        float top = area.max.y;

        // throw away what was made last time (and older versions of this tool)
        foreach (string old in new[] { GeneratedName, "Level1 Generated", "Trees" })
        {
            GameObject o = GameObject.Find(old);
            if (o != null) Object.DestroyImmediate(o);
        }
        Transform root = new GameObject(GeneratedName).transform;
        Transform treeGroup = Group("Trees", root);
        Transform colliderGroup = Group("Tree Colliders", root);

        // the 2 pine models already in the scene are what the forest gets made from
        var pineModels = new List<GameObject>();
        var originals = new List<Transform>();
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None))
        {
            if (t.parent != null || !t.name.StartsWith("Tree_")) continue;
            GameObject model = PrefabUtility.GetCorrespondingObjectFromOriginalSource(t.gameObject);
            if (model != null && !pineModels.Contains(model)) pineModels.Add(model);
            originals.Add(t);
        }
        pineModels.Sort((a, b) => string.CompareOrdinal(a.name, b.name)); // same order every time
        if (pineModels.Count == 0) { Debug.LogError("[LevelBuilder] No Tree_ models in the scene to copy"); return; }

        // spawn and camp corners, and the winding route between them
        Vector3 spawn = Corner(area, SpawnCorner, top);
        Vector3 camp = Corner(area, level.campCorner, top);
        List<Vector3> route = MakeRoute(spawn, camp, area, top);

        Vector3 startDir = Flat(route[1] - route[0]);
        Vector3 fwd = Flat(camp - route[route.Count - 2]); // the way you walk into the camp
        Vector3 right = Vector3.Cross(Vector3.up, fwd);

        // put the player at the spawn, looking down the route
        player.transform.position = new Vector3(spawn.x, player.transform.position.y, spawn.z);
        player.transform.rotation = Quaternion.LookRotation(startDir);

        if (night) SetNightLook();

        // spots where no trees go (spawn, camp, sign, police car, stump)
        var clear = new List<(Vector3 pos, float radius)> { (spawn, SpawnClearRadius), (camp, CampClearRadius) };
        clear.Add((BuildSign(root, spawn, startDir, top), 2f));
        if (!night) clear.Add((BuildPoliceCar(root, spawn, startDir, top), 4.5f));
        Vector3[] tents = BuildCamp(root, camp, fwd, right, top, night);
        Vector3 stump = camp - right * 6f - fwd * 1.5f; // the woodpile in level 2, close to the camp
        if (level.axeAndStump) clear.Add((stump, 2.5f));

        // your own pines stay, but get nudged out of the way if they're on the route or in a clearing
        var trees = new List<Vector3>();
        foreach (Transform t in originals)
        {
            Vector3 p = t.position;
            for (int i = 0; i < 200 && Blocked(p, clear, route, trees); i++)
                p += Flat(p - ClosestOnRoute(p, route)) * 0.5f + new Vector3(0.01f, 0, 0.01f); // step away from the route
            t.position = p;
            trees.Add(p);
            AddTrunkCollider(t.gameObject, colliderGroup);
        }

        // move the story objects to the camp
        MoveTo("Victim", camp - right * 1.6f - fwd * 0.4f, top);
        MoveTo("Body", camp - right * 1.6f - fwd * 0.4f, top);
        MoveTo("Collectible", tents[1] - right * 1.5f, top);

        if (level.axeAndStump)
        {
            // no knife in this level, the axe in the stump is the weapon
            GameObject knife = GameObject.Find("Weapon");
            if (knife != null) Object.DestroyImmediate(knife);
            BuildWoodChopping(root, stump, camp, top, night);
        }
        else
        {
            // a tree right by the camp with the knife stuck in it
            Vector3 knifeTree = camp + right * 6f - fwd * 1.5f;
            PlaceTree(pineModels[0], knifeTree, 1.8f, 0, treeGroup, colliderGroup);
            trees.Add(knifeTree);
            StickKnife("Weapon", knifeTree, camp, top);
        }

        // wall of pines around the edge + invisible walls so you can't walk off
        int wall = BuildBarrier(root, area, top, pineModels, treeGroup, colliderGroup, trees);

        // fill the inside with pines
        float innerW = area.size.x - InnerMargin * 2, innerD = area.size.z - InnerMargin * 2;
        int treeCount = Mathf.RoundToInt(innerW * innerD / 100f * TreesPer100m2);
        int placed = 0;
        for (int attempt = 0; attempt < treeCount * 20 && placed < treeCount; attempt++)
        {
            Vector3 pos = new Vector3(Range(area.min.x + InnerMargin, area.max.x - InnerMargin), top,
                                      Range(area.min.z + InnerMargin, area.max.z - InnerMargin));
            if (Blocked(pos, clear, route, trees)) continue;

            PlaceTree(pineModels[random.Next(pineModels.Count)], pos, Range(1.3f, 2.1f), Range(0, 360), treeGroup, colliderGroup);
            trees.Add(pos);
            placed++;
        }

        Debug.Log($"[LevelBuilder] {level.name} {(night ? "night" : "day")}: {placed} pines + {wall} in the wall, spawn {spawn}, camp {camp}");
    }

    // is this spot somewhere a tree shouldn't go?
    static bool Blocked(Vector3 p, List<(Vector3 pos, float radius)> clear, List<Vector3> route, List<Vector3> trees)
    {
        foreach (var c in clear)
            if (FlatDistance(p, c.pos) < c.radius) return true;
        if (FlatDistance(p, ClosestOnRoute(p, route)) < RouteClearWidth) return true;
        return TooClose(p, trees, TreeSpacing);
    }

    // ---- route ----

    static Vector3 Corner(Bounds area, Vector2 corner, float top)
    {
        float x = corner.x < 0 ? area.min.x + CornerMargin : area.max.x - CornerMargin;
        float z = corner.y < 0 ? area.min.z + CornerMargin : area.max.z - CornerMargin;
        return new Vector3(x, top, z);
    }

    // points from the spawn to the camp that bend left and right a bit
    static List<Vector3> MakeRoute(Vector3 spawn, Vector3 camp, Bounds area, float top)
    {
        var route = new List<Vector3> { spawn };
        Vector3 dir = Flat(camp - spawn);
        Vector3 side = Vector3.Cross(Vector3.up, dir);
        float dist = FlatDistance(spawn, camp);
        int segments = Mathf.Max(2, Mathf.RoundToInt(dist / 15f));

        for (int i = 1; i < segments; i++)
        {
            Vector3 p = spawn + dir * dist * i / segments + side * Range(-RouteWiggle, RouteWiggle);
            p.x = Mathf.Clamp(p.x, area.min.x + CornerMargin, area.max.x - CornerMargin);
            p.z = Mathf.Clamp(p.z, area.min.z + CornerMargin, area.max.z - CornerMargin);
            route.Add(new Vector3(p.x, top, p.z));
        }
        route.Add(camp);
        return route;
    }

    // ---- police car (day) ----

    // placeholder police car parked next to the spawn, made of boxes. swap for a real model later
    static Vector3 BuildPoliceCar(Transform root, Vector3 spawn, Vector3 startDir, float top)
    {
        Vector3 pathRight = Vector3.Cross(Vector3.up, startDir);
        Vector3 pos = spawn + pathRight * 3.2f - startDir * 1.5f; // on the right, a bit behind you

        Transform car = Group("Police Car (placeholder)", root);
        car.position = pos;
        car.rotation = Quaternion.LookRotation(startDir); // parked facing the same way you look

        Material black = GetMaterial("police_black", new Color(0.05f, 0.05f, 0.06f));
        Material white = GetMaterial("police_white", new Color(0.9f, 0.9f, 0.9f));
        Material glass = GetMaterial("police_glass", new Color(0.1f, 0.13f, 0.18f));
        Material tire = GetMaterial("police_tire", new Color(0.02f, 0.02f, 0.02f));
        Material red = GetMaterial("police_light_red", new Color(1f, 0.05f, 0.05f), unlit: true);
        Material blue = GetMaterial("police_light_blue", new Color(0.1f, 0.3f, 1f), unlit: true);

        Part(car, "Body", black, true, new Vector3(0, 0.6f, 0), new Vector3(1.9f, 0.75f, 4.5f));
        Part(car, "Doors", white, false, new Vector3(0, 0.62f, 0.1f), new Vector3(1.92f, 0.5f, 1.8f));
        Part(car, "Cabin", glass, true, new Vector3(0, 1.25f, -0.3f), new Vector3(1.7f, 0.55f, 2.1f));
        Part(car, "Light Red", red, false, new Vector3(-0.3f, 1.58f, -0.1f), new Vector3(0.55f, 0.12f, 0.25f));
        Part(car, "Light Blue", blue, false, new Vector3(0.3f, 1.58f, -0.1f), new Vector3(0.55f, 0.12f, 0.25f));

        foreach (Vector3 w in new[] { new Vector3(-0.95f, 0.35f, 1.4f), new Vector3(0.95f, 0.35f, 1.4f),
                                       new Vector3(-0.95f, 0.35f, -1.4f), new Vector3(0.95f, 0.35f, -1.4f) })
        {
            GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wheel.name = "Wheel";
            Object.DestroyImmediate(wheel.GetComponent<Collider>());
            wheel.GetComponent<Renderer>().sharedMaterial = tire;
            wheel.transform.SetParent(car, false);
            wheel.transform.localPosition = w;
            wheel.transform.localRotation = Quaternion.Euler(0, 0, 90);
            wheel.transform.localScale = new Vector3(0.7f, 0.12f, 0.7f);
        }
        return pos;
    }

    // ---- wood chopping (level 2) ----

    // a stump with an axe stuck in it (night only, you can pick the axe up),
    // and a second person there: chopping wood at night, dead next to it in the day
    static void BuildWoodChopping(Transform root, Vector3 stumpPos, Vector3 camp, float top, bool night)
    {
        Transform group = Group("Wood Chopping", root);
        Vector3 toCamp = Flat(camp - stumpPos);

        // the stump, about half a meter tall
        GameObject stumpPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/SimpleNaturePack/Prefabs/Stump_01.prefab");
        GameObject stump = stumpPrefab != null
            ? (GameObject)PrefabUtility.InstantiatePrefab(stumpPrefab, group)
            : GameObject.CreatePrimitive(PrimitiveType.Cylinder); // in case the pack is gone
        stump.name = "Stump";
        stump.transform.SetParent(group, true);
        stump.transform.position = stumpPos;
        Bounds b = WorldBounds(stump);
        stump.transform.localScale *= 0.5f / Mathf.Max(b.size.y, 0.01f);
        Ground(stump, top);
        b = WorldBounds(stump);
        if (stump.GetComponentInChildren<Collider>() == null) stump.AddComponent<BoxCollider>();

        if (night)
        {
            // the axe, stuck in the top of the stump with the handle leaning up
            Material handleMat = GetMaterial("axe_handle", new Color(0.45f, 0.3f, 0.15f));
            Material headMat = GetMaterial("axe_head", new Color(0.45f, 0.45f, 0.48f));

            Transform axe = Group("Axe", group);
            axe.position = new Vector3(stumpPos.x, b.max.y, stumpPos.z);
            axe.rotation = Quaternion.LookRotation(toCamp) * Quaternion.Euler(25f, 0, 0);

            Part(axe, "Head", headMat, false, new Vector3(0, 0.03f, 0.06f), new Vector3(0.05f, 0.14f, 0.22f));
            GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            handle.name = "Handle";
            Object.DestroyImmediate(handle.GetComponent<Collider>());
            handle.GetComponent<Renderer>().sharedMaterial = handleMat;
            handle.transform.SetParent(axe, false);
            handle.transform.localPosition = new Vector3(0, 0.36f, 0);
            handle.transform.localScale = new Vector3(0.04f, 0.35f, 0.04f);

            BoxCollider grab = axe.gameObject.AddComponent<BoxCollider>(); // so you can aim at it
            grab.center = new Vector3(0, 0.35f, 0.05f);
            grab.size = new Vector3(0.25f, 0.8f, 0.35f);

            PickupItem pickup = axe.gameObject.AddComponent<PickupItem>();
            var so = new SerializedObject(pickup);
            so.FindProperty("itemName").stringValue = "Axe";
            so.FindProperty("collectibleId").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            // second person, standing at the stump facing it. both people need the axe for the weapon kill
            GameObject first = GameObject.Find("Victim");
            if (first != null)
            {
                GameObject second = Object.Instantiate(first, group);
                second.name = "Victim 2";
                Vector3 p = stumpPos + toCamp * 0.9f;
                second.transform.position = new Vector3(p.x, first.transform.position.y, p.z);
                second.transform.rotation = Quaternion.LookRotation(-toCamp);
                Ground(second, top);

                foreach (Victim v in new[] { first.GetComponent<Victim>(), second.GetComponent<Victim>() })
                {
                    if (v == null) continue;
                    var vso = new SerializedObject(v);
                    vso.FindProperty("weaponItem").stringValue = "Axe";
                    vso.FindProperty("knifeAchievement").stringValue = ""; // Cold Steel is for the knife
                    vso.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }
        else
        {
            // the second body, lying by the stump. you can look at it, but the one at the camp ends the day
            GameObject first = GameObject.Find("Body");
            if (first != null)
            {
                GameObject second = Object.Instantiate(first, group);
                second.name = "Body 2";
                Vector3 p = stumpPos + toCamp * 1.1f;
                second.transform.position = new Vector3(p.x, first.transform.position.y, p.z);
                Ground(second, top);

                Inspectable inspect = second.GetComponent<Inspectable>();
                if (inspect != null)
                {
                    var iso = new SerializedObject(inspect);
                    iso.FindProperty("message").stringValue = "The other one... still by the woodpile.";
                    iso.FindProperty("achievements").arraySize = 0;
                    iso.FindProperty("completesLevel").boolValue = false;
                    iso.ApplyModifiedPropertiesWithoutUndo();
                }
            }
        }
    }

    // ---- night look ----

    // short view distance, thick dark fog, dim moonlight: you only see a little bit around you
    static void SetNightLook()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogDensity = NightFogDensity;
        RenderSettings.fogColor = NightFogColor;
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = NightAmbient;
        RenderSettings.skybox = null;

        foreach (Camera cam in Object.FindObjectsByType<Camera>(FindObjectsSortMode.None))
        {
            cam.farClipPlane = NightViewDistance;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = NightFogColor; // so the edge of the view blends into the fog
        }

        foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (l.type != LightType.Directional) continue;
            l.intensity = NightMoonlight;
            l.color = new Color(0.6f, 0.7f, 1f);
        }
    }

    // wooden arrow sign next to the start of the route, facing the player
    static Vector3 BuildSign(Transform root, Vector3 spawn, Vector3 startDir, float top)
    {
        Vector3 pathRight = Vector3.Cross(Vector3.up, startDir);
        Vector3 pos = spawn + startDir * 4f - pathRight * 1.8f; // a bit ahead, on the left of the route
        Material wood = GetMaterial("sign_wood", new Color(0.33f, 0.22f, 0.12f));

        Transform sign = Group("Sign", root);
        sign.position = pos;
        sign.rotation = Quaternion.LookRotation(Flat(spawn - pos)); // front faces the spawn

        // which way the arrow points, as seen by the player
        Vector3 viewerRight = Vector3.Cross(Vector3.up, Flat(pos - spawn));
        float tipSide = Vector3.Dot(startDir, viewerRight) >= 0 ? -1 : 1; // the player's right is the sign's left

        GameObject post = Cube("Post", sign, wood, collider: true);
        post.transform.localPosition = new Vector3(0, 0.8f, 0);
        post.transform.localScale = new Vector3(0.12f, 1.6f, 0.12f);

        GameObject board = Cube("Board", sign, wood, collider: true);
        board.transform.localPosition = new Vector3(tipSide * 0.15f, 1.45f, 0);
        board.transform.localScale = new Vector3(1.5f, 0.45f, 0.06f);

        GameObject tip = Cube("Arrow Tip", sign, wood, collider: false);
        tip.transform.localPosition = new Vector3(tipSide * 0.9f, 1.45f, 0);
        tip.transform.localRotation = Quaternion.Euler(0, 0, 45);
        tip.transform.localScale = new Vector3(0.32f, 0.32f, 0.06f);

        // painted letters (TextMesh is readable from its back, so it's turned around)
        GameObject textObj = new GameObject("Text");
        textObj.transform.SetParent(sign, false);
        textObj.transform.localPosition = new Vector3(tipSide * 0.1f, 1.45f, 0.035f);
        textObj.transform.localRotation = Quaternion.Euler(0, 180, 0);
        TextMesh text = textObj.AddComponent<TextMesh>();
        text.text = "CAMPING SPOT\nTHIS WAY";
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 64;
        text.characterSize = 0.028f;
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.fontStyle = FontStyle.Bold;
        text.color = new Color(0.93f, 0.9f, 0.8f);
        textObj.GetComponent<MeshRenderer>().sharedMaterial = text.font.material;

        return pos;
    }

    // ---- camp ----

    // returns where the 2 tents are
    static Vector3[] BuildCamp(Transform root, Vector3 camp, Vector3 fwd, Vector3 right, float top, bool night)
    {
        Transform group = Group("Camp", root);

        // campfire: logs, and at night flames + a flickering orange light
        Transform fire = Group("Campfire", group);
        fire.position = new Vector3(camp.x, top, camp.z);

        Material wood = GetMaterial(night ? "campfire_wood" : "campfire_ash", night ? new Color(0.35f, 0.2f, 0.1f) : new Color(0.15f, 0.13f, 0.12f));
        for (int i = 0; i < 3; i++)
        {
            GameObject log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            log.name = "Log";
            Object.DestroyImmediate(log.GetComponent<Collider>());
            log.GetComponent<Renderer>().sharedMaterial = wood;
            log.transform.SetParent(fire, false);
            log.transform.position = new Vector3(camp.x, top + 0.08f, camp.z);
            log.transform.rotation = Quaternion.Euler(0, i * 60f, 90f); // lying down, crossed
            log.transform.localScale = new Vector3(0.12f, 0.45f, 0.12f);
        }

        if (night)
        {
            Material flame = GetMaterial("campfire_flame", new Color(1f, 0.55f, 0.1f), unlit: true);
            for (int i = 0; i < 3; i++)
            {
                GameObject f = Cube("Flame", fire, flame, collider: false);
                f.transform.position = new Vector3(camp.x, top + 0.35f, camp.z);
                f.transform.rotation = Quaternion.Euler(0, i * 30f, 45f);
                f.transform.localScale = new Vector3(0.22f, 0.22f, 0.22f) * (1f - i * 0.2f);
            }

            GameObject lightObj = new GameObject("Fire Light");
            lightObj.transform.SetParent(fire, false);
            lightObj.transform.position = new Vector3(camp.x, top + 0.8f, camp.z);
            Light l = lightObj.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.55f, 0.2f);
            l.range = 12f;
            l.intensity = 3f;
            l.shadows = LightShadows.Soft;
            lightObj.AddComponent<CampfireLight>();
        }

        // 2 tents behind the fire, opening towards it
        Material green = GetMaterial("tent_green", new Color(0.2f, 0.35f, 0.2f));
        Material orange = GetMaterial("tent_orange", new Color(0.75f, 0.35f, 0.1f));
        Vector3 tentA = camp + right * 3f + fwd * 2.5f;
        Vector3 tentB = camp - right * 3f + fwd * 2.5f;
        Tent("Tent A", group, tentA, camp, top, green);
        Tent("Tent B", group, tentB, camp, top, orange);
        return new[] { tentA, tentB };
    }

    // an A-frame tent: a cube turned 45 degrees and half sunk into the ground
    static void Tent(string name, Transform parent, Vector3 pos, Vector3 facing, float top, Material mat)
    {
        Transform tent = Group(name, parent);
        tent.position = new Vector3(pos.x, top, pos.z);
        tent.rotation = Quaternion.LookRotation(Flat(facing - pos));

        GameObject body = Cube("Canvas", tent, mat, collider: true);
        body.transform.localPosition = Vector3.zero;
        body.transform.localRotation = Quaternion.Euler(0, 0, 45);
        body.transform.localScale = new Vector3(1.6f, 1.6f, 2.4f);
    }

    // ---- barrier ----

    // one row of pines around the edge, plus invisible walls just outside it
    static int BuildBarrier(Transform root, Bounds area, float top, List<GameObject> models,
                            Transform treeGroup, Transform colliderGroup, List<Vector3> trees)
    {
        float minX = area.min.x + BarrierInset, maxX = area.max.x - BarrierInset;
        float minZ = area.min.z + BarrierInset, maxZ = area.max.z - BarrierInset;
        var spots = new List<Vector3>();
        for (float x = minX; x <= maxX; x += BarrierSpacing) { spots.Add(new Vector3(x, top, minZ)); spots.Add(new Vector3(x, top, maxZ)); }
        for (float z = minZ + BarrierSpacing; z < maxZ; z += BarrierSpacing) { spots.Add(new Vector3(minX, top, z)); spots.Add(new Vector3(maxX, top, z)); }

        foreach (Vector3 s in spots)
        {
            Vector3 p = s + new Vector3(Range(-0.4f, 0.4f), 0, Range(-0.4f, 0.4f)); // a bit uneven so it looks natural
            PlaceTree(models[random.Next(models.Count)], p, Range(1.6f, 2.3f), Range(0, 360), treeGroup, colliderGroup);
            trees.Add(p);
        }

        Transform walls = Group("Invisible Walls", root);
        float h = 20f, t = 1f;
        Wall(walls, new Vector3(area.center.x, top, area.min.z + 0.5f), new Vector3(area.size.x, h, t));
        Wall(walls, new Vector3(area.center.x, top, area.max.z - 0.5f), new Vector3(area.size.x, h, t));
        Wall(walls, new Vector3(area.min.x + 0.5f, top, area.center.z), new Vector3(t, h, area.size.z));
        Wall(walls, new Vector3(area.max.x - 0.5f, top, area.center.z), new Vector3(t, h, area.size.z));
        return spots.Count;
    }

    static void Wall(Transform parent, Vector3 bottomCenter, Vector3 size)
    {
        GameObject w = new GameObject("Wall");
        w.transform.SetParent(parent, false);
        w.transform.position = bottomCenter + Vector3.up * size.y / 2f;
        w.AddComponent<BoxCollider>().size = size;
    }

    // ---- trees ----

    static void PlaceTree(GameObject model, Vector3 pos, float size, float turn, Transform parent, Transform colliderGroup)
    {
        GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
        tree.transform.position = pos;
        tree.transform.rotation = Quaternion.Euler(0, turn, 0) * model.transform.rotation;
        tree.transform.localScale = Vector3.Scale(model.transform.localScale, new Vector3(size, size * Range(1.2f, 1.5f), size));
        AddTrunkCollider(tree, colliderGroup);
    }

    // the pine models have no collider, so each one gets an invisible pole you can't walk through
    static void AddTrunkCollider(GameObject tree, Transform colliderGroup)
    {
        Bounds b = WorldBounds(tree);
        GameObject pole = new GameObject("Trunk " + tree.name);
        pole.transform.SetParent(colliderGroup, false);
        pole.transform.position = new Vector3(tree.transform.position.x, b.center.y, tree.transform.position.z);
        CapsuleCollider c = pole.AddComponent<CapsuleCollider>();
        c.radius = TrunkRadius;
        c.height = Mathf.Max(b.size.y, TrunkRadius * 2);
    }

    // ---- moving the story objects ----

    static void MoveTo(string name, Vector3 pos, float top)
    {
        GameObject go = GameObject.Find(name);
        if (go == null) return;
        go.transform.position = new Vector3(pos.x, go.transform.position.y, pos.z);
        Ground(go, top); // make sure it sits on the floor
    }

    // knife pointing into the trunk at chest height, on the side facing the camp
    static void StickKnife(string name, Vector3 tree, Vector3 camp, float top)
    {
        GameObject knife = GameObject.Find(name);
        if (knife == null) return;
        Vector3 toCamp = Flat(camp - tree);
        knife.transform.position = new Vector3(tree.x, top + 1.3f, tree.z) + toCamp * (TrunkRadius + 0.15f);
        knife.transform.rotation = Quaternion.LookRotation(-toCamp) * Quaternion.Euler(12f, 0, 0); // a bit tilted down
    }

    // puts an object's lowest point on the ground
    static void Ground(GameObject go, float top)
    {
        Renderer r = go.GetComponentInChildren<Renderer>();
        if (r == null) return;
        go.transform.position += Vector3.up * (top - r.bounds.min.y);
    }

    // ---- little helpers ----

    static Transform Group(string name, Transform parent)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent, false);
        return t;
    }

    static GameObject Cube(string name, Transform parent, Material mat, bool collider)
    {
        GameObject c = GameObject.CreatePrimitive(PrimitiveType.Cube);
        c.name = name;
        c.transform.SetParent(parent, false);
        c.GetComponent<Renderer>().sharedMaterial = mat;
        if (!collider) Object.DestroyImmediate(c.GetComponent<Collider>());
        return c;
    }

    // a box at a spot inside a group (for the car and the axe)
    static GameObject Part(Transform parent, string name, Material mat, bool collider, Vector3 localPos, Vector3 size)
    {
        GameObject c = Cube(name, parent, mat, collider);
        c.transform.localPosition = localPos;
        c.transform.localScale = size;
        return c;
    }

    // makes the material the first time, reuses it after that
    static Material GetMaterial(string name, Color color, bool unlit = false)
    {
        string path = $"Assets/materials/{name}.mat";
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat != null) return mat;

        Shader shader = Shader.Find(unlit ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
        mat = new Material(shader);
        mat.SetColor("_BaseColor", color);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    static Bounds WorldBounds(GameObject go)
    {
        Renderer[] rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        Bounds b = rs[0].bounds;
        foreach (Renderer r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0;
        return v == Vector3.zero ? Vector3.forward : v.normalized;
    }

    static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

    // the nearest point on the route to p
    static Vector3 ClosestOnRoute(Vector3 p, List<Vector3> route)
    {
        Vector3 best = route[0];
        float bestDist = float.MaxValue;
        for (int i = 0; i < route.Count - 1; i++)
        {
            Vector2 P = new Vector2(p.x, p.z), A = new Vector2(route[i].x, route[i].z), B = new Vector2(route[i + 1].x, route[i + 1].z);
            Vector2 ab = B - A;
            float t = ab.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(P - A, ab) / ab.sqrMagnitude) : 0;
            Vector2 c = A + ab * t;
            float d = Vector2.Distance(P, c);
            if (d < bestDist) { bestDist = d; best = new Vector3(c.x, p.y, c.y); }
        }
        return best;
    }

    static bool TooClose(Vector3 pos, List<Vector3> others, float distance)
    {
        foreach (Vector3 o in others)
            if (FlatDistance(pos, o) < distance) return true;
        return false;
    }
}
