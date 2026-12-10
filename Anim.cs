namespace WaterWells;

// Short, eased movements that run only while they play: a stone dropping into a wall, the windlass lowering the bucket
// and bringing it up full.
public static class Anim
{
    class Falling
    {
        public Transform T;
        public Vector3 To;
        public float Start, Height;
        public bool Stone;
    }

    static readonly List<Falling> Drops = new();

    public static void Drop(Transform t, float height, bool stone)
    {
        if (!t || Drops.Exists(d => d.T == t)) return;
        Drops.Add(new Falling { T = t, To = t.localPosition, Start = Time.time, Height = height, Stone = stone });
        t.localPosition = t.localPosition + Vector3.up * height;
    }

    // ---------------------------------------------------------------- the windlass

    public class Crank
    {
        public Well W;
        public Transform Axle, Bucket, Rope, Water;
        public float Start, Depth, Angle;
        public bool Splashed;
    }

    static readonly List<Crank> Cranks = new();
    public static bool Busy(Well w) => Cranks.Exists(c => c.W == w);

    // Only one-shot events: a looping or ambient one (rope_slide, wind_wood_structure_creaking) started with PlayOneShot
    // never stops and turns into a constant noise at the well.
    const string Rope = "event:/SotF Events/player sounds/Build Sounds/build_rope";

    const float Down = 1.7f, Wait = 0.5f, Up = 2.3f;

    // The bucket hangs from the axle on its rope; set up once per windlass when it is built.
    public static void Rig(Well w)
    {
        if (Core.Ds || !w.Windlass) return;
        var root = w.Windlass;
        if (!root.Find("rope_line")) Models.Add(root, "rope_line", root.gameObject.layer, false).localPosition = new Vector3(0, AxleY, 0);
        var bucket = root.Find("bucket");
        if (bucket && !bucket.Find("Water"))
        {
            var wt = Wells.Part(bucket, "Water", Wells.Still, new Vector3(0, -0.2f, 0), new Vector3(0.25f, 0.002f, 0.25f));
            wt.gameObject.SetActive(false);
        }
        Hang(root, bucket ? bucket.localPosition : new Vector3(0, BucketRest, RopeZ));
        Bucket.Show(w);
    }

    const float AxleY = Upgrades.AxleY, RopeZ = Upgrades.RopeZ, BucketRest = Upgrades.BucketRest;

    // The rope runs from where it leaves the axle down to the bucket's bail.
    static void Hang(Transform root, Vector3 bucket)
    {
        var rope = root.Find("rope_line");
        if (!rope) return;
        var top = new Vector3(0, AxleY - 0.085f, RopeZ);
        var d = bucket - top;
        rope.localPosition = top - new Vector3(0, 0, RopeZ);
        rope.localRotation = Quaternion.FromToRotation(Vector3.down, d.normalized);
        rope.localScale = new Vector3(1, Mathf.Max(0.02f, d.magnitude), 1);
    }

    public static void Start(Well w)
    {
        if (Core.Ds || !w.Windlass || Busy(w)) return;
        var root = w.Windlass;
        var c = new Crank
        {
            W = w, Start = Time.time,
            Axle = root.Find("windlass_axle"), Bucket = root.Find("bucket"), Rope = root.Find("rope_line"),
        };
        if (!c.Axle || !c.Bucket) return;
        c.Water = c.Bucket.Find("Water");
        // Down to the water inside the wall, in the windlass's space.
        var surface = w.Water ? root.InverseTransformPoint(w.Water.position).y : 0.2f;
        c.Depth = Mathf.Max(0.2f, BucketRest - (surface + 0.32f));
        if (c.Water) c.Water.gameObject.SetActive(false);
        Cranks.Add(c);
        Core.Sound(Rope, root.position + Vector3.up * AxleY);
    }

    static float Ease(float t) => t * t * (3 - 2 * t);

    static void Step(Crank c)
    {
        var t = Time.time - c.Start;
        var root = c.W.Windlass;
        var rest = new Vector3(0, BucketRest, RopeZ);
        var spin = 1 / 0.09f * Mathf.Rad2Deg;   // degrees of axle per metre of rope
        Vector3 at;
        if (t < Down)
        {
            var k = Ease(t / Down);
            at = rest + Vector3.down * c.Depth * k;
            c.Angle = c.Depth * k * spin;
        }
        else if (t < Down + Wait)
        {
            at = rest + Vector3.down * (c.Depth + 0.08f * Mathf.Sin((t - Down) / Wait * Mathf.PI));
            if (!c.Splashed)
            {
                c.Splashed = true;
                Core.Splash(root.TransformPoint(at + Vector3.down * 0.35f));
                Core.Sound("event:/physics/water/water_impact_soft", root.TransformPoint(at));
                Bucket.Show(c.W, true);
            }
        }
        else if (t < Down + Wait + Up)
        {
            var k = Ease((t - Down - Wait) / Up);
            at = rest + Vector3.down * c.Depth * (1 - k);
            c.Angle = c.Depth * (1 - k) * spin;
        }
        else
        {
            Finish(c);
            return;
        }
        c.Bucket.localPosition = at;
        c.Bucket.localRotation = Quaternion.identity;
        if (c.Axle) c.Axle.localRotation = Quaternion.Euler(c.Angle, 0, 0);
        Hang(root, at);
    }

    static void Finish(Crank c)
    {
        if (c.Bucket)
        {
            c.Bucket.localPosition = new Vector3(0, BucketRest, RopeZ);
            c.Bucket.localRotation = Quaternion.identity;
        }
        if (c.Axle) c.Axle.localRotation = Quaternion.identity;
        if (c.W.Windlass) Hang(c.W.Windlass, new Vector3(0, BucketRest, RopeZ));
        // Up and full: the bucket's water shows its level and you can drink from it now.
        Cranks.Remove(c);
        Bucket.Show(c.W);
        Wells.Show(c.W, true);
    }

    public static void Tick()
    {
        for (var i = Drops.Count - 1; i >= 0; i--)
        {
            var d = Drops[i];
            if (!d.T)
            {
                Drops.RemoveAt(i);
                continue;
            }
            var k = Mathf.Clamp01((Time.time - d.Start) / 0.32f);
            // Falls (accelerating), then settles with a small bounce.
            var y = k < 1 ? (1 - k * k) * d.Height : 0;
            d.T.localPosition = d.To + Vector3.up * y;
            if (k >= 1)
            {
                Drops.RemoveAt(i);
                var at = d.T.position;
                if (d.Stone) Core.Dirt(at);
            }
        }
        for (var i = Cranks.Count - 1; i >= 0; i--)
        {
            var c = Cranks[i];
            if (!c.W.Windlass || !c.Bucket)
            {
                Cranks.RemoveAt(i);
                continue;
            }
            Step(c);
        }
    }

    public static void Clear()
    {
        Drops.Clear();
        Cranks.Clear();
    }
}
