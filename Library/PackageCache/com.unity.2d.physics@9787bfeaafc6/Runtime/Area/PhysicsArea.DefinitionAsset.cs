using Unity.Collections;
using Unity.Mathematics;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Shape definition and its shared config assets: local-or-asset resolution, subscribing to asset changes, and authoring-time resync.
    public abstract partial class PhysicsArea
    {
        /// <summary>
        /// The local shape definition used when no definition asset is assigned.
        /// </summary>
        /// <remarks>
        /// Changing this does not update the running shape until you call <see cref="ApplyDefinition"/>.
        /// Read <see cref="activeDefinition"/> for the definition currently in effect.
        /// </remarks>
        public PhysicsShapeDefinition definition
        {
            get => m_Definition;
            set => m_Definition = value;
        }

        /// <summary>
        /// An optional shared definition asset that overrides the local definition.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/>. When assigned, this asset provides the definition; when empty, the local definition is used.
        /// If the assigned asset has been deleted, the area builds no shapes rather than using the local definition in its place.
        /// Changing this does not update the running shape until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public PhysicsAreaDefinition definitionAsset
        {
            get => m_DefinitionAsset;
            set
            {
                m_DefinitionAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// An optional shared contact filter asset that overrides the contact filter of the definition in effect.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset's contact filter replaces the one from <see cref="activeDefinition"/>, whether that comes from the <see cref="definitionAsset"/> or the local <see cref="definition"/>.
        /// If the assigned asset has been deleted, the area builds no shapes rather than using the contact filter of the definition in effect.
        /// Changing this does not update the running shape until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public PhysicsContactFilter contactAsset
        {
            get => m_ContactAsset;
            set
            {
                m_ContactAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// An optional shared surface material asset that overrides the surface material of the definition in effect.
        /// </summary>
        /// <remarks>
        /// When assigned, this asset's surface material replaces the one from <see cref="activeDefinition"/>, whether that comes from the <see cref="definitionAsset"/> or the local <see cref="definition"/>.
        /// If the assigned asset has been deleted, the area builds no shapes rather than using the surface material of the definition in effect.
        /// Changing this does not update the running shape until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public PhysicsSurfaceMaterial materialAsset
        {
            get => m_MaterialAsset;
            set
            {
                m_MaterialAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The shape definition currently in effect.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="definitionAsset"/> value when an asset is assigned, otherwise the local <see cref="definition"/>.
        /// Any assigned <see cref="contactAsset"/> and <see cref="materialAsset"/> overrides are applied on top of that value regardless.
        /// It reflects the authored settings, not the live state of the shape; read a shape handle for the per-shape live state.
        /// </remarks>
        public PhysicsShapeDefinition activeDefinition
        {
            get
            {
                var def = m_DefinitionAsset != null ? m_DefinitionAsset.value : m_Definition;
                if (m_ContactAsset != null)
                    def.contactFilter = m_ContactAsset.value;
                if (m_MaterialAsset != null)
                    def.surfaceMaterial = m_MaterialAsset.value;
                return def;
            }
        }

        // Whether the definition, contact or material asset slot holds an asset that has since been deleted, which leaves the area with no settings to build its shapes from.
        private bool definitionAssetsMissing =>
            PhysicsAssetBase.IsMissing(m_DefinitionAsset) || PhysicsAssetBase.IsMissing(m_ContactAsset) || PhysicsAssetBase.IsMissing(m_MaterialAsset);

        /// <summary>
        /// Re-applies the resolved definition to the live shape in place, without recreating it.
        /// Geometry is not part of the definition; use ApplyGeometry for that.
        /// Builds the shapes when none exist, such as after a new definition, contact or material asset replaces one that was deleted.
        /// </summary>
        /// <remarks>
        /// See <see cref="definition"/> and <see cref="ApplyGeometry"/>.
        /// </remarks>
        public virtual void ApplyDefinition()
        {
            // With no shapes to write to, build them, which creates them from the current definition.
            if (!hasShapes)
            {
                Rebuild();
                return;
            }

            // There is deliberately no "nothing changed" check here, even though an edit only writes what changed.
            // A caller reaching this method has explicitly asked for the definition to be applied, and skipping the write would silently
            // drop a re-apply of shapes something else had written to directly, which is the one thing this method exists to do.
            WriteDefinitionToShapes(UpdateReasons.Definition | UpdateReasons.UserData | UpdateReasons.Callbacks);
        }

        /// <summary>
        /// Writes the parts of the resolved definition, user data and callback target named by the reasons to every existing shape, without recreating them.
        /// </summary>
        /// <remarks>
        /// Call it from <see cref="UpdateShapes"/> to handle an edit that changed only these, rather than rebuilding every shape.
        /// A surface material or contact filter change on its own writes only that part, which costs less than writing the whole definition.
        /// It writes the same values to every shape, so an area whose shapes differ from each other in these values should rebuild instead.
        /// Does nothing when the area has no shapes, or when none of the reasons is one it writes.
        /// See <see cref="UpdateReasons"/>.
        /// </remarks>
        /// <param name="reasons">The changes to write.</param>
        protected void ApplyDefinitionChanges(UpdateReasons reasons)
        {
            if (!hasShapes)
                return;

            WriteDefinitionToShapes(reasons);
        }

        // Whether an edit changed only the settings every shape shares, so writing them to the existing shapes handles the whole edit.
        // An area whose shapes all take the same values uses this to choose between ApplyDefinitionChanges and a rebuild.
        private protected static bool IsSharedSettingsOnly(UpdateReasons reasons) => reasons != UpdateReasons.None && (reasons & ~k_SharedSettingsReasons) == 0;

        // Write the parts named by the reasons to every valid shape, then record what the shapes now carry.
        private void WriteDefinitionToShapes(UpdateReasons reasons)
        {
            if ((reasons & k_SharedSettingsReasons) == 0)
                return;

            // A shape in the list may no longer be valid, and a batch call warns about every one it skips, so only the valid shapes are written.
            // The list is only copied when it holds an invalid shape, which leaves the usual case without the copy.
            var shapes = m_Shapes.AsArray();
            var valid = default(NativeList<PhysicsShape>);

            for (var i = 0; i < shapes.Length; i++)
            {
                if (shapes[i].isValid)
                {
                    if (valid.IsCreated)
                        valid.Add(shapes[i]);

                    continue;
                }

                if (!valid.IsCreated)
                {
                    valid = new NativeList<PhysicsShape>(shapes.Length, Allocator.Temp);
                    valid.AddRange(shapes.GetSubArray(0, i));
                }
            }

            // Each value is the same for every shape, so each is written in one call rather than one call per shape.
            // The whole definition includes the surface material and contact filter, so either of those on its own is only written when the rest did not change.
            // A batch call warns when given no shapes, so an empty list writes nothing.
            var written = valid.IsCreated ? valid.AsArray().AsReadOnlySpan() : shapes.AsReadOnlySpan();
            if (written.Length > 0)
            {
                var definition = activeDefinition;

                if ((reasons & UpdateReasons.Definition) != 0)
                {
                    PhysicsShape.SetBatchDefinition(written, definition);
                }
                else
                {
                    if ((reasons & UpdateReasons.SurfaceMaterial) != 0)
                        PhysicsShape.SetSurfaceMaterial(written, definition.surfaceMaterial);

                    if ((reasons & UpdateReasons.ContactFilter) != 0)
                        PhysicsShape.SetContactFilter(written, definition.contactFilter);
                }

                if ((reasons & UpdateReasons.UserData) != 0)
                    PhysicsShape.SetUserData(written, userData);

                if ((reasons & UpdateReasons.Callbacks) != 0)
                    PhysicsShape.SetCallbackTarget(written, resolvedCallbackTarget);
            }

            if (valid.IsCreated)
                valid.Dispose();

            RecordAppliedDefinition();
        }

        // Record what the shapes now carry after a build or an edit update, including their placement, so a later edit can tell what it changed.
        // Only an edit reads what is recorded, and every edit is in the Editor, so a player records nothing.
        private void RecordAppliedState()
        {
#if UNITY_EDITOR
            RecordAppliedDefinition();
            m_AppliedTransformationHash = xxHash3.Hash64(m_Transformation);
            m_AppliedCustomSettingsHash = customSettingsHash;
#endif
        }

        // Record the definition, user data and callback target the shapes now carry.
        private void RecordAppliedDefinition()
        {
#if UNITY_EDITOR
            var definition = activeDefinition;
            var surfaceMaterial = definition.surfaceMaterial;
            var contactFilter = definition.contactFilter;
            var appliedUserData = userData;

            m_AppliedDefinitionHash = DefinitionHashWithoutMaterialAndFilter(definition);
            m_AppliedSurfaceMaterialHash = xxHash3.Hash64(surfaceMaterial);
            m_AppliedContactFilterHash = xxHash3.Hash64(contactFilter);
            m_AppliedUserDataHash = xxHash3.Hash64(appliedUserData);
            m_AppliedCallbackTarget = resolvedCallbackTarget;
#endif
        }

#if UNITY_EDITOR
        // What an edit changed since the shapes last had everything written to them.
        //
        // This compares against what was last written rather than watching for a change, because an inspector edit writes the serialized field
        // directly and never passes through the property setters that could have flagged one.
        // Each value is hashed from its raw bytes into 64 bits, rather than with its own hash method.
        // A type's own hash can fold two different values together, such as a mask with every bit off and one with every bit on, which then hash the same.
        private UpdateReasons changedReasons
        {
            get
            {
                var definition = activeDefinition;
                var surfaceMaterial = definition.surfaceMaterial;
                var contactFilter = definition.contactFilter;
                var currentUserData = userData;
                var reasons = UpdateReasons.None;

                if (math.any(DefinitionHashWithoutMaterialAndFilter(definition) != m_AppliedDefinitionHash))
                    reasons |= UpdateReasons.Definition;

                if (math.any(xxHash3.Hash64(surfaceMaterial) != m_AppliedSurfaceMaterialHash))
                    reasons |= UpdateReasons.SurfaceMaterial;

                if (math.any(xxHash3.Hash64(contactFilter) != m_AppliedContactFilterHash))
                    reasons |= UpdateReasons.ContactFilter;

                if (math.any(xxHash3.Hash64(currentUserData) != m_AppliedUserDataHash))
                    reasons |= UpdateReasons.UserData;

                if (!ReferenceEquals(resolvedCallbackTarget, m_AppliedCallbackTarget))
                    reasons |= UpdateReasons.Callbacks;

                if (math.any(xxHash3.Hash64(m_Transformation) != m_AppliedTransformationHash))
                    reasons |= UpdateReasons.Transformation;

                // The derived area's own settings, so an edit changing them together with a shared setting is not mistaken for a shared-settings-only edit.
                if (customSettingsHash != m_AppliedCustomSettingsHash)
                    reasons |= UpdateReasons.CustomSettings;

                return reasons;
            }
        }

        // A hash of the definition with its surface material and contact filter cleared, so it changes only when the rest of the definition does.
        private static uint2 DefinitionHashWithoutMaterialAndFilter(PhysicsShapeDefinition definition)
        {
            definition.surfaceMaterial = default;
            definition.contactFilter = default;

            return xxHash3.Hash64(definition);
        }

        // Bring the shapes in step with an edit to the area or to an asset it uses.
        // UpdateShapes is told what changed and either handles it or rebuilds, so afterwards the shapes carry everything current and that is recorded.
        // An area with no shapes builds instead, through ApplyGeometry so a composite watching the area hears about it too.
        // This is how a fixed asset slot, such as a new asset assigned after a deleted one, builds the shapes without the area being re-enabled.
        private void ApplyEdit()
        {
            if (!hasShapes)
            {
                ApplyGeometry();
                return;
            }

            RequestUpdate(changedReasons);

            if (hasShapes)
                RecordAppliedState();
        }
#endif


        /// <summary>
        /// The optional shared geometry asset assigned to this area, or null when it has none.
        /// </summary>
        /// <remarks>
        /// Each concrete area with a geometry asset overrides this to expose its own asset slot, as this non-generic base type. The base only subscribes to the asset's Changed event; a concrete area reads its own typed <c>geometryAsset</c> property when generating shapes.
        /// </remarks>
        protected internal virtual PhysicsAssetBase geometryAssetBase => null;

        // Whether this area draws geometry from the given asset anywhere, so the editor can rebuild it when that asset is about to be deleted.
        // The default covers the single geometryAssetBase above; a composite overrides this to also report its per-layer assets, which geometryAssetBase does not expose.
        // Declared internal so the editor's asset-deletion watcher can call it via InternalsVisibleTo.
        internal virtual bool ReferencesGeometryAsset(PhysicsAssetBase asset) => geometryAssetBase == asset;

        // Whether this area uses the given asset in any slot, its definition, contact, material or geometry, so the editor can rebuild it when that asset is about to be deleted.
        internal bool ReferencesAsset(PhysicsAssetBase asset) =>
            m_DefinitionAsset == asset || m_ContactAsset == asset || m_MaterialAsset == asset || ReferencesGeometryAsset(asset);

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Validate the transformation.
            m_Transformation.Validate();

            // Authoring only: skip component-driven changes during play, unless the user has opted into play-mode area authoring.
            if (!PhysicsAuthoringAllowance.Allows(PhysicsAuthoringAllowance.Targets.Area) || !isActiveAndEnabled)
                return;

            RefreshAssetSubscriptions();

            // Re-resolve the pose, which rebuilds only if the owning body changed, then bring the shapes in step with whatever the edit changed.
            // A pose switch rebuilds on the new body, which records what the fresh shapes carry, so the edit update after it only sees changes the area itself holds.
            Apply();
            ApplyEdit();
        }
#endif

        // Move the subscriptions to the assets now in the definition, contact, material and geometry slots.
        // OnValidate calls this for an Inspector edit, and each asset setter calls it for an assignment from a script, which never reaches OnValidate.
        // Only an enabled area is subscribed; a disabled one subscribes when it is next enabled.
        private protected void RefreshAssetSubscriptions()
        {
            if (!isActiveAndEnabled)
                return;

            if (m_SubscribedDefinitionAsset == m_DefinitionAsset && m_SubscribedContact == m_ContactAsset &&
                m_SubscribedMaterial == m_MaterialAsset && m_SubscribedGeometry == geometryAssetBase)
                return;

            UnsubscribeAssets();
            SubscribeAssets();
        }

        private void SubscribeAssets()
        {
            m_OnAssetChangedHandler ??= OnAssetChanged;

            if (m_DefinitionAsset != null)
            {
                m_DefinitionAsset.Changed += m_OnAssetChangedHandler;
                m_SubscribedDefinitionAsset = m_DefinitionAsset;
            }

            if (m_ContactAsset != null)
            {
                m_ContactAsset.Changed += m_OnAssetChangedHandler;
                m_SubscribedContact = m_ContactAsset;
            }

            if (m_MaterialAsset != null)
            {
                m_MaterialAsset.Changed += m_OnAssetChangedHandler;
                m_SubscribedMaterial = m_MaterialAsset;
            }

            var resolvedGeometryAsset = geometryAssetBase;
            if (resolvedGeometryAsset != null)
            {
                resolvedGeometryAsset.Changed += m_OnAssetChangedHandler;
                m_SubscribedGeometry = resolvedGeometryAsset;
            }
        }

        private void UnsubscribeAssets()
        {
            if (m_SubscribedDefinitionAsset != null)
            {
                m_SubscribedDefinitionAsset.Changed -= m_OnAssetChangedHandler;
                m_SubscribedDefinitionAsset = null;
            }

            if (m_SubscribedContact != null)
            {
                m_SubscribedContact.Changed -= m_OnAssetChangedHandler;
                m_SubscribedContact = null;
            }

            if (m_SubscribedMaterial != null)
            {
                m_SubscribedMaterial.Changed -= m_OnAssetChangedHandler;
                m_SubscribedMaterial = null;
            }

            if (m_SubscribedGeometry != null)
            {
                m_SubscribedGeometry.Changed -= m_OnAssetChangedHandler;
                m_SubscribedGeometry = null;
            }
        }

        private void OnAssetChanged()
        {
#if UNITY_EDITOR
            // Guard against a destroyed-but-still-subscribed area (e.g. an undo/redo cascade).
            if (this == null)
                return;

            // A shared config asset was edited; this only fires in the Editor (from the asset's OnValidate).
            // In edit mode the shapes are brought in step the same way as an edit to the area itself; in play mode the change is pushed to the live shapes in place.
            // Both paths also notify any composite watching this area (see RaiseContributionChanged), so an area on a Composite-Mode pose recomposes too.
            if (Application.isPlaying)
            {
                ApplyDefinition();
                ApplyGeometry();
            }
            else
            {
                ApplyEdit();
            }
#endif
        }
    }
}
