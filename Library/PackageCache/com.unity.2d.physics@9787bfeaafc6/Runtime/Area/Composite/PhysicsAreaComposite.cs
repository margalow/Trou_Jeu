using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Combines several pieces of geometry into one set of physics shapes, so overlapping pieces become a single merged outline instead of separate shapes that catch on each other's edges.
    /// Use it to build one solid shape out of parts, to cut holes in a shape with an overlapping piece, or to merge the shapes of several GameObjects into one.
    /// </summary>
    /// <remarks>
    /// Each layer is either one piece of geometry held here, or every area on a referenced <see cref="PhysicsPose"/> taken together. A referenced pose must have <see cref="PhysicsPose.compositeMode"/> turned on, which stops it building a body of its own so its shapes are free to be merged into this one.
    /// The merged result comes out as filled polygons or as one-sided segments, chosen by the output setting. The third choice, Compound, does no merging at all: each layer is passed through as its own shape, keeping a circle a circle and a capsule a capsule, which is what you want when the pieces do not overlap and you only wanted them gathered onto one body.
    /// The shapes attach to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// Destroying this composite, or its GameObject, doesn't release the poses its Pose layers claimed.
    /// Each of those poses then has no body, and its areas build no shapes, until you disable and enable the pose again.
    /// To release a pose and give it its body back, call <see cref="RemoveLayer"/> for its layer before you destroy the composite.
    /// The composite doesn't release its poses when it's destroyed, so that unloading a scene doesn't build bodies for poses that are about to be destroyed as well.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Composite", 36)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaComposite.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaComposite : PhysicsArea
    {
        /// <summary>
        /// How a layer supplies its geometry to the composite.
        /// </summary>
        /// <remarks>
        /// See <see cref="CompositeLayer"/>.
        /// </remarks>
        public enum LayerKind
        {
            /// <summary>
            /// A single shape geometry (circle, capsule, or polygon), held inline or referenced from a geometry asset.
            /// </summary>
            Geometry,

            /// <summary>
            /// Every area on a referenced pose, taken as one unit.
            /// The referenced pose must be in composite mode; a pose not in that mode makes the layer invalid.
            /// </summary>
            /// <remarks>
            /// See <see cref="PhysicsPose"/> and <see cref="PhysicsPose.compositeMode"/>.
            /// </remarks>
            Pose
        }

        /// <summary>
        /// Tuning for this composite's composed output.
        /// </summary>
        [Serializable]
        public struct CompositeSettings
        {
            /// <summary>
            /// How a composed result is realized as shapes.
            /// </summary>
            public enum OutputType
            {
                /// <summary>
                /// Each layer's own native shape, passed through with only its transform applied: no boolean composite step, no decomposition.
                /// A Circle layer stays a circle, a Capsule stays a capsule; the Composite section (operation, order, etc.) is not used.
                /// </summary>
                Compound,

                /// <summary>
                /// Filled convex polygons.
                /// </summary>
                Polygons,

                /// <summary>
                /// Hollow, one-sided chain segments, one closed run per contour in the composed result.
                /// </summary>
                Segments
            }

            [SerializeField] internal OutputType m_Output;

            [SerializeField]
            [Range(3, PhysicsConstants.MaxPolygonVertices)]
            [Tooltip("The maximum number of vertices in each convex polygon produced when decomposing the outline.")]
            internal int m_MaxPolygonVertices;

            [SerializeField]
            [Tooltip("Whether Delaunay tessellation is used when decomposing the outline into convex polygons; it is generally higher quality.")]
            internal bool m_UseDelaunay;

            /// <summary>
            /// The default settings: pass-through Compound output, Delaunay tessellation on, and the maximum polygon vertices.
            /// </summary>
            public static CompositeSettings defaultSettings => new()
            {
                m_Output = OutputType.Compound,
                m_UseDelaunay = true,
                m_MaxPolygonVertices = PhysicsConstants.MaxPolygonVertices
            };

            /// <summary>
            /// Whether the composed result becomes filled polygons or hollow chain segments.
            /// Changing this needs a call to ApplyGeometry to take effect.
            /// </summary>
            /// <remarks>
            /// See <see cref="PhysicsArea.ApplyGeometry"/>.
            /// </remarks>
            public OutputType output { get => m_Output; set => m_Output = value; }

            /// <summary>
            /// Whether Delaunay tessellation is used when decomposing into convex polygons; it is generally higher quality.
            /// Changing this needs a call to ApplyGeometry to take effect.
            /// </summary>
            /// <remarks>
            /// Applies to Polygons output only.
            /// Compound performs no decomposition, and Segments compacts the composed paths into chain segments without tessellating, so neither reads this.
            /// See <see cref="OutputType"/> and <see cref="PhysicsArea.ApplyGeometry"/>.
            /// </remarks>
            public bool useDelaunay { get => m_UseDelaunay; set => m_UseDelaunay = value; }

            /// <summary>
            /// The most vertices any one convex polygon can have when the composed result is decomposed into polygons.
            /// Changing this needs a call to ApplyGeometry to take effect.
            /// </summary>
            /// <remarks>
            /// Accepted values range from 3 to <see cref="PhysicsConstants.MaxPolygonVertices"/>.
            /// A value outside that range is clamped to the nearest end of it.
            /// A lower value decomposes the result into more, smaller polygons.
            /// Applies to Polygons output only, for the same reason as <see cref="useDelaunay"/>.
            /// See <see cref="PhysicsArea.ApplyGeometry"/>.
            /// </remarks>
            public int maxPolygonVertices { get => m_MaxPolygonVertices; set => m_MaxPolygonVertices = Mathf.Clamp(value, 3, PhysicsConstants.MaxPolygonVertices); }

            // Apply the composite-tuning settings to a live composer before composing.
            // The output type is consumed by the compose helper (it selects CreatePolygonGeometry vs CreateChainGeometry), not set on the composer itself.
            // The maximum polygon vertices is clamped again here because settings created with new, or loaded from data, never pass through the setter.
            internal readonly void Apply(PhysicsComposer composer)
            {
                composer.useDelaunay = m_UseDelaunay;
                composer.maxPolygonVertices = Mathf.Clamp(m_MaxPolygonVertices, 3, PhysicsConstants.MaxPolygonVertices);
            }
        }

        /// <summary>
        /// <para>
        /// An ordered list of layers that a composer combines into geometry.
        /// Each layer carries its own placement transform and composite arguments (operation, order, curve stride, winding).
        /// </para>
        /// <para>
        /// This is unbounded managed authoring data, loaded once rather than per frame; the per-build composer work stays native and transient.
        /// </para>
        /// </summary>
        /// <remarks>
        /// See <see cref="CompositeLayer"/>.
        /// </remarks>
        [Serializable]
        public sealed class CompositeGeometry
        {
            // Single source of truth for the serialized field name; used by the editor to build property paths.
            internal const string LayersFieldName = nameof(m_Layers);

            /// <summary>
            /// Create an empty composite.
            /// </summary>
            public CompositeGeometry() => m_Layers = new List<CompositeLayer>();

            /// <summary>
            /// Create a composite from a sequence of layers.
            /// </summary>
            /// <param name="layers">The layers to copy into the composite, in order.</param>
            /// <exception cref="ArgumentException">Thrown when a layer is a Pose layer, or when a layer's geometry is a shape a composite cannot build.</exception>
            public CompositeGeometry(IEnumerable<CompositeLayer> layers)
            {
                m_Layers = new List<CompositeLayer>(layers);

                // The same rules every other entry point applies; deserialization writes the list field directly, so stored data never runs this.
                foreach (var layer in m_Layers)
                {
                    RequireGeometryLayer(layer);
                    RequireComposableGeometry(layer);
                }
            }

            /// <summary>
            /// A default composite: no layers, contributing nothing until the user adds one.
            /// Returns a NEW instance on every access.
            /// </summary>
            public static CompositeGeometry defaultGeometry => new();

            /// <summary>
            /// The number of layers in the composite.
            /// </summary>
            public int layerCount => m_Layers.Count;

            /// <summary>
            /// Get or set the layer at the given index.
            /// </summary>
            /// <remarks>
            /// Setting a layer cannot change its type or its pose; go through <see cref="PhysicsAreaComposite.SetLayer"/>, which enforces that.
            /// </remarks>
            /// <param name="index">The zero-based layer index.</param>
            /// <exception cref="ArgumentException">Thrown when the value is a Pose layer and the stored layer is not, or names a different pose, or when its geometry is a shape a composite cannot build.</exception>
            public CompositeLayer this[int index]
            {
                get => m_Layers[index];
                set
                {
                    RequireSamePose(m_Layers[index], value);
                    RequireComposableGeometry(value);
                    m_Layers[index] = value;
                }
            }

            /// <summary>
            /// Whether the composite has at least one layer that can contribute geometry.
            /// </summary>
            public bool isValid
            {
                get
                {
                    foreach (var t in m_Layers)
                    {
                        if (t.isValid)
                            return true;
                    }

                    return false;
                }
            }

            /// <summary>
            /// Append a layer to the composite.
            /// </summary>
            /// <remarks>
            /// Only a Geometry layer can be added this way; a Pose layer has to be created by <see cref="PhysicsAreaComposite.AddPoseLayer"/>, which also claims the pose.
            /// </remarks>
            /// <param name="layer">The layer to append.</param>
            /// <exception cref="ArgumentException">Thrown when the layer is a Pose layer, or when its geometry is a shape a composite cannot build.</exception>
            public void Add(CompositeLayer layer)
            {
                RequireGeometryLayer(layer);
                RequireComposableGeometry(layer);
                m_Layers.Add(layer);
            }

            /// <summary>
            /// Insert a layer at the given index.
            /// </summary>
            /// <remarks>
            /// Only a Geometry layer can be inserted this way; a Pose layer has to be created by <see cref="PhysicsAreaComposite.AddPoseLayer"/>, which also claims the pose.
            /// </remarks>
            /// <param name="index">The zero-based index to insert at.</param>
            /// <param name="layer">The layer to insert.</param>
            /// <exception cref="ArgumentException">Thrown when the layer is a Pose layer, or when its geometry is a shape a composite cannot build.</exception>
            public void Insert(int index, CompositeLayer layer)
            {
                RequireGeometryLayer(layer);
                RequireComposableGeometry(layer);
                m_Layers.Insert(index, layer);
            }

            /// <summary>
            /// Remove the layer at the given index.
            /// </summary>
            /// <remarks>
            /// You can't remove a Pose layer that holds a pose this way.
            /// Call <see cref="PhysicsAreaComposite.RemoveLayer"/> instead, which also releases the pose.
            /// </remarks>
            /// <param name="index">The zero-based index of the layer to remove.</param>
            /// <exception cref="ArgumentException">Thrown when the layer at <paramref name="index"/> is a Pose layer that holds a pose.</exception>
            public void RemoveAt(int index)
            {
                if (HoldsPose(m_Layers[index]))
                    throw new ArgumentException(
                        $"A Pose layer must be removed by {nameof(PhysicsAreaComposite)}.{nameof(PhysicsAreaComposite.RemoveLayer)}, which releases the pose.", nameof(index));

                m_Layers.RemoveAt(index);
            }

            /// <summary>
            /// Remove every layer.
            /// </summary>
            /// <remarks>
            /// This method removes nothing when any layer is a Pose layer that holds a pose.
            /// Remove those layers first with <see cref="PhysicsAreaComposite.RemoveLayer"/>, which also releases each pose.
            /// </remarks>
            /// <exception cref="InvalidOperationException">Thrown when any layer is a Pose layer that holds a pose.</exception>
            public void Clear()
            {
                foreach (var layer in m_Layers)
                {
                    if (HoldsPose(layer))
                        throw new InvalidOperationException(
                            $"A Pose layer must be removed by {nameof(PhysicsAreaComposite)}.{nameof(PhysicsAreaComposite.RemoveLayer)}, which releases the pose, before the layers are cleared.");
                }

                m_Layers.Clear();
            }

            // Add every layer to the composer in list order; each layer applies its own transform and composite arguments.
            // The list index IS the composite order (lower composes first), passed to each layer.
            // A layer's stored Order is ignored, so reordering the list is the only thing that reorders the composite.
            // A referenced pose is owned by one Pose layer (the single-owner rule), so a later layer repeating a pose an earlier enabled layer already took is skipped.
            // The composing composite is passed through because a Pose layer's attached areas are recorded on it, not in the layer (see m_AttachedAreas).
            // compositeRelative is the matrix the composed output is placed with, which a layer's placement rotation has to turn after (see PhysicsCompoundTransform.TryGetPlacementAfterScale).
            internal void AddLayers(PhysicsComposer composer, PhysicsAreaComposite composite, Matrix4x4 compositeRelative)
            {
                for (var i = 0; i < m_Layers.Count; i++)
                {
                    if (PoseConsumedEarlier(i))
                        continue;

                    m_Layers[i].AddToComposer(composer, i, composite, compositeRelative);
                }
            }

            // Whether an earlier enabled Pose layer already consumed the pose the layer at 'index' references.
            // Enforces the single-owner rule at build time: a pose contributes through at most one Pose layer, the first in list order.
            // Returns false for a Geometry layer, or a Pose layer with no pose assigned, since neither participates in this dedup.
            internal bool PoseConsumedEarlier(int index)
            {
                var layer = m_Layers[index];
                if (layer.m_LayerKind != LayerKind.Pose || layer.m_Pose == null)
                    return false;

                for (var j = 0; j < index; j++)
                {
                    var earlier = m_Layers[j];
                    if (earlier.enabled && earlier.m_LayerKind == LayerKind.Pose && earlier.m_Pose == layer.m_Pose)
                        return true;
                }

                return false;
            }

            // Append a layer the composite has already prepared, bypassing the Geometry-only rule the public Add enforces.
            internal void AddPoseLayer(CompositeLayer layer) => m_Layers.Add(layer);

            // Write a layer the package itself prepared, bypassing every rule the public indexer enforces.
            // Two callers need that: the composite changing a Pose layer's own pose, and the scene tool writing back a layer it read from this list.
            // The tool must never throw at the user mid-drag, and it can only ever narrow what was already stored, so validating its write would reject data this list is already holding.
            internal void WriteLayer(int index, CompositeLayer layer) => m_Layers[index] = layer;

            // Append a Geometry layer the composite has already prepared; the same as Add, named to pair with AddPoseLayer at the call sites.
            internal void AddGeometryLayer(CompositeLayer layer) => m_Layers.Add(layer);

            // Remove a layer of any kind, bypassing the Pose layer rule the public RemoveAt enforces, because the composite releases the pose itself.
            internal void RemoveLayer(int index) => m_Layers.RemoveAt(index);

            // Whether a layer is a Pose layer holding a pose, which only the composite can release.
            // A Pose layer with no pose (the inspector's blank layer, or one whose pose was destroyed) claims nothing, so removing it directly is safe.
            private static bool HoldsPose(CompositeLayer layer) => layer.m_LayerKind == LayerKind.Pose && layer.m_Pose != null;

            // Reject a Pose layer arriving through a public mutator, since claiming a pose can only happen on the composite.
            private static void RequireGeometryLayer(CompositeLayer layer)
            {
                if (layer.layerKind == LayerKind.Pose)
                    throw new ArgumentException(
                        $"A Pose layer must be created by {nameof(PhysicsAreaComposite)}.{nameof(AddPoseLayer)}, which claims the pose.", nameof(layer));
            }

            // Reject a Geometry layer whose shape kind a composite cannot build, at the moment the layer enters the composite.
            // The inline shape is checked by its proxy type; an asset by its own kind, which is fixed per asset type (only its value varies).
            // Enforced here rather than accepted and quietly dropped at build, so the mistake surfaces where it was made.
            // A layer whose stored asset value has since become invalid is a different case, reported through the layer's isValid.
            private static void RequireComposableGeometry(CompositeLayer layer)
            {
                if (layer.layerKind != LayerKind.Geometry)
                    return;

                if (ReferenceEquals(layer.m_GeometryAsset, null))
                {
                    if (!CompositeLayer.IsComposableShapeType(layer.m_Geometry.shapeType))
                        throw new ArgumentException($"A {layer.m_Geometry.shapeType} shape cannot be composed; a composite builds filled shapes only.", nameof(layer));

                    return;
                }

                if (layer.m_GeometryAsset != null && !layer.m_GeometryAsset.isComposable)
                    throw new ArgumentException($"A {layer.m_GeometryAsset.GetType().Name} cannot be composed; a composite builds filled shapes only.", nameof(layer));
            }

            // Reject a write that would change which pose a layer references, or turn a Geometry layer into a Pose layer.
            private static void RequireSamePose(CompositeLayer existing, CompositeLayer replacement)
            {
                if (replacement.layerKind == existing.layerKind && replacement.pose == existing.pose)
                    return;

                throw new ArgumentException(
                    $"Cannot change a layer's {nameof(CompositeLayer.layerKind)} or {nameof(CompositeLayer.pose)}; remove the layer and add the one you want.", nameof(replacement));
            }

            #region Internal

            [SerializeField] private List<CompositeLayer> m_Layers;

            #endregion
        }

        /// <summary>
        /// One layer of a composite: a piece of geometry plus the composite arguments that place and combine it.
        /// A Geometry layer holds an inline shape proxy, or a shared geometry asset.
        /// The asset wins when assigned.
        /// A Pose layer references a pose directly and pulls in every area on it as one unit.
        /// </summary>
        /// <remarks>
        /// See <see cref="CompositeGeometry"/>, <see cref="PhysicsShape.ShapeProxy"/>, <see cref="PhysicsGeometryBase"/>, and <see cref="PhysicsPose"/>.
        /// </remarks>
        [Serializable]
        public struct CompositeLayer
        {
            /// <summary>
            /// A sane default layer: a single default-circle geometry placed at the identity, merged (OR), enabled.
            /// </summary>
            public static CompositeLayer defaultLayer => new()
            {
                m_LayerKind = LayerKind.Geometry,
                m_Geometry = new PhysicsShape.ShapeProxy(CircleGeometry.defaultGeometry),
                m_GeometryAsset = null,
                m_PoseOffset = Matrix4x4.identity,
                m_PoseRefWorld = Matrix4x4.identity,
                m_Transformation = PhysicsCompoundTransform.defaultValue,
                m_Composite = LayerSettings.defaultSettings,
                m_Disabled = false
            };

            /// <summary>
            /// Whether this layer supplies geometry inline (Geometry) or as another pose's areas (Pose).
            /// </summary>
            public LayerKind layerKind { get => m_LayerKind; set => m_LayerKind = value; }

            /// <summary>
            /// The inline shape used when no geometry asset is assigned.
            /// A composite builds filled shapes, so it accepts a circle, a capsule or a polygon here.
            /// </summary>
            /// <remarks>
            /// See <see cref="geometryAsset"/>.
            /// </remarks>
            public PhysicsShape.ShapeProxy geometry { get => m_Geometry; set => m_Geometry = value; }

            /// <summary>
            /// An optional shared geometry asset; when assigned it supplies the layer proxy instead of the inline geometry.
            /// </summary>
            /// <remarks>
            /// See <see cref="geometry"/>.
            /// </remarks>
            public PhysicsGeometryBase geometryAsset { get => m_GeometryAsset; set => m_GeometryAsset = value; }

            /// <summary>
            /// The pose referenced when the layer type is Pose.
            /// Every area on this pose contributes as one unit.
            /// </summary>
            /// <remarks>
            /// Read-only: claiming a pose puts it into Composite Mode and attaches its areas, so it can only be set by creating the layer through <see cref="AddPoseLayer"/>.
            /// To point a layer at a different pose, remove it and add a new one.
            /// See <see cref="layerKind"/> and <see cref="PhysicsPose.compositeMode"/>.
            /// </remarks>
            public PhysicsPose pose => m_Pose;

            /// <summary>
            /// The compound placement of this layer's geometry within the composite: a position and rotation offset, a uniform scale, and whether that scale also scales the radius.
            /// For a Geometry layer it is the full placement; for a Pose layer only its offset is used as a nudge on top of the stored offset to the referenced pose (scale and radius do not apply).
            /// </summary>
            public PhysicsCompoundTransform transformation { readonly get => m_Transformation; set => m_Transformation = value; }

            /// <summary>
            /// The uniform local scale applied to this layer's own geometry; cannot be negative.
            /// A convenience accessor for the scale on the layer's transformation.
            /// Meaningless when the layer type is Pose, since a Pose layer's areas have no scale of their own to apply.
            /// A value of 1 is a no-op: the geometry is used exactly as authored. A value at or near 0 typically collapses the
            /// geometry below a validly constructible shape, which isValid already reports.
            /// </summary>
            /// <remarks>
            /// See <see cref="PhysicsCompoundTransform.scale"/>, <see cref="transformation"/>, <see cref="layerKind"/>, and <see cref="isValid"/>.
            /// </remarks>
            public float scale { readonly get => m_Transformation.scale; set => m_Transformation.scale = value; }

            /// <summary>
            /// Whether this layer's scale also scales the geometry's radius (a circle's radius, a capsule's radius, a rounded polygon's corner rounding).
            /// A convenience accessor for the scale-radius flag on the layer's transformation.
            /// When true a uniform scale grows the shape and its rounding together; when false the rounding keeps its authored size while the rest of the shape scales.
            /// Meaningless for a shape with no radius (a plain polygon), and meaningless when the layer type is Pose.
            /// </summary>
            /// <remarks>
            /// See <see cref="scale"/>, <see cref="PhysicsCompoundTransform.scaleRadius"/>, <see cref="transformation"/>, and <see cref="layerKind"/>.
            /// </remarks>
            public bool scaleRadius { readonly get => m_Transformation.scaleRadius; set => m_Transformation.scaleRadius = value; }

            /// <summary>
            /// The per-layer composite arguments (operation, order, curve stride, reverse winding).
            /// </summary>
            public LayerSettings composite { get => m_Composite; set => m_Composite = value; }

            /// <summary>
            /// Whether this layer participates in the composite; a disabled layer is skipped entirely (default true).
            /// </summary>
            public bool enabled { get => !m_Disabled; set => m_Disabled = !value; }

            // The active shape proxy for a Geometry layer: the asset's proxy when assigned, else the inline proxy.
            // Same resolve pattern as PhysicsAreaContour: unassigned falls back to the inline data; assigned-but-missing (the asset
            // was deleted) returns false so the layer reads as invalid rather than silently reverting to the inline proxy.
            internal readonly bool TryResolveGeometryProxy(out PhysicsShape.ShapeProxy proxy)
            {
                if (ReferenceEquals(m_GeometryAsset, null))
                {
                    proxy = m_Geometry;
                    return true;
                }

                proxy = default;
                return m_GeometryAsset != null && m_GeometryAsset.TryGetShapeProxy(out proxy);
            }

            /// <summary>
            /// Whether this layer can contribute geometry to a composite, independent of whether it is enabled.
            /// </summary>
            /// <remarks>
            /// See <see cref="enabled"/>.
            /// </remarks>
            public bool isValid => m_LayerKind switch
            {
                LayerKind.Geometry => TryResolveGeometryProxy(out var proxy) && proxy.isValid && IsComposableShapeType(proxy.shapeType) && TryScaleProxy(proxy, scale, scaleRadius, out _),
                LayerKind.Pose => m_Pose != null && m_Pose.compositeMode,
                _ => false
            };

            // The shape kinds a composite can take from a Geometry layer: the filled ones.
            // An open shape (a segment or a chain segment) is a valid shape in its own right, and valid on a segment area, but a composite has nothing to do with it.
            // Compound output emits only these three, and the boolean composer ignores anything not filled, so both output modes agree.
            // Checked as part of layer validity so an open shape shows up as an invalid layer rather than being accepted and then quietly dropped.
            internal static bool IsComposableShapeType(PhysicsShape.ShapeType shapeType) =>
                shapeType is PhysicsShape.ShapeType.Circle or PhysicsShape.ShapeType.Capsule or PhysicsShape.ShapeType.Polygon;

            // Add this layer to a composer as one layer, using its own transform and composite arguments.
            // The composite order is the caller-supplied list index, not the layer's stored Order (which is unused for a composite).
            // A Geometry layer prefers its asset proxy over the inline proxy; the composer ignores a non-filled proxy (segment / chain segment).
            // A Pose layer places its referenced pose's areas by the stored offset (see m_PoseOffset), rebased when that pose moves, then nudged by this layer's own transform.
            // Those areas are read off the composing composite, which records them per pose (see PhysicsAreaComposite.m_AttachedAreas).
            // Invalid, empty, or disabled layers add nothing.
            // The composer only takes a rigid placement, which it applies inside the composed output's scale.
            // When that would skew or mirror the placement's rotation, the placement is applied to the geometry here instead and the composer is given none.
            internal readonly void AddToComposer(PhysicsComposer composer, int order, PhysicsAreaComposite physicsAreaComposite, Matrix4x4 compositeRelative)
            {
                if (m_Disabled)
                    return;

                var placedAfterScale = PhysicsCompoundTransform.TryGetPlacementAfterScale(compositeRelative, m_Transformation.m_Transform, out var placement);

                switch (m_LayerKind)
                {
                    case LayerKind.Geometry:
                    {
                        if (!TryResolveGeometryProxy(out var proxy) || !proxy.isValid || !TryScaleProxy(proxy, scale, scaleRadius, out var scaledProxy))
                            break;

                        // The placement turns the geometry without resizing it, so the radius is left as it is.
                        if (!placedAfterScale)
                            composer.AddLayer(scaledProxy, m_Transformation.m_Transform, m_Composite.operation, order, m_Composite.curveStride, m_Composite.reverseWinding);
                        else if (TryTransformProxy(scaledProxy, placement, scaleRadius: false, out var placedProxy))
                            composer.AddLayer(placedProxy, PhysicsTransform.identity, m_Composite.operation, order, m_Composite.curveStride, m_Composite.reverseWinding);

                        break;
                    }

                    case LayerKind.Pose:
                    {
                        // Only a pose actually in Composite Mode can contribute (see isValid); a pose that has since exited the mode contributes nothing.
                        // A disabled pose (its component off, or its GameObject inactive) ignores all its areas, the same as disabling each area individually.
                        if (m_Pose == null || !m_Pose.compositeMode || !m_Pose.isActiveAndEnabled)
                            break;

                        // Every area attached to the pose contributes as one unit, placed by the stored offset and sharing this layer's composite arguments.
                        // The areas announced themselves as they enabled, so an area anywhere in the scene that resolves to this pose is included, not only one under it.
                        // A nested PhysicsAreaComposite is skipped (canContributeToComposer is false for it), keeping the reference graph one level deep.
                        var attached = physicsAreaComposite.m_AttachedAreas;
                        if (attached == null || physicsAreaComposite.resolvedPose == null)
                            break;

                        // The areas are built on the composite's body, so they are measured on the composite's world plane, never the claimed pose's.
                        var world = physicsAreaComposite.resolvedPose.resolvedWorld;

                        for (var a = 0; a < attached.Count; a++)
                        {
                            var poseArea = attached[a];

                            // The list is shared by every Pose layer, so only the areas resolving to this layer's pose belong to it.
                            // A disabled area or one on an inactive GameObject contributes nothing, matching how it would behave outside a composite.
                            // An area detaches on disable, so this mostly catches a destroyed area whose detach never ran.
                            if (poseArea == null || poseArea.resolvedPose != m_Pose || !poseArea.isActiveAndEnabled || !poseArea.canContributeToComposer)
                                continue;

                            // Fold in the area's own transform relative to the referenced pose, so an area on a child of the pose is placed by its child transform.
                            // The stored offset only maps the referenced pose into the composite; without this the child's own position, rotation and scale are lost.
                            if (!TryGetRelativeMatrix(m_Pose.transform, poseArea.transform, world, out var areaToPose))
                                continue;

                            if (placedAfterScale)
                                poseArea.AddToComposer(composer, placement * m_PoseOffset * areaToPose, PhysicsTransform.identity, m_Composite, order, compositeRelative);
                            else
                                poseArea.AddToComposer(composer, m_PoseOffset * areaToPose, m_Transformation.m_Transform, m_Composite, order, compositeRelative * ToMatrix(m_Transformation.m_Transform));
                        }

                        break;
                    }

                    default:
                        throw new NotImplementedException($"No composer contribution is implemented for {nameof(LayerKind)}.{m_LayerKind}.");
                }
            }

            #region Internal

            [SerializeField]
            internal LayerKind m_LayerKind;

            [SerializeField] internal PhysicsShape.ShapeProxy m_Geometry;

            [SerializeField] internal PhysicsGeometryBase m_GeometryAsset;

            [SerializeField] internal PhysicsPose m_Pose;

            // A Pose layer's frozen placement: the referenced pose expressed in the composite's own space, scale included, when it was last measured.
            // The composite's placement on its body then applies on top, so the referenced areas follow the composite's position, rotation and scale.
            // Kept frozen while the composite moves; re-measured only when the referenced pose itself moves (see RebaseMovedPoseLayers).
            [SerializeField] internal Matrix4x4 m_PoseOffset;

            // The referenced pose's world matrix captured at the last rebase, used only to detect that pose moving.
            // A composite move leaves this untouched (the referenced pose did not move), so the offset stays frozen and the areas follow the composite.
            // All zeros means not yet measured, set when a pose is assigned to the layer; no Transform has that world matrix, so the next build always measures it.
            [SerializeField] internal Matrix4x4 m_PoseRefWorld;

            // The layer's placement, uniform scale, and radius-scaling toggle, bundled as one value.
            // A zero-initialized layer (default(CompositeLayer), a raw object initializer, a fresh array element) has a scale of 0, which collapses its geometry and reads as invalid.
            // defaultLayer and SeedLayer both set this to the no-op default so an authored layer starts usable.
            [SerializeField] internal PhysicsCompoundTransform m_Transformation;

            [SerializeField] internal LayerSettings m_Composite;

            // Stored inverted so a zero-initialized layer (default(CompositeLayer), a raw object initializer, a fresh array element) is enabled by default.
            // Same reason LayerKind.Geometry is enum index 0: the safe default must be the zero value, not something only the defaultLayer factory sets.
            [SerializeField] internal bool m_Disabled;

            #endregion
        }

        /// <summary>
        /// The composite geometry used when no geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// This is a reference type; mutating the returned object edits the local composite in place.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// Read <see cref="activeGeometry"/> for the geometry currently in use.
        /// </remarks>
        public CompositeGeometry geometry
        {
            get => m_Geometry;
            set => m_Geometry = value;
        }

        /// <summary>
        /// An optional shared composite geometry asset that overrides the local geometry.
        /// </summary>
        /// <remarks>
        /// See <see cref="geometry"/>. When assigned, this asset provides the geometry; when empty, the local geometry is used.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PhysicsCompositeGeometry geometryAsset
        {
            get => m_GeometryAsset;
            set
            {
                m_GeometryAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The composite geometry currently in use.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="geometryAsset"/> value when an asset is assigned, otherwise the local <see cref="geometry"/>.
        /// This is a reference type; mutating the returned object edits the active source in place, which may be shared data if an asset is assigned.
        /// It reflects the authored settings, not the live state of the shapes.
        /// </remarks>
        public CompositeGeometry activeGeometry => PhysicsCompositeGeometry.Resolve(m_GeometryAsset, m_Geometry);

        /// <summary>
        /// The composer tuning for the output (filled polygons or chain segments, Delaunay tessellation, maximum polygon vertices).
        /// Changing this needs a call to ApplyGeometry to take effect.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public CompositeSettings settings { get => m_Settings; set => m_Settings = value; }

        /// <summary>
        /// Add a layer that composes every area attached to the given pose, and put that pose into Composite Mode.
        /// </summary>
        /// <param name="physicsPose">The pose whose areas this layer composes. It must not already be claimed by a composite, or have a composite on it.</param>
        /// <returns>The index of the layer that was added, for use with <see cref="GetLayer"/> and <see cref="SetLayer"/>.</returns>
        /// <remarks>
        /// This is the only way to create a Pose layer, because claiming a pose has to happen here: the pose's areas are attached, the pose is pointed back at this composite, and its body is torn down.
        /// Call <see cref="RemoveLayer"/> to release the pose again. To point a layer at a different pose, remove it and add a new one.
        /// See <see cref="PhysicsPose.compositeMode"/> and <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="physicsPose"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="physicsPose"/> is this composite's own pose, has another composite on it, or is already claimed by a composite.</exception>
        public int AddPoseLayer(PhysicsPose physicsPose)
        {
            if (physicsPose == null)
                throw new ArgumentNullException(nameof(physicsPose));

            // A composite composing its own pose would consume the shapes it is producing.
            if (physicsPose == resolvedPose)
                throw new ArgumentException($"Cannot add a Pose layer for this {nameof(PhysicsAreaComposite)}'s own pose.", nameof(physicsPose));

            // A composite cannot include another composite, which would lose its body and build nothing.
            if (HasComposite(physicsPose))
                throw new ArgumentException($"Cannot add a Pose layer for '{physicsPose.name}', because it has another {nameof(PhysicsAreaComposite)} on it.", nameof(physicsPose));

            // The single-owner rule: one composite, one layer, per pose.
            if (physicsPose.composite != null)
                throw new ArgumentException(
                    $"'{physicsPose.name}' is already claimed by the {nameof(PhysicsAreaComposite)} on '{physicsPose.composite.name}'; remove that layer first.", nameof(physicsPose));

            var layer = CompositeLayer.defaultLayer;
            layer.m_LayerKind = LayerKind.Pose;
            layer.m_Pose = physicsPose;

            // Not yet measured, so the next build measures the pose wherever it stands, the world origin included.
            layer.m_PoseRefWorld = Matrix4x4.zero;

            // Record the areas that are already enabled before the claim tears the pose's body down (its areas list reads that body); the rest announce themselves as they enable.
            foreach (var area in physicsPose.areas)
                RecordAttachedArea(area);

            m_Geometry.AddPoseLayer(layer);

            // Claiming rebuilds the pose, which destroys its body: from here its areas exist only as this layer's contribution.
            physicsPose.SetComposite(this);

            ApplyGeometry();
            return m_Geometry.layerCount - 1;
        }

        /// <summary>
        /// Add a layer that composes geometry authored on the layer itself.
        /// </summary>
        /// <returns>The index of the layer that was added, which holds the default geometry.</returns>
        /// <remarks>
        /// Read the layer back with <see cref="GetLayer"/>, set what you need, then write it with <see cref="SetLayer"/>.
        /// See <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public int AddGeometryLayer()
        {
            m_Geometry.AddGeometryLayer(CompositeLayer.defaultLayer);

            ApplyGeometry();
            return m_Geometry.layerCount - 1;
        }

        /// <summary>
        /// Remove the layer at the given index, releasing its pose when it is a Pose layer.
        /// </summary>
        /// <param name="index">The index of the layer to remove.</param>
        /// <remarks>
        /// Releasing a pose detaches its areas and lets it create its own body again.
        /// See <see cref="AddPoseLayer"/>.
        /// </remarks>
        public void RemoveLayer(int index)
        {
            var layer = m_Geometry[index];
            m_Geometry.RemoveLayer(index);

            // Released last, so the pose rebuilds its body once the layer that consumed it is already gone.
            if (layer.m_LayerKind == LayerKind.Pose && layer.m_Pose != null)
            {
                ScrubAttachedAreas(layer.m_Pose);
                layer.m_Pose.SetComposite(null);
            }

            ApplyGeometry();
        }

        /// <summary>
        /// Read the layer at the given index.
        /// </summary>
        /// <param name="index">The index of the layer to read.</param>
        /// <returns>A copy of the layer.</returns>
        /// <remarks>
        /// A layer is a value, so edit the copy and write it back with <see cref="SetLayer"/>.
        /// </remarks>
        public CompositeLayer GetLayer(int index) => m_Geometry[index];

        /// <summary>
        /// Write the layer at the given index.
        /// </summary>
        /// <param name="index">The index of the layer to write.</param>
        /// <param name="layer">The layer value to store, normally one read by <see cref="GetLayer"/> and edited.</param>
        /// <remarks>
        /// Everything on a layer can be changed this way except its pose, which is fixed when the layer is created.
        /// See <see cref="GetLayer"/> and <see cref="AddPoseLayer"/>.
        /// </remarks>
        /// <exception cref="ArgumentException">Thrown when <paramref name="layer"/> changes the layer's kind or its pose.</exception>
        public void SetLayer(int index, CompositeLayer layer)
        {
            var existing = m_Geometry[index];

            if (layer.m_LayerKind != existing.m_LayerKind)
                throw new ArgumentException($"Cannot change a layer's {nameof(CompositeLayer.layerKind)}; remove the layer and add the kind you want.", nameof(layer));

            if (layer.m_Pose != existing.m_Pose)
                throw new ArgumentException($"Cannot change a layer's {nameof(CompositeLayer.pose)}; remove the layer and add a new one for the pose you want.", nameof(layer));

            m_Geometry[index] = layer;
            ApplyGeometry();
        }

        // Claim a pose into the Pose layer already at 'index', for the inspector's two-step flow: add a blank layer, then drop a pose into it.
        // Script goes through AddPoseLayer instead, which creates the layer and claims the pose together.
        // The claim itself is identical either way, so the composite stays the only thing that can put a pose into Composite Mode.
        internal void ClaimPose(int index, PhysicsPose physicsPose)
        {
            var layer = m_Geometry[index];
            if (layer.m_LayerKind != LayerKind.Pose || layer.m_Pose == physicsPose)
                return;

            // A composite cannot include itself or another composite, so a pose with a composite on it is never claimed.
            if (physicsPose != null && HasComposite(physicsPose))
                return;

            ReleasePose(index);

            layer = m_Geometry[index];
            layer.m_Pose = physicsPose;

            // Not yet measured, so the next build measures the new pose even where it stands exactly where the previous pose was last measured.
            layer.m_PoseRefWorld = Matrix4x4.zero;

            if (physicsPose != null)
            {
                // Recorded before the claim tears the pose's body down (its areas list reads that body); areas enabling later announce themselves.
                foreach (var area in physicsPose.areas)
                    RecordAttachedArea(area);
            }

            m_Geometry.WriteLayer(index, layer);

            if (physicsPose != null)
                physicsPose.SetComposite(this);

            ApplyGeometry();
        }

        // Whether any composite has resolved the given pose as the one it builds on.
        // Claiming that pose would take its body away, so the composite on it would build nothing.
        internal static bool HasComposite(PhysicsPose physicsPose)
        {
            foreach (var composite in FindObjectsByType<PhysicsAreaComposite>(FindObjectsInactive.Include))
            {
                if (composite.resolvedPose == physicsPose)
                    return true;
            }

            return false;
        }

        // Release whatever pose the Pose layer at 'index' currently holds, leaving the layer in place with no pose.
        // Used by the inspector when a pose is cleared or replaced, and by its layer delete.
        internal void ReleasePose(int index)
        {
            var layer = m_Geometry[index];
            if (layer.m_LayerKind != LayerKind.Pose || layer.m_Pose == null)
                return;

            var released = layer.m_Pose;

            layer.m_Pose = null;
            ScrubAttachedAreas(released);
            m_Geometry.WriteLayer(index, layer);

            // Released last, so the pose rebuilds its body once this layer no longer consumes it.
            released.SetComposite(null);

            ApplyGeometry();
        }

        // An area on a claimed pose announcing itself as it enables; remember it and recompose with it.
        // The area knows nothing about layers, so the routing lives here; only a pose actually claimed by a layer is tracked.
        internal void AttachArea(PhysicsArea area, PhysicsPose physicsPose)
        {
            if (!HasPoseLayer(physicsPose))
                return;

            RecordAttachedArea(area);

            Recompose();
        }

        // An area on a claimed pose disabling; forget it and recompose without it.
        internal void DetachArea(PhysicsArea area)
        {
            if (m_AttachedAreas == null || !m_AttachedAreas.Remove(area))
                return;

            Recompose();
        }

        // Whether an area has already been announced to this composite and is still remembered.
        internal bool HasAttachedArea(PhysicsArea area) => m_AttachedAreas != null && m_AttachedAreas.Contains(area);

        // Remember one announced area, creating the list on first use.
        // The list is shared by every Pose layer; composing partitions it by each area's own resolved pose.
        private void RecordAttachedArea(PhysicsArea area)
        {
            m_AttachedAreas ??= new List<PhysicsArea>(1);

            if (!m_AttachedAreas.Contains(area))
                m_AttachedAreas.Add(area);
        }

        // Forget every remembered area belonging to a pose this composite no longer claims, including any destroyed entry.
        private void ScrubAttachedAreas(PhysicsPose physicsPose)
        {
            if (m_AttachedAreas == null)
                return;

            for (var i = m_AttachedAreas.Count - 1; i >= 0; i--)
            {
                var area = m_AttachedAreas[i];
                if (area == null || area.resolvedPose == physicsPose)
                    m_AttachedAreas.RemoveAt(i);
            }
        }

        // An area's geometry or transform changed, so the composed result is stale.
        // Called directly by the area rather than through an event, since a claimed pose already names the one composite that cares.
        // An enabled area not yet attached, such as one that had no shapes when its pose was claimed, is attached here, since a claim only finds areas through their shapes.
        internal void AreaChanged(PhysicsArea area)
        {
            if (area.isActiveAndEnabled && !HasAttachedArea(area) && HasPoseLayer(area.resolvedPose))
                RecordAttachedArea(area);

            Recompose();
        }

        // Rebuild the composed output after one of the notifications above, unless an undo or redo is in progress.
        // During an undo the restored Transforms can't be read yet, and once it completes every physics component is rebuilt anyway (see PhysicsUndoRebuild), which recomposes this composite with the restored state.
        private void Recompose()
        {
#if UNITY_EDITOR
            if (UnityEditor.Undo.isProcessing)
                return;
#endif
            Rebuild();
        }

        // Whether any Pose layer has claimed the given pose.
        // Only the local geometry holds Pose layers; an asset cannot reference a scene pose.
        internal bool HasPoseLayer(PhysicsPose physicsPose)
        {
            for (var index = 0; index < m_Geometry.layerCount; index++)
            {
                var layer = m_Geometry[index];
                if (layer.m_LayerKind == LayerKind.Pose && layer.m_Pose == physicsPose)
                    return true;
            }

            return false;
        }

        #region Overrides

        /// <summary>
        /// The optional shared geometry asset assigned to this composite, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase geometryAssetBase => m_GeometryAsset;

        // A composite draws from its top-level asset (the base check) and, additionally, from a per-layer asset on any Geometry layer.
        // The per-layer assets are not surfaced by geometryAssetBase, so they are scanned here so deleting one still rebuilds the composite.
        internal override bool ReferencesGeometryAsset(PhysicsAssetBase asset)
        {
            if (base.ReferencesGeometryAsset(asset))
                return true;

            var geo = activeGeometry;
            if (geo == null)
                return false;

            for (var i = 0; i < geo.layerCount; i++)
            {
                var layer = geo[i];
                if (layer.layerKind != LayerKind.Geometry)
                    continue;

                if (layer.geometryAsset == asset)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Whether this area's geometry has a radius that the Transform scale can affect.
        /// </summary>
        /// <remarks>
        /// Returns true for Compound output, whose circles, capsules and rounded polygons keep their radius.
        /// Returns false for Polygons and Segments output: the composed result carries no radius, so the inspector's Scale Radius option does not apply.
        /// </remarks>
        protected internal override bool usesScaleRadius => m_Settings.output == CompositeSettings.OutputType.Compound;

        /// <summary>
        /// Whether this area always produces exactly one shape.
        /// </summary>
        /// <remarks>
        /// Returns false: a composite becomes any number of shapes, so there is no single shape handle to surface under Info.
        /// </remarks>
        protected internal override bool producesSingleShape => false;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true. The geometry is authored as layers, so the tool edits whichever layer is open in the inspector.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        /// <summary>
        /// Whether this area is eligible to be referenced by a Pose-kind <see cref="CompositeLayer"/>.
        /// </summary>
        /// <remarks>
        /// Returns false: a composite cannot itself be referenced by a Pose layer, which keeps the reference graph one level deep.
        /// </remarks>
        protected internal override bool canContributeToComposer => false;

        #endregion

        /// <summary>
        /// The number of layers fed into the composite on the last build.
        /// </summary>
        public int layerCount { get; private set; }

        /// <summary>
        /// The number of shapes the composer discarded on the last build, such as collinear or near-coincident geometry.
        /// </summary>
        /// <remarks>
        /// A non-zero value can explain thin gaps in the output.
        /// </remarks>
        public int rejectedShapeCount { get; private set; }

        // Every area announced to this composite, across all its Pose layers; composing partitions it by each area's own resolved pose.
        // Lives on the component, NOT inside the CompositeLayer struct: an inspector edit to the layer list rewrites every
        // layer struct from serialized data, which would wipe any non-serialized field stored there while the edit is unrelated.
        // Not serialized: the areas re-announce themselves on every load, so a saved copy would only be a mirror that can go stale.
        // Created on the first announcement, so a composite that never uses Pose layers never allocates it.
        private List<PhysicsArea> m_AttachedAreas;

        // The referenced poses of every Pose layer, watched for their body appearing or disappearing and for being enabled or disabled.
        // Bookkeeping only (not bulk geometry), so a managed list is acceptable.
        private readonly List<PhysicsPose> m_WatchedPoses = new();

        // The geometry assets assigned to any Geometry layer, watched for value edits.
        // Editing an assigned asset fires its Changed event but touches nothing on this composite, so without this the output would not recompose.
        // The composite's own top-level asset is watched separately by the base (see PhysicsArea.SubscribeAssets); this covers only the per-layer assets.
        private readonly List<PhysicsAssetBase> m_WatchedAssets = new();

        // Cached handler delegates, created once on first subscribe and reused for every subscribe/unsubscribe.
        // A method-group subscribe or unsubscribe allocates a fresh delegate per call; these fields make that a one-time cost per component.
        private Action<PhysicsPose> m_OnWatchedPoseBodyChangedHandler;
        private Action m_OnWatchedPoseEnabledChangedHandler;
        private Action m_OnWatchedAssetChangedHandler;

        #region Overrides

        /// <summary>
        /// Builds a composer from the resolved layers, then emits the composite result (polygons or chain segments) as this area's shapes.
        /// </summary>
        /// <remarks>
        /// Compound output bypasses the composer entirely, converting each enabled layer straight to its own shapes with no boolean composite step.
        /// </remarks>
        /// <param name="context">The body, placement and definition to build with, and the calls that create the shapes.</param>
        protected override void GenerateShapes(in PhysicsAreaShapeContext context)
        {
            layerCount = 0;
            rejectedShapeCount = 0;

            var geo = activeGeometry;

            // Stop watching every pose before the claims change, so a pose's body being created or destroyed by a claim cannot start a second build of this composite.
            UpdateWatchedAreas(null);
            UpdatePoseClaims(ReferenceEquals(geo, m_Geometry));
            UpdateWatchedAreas(geo);

            if (geo == null || !geo.isValid)
                return;

            RebaseMovedPoseLayers(context.relative);

            if (m_Settings.output == CompositeSettings.OutputType.Compound)
            {
                layerCount = EmitCompound(geo, context);
                return;
            }

            var composer = PhysicsComposer.Create();
            try
            {
                geo.AddLayers(composer, this, context.relative);
                layerCount = composer.layerCount;

                // The scale travels in the relative matrix (vertexScale stays one), applied as the post-transform on the output.
                // This is the same split the area sink uses and avoids the Custom-plane handedness pitfall.
                rejectedShapeCount = PhysicsComposerOutput.Compose(composer, m_Settings, context, Vector2.one, context.relative);
            }
            finally
            {
                composer.Destroy();
            }
        }

        #endregion

        // Compound output: each enabled layer becomes its own native shape(s), transform only, no boolean composite step.
        // A Geometry layer's proxy converts directly to one shape; a Pose layer's referenced areas build their native shapes directly onto this body, bypassing the area's own pose entirely.
        // Returns the number of layers that contributed (for the Info layerCount stat).
        // Nothing decomposes here, so rejectedShapeCount stays zero for Compound output.
        private int EmitCompound(CompositeGeometry geo, in PhysicsAreaShapeContext context)
        {
            var relative = context.relative;
            var world = context.body.world;
            var contributed = 0;

            for (var i = 0; i < geo.layerCount; i++)
            {
                var layer = geo[i];
                if (!layer.enabled)
                    continue;

                // Single-owner rule: skip a Pose layer whose pose an earlier enabled Pose layer already consumed.
                if (geo.PoseConsumedEarlier(i))
                    continue;

                // The layer's placement turns its geometry after the composite's scale, the same as the composer path (see CompositeLayer.AddToComposer).
                var combined = PhysicsCompoundTransform.TryGetPlacementAfterScale(relative, layer.transformation.transform, out var placement)
                    ? relative * placement
                    : relative * ToMatrix(layer.transformation.transform);

                switch (layer.layerKind)
                {
                    case LayerKind.Geometry:
                    {
                        if (!layer.TryResolveGeometryProxy(out var proxy) || !proxy.isValid || !TryScaleProxy(proxy, layer.scale, layer.scaleRadius, out var scaledProxy))
                            continue;

                        var physicsShape = CreateShapeFromProxy(context, scaledProxy, combined);
                        if (!physicsShape.isValid)
                            continue;

                        contributed++;
                        break;
                    }

                    case LayerKind.Pose:
                    {
                        // A disabled pose (its component off, or its GameObject inactive) ignores all its areas, the same as disabling each area individually.
                        if (layer.pose == null || !layer.pose.compositeMode || !layer.pose.isActiveAndEnabled)
                            continue;

                        // A Pose layer is placed by its stored offset, then nudged by this layer's own transform ('combined' already folds in that transform).
                        var posePlacement = combined * layer.m_PoseOffset;

                        var before = context.shapeCount;

                        // The areas announced themselves as they enabled, so an area anywhere in the scene that resolves to this pose is included, not only one under it.
                        var attached = m_AttachedAreas;
                        for (var a = 0; attached != null && a < attached.Count; a++)
                        {
                            var poseArea = attached[a];

                            // The list is shared by every Pose layer, so only the areas resolving to this layer's pose belong to it.
                            // A disabled area or one on an inactive GameObject contributes nothing, matching how it would behave outside a composite.
                            // An area detaches on disable, so this mostly catches a destroyed area whose detach never ran.
                            if (poseArea == null || poseArea.resolvedPose != layer.pose || !poseArea.isActiveAndEnabled || !poseArea.canContributeToComposer)
                                continue;

                            // Fold in the area's own transform relative to the referenced pose, so an area on a child of the pose keeps its child placement (position, rotation, scale).
                            if (!TryGetRelativeMatrix(layer.pose.transform, poseArea.transform, world, out var areaToPose))
                                continue;

                            poseArea.BuildNativeShapes(context, posePlacement * areaToPose);
                        }

                        if (context.shapeCount > before)
                            contributed++;
                        break;
                    }

                    default:
                        throw new NotImplementedException($"No layer contribution is implemented for {nameof(LayerKind)}.{layer.layerKind}.");
                }
            }

            return contributed;
        }

        // Convert an authored placement (position + rotation, no scale) into a Matrix4x4 for combining with an area's pose-relative matrix.
        // The result is authored 2D: an XY offset and a Z rotation, with no transform plane baked in, exactly like PhysicsCompoundTransform.matrix.
        // The pose-relative matrix it composes with is itself 2D and plane-stripped (see PhysicsMath.GetRelativeMatrix2D), so the transform plane is applied once, by the body, just as it is for a primitive area's compound transformation.
        // Internal (not private) so the "Make Asset" editor path can bake a Pose layer's placement the same way Compound output does, and so the scene tools can place a composite layer or a single contour the same way.
        internal static Matrix4x4 ToMatrix(PhysicsTransform transform) => Matrix4x4.TRS(
            new Vector3(transform.position.x, transform.position.y, 0f),
            Quaternion.Euler(0f, 0f, transform.rotation.degrees),
            Vector3.one);

        // The matrix that places a layer's or a single contour's placement inside the given outer matrix, the same way the runtime build does.
        // Its rotation turns after the outer matrix's in-plane scale (see PhysicsCompoundTransform.TryGetPlacementAfterScale); otherwise it is ToMatrix.
        // Used by the scene tools, so a handle sits on the geometry it edits.
        internal static Matrix4x4 PlacementMatrix(Matrix4x4 outer, PhysicsTransform placement)
            => PhysicsCompoundTransform.TryGetPlacementAfterScale(outer, placement, out var matrix) ? matrix : ToMatrix(placement);

        // Dispatch a Geometry layer's proxy to the matching typed CreateShape overload, the same per-type path the primitives use.
        // The matrix carries the composite's own transformation and the GameObject scale, so the composite's Scale Radius decides whether that scale reaches the radius.
        // The layer's own scale was already applied to the proxy by TryScaleProxy, under the layer's Scale Radius.
        private static PhysicsShape CreateShapeFromProxy(in PhysicsAreaShapeContext context, PhysicsShape.ShapeProxy proxy, Matrix4x4 matrix) => proxy.shapeType switch
        {
            PhysicsShape.ShapeType.Circle => context.CreateShape(proxy.circleGeometry.Transform(matrix, context.applyScaleRadius)),
            PhysicsShape.ShapeType.Capsule => context.CreateShape(proxy.capsuleGeometry.Transform(matrix, context.applyScaleRadius)),
            PhysicsShape.ShapeType.Polygon => context.CreateShape(proxy.polygonGeometry.Transform(matrix, context.applyScaleRadius)),
            _ => default
        };

        // Scale a Geometry layer's shape proxy uniformly, in its own local space, before any placement transform is applied.
        // A scale of 1 is a no-op: 'scaled' is the proxy unchanged. Only Circle, Capsule and Polygon proxies can be scaled, the only shape kinds a Geometry layer holds.
        // scaleRadius decides whether a shape's radius scales with it: a circle/capsule radius or a polygon's corner rounding grows with the scale when true, or keeps its authored size when false.
        // Returns false, with 'scaled' left at default, when the scale collapses the geometry below a validly constructible shape (e.g. a polygon whose vertices become too close together).
        // The ShapeProxy constructor itself throws on an invalid geometry, so validity must be checked before constructing it, not after.
        private static bool TryScaleProxy(PhysicsShape.ShapeProxy proxy, float scale, bool scaleRadius, out PhysicsShape.ShapeProxy scaled)
        {
            if (Mathf.Approximately(scale, 1f))
            {
                scaled = proxy;
                return true;
            }

            return TryTransformProxy(proxy, Matrix4x4.Scale(new Vector3(scale, scale, 1f)), scaleRadius, out scaled);
        }

        // Transform a shape proxy by a matrix, returning false, with 'scaled' left at default, when the result is not a validly constructible shape.
        // scaleRadius decides whether a shape's radius scales with the matrix, as for TryScaleProxy.
        private static bool TryTransformProxy(PhysicsShape.ShapeProxy proxy, Matrix4x4 matrix, bool scaleRadius, out PhysicsShape.ShapeProxy scaled)
        {
            switch (proxy.shapeType)
            {
                case PhysicsShape.ShapeType.Circle:
                {
                    var geo = proxy.circleGeometry.Transform(matrix, scaleRadius);
                    if (geo.isValid)
                    {
                        scaled = new PhysicsShape.ShapeProxy(geo);
                        return true;
                    }

                    break;
                }

                case PhysicsShape.ShapeType.Capsule:
                {
                    var geo = proxy.capsuleGeometry.Transform(matrix, scaleRadius);
                    if (geo.isValid)
                    {
                        scaled = new PhysicsShape.ShapeProxy(geo);
                        return true;
                    }

                    break;
                }

                case PhysicsShape.ShapeType.Polygon:
                {
                    var geo = proxy.polygonGeometry.Transform(matrix, scaleRadius);
                    if (geo.isValid)
                    {
                        scaled = new PhysicsShape.ShapeProxy(geo);
                        return true;
                    }

                    break;
                }

                // A segment carries no radius, so scaleRadius does not apply to it.
                case PhysicsShape.ShapeType.Segment:
                {
                    var geo = proxy.segmentGeometry.Transform(matrix);
                    if (geo.isValid)
                    {
                        scaled = new PhysicsShape.ShapeProxy(geo);
                        return true;
                    }

                    break;
                }

                // A shape proxy has no chain-segment form, since it cannot carry the neighbouring ghost vertices, so a chain segment is reported as unscalable rather than scaled without them.
                case PhysicsShape.ShapeType.ChainSegment:
                    break;

                default:
                    throw new NotImplementedException($"No proxy transform is implemented for {nameof(PhysicsShape.ShapeType)}.{proxy.shapeType}.");
            }

            scaled = default;
            return false;
        }

        // Subscribe to each Pose layer's referenced pose and to any asset a Geometry layer pulls from, so a change to either recomposes.
        // A layer's enabled flag only decides composite inclusion (see CompositeLayer.AddToComposer), not watching.
        // The areas themselves are not watched here: an area on a claimed pose attaches itself and calls this composite directly (see AttachArea and AreaChanged).
        private void UpdateWatchedAreas(CompositeGeometry geo)
        {
            for (var i = 0; i < m_WatchedPoses.Count; i++)
            {
                var watchedPose = m_WatchedPoses[i];
                if (watchedPose == null)
                    continue;

                watchedPose.BodyCreated -= m_OnWatchedPoseBodyChangedHandler;
                watchedPose.BodyDestroyed -= m_OnWatchedPoseBodyChangedHandler;
                watchedPose.EnabledChanged -= m_OnWatchedPoseEnabledChangedHandler;
            }

            m_WatchedPoses.Clear();

            for (var i = 0; i < m_WatchedAssets.Count; i++)
            {
                var asset = m_WatchedAssets[i];
                if (asset != null)
                    asset.Changed -= m_OnWatchedAssetChangedHandler;
            }

            m_WatchedAssets.Clear();

            if (geo == null)
                return;

            for (var i = 0; i < geo.layerCount; i++)
            {
                var layer = geo[i];

                // A Geometry layer may pull its shape from an assigned asset; watch that asset so editing its values recomposes.
                if (layer.layerKind == LayerKind.Geometry)
                {
                    var layerAsset = layer.geometryAsset;
                    if (layerAsset != null && !m_WatchedAssets.Contains(layerAsset))
                    {
                        layerAsset.Changed += m_OnWatchedAssetChangedHandler ??= OnWatchedAssetChanged;
                        m_WatchedAssets.Add(layerAsset);
                    }

                    continue;
                }

                var layerPose = layer.pose;
                if (layerPose == null)
                    continue;

                layerPose.BodyCreated += m_OnWatchedPoseBodyChangedHandler ??= OnWatchedPoseBodyChanged;
                layerPose.BodyDestroyed += m_OnWatchedPoseBodyChangedHandler;
                layerPose.EnabledChanged += m_OnWatchedPoseEnabledChangedHandler ??= OnWatchedPoseEnabledChanged;
                m_WatchedPoses.Add(layerPose);
            }
        }

        // Keep the poses of this composite's own Pose layers claimed only while those layers are in use.
        // An assigned geometry asset, or one assigned and since deleted, replaces the composite's own layers, so their poses are released the same as RemoveLayer releases one.
        // Once the composite uses its own layers again, each of their poses that nothing has claimed is claimed again and measured afresh on this build.
        // A pose another composite claimed in the meantime is left with that composite.
        // Must run while this composite watches no pose, because claiming or releasing a pose creates or destroys its body.
        private void UpdatePoseClaims(bool usingOwnLayers)
        {
            if (m_Geometry == null)
                return;

            for (var i = 0; i < m_Geometry.layerCount; i++)
            {
                var layer = m_Geometry[i];
                if (layer.m_LayerKind != LayerKind.Pose || layer.m_Pose == null || layer.m_Pose == resolvedPose)
                    continue;

                var physicsPose = layer.m_Pose;

                if (usingOwnLayers)
                {
                    if (physicsPose.composite != null)
                        continue;

                    // Recorded before the claim tears the pose's body down (its areas list reads that body); areas enabling later announce themselves.
                    foreach (var area in physicsPose.areas)
                        RecordAttachedArea(area);

                    layer.m_PoseRefWorld = Matrix4x4.zero;
                    m_Geometry.WriteLayer(i, layer);

                    physicsPose.SetComposite(this);
                }
                else
                {
                    if (physicsPose.composite != this)
                        continue;

                    ScrubAttachedAreas(physicsPose);
                    physicsPose.SetComposite(null);
                }

                // Only an authored scene records the changed claim as an unsaved change; a play-mode scene is a throwaway copy.
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    UnityEditor.EditorUtility.SetDirty(physicsPose);
                    UnityEditor.EditorUtility.SetDirty(this);
                }
#endif
            }
        }

        // Re-measure each Pose layer's stored offset when its referenced pose has moved.
        // The offset is frozen while the composite moves, so the referenced areas follow the composite; it is re-measured only when the referenced pose itself moves.
        // That move triggers a recompose (the moved area calls AreaChanged) which lands here and rebases before building.
        // A composite move also rebuilds but leaves every referenced pose untouched, so nothing rebases and the frozen offset carries those areas along.
        // Runs at runtime as well as in edit mode, so a claimed pose that moves still drags the composite's output along with it.
        // Only the local geometry holds Pose layers; an asset cannot reference a scene pose, so an asset-backed composite has nothing to rebase.
        // The offset is stored in the composite's own space, the space its placement on the body maps from, so that placement cancels out when the offset is applied.
        // That keeps a referenced area exactly where it is at the moment of measuring, whatever the composite's position, rotation and scale.
        // A composite saved in an older form re-measures every Pose layer once, moved or not, since an older offset was measured in a different space and cannot be converted.
        private void RebaseMovedPoseLayers(Matrix4x4 compositeRelative)
        {
            if (m_GeometryAsset != null || m_Geometry == null || resolvedPose == null)
                return;

            // A composite with no size has no space to measure in, so the offsets are left as they are until it has one.
            if (Mathf.Abs(compositeRelative.determinant) < PhysicsMath.Epsilon)
                return;

            var poseTransform = resolvedPose.transform;
            var world = resolvedPose.resolvedWorld;
            var bodyToComposite = compositeRelative.inverse;
            var migrating = m_SerializedVersion < k_SerializedVersion;
            var migrated = migrating;

#if UNITY_EDITOR
            var changed = false;
#endif

            for (var i = 0; i < m_Geometry.layerCount; i++)
            {
                var layer = m_Geometry[i];
                if (layer.layerKind != LayerKind.Pose || layer.pose == null)
                    continue;

                // A move is any change to the referenced pose's world matrix since the last measurement.
                // Matrix4x4 equality is approximate, so float jitter does not trip a rebase.
                var poseWorld = layer.pose.transform.localToWorldMatrix;
                if (!migrating && poseWorld == layer.m_PoseRefWorld)
                    continue;

                // A layer that cannot be measured now leaves the composite in its older form, so it is tried again on the next build.
                if (!TryGetRelativeMatrix(poseTransform, layer.pose.transform, world, out var offset, localIsPose: true))
                {
                    migrated = false;
                    continue;
                }

                layer.m_PoseOffset = bodyToComposite * offset;
                layer.m_PoseRefWorld = poseWorld;
                m_Geometry[i] = layer;

#if UNITY_EDITOR
                changed = true;
#endif
            }

            if (migrated)
            {
                m_SerializedVersion = k_SerializedVersion;

#if UNITY_EDITOR
                changed = true;
#endif
            }

            // Only an authored scene records the re-measured offset as an unsaved change; a play-mode scene is a throwaway copy, so marking it dirty would be misleading.
#if UNITY_EDITOR
            if (changed && !Application.isPlaying)
                UnityEditor.EditorUtility.SetDirty(this);
#endif
        }

        // A watched pose's body was created or destroyed, i.e. it was just claimed or released.
        // That transition touches no individual area, only the pose's own body, so it needs its own signal.
        private void OnWatchedPoseBodyChanged(PhysicsPose changedPose) => Recompose();

        // A watched pose was enabled or disabled; recompose so a disabled pose drops all its areas (and re-enabling brings them back).
        // A Composite-Mode pose never has a body, so no create/destroy event fires for it; EnabledChanged is the only signal for its enable/disable, in edit mode and at runtime.
        private void OnWatchedPoseEnabledChanged() => Recompose();

        // A geometry asset assigned to one of this composite's Geometry layers had its values edited; recompose to pick up the change.
        private void OnWatchedAssetChanged() => Recompose();

        #region Overrides

        /// <summary>
        /// Drops every subscription to a referenced area or pose.
        /// </summary>
        protected override void OnAreaDisable() => UpdateWatchedAreas(null);

        // Restores the base references and the pose of each Pose layer.
        private protected override bool RestoreReferencesAfterUndo()
        {
            var restored = base.RestoreReferencesAfterUndo();
            if (m_Geometry == null)
                return restored;

            for (var i = 0; i < m_Geometry.layerCount; i++)
            {
                var layer = m_Geometry[i];
                if (!PhysicsUndoReference.TryRestore(ref layer.m_Pose))
                    continue;

                m_Geometry.WriteLayer(i, layer);
                restored = true;
            }

            return restored;
        }


        #endregion

        #region Internal

        // The form the saved state is in now. Raised whenever a saved value the composite computes changes meaning, so an older save is brought up to date once.
        // Today that is the Pose layer offset, which is measured in the composite's own space (see RebaseMovedPoseLayers).
        internal const int k_SerializedVersion = 1;

        [SerializeField] internal CompositeGeometry m_Geometry = CompositeGeometry.defaultGeometry;
        [SerializeField] private PhysicsCompositeGeometry m_GeometryAsset;
        [SerializeField] internal CompositeSettings m_Settings = CompositeSettings.defaultSettings;

        // The form this composite's saved state was last written in, compared with k_SerializedVersion on each build.
        // A save from before the field existed reads as zero, so it is migrated on its first build and then stamped with the current form.
        // No initializer, since a value set here would also stand in for a save that has no field and hide the migration.
        [SerializeField] internal int m_SerializedVersion;

        #endregion
    }
}
