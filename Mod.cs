using SonsSdk;
using SonsSdk.Attributes;

namespace WaterWells;

public class WaterWellsMod : SonsMod, ICustomSaveable<Data>, IOnBeforeLoadSaveReceiver
{
    // Only on the official RedLoader (OfficialLoader.cs): on Modstoke the mod is not registered at all.
    protected override void OnPreSupportModule() => OfficialLoader.Check("Water Wells");

    public string Name => "WaterWells";
    public bool IncludeInPlayerSave => false;
    public Data Save() => Store.Save();
    public void Load(Data data) => Store.Load(data);

    bool _setup;

    protected override void OnSdkInitialized()
    {
        if (OfficialLoader.Missing) return;
        Setup();
    }

    // (A dedicated server never calls OnSdkInitialized: it sets up before the save is read, and has no player to wait
    // for, the world being up is enough.)
    public void OnBeforeLoadSave()
    {
        if (OfficialLoader.Missing) return;
        Setup();
    }

    protected override void OnGameStart()
    {
        if (OfficialLoader.Missing) return;
        Setup();
        Core.Started = true;
    }

    void Setup()
    {
        if (_setup) return;
        _setup = true;
        SonsSaveTools.Register(this);
        Core.Boot();
    }
}

public class Data
{
    public int Version = 1;
    // Wells under construction: x, y, z, yaw, logs added.
    public List<float[]> Sites = new();
    // Finished wells: x, y, z, water.
    public List<float[]> Wells = new();
    // Unfinished wall/windlass/trough blueprints: kind, x, y, z, yaw, pieces added.
    public List<float[]> Upgrades = new();
}

static class Store
{
    public static Data Pending;

    public static Data Save()
    {
        var d = new Data();
        if (Core.Client) return d;
        foreach (var s in Sites.All)
            if (s.Ghost) d.Sites.Add(new[] { s.Pos.x, s.Pos.y, s.Pos.z, s.Yaw, s.Node ? s.Node.CountAddedIngredients() : s.Logs });
        foreach (var w in Wells.All)
            if (w.Root) d.Wells.Add(new[] { w.Pos.x, w.Pos.y, w.Pos.z, w.Vol, w.Bucket });
        d.Upgrades.AddRange(Upgrades.Saved());
        return d;
    }

    public static void Load(Data data)
    {
        if (Core.Client || data == null) return;
        Pending = data;
        if (Core.InGame) Apply();
    }

    // Runs once the world is there: water levels go to the wells the game rebuilt, unfinished sites come back as ghosts.
    public static void Apply()
    {
        var d = Pending;
        Pending = null;
        if (d == null || Core.Client) return;
        foreach (var w in d.Wells)
            if (w.Length >= 4) Wells.SavedWater.Add((new Vector3(w[0], w[1], w[2]), w[3], w.Length >= 5 ? w[4] : 0));
        foreach (var u in d.Upgrades ?? new())
            if (u.Length >= 6) Upgrades.Restore((int)u[0], new Vector3(u[1], u[2], u[3]), u[4], (int)u[5]);
        Wells.MatchSaved();
        foreach (var s in d.Sites)
            if (s.Length >= 5) Sites.Restore(new Vector3(s[0], s[1], s[2]), s[3], (int)s[4]);
    }
}
