using UnityEngine;

namespace Unity.U2D.Physics.Assets
{
    /// <summary>
    /// Controls how a shape's surface behaves when something touches it, such as how much it grips and how much it bounces, held as a shared asset, for the surface material slot on any area component.
    /// Assigning one replaces just the surface part of whatever definition the area is using, so every ice shape or every rubber shape in a project can share one material.
    /// </summary>
    /// <remarks>
    /// See <see cref="PhysicsShape.SurfaceMaterial"/> for the settings themselves, and <see cref="PhysicsAssetBase{T}"/> for how sharing one works.
    /// </remarks>
    [CreateAssetMenu(menuName = "2D/Physics (Core)/Area/Surface Material", fileName = "PhysicsSurfaceMaterial", order = 21)]
    [Icon(PhysicsIcons.AssetIconPath + "PhysicsSurfaceMaterial.asset")]
    public sealed class PhysicsSurfaceMaterial : PhysicsAssetBase<PhysicsShape.SurfaceMaterial>
    {
        private protected override PhysicsShape.SurfaceMaterial defaultValue => PhysicsShape.SurfaceMaterial.defaultMaterial;
    }
}
