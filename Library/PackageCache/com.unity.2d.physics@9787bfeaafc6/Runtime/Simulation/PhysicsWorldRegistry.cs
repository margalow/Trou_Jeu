using System;
using System.Collections.Generic;

using Unity.Scripting.LifecycleManagement;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // The single source of live worlds, keyed by the Physics Simulation World asset that identifies each one.
    // Ownership drives lifetime: an owner (a PhysicsSimulation component, a world-referencing component such as a PhysicsPose, or an API caller) acquires a world by its asset and releases it when done.
    // The world is created on the first owner and destroyed when the last one releases, so a world is a singleton per asset no matter how many owners reference it.
    // Poses never own a world; they only read it through TryGetWorld and rebuild when `changed` fires.
    internal static partial class PhysicsWorldRegistry
    {
        // One live world plus the owners that keep it alive.
        // The owners list is the ref-count: the world lives while it holds any owner and is destroyed when the last one is removed.
        // Owners are the objects that requested the world (a PhysicsSimulation component, or a world-referencing component such as a PhysicsPose), kept so tooling can name what holds each world.
        private sealed class Entry
        {
            public PhysicsWorld world;
            public int ownerKey;
            public readonly List<UnityEngine.Object> owners = new();

            // The identity asset this world was built from, kept so the entry can re-read it when the asset signals a change.
            public PhysicsSimulationWorld asset;

            // The definition asset currently subscribed for live re-apply, and the cached handler used to add/remove that subscription.
            // The definition can be swapped on the asset, so the subscription is re-pointed to whatever the asset references now.
            public PhysicsSimulationDefinition subscribedDefinition;
            public Action onChanged;
        }

        // Live worlds by identity asset.
        // NoAutoStaticsCleanup: the transition/code-unload hooks below own tearing this down (they must destroy the engine worlds, not just drop references).
        [NoAutoStaticsCleanup]
        private static readonly Dictionary<PhysicsSimulationWorld, Entry> s_Worlds = new();

        // Raised whenever a world appears or disappears (any acquire that creates, any release that destroys).
        // NoAutoStaticsCleanup: live Poses add and remove their own handlers while enabled, so clearing it on a play transition would drop still-valid subscriptions; only code unload clears it.
        [NoAutoStaticsCleanup]
        private static readonly PhysicsEventList s_Changed = new();

        // Raised whenever the set of live worlds changes.
        // A Pose subscribes while enabled and re-resolves its world when this fires.
        internal static event Action changed
        {
            add => s_Changed.Add(value);
            remove => s_Changed.Remove(value);
        }

        // Acquire the world identified by `asset` on behalf of `owner`, creating it on the first owner.
        // Returns the live world (the default world when `asset` is null, which no real owner should pass).
        internal static PhysicsWorld AcquireOwner(PhysicsSimulationWorld asset, UnityEngine.Object owner)
        {
            if (asset == null)
                return PhysicsWorld.defaultWorld;

            if (!s_Worlds.TryGetValue(asset, out var entry))
            {
                entry = new Entry { asset = asset };
                CreateWorld(entry);

                s_Worlds.Add(asset, entry);
                Subscribe(entry);
                s_Changed.Invoke();
            }
            else
            {
                RecreateLostWorld(entry);
            }

            // One hold per owner: acquiring a world this owner already holds is a no-op.
            // This lets an owner re-run its acquire across domain loads and play-mode teardown without double-counting or churning a world that is already correct.
            if (!entry.owners.Contains(owner))
                entry.owners.Add(owner);

            return entry.world;
        }

        // Create the entry's world from its asset, owned by the asset and named after it.
        private static void CreateWorld(Entry entry)
        {
            entry.world = PhysicsWorld.Create(entry.asset.activeDefinition);
            if (!entry.world.isValid)
                return;

            entry.world.userData = entry.asset.userData;
            entry.ownerKey = entry.world.SetOwner(entry.asset);
            ApplyName(entry);
        }

        // Whether the entry's world is still the one it created.
        // A Single scene load destroys every world with nothing persisting in it, and a destroyed world's handle never becomes valid again, even when its slot is reused.
        // The owner check confirms the world is still owned by the entry's asset.
        private static bool HasOwnWorld(Entry entry) => entry.world.isValid && entry.world.owner == entry.asset;

        // Create the entry's world again when a scene load destroyed it, while owners that outlived the load still hold the entry.
        // Nothing of the old world is lost, as it was destroyed only because nothing in it persisted.
        private static void RecreateLostWorld(Entry entry)
        {
            if (entry.asset == null || HasOwnWorld(entry))
                return;

            // The asset can have swapped its definition while the world was lost, so the new world's definition is the one subscribed for live edits.
            SubscribeDefinition(entry);

            CreateWorld(entry);

            // A world that could not be created raises nothing, as each pose reads the world again when it hears of a change and would try to create it again without end.
            if (entry.world.isValid)
                s_Changed.Invoke();
        }

        // Release `owner`'s hold on the world identified by `asset`, destroying it when the last owner releases.
        // A world that must outlive its owners coming and going needs an explicit owner with its own longer lifetime (e.g. a PhysicsSimulation kept alive across scenes), not a flag on the asset.
        internal static void ReleaseOwner(PhysicsSimulationWorld asset, UnityEngine.Object owner)
        {
            if (asset == null || !s_Worlds.TryGetValue(asset, out var entry))
                return;

            entry.owners.Remove(owner);
            if (entry.owners.Count > 0)
                return;

            Unsubscribe(entry);

            // A handle a scene load destroyed and reissued is someone else's world, so only the entry's own world is destroyed.
            if (HasOwnWorld(entry) && !entry.world.isDefaultWorld)
                entry.world.Destroy(entry.ownerKey);

            s_Worlds.Remove(asset);
            s_Changed.Invoke();
        }

        // Subscribe the entry to its asset's change signal, and to the definition that asset currently references, so a live edit to either re-applies to the world.
        private static void Subscribe(Entry entry)
        {
            entry.onChanged = () => ReapplyAsset(entry);
            entry.asset.changed += entry.onChanged;

            entry.subscribedDefinition = entry.asset.definition;
            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed += entry.onChanged;
        }

        // Re-read the asset (and its definition) into the already-live world, following any edit to the world config or userData.
        // The asset may have swapped which definition it references, so the definition subscription is re-pointed before re-applying.
        private static void ReapplyAsset(Entry entry)
        {
            // An asset signals a change from its own destruction, and there is then nothing left to read from it.
            // Its world goes with it rather than being left behind: every release path resolves the asset its owner holds, and Unity reports a destroyed asset as null, so no owner could ever release this world again.
            // This is checked first, so the entry is dropped even when a scene load has already destroyed its world.
            if (entry.asset == null || entry.asset.isBeingDestroyed)
            {
                DestroyOrphaned(entry);
                return;
            }

            if (!entry.world.isValid || entry.world.isDefaultWorld)
                return;

            // A world a scene load destroyed is created again on the next acquire or read, and takes the asset's current state then.
            if (!HasOwnWorld(entry))
                return;

            SubscribeDefinition(entry);

            entry.world.definition = entry.asset.activeDefinition;
            entry.world.userData = entry.asset.userData;

            ApplyName(entry);
        }

        // Re-point the definition subscription to the definition the asset references now, when the asset has swapped it.
        private static void SubscribeDefinition(Entry entry)
        {
            if (entry.subscribedDefinition == entry.asset.definition)
                return;

            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed -= entry.onChanged;

            entry.subscribedDefinition = entry.asset.definition;
            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed += entry.onChanged;
        }

        // Drop the world of an asset that has been deleted, along with its entry and subscriptions.
        // Safe to call from the asset's own change signal: the subscriber list dispatches from a snapshot, so removing this handler mid-raise does not disturb it.
        private static void DestroyOrphaned(Entry entry)
        {
            Unsubscribe(entry);

            // A world a scene load destroyed is already gone, so only a world that is still the entry's own is destroyed.
            if (HasOwnWorld(entry) && !entry.world.isDefaultWorld)
                entry.world.Destroy(entry.ownerKey);

            s_Worlds.Remove(entry.asset);
            s_Changed.Invoke();
        }

        // Name the world after the asset that identifies it, so any readout of live worlds names something the user can find in their project instead of "World #N".
        // An owned world only accepts a name along with its owner key, so this must run after the owner has been taken.
        private static void ApplyName(Entry entry) => entry.world.SetName(entry.asset.name, entry.ownerKey);

        // Re-read every live world's name from its asset.
        // Renaming an asset does not signal a change on it, so the editor watches for the rename itself and calls this.
        // A world outlives its asset when that asset is deleted while an owner still holds the world, and a deleted asset has no name to read.
        internal static void RefreshWorldNames()
        {
            foreach (var entry in s_Worlds.Values)
            {
                if (entry.asset != null && HasOwnWorld(entry) && !entry.world.isDefaultWorld)
                    ApplyName(entry);
            }
        }

        // Drop the entry's subscriptions before its world is destroyed, so a torn-down world is never re-applied to.
        private static void Unsubscribe(Entry entry)
        {
            if (entry.onChanged == null)
                return;

            entry.asset.changed -= entry.onChanged;
            if (entry.subscribedDefinition != null)
                entry.subscribedDefinition.Changed -= entry.onChanged;

            entry.onChanged = null;
            entry.subscribedDefinition = null;
        }

        // Read the live world for `asset` without owning it; false when no world is currently alive for it.
        // An entry whose world a scene load destroyed gets it created again here, as its owners still expect it.
        internal static bool TryGetWorld(PhysicsSimulationWorld asset, out PhysicsWorld world)
        {
            if (asset != null && s_Worlds.TryGetValue(asset, out var entry))
            {
                RecreateLostWorld(entry);

                if (entry.world.isValid)
                {
                    world = entry.world;
                    return true;
                }
            }

            world = default;
            return false;
        }

        // The identity assets whose worlds are currently live, for the settings Active-worlds readout.
        internal static IReadOnlyCollection<PhysicsSimulationWorld> liveWorlds => s_Worlds.Keys;

        // The owners currently holding the world for `asset` open (empty when it is not live), for the settings Active-worlds readout.
        internal static IReadOnlyList<UnityEngine.Object> OwnersOf(PhysicsSimulationWorld asset) =>
            s_Worlds.TryGetValue(asset, out var entry) ? entry.owners : Array.Empty<UnityEngine.Object>();

        // Destroy every owned world and clear the table.
        // Runs on both play-mode transitions and code unload: engine worlds must not survive a transition as stale handles, matching how a PhysicsSimulation tore its own world down on disable.
        // Owners re-acquire on their next enable.
        [OnEnteringPlayMode, OnExitingPlayMode, OnCodeUnloading]
        private static void Teardown() => DestroyAllWorlds();

        // Destroy every owned world and clear the table.
        // The lifecycle hooks call this on play transitions and code unload; tests also call it to isolate the registry between cases (there is no play transition between edit-mode tests to reset it).
        internal static void DestroyAllWorlds()
        {
            foreach (var entry in s_Worlds.Values)
            {
                Unsubscribe(entry);

                if (HasOwnWorld(entry) && !entry.world.isDefaultWorld)
                    entry.world.Destroy(entry.ownerKey);
            }

            s_Worlds.Clear();
        }

        // Drop any stale handlers a skipped OnDisable could leave behind; only on code unload, never on a play transition (see s_Changed).
        [OnCodeUnloading]
        private static void ClearSubscribers() => s_Changed.Clear();
    }
}
