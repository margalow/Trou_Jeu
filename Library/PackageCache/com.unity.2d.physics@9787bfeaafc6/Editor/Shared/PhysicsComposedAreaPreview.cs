using System.Collections.Generic;

using Unity.Collections;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Draws what a selected area contributes to a composite, for an area whose pose is in Composite Mode.
    // Such an area builds no shapes of its own (the composite consumes its geometry instead), so the state it sets on selection has no object to sit on and selecting it shows nothing at all.
    // The contribution is drawn as proxy shapes in the shared proxy world, the same mechanism the geometry tool and the composite layer hint use.
    // Only drawn while the composite's world draws selected shapes but not all shapes, since with all shapes on the composited output is already on screen.
    // The geometry tool's own preview is authoritative while it is editing an area, so that area draws nothing here rather than being drawn twice.
    internal static partial class PhysicsComposedAreaPreview
    {
        // One selected area's preview: the shapes standing in for its contribution, and the proxy body in the shared proxy world they hang off.
        // The proxy is pooled per composite body (shared with the geometry tool), so the body it was keyed on is kept in order to release it again.
        private struct Entry
        {
            public PhysicsArea area;
            public PhysicsBody compositeBody;
            public PhysicsBody proxyBody;
            public NativeList<PhysicsShape> shapes;
        }

        // Listen for the selection changes the areas raise, since a component cannot reach editor code from the runtime assembly.
        // The selection pass is asked to run again afterwards: the two code-load hooks have no guaranteed order, so anything already selected would otherwise have reported itself before this listener existed.
        [OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            PhysicsSelectableBridge.selectionChanged = OnSelectionChanged;

            PhysicsEditorSelection.Refresh();
        }

        // No native list may cross a domain reload, and the proxy bodies belong to a proxy world that is torn down with it.
        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            PhysicsSelectableBridge.selectionChanged = null;

            DropAll();
        }

        // The shared proxy world drops every proxy on both play-mode transitions, so the entries holding them are dropped with them.
        // Nothing is rebuilt here: the selection pass re-runs on the first editor tick after the transition and reports whatever is still selected.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => DropAll();

        // Start or stop previewing one component, which is only ever an area contributing to a composite.
        private static void OnSelectionChanged(IPhysicsSelectable selectable, bool selected)
        {
            if (selectable is not PhysicsArea area)
                return;

            if (selected)
                Add(area);
            else
                Remove(area);
        }

        // Take on an area, if its pose is in Composite Mode.
        // Nothing is resolved or built here: the tick owns that, so an area selected mid-rebuild is picked up as soon as its composite is ready.
        private static void Add(PhysicsArea area)
        {
            if (area == null || area.resolvedPose == null || !area.resolvedPose.compositeMode)
                return;

            // A repeat select means the area rebuilt itself while it was already selected, so what is drawn for it is built again either way.
            s_Dirty = true;

            if (IndexOf(area) >= 0)
                return;

            if (s_Entries.Count == 0)
            {
                EditorApplication.update += UpdateTick;
                ObjectChangeEvents.changesPublished += OnChangesPublished;
            }

            s_Entries.Add(new Entry { area = area });
        }

        // Drop one area and whatever it was drawing.
        private static void Remove(PhysicsArea area)
        {
            var index = IndexOf(area);
            if (index < 0)
                return;

            var entry = s_Entries[index];
            Hide(ref entry);
            s_Entries.RemoveAt(index);

            StopTickingWhenEmpty();
        }

        // The index of the entry for one area, or -1 when it has none.
        private static int IndexOf(PhysicsArea area)
        {
            for (var i = 0; i < s_Entries.Count; i++)
            {
                if (s_Entries[i].area == area)
                    return i;
            }

            return -1;
        }

        // Keep every entry current, and drop those whose area has gone.
        private static void UpdateTick()
        {
            // Read and clear once, so a burst of published changes rebuilds every entry exactly one time.
            var dirty = s_Dirty;
            s_Dirty = false;

            for (var i = s_Entries.Count - 1; i >= 0; i--)
            {
                var entry = s_Entries[i];

                // A destroyed area never receives a deselect, so its entry is dropped here instead.
                if (entry.area == null)
                {
                    Hide(ref entry);
                    s_Entries.RemoveAt(i);
                    continue;
                }

                if (!TryShow(ref entry, dirty))
                    Hide(ref entry);

                s_Entries[i] = entry;
            }

            StopTickingWhenEmpty();
        }

        // Bring one entry up to date, returning false when it should not be drawing at all right now.
        private static bool TryShow(ref Entry entry, bool dirty)
        {
            if (!entry.area.isActiveAndEnabled)
                return false;

            // The pose can leave Composite Mode while selected, at which point its areas build their own shapes again and draw themselves.
            var pose = entry.area.resolvedPose;
            if (pose == null || !pose.compositeMode)
                return false;

            // The geometry tool draws its own editable preview for an area it is editing, and two previews of one area would only overdraw each other.
            if (PhysicsAreaGeometryTool.IsEditingArea(entry.area))
                return false;

            var composite = pose.composite;
            if (composite == null || composite.resolvedPose == null)
                return false;

            // The composite is selected too, so it already draws its composed output and this would only overdraw it.
            if (composite.isSelected)
                return false;

            var compositeBody = composite.resolvedPose.body;
            if (!compositeBody.isValid)
                return false;

            // With all shapes drawn the composited output is already on screen, so this would add nothing; with selected shapes off the user asked for no selection drawing at all.
            var world = compositeBody.world;
            if (!world.isValid || !DrawsSelectedShapesOnly(world))
                return false;

            // The shapes are baked into plane space, so a plane switch forces them to be built again.
            if (!s_HasPlaneSnapshot || world.transformPlane != s_Plane || world.transformPlaneCustom.toCustom != s_PlaneCustom.toCustom)
            {
                s_Plane = world.transformPlane;
                s_PlaneCustom = world.transformPlaneCustom;
                s_HasPlaneSnapshot = true;
                dirty = true;
            }

            // A composite rebuild replaces its body, which leaves the pooled proxy keyed on one that no longer exists.
            if (entry.proxyBody.isValid && entry.compositeBody != compositeBody)
                Hide(ref entry);

            // The acquire is refused while another world's edit holds the proxy world; this preview stays hidden until that context frees up.
            if (!entry.proxyBody.isValid)
            {
                entry.compositeBody = compositeBody;
                entry.proxyBody = PhysicsProxyWorld.AcquireProxyBody(compositeBody);
                if (!entry.proxyBody.isValid)
                    return false;

                dirty = true;
            }

            // The shapes are body-local, so following a moved composite only needs its body pose copied.
            entry.proxyBody.transform = compositeBody.transform;

            if (dirty || !entry.shapes.IsCreated)
                Rebuild(ref entry, composite);

            return true;
        }

        // Rebuild one entry's shapes from the area's current geometry, placed on the composited output.
        // The color is the one the composite itself draws in, so the contribution reads as part of that output rather than as a separate object.
        private static void Rebuild(ref Entry entry, PhysicsAreaComposite composite)
        {
            // Allocated on a normal editor tick, never during a domain load, so the collections safety handle is always live.
            if (!entry.shapes.IsCreated)
                entry.shapes = new NativeList<PhysicsShape>(Allocator.Persistent);

            PhysicsAreaGeometryTool.DestroyProxyShapes(entry.shapes);

            if (!PhysicsAreaGeometryTool.TryGetOwningCompositeRelative(entry.area, out var relative, out _))
                return;

            entry.area.BuildProxyShapes(entry.proxyBody, entry.shapes, relative);

            // These stand in for real selected drawing rather than for authoring tooling, so they draw wherever the composite itself would, not just in the Scene view.
            var color = PhysicsAreaGeometryTool.ResolveIdleColor(composite, entry.compositeBody);
            for (var i = 0; i < entry.shapes.Length; i++)
            {
                var shape = entry.shapes[i];
                if (!shape.isValid)
                    continue;

                shape.worldDrawing = true;
                shape.drawTarget = PhysicsWorld.DrawTarget.Both;
                shape.customColor = color;
            }

            SceneView.RepaintAll();
        }

        // Drop one entry's drawn shapes and release its proxy body, leaving the entry able to show again later.
        private static void Hide(ref Entry entry)
        {
            if (entry.shapes.IsCreated)
            {
                PhysicsAreaGeometryTool.DestroyProxyShapes(entry.shapes);
                entry.shapes.Dispose();
            }

            if (entry.proxyBody.isValid)
            {
                PhysicsProxyWorld.ReleaseProxyBody(entry.compositeBody);

                SceneView.RepaintAll();
            }

            entry.proxyBody = default;
            entry.compositeBody = default;
        }

        // Hide and forget every entry.
        private static void DropAll()
        {
            for (var i = 0; i < s_Entries.Count; i++)
            {
                var entry = s_Entries[i];
                Hide(ref entry);
            }

            s_Entries.Clear();
            s_HasPlaneSnapshot = false;

            StopTickingWhenEmpty();
        }

        // Stop listening once nothing is being previewed, so an editor with no composed area selected pays nothing per frame.
        private static void StopTickingWhenEmpty()
        {
            if (s_Entries.Count != 0)
                return;

            EditorApplication.update -= UpdateTick;
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
        }

        // Whether the world draws selected shapes without drawing all of them, which is the only case this preview adds anything to.
        private static bool DrawsSelectedShapesOnly(PhysicsWorld world)
        {
            var drawOptions = world.drawOptions;

            return (drawOptions & PhysicsWorld.DrawOptions.SelectedShapes) != 0 && (drawOptions & PhysicsWorld.DrawOptions.AllShapes) == 0;
        }

        // Any published property change can alter what an area contributes, so it arms a rebuild rather than working out which entry it touched.
        // Deliberately broad, matching the geometry tool: the rebuild is idempotent and runs at most once per tick.
        private static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            for (var i = 0; i < stream.length; i++)
            {
                var kind = stream.GetEventType(i);
                if (kind is ObjectChangeKind.ChangeGameObjectOrComponentProperties or ObjectChangeKind.ChangeAssetObjectProperties)
                {
                    s_Dirty = true;
                    return;
                }
            }
        }

        #region Internal

        // One entry per selected area contributing to a composite, scanned linearly: a selection covers a handful of areas at most, so anything cleverer would cost more than it saves.
        // NoAutoStaticsCleanup: DropAll disposes the native lists and releases the proxy bodies, and an auto-clear could drop entries before that and leak both.
        [NoAutoStaticsCleanup] private static readonly List<Entry> s_Entries = new();

        // Set by any published property change and cleared by the tick, so a burst of edits rebuilds once.
        [AutoStaticsCleanup] private static bool s_Dirty;

        // The transform plane the shapes were last built against, so a switch to another plane rebuilds them.
        [AutoStaticsCleanup] private static bool s_HasPlaneSnapshot;
        [AutoStaticsCleanup] private static PhysicsWorld.TransformPlane s_Plane;
        [AutoStaticsCleanup] private static PhysicsWorld.TransformPlaneCustom s_PlaneCustom;

        #endregion
    }
}
