using UnityEditor.EditorTools;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace UnityEditor.Tilemaps
{
    /// <summary>
    /// Abstract class for Editor Tool used to handle a GridSelection.
    /// </summary>
    public abstract class GridSelectionTool : EditorTool
    {
        private GridSelectionTransformCache m_Cache = new GridSelectionTransformCache();
        // Gizmo state across ticks of a single drag. The cache holds the drag-start anchors, frozen
        // for the length of the drag; these hold what the handle was last set to so we hand it back
        // next tick. Anchoring deltas against drag-start (rather than the previous tick) means
        // momentarily passing scale through 0 doesn't seed a divide-by-zero in the next divide.
        private bool m_Dragging;
        private Vector3 m_DragGizmoP;
        private Quaternion m_DragGizmoR;
        private Vector3 m_DragGizmoS;

        // The control the current handle drag owns, so the Inspector can tell a gizmo drag from
        // the user scrubbing one of its own fields. Both trip the global GUIUtility.hotControl.
        private static int s_DragControlId;

        /// <summary>
        /// Does the GUI for the GridSelectionTool for an EditorWindow.
        /// </summary>
        /// <param name="window">EditorWindow which GUI is being done.</param>
        public override void OnToolGUI(EditorWindow window)
        {
            var selection = Selection.activeObject as GridSelection;
            if (selection == null)
                return;

            if (window is SceneView && GridSelection.target != null && GridPaintingState.IsPartOfActivePalette(GridSelection.target))
                return;

            OnToolGUI();
        }

        internal void OnToolGUI()
        {
            if (GridSelection.target == null)
                return;

            var brushTarget = GridSelection.target;
            var tilemap = brushTarget.GetComponent<Tilemap>();
            if (tilemap == null)
                return;

            UpdateSelection(tilemap);
            if (m_Cache.count <= 0)
                return;

            if (m_Cache.firstCellWithTile == -1)
                return;

            if (!m_Cache.AllFlagsEqual(TileFlags.LockTransform)
                || (m_Cache.flags[0] & TileFlags.LockTransform) != 0)
                return;

            // End any prior drag once no handle is held, so the next drag re-anchors against fresh state.
            if (GUIUtility.hotControl == 0)
            {
                m_Dragging = false;
                s_DragControlId = 0;
            }

            var index = m_Cache.firstCellWithTile;
            var startP = m_Cache.positions[index];
            var startR = m_Cache.rotations[index];
            var startS = m_Cache.scales[index];

            var p = m_Dragging ? m_DragGizmoP : startP;
            var r = m_Dragging ? m_DragGizmoR : startR;
            var s = m_Dragging ? m_DragGizmoS : startS;

            Vector3 selectionPosition = GridSelection.position.position;
            selectionPosition += tilemap.tileAnchor;
            if (GridSelectionTransformCache.CellCount(GridSelection.position) > 1)
            {
                selectionPosition.x = GridSelection.position.center.x;
                selectionPosition.y = GridSelection.position.center.y;
            }
            var anchorWorld = tilemap.LocalToWorld(tilemap.CellToLocalInterpolated(selectionPosition));
            var gizmoPosition = anchorWorld + p;
            var dragStartGizmoPosition = anchorWorld + startP;

            EditorGUI.BeginChangeCheck();
            HandleTool(ref gizmoPosition, ref r, ref s);
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RegisterCompleteObjectUndo(new Object[] { tilemap, tilemap.gameObject }, "Move");

                // Deltas measured against drag-start, not the previous tick — so passing scale
                // through 0 doesn't seed a divide-by-zero on the next tick. Falling back to 1 on
                // a zero start-axis freezes that axis (no meaningful ratio exists from 0).
                var deltaPos = gizmoPosition - dragStartGizmoPosition;
                var deltaRotation = (Quaternion.Inverse(startR) * r).normalized;
                var deltaScale = new Vector3(
                    startS.x != 0f ? s.x / startS.x : 1f,
                    startS.y != 0f ? s.y / startS.y : 1f,
                    startS.z != 0f ? s.z / startS.z : 1f);

                m_Dragging = true;
                s_DragControlId = GUIUtility.hotControl;
                m_DragGizmoP = gizmoPosition - anchorWorld;
                m_DragGizmoR = r;
                m_DragGizmoS = s;

                int cellIndex = 0;
                foreach (var cellPosition in GridSelection.position.allPositionsWithin)
                {
                    if (tilemap.HasTile(cellPosition))
                    {
                        var newPosition = m_Cache.positions[cellIndex] + deltaPos;
                        var newRotation = (m_Cache.rotations[cellIndex] * deltaRotation).normalized;
                        var newScale = new Vector3(
                            m_Cache.scales[cellIndex].x * deltaScale.x,
                            m_Cache.scales[cellIndex].y * deltaScale.y,
                            m_Cache.scales[cellIndex].z * deltaScale.z);

                        if (GridEditorUtility.IsFinite(newPosition)
                            && GridEditorUtility.IsFinite(newRotation)
                            && GridEditorUtility.IsFinite(newScale))
                        {
                            var trs = Matrix4x4.TRS(newPosition, newRotation, newScale);
                            tilemap.SetTransformMatrix(cellPosition, trs);
                        }
                    }
                    cellIndex++;
                }
                InspectorWindow.RepaintAllInspectors();
            }
        }

        /// <summary>
        /// Handles the gizmo for the GridSelectionTool.
        /// Implement this the handle the gizmo for the GridSelectionTool.
        /// </summary>
        /// <param name="position">Position of the GridSelection gizmo.</param>
        /// <param name="rotation">Rotation of the GridSelection gizmo.</param>
        /// <param name="scale">Scale of the GridSelection gizmo.</param>
        public abstract void HandleTool(ref Vector3 position, ref Quaternion rotation, ref Vector3 scale);

        internal static bool IsActive()
        {
            return ToolManager.activeToolType != null && ToolManager.activeToolType.IsSubclassOf(typeof(GridSelectionTool));
        }

        // Whether a GridSelectionTool handle currently owns the held control.
        internal static bool IsDraggingHandle()
        {
            return s_DragControlId != 0 && GUIUtility.hotControl == s_DragControlId;
        }

        internal static void ClearDragState()
        {
            s_DragControlId = 0;
        }

        private void UpdateSelection(Tilemap tilemap)
        {
            var reallocated = m_Cache.Resize(GridSelectionTransformCache.CellCount(GridSelection.position));

            // Skip while a handle is held: the cache holds the drag-start anchors every delta above
            // is measured against, and re-reading would move that anchor mid-drag — on top of the
            // negative-scale matrix we wrote decomposing ambiguously.
            if (!reallocated && GUIUtility.hotControl != 0)
                return;

            m_Cache.ReadAll(tilemap, GridSelection.position);
        }
    }
}
