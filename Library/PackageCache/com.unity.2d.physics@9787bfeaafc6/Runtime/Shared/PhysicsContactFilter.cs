using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// Controls which other shapes a shape is allowed to touch, held as a shared asset, for the contact filter slot on any area component.
    /// Assigning one replaces just the filtering part of whatever definition the area is using, so many shapes can share one set of contact rules without sharing everything else.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsShape.ContactFilter"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Contact Filter", fileName = "PhysicsContactFilter", order = 20)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsContactFilter.asset")]
    public sealed class PhysicsContactFilter : PhysicsAssetBase<PhysicsShape.ContactFilter>
    {
        private protected override PhysicsShape.ContactFilter defaultValue => PhysicsShape.ContactFilter.defaultFilter;
    }
}
