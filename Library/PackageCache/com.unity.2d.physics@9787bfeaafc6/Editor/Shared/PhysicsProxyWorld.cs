using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Owns the single hidden proxy world that authoring tooling draws into.
    // Tooling builds proxy bodies and shapes in this shared world (via World) instead of the user's live worlds; the world is never simulated, only drawn.
    // It mirrors the definition (draw settings, transform plane) of one context world at a time, the world under edit (see SyncWorld), and takes the top draw order so its proxies paint over the user's worlds.
    // A user could build the identical thing with their own type name using only the public PhysicsWorld API.
    internal static partial class PhysicsProxyWorld
    {
        private struct ProxyBody
        {
            public PhysicsBody body;
            public int ownerKey;
            public int refCount;
        }

        // The query categories partitioning the edit world's shapes, so every query states which population it addresses.
        // Display proxies (the visible mirrors) keep the default category and are never queried.
        // Pick shapes (invisible selection geometry) live on the topmost bit; vertex shapes (invisible per-vertex query circles) and
        // edge shapes (invisible per-edge query segments) on the bits below it.
        // NoAutoStaticsCleanup: immutable constant masks, never need resetting.
        [NoAutoStaticsCleanup] public static readonly PhysicsMask PickCategory = new(63);
        [NoAutoStaticsCleanup] public static readonly PhysicsMask VertexCategory = new(62);
        [NoAutoStaticsCleanup] public static readonly PhysicsMask EdgeCategory = new(61);

        // The shared proxy draw world, created on first access.
        public static PhysicsWorld World
        {
            get
            {
                EnsureWorld();
                return s_World;
            }
        }

        private static void EnsureWorld()
        {
            if (s_World.isValid)
                return;

            s_World = PhysicsWorld.Create();

            // Own the world so an accidental Destroy elsewhere is refused (it needs this key).
            s_OwnerKey = s_World.SetOwner(null);

            // Name the world so it is identifiable as the editor's own drawing world in any readout of live worlds.
            s_World.SetName("Editor Proxy World", s_OwnerKey);

            // Paused, which filters it out of the per-world passes that run over a gathered batch, such as transform-write tweening.
            // Not part of the world definition, so set once here rather than in the definition sync.
            s_World.paused = true;

            // Keep the Editor draw override off this world: it forces its own draw options and target so the proxies always show.
            // The override values a user does want on the proxies (colors, thickness and so on) are mirrored in the definition sync instead.
            // Not part of the world definition either, so set once here.
            s_World.disableDrawOverride = true;

            SyncDefinition();
        }

        // The world whose definition the proxy world mirrors: the context world when one is set, otherwise the default world.
        private static PhysicsWorld mirrorSource => s_ContextWorld.isValid ? s_ContextWorld : PhysicsWorld.defaultWorld;

        // Mirror the context world's definition so the user-facing draw settings (thickness, fill alpha, colors, scales) and its transform plane apply to the proxy drawing too, then stamp this world's own overrides back on top.
        // Runs at creation, on a context switch, and again whenever the mirrored world's definition changes.
        private static void SyncDefinition()
        {
            // The proxy world must never mirror itself: this write raises the definition-change event, and a self-mirror would re-enter here on that event without end.
            if (mirrorSource == s_World)
                return;

            var definition = mirrorSource.definition;

            // The mirrored world draws with the Editor draw override's values while that is on, so the proxies take them too to keep matching it.
            // This world opts out of the override itself (see EnsureWorld), so the values are copied in here; draw options and target are left out because this world sets its own below.
            ApplyDrawOverride(ref definition);

            // Script rather than merely never stepping it: a world left on an automatic simulation type joins the simulation batch even with nothing in it to simulate.
            // Script means it is only ever stepped on request, and this world never is, so it is never gathered into a batch at all.
            definition.simulationType = PhysicsWorld.SimulationType.Script;

            // Never write a proxy body's pose back to a Transform.
            // Proxy bodies carry the source object's transform object purely as a draw depth-hint (see AcquireProxyBody / CreateLooseProxyBody), which is also the write target.
            // This world is never simulated, so no write should fire anyway, but disabling it here guarantees a proxy can never touch the edited object's Transform.
            definition.transformWriteMode = PhysicsWorld.TransformWriteMode.Off;

            // Draw the proxy shapes/joints hosted here.
            // The world only ever holds our own proxies, so "draw all" is scoped to them, whatever options the user runs their own worlds with.
            definition.drawOptions = PhysicsWorld.DrawOptions.DefaultAll;

            // The world draws into both views, and each proxy decides for itself which ones it belongs in.
            // Handles and pick geometry are authoring tooling and set themselves to the Scene view; a proxy standing in for real selected drawing leaves this default and reaches both.
            definition.drawTarget = PhysicsWorld.DrawTarget.Both;

            // Paint over the user's worlds.
            // DrawAllWorlds draws lowest order first, so the top value draws last.
            definition.drawOrder = int.MaxValue;

            s_World.definition = definition;
        }

        // Copies each selected Editor draw override value onto the definition, except draw options and draw target, which this world always sets itself.
        private static void ApplyDrawOverride(ref PhysicsWorldDefinition definition)
        {
            if (!PhysicsDrawOverride.enabled)
                return;

            var settings = PhysicsDrawOverride.settings;
            var options = settings.overrideOptions;

            if ((options & PhysicsDrawOverride.OverrideOptions.DrawFillOptions) != 0)
                definition.drawFillOptions = settings.drawFillOptions;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawContactType) != 0)
                definition.drawContactType = settings.drawContactType;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawFilter) != 0)
                definition.drawFilter = settings.drawFilter;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawThickness) != 0)
                definition.drawThickness = settings.drawThickness;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawFillAlpha) != 0)
                definition.drawFillAlpha = settings.drawFillAlpha;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawPointScale) != 0)
                definition.drawPointScale = settings.drawPointScale;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawNormalScale) != 0)
                definition.drawNormalScale = settings.drawNormalScale;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawForceScale) != 0)
                definition.drawForceScale = settings.drawForceScale;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawAtTransform) != 0)
                definition.drawAtTransform = settings.drawAtTransform;
            if ((options & PhysicsDrawOverride.OverrideOptions.DrawColors) != 0)
                definition.drawColors = settings.drawColors;
        }

        // The draw colors a world draws with: the Editor draw override's colors while they apply to it, otherwise its own.
        // The world's own colors never change with the override, so anything matching what a world draws must read them here.
        internal static PhysicsWorld.DrawColors ResolveDrawColors(PhysicsWorld world)
        {
            if (PhysicsDrawOverride.enabled && !world.disableDrawOverride)
            {
                var settings = PhysicsDrawOverride.settings;
                if ((settings.overrideOptions & PhysicsDrawOverride.OverrideOptions.DrawColors) != 0)
                    return settings.drawColors;
            }

            return world.drawColors;
        }

        // The Editor draw override changed, so the proxies must follow the mirrored world's new effective values.
        private static void OnDrawOverrideChanged()
        {
            // The area tool's proxy colors are resolved once and only rewritten on a hover change, so a new override must force a rewrite.
            if (PhysicsAreaGeometryTool.activeSettings is PhysicsAreaGeometryTool areaTool)
            {
                areaTool.MarkProxyColorsStale();
                SceneView.RepaintAll();
            }

            if (!s_World.isValid)
                return;

            SyncDefinition();
        }

        // Keep the proxy world's definition following the mirrored world, so an edit to that world's draw settings shows on the proxy drawing immediately.
        // Only the mirrored world is followed; the filter also ignores the event this class's own definition write raises.
        // The event for the proxy world itself is always ignored, whatever the mirror source resolves to: re-syncing on our own write is the recursion that crashed the editor.
        private static void OnWorldDefinitionChanged(PhysicsWorld world)
        {
            if (!s_World.isValid || world == s_World || world != mirrorSource)
                return;

            SyncDefinition();
        }

        [OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            PhysicsEvents.WorldDefinitionChange += OnWorldDefinitionChanged;
            PhysicsDrawOverride.changed += OnDrawOverrideChanged;
        }

        // Set the context world the proxy world serves: its definition (draw settings and transform plane) is mirrored, and only its objects may hold proxies.
        // Returns false, changing nothing, when another world's proxies still occupy the world; the caller draws nothing this context.
        // force switches anyway by dropping every outstanding proxy: for the ACTIVE editing tools only, so an idle consumer (a locked inspector's preview) can never lock the active edit out.
        // An evicted holder sees its proxy bodies turn invalid and re-acquires, which is then refused until the context frees up.
        public static bool SyncWorld(PhysicsWorld source, bool force = false)
        {
            if (!source.isValid)
                return false;

            EnsureWorld();

            // The proxy world can never serve as its own context: mirroring itself would make every definition write re-enter the mirror sync without end.
            if (source == s_World)
                return false;

            if (source == s_ContextWorld)
                return true;

            if (s_Proxies.Count > 0 || s_LooseProxies.Count > 0)
            {
                if (!force)
                    return false;

                DropAllProxies();
            }

            s_ContextWorld = source;
            SyncDefinition();
            return true;
        }

        // Whether the editing targets resolve to more than one simulation world.
        // The proxy world serves one world at a time, so the editing tools refuse such a selection outright and the inspectors say why.
        // A GameObject counts through every pose and pose-driven component it carries; a target with no world yet is ignored.
        public static bool SpansWorlds(IEnumerable<Object> targets)
        {
            var found = default(PhysicsWorld);

            foreach (var target in targets)
            {
                switch (target)
                {
                    case GameObject gameObject:
                    {
                        foreach (var pose in gameObject.GetComponents<PhysicsPose>())
                            if (Accumulate(pose.resolvedWorld, ref found))
                                return true;

                        foreach (var poseProvider in gameObject.GetComponents<PhysicsPoseProvider>())
                            if (Accumulate(ResolveWorld(poseProvider), ref found))
                                return true;

                        break;
                    }

                    case PhysicsPose pose:
                        if (Accumulate(pose.resolvedWorld, ref found))
                            return true;

                        break;

                    case PhysicsPoseProvider poseProvider:
                        if (Accumulate(ResolveWorld(poseProvider), ref found))
                            return true;

                        break;
                }
            }

            return false;

            #region Locals

            // The world a pose-driven component (an area, a constraint) belongs to, or invalid when it has no pose yet.
            static PhysicsWorld ResolveWorld(PhysicsPoseProvider poseProvider) => poseProvider.resolvedPose != null ? poseProvider.resolvedPose.resolvedWorld : default;

            // Fold one world into the single world seen so far, reporting true the moment a second distinct one appears.
            static bool Accumulate(PhysicsWorld world, ref PhysicsWorld found)
            {
                if (!world.isValid || world == found)
                    return false;

                if (found.isValid)
                    return true;

                found = world;
                return false;
            }

            #endregion
        }

        // Acquire the shared static proxy body that mirrors the source body's pose.
        // Creates the proxy on the first acquire and increments its reference count; pair every call with ReleaseProxyBody.
        // Only the context world's bodies are served (see SyncWorld); a source from another world gets an invalid body until the context frees up.
        public static PhysicsBody AcquireProxyBody(PhysicsBody source)
        {
            if (!source.isValid)
                return default;

            if (!SyncWorld(source.world))
                return default;

            if (s_Proxies.TryGetValue(source, out var entry))
            {
                entry.refCount++;
                s_Proxies[source] = entry;
                return entry.body;
            }

            // A static body at the source body's pose: shapes built with the source's relative transform land coincident.
            // A static body never simulates (the edit world is never stepped anyway).
            var def = PhysicsBodyDefinition.defaultDefinition;
            def.type = PhysicsBody.BodyType.Static;
            var sourceTransform = source.transform;
            def.position = sourceTransform.position;
            def.rotation = sourceTransform.rotation;

            var proxy = PhysicsBody.Create(World, def);
            var ownerKey = proxy.SetOwner(null);

            // Mirror the source body's transform object as the draw depth-hint, so the proxy renders at the same out-of-plane depth as the live shapes.
            // Without it the proxy draws at out-of-plane zero, which diverges from the live shapes on a non-XY plane whose object is offset along the out-of-plane axis.
            proxy.transformObject = source.transformObject;

            s_Proxies[source] = new ProxyBody
            {
                body = proxy,
                ownerKey = ownerKey,
                refCount = 1
            };
            return proxy;
        }

        // Release one reference to the proxy body for the given source.
        // Destroys the proxy body, and every shape and joint still attached to it, once nothing holds it.
        public static void ReleaseProxyBody(PhysicsBody source)
        {
            if (!s_Proxies.TryGetValue(source, out var entry))
                return;

            if (--entry.refCount > 0)
            {
                s_Proxies[source] = entry;
                return;
            }

            if (entry.body.isValid)
                entry.body.Destroy(entry.ownerKey);
            s_Proxies.Remove(source);
        }

        // Create a static proxy body at an explicit pose.
        // The caller owns it and must pair this with DestroyLooseProxyBody (or rely on the play-mode / code-unload cleanup as a safety net).
        // The caller must have claimed the context first via SyncWorld with the world its source object lives in, since no source body is passed here to derive it from.
        // depthHint is the source object's Transform, used only as the draw depth-hint so the proxy renders at the right out-of-plane depth on a non-XY plane; pass null when there is none.
        public static PhysicsBody CreateLooseProxyBody(Vector2 position, PhysicsRotate rotation, Transform depthHint = null)
        {
            var def = PhysicsBodyDefinition.defaultDefinition;
            def.type = PhysicsBody.BodyType.Static;
            def.position = position;
            def.rotation = rotation;

            var body = PhysicsBody.Create(World, def);
            var ownerKey = body.SetOwner(null);
            body.transformObject = depthHint;
            s_LooseProxies.Add(new ProxyBody
            {
                body = body,
                ownerKey = ownerKey,
                refCount = 1
            });
            return body;
        }

        // Destroy a loose proxy body (and any shapes built onto it).
        // Safe to call with an already-destroyed body.
        public static void DestroyLooseProxyBody(PhysicsBody body)
        {
            for (var i = 0; i < s_LooseProxies.Count; i++)
            {
                if (s_LooseProxies[i].body != body)
                    continue;

                if (body.isValid)
                    body.Destroy(s_LooseProxies[i].ownerKey);
                s_LooseProxies.RemoveAt(i);
                return;
            }
        }

        // Destroy every proxy body (pooled and loose), and its attached shapes/joints, and forget them.
        private static void DropAllProxies()
        {
            foreach (var entry in s_Proxies.Values)
                if (entry.body.isValid)
                    entry.body.Destroy(entry.ownerKey);

            s_Proxies.Clear();

            foreach (var entry in s_LooseProxies)
                if (entry.body.isValid)
                    entry.body.Destroy(entry.ownerKey);

            s_LooseProxies.Clear();

            // Nothing occupies the world now, so the next SyncWorld is free to claim it for any source.
            s_ContextWorld = default;
        }

        // Authoring tooling is edit-mode only, so drop the proxies on both play-mode transitions.
        [OnEnteringPlayMode, OnExitingPlayMode]
        private static void OnPlayModeChanged() => DropAllProxies();

        // Destroy the world before code unload; AutoStaticsCleanup only resets statics, it does not Destroy.
        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            PhysicsEvents.WorldDefinitionChange -= OnWorldDefinitionChanged;

            DropAllProxies();

            if (s_World.isValid)
                s_World.Destroy(s_OwnerKey);

            s_World = default;
            s_OwnerKey = 0;
        }

        #region Internal

        // NoAutoStaticsCleanup: the world persists across play-mode transitions and is Destroyed only on code unload (see OnCodeUnloading).
        // Auto-nulling the handle on a transition would leak the native world, which the cleanup system resets but never Destroys.
        [NoAutoStaticsCleanup] private static PhysicsWorld s_World;
        [NoAutoStaticsCleanup] private static int s_OwnerKey;

        // The context world SyncWorld last claimed; invalid when nothing has claimed the proxy world yet.
        // AutoStaticsCleanup: a handle into a user world, safe to reset on a transition; DropAllProxies also clears it explicitly.
        [AutoStaticsCleanup] private static PhysicsWorld s_ContextWorld;

        // Proxy bodies keyed by the source body they mirror.
        // One STATIC proxy body per distinct source body, shared by every component drawing that body (an area's shapes, a constraint's joint, a pose overlay).
        // Reference-counted: created on the first acquire, destroyed when the last holder releases it.
        // NoAutoStaticsCleanup: DropAllProxies (both hooks below) Destroys the proxy bodies; auto-Clear could drop entries before that and leak them.
        [NoAutoStaticsCleanup] private static readonly Dictionary<PhysicsBody, ProxyBody> s_Proxies = new();

        // Loose proxy bodies: created at an explicit pose and NOT deduped or reference-counted (unlike the AcquireProxyBody pool).
        // Used when tooling needs the same source body mirrored at more than one pose at once.
        // Example: the placement preview's current and impact ghosts, which would collide on one pooled key.
        // Tracked here so the play-mode and code-unload cleanup destroys them alongside the pooled proxies.
        // NoAutoStaticsCleanup: DropAllProxies owns destroying these; auto-Clear could drop entries before that and leak them.
        [NoAutoStaticsCleanup] private static readonly List<ProxyBody> s_LooseProxies = new();

        #endregion
    }
}
