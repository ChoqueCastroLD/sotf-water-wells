using Sons.Gui.Input;
using Sons.Input;
using SonsSdk;
using TheForest.Utils;

namespace WaterWells;

// The windlass's bucket. Turning the crank lowers it into the well and brings up a bucketful (taken from the well);
// you then drink or fill a pot from the bucket, its water dropping with each, until it is empty and you crank again.
public static class Bucket
{
    public const float Max = 3;
    const float CrankReach = 2.1f;
    // The water inside the bucket model (its pivot is the bail's top): empty at the bottom, full just under the rim.
    const float Low = -0.37f, High = -0.2f, NarrowWidth = 0.22f, WideWidth = 0.255f;

    static Transform _prompt;
    static Well _target;

    public static bool Aiming => _target != null;

    // Where the bucket's water is, in the world, while it hangs at rest.
    public static Vector3 WaterAt(Well w) =>
        w.Windlass.TransformPoint(new Vector3(0, Upgrades.BucketRest + Mathf.Lerp(Low, High, Mathf.Clamp01(w.Bucket / Max)), Upgrades.RopeZ));

    // ---------------------------------------------------------------- the water in it

    // (While the crank turns the animation decides: none until the bucket comes out of the water, then full.)
    public static void Show(Well w, bool rising = false)
    {
        if (Core.Ds || !w.Windlass || Anim.Busy(w) && !rising) return;
        var water = w.Windlass.Find("bucket/Water");
        if (!water || !Wells.Still.Mesh) return;
        var k = Mathf.Clamp01(w.Bucket / Max);
        var b = Wells.Still.Mesh.bounds;
        var width = Mathf.Lerp(NarrowWidth, WideWidth, k);
        water.localScale = new Vector3(width / b.size.x, water.localScale.y, width / b.size.z);
        water.localPosition = new Vector3(-b.center.x * water.localScale.x, Mathf.Lerp(Low, High, k) - b.min.y * water.localScale.y, -b.center.z * water.localScale.z);
        water.gameObject.SetActive(rising || w.Bucket > 0.05f);
    }

    // ---------------------------------------------------------------- crank

    static Vector3 Handle(Well w) => w.Windlass.TransformPoint(new Vector3(-1.5f, 0.78f, 0));

    static bool CanCrank(Well w) => w.Windlass && w.Vol >= 1 && w.Bucket < 1 && !Anim.Busy(w);

    static void Prompt()
    {
        _target = null;
        var cam = LocalPlayer.MainCamTr;
        if (cam && !LocalPlayer.IsInMidAction)
        {
            var me = LocalPlayer.Transform.position;
            foreach (var w in Wells.All)
            {
                if (!w.Windlass) continue;
                var h = Handle(w);
                if ((h - me).sqrMagnitude > CrankReach * CrankReach) continue;
                if (Vector3.Dot(cam.forward, (h - cam.position).normalized) < 0.8f || !CanCrank(w)) continue;
                _target = w;
                break;
            }
        }
        if (_target == null)
        {
            if (_prompt && _prompt.gameObject.activeSelf)
            {
                Picture();
                _prompt.gameObject.SetActive(false);
            }
            return;
        }
        if (!_prompt) _prompt = SonsUiTools.CreateLinkUi(null, "screen.take", 4f, true).transform;
        _prompt.position = Handle(_target) + Vector3.up * 0.1f;
        if (!_prompt.gameObject.activeSelf) _prompt.gameObject.SetActive(true);
        NoPicture();
        if (InputSystem.InputMapping.@default.Take.WasPerformedThisFrame())
        {
            if (Core.Client) Net.Crank(_target);
            else Crank(_target);
        }
    }

    // The take prompt shows an item picture (a stone) beside the key. Its UI comes from a pool the game shares between
    // all prompts, so the picture is hidden only while ours is showing, and given back when it hides.
    static GameObject _bare;
    static readonly List<UnityEngine.UI.RawImage> Hidden = new();

    static void NoPicture()
    {
        var go = _prompt.GetComponent<LinkUiElement>() is { } l ? l.GetUiGameObject() : null;
        if (go == _bare) return;
        Picture();
        if (!go) return;
        foreach (var r in go.GetComponentsInChildren<UnityEngine.UI.RawImage>(true))
            if (r.enabled)
            {
                r.enabled = false;
                Hidden.Add(r);
            }
        _bare = go;
    }

    static void Picture()
    {
        foreach (var r in Hidden)
            if (r) r.enabled = true;
        Hidden.Clear();
        _bare = null;
    }

    // Host: a bucketful from the well (as much as it has, up to three draws).
    public static void Crank(Well w)
    {
        if (w == null || !CanCrank(w)) return;
        var take = Mathf.Min(Max, Mathf.Floor(w.Vol));
        w.Vol -= take;
        w.Bucket = take;
        Anim.Start(w);
        Wells.Show(w, false);
        Net.Water(w, true);
    }

    // ---------------------------------------------------------------- per frame

    public static void Tick()
    {
        if (!Core.Ds && LocalPlayer.Transform) Prompt();
    }

    public static void Clear()
    {
        _target = null;
        Picture();
        if (_prompt && _prompt.gameObject) _prompt.gameObject.SetActive(false);
        _prompt = null;
    }
}
