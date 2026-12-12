using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Editor-only scratch object that mirrors a layer's inline polygon as a typed PolygonGeometry the engine drawer can bind to.
    // It is hosted in an InspectorElement (a binding boundary), so the host inspector's bind pass cannot reset these fields against the wrong object.
    internal sealed class GeometryMirror : ScriptableObject
    {
        public PolygonGeometry polygon;
    }
}
