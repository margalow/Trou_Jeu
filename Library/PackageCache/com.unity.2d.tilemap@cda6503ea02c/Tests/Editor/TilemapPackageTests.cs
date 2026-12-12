using System.IO;
using NUnit.Framework;
using UnityEditor.Tilemaps;
using UnityEngine;

namespace UnityEditor.U2D.Tilemap.Editor.PackageTests
{
    internal class TilemapPackageEditorTests
    {
        [Test]
        public void GridPaintPaletteWindow_IsLoadedFromDll()
        {
            Assert.That(typeof(GridPaintPaletteWindow).Assembly.FullName, Contains.Substring("Unity.2D.Tilemap.Editor"));
        }

        [Test]
        public void PaletteWindowIcons_UsePointFilteringAndAreUncompressed()
        {
            const string iconsFolder = "Packages/com.unity.2d.tilemap/Editor/Icons";
            var iconFiles = Directory.GetFiles(Path.GetFullPath(iconsFolder), "*.png", SearchOption.TopDirectoryOnly);
            Assert.That(iconFiles, Is.Not.Empty, "Expected to find icon files under " + iconsFolder);

            foreach (var iconFile in iconFiles)
            {
                var assetPath = iconsFolder + "/" + Path.GetFileName(iconFile);
                var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                Assert.That(importer, Is.Not.Null, "Missing TextureImporter for " + assetPath);
                Assert.That(importer.filterMode, Is.EqualTo(FilterMode.Point), assetPath + " should use point filtering so it renders crisp alongside the other palette icons");
                Assert.That(importer.textureCompression, Is.EqualTo(TextureImporterCompression.Uncompressed), assetPath + " should be uncompressed to avoid blurry compression artifacts");
            }
        }
    }
}
