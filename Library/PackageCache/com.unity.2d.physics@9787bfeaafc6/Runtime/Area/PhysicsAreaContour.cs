using Unity.U2D.Physics.Assets;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Builds physics shapes from outlines you draw yourself, for a shape none of the fixed ones can describe.
    /// An outline can be concave, can hold any number of vertices, and several of them together can leave holes or make separate islands. Edit them in the Scene view with the geometry tool, or set them from a script.
    /// </summary>
    /// <remarks>
    /// The outlines come from the local <see cref="geometry"/>, or from a shared <see cref="geometryAsset"/> when one is assigned. See <see cref="ContourGroupGeometry"/> for how they combine and <see cref="ContourGeometry"/> for a single outline.
    /// The shapes attach to the physics body of the <see cref="PhysicsPose"/> on this GameObject or a parent.
    /// </remarks>
    [AddComponentMenu("Physics 2D (Core)/Physics Area Contour", 35)]
    [Icon(PhysicsIcons.ComponentIconPath + "PhysicsAreaContour.asset")]
    [PhysicsCustomProperties]
    public sealed class PhysicsAreaContour : PhysicsAreaContourBase
    {
        /// <summary>
        /// The contour group used when no geometry asset is assigned.
        /// </summary>
        /// <remarks>
        /// This is a reference type; mutating the returned object edits the local group in place.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// Read <see cref="activeGeometry"/> for the geometry currently in use.
        /// </remarks>
        public ContourGroupGeometry geometry
        {
            get => m_Geometry;
            set => m_Geometry = value;
        }

        /// <summary>
        /// An optional shared contour group asset that overrides the local geometry.
        /// </summary>
        /// <remarks>
        /// See <see cref="geometry"/>. When assigned, this asset provides the geometry; when empty, the local geometry is used.
        /// Changing this does not update the running shapes until you call <see cref="PhysicsArea.ApplyGeometry"/>.
        /// </remarks>
        public PhysicsContourGroupGeometry geometryAsset
        {
            get => m_GeometryAsset;
            set
            {
                m_GeometryAsset = value;
                RefreshAssetSubscriptions();
            }
        }

        /// <summary>
        /// The contour group currently in use.
        /// </summary>
        /// <remarks>
        /// This is the <see cref="geometryAsset"/> value when an asset is assigned, otherwise the local <see cref="geometry"/>.
        /// This is a reference type; mutating the returned object edits the active source in place, which may be shared data if an asset is assigned.
        /// It reflects the authored settings, not the live state of the shapes.
        /// </remarks>
        public ContourGroupGeometry activeGeometry => PhysicsContourGroupGeometry.Resolve(m_GeometryAsset, m_Geometry);

        /// <summary>
        /// The optional shared geometry asset assigned to this area, or null when it has none.
        /// </summary>
        protected internal override PhysicsAssetBase geometryAssetBase => m_GeometryAsset;

        /// <summary>
        /// Whether this area's geometry can be edited with the Scene view geometry tool.
        /// </summary>
        /// <remarks>
        /// Returns true: the contour group is a hand-editable value the tool's contour mode can write back.
        /// </remarks>
        protected internal override bool supportsGeometryEditing => true;

        /// <summary>
        /// Returns <see cref="activeGeometry"/>.
        /// </summary>
        protected override ContourGroupGeometry ResolveContourGroup() => activeGeometry;

        #region Internal

        [SerializeField] internal ContourGroupGeometry m_Geometry = ContourGroupGeometry.defaultGeometry;
        [SerializeField] private PhysicsContourGroupGeometry m_GeometryAsset;

        #endregion
    }
}
