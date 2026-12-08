using Sons.Weapon;
using Bolt;
using FMODUnity;
using RedLoader;
using SonsSdk;
using SonsSdk.Networking;
using TheForest.Utils;

namespace WaterWells;

public static class Core
{
    public static bool InGame;
    public static bool Online => BoltNetwork.isRunning;
    public static bool Client => BoltNetwork.isClient;
    public static bool Host => !Client;
    static HarmonyLib.Harmony _h;
    static LemonAction _upd;
    static LemonAction<ESonsScene> _scene;
    static readonly HashSet<string> Seen = new();

    public static void Boot()
    {
        if (AppDomain.CurrentDomain.GetData("waterwells.stop") is Action old) try { old(); } catch (Exception e) { RLog.Error(e); }
        _h = new HarmonyLib.Harmony("waterwells");
        _h.PatchAll(typeof(Core).Assembly);
        Packets.Register(Net.Event);
        _upd = () => Safe(Tick);
        _scene = s => { if (s != ESonsScene.Game) Leave(); };
        GlobalEvents.OnUpdate.Subscribe(_upd);
        SdkEvents.OnSonsSceneInitialized.Subscribe(_scene);
        AppDomain.CurrentDomain.SetData("waterwells.stop", (Action)Stop);
    }

    static void Stop()
    {
        Leave();
        GlobalEvents.OnUpdate.Unsubscribe(_upd);
        SdkEvents.OnSonsSceneInitialized.Unsubscribe(_scene);
        Packets.Unregister(Net.Event);
        _h?.UnpatchSelf();
    }

    public static void Log(object o) => RLog.Msg("[WaterWells] " + o);

    public static void Err(Exception e)
    {
        if (Seen.Add(e.Message)) RLog.Error("[WaterWells] " + e);
    }

    public static void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { Err(e); }
    }

    static void Tick()
    {
        if (!InGame)
        {
            if (LocalPlayer.IsInWorld && LocalPlayer.Transform) Enter();
            return;
        }
        if (!LocalPlayer.Transform) return;
        Wells.Tick();
        Sites.Tick();
    }

    static void Enter()
    {
        InGame = true;
        Wells.Register();
        Wells.Enter();
        Store.Apply();
        if (Client) Net.Hello();
    }

    static void Leave()
    {
        if (!InGame) return;
        InGame = false;
        Sites.Clear();
        Wells.Clear();
    }

    public static float Ground(Vector3 p)
    {
        var t = Terrain.activeTerrain;
        return t ? t.SampleHeight(p) + t.transform.position.y : p.y;
    }

    public static float Flat(Vector3 d) => d.x * d.x + d.z * d.z;

    public static void Sound(string path, Vector3 at)
    {
        if (FMOD_StudioSystem.TryGetInstance(out var fmod, false)) fmod.PlayOneShot(path, at, null);
    }

    public static void Dirt(Vector3 at) => ImpactEffectManager.SpawnSurfaceImpactObject(ImpactEffectManager.ParticleType.Dirt, at, Quaternion.LookRotation(Vector3.up), Vector3.zero, false);

    public static void Splash(Vector3 at) => ImpactEffectManager.SpawnSurfaceImpactObject(ImpactEffectManager.ParticleType.WaterImpact, at, Quaternion.LookRotation(Vector3.up), Vector3.zero, false);
}
