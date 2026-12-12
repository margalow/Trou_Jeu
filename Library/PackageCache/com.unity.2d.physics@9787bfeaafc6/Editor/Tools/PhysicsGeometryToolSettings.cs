using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Visual settings for the geometry-editing tool, shared between the tool (which implements it) and the preferences page (which reads/writes and persists it).
    // Mirrors the fields carried in a PhysicsSceneHandleContext.
    // The colors split into two groups by what they paint: SHAPE colors tint the drawn geometry, HANDLE colors tint the interactive grips.
    // Pick a color for new tooling by the element's ROLE from those below; only add a new color for a genuinely new role, never reuse a loosely related one.
    // The per-member comment is the source of truth for each color's role.
    internal interface IPhysicsGeometryToolSettings
    {
        // When true, editing shared (asset-backed) geometry prompts for confirmation first.
        // Unchecking it (or choosing "Always Edit" in the prompt) edits shared assets silently.
        public bool confirmSharedEdit { get; set; }

        // What a center handle's move and rotate write to when the geometry is stored on the component itself.
        public PhysicsGeometryEditTarget localGeometryEdit { get; set; }

        // What a center handle's move and rotate write to when the geometry comes from a shared asset.
        // Choosing Transformation keeps a center drag off the asset, so it moves only the component being edited.
        public PhysicsGeometryEditTarget assetGeometryEdit { get; set; }

        // How a scene-view click on a drawn shape selects layers for editing: one at a time (with click-cycling through stacked shapes), or every layer under the cursor.
        public PhysicsGeometryEditSelection editShapeSelection { get; set; }

        // Multiplier on the handle grab/draw size, so handles can be made larger and easier to click.
        public float handleScale { get; set; }

        // The maximum number of vertex handles drawn for the active contour of a dense contour group, or for a dense path (the cap nearest the cursor are shown).
        // Bounds the per-frame handle cost on very large contours and paths.
        public int maxHandles { get; set; }

        // Multiplier on the angle-line length (and so the arc radius and limit band depth) of the frame element and the limit gizmos, independent of the handle size.
        // One value shared by the pose, the constraint anchors, and the hinge limits, so they all read the same size on screen.
        public float editingGizmoScale { get; set; }

        // The frame element's angle grip rounds a drag to this many degrees, measured from the zero reference. Zero (or less) disables quantizing, so the drag reads at full precision.
        public float angleQuantizeDegrees { get; set; }

        // Multiplier on the base handle size giving how far from a selected shape's edge the floating handles appear: the edge grip, and the add-vertex handle while the reveal key is held.
        public float handleEdgeRange { get; set; }

        // Whether selecting an object enters its editing tool straight away, instead of waiting for the tool to be picked from the Tools overlay.
        // An area wins over a constraint when the selection carries both, since editing geometry is the more common job.
        public bool autoEdit { get; set; }

        // When and how coordinate/value labels are drawn: never, always, or only for the handle being interacted with.
        public PhysicsSceneLabelMode labelMode { get; set; }

        public PhysicsSceneLabelSpace labelSpace { get; set; }

        // Maximum number of decimal digits shown in labels (trailing zeros are trimmed).
        public int labelPrecision { get; set; }

        // The color of coordinate and value labels.
        public Color labelColor { get; set; }

        // The color filled behind a label so its text stays readable over whatever it sits on.
        // A fully transparent color draws no background at all, which is how it is turned off.
        public Color labelBackgroundColor { get; set; }

        // ── SHAPE highlighting: no shape color is authored at all ──
        // A shape draws in whatever the world would have drawn it in (its own custom color, or its trigger/body-type color), so editing never changes how a shape reads.
        // Marking the shape being worked with (a hovered handle, or the inspector's open layer) derives a highlight from that same color rather than replacing it; see PhysicsAreaGeometryTool.HighlightColor.
        // Layer shapes fade the same base color the other way: every pickable layer draws dimmed so it can be found, and a selected or would-be-picked layer draws normally; see PhysicsAreaGeometryTool.DimColor.

        // How far a highlight moves the color it is derived from, 0 for no highlight at all and 1 for as far as the color can go.
        public float highlightStrength { get; set; }

        // How far a pickable layer's resting draw fades from its normal color, 0 for drawn normally and 1 for hidden entirely.
        public float dimmingStrength { get; set; }

        // The color of a rejected or invalid edit (e.g. an edit that would make a polygon degenerate).
        public Color invalidColor { get; set; }

        // ── HANDLE colors: paint the interactive grips ──

        // The color of a handle at rest (vertex, edge, size, and endpoint).
        public Color handleIdleColor { get; set; }

        // The color of the handle under the cursor (nearest control), so it is clear which handle will be grabbed.
        public Color handleHoverColor { get; set; }

        // The color of the center/move-all handle.
        // More muted than the idle handle color so the shape's center reads as distinct from its vertices and edges.
        public Color centerColor { get; set; }

        // The color of the constraint anchor handles.
        // Defaults to the handle color.
        public Color anchorColor { get; set; }

        // The color of add-geometry handles.
        public Color addColor { get; set; }

        // The color of delete-geometry handles.
        public Color deleteColor { get; set; }

        // The color of lower limit lines (shared by every limit type: distance, hinge angle, slider/wheel translation).
        public Color lowerLimitColor { get; set; }

        // The color of upper limit lines (shared by every limit type).
        public Color upperLimitColor { get; set; }

        // The color of the plain lines the tools draw between things: the constraint anchor-to-anchor link.
        public Color lineColor { get; set; }

        // The color of the filled range an editing gizmo draws: the swept angle arc and the linear limit band.
        // The alpha is the fill's; the rim/outline is drawn in the same color at full opacity.
        public Color editFillColor { get; set; }

        // The color of the dashed zero-reference line an angle is measured from.
        public Color zeroReferenceColor { get; set; }

        // The color of the solid line drawn out to the current angle's handle.
        public Color currentAngleColor { get; set; }
    }

    // Plain storage implementing the settings interface.
    // The preferences page (PhysicsGeometryToolPreferences) binds its controls to one of these and persists to EditorPrefs.
    // This covers the case where no tool instance is currently active.
    // The tool itself implements the same interface, so the live tool can be the target too.
    // No member carries an initializer: every instance is filled by PhysicsGeometryToolPreferences.LoadSettings before it is read, and the defaults live only there.
    internal sealed class PhysicsGeometryToolSettings : IPhysicsGeometryToolSettings
    {
        public bool autoEdit { get; set; }
        public bool confirmSharedEdit { get; set; }
        public PhysicsGeometryEditTarget localGeometryEdit { get; set; }
        public PhysicsGeometryEditTarget assetGeometryEdit { get; set; }
        public PhysicsGeometryEditSelection editShapeSelection { get; set; }
        public float handleScale { get; set; }
        public int maxHandles { get; set; }
        public float editingGizmoScale { get; set; }
        public float angleQuantizeDegrees { get; set; }
        public float handleEdgeRange { get; set; }
        public PhysicsSceneLabelMode labelMode { get; set; }
        public PhysicsSceneLabelSpace labelSpace { get; set; }
        public int labelPrecision { get; set; }
        public Color labelColor { get; set; }
        public Color labelBackgroundColor { get; set; }
        public float highlightStrength { get; set; }
        public float dimmingStrength { get; set; }
        public Color invalidColor { get; set; }
        public Color handleIdleColor { get; set; }
        public Color handleHoverColor { get; set; }
        public Color centerColor { get; set; }
        public Color anchorColor { get; set; }
        public Color addColor { get; set; }
        public Color deleteColor { get; set; }
        public Color lowerLimitColor { get; set; }
        public Color upperLimitColor { get; set; }
        public Color lineColor { get; set; }
        public Color editFillColor { get; set; }
        public Color zeroReferenceColor { get; set; }
        public Color currentAngleColor { get; set; }
    }
}
