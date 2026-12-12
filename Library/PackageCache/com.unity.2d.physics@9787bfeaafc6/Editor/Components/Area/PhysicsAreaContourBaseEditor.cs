using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // Shared editor for the areas built from a contour group (the hand-authored contour area and the sprite-derived one).
    // It owns the two things both share: the Output selector with its polygon-decomposition settings, and the rejected-shape Info field.
    // Each subclass still builds its own Geometry section and decides where the Output block sits within it.
    internal abstract class PhysicsAreaContourBaseEditor : PhysicsAreaEditor
    {
        // Add the Output selector followed by the settings that tune whichever output is selected.
        // Max Polygon Vertices and Use Delaunay are read only while decomposing into convex polygons, so both hide for Segments.
        // Reverse Winding only means something for the one-sided segment collision, so it hides for Polygons.
        // Their labels and tooltips come from the serialized fields, matching the composite's identical controls.
        protected void AddOutputSettings(VisualElement content)
        {
            var outputProp = serializedObject.FindProperty(nameof(PhysicsAreaContourBase.m_Output));
            content.Add(new PropertyField(outputProp, L10n.Tr("Output"))
            {
                tooltip = L10n.Tr("Whether the contours produce filled polygon shapes or open edge (segment) shapes.")
            });

            var maxVerticesField = new PropertyField(serializedObject.FindProperty(nameof(PhysicsAreaContourBase.m_MaxPolygonVertices)));
            maxVerticesField.Bind(serializedObject);
            content.Add(maxVerticesField);

            var useDelaunayField = new PropertyField(serializedObject.FindProperty(nameof(PhysicsAreaContourBase.m_UseDelaunay)));
            useDelaunayField.Bind(serializedObject);
            content.Add(useDelaunayField);

            var reverseWindingField = new PropertyField(serializedObject.FindProperty(nameof(PhysicsAreaContourBase.m_ReverseWinding)));
            reverseWindingField.Bind(serializedObject);
            content.Add(reverseWindingField);

            void RefreshOutputFieldVisibility()
            {
                var polygons = (PhysicsAreaContourBase.OutputType)outputProp.enumValueIndex == PhysicsAreaContourBase.OutputType.Polygons;
                maxVerticesField.style.display = polygons ? DisplayStyle.Flex : DisplayStyle.None;
                useDelaunayField.style.display = polygons ? DisplayStyle.Flex : DisplayStyle.None;
                reverseWindingField.style.display = polygons ? DisplayStyle.None : DisplayStyle.Flex;
            }

            RefreshOutputFieldVisibility();
            content.TrackPropertyValue(outputProp, _ => RefreshOutputFieldVisibility());
        }

        // A notice that authored vertices sit closer together than the minimum edge length, so the build merges them and the output differs from the authored data.
        // Each subclass places it at the top of its Geometry section.
        // Refreshed on every shape rebuild (covering asset edits, which change a different serialized object) and on any edit to this component (covering geometry edits while no shapes exist).
        protected void AddTooCloseVerticesNotice(VisualElement content)
        {
            var help = new HelpBox(L10n.Tr("Some vertices are closer together than the minimum edge length, so they are merged when the shapes are built."), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(help);
            help.style.marginBottom = 8;
            help.style.display = DisplayStyle.None;
            content.Add(help);

            void Refresh()
            {
                var show = target is PhysicsAreaContourBase area && area.hasTooCloseVertices;
                help.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }

            void OnShapeChanged(PhysicsArea _) => help.schedule.Execute(Refresh);

            help.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContourBase area)
                {
                    area.ShapeCreated += OnShapeChanged;
                    area.ShapeDestroyed += OnShapeChanged;
                }

                Refresh();
            });
            help.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContourBase area)
                {
                    area.ShapeCreated -= OnShapeChanged;
                    area.ShapeDestroyed -= OnShapeChanged;
                }
            });
            help.TrackSerializedObjectValue(serializedObject, _ => Refresh());
        }

        #region Overrides

        // Add the rejected-shape Info field, then keep it fresh on rebuild (edit mode) and each step (play mode).
        protected override void OnInspectorBuilt()
        {
            AddInfoField(m_InfoFoldout, nameof(m_RejectedShapeCount));

            void Refresh()
            {
                if (target is PhysicsAreaContourBase area)
                    m_RejectedShapeCount = area.rejectedShapeCount;
            }

            void OnShapeChanged(PhysicsArea _) => m_InfoFoldout.schedule.Execute(Refresh);

            m_InfoFoldout.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContourBase area)
                {
                    area.ShapeCreated += OnShapeChanged;
                    area.ShapeDestroyed += OnShapeChanged;
                }

                Refresh();
            });
            m_InfoFoldout.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (target is PhysicsAreaContourBase area)
                {
                    area.ShapeCreated -= OnShapeChanged;
                    area.ShapeDestroyed -= OnShapeChanged;
                }
            });
        }

        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            base.OnPostSimulate(world, deltaTime);

            if (target is PhysicsAreaContourBase area)
                m_RejectedShapeCount = area.rejectedShapeCount;
        }

        #endregion

        #region Internal

        // Editor-only copy of the last build's rejected-shape count, bound under Info.
        [SerializeField] private int m_RejectedShapeCount;

        #endregion
    }
}
