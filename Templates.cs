using UnityEngine;

namespace WaterWells;

/// <summary>
/// The SDK keeps each blueprint's templates (the model, the blueprint node and the finished structure) as live objects at
/// the world's origin. Nothing normally looks there, but the game's ending cutscene is staged around that spot, so they
/// showed up in its shots. They are kept under a switched-off holder instead: what the game copies from them is still on.
/// </summary>
internal static class Templates
{
    static GameObject _holder;

    public static void Hide(params GameObject[] objects)
    {
        if (!_holder)
        {
            _holder = new GameObject("WaterWellsTemplates");
            Object.DontDestroyOnLoad(_holder);
            _holder.hideFlags = HideFlags.HideAndDontSave;
            _holder.SetActive(false);
        }
        foreach (var go in objects)
        {
            if (!go) continue;
            // (A copy inherits the flag that keeps the templates through a change of scene: whatever was built from them
            // would outlive its world and stand in the next one that is loaded, too.)
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.None;
            if (go.transform.parent == null && go.transform.position.sqrMagnitude < 1f) go.transform.SetParent(_holder.transform, false);
        }
    }
}
