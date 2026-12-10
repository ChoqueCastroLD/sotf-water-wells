using System.IO.Compression;
using System.Text;
using Sons.Crafting.Structures;

namespace WaterWells;

// The stone wall, the windlass, the bucket and the trough: meshes authored in Blender (wells.bin, made by
// tools/gen.py) whose UVs point into the game's own texture atlases, drawn with the game's own materials.
public static class Models
{
    public class Model
    {
        public string Name;
        public int Group;
        public Vector3 Origin;
        public Mesh Mesh;
        public Material[] Mats;
    }

    public static readonly Dictionary<string, Model> All = new();
    static readonly Dictionary<string, Material> Mats = new();

    // The recipes whose pieces carry the materials the models were made for.
    static readonly int[] From = { 47, 52, 113, 104, 21 };

    public static bool Ready => All.Count > 0;

    static byte[] Read(string name)
    {
        using var s = typeof(Models).Assembly.GetManifestResourceStream("WaterWells." + name);
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    static Material Find(string name)
    {
        if (Mats.TryGetValue(name, out var m) && m) return m;
        if (Mats.Count == 0 && StructureCraftingSystem.TryGetInstance(out var sys))
            foreach (var id in From)
                if (sys._recipeDatabase.TryGetRecipeById(id, out var r) && r && r._builtPrefab)
                    foreach (var mr in r._builtPrefab.GetComponentsInChildren<MeshRenderer>(true))
                        foreach (var sm in mr.sharedMaterials)
                            if (sm && !Mats.ContainsKey(sm.name)) Mats[sm.name] = sm;
        if (Mats.TryGetValue(name, out m) && m) return m;
        // (Only if a recipe changed: one search of everything loaded.)
        foreach (var x in Resources.FindObjectsOfTypeAll<Material>())
            if (x && x.name == name) return Mats[name] = x;
        Core.Log("no material " + name);
        return null;
    }

    public static void Load()
    {
        if (Ready) return;
        using var gz = new GZipStream(new MemoryStream(Read("wells.bin")), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        ms.Position = 0;
        using var r = new BinaryReader(ms);
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "WWM1") throw new Exception("wells.bin: bad header");
        string S() => Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()));
        Vector3 V() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        var count = r.ReadInt32();
        for (var k = 0; k < count; k++)
        {
            var m = new Model { Name = S(), Group = r.ReadInt32(), Origin = V() };
            var parts = r.ReadInt32();
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var subs = new List<int[]>();
            var mats = new List<Material>();
            for (var p = 0; p < parts; p++)
            {
                mats.Add(Find(S()));
                var n = r.ReadInt32();
                var b = verts.Count;
                for (var i = 0; i < n; i++) verts.Add(V());
                for (var i = 0; i < n; i++) norms.Add(V());
                for (var i = 0; i < n; i++) uvs.Add(new Vector2(r.ReadSingle(), r.ReadSingle()));
                var ni = r.ReadInt32();
                var idx = new int[ni];
                for (var i = 0; i < ni; i++) idx[i] = r.ReadInt32() + b;
                subs.Add(idx);
            }
            var mesh = new Mesh { name = "WaterWells_" + m.Name };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = verts.ToArray();
            mesh.normals = norms.ToArray();
            mesh.uv = uvs.ToArray();
            mesh.subMeshCount = subs.Count;
            for (var s = 0; s < subs.Count; s++) mesh.SetTriangles(subs[s], s);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            mesh.UploadMeshData(false);
            mesh.hideFlags = HideFlags.HideAndDontSave;
            m.Mesh = mesh;
            m.Mats = mats.ToArray();
            All[m.Name] = m;
        }
        Core.Log($"models: {All.Count}");
    }

    // A piece of a model as a child object, placed where it was authored.
    public static Transform Add(Transform parent, string name, int layer, bool shadows = true)
    {
        var m = All[name];
        var go = new GameObject(name) { layer = layer };
        var t = go.transform;
        t.SetParent(parent, false);
        t.localPosition = m.Origin;
        go.AddComponent<MeshFilter>().sharedMesh = m.Mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterials = m.Mats;
        mr.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
        return t;
    }
}
