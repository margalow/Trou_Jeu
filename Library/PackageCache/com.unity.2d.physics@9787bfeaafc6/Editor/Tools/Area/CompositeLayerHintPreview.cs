using System;

using Unity.Collections;
using UnityEditor;

namespace Unity.U2D.Physics.Editor
{
    // Draws the currently expanded composite layer's geometry in the scene while its card is open in the inspector but the geometry tool is NOT active.
    // Editing a composite through the inspector is still editing, yet without the tool the user gets no scene cue; a subtractive (NOT) layer in particular leaves no visible output to aim at.
    // The layer is drawn as shape proxies in the shared proxy world (PhysicsProxyWorld), the same mechanism the tool uses, so it is drawn automatically with no per-frame Handles work.
    // The tool's own active-layer preview is authoritative while it is active: this hint hides whenever the tool is editing the same composite, so the two never draw at once.
    // Owned by PhysicsAreaCompositeEditor for one composite; created on inspector attach and disposed on detach.
    internal sealed class CompositeLayerHintPreview : IDisposable
    {
        internal CompositeLayerHintPreview(PhysicsAreaComposite composite)
        {
            m_Composite = composite;

            // A composite recompose (any authored edit, undo, or asset swap that changes its output) destroys and recreates its shapes, so mark the hint dirty to rebuild.
            m_Composite.ShapeCreated += OnCompositeShapesChanged;
            m_Composite.ShapeDestroyed += OnCompositeShapesChanged;

            // The shape list is allocated lazily on the first update tick, never here: an inspector re-enabling during a domain load would allocate
            // before the collections safety system has reset, leaving a list whose safety handle dies under it and throws on first use.
            EditorApplication.update += OnUpdate;

            // No native list may cross a reload in the other direction either; disposing on the pre-reload event covers an owner whose teardown ordering misses it.
            AssemblyReloadEvents.beforeAssemblyReload += Dispose;
        }

        public void Dispose()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            EditorApplication.update -= OnUpdate;

            if (m_Composite != null)
            {
                m_Composite.ShapeCreated -= OnCompositeShapesChanged;
                m_Composite.ShapeDestroyed -= OnCompositeShapesChanged;
            }

            Hide();

            if (m_Shapes.IsCreated)
                m_Shapes.Dispose();
        }

        private void OnCompositeShapesChanged(PhysicsArea _) => m_Dirty = true;

        // The per-tick driver: decide whether the hint should show, keep the proxy following the object, and rebuild only when something visible changed.
        private void OnUpdate()
        {
            // Edit mode only, and never while the tool is editing this composite (its own preview is authoritative then).
            // A play-mode transition drops the shared world's proxies, so hiding here also releases our now-stale references cleanly.
            if (m_Composite == null || EditorApplication.isPlaying ||
                (PhysicsAreaGeometryTool.isActive && PhysicsAreaGeometryTool.IsEditingComposite(m_Composite)))
            {
                Hide();
                return;
            }

            var pose = m_Composite.resolvedPose;
            if (pose == null)
            {
                Hide();
                return;
            }

            // Draw only while a layer card is genuinely expanded, and only for a Geometry layer.
            // Several cards can be open at once; the most recently opened Geometry layer wins, so the hint follows what the user just reached for.
            // A Pose layer is edited through its referenced pose, not here, so it never previews.
            var openIndex = LastOpenGeometryLayer();
            if (openIndex < 0)
            {
                Hide();
                return;
            }

            // Resolve the body to mirror: a pooled proxy for a live body, or a loose proxy for a Composite-Mode pose with none, matching the tool's ReconcileProxies.
            var sourceBody = pose.body;
            PhysicsWorld world;
            if (sourceBody.isValid)
                world = sourceBody.world;
            else if (pose.compositeMode && pose.resolvedWorld.isValid)
                world = pose.resolvedWorld;
            else
            {
                Hide();
                return;
            }

            // A plane switch leaves the built shapes on the old plane; rebuild against the new one.
            if (!m_HasPlaneSnapshot || world.transformPlane != m_LastPlane || world.transformPlaneCustom.toCustom != m_LastPlaneCustom.toCustom)
            {
                m_LastPlane = world.transformPlane;
                m_LastPlaneCustom = world.transformPlaneCustom;
                m_HasPlaneSnapshot = true;
                m_Dirty = true;
            }

            // A refused claim means another world's edit occupies the proxy world; this hint stays hidden until it frees up.
            if (!PhysicsProxyWorld.SyncWorld(world))
            {
                Hide();
                return;
            }

            if (!EnsureProxyBody(pose, sourceBody))
            {
                Hide();
                return;
            }

            SyncProxyPose(pose);

            if (m_Dirty || openIndex != m_BuiltIndex)
                Rebuild(openIndex);
        }

        // The most recently opened card's Geometry layer, or -1 when nothing previewable is open (all collapsed, or only Pose or disabled layers open).
        // A disabled layer contributes nothing and is not scene-editable, so its expanded card draws no hint.
        private int LastOpenGeometryLayer()
        {
            if (!PhysicsCompositeActiveLayer.TryGetOpen(m_Composite, out var open))
                return -1;

            var geo = m_Composite.activeGeometry;
            if (geo == null)
                return -1;

            for (var i = open.Count - 1; i >= 0; i--)
            {
                var index = open[i];
                if (index < 0 || index >= geo.layerCount)
                    continue;

                var layer = geo[index];
                if (layer.layerKind != PhysicsAreaComposite.LayerKind.Pose && layer.enabled)
                    return index;
            }

            return -1;
        }

        // Acquire the proxy body if we do not already hold one; returns false when neither a pooled nor a loose body can be made.
        private bool EnsureProxyBody(PhysicsPose pose, PhysicsBody sourceBody)
        {
            if (m_ProxyBody.isValid)
                return true;

            if (sourceBody.isValid)
            {
                m_SourceBody = sourceBody;
                m_IsLoose = false;
                m_ProxyBody = PhysicsProxyWorld.AcquireProxyBody(sourceBody);
            }
            else
            {
                var world = pose.resolvedWorld;
                m_IsLoose = true;
                m_ProxyBody = PhysicsProxyWorld.CreateLooseProxyBody(
                    PhysicsAreaGeometryTool.ResolvePosePosition(pose, world),
                    PhysicsAreaGeometryTool.ResolvePoseRotation(pose, world),
                    pose.transform);
            }

            // Force a rebuild against the freshly acquired body.
            m_BuiltIndex = -1;
            m_Dirty = true;

            return m_ProxyBody.isValid;
        }

        // Keep the proxy body on the object's current pose so the hint follows a moved object; the shapes are body-local, so only the body pose moves.
        private void SyncProxyPose(PhysicsPose pose)
        {
            if (!m_ProxyBody.isValid)
                return;

            if (!m_IsLoose)
            {
                if (m_SourceBody.isValid)
                    m_ProxyBody.transform = m_SourceBody.transform;

                return;
            }

            var world = pose.resolvedWorld;
            if (!world.isValid)
                return;

            m_ProxyBody.transform = new PhysicsTransform
            {
                position = PhysicsAreaGeometryTool.ResolvePosePosition(pose, world),
                rotation = PhysicsAreaGeometryTool.ResolvePoseRotation(pose, world)
            };
        }

        // Rebuild the open layer's shapes onto the proxy body and highlight them.
        // The highlight is derived from the color the composite already draws in, the same way a hovered handle highlights its shape, so the open layer reads identically whether or not the tool is active.
        // The strength is read fresh from the persisted preferences each rebuild, so a preferences change lands on the next rebuild without any live wiring.
        private void Rebuild(int openIndex)
        {
            // Allocated here, on a normal editor tick, never during a domain load (see the constructor).
            if (!m_Shapes.IsCreated)
                m_Shapes = new NativeList<PhysicsShape>(Allocator.Persistent);

            PhysicsAreaGeometryTool.BuildCompositeLayerPreview(m_Composite, openIndex, m_ProxyBody, m_Shapes);

            m_BuiltIndex = openIndex;
            m_Dirty = false;

            var settings = new PhysicsGeometryToolSettings();
            PhysicsGeometryToolPreferences.LoadSettings(settings);

            var idleColor = PhysicsAreaGeometryTool.ResolveIdleColor(m_Composite, m_SourceBody);
            PhysicsAreaGeometryTool.SetProxyColor(m_Shapes, PhysicsAreaGeometryTool.HighlightColor(idleColor, settings.highlightStrength));

            SceneView.RepaintAll();
        }

        // Drop the drawn shapes and release the proxy body, leaving the hint able to re-show later without being re-created.
        private void Hide()
        {
            if (m_Shapes.IsCreated)
                PhysicsAreaGeometryTool.DestroyProxyShapes(m_Shapes);

            if (m_ProxyBody.isValid)
            {
                if (m_IsLoose)
                    PhysicsProxyWorld.DestroyLooseProxyBody(m_ProxyBody);
                else
                    PhysicsProxyWorld.ReleaseProxyBody(m_SourceBody);

                SceneView.RepaintAll();
            }

            m_ProxyBody = default;
            m_SourceBody = default;
            m_IsLoose = false;
            m_BuiltIndex = -1;
            m_HasPlaneSnapshot = false;
        }

        #region Internal

        private readonly PhysicsAreaComposite m_Composite;

        // The proxy body the hint shapes are built onto, and how it was obtained.
        // A pooled body is reference-counted per source body (shared with the tool); a loose body is created for a Composite-Mode pose that has no live body.
        private PhysicsBody m_ProxyBody;
        private PhysicsBody m_SourceBody;
        private bool m_IsLoose;

        // The hint shapes (Persistent), rebuilt when the open layer, its geometry, or the transform plane changes; never per frame.
        private NativeList<PhysicsShape> m_Shapes;

        // The layer index the shapes were last built for, and whether a geometry change has invalidated them since.
        private int m_BuiltIndex = -1;
        private bool m_Dirty;

        // The transform plane the shapes were last built against, so a plane switch triggers a rebuild (the shapes are baked into plane space).
        private bool m_HasPlaneSnapshot;
        private PhysicsWorld.TransformPlane m_LastPlane;
        private PhysicsWorld.TransformPlaneCustom m_LastPlaneCustom;

        #endregion
    }
}
