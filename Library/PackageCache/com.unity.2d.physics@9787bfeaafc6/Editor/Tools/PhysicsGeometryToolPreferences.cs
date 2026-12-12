using Unity.Scripting.LifecycleManagement;

using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // The geometry-editing tool's visual settings, surfaced as an Edit > Preferences page (2D > PhysicsCore) and persisted in EditorPrefs.
    // The tool loads these on activation (PhysicsAreaGeometryTool.OnActivated calls LoadSettings); the page edits the same keys.
    // Changes apply live to an already-active tool.
    // The page also hosts "Play Mode Edit" (backed by PhysicsPlayModeEditPrefs), a global mask unrelated to the tool's own visual settings:
    // it controls which kinds of component inspectors, OnValidate, and the scene tools may author while the Editor is playing.
    // Each kind is opted into separately, since a pose or constraint write rewrites the whole body or joint; a simulation is never editable while playing.
    internal static partial class PhysicsGeometryToolPreferences
    {
        [SettingsProvider]
        internal static SettingsProvider CreateSettingsProvider()
        {
            return new SettingsProvider(SettingsPath, SettingsScope.User, Keywords)
            {
                activateHandler = (_, root) => BuildUI(root),
                deactivateHandler = () =>
                {
                    s_ConfirmSharedEditToggle = null;
                    ReleaseDrawOverride();
                }
            };
        }

        // Pushes the current confirmSharedEdit preference onto an already-open Preferences page's toggle.
        // Something outside this page (the shared-consent dialog's "don't ask again" checkbox) can change the
        // underlying preference; without this, an open page would only pick up the change when it next activates,
        // since BuildUI reads the preference into the toggle once, on activation.
        internal static void RefreshConfirmSharedEdit()
        {
            if (s_ConfirmSharedEditToggle == null)
                return;

            s_ConfirmSharedEditToggle.SetValueWithoutNotify(EditorPrefs.GetBool(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.confirmSharedEdit), true));
        }

        // Builds the UI Toolkit page.
        // Controls bind to a backing settings object loaded from EditorPrefs; each change persists immediately.
        // When the tool is active, changes also push onto the live tool so the scene updates.
        private static void BuildUI(VisualElement root)
        {
            // The scroll view below carries its own left padding, so the title matches it here rather than the root padding both of them.
            var title = new Label(L10n.Tr("Physics Core"));
            title.style.fontSize = 19;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginLeft = 15f;
            title.style.marginBottom = 12f;
            root.Add(title);

            // Scroll the settings so a small docked Preferences window can still reach every control and the Reset button.
            // The title stays pinned above the scroll view.
            var scroll = new ScrollView
            {
                style =
                {
                    flexGrow = 1
                }
            };

            // Carries the inspector-element class so every aligned field below shares one label column.
            // That class comes with the Editor's assumption that an inspector element is padded: foldout toggles get a -15px left margin to sit flush with the panel edge.
            // The padding supplies what the class assumes, so the arrows land in view and the fields stop short of the right edge.
            // It goes on the content container rather than the scroll view itself, which would inset the scrollbar along with the content.
            scroll.AddToClassList(InspectorElement.ussClassName);
            scroll.contentContainer.style.paddingLeft = 15f;
            scroll.contentContainer.style.paddingRight = 6f;
            root.Add(scroll);

            var settings = new PhysicsGeometryToolSettings();
            LoadSettings(settings);

            // Same aligned-field class regardless of a field's value type; kept as one local so every field below adds it identically.
            var alignedField = BaseField<System.Enum>.alignedFieldUssClassName;

            var lineColor = new ColorField(L10n.Tr("Line"))
            {
                value = settings.lineColor,
                tooltip = L10n.Tr("Color of the plain lines the tools draw between things.")
            };
            lineColor.AddToClassList(alignedField);
            var labelColor = new ColorField(L10n.Tr("Label"))
            {
                value = settings.labelColor,
                tooltip = L10n.Tr("Color of coordinate and value labels.")
            };
            labelColor.AddToClassList(alignedField);
            var labelBackgroundColor = new ColorField(L10n.Tr("Label Background"))
            {
                value = settings.labelBackgroundColor,
                tooltip = L10n.Tr("Color filled behind a label so it stays readable over the scene. Set the alpha to zero for no background.")
            };
            labelBackgroundColor.AddToClassList(alignedField);
            var handleIdleColor = new ColorField(L10n.Tr("Handle Idle"))
            {
                value = settings.handleIdleColor,
                tooltip = L10n.Tr("Color of a handle at rest.")
            };
            handleIdleColor.AddToClassList(alignedField);
            var handleHoverColor = new ColorField(L10n.Tr("Handle Hover"))
            {
                value = settings.handleHoverColor,
                tooltip = L10n.Tr("Color of the handle under the cursor.")
            };
            handleHoverColor.AddToClassList(alignedField);
            var centerColor = new ColorField(L10n.Tr("Center"))
            {
                value = settings.centerColor,
                tooltip = L10n.Tr("Color of the center/move-all handle, more muted than the idle handle color.")
            };
            centerColor.AddToClassList(alignedField);
            var anchorColor = new ColorField(L10n.Tr("Anchor"))
            {
                value = settings.anchorColor,
                tooltip = L10n.Tr("Color of anchor handles.")
            };
            anchorColor.AddToClassList(alignedField);
            var addColor = new ColorField(L10n.Tr("Add"))
            {
                value = settings.addColor,
                tooltip = L10n.Tr("Color of add-geometry handles.")
            };
            addColor.AddToClassList(alignedField);
            var deleteColor = new ColorField(L10n.Tr("Delete"))
            {
                value = settings.deleteColor,
                tooltip = L10n.Tr("Color of delete-geometry handles.")
            };
            deleteColor.AddToClassList(alignedField);
            var invalidColor = new ColorField(L10n.Tr("Invalid Edit"))
            {
                value = settings.invalidColor,
                tooltip = L10n.Tr("Color of a rejected or invalid edit.")
            };
            invalidColor.AddToClassList(alignedField);
            var lowerLimitColor = new ColorField(L10n.Tr("Lower Limit"))
            {
                value = settings.lowerLimitColor,
                tooltip = L10n.Tr("Color of a constraint's lower limit line.")
            };
            lowerLimitColor.AddToClassList(alignedField);
            var upperLimitColor = new ColorField(L10n.Tr("Upper Limit"))
            {
                value = settings.upperLimitColor,
                tooltip = L10n.Tr("Color of a constraint's upper limit line.")
            };
            upperLimitColor.AddToClassList(alignedField);
            var editFillColor = new ColorField(L10n.Tr("Edit Fill"))
            {
                value = settings.editFillColor,
                tooltip = L10n.Tr("Color of the filled range drawn while editing: the swept angle arc and the linear limit band. The alpha sets the fill; the outline draws opaque.")
            };
            editFillColor.AddToClassList(alignedField);
            var zeroReferenceColor = new ColorField(L10n.Tr("Zero Reference"))
            {
                value = settings.zeroReferenceColor,
                tooltip = L10n.Tr("Color of the dashed zero-reference line an angle is measured from.")
            };
            zeroReferenceColor.AddToClassList(alignedField);
            var currentAngleColor = new ColorField(L10n.Tr("Current Angle"))
            {
                value = settings.currentAngleColor,
                tooltip = L10n.Tr("Color of the solid line drawn out to the current angle's handle.")
            };
            currentAngleColor.AddToClassList(alignedField);
            var editingGizmoScale = new Slider(L10n.Tr("Editing Gizmo Scale"), MinEditingGizmoScale, MaxEditingGizmoScale)
            {
                value = settings.editingGizmoScale,
                showInputField = true,
                tooltip = L10n.Tr("Scales the angle lines, arcs and limit bands drawn when editing a pose, anchor or limit, independent of handle size.")
            };
            editingGizmoScale.AddToClassList(alignedField);
            var angleQuantize = new EnumField(L10n.Tr("Angle Quantize"), PhysicsAngleQuantizeStepExtensions.FromDegrees(settings.angleQuantizeDegrees))
            {
                tooltip = L10n.Tr("Rounds a dragged angle (a pose rotation, an anchor angle, a transformation angle) to this many degrees. Off leaves the drag at full precision.")
            };
            angleQuantize.AddToClassList(alignedField);
            var highlightStrength = new Slider(L10n.Tr("Highlight"), 0f, 1f)
            {
                value = settings.highlightStrength,
                showInputField = true,
                tooltip = L10n.Tr("How strongly the shape you are working with is highlighted, brightened from the color it already draws in. Zero leaves it unhighlighted.")
            };
            highlightStrength.AddToClassList(alignedField);
            var dimmingStrength = new Slider(L10n.Tr("Dimming"), 0f, 1f)
            {
                value = settings.dimmingStrength,
                showInputField = true,
                tooltip = L10n.Tr("How strongly a layer's shape fades when it is not selected or hovered, dimmed from the color it already draws in. One hides it entirely.")
            };
            dimmingStrength.AddToClassList(alignedField);
            var maxHandles = new SliderInt(L10n.Tr("Max Handles"), MinMaxHandles, MaxMaxHandles)
            {
                value = settings.maxHandles,
                showInputField = true,
                tooltip = L10n.Tr("Maximum vertex handles shown on dense geometry; the ones nearest the cursor are drawn.")
            };
            maxHandles.AddToClassList(alignedField);
            var handleScale = new Slider(L10n.Tr("Handle Size"), MinHandleScale, MaxHandleScale)
            {
                value = settings.handleScale,
                showInputField = true,
                tooltip = L10n.Tr("Scales the grab and draw size of editing handles.")
            };
            handleScale.AddToClassList(alignedField);
            var handleEdgeRange = new Slider(L10n.Tr("Handle Edge Range"), MinHandleEdgeRange, MaxHandleEdgeRange)
            {
                value = settings.handleEdgeRange,
                showInputField = true,
                tooltip = L10n.Tr("How far from a selected shape's edge the floating handles appear, as a multiple of the base handle size: the edge grip, and the add-vertex handle while Shift is held.")
            };
            handleEdgeRange.AddToClassList(alignedField);
            var labelSpace = new EnumField(L10n.Tr("Label Space"), settings.labelSpace)
            {
                tooltip = L10n.Tr("Show label coordinates in local or world space.")
            };
            labelSpace.AddToClassList(alignedField);
            var labelPrecision = new SliderInt(L10n.Tr("Label Precision"), MinLabelPrecision, MaxLabelPrecision)
            {
                value = settings.labelPrecision,
                showInputField = true,
                tooltip = L10n.Tr("Maximum decimal digits in labels; trailing zeros are trimmed.")
            };
            labelPrecision.AddToClassList(alignedField);
            var labelMode = new EnumField(L10n.Tr("Show Labels"), settings.labelMode)
            {
                tooltip = L10n.Tr("When to draw coordinate and value labels: never, for every handle, or only the handle you are interacting with.")
            };
            labelMode.AddToClassList(alignedField);
            var autoEditToggle = new Toggle(L10n.Tr("Edit on Selection"))
            {
                value = settings.autoEdit,
                tooltip = L10n.Tr("Automatically enter the Area or Constraint editing tool as soon as one is selected on the GameObject itself, not on any of its children. A GameObject with both enters the Area tool, which takes priority. The Pose tool is never entered automatically, since nearly every pose carries an area and would otherwise take over the selection of an ordinary GameObject.")
            };
            autoEditToggle.AddToClassList(alignedField);
            var hierarchySelection = new EnumFlagsField(L10n.Tr("Hierarchy Selection"), PhysicsEditorSelection.hierarchySelection)
            {
                tooltip = L10n.Tr("What selecting a GameObject draws: the physics objects of components on the selected GameObject, on its children, both, or nothing.")
            };
            hierarchySelection.AddToClassList(alignedField);
            var confirmSharedEdit = new Toggle(L10n.Tr("Confirm Scene Asset Edit"))
            {
                value = settings.confirmSharedEdit,
                tooltip = L10n.Tr("Ask before the scene editing tools edit geometry stored in a shared asset. Inspector editing never asks, but always shows a notice that the asset is shared.")
            };
            confirmSharedEdit.AddToClassList(alignedField);
            s_ConfirmSharedEditToggle = confirmSharedEdit;
            var editShapeSelection = new EnumField(L10n.Tr("Edit Shape Selection"), settings.editShapeSelection)
            {
                tooltip = L10n.Tr("How clicking a drawn shape selects layers to edit: Single picks one, cycling through stacked shapes on repeated clicks; Multiple selects every layer under the cursor.")
            };
            editShapeSelection.AddToClassList(alignedField);
            var localGeometryEdit = new EnumField(L10n.Tr("Local Geometry Target"), settings.localGeometryEdit)
            {
                tooltip = L10n.Tr("What the position and rotation handle writes to for geometry stored on the component itself: the geometry, or the area's Transformation.")
            };
            localGeometryEdit.AddToClassList(alignedField);
            var assetGeometryEdit = new EnumField(L10n.Tr("Asset Geometry Target"), settings.assetGeometryEdit)
            {
                tooltip = L10n.Tr("What the position and rotation handle writes to for geometry coming from a shared asset: the geometry, or the area's Transformation. Transformation keeps the drag off the asset.")
            };
            assetGeometryEdit.AddToClassList(alignedField);
            var geometryDisplay = new EnumField(L10n.Tr("Geometry Display"), PhysicsInspectorPrefs.geometryDisplay)
            {
                tooltip = L10n.Tr("How the panel beneath an assigned Geometry Asset is presented: Off (hidden), View (read-only), or Edit (editing the asset inline).")
            };
            geometryDisplay.AddToClassList(alignedField);
            var definitionDisplay = new EnumField(L10n.Tr("Definition Display"), PhysicsInspectorPrefs.definitionDisplay)
            {
                tooltip = L10n.Tr("How the panel beneath an assigned Definition Asset (including an area's override assets) is presented: Off (hidden), View (read-only), or Edit (editing the asset inline).")
            };
            definitionDisplay.AddToClassList(alignedField);
            var playModeEdit = new EnumFlagsField(L10n.Tr("Play Mode Edit"), PhysicsPlayModeEditPrefs.playModeEditTargets)
            {
                tooltip = L10n.Tr("Which components you can edit while in Play Mode, in the Inspector and with the scene tools.")
            };
            playModeEdit.AddToClassList(alignedField);

            // One warning for the two kinds whose live write carries a real risk, shown while either is chosen.
            // An area needs none: rebuilding its shapes leaves the body and the joints alone.
            var playModeWarning = new HelpBox(L10n.Tr("Editing a Pose or Constraint in Play Mode rewrites the whole component, which can make the simulation unstable."), HelpBoxMessageType.Warning);
            PhysicsComponentEditor.ApplyHelpBoxPanelStyle(playModeWarning);

            // Tight above, loose below, so the box reads as belonging to the field it sits under rather than to the one after it.
            playModeWarning.style.marginTop = 2f;
            playModeWarning.style.marginBottom = 8f;

            // Indent the box to start under the VALUE column, matching Play Mode Edit's own field rather than spanning under the labels too.
            // The aligned-field label width is computed by Unity at layout time (it depends on the widest label sharing the class, and on window width), so it is read
            // off Play Mode Edit's own label rather than hard-coded, and re-read on every layout change so a window resize keeps the two in step.
            var playModeEditLabel = playModeEdit.Q<Label>(className: BaseField<System.Enum>.labelUssClassName);
            if (playModeEditLabel != null)
            {
                void SyncWarningIndent() => playModeWarning.style.marginLeft = playModeEditLabel.resolvedStyle.width;
                playModeEditLabel.RegisterCallback<GeometryChangedEvent>(_ => SyncWarningIndent());
                SyncWarningIndent();
            }

            var reset = new Button(ResetControls)
            {
                text = L10n.Tr("Reset Preferences"),
                tooltip = L10n.Tr("Reset all Physics Core editor preferences (tool settings, inspector layout) to their defaults.")
            };
            reset.style.marginTop = 18f;

            lineColor.RegisterValueChangedCallback(e =>
            {
                settings.lineColor = e.newValue;
                Apply(settings);
            });
            labelColor.RegisterValueChangedCallback(e =>
            {
                settings.labelColor = e.newValue;
                Apply(settings);
            });
            labelBackgroundColor.RegisterValueChangedCallback(e =>
            {
                settings.labelBackgroundColor = e.newValue;
                Apply(settings);
            });
            handleIdleColor.RegisterValueChangedCallback(e =>
            {
                settings.handleIdleColor = e.newValue;
                Apply(settings);
            });
            handleHoverColor.RegisterValueChangedCallback(e =>
            {
                settings.handleHoverColor = e.newValue;
                Apply(settings);
            });
            centerColor.RegisterValueChangedCallback(e =>
            {
                settings.centerColor = e.newValue;
                Apply(settings);
            });
            anchorColor.RegisterValueChangedCallback(e =>
            {
                settings.anchorColor = e.newValue;
                Apply(settings);
            });
            addColor.RegisterValueChangedCallback(e =>
            {
                settings.addColor = e.newValue;
                Apply(settings);
            });
            deleteColor.RegisterValueChangedCallback(e =>
            {
                settings.deleteColor = e.newValue;
                Apply(settings);
            });
            invalidColor.RegisterValueChangedCallback(e =>
            {
                settings.invalidColor = e.newValue;
                Apply(settings);
            });
            lowerLimitColor.RegisterValueChangedCallback(e =>
            {
                settings.lowerLimitColor = e.newValue;
                Apply(settings);
            });
            upperLimitColor.RegisterValueChangedCallback(e =>
            {
                settings.upperLimitColor = e.newValue;
                Apply(settings);
            });
            editFillColor.RegisterValueChangedCallback(e =>
            {
                settings.editFillColor = e.newValue;
                Apply(settings);
            });
            zeroReferenceColor.RegisterValueChangedCallback(e =>
            {
                settings.zeroReferenceColor = e.newValue;
                Apply(settings);
            });
            currentAngleColor.RegisterValueChangedCallback(e =>
            {
                settings.currentAngleColor = e.newValue;
                Apply(settings);
            });
            editingGizmoScale.RegisterValueChangedCallback(e =>
            {
                settings.editingGizmoScale = e.newValue;
                Apply(settings);
            });
            angleQuantize.RegisterValueChangedCallback(e =>
            {
                settings.angleQuantizeDegrees = ((PhysicsAngleQuantizeStep)e.newValue).ToDegrees();
                Apply(settings);
            });
            highlightStrength.RegisterValueChangedCallback(e =>
            {
                settings.highlightStrength = e.newValue;
                Apply(settings);
            });
            dimmingStrength.RegisterValueChangedCallback(e =>
            {
                settings.dimmingStrength = e.newValue;
                Apply(settings);
            });
            maxHandles.RegisterValueChangedCallback(e =>
            {
                settings.maxHandles = e.newValue;
                Apply(settings);
            });
            handleScale.RegisterValueChangedCallback(e =>
            {
                settings.handleScale = e.newValue;
                Apply(settings);
            });
            handleEdgeRange.RegisterValueChangedCallback(e =>
            {
                settings.handleEdgeRange = e.newValue;
                Apply(settings);
            });
            labelSpace.RegisterValueChangedCallback(e =>
            {
                settings.labelSpace = (PhysicsSceneLabelSpace)e.newValue;
                Apply(settings);
            });
            labelPrecision.RegisterValueChangedCallback(e =>
            {
                settings.labelPrecision = e.newValue;
                Apply(settings);
            });
            labelMode.RegisterValueChangedCallback(e =>
            {
                settings.labelMode = (PhysicsSceneLabelMode)e.newValue;
                Apply(settings);
            });
            autoEditToggle.RegisterValueChangedCallback(e =>
            {
                settings.autoEdit = e.newValue;
                Apply(settings);
            });
            confirmSharedEdit.RegisterValueChangedCallback(e =>
            {
                settings.confirmSharedEdit = e.newValue;
                Apply(settings);
            });
            editShapeSelection.RegisterValueChangedCallback(e =>
            {
                settings.editShapeSelection = (PhysicsGeometryEditSelection)e.newValue;
                Apply(settings);
            });
            localGeometryEdit.RegisterValueChangedCallback(e =>
            {
                settings.localGeometryEdit = (PhysicsGeometryEditTarget)e.newValue;
                Apply(settings);
            });
            assetGeometryEdit.RegisterValueChangedCallback(e =>
            {
                settings.assetGeometryEdit = (PhysicsGeometryEditTarget)e.newValue;
                Apply(settings);
            });
            hierarchySelection.RegisterValueChangedCallback(e => PhysicsEditorSelection.hierarchySelection = (PhysicsEditorSelection.HierarchySelection)e.newValue);
            geometryDisplay.RegisterValueChangedCallback(e => PhysicsInspectorPrefs.geometryDisplay = (AssetPanelDisplay)e.newValue);
            definitionDisplay.RegisterValueChangedCallback(e => PhysicsInspectorPrefs.definitionDisplay = (AssetPanelDisplay)e.newValue);
            playModeEdit.RegisterValueChangedCallback(e =>
            {
                PhysicsPlayModeEditPrefs.playModeEditTargets = (PhysicsPlayModeEditPrefs.PlayModeEditTargets)e.newValue;
                RefreshPlayModeWarning();
                SceneView.RepaintAll();
            });

            var labels = new Foldout
            {
                text = L10n.Tr("Labels"),
                value = EditorPrefs.GetBool(LabelsExpandedKey, false)
            };
            PhysicsComponentEditor.SetFoldoutTooltip(labels, L10n.Tr("How coordinate and value labels are shown while editing."));
            labels.RegisterValueChangedCallback(e => EditorPrefs.SetBool(LabelsExpandedKey, e.newValue));
            labels.Add(labelMode);
            labels.Add(labelSpace);
            labels.Add(labelPrecision);

            var colors = new Foldout
            {
                text = L10n.Tr("Colors"),
                value = EditorPrefs.GetBool(ColorsExpandedKey, false)
            };
            PhysicsComponentEditor.SetFoldoutTooltip(colors, L10n.Tr("Colors used by the editing handles and overlays."));
            colors.RegisterValueChangedCallback(e => EditorPrefs.SetBool(ColorsExpandedKey, e.newValue));
            // GEOMETRY: the authored geometry mirrored in the edit world.
            colors.Add(MakeColorHeader("Geometry"));
            colors.Add(invalidColor);

            // CONSTRAINT: the limit lines drawn for a constraint's lower/upper range.
            colors.Add(MakeColorHeader("Constraint"));
            colors.Add(lowerLimitColor);
            colors.Add(upperLimitColor);

            // HANDLE: the interactive grips.
            colors.Add(MakeColorHeader("Handle"));
            colors.Add(handleIdleColor);
            colors.Add(handleHoverColor);
            colors.Add(centerColor);
            colors.Add(anchorColor);
            colors.Add(addColor);
            colors.Add(deleteColor);

            // Text and connective lines drawn over the scene.
            colors.Add(MakeColorHeader("Labels & Lines"));
            colors.Add(labelColor);
            colors.Add(labelBackgroundColor);
            colors.Add(lineColor);
            colors.Add(zeroReferenceColor);
            colors.Add(currentAngleColor);
            colors.Add(editFillColor);

            var drawOverride = BuildDrawOverrideFoldout();

            scroll.Add(confirmSharedEdit);
            scroll.Add(autoEditToggle);
            scroll.Add(hierarchySelection);
            scroll.Add(editShapeSelection);
            scroll.Add(playModeEdit);
            scroll.Add(playModeWarning);
            scroll.Add(localGeometryEdit);
            scroll.Add(assetGeometryEdit);
            scroll.Add(geometryDisplay);
            scroll.Add(definitionDisplay);
            scroll.Add(highlightStrength);
            scroll.Add(dimmingStrength);
            scroll.Add(maxHandles);
            scroll.Add(handleScale);
            scroll.Add(handleEdgeRange);
            scroll.Add(editingGizmoScale);
            scroll.Add(angleQuantize);
            scroll.Add(labels);
            scroll.Add(colors);
            scroll.Add(drawOverride);
            scroll.Add(reset);

            RefreshPlayModeWarning();

            // Show the play-mode warning only while a Pose or Constraint is chosen, so the risk is stated where the choice is made rather than on the page at all times.
            void RefreshPlayModeWarning()
            {
                var risky = PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose | PhysicsPlayModeEditPrefs.PlayModeEditTargets.Constraint;
                var targets = (PhysicsPlayModeEditPrefs.PlayModeEditTargets)playModeEdit.value;
                playModeWarning.style.display = (targets & risky) != 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            // The single reset for every preference this package's editors persist.
            // Covers the tool visual settings, the inspector foldout layout, the shared-asset edit consent and the draw override.
            // Clears the stored keys, then refreshes the controls to the restored defaults (their value-changed callbacks re-persist and live-apply them).
            void ResetControls()
            {
                if (!EditorUtility.DisplayDialog(
                        L10n.Tr("Reset Preferences"),
                        L10n.Tr("Reset all Physics Core editor preferences to their defaults? This action cannot be undone."),
                        L10n.Tr("Reset"),
                        L10n.Tr("Cancel")))
                    return;

                ResetPrefs();
                PhysicsInspectorPrefs.ResetFoldouts();
                PhysicsInspectorPrefs.ResetPreviewPanels();
                PhysicsAreaGeometryTool.ResetSharedConsent();
                PhysicsConstraintAnchorTool.ResetSharedConsent();
                ResetDrawOverride();

                lineColor.value = DefaultLineColor;
                labelColor.value = DefaultLabelColor;
                labelBackgroundColor.value = DefaultLabelBackgroundColor;
                handleIdleColor.value = DefaultHandleIdleColor;
                handleHoverColor.value = DefaultHandleHoverColor;
                centerColor.value = DefaultCenterColor;
                anchorColor.value = DefaultHandleIdleColor;
                addColor.value = DefaultAddColor;
                deleteColor.value = DefaultDeleteColor;
                invalidColor.value = DefaultInvalidEditColor;
                lowerLimitColor.value = DefaultLowerLimitColor;
                upperLimitColor.value = DefaultUpperLimitColor;
                editFillColor.value = DefaultEditFillColor;
                zeroReferenceColor.value = DefaultZeroReferenceColor;
                currentAngleColor.value = DefaultCurrentAngleColor;
                editingGizmoScale.value = DefaultEditingGizmoScale;
                angleQuantize.value = PhysicsAngleQuantizeStepExtensions.FromDegrees(DefaultAngleQuantizeDegrees);
                highlightStrength.value = DefaultHighlightStrength;
                dimmingStrength.value = DefaultDimmingStrength;
                maxHandles.value = DefaultMaxHandles;
                handleScale.value = DefaultHandleScale;
                handleEdgeRange.value = DefaultHandleEdgeRange;
                labelSpace.value = PhysicsSceneLabelSpace.Local;
                labelPrecision.value = DefaultLabelPrecision;
                labelMode.value = PhysicsSceneLabelMode.Selected;
                autoEditToggle.value = DefaultAutoEdit;
                hierarchySelection.value = PhysicsEditorSelection.HierarchySelection.Everything;
                confirmSharedEdit.value = true;
                editShapeSelection.value = DefaultEditShapeSelection;
                localGeometryEdit.value = DefaultGeometryEdit;
                assetGeometryEdit.value = DefaultGeometryEdit;
                playModeEdit.value = PhysicsPlayModeEditPrefs.PlayModeEditTargets.None;
                geometryDisplay.value = AssetPanelDisplay.View;
                definitionDisplay.value = AssetPanelDisplay.View;
            }
        }

        // Persists the edited settings, then live-applies to the tool if it is active so the scene updates immediately.
        // When the tool is inactive the values just persist and are loaded on its next activation.
        private static void Apply(IPhysicsGeometryToolSettings settings)
        {
            SaveSettings(settings);

            if (PhysicsAreaGeometryTool.activeSettings != null)
            {
                LoadSettings(PhysicsAreaGeometryTool.activeSettings);

                // Colors and highlight strength feed the persistent proxy colors, which are only rewritten on a hover change; force a rewrite so the edit shows immediately.
                if (PhysicsAreaGeometryTool.activeSettings is PhysicsAreaGeometryTool areaTool)
                    areaTool.MarkProxyColorsStale();

                SceneView.RepaintAll();
            }

            if (PhysicsConstraintAnchorTool.activeSettings != null)
            {
                LoadSettings(PhysicsConstraintAnchorTool.activeSettings);
                SceneView.RepaintAll();
            }

            if (PhysicsPoseTool.activeSettings != null)
            {
                LoadSettings(PhysicsPoseTool.activeSettings);
                SceneView.RepaintAll();
            }
        }

        // Whether selecting a physics component enters its editing tool straight away.
        // Read on its own rather than through LoadSettings, since the selection handler needs this one value and nothing else (see PhysicsAutoEdit).
        internal static bool autoEdit
            => EditorPrefs.GetBool(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.autoEdit), DefaultAutoEdit);

        // Loads persisted settings into the given object.
        // Called by the tool on activation so its handle colors/label mode are populated even if the preferences page is never opened.
        internal static void LoadSettings(IPhysicsGeometryToolSettings s)
        {
            s.autoEdit = EditorPrefs.GetBool(PrefsPrefix + nameof(s.autoEdit), DefaultAutoEdit);
            s.confirmSharedEdit = EditorPrefs.GetBool(PrefsPrefix + nameof(s.confirmSharedEdit), true);
            s.localGeometryEdit = (PhysicsGeometryEditTarget)EditorPrefs.GetInt(PrefsPrefix + nameof(s.localGeometryEdit), (int)DefaultGeometryEdit);
            s.assetGeometryEdit = (PhysicsGeometryEditTarget)EditorPrefs.GetInt(PrefsPrefix + nameof(s.assetGeometryEdit), (int)DefaultGeometryEdit);
            s.editShapeSelection = (PhysicsGeometryEditSelection)EditorPrefs.GetInt(PrefsPrefix + nameof(s.editShapeSelection), (int)DefaultEditShapeSelection);
            s.handleScale = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.handleScale), DefaultHandleScale);
            s.maxHandles = EditorPrefs.GetInt(PrefsPrefix + nameof(s.maxHandles), DefaultMaxHandles);
            s.editingGizmoScale = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.editingGizmoScale), DefaultEditingGizmoScale);
            s.angleQuantizeDegrees = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.angleQuantizeDegrees), DefaultAngleQuantizeDegrees);
            s.handleEdgeRange = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.handleEdgeRange), DefaultHandleEdgeRange);
            s.highlightStrength = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.highlightStrength), DefaultHighlightStrength);
            s.dimmingStrength = EditorPrefs.GetFloat(PrefsPrefix + nameof(s.dimmingStrength), DefaultDimmingStrength);
            s.labelMode = (PhysicsSceneLabelMode)EditorPrefs.GetInt(PrefsPrefix + nameof(s.labelMode), (int)PhysicsSceneLabelMode.Selected);
            s.labelSpace = (PhysicsSceneLabelSpace)EditorPrefs.GetInt(PrefsPrefix + nameof(s.labelSpace), (int)PhysicsSceneLabelSpace.Local);
            s.labelPrecision = EditorPrefs.GetInt(PrefsPrefix + nameof(s.labelPrecision), DefaultLabelPrecision);
            s.labelColor = GetColor(nameof(s.labelColor), DefaultLabelColor);
            s.labelBackgroundColor = GetColor(nameof(s.labelBackgroundColor), DefaultLabelBackgroundColor);
            s.lineColor = GetColor(nameof(s.lineColor), DefaultLineColor);
            s.handleIdleColor = GetColor(nameof(s.handleIdleColor), DefaultHandleIdleColor);
            s.centerColor = GetColor(nameof(s.centerColor), DefaultCenterColor);
            // Anchor color defaults to the (already loaded) handle color when the user has not set one.
            s.anchorColor = GetColor(nameof(s.anchorColor), s.handleIdleColor);
            s.handleHoverColor = GetColor(nameof(s.handleHoverColor), DefaultHandleHoverColor);
            s.addColor = GetColor(nameof(s.addColor), DefaultAddColor);
            s.deleteColor = GetColor(nameof(s.deleteColor), DefaultDeleteColor);
            s.invalidColor = GetColor(nameof(s.invalidColor), DefaultInvalidEditColor);
            s.lowerLimitColor = GetColor(nameof(s.lowerLimitColor), DefaultLowerLimitColor);
            s.upperLimitColor = GetColor(nameof(s.upperLimitColor), DefaultUpperLimitColor);
            s.editFillColor = GetColor(nameof(s.editFillColor), DefaultEditFillColor);
            s.zeroReferenceColor = GetColor(nameof(s.zeroReferenceColor), DefaultZeroReferenceColor);
            s.currentAngleColor = GetColor(nameof(s.currentAngleColor), DefaultCurrentAngleColor);
        }

        internal static void SaveSettings(IPhysicsGeometryToolSettings s)
        {
            EditorPrefs.SetBool(PrefsPrefix + nameof(s.autoEdit), s.autoEdit);
            EditorPrefs.SetBool(PrefsPrefix + nameof(s.confirmSharedEdit), s.confirmSharedEdit);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.localGeometryEdit), (int)s.localGeometryEdit);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.assetGeometryEdit), (int)s.assetGeometryEdit);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.editShapeSelection), (int)s.editShapeSelection);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.handleScale), s.handleScale);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.maxHandles), s.maxHandles);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.editingGizmoScale), s.editingGizmoScale);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.angleQuantizeDegrees), s.angleQuantizeDegrees);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.handleEdgeRange), s.handleEdgeRange);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.highlightStrength), s.highlightStrength);
            EditorPrefs.SetFloat(PrefsPrefix + nameof(s.dimmingStrength), s.dimmingStrength);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.labelMode), (int)s.labelMode);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.labelSpace), (int)s.labelSpace);
            EditorPrefs.SetInt(PrefsPrefix + nameof(s.labelPrecision), s.labelPrecision);
            SetColor(nameof(s.labelColor), s.labelColor);
            SetColor(nameof(s.labelBackgroundColor), s.labelBackgroundColor);
            SetColor(nameof(s.lineColor), s.lineColor);
            SetColor(nameof(s.handleIdleColor), s.handleIdleColor);
            SetColor(nameof(s.centerColor), s.centerColor);
            SetColor(nameof(s.anchorColor), s.anchorColor);
            SetColor(nameof(s.handleHoverColor), s.handleHoverColor);
            SetColor(nameof(s.addColor), s.addColor);
            SetColor(nameof(s.deleteColor), s.deleteColor);
            SetColor(nameof(s.invalidColor), s.invalidColor);
            SetColor(nameof(s.lowerLimitColor), s.lowerLimitColor);
            SetColor(nameof(s.upperLimitColor), s.upperLimitColor);
            SetColor(nameof(s.editFillColor), s.editFillColor);
            SetColor(nameof(s.zeroReferenceColor), s.zeroReferenceColor);
            SetColor(nameof(s.currentAngleColor), s.currentAngleColor);
        }

        // Deletes every persisted tool setting so the next load reads defaults.
        // Called by the page's reset button (ResetControls), which also resets the inspector layout and shared-asset edit consent.
        private static void ResetPrefs()
        {
            EditorPrefs.DeleteKey(ColorsExpandedKey);
            EditorPrefs.DeleteKey(LabelsExpandedKey);
            EditorPrefs.DeleteKey(DrawOverrideExpandedKey);
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.autoEdit));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.confirmSharedEdit));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.localGeometryEdit));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.assetGeometryEdit));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.editShapeSelection));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.handleScale));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.maxHandles));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.editingGizmoScale));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.angleQuantizeDegrees));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.handleEdgeRange));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.highlightStrength));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.dimmingStrength));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.labelMode));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.labelSpace));
            EditorPrefs.DeleteKey(PrefsPrefix + nameof(IPhysicsGeometryToolSettings.labelPrecision));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.labelColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.labelBackgroundColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.lineColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.handleIdleColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.centerColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.anchorColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.handleHoverColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.addColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.deleteColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.invalidColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.lowerLimitColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.upperLimitColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.editFillColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.zeroReferenceColor));
            DeleteColor(nameof(IPhysicsGeometryToolSettings.currentAngleColor));
        }

        // A small bold section header inside the Colors foldout, grouping the GEOMETRY, CONSTRAINT, HANDLE, and annotation colors.
        private static Label MakeColorHeader(string text)
        {
            var header = new Label(L10n.Tr(text));
            header.style.unityFontStyleAndWeight = FontStyle.Bold;
            header.style.marginTop = 12f;
            header.style.marginBottom = 2f;

            return header;
        }

        private static void DeleteColor(string key)
        {
            var k = PrefsPrefix + key;
            EditorPrefs.DeleteKey(k + "_r");
            EditorPrefs.DeleteKey(k + "_g");
            EditorPrefs.DeleteKey(k + "_b");
            EditorPrefs.DeleteKey(k + "_a");
        }

        private static Color GetColor(string key, Color fallback)
        {
            var k = PrefsPrefix + key;
            return new Color(
                EditorPrefs.GetFloat(k + "_r", fallback.r),
                EditorPrefs.GetFloat(k + "_g", fallback.g),
                EditorPrefs.GetFloat(k + "_b", fallback.b),
                EditorPrefs.GetFloat(k + "_a", fallback.a));
        }

        private static void SetColor(string key, Color color)
        {
            var k = PrefsPrefix + key;
            EditorPrefs.SetFloat(k + "_r", color.r);
            EditorPrefs.SetFloat(k + "_g", color.g);
            EditorPrefs.SetFloat(k + "_b", color.b);
            EditorPrefs.SetFloat(k + "_a", color.a);
        }

        #region Internal

        // Preferences tree path.
        // The "2D" group already exists (Grid Brush / Tile Palette register under it the same way); this adds a sibling "PhysicsCore" page.
        // User scope: per-user editor prefs, not project.
        private const string SettingsPath = "Preferences/2D/Physics Core";

        // EditorPrefs keys (one per setting; colors expand to four float sub-keys).
        private const string PrefsPrefix = "Unity.U2D.Physics.Editor.GeometryTool.";

        // EditorPrefs keys for the foldout open/closed states (UI state only, not tool settings).
        private const string ColorsExpandedKey = PrefsPrefix + "ColorsExpanded";
        private const string LabelsExpandedKey = PrefsPrefix + "LabelsExpanded";

        // Live reference to the confirmSharedEdit toggle while the Preferences page is open; null otherwise.
        // Lets RefreshConfirmSharedEdit push an external change onto the page without waiting for it to reactivate.
        [AutoStaticsCleanup] private static Toggle s_ConfirmSharedEditToggle;

        // Transformation by default: a center drag then leaves the authored geometry alone, which matters most for geometry shared through an asset.
        private const PhysicsGeometryEditTarget DefaultGeometryEdit = PhysicsGeometryEditTarget.Transformation;

        // Single by default: one layer's handles at a time keeps overlapping geometry unambiguous, and a repeat click reaches anything stacked beneath.
        private const PhysicsGeometryEditSelection DefaultEditShapeSelection = PhysicsGeometryEditSelection.Single;

        // Handle Size slider range and default (a multiplier on the base handle grab/draw size).
        private const float MinHandleScale = 0.5f;
        private const float MaxHandleScale = 4f;
        private const float DefaultHandleScale = 1f;

        // Max Handles slider range and default (cap on the active contour's handles in dense mode).
        private const int MinMaxHandles = 16;
        private const int MaxMaxHandles = 512;
        private const int DefaultMaxHandles = 256;

        // Editing Gizmo Scale slider range and default (a multiplier on the angle-line length of the frame element, the limit arcs and the limit bands).
        private const float MinEditingGizmoScale = 0.5f;
        private const float MaxEditingGizmoScale = 4f;
        private const float DefaultEditingGizmoScale = 1f;

        // Angle Quantize default: fine enough for precise authoring without being a bare, unquantized drag.
        private const float DefaultAngleQuantizeDegrees = 0.1f;

        // Handle Edge Range slider range and default (a multiplier on the base handle size giving how far from an edge the floating handles show: the edge grip, and the add-vertex handle under Shift).
        private const float MinHandleEdgeRange = 0.1f;
        private const float MaxHandleEdgeRange = 2f;
        internal const float DefaultHandleEdgeRange = 0.5f;

        // Highlight runs the full 0 to 1, so the default sits at the midpoint.
        private const float DefaultHighlightStrength = 0.5f;

        // Dimming defaults deep: unselected layers recede to a quiet trace that never competes with the layer under edit, while the brightness floor keeps them findable.
        private const float DefaultDimmingStrength = 0.75f;

        // Off by default: entering an editing tool on every selection surprises more than it saves, so the tool is entered deliberately.
        private const bool DefaultAutoEdit = false;

        // Label Precision slider range and default (maximum decimal digits in labels; trailing zeros are trimmed).
        private const int MinLabelPrecision = 1;
        private const int MaxLabelPrecision = 5;
        private const int DefaultLabelPrecision = 2;
        private static readonly Color DefaultLabelColor = Color.bisque;

        // A dark, mostly-opaque plate so a light label reads over any scene content behind it.
        private static readonly Color DefaultLabelBackgroundColor = new(0f, 0f, 0f, 0.6f);
        private static readonly Color DefaultLineColor = Color.gray4;
        private static readonly Color DefaultHandleIdleColor = Color.white;
        private static readonly Color DefaultHandleHoverColor = Color.yellow;

        // The center/move-all handle default: a muted gray so the shape's center recedes behind its (white) vertices and edges.
        private static readonly Color DefaultCenterColor = new(0.5f, 0.5f, 0.5f, 0.85f);
        private static readonly Color DefaultAddColor = Color.white;
        private static readonly Color DefaultDeleteColor = Color.indianRed;
        private static readonly Color DefaultInvalidEditColor = Color.orangeRed;
        private static readonly Color DefaultLowerLimitColor = Color.limeGreen;
        private static readonly Color DefaultUpperLimitColor = Color.magenta;

        // The edit fill defaults to the line gray at a low alpha, so the fill reads as a tint and its opaque rim as the stronger edge.
        private static readonly Color DefaultEditFillColor = new(Color.gray4.r, Color.gray4.g, Color.gray4.b, 0.15f);

        // A quiet gray for the zero reference, so the construction line recedes behind the solid current-angle line.
        private static readonly Color DefaultZeroReferenceColor = Color.gray4;
        private static readonly Color DefaultCurrentAngleColor = Color.white;

        // Search keywords so the page surfaces from the Preferences search box.
        private static readonly string[] Keywords = { "Physics", "Geometry", "Color", "Colour", "Show Labels", "Label Space", "Label Precision", "Label", "Line", "Invalid Edit", "Highlight", "Dimming", "Handle Idle", "Handle Hover", "Center", "Anchor", "Add", "Delete", "Lower Limit", "Upper Limit", "Editing Gizmo Scale", "Gizmo", "Angle Quantize", "Handle Edge Range", "Edit Fill", "Zero Reference", "Current Angle", "Handle Size", "Max Handles", "Confirm Scene Asset Edit", "Edit Shape Selection", "Play Mode Edit", "Play Mode", "Constraint", "Pose", "Area", "Edit on Selection", "Hierarchy Selection", "Selected", "Children", "Label Background", "Asset Editing", "Geometry Display", "Definition Display", "Local Geometry Target", "Asset Geometry Target", "Transformation", "Draw Override", "Override", "Draw Options", "Draw Fill", "Draw Thickness", "Draw Colors", "Draw Target", "Draw Filter", "Contact", "Hide With Gizmos" };

        #endregion
    }
}
