using System;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Geometry commit helpers: write each edited geometry type back to its area with undo support.
    internal sealed partial class PhysicsAreaGeometryTool
    {
        private static void CommitContourGroup(PhysicsAreaContour outline, ContourGroupGeometry group) => Commit(outline, group,
            static (a, g) =>
            {
                if (a is PhysicsAreaContour o)
                    o.geometry = g;
            });

        private static void CommitCircle(PhysicsArea area, CircleGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                switch (a)
                {
                    case PhysicsAreaCircle primitive: primitive.geometry = g; break;
                    case PhysicsAreaPrimitive primitiveArea: primitiveArea.circleGeometry = g; break;
                }
            });

        private static void CommitCapsule(PhysicsArea area, CapsuleGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                switch (a)
                {
                    case PhysicsAreaCapsule primitive: primitive.geometry = g; break;
                    case PhysicsAreaPrimitive primitiveArea: primitiveArea.capsuleGeometry = g; break;
                }
            });

        private static void CommitSegment(PhysicsArea area, SegmentGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                switch (a)
                {
                    case PhysicsAreaSegment primitive: primitive.geometry = g; break;
                    case PhysicsAreaPrimitive primitiveArea: primitiveArea.segmentGeometry = g; break;
                }
            });

        private static void CommitChainSegment(PhysicsArea area, ChainSegmentGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                switch (a)
                {
                    case PhysicsAreaPrimitive primitiveArea: primitiveArea.chainSegmentGeometry = g; break;
                }
            });

        private static void CommitPath(PhysicsArea area, PathGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                if (a is PhysicsAreaPath path)
                    path.geometry = g;
            });

        private static void CommitPolygon(PhysicsArea area, PolygonGeometry geometry) => Commit(area, geometry,
            static (a, g) =>
            {
                switch (a)
                {
                    case PhysicsAreaPolygon primitive: primitive.geometry = g; break;
                    case PhysicsAreaPrimitive primitiveArea: primitiveArea.polygonGeometry = g; break;
                }
            });

        // Folds a center handle's reported move or rotate into the area's compound transformation.
        // The transformation lives on the component, never in a geometry asset, so this is the one commit path that cannot touch shared data.
        private static void CommitTransformation(PhysicsArea area, in PhysicsCenterMotion motion, Matrix4x4 baseMatrix)
        {
            Undo.RecordObject(area, "Edit Area Transformation");
            area.transformation = PhysicsCenterMotion.Apply(area.transformation, motion, baseMatrix);
            area.ApplyGeometry();
        }

        // Writes edited geometry to its source: a shared asset's value (notifying every component using it) when one is assigned.
        // Otherwise writes to the component's local field (re-applied in place).
        // Undo is recorded on whichever object actually changes.
        // The "&& asset" is a real null/destroyed check.
        // A destroyed or missing asset still matches the managed type in the pattern, so without it a dangling asset slot would take the asset branch.
        // That branch would then throw in Undo.RecordObject / SetDirty on the fake-null object.
        private static void Commit<TGeometry>(PhysicsArea area, TGeometry geometry, Action<PhysicsArea, TGeometry> writeLocal)
        {
            if (area.geometryAssetBase is PhysicsGeometry<TGeometry> asset && asset)
            {
                Undo.RecordObject(asset, "Edit Area Geometry");
                asset.value = geometry;
                EditorUtility.SetDirty(asset);
                asset.NotifyChanged();
            }
            else
            {
                Undo.RecordObject(area, "Edit Area Geometry");
                writeLocal(area, geometry);
                area.ApplyGeometry();
            }
        }
    }
}
