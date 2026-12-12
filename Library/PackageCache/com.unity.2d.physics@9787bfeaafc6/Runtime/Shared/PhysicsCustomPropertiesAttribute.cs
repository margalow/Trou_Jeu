using System;

namespace Unity.U2D.Physics
{
    /// <summary>
    /// Marks a concrete component type as offering properties the Custom Properties settings page can surface in its inspector.
    /// </summary>
    /// <remarks>
    /// Not inherited: a subclass needs its own attribute rather than picking one up from a base type, so the set of surfaced
    /// component types is always a deliberate list rather than whatever happens to derive from a particular base.
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PhysicsCustomPropertiesAttribute : Attribute
    {
    }
}
