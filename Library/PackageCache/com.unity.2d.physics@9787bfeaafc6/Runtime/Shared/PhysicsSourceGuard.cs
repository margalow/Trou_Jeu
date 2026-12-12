using System;

namespace Unity.U2D.Physics
{
    // The uniform guard for the component API's source/target pairs.
    // A source-gated property is one used only when a sibling *Source enum is in a particular mode.
    // For example, a Sprite reference is used only when the sprite source is Custom.
    // Assigning such a property in any other mode is a programming error that would otherwise be silently ignored.
    // This throws at the call site instead, naming the source to set first.
    // Reference properties exempt null, since clearing a reference is always valid.
    // It does NOT apply to a property that the "other" mode still uses.
    // The Auto pose/body sources fall back to their reference, so that reference is used in both modes and is left unguarded.
    internal static class PhysicsSourceGuard
    {
        // Throws when the current mode ignores the assigned value. 'inUsingMode' is true when the property IS in use (e.g. Source == PhysicsSimulation).
        // The names are used only to build the exception message.
        public static void Require(bool inUsingMode, string property, string source, string requiredMode)
        {
            if (inUsingMode)
                return;

            throw new InvalidOperationException(
                $"Cannot set '{property}' unless '{source}' is {requiredMode}: it is only used in that mode. Set '{source}' to {requiredMode} first.");
        }
    }
}
