using TheForest.World;
using Sons.Ai.Vail.StimuliTypes;
using Sons.Gui.Input;
using Sons.Input;
using SonsSdk;
using TheForest.Utils;

namespace WaterWells;

// A trough beside a windlass well. Cranking the windlass tips a bucket into it; rain tops it up. While it holds water,
// animals take it for a drinking place like any stream (the game's own water stimulus), and garden beds nearby draw on it.
// In winter it freezes solid (it is a shallow wooden bowl): ice on top, nothing to drink, pour or draw, and snow does not fill it.
public static class Troughs
{
    const float Max = Upgrades.TroughMax, Bottom = Upgrades.TroughBottom, Top = Upgrades.TroughTop;
    const float Axis = 0.261f, Inner = 0.215f, Length = 1.5f;      // the bowl, from the model
    const float CrankReach = 2.1f, AnimalSip = 0.5f;
    public const float BedSip = 0.5f;

    static GameObject _stimTemplate, _stimHolder;
    static Mesh _quad;
    static Transform _prompt;
    static Well _target;
    static float _nextHost;

    // ---------------------------------------------------------------- pieces

    public static void Attach(Well w)
    {
        if (!w.Trough)
        {
            if (w.Stim) Object.Destroy(w.Stim);
            (w.TroughWater, w.Stim) = (null, null);
            return;
        }
        if (!Core.Ds && !w.TroughWater)
        {
            var go = new GameObject("Water") { layer = Wells.Liquid.Layer };
            w.TroughWater = go.transform;
            w.TroughWater.SetParent(w.Trough, false);
            go.AddComponent<MeshFilter>().sharedMesh = Quad();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = Wells.Liquid.Mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            w.TroughShown = w.TroughVol;
        }
        Show(w, true);
        Anim.Rig(w);
    }

    // A flat rectangle of water the length of the bowl; its width follows the round bottom as it fills.
    static Mesh Quad()
    {
        if (_quad) return _quad;
        _quad = new Mesh { name = "WaterWellsTroughWater", hideFlags = HideFlags.HideAndDontSave };
        _quad.vertices = new[] { new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 0, -0.5f), new Vector3(0.5f, 0, 0.5f), new Vector3(-0.5f, 0, 0.5f) };
        _quad.uv = new[] { new Vector2(0, 0), new Vector2(3, 0), new Vector2(3, 1), new Vector2(0, 1) };
        _quad.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
        _quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        _quad.RecalculateBounds();
        _quad.RecalculateTangents();
        return _quad;
    }

    static void Show(Well w, bool snap)
    {
        if (w.Trough && Core.Host) Stim(w, w.TroughVol >= 1 && !Wells.Winter);
        if (!w.TroughWater) return;
        Ice(w);
        var vol = Anim.Busy(w) ? w.TroughShown : w.TroughVol;
        if (!Anim.Busy(w)) w.TroughShown = w.TroughVol;
        var y = Mathf.Lerp(Bottom, Top, Mathf.Clamp01(vol / Max));
        var cur = w.TroughWater.localPosition.y;
        if (!snap) y = Mathf.MoveTowards(cur, y, Time.deltaTime * 0.04f);
        var h = Mathf.Clamp(Axis - y, -Inner, Inner);
        var width = 2 * Mathf.Sqrt(Mathf.Max(0, Inner * Inner - h * h)) * 0.97f;
        w.TroughWater.localPosition = new Vector3(0, y, 0);
        w.TroughWater.localScale = new Vector3(Length, 1, Mathf.Max(0.01f, width));
        w.TroughWater.gameObject.SetActive(vol > 0.05f);
    }

    static void Ice(Well w)
    {
        var mat = Wells.Winter && Wells.Frost.Mat ? Wells.Frost.Mat : Wells.Liquid.Mat;
        var mr = w.TroughWater.GetComponent<MeshRenderer>();
        if (mr && mat && mr.sharedMaterial != mat) mr.sharedMaterial = mat;
    }

    public static void Poured(Well w)
    {
        w.TroughShown = w.TroughVol;
    }

    // ---------------------------------------------------------------- animals

    static GameObject Template()
    {
        if (_stimTemplate) return _stimTemplate;
        foreach (var s in Resources.FindObjectsOfTypeAll<WaterStimuli>())
        {
            if (!s || !s.gameObject.scene.IsValid() || s.GetComponents<Component>().Length > 2) continue;
            _stimHolder = new GameObject("WaterWellsStimuli");
            _stimHolder.SetActive(false);
            Object.DontDestroyOnLoad(_stimHolder);
            _stimTemplate = Object.Instantiate(s.gameObject, _stimHolder.transform);
            _stimTemplate.name = "WaterWellsTroughStimulus";
            Core.Mute(_stimTemplate);
            return _stimTemplate;
        }
        return null;
    }

    // (Only where the animals think: the host, or a dedicated server.)
    static void Stim(Well w, bool on)
    {
        if (!on)
        {
            if (w.Stim && w.Stim.activeSelf) w.Stim.SetActive(false);
            return;
        }
        if (!w.Stim)
        {
            if (Template() is not { } t) return;
            w.Stim = Object.Instantiate(t);
            w.Stim.name = "WaterWellsTroughStimulus";
            w.Stim.transform.position = w.Trough.position + Vector3.up * 0.1f;
            w.Stim.SetActive(true);
            w.LastStim = w.Stim.GetComponent<WaterStimuli>()._lastInteractedTime;
        }
        else if (!w.Stim.activeSelf) w.Stim.SetActive(true);
    }

    // ---------------------------------------------------------------- crank

    public static bool Aiming => _target != null;

    static Vector3 Handle(Well w) => w.Windlass.TransformPoint(new Vector3(-1.5f, 0.78f, 0));

    static bool CanCrank(Well w) => w.Windlass && w.Trough && w.Vol >= 1 && w.TroughVol <= Max - 1 && !Anim.Busy(w) && !w.Frozen && !Wells.Winter;

    static void Prompt()
    {
        _target = null;
        var cam = LocalPlayer.MainCamTr;
        if (cam && !LocalPlayer.IsInMidAction)
        {
            var me = LocalPlayer.Transform.position;
            foreach (var w in Wells.All)
            {
                if (!w.Windlass || !w.Trough) continue;
                var h = Handle(w);
                if ((h - me).sqrMagnitude > CrankReach * CrankReach) continue;
                if (Vector3.Dot(cam.forward, (h - cam.position).normalized) < 0.8f || !CanCrank(w)) continue;
                _target = w;
                break;
            }
        }
        if (_target == null)
        {
            if (_prompt && _prompt.gameObject.activeSelf) _prompt.gameObject.SetActive(false);
            return;
        }
        if (!_prompt) _prompt = SonsUiTools.CreateLinkUi(null, "screen.take", 4f, true).transform;
        _prompt.position = Handle(_target) + Vector3.up * 0.1f;
        if (!_prompt.gameObject.activeSelf) _prompt.gameObject.SetActive(true);
        if (InputSystem.InputMapping.@default.Take.WasPerformedThisFrame())
        {
            if (Core.Client) Net.Crank(_target);
            else Crank(_target);
        }
    }

    // Host: one bucket from the well into the trough.
    public static void Crank(Well w)
    {
        if (w == null || !CanCrank(w)) return;
        w.Vol = Mathf.Max(0, w.Vol - 1);
        w.TroughVol = Mathf.Min(Max, w.TroughVol + 1);
        Wells.Show(w, false);
        Net.Water(w);
        Net.Trough(w, true);
        Anim.Start(w, true);
        Show(w, false);
    }

    public static void Heard(Well w, float vol, bool crank)
    {
        w.TroughVol = vol;
        if (crank) Anim.Start(w, true);
        Show(w, false);
    }

    // ---------------------------------------------------------------- garden beds

    // Garden Beds asks this when a bed needs water: a trough with water within reach gives a bed's worth. Host only.
    public static bool TryDraw(Vector3 at, float reach)
    {
        if (!Core.Host) return false;
        foreach (var w in Wells.All)
        {
            if (!w.Trough || Wells.Winter || w.TroughVol < BedSip || Core.Flat(w.Trough.position - at) > reach * reach) continue;
            w.TroughVol -= BedSip;
            Show(w, false);
            Net.Trough(w, false);
            return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- per frame

    public static void Tick()
    {
        foreach (var w in Wells.All)
            if (w.TroughWater) Show(w, false);
        if (!Core.Ds && LocalPlayer.Transform) Prompt();
        if (!Core.Host || Time.time < _nextHost) return;
        var dt = _nextHost <= 0 ? 0 : 2 + (Time.time - _nextHost);
        _nextHost = Time.time + 2;
        var rain = WeatherSystem.Instance && WeatherSystem.Instance.IsRaining && !Wells.Winter;
        foreach (var w in Wells.All)
        {
            if (!w.Trough) continue;
            var before = w.TroughVol;
            // An animal drank: the stimulus records when.
            if (w.Stim && w.Stim.GetComponent<WaterStimuli>() is { } s && s._lastInteractedTime > w.LastStim + 0.01f)
            {
                w.LastStim = s._lastInteractedTime;
                w.TroughVol = Mathf.Max(0, w.TroughVol - AnimalSip);
            }
            if (rain && dt > 0) w.TroughVol = Mathf.Min(Max, w.TroughVol + dt / 90f);
            if (Mathf.FloorToInt(before * 2) != Mathf.FloorToInt(w.TroughVol * 2)) Net.Trough(w, false);
            Show(w, false);
        }
    }

    public static void Clear()
    {
        _target = null;
        if (_prompt && _prompt.gameObject) _prompt.gameObject.SetActive(false);
        _prompt = null;
        if (_stimHolder) Object.Destroy(_stimHolder);
        (_stimHolder, _stimTemplate) = (null, null);
        _nextHost = 0;
    }
}
