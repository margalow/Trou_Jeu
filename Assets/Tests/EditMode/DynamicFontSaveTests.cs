using System;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEngine;

public class DynamicFontSaveTests
{
    private string folder;
    private TMP_FontAsset font;

    [SetUp]
    public void SetUp()
    {
        string name = "__FontSaveTest_" + Guid.NewGuid().ToString("N");
        AssetDatabase.CreateFolder("Assets", name);
        folder = "Assets/" + name;

        var source = AssetDatabase.LoadAssetAtPath<Font>(
            "Assets/TextMesh Pro/Fonts/LiberationSans.ttf");
        Assert.That(source, Is.Not.Null);
        font = TMP_FontAsset.CreateFontAsset(source);
        AssetDatabase.CreateAsset(font, folder + "/Font.asset");
        AssetDatabase.AddObjectToAsset(font.material, font);
        AssetDatabase.AddObjectToAsset(font.atlasTexture, font);
    }

    [TearDown]
    public void TearDown()
    {
        if (folder != null)
            AssetDatabase.DeleteAsset(folder);
    }

    [Test]
    public void SavingDynamicFontClearsCacheAndPreservesConfiguration()
    {
        Assert.That(font.TryAddCharacters("Score: 123"), Is.True);
        Assert.That(font.characterTable.Count, Is.GreaterThan(0));
        font.isMultiAtlasTexturesEnabled = true;
        var source = font.sourceFontFile;
        var material = font.material;
        var texture = font.atlasTexture;
        int atlasWidth = font.atlasWidth;
        string guid = AssetDatabase.AssetPathToGUID(folder + "/Font.asset");
        EditorUtility.SetDirty(font);

        AssetDatabase.SaveAssets();

        Assert.That(font.characterTable, Is.Empty);
        Assert.That(font.glyphTable, Is.Empty);
        Assert.That(font.atlasTexture.width, Is.EqualTo(1));
        Assert.That(font.atlasTexture.height, Is.EqualTo(1));
        Assert.That(font.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Dynamic));
        Assert.That(font.isMultiAtlasTexturesEnabled, Is.True);
        Assert.That(font.sourceFontFile, Is.EqualTo(source));
        Assert.That(font.material, Is.EqualTo(material));
        Assert.That(font.atlasTexture, Is.EqualTo(texture));
        Assert.That(font.atlasWidth, Is.EqualTo(atlasWidth));
        Assert.That(AssetDatabase.AssetPathToGUID(folder + "/Font.asset"), Is.EqualTo(guid));

        // Clearing the saved cache must not prevent runtime glyph generation.
        Assert.That(font.TryAddCharacters("New text"), Is.True);
        Assert.That(font.characterTable.Count, Is.GreaterThan(0));
        EditorUtility.SetDirty(font);
        AssetDatabase.SaveAssets();
        Assert.That(font.characterTable, Is.Empty);
    }

    [Test]
    public void SavingStaticFontPreservesBakedGlyphsAndTexture()
    {
        Assert.That(font.TryAddCharacters("Menu"), Is.True);
        font.atlasPopulationMode = AtlasPopulationMode.Static;
        int characters = font.characterTable.Count;
        int width = font.atlasTexture.width;
        EditorUtility.SetDirty(font);

        AssetDatabase.SaveAssets();

        Assert.That(font.characterTable.Count, Is.EqualTo(characters));
        Assert.That(font.atlasTexture.width, Is.EqualTo(width));
        Assert.That(font.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Static));
    }
}
