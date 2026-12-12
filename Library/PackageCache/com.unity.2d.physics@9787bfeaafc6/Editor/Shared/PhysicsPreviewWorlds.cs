using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.U2D.Physics.Editor
{
    // Gives every preview scene, which in practice means a Prefab open in Prefab Mode, its own physics worlds.
    // A prefab's components would otherwise build their bodies in the world their pose names, so a prefab being edited would collide with scene content and be stepped alongside it.
    // A scene gets one world for each world its components name, rather than a single shared one, because a world carries the transform plane: merging them would place and step some bodies through a projection that is not theirs.
    // The runtime asks for these through PhysicsPreviewWorldHook, which is filled in here and stays null in a player.
    internal static partial class PhysicsPreviewWorlds
    {
        [OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            PhysicsPreviewWorldHook.tryGetPreviewWorld = TryGetPreviewWorld;
            PhysicsPreviewWorldHook.isPreviewSceneObject = EditorSceneManager.IsPreviewSceneObject;
            PrefabStage.prefabStageOpened += OnPrefabStageOpened;
            PrefabStage.prefabStageClosing += OnPrefabStageClosing;
            PhysicsEvents.WorldDefinitionChange += OnWorldDefinitionChanged;

            // A domain reload leaves the components of anything open in Prefab Mode holding handles into worlds the engine has already destroyed, and nothing else calls them.
            ScheduleRebuild();
        }

        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            PhysicsPreviewWorldHook.tryGetPreviewWorld = null;
            PhysicsPreviewWorldHook.isPreviewSceneObject = null;
            PrefabStage.prefabStageOpened -= OnPrefabStageOpened;
            PrefabStage.prefabStageClosing -= OnPrefabStageClosing;
            PhysicsEvents.WorldDefinitionChange -= OnWorldDefinitionChanged;

            DestroyAll();

            // Drop any handler a skipped detach could leave behind; only on code unload, never on a play transition (see s_RebuildCompleted).
            s_RebuildCompleted.Clear();
        }

        // The engine restarts physics across a play-mode transition and destroys every world with it, ours included, so the table holds nothing but dead handles afterwards.
        // Destroying what is still alive and clearing the table covers both orderings, since this can run either side of that restart.
        [OnEnteringPlayMode]
        [OnExitingPlayMode]
        private static void OnPlayModeTransition()
        {
            DestroyAll();
            ScheduleRebuild();
        }

        // Answer the runtime's world lookup for a component in a preview scene.
        // A world that does not exist yet is asked for rather than created, and the deferred pass creates it and rebuilds the components afterwards.
        // Creating one here would recurse without end: this runs wherever a component resolves its world, including from a world-definition change handler, and creating a world raises that same change event for the new world, which the engine's guard does not stop because that guard is per world.
        // The answer is true either way: falling back to the named world would put the prefab's bodies into the world this exists to keep them out of.
        private static bool TryGetPreviewWorld(PhysicsWorldProvider provider, PhysicsSimulationWorld asset, out PhysicsWorld world)
        {
            world = default;

            if (provider == null || !EditorSceneManager.IsPreviewSceneObject(provider.gameObject))
                return false;

            // A Simulation World source with nothing assigned resolves to no world anywhere else, so a preview scene must not hand it one.
            // Its asset arrives here as null, which is also how the default world is named, so without this it would be given the scene's default preview world and a body, hiding the unassigned reference.
            if (NamesNothing(provider))
                return false;

            // An entry means this world has already been attempted, so its result stands, valid or not.
            // A failed attempt must not read as a missing one: asking is what schedules the pass that would attempt it again.
            var key = new Key(provider.gameObject.scene, asset);
            if (s_Worlds.TryGetValue(key, out var entry))
            {
                world = entry.world;
                return true;
            }

            s_Pending.Add(key);
            ScheduleRebuild();

            return true;
        }

        // Whether this component names no world at all, which is a Simulation World source with no asset assigned.
        private static bool NamesNothing(PhysicsWorldProvider provider) =>
            provider.source == PhysicsWorldProvider.SimulationSource.SimulationWorld && provider.simulationWorld == null;

        // Create the preview world for one scene and one named world.
        // Only ever called from the deferred pass, never from a resolve, because it calls into the engine.
        private static PhysicsWorld Create(Key key)
        {
            var scene = key.scene;
            var asset = key.asset;

            // One attempt per world: the entry is the record of that attempt, whether or not it produced a world.
            if (s_Worlds.TryGetValue(key, out var existing))
                return existing.world;

            var entry = new Entry { asset = asset, scene = scene };

            var definition = BuildDefinition(asset);
            entry.drawOptions = definition.drawOptions;
            entry.world = PhysicsWorld.Create(definition);

            // A failed attempt is still recorded, so nothing asks for this world again.
            // Asking is what schedules the pass that would attempt it once more, so without the record the editor would retry once every tick with nothing to stop it.
            // Closing the Prefab, a play-mode transition or a physics reload drops the entry and allows a fresh attempt.
            if (!entry.world.isValid)
            {
                s_Worlds[key] = entry;
                Debug.LogError($"2D Physics: could not create a preview world for '{BuildName(scene, asset)}', so nothing in that Prefab has physics. Close and reopen the Prefab to try again.");

                return default;
            }

            entry.ownerKey = entry.world.SetOwner(null);

            // Never stepped, so nothing authored in Prefab Mode drifts while it is being edited.
            entry.world.paused = true;

            entry.world.SetName(BuildName(scene, asset), entry.ownerKey);
            entry.world.userData = BuildUserData(asset);

            s_Worlds[key] = entry;
            Subscribe(entry);

            return entry.world;
        }

        // The definition for a preview world: the settings of the world it stands in for, with the three that make it inert forced on top.
        // Taking them from the asset rather than from a live world means the real world never has to exist for a prefab to be edited.
        private static PhysicsWorldDefinition BuildDefinition(PhysicsSimulationWorld asset)
        {
            var definition = asset != null ? asset.activeDefinition : PhysicsWorld.defaultWorld.definition;

            // Script rather than merely never stepping it: a world left on an automatic simulation type joins the simulation batch even with nothing to simulate.
            definition.simulationType = PhysicsWorld.SimulationType.Script;

            // Never write a body's pose back onto the prefab's own transforms, which would move the prefab and mark it edited.
            definition.transformWriteMode = PhysicsWorld.TransformWriteMode.Off;

            // Prefab Mode is a Scene view idea, and Unity never renders its contents in the Game view, so neither does its physics.
            definition.drawTarget = PhysicsWorld.DrawTarget.SceneView;

            return definition;
        }

        // The user data of the world this one stands in for, so a pose in the Prefab reads the same value through its preview world that it would read outside the Prefab.
        private static PhysicsUserData BuildUserData(PhysicsSimulationWorld asset) =>
            asset != null ? asset.userData : PhysicsWorld.defaultWorld.userData;

        // Re-read every preview world's name from the asset it stands in for.
        // Renaming an asset raises no change signal on it, so the editor watches for the rename itself and calls this, as it does for the registry's own worlds.
        internal static void RefreshWorldNames()
        {
            foreach (var entry in s_Worlds.Values)
            {
                if (entry.world.isValid)
                    entry.world.SetName(BuildName(entry.scene, entry.asset), entry.ownerKey);
            }
        }

        // A name identifying both the scene being edited and the world this one stands in for, for any readout of live worlds.
        private static string BuildName(Scene scene, PhysicsSimulationWorld asset) =>
            asset != null ? $"Preview: {scene.name} ({asset.name})" : $"Preview: {scene.name}";

        // Follow the asset this preview world stands in for, so an edit to the real world's settings reaches the preview world too.
        private static void Subscribe(Entry entry)
        {
            if (entry.asset == null)
                return;

            entry.onChanged = () => ReapplyDefinition(entry);
            entry.asset.changed += entry.onChanged;

            entry.subscribedDefinition = entry.asset.definition;
            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed += entry.onChanged;
        }

        private static void Unsubscribe(Entry entry)
        {
            if (entry.onChanged == null)
                return;

            if (entry.asset != null)
                entry.asset.changed -= entry.onChanged;

            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed -= entry.onChanged;

            entry.onChanged = null;
            entry.subscribedDefinition = null;
        }

        // Re-read the settings of the world this one stands in for.
        // The asset may have swapped which definition it references, so the subscription is re-pointed before re-applying.
        private static void ReapplyDefinition(Entry entry)
        {
            if (!entry.world.isValid)
                return;

            if (entry.asset != null && entry.subscribedDefinition != entry.asset.definition)
            {
                if (entry.subscribedDefinition != null)
                    entry.subscribedDefinition.Changed -= entry.onChanged;

                entry.subscribedDefinition = entry.asset.definition;
                if (entry.subscribedDefinition != null)
                    entry.subscribedDefinition.Changed += entry.onChanged;
            }

            var definition = BuildDefinition(entry.asset);
            entry.drawOptions = definition.drawOptions;
            entry.world.definition = definition;
            entry.world.userData = BuildUserData(entry.asset);

            // The definition just written carries this world's own draw options, which would show a Prefab currently sitting behind a nested one until the deferred pass below runs.
            ApplyVisibility(entry, visibleScene);

            // A body keeps the 2D position it was built with, so a change of transform plane leaves it at coordinates belonging to the old plane.
            // Rebuilding the scene's components re-reads each one from its Transform, which is the only thing that places them correctly for the new plane.
            ScheduleRebuild();
        }

        // A preview world standing in for the default world follows that world's settings, which have no asset to signal a change.
        // The follow-up is deferred rather than done here: this runs while the engine is reporting a change it is still in the middle of, so writing another world's definition from inside it would re-enter the engine.
        private static void OnWorldDefinitionChanged(PhysicsWorld world)
        {
            if (!world.isDefaultWorld || s_DefaultFollowScheduled)
                return;

            s_DefaultFollowScheduled = true;
            EditorApplication.delayCall += FollowDefaultWorld;
        }

        // Re-read the default world's settings into every preview world standing in for it.
        private static void FollowDefaultWorld()
        {
            s_DefaultFollowScheduled = false;

            foreach (var entry in s_Worlds.Values)
            {
                if (entry.asset == null)
                    ReapplyDefinition(entry);
            }
        }

        // Opening a Prefab from inside another hides the outer one, so its worlds have to stop drawing.
        // Scheduled rather than applied here for two reasons: the new stage is not the current one yet, and a Prefab with no physics of its own would otherwise never prompt a pass, leaving the outer worlds drawing over it.
        private static void OnPrefabStageOpened(PrefabStage stage) => ScheduleRebuild();

        // Drop the worlds belonging to a Prefab leaving Prefab Mode, before its scene goes.
        private static void OnPrefabStageClosing(PrefabStage stage)
        {
            DestroyScene(stage.scene);

            // Leaving an inner Prefab makes the outer one visible again, so its worlds have to start drawing.
            ScheduleRebuild();
        }

        private static void DestroyScene(Scene scene)
        {
            var doomed = new List<Key>();
            foreach (var pair in s_Worlds)
            {
                if (pair.Key.scene == scene)
                    doomed.Add(pair.Key);
            }

            foreach (var key in doomed)
                Destroy(key);
        }

        // Create the worlds asked for by a resolve since the last pass, which could not create them itself.
        private static void CreatePending()
        {
            if (s_Pending.Count == 0)
                return;

            foreach (var key in s_Pending)
            {
                if (key.scene.IsValid())
                    Create(key);
            }

            s_Pending.Clear();
        }

        // Drop any world no component names any more.
        // Re-pointing a pose at a different Simulation World leaves the previous world with nothing in it, and it would otherwise live, subscribed to its asset, until Prefab Mode closed.
        // A disabled component still counts as naming its world, so toggling one off does not throw its world away.
        private static void PruneUnnamedWorlds(List<MonoBehaviour> rebuildables)
        {
            var named = new HashSet<Key>();
            foreach (var behaviour in rebuildables)
            {
                if (behaviour is not PhysicsWorldProvider provider || NamesNothing(provider))
                    continue;

                var asset = provider.source == PhysicsWorldProvider.SimulationSource.SimulationWorld ? provider.simulationWorld : null;
                named.Add(new Key(provider.gameObject.scene, asset));
            }

            var doomed = new List<Key>();
            foreach (var pair in s_Worlds)
            {
                if (!named.Contains(pair.Key))
                    doomed.Add(pair.Key);
            }

            foreach (var key in doomed)
                Destroy(key);
        }

        // Drop the worlds of any scene that has gone without announcing it, which a preview scene other than Prefab Mode can do.
        private static void PruneClosedScenes()
        {
            var doomed = new List<Key>();
            foreach (var pair in s_Worlds)
            {
                if (!pair.Key.scene.IsValid())
                    doomed.Add(pair.Key);
            }

            foreach (var key in doomed)
                Destroy(key);
        }

        private static void Destroy(Key key)
        {
            if (!s_Worlds.TryGetValue(key, out var entry))
                return;

            Unsubscribe(entry);

            if (entry.world.isValid)
                entry.world.Destroy(entry.ownerKey);

            s_Worlds.Remove(key);
        }

        private static void DestroyAll()
        {
            foreach (var entry in s_Worlds.Values)
            {
                Unsubscribe(entry);

                if (entry.world.isValid)
                    entry.world.Destroy(entry.ownerKey);
            }

            s_Worlds.Clear();
            s_Pending.Clear();
        }

        // Whether preview worlds have been torn down and not yet rebuilt.
        // A component in a preview scene has no body while this is true, which is a passing state rather than a failure, so a reader such as an inspector can hold off reporting it.
        internal static bool rebuildPending => s_RebuildScheduled || s_Pending.Count > 0;

        // Raised after each rebuild pass, so a reader that held off while rebuildPending can look again.
        internal static event Action rebuildCompleted
        {
            add => s_RebuildCompleted.Add(value);
            remove => s_RebuildCompleted.Remove(value);
        }

        // Rebuild every physics component in a preview scene on the next editor tick, once the transition that prompted it has settled.
        private static void ScheduleRebuild()
        {
            if (s_RebuildScheduled)
                return;

            s_RebuildScheduled = true;

            // Removed before adding, so a flag the statics cleanup clears on a play-mode transition cannot leave a second copy queued alongside the pending one.
            EditorApplication.delayCall -= RebuildPreviewScenes;
            EditorApplication.delayCall += RebuildPreviewScenes;
        }

        // A preview scene stays open across a play-mode transition and a domain reload, so its components are never re-enabled and keep handles into worlds the engine destroyed.
        // This gives them the same rebuild an undo gives, which re-resolves the world and builds again, in dependency order.
        private static void RebuildPreviewScenes()
        {
            try
            {
                RunRebuildPass();
            }
            finally
            {
                s_RebuildCompleted.Invoke();
            }
        }

        private static void RunRebuildPass()
        {
            s_RebuildScheduled = false;

            PruneClosedScenes();
            CreatePending();

            // Preview scene objects are not reachable through FindObjectsByType, so the whole loaded set is filtered instead.
            var rebuildables = new List<MonoBehaviour>();
            foreach (var behaviour in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (behaviour is IPhysicsRebuildable && EditorSceneManager.IsPreviewSceneObject(behaviour))
                    rebuildables.Add(behaviour);
            }

            PruneUnnamedWorlds(rebuildables);

            if (rebuildables.Count == 0)
                return;

            // Dependency order is the execution order: worlds before bodies before shapes and joints.
            rebuildables.Sort((a, b) => GetExecutionOrder(a.GetType()).CompareTo(GetExecutionOrder(b.GetType())));

            // Isolate each rebuild: a throwing component must not abort the rest of the pass.
            // A disable and enable rather than the undo path: a pose refuses an undo rebuild while it still holds a valid body, and this pass exists precisely to replace bodies that are valid but built against the old world.
            foreach (var behaviour in rebuildables)
            {
                try
                {
                    if (!behaviour.enabled)
                        continue;

                    behaviour.enabled = false;
                    behaviour.enabled = true;
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, behaviour);
                }
            }

            ApplyVisibility();

            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        // Draw only the worlds of the Prefab currently on screen.
        // Opening a Prefab from inside another leaves both loaded, and Unity shows only the inner one, so the outer one's worlds would otherwise keep drawing their own copy of the same content on top.
        private static void ApplyVisibility()
        {
            var visible = visibleScene;

            foreach (var pair in s_Worlds)
            {
                if (!pair.Value.world.isValid)
                    continue;

                ApplyVisibility(pair.Value, visible);
            }
        }

        // Put one world's draw options in line with whether its Prefab is the one on screen.
        private static void ApplyVisibility(Entry entry, Scene visible) =>
            entry.world.drawOptions = entry.scene == visible ? entry.drawOptions : PhysicsWorld.DrawOptions.Off;

        // The scene of the Prefab currently on screen, or no scene when none is open.
        private static Scene visibleScene
        {
            get
            {
                var stage = PrefabStageUtility.GetCurrentPrefabStage();

                return stage != null ? stage.scene : default;
            }
        }

        // The component type's [DefaultExecutionOrder] value (cached); zero when the attribute is absent.
        private static int GetExecutionOrder(Type type)
        {
            if (!s_ExecutionOrder.TryGetValue(type, out var order))
            {
                var attribute = (DefaultExecutionOrder)Attribute.GetCustomAttribute(type, typeof(DefaultExecutionOrder));
                order = attribute?.order ?? 0;
                s_ExecutionOrder[type] = order;
            }

            return order;
        }

        #region Internal

        // One preview scene and one world named within it, which together identify a preview world.
        // A null asset stands for the default world.
        private readonly struct Key : IEquatable<Key>
        {
            public Key(Scene scene, PhysicsSimulationWorld asset)
            {
                this.scene = scene;
                this.asset = asset;

                m_AssetId = asset != null ? asset.GetEntityId() : default;
            }

            public readonly Scene scene;
            public readonly PhysicsSimulationWorld asset;

            // The asset's id, read once when the key is made, and the only thing identity is built on.
            // Unity reports a deleted asset as null, so deriving identity from the reference would change a stored key's hash the moment its asset is deleted, and the entry it stands for could never be found again.
            private readonly EntityId m_AssetId;

            public bool Equals(Key other) => scene == other.scene && m_AssetId == other.m_AssetId;
            public override bool Equals(object other) => other is Key key && Equals(key);
            public override int GetHashCode() => HashCode.Combine(scene.handle, m_AssetId);
        }

        // One live preview world, with the asset it stands in for and the subscriptions that keep its settings current.
        private sealed class Entry
        {
            public PhysicsWorld world;
            public int ownerKey;
            public Scene scene;
            public PhysicsSimulationWorld asset;

            // The draw options this world was built with, restored whenever its Prefab is the one on screen again.
            public PhysicsWorld.DrawOptions drawOptions;

            public PhysicsSimulationDefinition subscribedDefinition;
            public Action onChanged;
        }

        // Worlds a resolve has asked for but could not create, since a resolve must not call into the engine.
        // Drained by the next deferred pass.
        [NoAutoStaticsCleanup]
        private static readonly HashSet<Key> s_Pending = new();

        // Live preview worlds, by scene and named world.
        // NoAutoStaticsCleanup: the hooks above own tearing this down, since they must destroy the engine worlds rather than just drop references.
        [NoAutoStaticsCleanup]
        private static readonly Dictionary<Key, Entry> s_Worlds = new();

        // Per-type [DefaultExecutionOrder] value, cached (the type set is small and stable).
        [AutoStaticsCleanup] private static readonly Dictionary<Type, int> s_ExecutionOrder = new();

        // The rebuildCompleted subscriber list.
        // NoAutoStaticsCleanup: an inspector adds and removes its own handler as it is shown and hidden, so clearing this on a play transition would drop a still-valid subscription; only code unload clears it.
        [NoAutoStaticsCleanup]
        private static readonly PhysicsEventList s_RebuildCompleted = new();

        // Coalesces repeated requests into a single deferred rebuild.
        [AutoStaticsCleanup] private static bool s_RebuildScheduled;

        // Coalesces repeated default-world definition changes into a single deferred follow-up.
        [AutoStaticsCleanup] private static bool s_DefaultFollowScheduled;

        #endregion
    }
}
