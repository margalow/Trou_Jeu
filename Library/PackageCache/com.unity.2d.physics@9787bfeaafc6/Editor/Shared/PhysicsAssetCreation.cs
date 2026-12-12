using System.IO;

using UnityEditor;
using UnityEngine;

namespace Unity.U2D.Physics.Editor
{
    // The one place a Make Asset button turns an in-memory instance into a file on disk.
    // A project-scoped save dialog confirms the name and the folder before anything is written, so cancelling leaves nothing behind.
    // The folder is remembered per project (under UserSettings, so it is neither shared with another project nor committed) and starts at Assets.
    internal static class PhysicsAssetCreation
    {
        // Asks where to save the supplied instance, writes it there, and highlights it in the Project window.
        // Returns true once the asset is on disk, and false when the user cancelled, in which case the instance is destroyed.
        // The caller assigns the saved asset to whatever slot it came from; assigning an unsaved instance leaves a reference that is dropped on serialization.
        public static bool SaveNewAsset(ScriptableObject asset, string defaultName)
        {
            var folder = State.instance.folder;

            // The dialog opens on a name that folder is not already using, numbered the way the editor numbers any duplicate.
            // Without this, duplicating an asset offers the source's own name back and the user has to rename it before the dialog will accept it.
            var suggestedName = Path.GetFileNameWithoutExtension(AssetDatabase.GenerateUniqueAssetPath($"{folder}/{defaultName}.{AssetExtension}"));

            string path;
            while (true)
            {
                path = EditorUtility.SaveFilePanelInProject(
                    L10n.Tr("Create Asset"),
                    suggestedName,
                    AssetExtension,
                    L10n.Tr("Choose a name and folder for the new asset."),
                    folder);

                if (string.IsNullOrEmpty(path))
                {
                    Object.DestroyImmediate(asset);
                    return false;
                }

                if (!AssetDatabase.AssetPathExists(path))
                    break;

                // Overwriting is refused outright, whatever the dialog's own replace prompt says.
                // Replacing an asset that is already in use retargets everything referencing it, and duplicating an asset over itself achieves nothing.
                EditorUtility.DisplayDialog(
                    L10n.Tr("Asset Already Exists"),
                    string.Format(L10n.Tr("'{0}' already exists and cannot be replaced.\n\nChoose a different name or folder."), Path.GetFileName(path)),
                    L10n.Tr("OK"));

                // Reopen where the user was, on a name that folder is free to take, so accepting the default now works.
                folder = FolderOf(path);
                suggestedName = Path.GetFileNameWithoutExtension(AssetDatabase.GenerateUniqueAssetPath(path));
            }

            // The instance arrives unnamed (CreateInstance leaves the name empty), and the main object's name must match the file name or Unity warns on every import consistency check.
            asset.name = Path.GetFileNameWithoutExtension(path);

            AssetDatabase.CreateAsset(asset, path);
            State.instance.folder = FolderOf(path);

            // Highlight rather than select: the button that got here lives in a component inspector, and selecting the new asset would replace what the user is looking at.
            EditorGUIUtility.PingObject(asset);
            return true;
        }

        // The folder part of a project-relative asset path, which always uses forward slashes.
        private static string FolderOf(string assetPath)
        {
            var slash = assetPath.LastIndexOf('/');
            return slash > 0 ? assetPath.Substring(0, slash) : DefaultFolder;
        }

        // The folder the dialog opens in until the user saves somewhere else.
        private const string DefaultFolder = "Assets";

        // Extension shared by every asset the package creates.
        private const string AssetExtension = "asset";

        // Remembers where the last asset was saved so the next Make Asset opens in the same place.
        // Stored per project and per user; a folder that has since been deleted or renamed falls back to Assets.
        [FilePath("UserSettings/PhysicsCore2D/AssetCreation.asset", FilePathAttribute.Location.ProjectFolder)]
        private sealed class State : ScriptableSingleton<State>
        {
            public string folder
            {
                get => AssetDatabase.IsValidFolder(m_Folder) ? m_Folder : DefaultFolder;
                set
                {
                    if (m_Folder == value)
                        return;

                    m_Folder = value;
                    Save(saveAsText: true);
                }
            }

            #region Internal

            [SerializeField] private string m_Folder = DefaultFolder;

            #endregion
        }
    }
}
