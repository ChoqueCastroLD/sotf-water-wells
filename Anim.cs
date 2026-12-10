namespace WaterWells;

// Short, eased movements that run only while they play: a stone dropping into a wall, the windlass lowering the bucket,
// bringing it up and tipping it into the trough.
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
        public bool Pour, Splashed, Poured, Lifting;
        public Vector3 PourAt;      // above the trough, in the windlass's space
    }

    static readonly List<Crank> Cranks = new();
    public static bool Busy(Well w) => Cranks.Exists(c => c.W == w);

    const float Down = 1.7f, Wait = 0.5f, Up = 2.3f, Swing = 1.1f, Tip = 1.2f, Back = 1.0f;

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

    public static void Start(Well w, bool pour)
    {
        if (Core.Ds || !w.Windlass || Busy(w)) return;
        var root = w.Windlass;
        var c = new Crank
        {
            W = w, Start = Time.time, Pour = pour,
            Axle = root.Find("windlass_axle"), Bucket = root.Find("bucket"), Rope = root.Find("rope_line"),
        };
        if (!c.Axle || !c.Bucket) return;
        c.Water = c.Bucket.Find("Water");
        // Down to the water inside the wall, in the windlass's space.
        var surface = w.Water ? root.InverseTransformPoint(w.Water.position).y : 0.2f;
        c.Depth = Mathf.Max(0.2f, BucketRest - (surface + 0.32f));
        if (pour && w.Trough)
        {
            var p = root.InverseTransformPoint(w.Trough.position + Vector3.up * 0.75f);
            c.PourAt = new Vector3(Mathf.Clamp(p.x, -0.4f, 0.4f), 0.95f, Mathf.Clamp(p.z, -1.6f, 1.6f));
        }
        else c.Pour = false;
        Cranks.Add(c);
        Core.Sound("event:/player/foley/climb/rope_slide", root.position + Vector3.up * AxleY);
        Core.Sound("event:/ambient/wind/wind_wood_structure_creaking", root.position + Vector3.up * AxleY);
    }

    static float Ease(float t) => t * t * (3 - 2 * t);

    static void Step(Crank c)
    {
        var t = Time.time - c.Start;
        var root = c.W.Windlass;
        var rest = new Vector3(0, BucketRest, RopeZ);
        var spin = 1 / 0.09f * Mathf.Rad2Deg;   // degrees of axle per metre of rope
        Vector3 at;
        var tilt = 0f;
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
                if (c.Water) c.Water.gameObject.SetActive(true);
            }
        }
        else if (t < Down + Wait + Up)
        {
            var k = Ease((t - Down - Wait) / Up);
            at = rest + Vector3.down * c.Depth * (1 - k);
            c.Angle = c.Depth * (1 - k) * spin;
            if (!c.Lifting)
            {
                c.Lifting = true;
                Core.Sound("event:/ambient/wind/wind_wood_structure_creaking", root.position + Vector3.up * AxleY);
            }
        }
        else if (c.Pour && t < Down + Wait + Up + Swing + Tip + Back)
        {
            var s = t - Down - Wait - Up;
            if (s < Swing) at = Vector3.Lerp(rest, c.PourAt, Ease(s / Swing));
            else if (s < Swing + Tip)
            {
                at = c.PourAt;
                var k = (s - Swing) / Tip;
                tilt = Mathf.Sin(Mathf.Min(1, k * 1.6f) * Mathf.PI * 0.5f) * 105 * (1 - Mathf.Max(0, k - 0.75f) * 4);
                if (!c.Poured && k > 0.3f)
                {
                    c.Poured = true;
                    Troughs.Poured(c.W);
                    if (c.Water) c.Water.gameObject.SetActive(false);
                    if (c.W.Trough)
                    {
                        Core.Splash(c.W.Trough.position + Vector3.up * 0.25f);
                        Core.Sound("event:/physics/water/water_impact_soft", c.W.Trough.position);
                    }
                }
            }
            else at = Vector3.Lerp(c.PourAt, rest, Ease((s - Swing - Tip) / Back));
        }
        else
        {
            Finish(c);
            Cranks.Remove(c);
            return;
        }
        c.Bucket.localPosition = at;
        // Tip over the trough: about the bucket's side away from the well, the bail swinging with it.
        var away = new Vector3(c.PourAt.x, 0, c.PourAt.z).normalized;
        c.Bucket.localRotation = tilt > 0 ? Quaternion.AngleAxis(tilt, Vector3.Cross(Vector3.up, away)) : Quaternion.identity;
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
        if (c.Water) c.Water.gameObject.SetActive(!c.Pour && c.Splashed);
        if (c.Axle) c.Axle.localRotation = Quaternion.identity;
        if (c.W.Windlass) Hang(c.W.Windlass, new Vector3(0, BucketRest, RopeZ));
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
                if (d.Stone)
                {
                    Core.Sound("event:/physics/rock/rock_impact_heavy", at);
                    Core.Dirt(at);
                }
                else Core.Sound("event:/physics/wood/wood_impact_heavy", at);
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
