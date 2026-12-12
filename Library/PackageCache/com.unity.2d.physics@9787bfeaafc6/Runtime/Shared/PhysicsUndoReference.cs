using UnityEngine;

namespace Unity.U2D.Physics
{
    // Swaps a reference to a deleted object for the object an undo restored in its place.
    // Undo brings a deleted script back as a new C# object with the same id, so a reference still holding the deleted one reads as null.
    // Unity only reloads the references of components that were part of the undo, so each component restores its own references before its undo rebuild.
    internal static class PhysicsUndoReference
    {
        // Replaces a deleted reference with the restored object that has its id, returning true when it did.
        // A reference that is live, unassigned, or whose object has not come back is left as it is, so a missing reference still shows as missing.
        internal static bool TryRestore<T>(ref T reference) where T : Object
        {
#if UNITY_EDITOR
            if (reference is null || reference != null)
                return false;

            if (UnityEditor.EditorUtility.EntityIdToObject(reference.GetEntityId()) is not T restored)
                return false;

            reference = restored;
            return true;
#else
            return false;
#endif
        }
    }
}
