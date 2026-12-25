using Sons.Atmosphere;
using Sons.Environment;
using RedLoader;
using System.Collections;
using Bolt;
using Endnight.Rendering;
using HarmonyLib;
using Sons.Crafting.Structures;
using Sons.Gameplay;
using Sons.Input;
using SonsSdk;
using SonsSdk.Building;
using TheForest.Utils;
using TheForest.World;

namespace WaterWells;

public class Well
{
    public Transform Root, Water, Mud, Ice;
    public InteractableWaterNode Drink;
    public Vector3 Pos;
    public float Vol = Wells.Max;
    public bool Open = true, Frozen;
    // What has been built on it (structures of their own).
    public Transform Wall, Windlass;
    // What the windlass's bucket holds (draws), once cranked up.
    public float Bucket;
    public int Tier => Windlass ? 3 : Wall ? 2 : 1;
}

// The well itself: a blueprint of three logs laid in a triangle round the hole, and, once built, a pool of ground water
// that the game's own water node lets players drink from and fill flasks and pots at.
public static class Wells
{
    public const int RecipeId = 7420500, LogId = 78;
    public const float Max = 8, RefillSeconds = 45;
    // Per tier (log well, stone well, windlass): how many draws it holds and how long one takes to seep back.
    public static float Cap(Well w) => w.Tier switch { 3 => 24, 2 => 16, _ => Max };
    static float Seconds(Well w) => w.Tier switch { 3 => 20, 2 => 25, _ => RefillSeconds };
    // Inside a stone wall the pool fills the shaft.
    const float Shaft = 1.62f;
    const string Prefix = "WaterWellsWell";
    // A triangle of logs, each a little higher than the one it rests on.
    public const float Side = 2.1f;
    const float LogLength = 2.6f, LogThick = 0.34f;
    static readonly float[] LogY = { 0.1f, 0.18f, 0.29f };
    public const float Pool = 0.9f, Low = 0.1f, High = 0.33f;
    // How far from its middle creatures and companions plan their way past it. The tips of the logs and the roof end at 1.6 m, and they cut corners.
    const float Berth = 2.4f;
    public static readonly Vector3 HeapAt = new(1.55f, 0, 0.95f);
    public static readonly Vector3 HeapSize = new(1.15f, 0.42f, 0.9f);

    public static readonly List<Well> All = new();
    public static readonly List<(Vector3 Pos, float Vol, float Bucket)> SavedWater = new();
    public static (Mesh Mesh, Material Mat, int Layer) Log, Heap, Liquid, Still, Frost;
    static readonly List<(Mesh Mesh, Material Mat, int Layer)> Stones = new();
    static ScrewStructureRegistration _reg;
    static GameObject _grass, _holder, _template;
    static Sons.Items.Core.StatRecipe _clean;
    static float _next;
    static readonly List<Il2CppSystem.Object> Kept = new();

    static StructureRecipe Recipe() => CustomBlueprintManager.GetProcessedRecipes().FirstOrDefault(r => r._id == RecipeId);

    static (Mesh, Material, int) Source(StructureRecipe r, string mesh)
    {
        foreach (var f in r._builtPrefab.GetComponentsInChildren<MeshFilter>(true))
            if (f.sharedMesh && f.sharedMesh.name == mesh && f.GetComponent<MeshRenderer>() is { } mr) return (f.sharedMesh, mr.sharedMaterial, f.gameObject.layer);
        return default;
    }

    // The rain catcher's water, but deep and still: dark, with the sky in it. The seep keeps the muddy original.
    static Material Deep(Material src)
    {
        var m = new Material(src) { name = "WaterWellsDeep" };
        m.SetColor("_UnderwaterFogColor", new Color(0.015f, 0.03f, 0.03f, 0));
        m.SetFloat("_UnderwaterFogDensity", 4);
        m.SetColor("_DeepWaterTint", new Color(0, 0.02f, 0.03f, 0));
        m.SetFloat("_Smoothness", 0.98f);
        m.SetColor("_Specular", new Color(0.8f, 0.8f, 0.8f, 0));
        m.SetFloat("_NormalMaxStrength", 1);
        m.SetFloat("_NormalMinStrength", 0.3f);
        m.hideFlags = HideFlags.HideAndDontSave;
        return m;
    }

    // The bone maker's stones are washed pale; a well's are darker, damp and earthy.
    static Material Weathered(Material src)
    {
        if (!src) return src;
        var m = new Material(src) { name = src.name + "WaterWells", hideFlags = HideFlags.HideAndDontSave };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.58f, 0.56f, 0.5f, 1));
        return m;
    }

    static StructureRecipe Vanilla(StructureCraftingSystem sys, int id) => sys._recipeDatabase.TryGetRecipeById(id, out var r) && r && r._builtPrefab ? r : null;

    public static void Register()
    {
        try
        {
            if (!StructureCraftingSystem.TryGetInstance(out var sys)) return;
            AccessTools.Method(typeof(CustomBlueprintManager), "InitializePrefabs")?.Invoke(null, null);
            if (_reg == null)
            {
                if (Vanilla(sys, 47) is not { } shelter || Vanilla(sys, 40) is not { } planter || Vanilla(sys, 56) is not { } catcher) return;
                Log = Source(shelter, "LogAMeshLOD0");
                Heap = Source(planter, "DirtPileAMeshLOD2");
                if (catcher._builtPrefab.GetComponentInChildren<RainCatcher>(true) is { } rc)
                {
                    _clean = rc._waterNode ? rc._waterNode._statRecipe : null;
                    if (rc._liquidSurfaceModel && rc._liquidSurfaceModel.GetComponent<MeshFilter>() is { } lf)
                        Liquid = (lf.sharedMesh, rc._liquidSurfaceModel.GetComponent<MeshRenderer>().sharedMaterial, rc._liquidSurfaceModel.gameObject.layer);
                    // The catcher's own ice, for a shallow well in winter.
                    if (rc._frozenSurfaceModel && rc._frozenSurfaceModel.GetComponentInChildren<MeshFilter>(true) is { } ff && ff.GetComponent<MeshRenderer>() is { } fr)
                        Frost = (ff.sharedMesh, fr.sharedMaterial, ff.gameObject.layer);
                }
                // River stones from the bone maker's base, to ring the water.
                if (Vanilla(sys, 21) is { } bones)
                    foreach (var n in new[] { "RockVariation0", "RockVariation2", "RockVariation5" })
                        if (Source(bones, n) is { Item1: not null } st) Stones.Add((st.Item1, Weathered(st.Item2), st.Item3));
                _grass = catcher._builtPrefab.transform.Find("GrassRemover")?.gameObject;
                if (!Log.Mesh || !Heap.Mesh || !Liquid.Mesh) return;
                Still = (Liquid.Mesh, Deep(Liquid.Mat), Liquid.Layer);
                _reg = new ScrewStructureRegistration(Model(), RecipeId, "WaterWellRecipe");
                CustomBlueprintManager.OnCraftingNodeCreated.Subscribe(OnNode);
            }
            CustomBlueprintManager.SetupObjectAsCraftingNode(_reg);
            Built(Recipe());
            Templates.Hide(_reg.prefab, Recipe()._structureNodePrefab, Recipe()._builtPrefab);
            Upgrades.Register(Log.Layer);
        }
        catch (Exception e)
        {
            Core.Err(e);
        }
    }

    static Vector3 Corner(int i)
    {
        var a = (90 + 120 * i) * Mathf.Deg2Rad;
        var r = Side / Mathf.Sqrt(3);
        return new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r);
    }

    static GameObject Model()
    {
        var root = new GameObject(Prefix);
        for (var i = 0; i < 3; i++)
        {
            var a = Corner(i);
            var b = Corner((i + 1) % 3);
            Lay(root.transform, (a + b) / 2 + Vector3.up * LogY[i], (b - a).normalized, i);
        }
        root.DontDestroyOnLoad().HideAndDontSave();
        return root;
    }

    // The log mesh lies along its x axis; each log is rolled differently so the bark does not repeat.
    static void Lay(Transform parent, Vector3 centre, Vector3 dir, int i)
    {
        var go = new GameObject("Log" + i) { layer = Log.Layer };
        var t = go.transform;
        t.SetParent(parent, false);
        var size = Log.Mesh.bounds.size;
        var rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0, 90, 0) * Quaternion.Euler(i * 110, 0, 0);
        var scale = new Vector3(LogLength / size.x, LogThick / size.y, LogThick / size.z);
        t.localRotation = rot;
        t.localScale = scale;
        t.localPosition = centre - rot * Vector3.Scale(Log.Mesh.bounds.center, scale);
        go.AddComponent<MeshFilter>().sharedMesh = Log.Mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = Log.Mat;
        var ing = go.AddComponent<StructureCraftingNodeIngredient>();
        ing.OnValidate();
        ing._itemId = LogId;
        ing._requiresAllPreviousIngredients = true;
    }

    static void Built(StructureRecipe recipe)
    {
        if (!recipe) return;
        recipe._alignToSurface = false;
        var built = recipe._builtPrefab;
        Pin(built);
        if (built.GetComponent<BoxCollider>() is { } box)
        {
            box.center = new Vector3(0, 0.22f, 0);
            box.size = new Vector3(Side + 0.3f, 0.44f, Side + 0.3f);
        }
        if (built.GetComponent<ScrewStructureDestruction>() is { } d)
        {
            d._structureHp = d._currentHp = 150;
            d._impactParticleType = Sons.VFX.ParticleTypes.HitWood;
        }
    }

    public static void Pin(GameObject go)
    {
        if (go.GetComponent<UnityUtils.PrefabComponentEnabler>() is { } e && e.ComponentsToEnable.Get() is { } list && !Kept.Exists(k => k.Pointer == list.Pointer)) Kept.Add(list);
    }

    static void OnNode(StructureCraftingNode node)
    {
        if (!node._recipe || node._recipe._id != RecipeId && !Upgrades.Ours(node._recipe._id)) return;
        Pin(node.gameObject);
        var root = node.transform;
        var bounds = new Bounds(root.position, Vector3.zero);
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            bounds.Encapsulate(r.bounds);
            r.gameObject.AddComponent<StructureGhostSwapper>().Enable(false);
        }
        if (node.GetComponent<BoxCollider>() is { } box)
        {
            box.center = bounds.center - root.position;
            box.size = bounds.size;
            if (root.Find("StructureInteractionObjects/UiLocator") is { } locator) locator.localPosition = box.center + Vector3.up * 0.2f;
        }
    }

    // OnCraftingNodeCreated only runs once, on the prefab; each placed blueprint is a copy of it.
    [HarmonyPatch(typeof(StructureCraftingNode), nameof(StructureCraftingNode.Start))]
    static class OnPlaced
    {
        static void Postfix(StructureCraftingNode __instance)
        {
            if (__instance._recipe && __instance._recipe._id == RecipeId && __instance.gameObject.scene.IsValid() && __instance.transform.position != Vector3.zero)
                Core.Safe(() => Sites.Linked(__instance));
        }
    }

    public static void PlaceGhost(Site s)
    {
        if (!StructureCraftingSystem.TryGetInstance(out var sys) || Recipe() is not { } r) return;
        // (A dedicated server has no input to keep.)
        if (Core.Ds)
        {
            sys.PlaceStructureNode(r, s.Pos, Quaternion.Euler(0, s.Yaw, 0), true, default, false, false, null);
            return;
        }
        var building = InputSystem.GetState(InputState.StructureCrafting);
        sys.PlaceStructureNode(r, s.Pos, Quaternion.Euler(0, s.Yaw, 0), true, default, false, false, null);
        InputSystem.SetState(InputState.StructureCrafting, building);
    }

    [HarmonyPatch(typeof(ScrewStructureManager), "Sons_Save_ISaveGameSerializer_Sons_Crafting_Structures_ScrewStructureManager_ScrewStructuresData__OnDeserialize")]
    static class OnLoadStructures
    {
        static void Prefix() => Register();
    }

    [HarmonyPatch(typeof(PrefabDatabase), nameof(PrefabDatabase.Find))]
    static class OnFind
    {
        static void Prefix(PrefabId id)
        {
            if (_reg == null && id.Value >= RecipeId - 1 && id.Value <= Upgrades.Ids[^1]) Register();
        }
    }

    [HarmonyPatch(typeof(ScrewStructureDestruction), nameof(ScrewStructureDestruction.Awake))]
    static class OnBuilt
    {
        static void Postfix(ScrewStructureDestruction __instance)
        {
            if (__instance.gameObject.name.StartsWith(Prefix)) Track(__instance.transform).RunCoro();
        }
    }

    static IEnumerator Track(Transform root)
    {
        yield return null;
        if (!root || root.gameObject.scene.name == "DontDestroyOnLoad" && !(root.GetComponent<BoltEntity>() is { } e && e.isAttached)
            || root.name.Contains("CraftingNode") || All.Exists(w => w.Root == root)) yield break;
        try { Dress(root); }
        catch (Exception x) { Core.Err(x); }
    }

    // Everything a finished well has besides its logs.
    static void Dress(Transform root)
    {
        var w = new Well { Root = root, Pos = root.position };
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!r.name.StartsWith("Log")) continue;
            var cap = r.gameObject.AddComponent<CapsuleCollider>();
            var b = Log.Mesh.bounds;
            cap.direction = 0;
            cap.center = b.center;
            cap.height = b.size.x;
            cap.radius = b.size.y * 0.45f;
        }
        w.Mud = Part(root, "Mud", Heap, new Vector3(0, 0.005f, 0), new Vector3(Pool + 0.2f, 0.05f, Pool + 0.2f));
        w.Water = Part(root, "Water", Still, new Vector3(0, High, 0), new Vector3(Pool, 0.002f, Pool));
        Ring(root);
        Part(root, "Heap", Heap, HeapAt, HeapSize).localRotation = Quaternion.Euler(0, 35, 0);
        if (_grass)
        {
            var g = Object.Instantiate(_grass, root);
            g.transform.localPosition = new Vector3(0.3f, 0, 0.2f);
            g.transform.localScale = new Vector3(3.2f, 1, 3.2f);
        }
        // Everyone goes around it, as with the game's own furniture, instead of wading through the water.
        if (Core.Host)
        {
            var go = new GameObject("Cut");
            go.transform.SetParent(root, false);
            var cut = go.AddComponent<Pathfinding.NavmeshCut>();
            cut.type = Pathfinding.NavmeshCut.MeshType.Circle;
            cut.circleRadius = Berth;
            cut.circleResolution = 8;
            cut.height = 2;
            cut.radiusExpansionMode = Pathfinding.NavmeshCut.RadiusExpansionMode.DontExpand;
        }
        var i = SavedWater.FindIndex(s => Core.Flat(s.Pos - w.Pos) < 0.25f);
        if (i >= 0)
        {
            (w.Vol, w.Bucket) = (SavedWater[i].Vol, Mathf.Min(Bucket.Max, SavedWater[i].Bucket));
            SavedWater.RemoveAt(i);
        }
        All.Add(w);
        Attach(w);
        Show(w, true);
        Sites.Built(w);
        Upgrades.Join();
    }

    // A stone wall replaces the log crib and its kerb: the logs and the little stones go, the pool widens to the shaft.
    public static void Tiered(Well w)
    {
        if (!w.Root) return;
        var walled = w.Wall;
        foreach (var r in w.Root.GetComponentsInChildren<MeshRenderer>(true))
            if (r.name.StartsWith("Log") || r.transform.parent && r.transform.parent.parent && r.transform.parent.parent.name == "Stones")
                r.enabled = !walled;
        foreach (var c in w.Root.GetComponentsInChildren<CapsuleCollider>(true))
            if (c.name.StartsWith("Log")) c.enabled = !walled;
        var size = walled ? Shaft : Pool;
        Resize(w.Water, Still, size);
        if (w.Mud) Resize(w.Mud, Heap, size + (walled ? 0.05f : 0.2f), 0.05f);
        if (w.Ice) Resize(w.Ice, Frost, size, 0.03f);
        Anim.Rig(w);
        Show(w, true);
        Freeze(w);
    }

    static void Resize(Transform t, (Mesh Mesh, Material Mat, int Layer) src, float size, float height = 0.002f)
    {
        if (!t || !src.Mesh) return;
        var b = src.Mesh.bounds;
        var y = t.localPosition.y + b.min.y * t.localScale.y;
        t.localScale = new Vector3(size / b.size.x, height / b.size.y, size / b.size.z);
        t.localPosition = new Vector3(t.localPosition.x, y - b.min.y * t.localScale.y, t.localPosition.z);
    }

    // A shallow well freezes over in winter like a rain catcher; the stone well's water lies too deep for the frost.
    public static bool Winter => SeasonsManager.ActiveSeason == SeasonsManager.Season.Winter;

    static void Freeze(Well w)
    {
        var frozen = Winter && w.Tier < 2;
        if (frozen == w.Frozen && (!frozen || w.Ice || Core.Ds)) return;
        w.Frozen = frozen;
        if (!Core.Ds && frozen && !w.Ice && Frost.Mesh)
        {
            w.Ice = Part(w.Root, "Ice", Frost, new Vector3(0, Surface(w) + 0.01f, 0), new Vector3(w.Wall ? Shaft : Pool, 0.03f, w.Wall ? Shaft : Pool));
            Core.Sound("event:/physics/water/water_impact_small", w.Pos);
        }
        if (w.Ice) w.Ice.gameObject.SetActive(frozen);
        Show(w, true);
    }

    // A kerb of river stones round the water, two courses high, so the pool stands in a proper well head instead of
    // lying hidden behind the logs. The same layout for every well (seeded by index); the top course sits on the joints
    // of the one below, a little further in.
    const int StoneCount = 13;

    static void Ring(Transform root)
    {
        if (Stones.Count == 0) return;
        var ring = new GameObject("Stones").transform;
        ring.SetParent(root, false);
        for (var course = 0; course < 2; course++)
            for (var i = 0; i < StoneCount; i++)
            {
                var n = course * StoneCount + i;
                var h = Mathf.Abs(Mathf.Sin(n * 12.9898f + 1.7f) * 43758.5453f) % 1;
                var a = (i + course * 0.5f + (h - 0.5f) * 0.2f) / StoneCount * Mathf.PI * 2;
                var r = (course == 0 ? 0.56f : 0.52f) + (h - 0.5f) * 0.04f;
                var at = new Vector3(Mathf.Cos(a) * r, course == 0 ? -0.06f : 0.15f + h * 0.02f, Mathf.Sin(a) * r);
                var size = new Vector3(0.36f + h * 0.08f, 0.24f + h * 0.05f, 0.27f + (1 - h) * 0.05f);
                var pivot = new GameObject("Course" + course + "_" + i).transform;
                pivot.SetParent(ring, false);
                pivot.localPosition = at;
                // Long side along the ring, each turned and tipped a little differently.
                pivot.localRotation = Quaternion.Euler((h - 0.5f) * 10, 90 - a * Mathf.Rad2Deg + (h - 0.5f) * 24, (0.5f - h) * 8);
                var t = Part(pivot, "Stone", Stones[n % Stones.Count], Vector3.zero, size);
                t.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
    }

    // A mesh scaled to a size, its base at the given height.
    public static Transform Part(Transform parent, string name, (Mesh Mesh, Material Mat, int Layer) src, Vector3 at, Vector3 size)
    {
        var go = new GameObject(name) { layer = src.Layer };
        var t = go.transform;
        t.SetParent(parent, false);
        var b = src.Mesh.bounds;
        var scale = new Vector3(size.x / b.size.x, size.y / b.size.y, size.z / b.size.z);
        t.localScale = scale;
        t.localPosition = at - new Vector3(b.center.x * scale.x, b.min.y * scale.y, b.center.z * scale.z);
        go.AddComponent<MeshFilter>().sharedMesh = src.Mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = src.Mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return t;
    }

    // The game keeps one water node that it moves to whatever lake or river you look at. A copy of it, left in one place,
    // gives a well the same drink and refill prompts and animations.
    static float _lookAgain;

    static bool Template()
    {
        if (_template) return true;
        // (Looked for on entering the world; if the game had none loaded yet, only now and then after that.)
        if (Time.time < _lookAgain) return false;
        _lookAgain = Time.time + 10;
        foreach (var n in Resources.FindObjectsOfTypeAll<InteractableWaterNode>())
        {
            // (Only the lakes' node: a cooking pot on a fire carries one too.)
            if (!n.gameObject.scene.IsValid() || !n.name.StartsWith("DrinkableWaterNode") || n.transform.parent || !n.GetComponent<SphereCollider>()) continue;
            _holder = new GameObject("WaterWellsTemplates");
            _holder.SetActive(false);
            Object.DontDestroyOnLoad(_holder);
            _template = Object.Instantiate(n.gameObject, _holder.transform);
            _template.name = "WaterWellsDrink";
            Core.Mute(_template);
            return true;
        }
        return false;
    }

    // (Only players drink: a dedicated server keeps the water level and nothing else.)
    static void Attach(Well w)
    {
        if (Core.Ds || w.Drink || !w.Root || !Template()) return;
        var go = Object.Instantiate(_template, w.Root);
        go.transform.localPosition = new Vector3(0, High + 0.1f, 0);
        go.SetActive(true);
        w.Drink = go.GetComponent<InteractableWaterNode>();
        Wire(w);
        if (_clean) w.Drink.SetRecipe(_clean);
        w.Drink.UpdatePosition(go.transform.position);
        w.Open = !(w.Vol >= 1);
        Show(w, true);
    }

    public static void Enter()
    {
        _next = 0;
        _lookAgain = 0;
        if (!Core.Ds) Template();
    }

    public static void Clear()
    {
        All.Clear();
        SavedWater.Clear();
        (_pond, _refill, _busyUntil, _finishAt) = (null, null, 0, 0);
        // The copied water node belongs to the world it came from.
        if (_holder) Object.Destroy(_holder);
        (_holder, _template) = (null, null);
    }

    public static Well Near(Vector3 at, float reach)
    {
        Well best = null;
        var min = reach * reach;
        foreach (var w in All)
        {
            if (!w.Root) continue;
            var d = Core.Flat(w.Pos - at);
            if (d < min) (min, best) = (d, w);
        }
        return best;
    }

    public static void MatchSaved()
    {
        foreach (var w in All)
        {
            var i = SavedWater.FindIndex(s => Core.Flat(s.Pos - w.Pos) < 0.25f);
            if (i < 0) continue;
            (w.Vol, w.Bucket) = (SavedWater[i].Vol, Mathf.Min(Bucket.Max, SavedWater[i].Bucket));
            SavedWater.RemoveAt(i);
            Bucket.Show(w);
            Show(w, true);
        }
    }

    static float Level(Well w) => Mathf.Lerp(Low, w.Wall ? 0.45f : High, Mathf.Clamp01(w.Vol / Cap(w)));

    // The pool shows how much water there is; the prompts only show while there is a drink's worth. Under a windlass
    // you drink from the bucket instead: its prompts sit on the bucket and only show while it has water in it.
    public static void Show(Well w, bool snap)
    {
        if (w.Water && snap)
        {
            var p = w.Water.localPosition;
            p.y = Level(w) - Liquid.Mesh.bounds.min.y * w.Water.localScale.y;
            w.Water.localPosition = p;
            if (w.Drink && !w.Windlass) w.Drink.transform.localPosition = new Vector3(0, Level(w) + 0.1f, 0);
        }
        if (w.Drink && w.Windlass)
        {
            var at = Bucket.WaterAt(w);
            if ((w.Drink.transform.position - at).sqrMagnitude > 0.0001f)
            {
                w.Drink.transform.position = at;
                w.Drink.UpdatePosition(at);
            }
        }
        var open = (w.Windlass ? w.Bucket >= 1 && !Anim.Busy(w) : w.Vol >= 1) && !w.Frozen;
        if (w.Ice) w.Ice.localPosition = new Vector3(w.Ice.localPosition.x, Surface(w) + 0.01f - Frost.Mesh.bounds.min.y * w.Ice.localScale.y, w.Ice.localPosition.z);
        if (w.Drink && open != w.Open)
        {
            w.Open = open;
            w.Drink.TrySetActive(open);
        }
    }

    // Where the water surface is now, in the well's space.
    static float Surface(Well w) => w.Water ? w.Water.localPosition.y + Liquid.Mesh.bounds.min.y * w.Water.localScale.y : Low;

    public static void Tick()
    {
        var dt = Time.deltaTime;
        foreach (var w in All)
        {
            if (!w.Water) continue;
            var now = Surface(w);
            var want = Level(w);
            if (Mathf.Abs(now - want) < 0.0005f) continue;
            var step = Mathf.MoveTowards(now, want, dt * 0.06f) - now;
            w.Water.localPosition += Vector3.up * step;
            if (w.Drink && !w.Windlass) w.Drink.transform.localPosition = new Vector3(0, Surface(w) + 0.1f, 0);
        }
        Reachable();
        Finish();
        if (Time.time < _next) return;
        _next = Time.time + 2;
        All.RemoveAll(w => !w.Root);
        foreach (var w in All)
        {
            if (!w.Drink) Attach(w);
            Freeze(w);
        }
        if (Core.Host) Refill(2);
    }

    // Ground water seeps back in, faster while it rains; not under ice.
    static void Refill(float dt)
    {
        var rain = WeatherSystem.Instance && WeatherSystem.Instance.IsRaining;
        foreach (var w in All)
        {
            if (w.Vol >= Cap(w) || w.Frozen) continue;
            var before = Mathf.FloorToInt(w.Vol);
            w.Vol = Mathf.Min(Cap(w), w.Vol + dt / Seconds(w) * (rain ? 2 : 1));
            Show(w, false);
            if (Mathf.FloorToInt(w.Vol) != before) Net.Water(w);
        }
    }

    // One drink or one container filled: from the bucket under a windlass, from the well otherwise.
    public static void Take(Well w)
    {
        Sip(w);
        Net.Water(w, false);
    }

    static void Sip(Well w)
    {
        if (w.Windlass) w.Bucket = Mathf.Max(0, w.Bucket - 1);
        else w.Vol = Mathf.Max(0, w.Vol - 1);
        Bucket.Show(w);
        Show(w, false);
    }

    public static void Heard(Vector3 at, float vol, float bucket, bool crank)
    {
        if (Near(at, 0.5f) is { } w)
        {
            (w.Vol, w.Bucket) = (vol, bucket);
            if (crank) Anim.Start(w);
            Bucket.Show(w);
            Show(w, false);
            return;
        }
        SavedWater.RemoveAll(s => Core.Flat(s.Pos - at) < 0.25f);
        SavedWater.Add((at, vol, bucket));
    }

    static TheForest.Player.Actions.PlayerDrinkPondAction _pond;
    static TheForest.Player.Actions.PlayerRefillContainerAction _refill;
    static float _busyUntil;

    // A water node listens for the keys wherever the player is (the game only ever has the one, which it moves to the
    // lake you stand at), so a well's node only stays switched on while someone stands at it. (Patching the node's key
    // handlers instead crashed the game whenever a cooking pot's own water node ran them.)
    const float Reach = 4;
    static float _nextReach;

    // At a well the pot's fill animation keeps looping and never reaches the end that pours the water in (it is made for
    // a lake below you), so once it has played the fill is completed here.
    static float _finishAt;
    static void Finish()
    {
        if (_finishAt <= 0 || Time.time < _finishAt) return;
        _finishAt = 0;
        if (_refill && _refill._refillInProgress) _refill.CompleteRefill();
    }

    // Standing at the well is not enough: in multiplayer a copied node switched on kept its prompt up and took E from
    // whatever else was within a few metres (the game's own look test only held in single player). So a well's node is
    // only on while you look at its water (or the bucket's), and stays on while a drink or a fill is playing.
    const float LookReach = 3.5f;

    static bool Looking(Well w)
    {
        var cam = LocalPlayer.MainCamTr;
        if (!cam || !w.Drink) return false;
        var to = w.Drink.transform.position - cam.position;
        var along = Vector3.Dot(to, cam.forward);
        if (along <= 0 || along > LookReach) return false;
        var radius = w.Windlass ? 0.35f : w.Wall ? Shaft * 0.5f : Pool * 0.5f;
        return (to - cam.forward * along).sqrMagnitude < radius * radius;
    }

    static void Reachable()
    {
        if (Time.time < _nextReach) return;
        _nextReach = Time.time + 0.1f;
        var me = LocalPlayer.Transform ? LocalPlayer.Transform.position : (Vector3?)null;
        var busy = Time.time < _busyUntil || _finishAt > 0;
        foreach (var w in All)
        {
            if (!w.Drink) continue;
            var near = me is { } p && (w.Pos - p).sqrMagnitude < Reach * Reach && (busy && w.Drink.gameObject.activeSelf || Looking(w));
            if (w.Drink.gameObject.activeSelf == near) continue;
            w.Drink.gameObject.SetActive(near);
            if (near) w.Drink.TrySetActive(w.Open);
        }
    }

    // A copied water node has nobody listening to it: the lakes' own node is wired to the player's drink action at runtime.
    // The well wires its node itself. Each drink or each container filled takes one draw from the well.
    static void Wire(Well w)
    {
        w.Drink.OnTakeEvent = (Il2CppSystem.Action)new Action(() => Core.Safe(() => Use(w, false)));
        w.Drink.OnUseEvent = (Il2CppSystem.Action)new Action(() => Core.Safe(() => Use(w, true)));
    }

    static void Use(Well w, bool refill)
    {
        if (!LocalPlayer.Transform || Time.time < _busyUntil || Bucket.Aiming) return;
        // The well you are standing at, whichever node heard the key.
        if (Near(LocalPlayer.Transform.position, 3) is not { } here) return;
        w = here;
        if (!w.Drink || !w.Open || !Looking(w)) return;
        // E is the node's take key for both: with a pot or flask in hand the game means fill it, not drink.
        if (!refill && w.Drink.HasValidContainerEquipped(out _)) refill = true;
        if (!_pond) _pond = LocalPlayer.Transform.GetComponentInChildren<TheForest.Player.Actions.PlayerDrinkPondAction>(true);
        if (!_refill) _refill = LocalPlayer.Transform.GetComponentInChildren<TheForest.Player.Actions.PlayerRefillContainerAction>(true);
        if (refill ? !_refill || !w.Drink.HasValidContainerEquipped(out _) : !_pond) return;
        if (refill)
        {
            // The game (or another mod: a pot carrying compost) can refuse; then no water is taken.
            _refill.RefillContainer(w.Drink, false);
            if (!_refill._refillInProgress) return;
            _finishAt = Time.time + 2.2f;
        }
        else _pond.DrinkFrom(w.Drink);
        _busyUntil = Time.time + 2.5f;
        if (Core.Client)
        {
            Sip(w);
            Net.Draw(w);
        }
        else Take(w);
    }
}
