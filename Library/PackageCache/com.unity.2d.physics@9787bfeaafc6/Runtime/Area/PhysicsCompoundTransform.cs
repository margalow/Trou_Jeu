using System;
using UnityEngine;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// A compound placement applied to an area's geometry: a position and rotation offset, a uniform scale, and whether that scale also scales the geometry's radius.
    /// </summary>
    /// <remarks>
    /// This is a local placement layered on top of the GameObject hierarchy, so several areas sharing one GameObject can each offset and size their own geometry.
    /// The default is a no-op: the identity offset, a scale of one, with radius scaling on, leaving the geometry exactly as authored.
    /// Turning off radius scaling keeps rounded parts the size you authored while the rest of the geometry scales, so scaling a capsule or a rounded polygon stretches it rather than inflating its rounding.
    /// </remarks>
    [Serializable]
    public struct PhysicsCompoundTransform
    {
        /// <summary>
        /// Repair a degenerate rotation in place, so the corrected value can be written back to serialized data instead of being re-corrected on every read.
        /// </summary>
        internal void Validate()
        {
            // Validate rotation.
            {
                var rotation = m_Transform.rotation;

                // Is the rotation non-zero length?
                if (rotation.direction.sqrMagnitude > 0f)
                {
                    // Yes, so normalize if it is not already.
                    // Asked as isValid, not isNormalized: both answer the same question here, but isNormalized logs an engine warning for exactly the value this is looking for.
                    if (!rotation.isValid)
                        m_Transform.rotation = rotation.Normalized();
                }
                else
                {
                    m_Transform.rotation = PhysicsRotate.identity;
                }
            }

            // Validate scale.
            // Zero is a legitimate authored value that collapses the geometry, so only a negative needs correcting.
            if (m_Scale < 0f)
                m_Scale = 0f;
        }

        /// <summary>
        /// The default compound transform: the identity offset, a scale of one, with radius scaling enabled.
        /// This is a no-op placement, leaving the geometry exactly as authored.
        /// </summary>
        public static PhysicsCompoundTransform defaultValue => new()
        {
            m_Transform = PhysicsTransform.identity,
            m_Scale = 1f,
            m_ScaleRadius = true
        };

        /// <summary>
        /// The position and rotation offset applied to the geometry, in the area's own local space.
        /// </summary>
        public PhysicsTransform transform { readonly get => m_Transform; set => m_Transform = value; }

        /// <summary>
        /// The uniform local scale applied to the geometry; cannot be negative.
        /// A value of one leaves the geometry at its authored size; a value at or near zero collapses it below a validly constructible shape.
        /// </summary>
        public float scale { readonly get => m_Scale; set => m_Scale = Mathf.Max(value, 0f); }

        /// <summary>
        /// Whether the scale (and any GameObject hierarchy scale) also scales the geometry's radius (a circle or capsule radius, a rounded polygon's corners).
        /// When off, the radius keeps its authored size while the rest of the shape scales. Has no effect on a shape with no radius.
        /// </summary>
        /// <remarks>
        /// See <see cref="scale"/>.
        /// </remarks>
        public bool scaleRadius { readonly get => m_ScaleRadius; set => m_ScaleRadius = value; }

        /// <summary>
        /// The offset and uniform scale expressed as a single matrix, in the geometry's authored 2D (XY) space.
        /// </summary>
        /// <remarks>
        /// This is a 2D-only placement and carries no transform-plane of its own.
        /// It must be composed on the right of a plane-aware pose-relative matrix (the factor that maps authored geometry into the world plane), so the compound only ever transforms 2D geometry before that mapping runs.
        /// Never use it as a standalone or final 3D transform; that would bypass the <see cref="PhysicsWorld"/> transform-plane (fixed or Custom) and break its support.
        /// </remarks>
        public readonly Matrix4x4 matrix => Matrix4x4.TRS(
            new Vector3(m_Transform.position.x, m_Transform.position.y, 0f),
            Quaternion.Euler(0f, 0f, m_Transform.rotation.degrees),
            new Vector3(m_Scale, m_Scale, 1f));

        // Place geometry with this transformation on top of a relative matrix that maps the area's local space into its pose's space, returning the combined matrix.
        // The rotation turns the geometry after the GameObject's in-plane scale, the same as turning the GameObject's Transform (see TryGetPlacementAfterScale).
        // The uniform scale commutes with the rotation, so it applies inside either way.
        internal readonly Matrix4x4 ComposeWith(Matrix4x4 relative) => ComposeWith(relative, relative);

        // As above, for a relative matrix that is only the inner part of the chain placing the geometry, such as an area's mapping into a composite's composer space.
        // scaleSource is the whole chain down to the body, since its in-plane scale is the one the rotation has to turn after; the inner part alone can carry a scale the rest of the chain undoes.
        internal readonly Matrix4x4 ComposeWith(Matrix4x4 relative, Matrix4x4 scaleSource)
        {
            if (!TryGetPlacementAfterScale(scaleSource, m_Transform, out var placement))
                return relative * matrix;

            return relative * placement * Matrix4x4.Scale(new Vector3(m_Scale, m_Scale, 1f));
        }

        // The matrix to compose inside an outer matrix in place of a rigid placement, so the placement's rotation turns the geometry after the outer matrix's in-plane scale.
        // That is how turning a Transform behaves, and what an area's transformation, a composite layer's placement and a contour's placement all mean by their rotation.
        // Composing the rigid placement itself inside a non-uniform scale would skew the geometry instead, and inside a mirrored scale would turn it the opposite way.
        // The placement's offset stays inside the outer matrix, so it still stretches with that scale.
        // Returns false when the rigid placement already gives the same result, because it has no rotation or the in-plane scale is uniform and not mirrored; compose the rigid placement as before then.
        // The in-plane scale is read from the lengths of the outer matrix's two in-plane axes, which is exact unless a parent's non-uniform scale already skews it.
        internal static bool TryGetPlacementAfterScale(Matrix4x4 outer, PhysicsTransform rigid, out Matrix4x4 placement)
        {
            placement = default;

            var degrees = rigid.rotation.degrees;
            if (degrees == 0f)
                return false;

            var scaleX = new Vector2(outer.m00, outer.m10).magnitude;
            var scaleY = new Vector2(outer.m01, outer.m11).magnitude;
            if (scaleX < PhysicsMath.Epsilon || scaleY < PhysicsMath.Epsilon)
                return false;

            // A mirrored outer matrix has a negative determinant; carrying the sign on one axis is enough, since mirroring either axis reverses the turn the same way.
            var mirrored = outer.m00 * outer.m11 - outer.m01 * outer.m10 < 0f;
            if (!mirrored && Mathf.Abs(scaleX - scaleY) <= PhysicsMath.Epsilon * Mathf.Max(scaleX, scaleY))
                return false;

            if (mirrored)
                scaleY = -scaleY;

            // Undo the outer in-plane scale, turn, then scale again, so the turn happens after the scale once the outer matrix is applied.
            placement = Matrix4x4.Translate(new Vector3(rigid.position.x, rigid.position.y, 0f))
                * Matrix4x4.Scale(new Vector3(1f / scaleX, 1f / scaleY, 1f))
                * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, degrees))
                * Matrix4x4.Scale(new Vector3(scaleX, scaleY, 1f));

            return true;
        }

        #region Internal

        [SerializeField] internal PhysicsTransform m_Transform;
        [SerializeField] [Min(0f)] internal float m_Scale;
        [SerializeField] internal bool m_ScaleRadius;

        #endregion
    }
}
