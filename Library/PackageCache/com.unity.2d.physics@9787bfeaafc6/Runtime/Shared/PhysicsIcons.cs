namespace Unity.U2D.Physics
{
    /// <summary>
    /// Resolves the package-relative paths to the editor icons, used by <c>[Icon]</c> attributes.
    /// Icons are split by role into subfolders: components, assets, and tooling.
    /// </summary>
    internal static class PhysicsIcons
    {
        /// <summary>The base icons folder.
        /// Prefer the role-specific paths below.</summary>
        public const string IconPath = "Packages/com.unity.2d.physics/Editor/Icons/";

        /// <summary>
        /// Icons for the runtime components (e.g. <c>PhysicsAreaPrimitive</c>, <c>PhysicsPose</c>).
        /// </summary>
        public const string ComponentIconPath = IconPath + "Component/";

        /// <summary>
        /// Icons for the config-asset types (e.g. <c>PhysicsAreaDefinition</c>, <c>PhysicsCircleGeometry</c>).
        /// </summary>
        public const string AssetIconPath = IconPath + "Asset/";

        /// <summary>
        /// Icons for the editor tooling (e.g. the geometry tool, the anchor tool).
        /// </summary>
        public const string ToolIconPath = IconPath + "Tool/";
    }
}
