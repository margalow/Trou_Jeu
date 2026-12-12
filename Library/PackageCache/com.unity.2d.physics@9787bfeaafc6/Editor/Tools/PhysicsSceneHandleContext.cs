using System;

using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    /// <summary>
    /// The world/plane context a scene-handle call needs to place and interpret scene handles relative to one body.
    /// Carries the owning body, the world transform plane, the body-to-local relative transform, and the visual style.
    /// Build one per body per frame; the helpers read it via <c>in</c> and never mutate it.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsSceneHandles"/>.
    /// </remarks>
    internal struct PhysicsSceneHandleContext
    {
        /// <summary>
        /// The body the shape is attached to (its rotation/transform place the handles).
        /// </summary>
        public PhysicsBody body;

        /// <summary>
        /// The area GameObject's world position, used as the 2D-to-3D depth reference.
        /// </summary>
        public Vector3 areaPosition;

        /// <summary>
        /// The world transform plane the shape lives in.
        /// </summary>
        public PhysicsWorld.TransformPlane plane;

        /// <summary>
        /// The custom transform-plane data (used only when the plane is Custom).
        /// </summary>
        /// <remarks>
        /// See <see cref="plane"/>.
        /// </remarks>
        public PhysicsWorld.TransformPlaneCustom planeCustom;

        /// <summary>
        /// Body-to-shape relative matrix; inverse-transform edited world geometry through this to local.
        /// </summary>
        public Matrix4x4 relativeMatrix;

        /// <summary>
        /// The same relative matrix as <see cref="relativeMatrix"/> but without the compound transformation folded in, so it maps that transformation's own output space to body-local.
        /// A center handle reporting its motion (rather than writing it into the geometry) is brought back through the inverse of this.
        /// </summary>
        /// <remarks>
        /// See <see cref="centerEditTarget"/>.
        /// </remarks>
        public Matrix4x4 transformationBaseMatrix;

        /// <summary>
        /// What the center handle's move and rotate write to: the geometry, or the compound transformation the geometry is placed by.
        /// </summary>
        /// <remarks>
        /// On Transformation the handle leaves the geometry alone and reports its motion instead, for the caller to fold into the transformation.
        /// See <see cref="transformationBaseMatrix"/>.
        /// </remarks>
        public PhysicsGeometryEditTarget centerEditTarget;

        /// <summary>
        /// The compound transformation's authored rotation in degrees, the stored angle the center gizmo shows absolutely when the edit target is Transformation.
        /// Unused on a Geometry edit, which has no stored angle and uses a relative gesture instead.
        /// </summary>
        /// <remarks>
        /// See <see cref="centerEditTarget"/>.
        /// </remarks>
        public float transformationDegrees;

        /// <summary>
        /// Optional text the center handle prepends to its coordinate label, naming what the center belongs to (a composite layer's number, a contour's number and winding).
        /// Null or empty prepends nothing.
        /// </summary>
        public string centerLabelPrefix;

        /// <summary>
        /// Whether the shape's geometry scales its radius with the transform (mirrors the area's setting).
        /// </summary>
        public bool scaleRadius;

        /// <summary>
        /// When coordinate labels are drawn: never, for every handle, or only the handle being interacted with.
        /// </summary>
        public PhysicsSceneLabelMode labelMode;

        /// <summary>
        /// The coordinate space labels are formatted in when labels are shown.
        /// </summary>
        /// <remarks>
        /// See <see cref="labelMode"/>.
        /// </remarks>
        public PhysicsSceneLabelSpace labelSpace;

        /// <summary>Maximum number of decimal digits shown in labels (trailing zeros are trimmed).
        /// Treated as 2 when unset.</summary>
        public int labelDigits;

        /// <summary>
        /// Color of coordinate labels.
        /// </summary>
        public Color labelColor;

        // Filled behind a label so its text reads over whatever is behind it; a fully transparent color draws no background.
        public Color labelBackgroundColor;

        /// <summary>
        /// Color of a handle at rest: vertex, edge, size, and endpoint.
        /// </summary>
        public Color handleIdleColor;

        /// <summary>
        /// Color of the center/move-all handle, deliberately more muted than the idle handle color so the shape's center reads as distinct from its vertices and edges.
        /// </summary>
        public Color centerColor;

        /// <summary>
        /// Color of the plain lines the tools draw between things, such as the constraint anchor-to-anchor link.
        /// </summary>
        public Color lineColor;

        /// <summary>
        /// Color of the filled range an editing gizmo draws: the swept angle arc and the linear limit band.
        /// The alpha is the fill's; the rim/outline is drawn in the same color at full opacity.
        /// </summary>
        public Color editFillColor;

        /// <summary>
        /// Color of the dashed zero-reference line an angle is measured from.
        /// </summary>
        public Color zeroReferenceColor;

        /// <summary>
        /// Color of the solid line drawn out to the current angle's handle.
        /// </summary>
        public Color currentAngleColor;

        /// <summary>
        /// Color of add-vertex handles.
        /// </summary>
        public Color addColor;

        /// <summary>
        /// Color of handles while in delete mode.
        /// </summary>
        public Color deleteColor;

        /// <summary>
        /// Color of rejected or invalid edits (e.g. an edit that would make a polygon degenerate).
        /// </summary>
        public Color invalidEditColor;

        /// <summary>
        /// User multiplier on the handle grab/draw size (the "Handle Size" tool setting). 1 is the default size; larger values make handles easier to click.
        /// Treated as 1 when unset (&lt;= 0).
        /// </summary>
        public float handleScale;

        /// <summary>
        /// Maximum vertex handles drawn for the active contour of a dense group or a dense path (the "Max Handles" tool setting); a contiguous window centered nearest the cursor is shown.
        /// Falls back to a default cap when unset (&lt;= 0).
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsSceneHandles.DenseActiveHandleCap"/>.
        /// </remarks>
        public int maxHandles;

        /// <summary>
        /// User multiplier on the angle-line length, arc radius and limit band depth of the frame element and the limit gizmos (the "Editing Gizmo Scale" tool setting), independent of the handle scale.
        /// Defaults to 1.
        /// Treated as 1 when unset (&lt;= 0).
        /// </summary>
        /// <remarks>
        /// See <see cref="handleScale"/>.
        /// </remarks>
        public float editingGizmoScale;

        /// <summary>
        /// The frame element's angle grip rounds a drag to this many degrees, measured from the zero reference (the "Angle Quantize" tool setting).
        /// Zero or less disables quantizing, so the drag reads at full precision.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsSceneHandles.FrameElement"/>.
        /// </remarks>
        public float angleQuantizeDegrees;

        /// <summary>Color the handle under the cursor (the nearest control) is tinted, so it is clear which handle will be grabbed.
        /// The "Handle Hover Color" tool setting.</summary>
        public Color handleHoverColor;

        /// <summary>
        /// How far from an edge the cursor-local floating handles materialize, as a multiple of the base handle size (the "Handle Edge Range" tool setting).
        /// Governs both the edge-drag grip and the add-vertex handle so the two read as one behavior.
        /// Treated as the setting's default when unset (&lt;= 0).
        /// </summary>
        public float handleEdgeRange;

        /// <summary>
        /// The index of the vertex selected in the inspector's vertex list, drawn larger so it is clear which vertex an inspector tweak will change; negative for none.
        /// Read only by the contour and path vertex handles; a caller building a context for them must set it (the default of 0 is a real index).
        /// </summary>
        public int selectedVertex;

        /// <summary>
        /// The vertex the dense handle window centers on, resolved by the tool's cursor query over the vertex shapes; negative for none.
        /// Negative means the cursor is not near this shape, so a dense shape shows no handles beyond the pinned selected vertex.
        /// A caller building a context for the contour and path vertex handles must set it (the default of 0 is a real index).
        /// </summary>
        public int windowCenterVertex;

        /// <summary>
        /// The end-vertex index of the authored edge nearest the cursor, resolved by the tool's cursor query over the edge shapes; negative for none.
        /// The floating edge grip rides this edge on shapes too large for a local scan.
        /// A caller building a context for the contour and path handles must set it (the default of 0 is a real index).
        /// </summary>
        public int gripEdgeVertex;

        /// <summary>
        /// The shape's cached scene-space outline points, or null to make the handle transform the vertices itself.
        /// The tool supplies the cached array while idle; a live drag leaves it null so the outline follows the mutating copy.
        /// </summary>
        public Vector3[] outlinePoints;

        /// <summary>
        /// The shape's cached body-local centroid (the center gizmo's pivot), or null to make the handle compute it from the vertices.
        /// The tool supplies the cached value while idle; a live drag leaves it null so the pivot follows the mutating copy.
        /// </summary>
        public Vector2? cachedCentroid;

        /// <summary>
        /// The plane-space distance from a scene position to the nearest outline edge that can take an added vertex, or null when no such outline applies.
        /// The frame element's angle grip slides along its arm to keep out of the add-vertex band around such outlines.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsSceneHandles.FrameElement"/>.
        /// </remarks>
        public Func<Vector3, float> outlineDistance;

        /// <summary>
        /// The handle "depth" axis (normal to the editing plane) for <c>Handles.Slider2D</c>.
        /// </summary>
        public readonly Vector3 HandleDirection
        {
            get
            {
                if (plane != PhysicsWorld.TransformPlane.Custom)
                    return PhysicsMath.GetTranslationIgnoredAxes(plane);

                return planeCustom.toCustom.MultiplyVector(Vector3.forward);
            }
        }

        /// <summary>
        /// Map a 2D axis (e.g. right/up) into a normalized 3D world direction, plane + body rotation aware.
        /// </summary>
        public readonly Vector3 TransformedVector(Vector3 vector)
        {
            if (plane != PhysicsWorld.TransformPlane.Custom)
                return body.rotation.GetMatrix(plane).MultiplyVector(PhysicsMath.Swizzle(vector, plane)).normalized;

            // Order matters: ToScenePosition maps a point as toCustom(bodyRotation(p)) (body rotation first, then the custom plane).
            // The composition here must match, or the axis leaves the tilted plane once the body is rotated (toCustom * bodyRotation, applied right-to-left).
            return (planeCustom.toCustom * body.rotation.GetMatrix(PhysicsWorld.TransformPlane.XY)).MultiplyVector(vector).normalized;
        }

        /// <summary>
        /// Convert a 2D body-space point to its 3D scene-view position.
        /// </summary>
        public readonly Vector3 ToScenePosition(Vector2 position)
        {
            var bodyPoint = body.transform.TransformPoint(position);

            if (plane != PhysicsWorld.TransformPlane.Custom)
                return PhysicsMath.ToPosition3D(bodyPoint, areaPosition, plane);

            return planeCustom.ToPosition(bodyPoint);
        }

        /// <summary>
        /// Convert a 3D scene-space delta from a slider back to a 2D plane-space delta.
        /// </summary>
        public readonly Vector2 ToPlaneDelta(Vector3 position)
        {
            // This must invert the same forward map used to place the handle (see ToScenePosition).
            // For the standard planes that is the axis swizzle, which ToPosition2D undoes exactly.
            // For Custom the placement runs through toCustom, which carries the plane's rotation AND scale, so the inverse must run through fromCustom.
            // A bare XY swizzle drops the scale, making the readback scale-times too large.
            // With scale != 1 this drives a divergent feedback loop, re-placing the handle further from the cursor each frame.
            if (plane == PhysicsWorld.TransformPlane.Custom)
            {
                var local = planeCustom.fromCustom.MultiplyVector(position);
                return new Vector2(local.x, local.y);
            }

            return PhysicsMath.ToPosition2D(position, plane);
        }

        /// <summary>
        /// Scale factor from body-local distance to world-space distance for the current transform plane.
        /// Standard planes return 1.
        /// Custom extracts the scale from the plane matrix so radius handles are placed and read back at the correct world-space size.
        /// </summary>
        public readonly float PlaneScale
        {
            get
            {
                if (plane != PhysicsWorld.TransformPlane.Custom)
                    return 1f;
                // Same order as TransformedVector and ToScenePosition (body rotation first, then the custom plane).
                // This ensures the scale matches the radial direction the handle is actually placed along.
                return (planeCustom.toCustom * body.rotation.GetMatrix(PhysicsWorld.TransformPlane.XY))
                    .MultiplyVector(Vector3.right).magnitude;
            }
        }

        /// <summary>
        /// The grab/draw size for a handle at the given world position, scaled by the user's Handle Size setting.
        /// Defaults to the base size when the handle scale is unset.
        /// </summary>
        /// <remarks>
        /// See <see cref="handleScale"/>.
        /// </remarks>
        public readonly float HandleSize(Vector3 position) =>
            HandleUtility.GetHandleSize(position) * PhysicsSceneHandles.HandleSizeScale * (handleScale <= 0f ? 1f : handleScale);

        // Numeric format per decimal-digit count, indexed by digits (0..5).
        // The "0.###" form trims trailing zeros, so an integer value still prints cleanly (e.g. "0").
        // Precomputed so labels allocate no string.
        private static readonly string[] s_LabelFormats = { "0", "0.#", "0.##", "0.###", "0.####", "0.#####" };

        /// <summary>
        /// The numeric format used for coordinate and value labels, honouring the label digit count (clamped to 1..5; 2 when unset).
        /// Trailing zeros are trimmed, so integers print without decimals.
        /// </summary>
        /// <remarks>
        /// See <see cref="labelDigits"/>.
        /// </remarks>
        public readonly string labelFloatFormat => s_LabelFormats[labelDigits <= 0 ? 2 : Mathf.Min(labelDigits, 5)];

        /// <summary>
        /// Whether a handle's label should be drawn this frame, given whether that handle is the one being interacted with.
        /// On draws every handle's label; Selected draws only the interacted handle's; Off draws none.
        /// </summary>
        /// <remarks>
        /// See <see cref="labelMode"/>.
        /// </remarks>
        public readonly bool ShowLabel(bool handleActive) =>
            labelMode == PhysicsSceneLabelMode.On || (labelMode == PhysicsSceneLabelMode.Selected && handleActive);

        /// <summary>
        /// Format a body-space point as a label string in the selected label space (Local or World).
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsSceneLabelSpace.Local"/>.
        /// </remarks>
        public readonly string PointLabel(Vector2 bodyPoint)
        {
            var point = labelSpace == PhysicsSceneLabelSpace.World
                ? body.transform.TransformPoint(bodyPoint)
                : (Vector2)relativeMatrix.inverse.MultiplyPoint3x4(bodyPoint);
            return point.ToString(labelFloatFormat);
        }

        /// <summary>
        /// Format a radius value as a label string in the selected label space.
        /// </summary>
        /// <remarks>
        /// The supplied radius is body/world space (the live shape's radius).
        /// In Local space it is converted back to the authored radius by dividing out the relative transform's scale, but only when the radius actually scales with the transform (see <see cref="scaleRadius"/>); otherwise the world and local radius are identical.
        /// </remarks>
        public readonly string RadiusLabel(float radius)
        {
            var shown = radius;
            if (labelSpace != PhysicsSceneLabelSpace.World && scaleRadius)
            {
                var factor = RelativeRadiusScale();
                if (factor > 1e-6f)
                    shown = radius / factor;
            }

            return $"R = {shown.ToString(labelFloatFormat)}";
        }

        // The factor a local radius grows by to reach body/world space under the relative transform.
        // relativeMatrix is an XY 2D relative (see PhysicsMath.GetRelativeMatrix2D), so its X and Y column magnitudes are the in-plane scale.
        // The engine scales a radius by the maximum absolute in-plane scale component, so mirror that here to recover the authored radius.
        private readonly float RelativeRadiusScale()
        {
            var scaleX = new Vector2(relativeMatrix.m00, relativeMatrix.m10).magnitude;
            var scaleY = new Vector2(relativeMatrix.m01, relativeMatrix.m11).magnitude;
            return Mathf.Max(scaleX, scaleY);
        }

        /// <summary>
        /// Format an anchor frame as a label: its position followed by its frame rotation in degrees, as "(x, y) (a°)".
        /// Rotation is the body-local frame angle for Local space, or that angle composed with the body's world rotation for World space.
        /// </summary>
        public readonly string AnchorLabel(Vector2 bodyPoint, PhysicsRotate rotation)
        {
            var frame = labelSpace == PhysicsSceneLabelSpace.World ? body.rotation.MultiplyRotation(rotation) : rotation;
            return $"{PointLabel(bodyPoint)} ({frame.degrees.ToString(labelFloatFormat)}°)";
        }
    }
}
