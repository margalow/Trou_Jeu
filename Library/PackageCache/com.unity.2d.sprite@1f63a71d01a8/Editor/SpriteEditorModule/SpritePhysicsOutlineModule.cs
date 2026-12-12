using System.Collections.Generic;

using UnityEditor.U2D.Sprites.SpriteEditorTool;
using UnityEngine;

using Object = UnityEngine.Object;

namespace UnityEditor.U2D.Sprites
{
    [RequireSpriteDataProvider(typeof(ISpritePhysicsOutlineDataProvider), typeof(ITextureDataProvider))]
    internal class SpritePhysicsOutlineModule : SpriteOutlineModule
    {
        // Simplification drift tolerance, in pixels, at the extremes of the detail slider.
        // Higher detail means a smaller allowed drift, so more points are kept.
        private const float kMaxSimplifyTolerance = 1.5f;
        private const float kMinSimplifyTolerance = 0.05f;

        // Box2D's linear slop in world units (metres): the tolerance the physics engine derives geometry distances from.
        // Baked here as a literal because the sprite package cannot depend on the physics package.
        private const float kBox2DLinearSlop = 0.005f;

        // The composer welds any two hull vertices closer than four times the linear slop when it builds a convex piece.
        // Vertices kept closer than that collapse the piece, so the composer rejects it.
        // The safety factor keeps a right-at-limit spacing above the weld distance after pixel-to-world rounding and cross-platform float differences.
        private const float kPolygonWeldSafetyFactor = 1.1f;
        private const float kPhysicsMinVertexSpacing = 4f * kBox2DLinearSlop * kPolygonWeldSafetyFactor;

        public SpritePhysicsOutlineModule(ISpriteEditor sem, IEventSystem ege, IUndoSystem us, IAssetDatabase ad, IGUIUtility gu, IShapeEditorFactory sef, ITexture2D outlineTexture)
            : base(sem, ege, us, ad, gu, sef, outlineTexture)
        {
            spriteEditorWindow = sem;
        }

        public override string moduleName
        {
            get { return "Custom Physics Outline"; }
        }

        private ISpriteEditor spriteEditorWindow
        {
            get; set;
        }

        protected override List<Vector2[]> GetAlternateOutlines(GUID spriteID)
        {
            var alternateOutlineProvider = spriteEditorWindow.GetDataProvider<ISpriteOutlineDataProvider>();
            return alternateOutlineProvider.GetOutlines(spriteID);
        }

        public override bool ApplyRevert(bool apply)
        {
            if (m_Outline != null)
            {
                if (apply)
                {
                    var dp = spriteEditorWindow.GetDataProvider<ISpritePhysicsOutlineDataProvider>();
                    for (int i = 0; i < m_Outline.Count; ++i)
                    {
                        dp.SetOutlines(m_Outline[i].spriteID, m_Outline[i].ToListVector());
                        dp.SetTessellationDetail(m_Outline[i].spriteID, m_Outline[i].tessellationDetail);
                    }
                }

                Object.DestroyImmediate(m_Outline);
                m_Outline = null;
            }

            return true;
        }

        // The alpha tolerance is a per-user preference, seeded from the shared default when the user has not saved one.
        protected override int alphaTolerance
        {
            get => SpriteOutlineModulePreference.physicsAlphaTolerance;
            set => SpriteOutlineModulePreference.physicsAlphaTolerance = value;
        }

        // Uses the physics-specific overlay panel (scope dropdown, compact layout) instead of the shared outline panel.
        protected override ISpriteOutlineToolPanel CreateToolPanel()
        {
            return SpritePhysicsOutlineToolOverlayPanel.GenerateFromUXML();
        }

        // Generates according to the panel's chosen scope rather than the base's selection-driven behaviour.
        // The bulk paths are a single undo step, so no confirmation dialog is needed.
        protected override void OnGenerateOutline(bool forceGenerate)
        {
            var panel = (SpritePhysicsOutlineToolOverlayPanel)m_SpriteOutlineToolElement;
            switch (panel.generateScope)
            {
                case SpritePhysicsOutlineToolOverlayPanel.GenerateScope.Selected:
                    GenerateSelected();
                    break;

                case SpritePhysicsOutlineToolOverlayPanel.GenerateScope.AllSkipExisting:
                    GenerateAll(false);
                    break;

                case SpritePhysicsOutlineToolOverlayPanel.GenerateScope.AllOverwrite:
                    GenerateAll(true);
                    break;
            }
        }

        protected override void LoadOutline()
        {
            m_Outline = ScriptableObject.CreateInstance<SpriteOutlineModel>();
            m_Outline.hideFlags = HideFlags.HideAndDontSave;
            var spriteDataProvider = spriteEditorWindow.GetDataProvider<ISpriteEditorDataProvider>();
            var outlineDataProvider = spriteEditorWindow.GetDataProvider<ISpritePhysicsOutlineDataProvider>();
            foreach (var rect in spriteDataProvider.GetSpriteRects())
            {
                var outlines = outlineDataProvider.GetOutlines(rect.spriteID);
                m_Outline.AddListVector2(rect.spriteID, outlines);

                var storedDetail = outlineDataProvider.GetTessellationDetail(rect.spriteID);

                // Keep the stored value as-is, including the -1 "no saved detail" sentinel, so an unset sprite is not pinned to a value.
                // Display and generation resolve the sentinel to the default detail; it is never baked into the sprite at load.
                m_Outline[m_Outline.Count - 1].SetTessellationDetailUnclamped(storedDetail);
            }
        }

        // Substitutes the default detail for the -1 "no saved detail" sentinel, so the slider shows the default instead of a clamped zero.
        protected override float GetDisplayTessellationDetail(GUID spriteID)
        {
            var detail = m_Outline[spriteID].tessellationDetail;
            return detail < 0f ? SpritePhysicsOutlineSettings.kDefaultOutlineDetail : detail;
        }

        // With no sprite selected, the slider and bulk generation use the default detail rather than zero.
        protected override float noSelectionTessellationDetail => SpritePhysicsOutlineSettings.kDefaultOutlineDetail;

        protected override void SetupShapeEditorOutline(SpriteRect spriteRect)
        {
            // Resolve the -1 "no saved detail" sentinel to the project default for generation, matching what the slider shows.
            var detail = GetDisplayTessellationDetail(spriteRect.spriteID);

            var holeDetection = ((SpritePhysicsOutlineToolOverlayPanel)m_SpriteOutlineToolElement).holeDetection;

            List<SpriteOutline> physicsOutlines;
            if (SpritePhysicsOutlineSettings.instance.useLegacyAlgorithm)
            {
                physicsOutlines = GenerateSpriteRectOutline(spriteRect.rect, detail, (byte)alphaTolerance, m_TextureDataProvider, m_SpriteOutlineToolElement.optimizeOutline, true, holeDetection);
            }
            else
            {
                physicsOutlines = GenerateSpriteRectPhysicsOutline(spriteRect.rect, detail, (byte)alphaTolerance, m_TextureDataProvider, pixelsPerUnit, holeDetection);
            }

            m_Outline[spriteRect.spriteID].spriteOutlines = physicsOutlines;
            spriteEditorWindow.SetDataModified();
        }

        // Pixels-per-unit of the sprite being edited, used to convert the physics floor from world units to pixels.
        private float pixelsPerUnit
        {
            get
            {
                var dataProvider = spriteEditorWindow.GetDataProvider<ISpriteEditorDataProvider>();
                return dataProvider != null ? dataProvider.pixelsPerUnit : 100f;
            }
        }

        // Generates a physics outline with the new sub-pixel algorithm.
        // The detail slider maps to a pixel drift tolerance, and the physics minimum chain-segment length is
        // converted from world units to pixels so the traced outline is valid to bake as a chain.
        private static List<SpriteOutline> GenerateSpriteRectPhysicsOutline(Rect rect, float detail, byte alphaLevel, ITextureDataProvider textureProvider, float pixelsPerUnit, bool holeDetection)
        {
            var outline = new List<SpriteOutline>();
            var texture = textureProvider.GetReadableTexture2D();
            if (texture == null)
                return outline;

            // A texture may be capped for max-size or NPOT reasons, so convert the rect into capped space and back.
            textureProvider.GetTextureActualWidthAndHeight(out var actualWidth, out var actualHeight);
            var scale = new Vector2(texture.width / (float)actualWidth, texture.height / (float)actualHeight);
            var spriteRect = rect;
            spriteRect.xMin *= scale.x;
            spriteRect.xMax *= scale.x;
            spriteRect.yMin *= scale.y;
            spriteRect.yMax *= scale.y;

            var detailTolerance = Mathf.Lerp(kMaxSimplifyTolerance, kMinSimplifyTolerance, Mathf.Clamp01(detail));

            // The floor is enforced in capped-texture pixels, and the cap can scale the two axes by different amounts.
            // Use the larger axis scale so the world-space minimum still holds on both axes after the points are converted back.
            var minEdgeLengthPixels = kPhysicsMinVertexSpacing * Mathf.Max(pixelsPerUnit, 1e-4f) * Mathf.Max(scale.x, scale.y);

            UnityEditor.Sprites.SpriteUtility.GeneratePhysicsOutline(texture, spriteRect, alphaLevel, detailTolerance, holeDetection, minEdgeLengthPixels, out var paths);

            var capRect = new Rect { size = rect.size };
            capRect.center = Vector2.zero;
            foreach (var path in paths)
            {
                var points = new SpriteOutline();
                foreach (var v in path)
                    points.Add(CapPointToRect(new Vector2(v.x / scale.x, v.y / scale.y), capRect));

                outline.Add(points);
            }

            return outline;
        }
    }
}
