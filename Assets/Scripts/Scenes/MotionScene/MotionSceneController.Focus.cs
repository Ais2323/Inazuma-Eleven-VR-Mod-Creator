using System;
using System.Collections;
using System.Linq;
using UnityEngine;

public sealed partial class MotionSceneController
{
    HissatsuStadium stadium;
    internal GameObject StadiumRoot => stadium?.Root;

    IEnumerator InitializeScene()
    {
        yield return EnsureStadium();
        if (isActiveAndEnabled) yield return InitializeDocument();
    }

    IEnumerator EnsureStadium()
    {
        if (stadium != null && stadium.Root != null) yield break;
        var pending = new HissatsuStadium();
        bool accepted = false;
        try
        {
            var loader = pending.Load(modelParent);
            try
            {
                while (isActiveAndEnabled)
                {
                    bool more;
                    try { more = loader.MoveNext(); }
                    catch (Exception error)
                    {
                        AppLog.Warning("[Motion stadium] " + error.Message, this);
                        yield break;
                    }
                    if (!more) { stadium = pending; accepted = true; break; }
                    yield return loader.Current;
                }
            }
            finally { (loader as IDisposable)?.Dispose(); }
        }
        finally { if (!accepted) pending.Dispose(); }
    }

    // Framing changes only the free editor view, never the document's shot camera or pose.
    public void FocusSelected()
    {
        if (doc == null || runtime == null || Selected == null || Loading.IsRunning || dragEditing) return;
        Bounds bounds = SelectionBounds();
        float aspect = Mathf.Max(.1f, view.rectTransform.rect.width / Mathf.Max(1, view.rectTransform.rect.height));
        float halfVertical = 35 * Mathf.Deg2Rad * .5f;
        float halfAngle = Mathf.Min(halfVertical, Mathf.Atan(Mathf.Tan(halfVertical) * aspect));
        float distance = Mathf.Max(.25f, bounds.extents.magnitude * 1.15f / Mathf.Sin(halfAngle));
        playing = false;
        freePosition = bounds.center - freeRotation * Vector3.forward * distance;
        shotView.SetIsOnWithoutNotify(false);
        viewportFocused = true;
        Evaluate();
        RefreshInspector();
    }

    Bounds SelectionBounds()
    {
        var selected = Selected;
        if (bone != "")
        {
            Vector3 point = runtime.World(selected, bone, frame).GetColumn(3);
            var bounds = new Bounds(point, Vector3.one * .18f);
            int index = selected.bones.FindIndex(b => b.name == bone);
            int parent = UsesAimControl ? AimParentIndex(selected, bone) : index >= 0 ? selected.bones[index].parent : -1;
            if (parent >= 0 && parent < selected.bones.Count)
                bounds.Encapsulate((Vector3)runtime.World(selected, selected.bones[parent].name, frame).GetColumn(3));
            if (UsesAimControl) bounds.Encapsulate(Origin);
            return bounds;
        }
        if (selected.kind == MotionObjectKind.Camera)
            return new Bounds(selected.Pose("", frame).position, Vector3.one * .6f);
        if(selected.kind==MotionObjectKind.Effect&&doc.effects.Any(e=>e.id==selected.id&&e.assembly)){var renderers=EffectAssemblies.Members(doc,selected.id).SelectMany(e=>runtime.EffectLayers.Root(e.id)?.GetComponentsInChildren<Renderer>()??Array.Empty<Renderer>()).Where(r=>r.enabled&&r.gameObject.activeInHierarchy).Distinct().ToArray();if(renderers.Length>0){var b=renderers[0].bounds;foreach(var renderer in renderers.Skip(1))b.Encapsulate(renderer.bounds);return b;}}
        if(selected.kind==MotionObjectKind.Effect){var effect=ObjectRoot(selected);var renderers=effect==null?Array.Empty<Renderer>():effect.GetComponentsInChildren<Renderer>();if(renderers.Length>0){var b=renderers[0].bounds;foreach(var renderer in renderers.Skip(1))b.Encapsulate(renderer.bounds);return b;}return new Bounds(runtime.World(selected,"",frame).GetColumn(3),Vector3.one*.5f);}
        if (runtime.Actors.TryGetValue(selected.id, out var actor))
        {
            var renderers = actor.Root.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.enabled && r.gameObject.activeInHierarchy && !r.name.StartsWith("__", StringComparison.Ordinal)).ToArray();
            if (renderers.Length > 0)
            {
                var bounds = renderers[0].bounds;
                foreach (var renderer in renderers.Skip(1)) bounds.Encapsulate(renderer.bounds);
                if (bounds.size.sqrMagnitude > 1e-8f) return bounds;
            }
            // Hidden actors still have a current pose. Ignore output/attachment roots parked at origin.
            if (selected.kind == MotionObjectKind.Character)
            {
                int hip = selected.bones.FindIndex(b => Hip(selected, b.name));
                bool found = false;
                var bounds = new Bounds();
                for (int i = 0; i < selected.bones.Count; i++)
                {
                    int at = i;
                    while (at >= 0 && at < selected.bones.Count && at != hip) at = selected.bones[at].parent;
                    if (hip < 0 || at != hip) continue;
                    Vector3 point = runtime.World(selected, selected.bones[i].name, frame).GetColumn(3);
                    if (!found) { bounds = new Bounds(point, Vector3.one * .1f); found = true; }
                    else bounds.Encapsulate(point);
                }
                if (found) return bounds;
            }
            return new Bounds(actor.Root.transform.position, Vector3.one * .3f);
        }
        return new Bounds(selected.Pose("", frame).position, Vector3.one);
    }
}
