using RedLoader;
using Bolt;
using System.Collections;
using HarmonyLib;
using Sons.Crafting.Structures;
using Sons.Input;
using SonsSdk;
using SonsSdk.Building;
using TheForest.Utils;

namespace WaterWells;

// What a finished well can become, each one a structure of its own built in place with the game's blueprint:
//   stone wall (10 stones)            deeper, holds twice the water, refills faster, never freezes;
//   windlass (3 logs, 4 sticks, rope) on a stone well: holds three times the water, the bucket brings it up;
//   trough (1 log)                    beside a windlass: cranked full, animals come to drink and garden beds draw on it.
// A blueprint only appears while a player stands at the well holding the first thing it takes (a stone, a log), and goes
// away again if nobody starts it.
public static class Upgrades
{
    public const int Wall = 0, Windlass = 1, Trough = 2;
    // Two apart: the SDK gives a recipe's finished structure the Bolt prefab id N and its blueprint N - 1.
    public static readonly int[] Ids = { 7420502, 7420504, 7420506 };
    static readonly string[] Names = { "WaterWellsWall", "WaterWellsWindlass", "WaterWellsTrough" };
    public const int StoneId = 640, StickId = 392, RopeId = 403;
    static readonly ScrewStructureRegistration[] Regs = new ScrewStructureRegistration[3];

    // Where the pieces sit (Unity space, the structure's own).
    public const float AxleY = 1.12f, RopeZ = -0.09f, BucketRest = 0.98f, CrankX = -1.39f;
    public const float TroughOut = 1.5f, TroughMax = 6, TroughTop = 0.27f, TroughBottom = 0.07f;

    public static int KindOf(int recipeId) => Array.IndexOf(Ids, recipeId);
    public static bool Ours(int recipeId) => KindOf(recipeId) >= 0;
    static StructureRecipe Recipe(int k) => CustomBlueprintManager.GetProcessedRecipes().FirstOrDefault(r => r._id == Ids[k]);

    // ---------------------------------------------------------------- registration

    public static void Register(int layer)
    {
        Models.Load();
        for (var k = 0; k < 3; k++)
        {
            Regs[k] ??= new ScrewStructureRegistration(Model(k, layer), Ids[k], Names[k] + "Recipe");
            CustomBlueprintManager.SetupObjectAsCraftingNode(Regs[k]);
            Built(Recipe(k), k);
        }
    }

    static GameObject Model(int k, int layer)
    {
        var root = new GameObject(Names[k]);
        var t = root.transform;
        switch (k)
        {
            case Wall:
                for (var g = 0; g < 10; g++) Ingredient(Models.Add(t, "wall_" + g, layer), StoneId);
                break;
            case Windlass:
                Ingredient(Models.Add(t, "post_a", layer), Wells.LogId);
                Ingredient(Models.Add(t, "post_b", layer), Wells.LogId);
                Ingredient(Models.Add(t, "ridge", layer), StickId);
                Ingredient(Models.Add(t, "frame_a", layer), StickId);
                Ingredient(Models.Add(t, "frame_b", layer), StickId);
                Ingredient(Models.Add(t, "shingles", layer), Wells.LogId);
                Ingredient(Models.Add(t, "windlass_axle", layer), StickId);
                var b = Models.Add(t, "bucket", layer);
                b.localPosition = new Vector3(0, BucketRest, RopeZ);
                Ingredient(b, RopeId);
                break;
            case Trough:
                Ingredient(Models.Add(t, "trough", layer), Wells.LogId);
                break;
        }
        root.DontDestroyOnLoad().HideAndDontSave();
        return root;
    }

    static void Ingredient(Transform t, int item)
    {
        var ing = t.gameObject.AddComponent<StructureCraftingNodeIngredient>();
        ing.OnValidate();
        ing._itemId = item;
        ing._requiresAllPreviousIngredients = true;
    }

    static void Built(StructureRecipe recipe, int k)
    {
        if (!recipe) return;
        recipe._alignToSurface = false;
        var built = recipe._builtPrefab;
        Wells.Pin(built);
        // The structure's own box is only what a hit lands on; it must not cover the well's mouth, or looking down at
        // the water would find the box instead.
        if (built.GetComponent<BoxCollider>() is { } box)
            (box.center, box.size) = k switch
            {
                Wall => (new Vector3(0, 0.1f, 0), new Vector3(2.2f, 0.2f, 2.2f)),
                Windlass => (new Vector3(0, 2.05f, 0), new Vector3(3.1f, 0.2f, 0.4f)),
                _ => (new Vector3(0, 0.15f, 0), new Vector3(1.75f, 0.3f, 0.6f)),
            };
        if (built.GetComponent<ScrewStructureDestruction>() is { } d)
        {
            d._structureHp = d._currentHp = k == Wall ? 600 : 200;
            d._impactParticleType = k == Wall ? Sons.VFX.ParticleTypes.HitStone : Sons.VFX.ParticleTypes.HitWood;
        }
    }

    // ---------------------------------------------------------------- blueprints

    class Ghost
    {
        public int Kind;
        public Vector3 Pos;
        public float Yaw, Ping;
        public int Added, Seen;
        public float RestoredAt = -1;
        public StructureCraftingNode Node;
    }

    static readonly List<Ghost> Ghosts = new();
    static readonly List<(StructureCraftingNode Node, float At)> Fresh = new();

    [HarmonyPatch(typeof(StructureCraftingNode), nameof(StructureCraftingNode.Start))]
    static class OnPlaced
    {
        static void Postfix(StructureCraftingNode __instance)
        {
            if (__instance._recipe && Ours(__instance._recipe._id) && __instance.gameObject.scene.IsValid() && __instance.transform.position != Vector3.zero)
                Fresh.Add((__instance, Time.time));
        }
    }

    // Where a blueprint of each kind goes for a well, the player standing in `toward` from it.
    static (Vector3, float) Spot(Well w, int k, Vector3 toward)
    {
        var d = toward - w.Pos;
        d.y = 0;
        if (d.sqrMagnitude < 0.01f) d = w.Root ? w.Root.forward : Vector3.forward;
        d.Normalize();
        var yaw = Quaternion.LookRotation(d).eulerAngles.y;
        if (k == Wall) return (w.Pos, w.Root ? w.Root.eulerAngles.y : 0);
        if (k == Windlass) return (w.Pos, yaw);
        // The trough lies along the axle, just beyond the wall on whichever side of the windlass the player stands,
        // where the bucket swings out to tip into it.
        if (w.Windlass)
        {
            var f = w.Windlass.forward;
            f.y = 0;
            d = (Vector3.Dot(f, d) >= 0 ? f : -f).normalized;
            yaw = Quaternion.LookRotation(d).eulerAngles.y;
        }
        var p = w.Pos + d * TroughOut;
        p.y = Core.Ground(p);
        return (p, yaw);
    }

    // What the well can take next, given what the player holds.
    public static int Next(Well w, int held)
    {
        if (held == StoneId && !w.Wall) return Wall;
        if (held == Wells.LogId && w.Wall && !w.Windlass) return Windlass;
        if (held == Wells.LogId && w.Windlass && !w.Trough) return Trough;
        return -1;
    }

    // Host: a player at this well, holding the right thing, wants its next blueprint.
    public static void Request(Well w, int k, Vector3 toward)
    {
        if (w == null || !w.Root || k < 0 || k > 2) return;
        var g = Ghosts.Find(x => x.Kind == k && Core.Flat(x.Pos - w.Pos) < (k == Trough ? 9 : 0.25f));
        if (g != null)
        {
            g.Ping = Time.time;
            return;
        }
        if (k == Wall && w.Wall || k == Windlass && (w.Windlass || !w.Wall) || k == Trough && (w.Trough || !w.Windlass)) return;
        var (pos, yaw) = Spot(w, k, toward);
        g = new Ghost { Kind = k, Pos = pos, Yaw = yaw, Ping = Time.time };
        Ghosts.Add(g);
        Place(g);
    }

    static void Place(Ghost g)
    {
        if (!StructureCraftingSystem.TryGetInstance(out var sys) || Recipe(g.Kind) is not { } r) return;
        var rot = Quaternion.Euler(0, g.Yaw, 0);
        if (Core.Ds)
        {
            sys.PlaceStructureNode(r, g.Pos, rot, true, default, false, false, null);
            return;
        }
        var building = InputSystem.GetState(InputState.StructureCrafting);
        sys.PlaceStructureNode(r, g.Pos, rot, true, default, false, false, null);
        InputSystem.SetState(InputState.StructureCrafting, building);
    }

    // Unfinished blueprints are kept with the save (the game only keeps finished structures of ours).
    public static void Restore(int k, Vector3 pos, float yaw, int added)
    {
        if (k < 0 || k > 2 || Ghosts.Exists(g => g.Kind == k && Core.Flat(g.Pos - pos) < 0.25f)) return;
        Ghosts.Add(new Ghost { Kind = k, Pos = pos, Yaw = yaw, Added = added, Ping = Time.time, RestoredAt = Time.time });
    }

    public static IEnumerable<float[]> Saved()
    {
        foreach (var g in Ghosts)
        {
            // (A blueprint whose node is gone was just built or cancelled: saving it would bring back a finished blueprint.)
            if (!g.Node && g.RestoredAt < 0) continue;
            var n = g.Node ? g.Node.CountAddedIngredients() : g.Added;
            if (n > 0) yield return new[] { g.Kind, g.Pos.x, g.Pos.y, g.Pos.z, g.Yaw, n };
        }
    }

    static void Link()
    {
        foreach (var f in Fresh.ToList())
        {
            var node = f.Node;
            var k = node && node._recipe ? KindOf(node._recipe._id) : -1;
            var g = node ? Ghosts.Find(x => x.Kind == k && !x.Node && Core.Flat(x.Pos - node.transform.position) < 0.5f) : null;
            if (g == null && node && !Core.Host)
            {
                // A client learns of the host's blueprints by seeing them.
                g = new Ghost { Kind = k, Pos = node.transform.position, Yaw = node.transform.eulerAngles.y, Ping = Time.time };
                Ghosts.Add(g);
            }
            if (g != null)
            {
                g.Node = node;
                g.Seen = node.CountAddedIngredients();
                if (Core.Host)
                    for (var i = g.Seen; i < g.Added; i++)
                        if (!node.TryAddIngredient(node.GetNextRequiredIngredientId(), 1, false)) break;
                g.Seen = node.CountAddedIngredients();
            }
            if (g != null || !node || Time.time - f.At > 3) Fresh.Remove(f);
        }
    }

    // ---------------------------------------------------------------- per frame (only while something is going on)

    static float _nextAsk, _nextHost;

    public static void Tick()
    {
        if (Fresh.Count > 0) Link();
        foreach (var g in Ghosts) Drops(g);
        Anim.Tick();
        if (!Core.Ds) Ask();
        if (!Core.Host || Time.time < _nextHost) return;
        _nextHost = Time.time + 1;
        foreach (var g in Ghosts.ToList())
        {
            if (g.Node)
            {
                g.Added = g.Node.CountAddedIngredients();
                // Nobody began it and nobody stands there holding what it takes: it goes.
                if (g.Added == 0 && Time.time - g.Ping > 6)
                {
                    g.Node.CancelStructure();
                    Ghosts.Remove(g);
                }
                continue;
            }
            if (g.RestoredAt >= 0)
            {
                if (Time.time - g.RestoredAt < 5) continue;
                g.RestoredAt = -1;
                Place(g);
                g.Ping = Time.time + 30;
                continue;
            }
            // Built (or cancelled by the game): the structure itself is what counts now.
            if (Time.time - g.Ping > 4) Ghosts.Remove(g);
        }
    }

    // A stone (or a log) going in drops into its place from above instead of appearing there.
    static void Drops(Ghost g)
    {
        if (!g.Node || Core.Ds) return;
        var n = g.Node.CountAddedIngredients();
        if (n == g.Seen) return;
        var from = g.Seen;
        g.Seen = n;
        if (n < from) return;
        var parts = g.Node.GetComponentsInChildren<StructureCraftingNodeIngredient>(true);
        for (var i = from; i < n && i < parts.Length; i++)
        {
            var t = parts[i].transform;
            Anim.Drop(t, g.Kind == Wall ? 0.55f : 0.35f, g.Kind == Wall);
        }
    }

    // The local player standing at a well with a stone or a log in hand: ask for the blueprint, again every couple of
    // seconds while they stay, so the host knows to keep it.
    static void Ask()
    {
        if (Time.time < _nextAsk || !LocalPlayer.Transform || LocalPlayer.Inventory == null) return;
        _nextAsk = Time.time + 1;
        var ho = LocalPlayer.Inventory.HeldOnlyItemController;
        if (ho == null || !ho.HasItem) return;
        // (Controlling() only says the controller handles a kind; what is in hand is HeldItem)
        var held = ho.HeldItem?.Data ? ho.HeldItem.Data._id : -1;
        if (held != StoneId && held != Wells.LogId) return;
        var me = LocalPlayer.Transform.position;
        if (Wells.Near(me, 2.8f) is not { } w) return;
        var k = Next(w, held);
        if (k < 0) return;
        if (Core.Client) Net.Upgrade(w, k, me);
        else Request(w, k, me);
    }

    // ---------------------------------------------------------------- built pieces

    [HarmonyPatch(typeof(ScrewStructureDestruction), nameof(ScrewStructureDestruction.Awake))]
    static class OnBuilt
    {
        static void Postfix(ScrewStructureDestruction __instance)
        {
            var name = __instance.gameObject.name;
            for (var k = 0; k < 3; k++)
                if (name.StartsWith(Names[k])) Track(__instance.transform, k).RunCoro();
        }
    }

    public static readonly List<(Transform Root, int Kind)> Pieces = new();

    static IEnumerator Track(Transform root, int k)
    {
        yield return null;
        if (!root || root.gameObject.scene.name == "DontDestroyOnLoad" && !(root.GetComponent<BoltEntity>() is { } e && e.isAttached)
            || root.name.Contains("CraftingNode") || Pieces.Exists(p => p.Root == root)) yield break;
        try
        {
            Dress(root, k);
            Pieces.Add((root, k));
            Join();
        }
        catch (Exception x) { Core.Err(x); }
    }

    static void Dress(Transform root, int k)
    {
        if (Core.Ds) return;
        switch (k)
        {
            case Wall:
                // Solid stones to stand against; the mouth stays open.
                foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
                    if (f.name.StartsWith("wall_")) f.gameObject.AddComponent<MeshCollider>().sharedMesh = f.sharedMesh;
                break;
            case Windlass:
                foreach (var n in new[] { "post_a", "post_b" })
                    if (root.Find(n) is { } p && p.GetComponent<MeshFilter>() is { } mf)
                    {
                        var b = mf.sharedMesh.bounds;
                        var c = p.gameObject.AddComponent<CapsuleCollider>();
                        c.direction = 1;
                        c.center = b.center;
                        c.height = b.size.y;
                        c.radius = 0.1f;
                    }
                break;
            case Trough:
                if (root.Find("trough") is { } tr && tr.GetComponent<MeshFilter>() is { } tf)
                {
                    var c = tr.gameObject.AddComponent<BoxCollider>();
                    (c.center, c.size) = (tf.sharedMesh.bounds.center, tf.sharedMesh.bounds.size);
                }
                break;
        }
    }

    // Each piece belongs to the well it was built on (or, for a trough, beside).
    public static void Join()
    {
        Pieces.RemoveAll(p => !p.Root);
        foreach (var w in Wells.All)
        {
            if (!w.Root) continue;
            var (wall, wind, trough) = ((Transform)null, (Transform)null, (Transform)null);
            foreach (var (t, k) in Pieces)
            {
                var d = Core.Flat(t.position - w.Pos);
                if (k == Wall && d < 0.3f) wall = t;
                else if (k == Windlass && d < 0.3f) wind = t;
                else if (k == Trough && d < 3.5f * 3.5f) trough = t;
            }
            if (wall == w.Wall && wind == w.Windlass && trough == w.Trough) continue;
            (w.Wall, w.Windlass, w.Trough) = (wall, wind, trough);
            Wells.Tiered(w);
            Troughs.Attach(w);
        }
    }

    public static void Clear()
    {
        Ghosts.Clear();
        Fresh.Clear();
        Pieces.Clear();
        Anim.Clear();
    }
}
