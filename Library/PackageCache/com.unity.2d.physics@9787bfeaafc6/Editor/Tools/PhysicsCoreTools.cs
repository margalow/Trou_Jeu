using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // Names the Scene-view tools group that holds every tool this package adds.
    // Unity always draws a collapsible header above a component tool's entries and labels it with this type's nicified name, so the header reads "Physics Core Tools".
    // Without a group the header would instead be labeled by the target component type, once per tool.
    // It is only a grouping key and a label/icon source; Unity never instantiates it.
    [Icon(PhysicsIcons.ToolIconPath + "ToolGroup.png")]
    internal sealed class PhysicsCoreTools
    {
    }
}
