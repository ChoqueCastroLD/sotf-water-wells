using Sons.Weapon;
using Bolt;
using FMODUnity;
using RedLoader;
using RedLoader.Utils;
using SonsSdk;
using SonsSdk.Networking;
using TheForest.Utils;

namespace WaterWells;

public static class Core
{
    public static bool InGame;
    // A dedicated server: no player, no camera, no screen. It keeps the sites and the water and answers the players.
    public static bool Ds => LoaderEnvironment.IsDedicatedServer;
    // Set when a world has started (the server has no player to wait for).
    public static bool Started;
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
        _scene = s => { if (s != ESonsScene.Game) { Started = false; Leave(); } };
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

    // Copies of the game's water objects must stay silent: a lake's or a stream's sound emitters would play at the well.
    public static void Mute(GameObject go)
    {
        foreach (var c in go.GetComponentsInChildren<Component>(true))
        {
            if (!c || c is Transform) continue;
            var n = c.GetIl2CppType().Name;
            if (n.Contains("Emitter") || n.Contains("Audio") || n.Contains("Sound") || n.Contains("Fmod") || n.Contains("FMOD")) Object.DestroyImmediate(c);
        }
    }

    public static void Err(Exception e)
    {
        if (Seen.Add(e.Message)) RLog.Error("[WaterWells] " + e);
    }

    public static void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { Err(e); }
    }

    // A server has no player to wait for, but the world it starts with has no ground for a while yet: the sites it puts
    // back would be judged against nothing. (Asked twice a second, only until it is there.)
    static float _groundAt;
    static bool GroundReady()
    {
        if (Time.time < _groundAt) return false;
        _groundAt = Time.time + 0.5f;
        return Terrain.activeTerrain && Physics.Raycast(new Vector3(0, 1000, 0), Vector3.down, 2000, ~0, QueryTriggerInteraction.Ignore);
    }

    static void Tick()
    {
        if (!InGame)
        {
            if (Ds ? Started && GroundReady() : LocalPlayer.IsInWorld && LocalPlayer.Transform) Enter();
            return;
        }
        if (!Ds && !LocalPlayer.Transform) return;
        Wells.Tick();
        Sites.Tick();
        Upgrades.Tick();
        Troughs.Tick();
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
        Troughs.Clear();
        Upgrades.Clear();
        Wells.Clear();
    }

    public static float Ground(Vector3 p)
    {
        var t = Terrain.activeTerrain;
        return t ? t.SampleHeight(p) + t.transform.position.y : p.y;
    }

    public static float Flat(Vector3 d) => d.x * d.x + d.z * d.z;

    // Nobody hears or sees anything on a dedicated server.
    public static void Sound(string path, Vector3 at)
    {
        if (!Ds && FMOD_StudioSystem.TryGetInstance(out var fmod, false)) fmod.PlayOneShot(path, at, null);
    }

    public static void Dirt(Vector3 at)
    {
        if (!Ds) ImpactEffectManager.SpawnSurfaceImpactObject(ImpactEffectManager.ParticleType.Dirt, at, Quaternion.LookRotation(Vector3.up), Vector3.zero, false);
    }

    public static void Splash(Vector3 at)
    {
        if (!Ds) ImpactEffectManager.SpawnSurfaceImpactObject(ImpactEffectManager.ParticleType.WaterImpact, at, Quaternion.LookRotation(Vector3.up), Vector3.zero, false);
    }
}
