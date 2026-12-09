using HarmonyLib;
using Sons.Crafting.Structures;
using Sons.Physics;
using TheForest.Utils;

namespace WaterWells;

public class Site
{
    public Vector3 Pos, Sum;
    public float Yaw, Last, Grown, NodeGoneAt = -1, RestoredAt = -1;
    public int Digs, Logs;
    public bool Ghost;
    public Transform Heap, Pool;
    public StructureCraftingNode Node;
}

// A spot being dug. Every shovel hole within a step of the first one deepens the same site; the dirt piles up beside it.
// Once it is deep enough, muddy water seeps in and the blueprint of the well appears over the hole.
public static class Sites
{
    public const int Needed = 6;
    const float Join = 1.1f, Apart = 2.8f, Forget = 600, MinSlope = 0.86f;
    const string Seep = "event:/physics/water/water_impact_soft", Shovel = "event:/combat/weapons/stick/stick_dirt";
    public static readonly List<Site> All = new();
    static float _next;

    [HarmonyPatch(typeof(ShovelAnimController), nameof(ShovelAnimController.CreateTerrainDigHole))]
    static class OnHole
    {
        static void Postfix(ShovelAnimController __instance, ref Vector3 position)
        {
            if (!Core.InGame || !LocalPlayer.Transform || !__instance.transform.IsChildOf(LocalPlayer.Transform)) return;
            var p = position;
            var yaw = LocalPlayer.Transform.eulerAngles.y;
            Core.Safe(() =>
            {
                if (Core.Client) Net.Dig(p, yaw);
                else Dig(p, yaw);
            });
        }
    }

    public static Site Near(Vector3 at, float reach)
    {
        Site best = null;
        var min = reach * reach;
        foreach (var s in All)
        {
            var d = Core.Flat(s.Pos - at);
            if (d < min) (min, best) = (d, s);
        }
        return best;
    }

    // Not in water, not on a slope, and not crowding another well or another hole being dug.
    static bool Allowed(Vector3 p, Site self = null)
    {
        if (WaterUtilities.WorldPositionDepthInWater(p + Vector3.up * 0.05f, false) > 0) return false;
        if (Wells.Near(p, Apart) != null || All.Exists(s => s != self && Core.Flat(s.Pos - p) < Apart * Apart)) return false;
        if (Blocked(p)) return false;
        var t = Terrain.activeTerrain;
        if (!t) return false;
        var local = p - t.transform.position;
        return t.terrainData.GetInterpolatedNormal(local.x / t.terrainData.size.x, local.z / t.terrainData.size.z).y >= MinSlope;
    }

    // A stump, trunk or rock standing where the well would go.
    static bool Blocked(Vector3 p)
    {
        var me = LocalPlayer.Transform ? LocalPlayer.Transform.root : null;
        foreach (var c in Physics.OverlapSphere(p + Vector3.up * 1.1f, 0.6f, -1, QueryTriggerInteraction.Ignore))
            if (c && !c.attachedRigidbody && c.GetIl2CppType().Name != "TerrainCollider" && c.transform.root != me) return true;
        return false;
    }

    // Host only.
    public static void Dig(Vector3 p, float yaw)
    {
        if (Wells.Near(p, Join + 0.5f) != null) return;
        var s = Near(p, Join);
        if (s == null)
        {
            if (!Allowed(p)) return;
            s = new Site { Yaw = yaw };
            All.Add(s);
        }
        if (s.Ghost) return;
        s.Sum += p;
        s.Digs++;
        s.Pos = s.Sum / s.Digs;
        s.Pos.y = Core.Ground(s.Pos);
        s.Last = Time.time;
        if (s.Digs >= Needed)
        {
            // The hole wandered as it was dug: it must still be a fair place for a well.
            if (!Allowed(s.Pos, s))
            {
                Drop(s);
                return;
            }
            s.Ghost = true;
            Wells.PlaceGhost(s);
        }
        Show(s, true);
        Net.Site(s);
    }

    // Clients mirror what the host decides.
    public static void Heard(Vector3 pos, float yaw, int digs, bool ghost, bool gone)
    {
        var s = Near(pos, 0.6f);
        if (gone)
        {
            if (s != null) Remove(s);
            return;
        }
        if (s == null)
        {
            s = new Site();
            All.Add(s);
        }
        var fx = digs > s.Digs;
        (s.Pos, s.Yaw, s.Digs, s.Ghost, s.Last) = (pos, yaw, digs, ghost, Time.time);
        Show(s, fx);
    }

    public static void Restore(Vector3 pos, float yaw, int logs)
    {
        if (Near(pos, 0.5f) != null) return;
        var s = new Site { Pos = pos, Yaw = yaw, Digs = Needed, Ghost = true, Logs = logs, Last = Time.time, RestoredAt = Time.time };
        All.Add(s);
        Show(s, false);
    }

    static Vector3 HeapPos(Site s) => s.Pos + Quaternion.Euler(0, s.Yaw, 0) * Wells.HeapAt;

    static void Show(Site s, bool fx)
    {
        if (!s.Heap)
        {
            s.Heap = Wells.Part(null, "WaterWellsHeap", Wells.Heap, Vector3.zero, Wells.HeapSize);
            s.Heap.position = HeapPos(s) + s.Heap.localPosition;
            s.Heap.rotation = Quaternion.Euler(0, s.Yaw + 35, 0);
            s.Heap.localScale *= 0.001f;
        }
        if (fx)
        {
            Core.Dirt(HeapPos(s) + Vector3.up * 0.2f);
            Core.Sound(Shovel, HeapPos(s));
        }
        if (s.Ghost && !s.Pool)
        {
            s.Pool = new GameObject("WaterWellsSeep").transform;
            s.Pool.SetPositionAndRotation(s.Pos, Quaternion.Euler(0, s.Yaw, 0));
            Wells.Part(s.Pool, "Mud", Wells.Heap, new Vector3(0, 0.005f, 0), new Vector3(Wells.Pool, 0.04f, Wells.Pool));
            Wells.Part(s.Pool, "Water", Wells.Liquid, new Vector3(0, 0.05f, 0), new Vector3(Wells.Pool * 0.8f, 0.002f, Wells.Pool * 0.8f));
            if (fx)
            {
                Core.Splash(s.Pos + Vector3.up * 0.05f);
                Core.Sound(Seep, s.Pos);
            }
        }
    }

    // The heap grows over a second after each dig, to the size the digging so far has earned.
    static void Grow(Site s)
    {
        if (!s.Heap) return;
        var want = Mathf.Clamp01(s.Digs / (float)Needed);
        if (Mathf.Approximately(s.Grown, want)) return;
        s.Grown = Mathf.MoveTowards(s.Grown, want, Time.deltaTime * 0.6f);
        var b = Wells.Heap.Mesh.bounds;
        var full = new Vector3(Wells.HeapSize.x / b.size.x, Wells.HeapSize.y / b.size.y, Wells.HeapSize.z / b.size.z);
        var k = Mathf.Sqrt(Mathf.Max(0.001f, s.Grown));
        s.Heap.localScale = new Vector3(full.x * k, full.y * Mathf.Max(0.001f, s.Grown), full.z * k);
        s.Heap.position = HeapPos(s) - s.Heap.rotation * new Vector3(b.center.x * s.Heap.localScale.x, b.min.y * s.Heap.localScale.y, b.center.z * s.Heap.localScale.z);
    }

    static readonly List<(StructureCraftingNode Node, float At)> Fresh = new();

    // The node is announced before it is moved into place, so it is matched to its site a frame later.
    public static void Linked(StructureCraftingNode node) => Fresh.Add((node, Time.time));

    static void Link()
    {
        foreach (var f in Fresh.ToList())
        {
            var node = f.Node;
            var s = node ? All.Find(x => x.Ghost && Core.Flat(x.Pos - node.transform.position) < 0.8f) : null;
            if (s != null) Attach(s, node);
            if (s != null || !node || Time.time - f.At > 3) Fresh.Remove(f);
        }
    }

    static void Attach(Site s, StructureCraftingNode node)
    {
        s.Node = node;
        s.NodeGoneAt = -1;
        if (Core.Host)
            for (var i = node.CountAddedIngredients(); i < s.Logs; i++)
                if (!node.TryAddIngredient(Wells.LogId, 1, false)) break;
    }

    // The well is up: its own heap and pool take over.
    public static void Built(Well w)
    {
        if (Near(w.Pos, 0.8f) is { } s) Remove(s, false);
    }

    static void Remove(Site s, bool fx = true)
    {
        if (fx && s.Heap) Core.Dirt(s.Heap.position + Vector3.up * 0.2f);
        if (s.Heap) Object.Destroy(s.Heap.gameObject);
        if (s.Pool) Object.Destroy(s.Pool.gameObject);
        All.Remove(s);
    }

    public static void Clear()
    {
        foreach (var s in All.ToList()) Remove(s, false);
        All.Clear();
        Fresh.Clear();
    }

    public static void Tick()
    {
        foreach (var s in All) Grow(s);
        if (Fresh.Count > 0) Link();
        if (Time.time < _next || !Core.Host) return;
        _next = Time.time + 1;
        foreach (var s in All.ToList())
        {
            if (!s.Ghost)
            {
                if (Time.time - s.Last > Forget) Drop(s);
                continue;
            }
            if (s.Node)
            {
                s.Logs = s.Node.CountAddedIngredients();
                continue;
            }
            // A loaded game brings built wells back by itself, but not a half-built blueprint.
            if (s.RestoredAt >= 0)
            {
                if (Time.time - s.RestoredAt < 5) continue;
                s.RestoredAt = -1;
                Wells.PlaceGhost(s);
                continue;
            }
            // The blueprint is gone. If no well stands there a moment later, it was cancelled.
            if (s.NodeGoneAt < 0) s.NodeGoneAt = Time.time;
            else if (Time.time - s.NodeGoneAt > 3) Drop(s);
        }
    }

    static void Drop(Site s)
    {
        Net.Site(s, true);
        Remove(s);
    }
}
