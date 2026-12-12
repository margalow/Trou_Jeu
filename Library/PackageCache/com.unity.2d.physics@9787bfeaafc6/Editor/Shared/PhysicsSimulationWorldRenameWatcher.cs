using Unity.U2D.Physics.Assets;
using UnityEditor;

namespace Unity.U2D.Physics.Editor
{
    // A live physics world takes its name from the Physics Simulation World asset that identifies it, so a readout of the live worlds names something the user can find in their project.
    // Renaming that asset does not raise its change signal, which is what the world otherwise re-reads its name on, so a rename alone would leave the live world holding the old name.
    // This watcher intercepts the rename and re-reads the names once it has gone through, at which point the asset reports its new one.
    internal class PhysicsSimulationWorldRenameWatcher : AssetModificationProcessor
    {
        private static AssetMoveResult OnWillMoveAsset(string sourcePath, string destinationPath)
        {
            if (AssetDatabase.LoadAssetAtPath<PhysicsSimulationWorld>(sourcePath) != null)
            {
                EditorApplication.delayCall += PhysicsWorldRegistry.RefreshWorldNames;

                // A Prefab open in Prefab Mode has its own worlds standing in for the renamed one, and they carry the same name.
                EditorApplication.delayCall += PhysicsPreviewWorlds.RefreshWorldNames;
            }

            return AssetMoveResult.DidNotMove;
        }
    }
}
