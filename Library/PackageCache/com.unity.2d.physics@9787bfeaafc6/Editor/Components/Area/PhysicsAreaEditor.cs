using System;
using System.Reflection;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    // One editor for all single-primitive area components (Circle/Capsule/Polygon/Segment).
    // Each concrete type exposes a `Geometry` field that resolves generically via FindProperty.
    [CustomEditor(typeof(PhysicsArea), editorForChildClasses: true)]
    [CanEditMultipleObjects]
    internal class PhysicsAreaEditor : PhysicsPoseProviderEditor
    {
        // An area is editable during play when the user opts in: rebuilding its shapes leaves the body and the solver's cached state alone.
        protected override PhysicsPlayModeEditPrefs.PlayModeEditTargets playModeEditTarget => PhysicsPlayModeEditPrefs.PlayModeEditTargets.Area;

        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            var area = target as PhysicsArea;
            if (area == null)
                return;

            if (!ThrottleInfo(deltaTime))
                return;

            // Shape count applies to every area kind (1 for a primitive, many for an outline); the bound field shows it under Info.
            m_ShapeCount = area.shapeCount;

            ReadCallbackCounts(area);
        }

        // Copy the area's callback counters into the fields the Info foldout binds to.
        // Called on every post-simulate and again whenever the inspector is built, so a paused Editor (where no simulation runs) still shows the counts reached so far instead of zeroes.
        private void ReadCallbackCounts(PhysicsArea area)
        {
            m_ContactBegin = area.contactBegin;
            m_ContactEnd = area.contactEnd;
            m_TriggerBegin = area.triggerBegin;
            m_TriggerEnd = area.triggerEnd;
            m_PreContact = area.preContact;
            m_PreContinuous = area.preContinuous;
            m_ContactFilter = area.contactFilter;
        }

        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            // A multi-edit spanning different simulations cannot be edited in the scene; say so at the very top.
            AppendMultiWorldNotice(root);

            // Warning panel: shown when the area is active but has no shapes.
            // Placed at the top so the user sees it immediately without scrolling.
            // Uses the same rounded-rect border style as the package's other inline panels.
            // The cause is worked out from the area's state so it names the real one (no pose, missing sprite outline, bad scale, ...).
            // Stays live in play and refreshes on the area's shape events and its EnabledChanged signal (no polling).
            var area = (PhysicsArea)target;
            var shapeHelp = new HelpBox(string.Empty, HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(shapeHelp);
            shapeHelp.style.marginTop = 4;
            shapeHelp.style.marginBottom = 8;
            root.Add(shapeHelp);

            // Warning panel for the one cause the user can fix from here: the area searches for its own pose and found none.
            // Kept separate from the box above because it carries an action, and because only this cause has one.
            var addPoseHelp = CreateAddPoseBox(L10n.Tr("This Physics Area will have no effect without a Physics Pose."), () =>
            {
                // Adds to every selected area's GameObject, skipping any that already resolved a pose (a shared parent means one add can satisfy several).
                // Apply re-resolves the search straight away, the same call the Refresh Pose button makes, so the area finds the new pose without waiting for a reimport.
                foreach (var t in targets)
                {
                    if (t is not PhysicsArea selected || !selected.needsPoseOnThisGameObject)
                        continue;

                    Undo.AddComponent<PhysicsPose>(selected.gameObject);
                    selected.Apply();
                }

                RepaintAllViews();
            });
            root.Add(addPoseHelp);

            // The surfaced custom properties, first of the sections but below the warnings, which have to stay at the very top to be seen.
            AppendCustomPropertiesSection(root);

            // Pose dependency foldout, kept first so the owning-pose wiring reads before the authoring content.
            // The pose-provider base supplies the shared Pose section (Source + Auto/Custom reference + Refresh).
            // Keep its resolved-pose refresh so shape events below can re-read it after a rebuild.
            var syncResolvedPose = BuildPoseSection(root);

            // Geometry foldout (overridable: the dynamic area replaces this with a Shape Type dropdown).
            // The Transformation sub-foldout is appended as the last content inside it, so placement sits with the geometry it applies to.
            // An area with no geometry section (an external subclass that adds no geometry) falls back to a top-level Transformation foldout.
            var geometryContent = BuildGeometrySection(root);
            AppendTransformation(geometryContent ?? root);

            // Auto-draw a subclass's own serialized fields.
            // A field-only custom area (one that adds fields to PhysicsArea) needs no editor of its own and still gets every inspector goody.
            BuildSubclassFields(root);

            // Definition foldout: the Definition Asset slot, then override slots (asset assigned) or the flattened local definition (no asset).
            var definitionProp = serializedObject.FindProperty(nameof(PhysicsArea.m_DefinitionAsset));
            var definitionFoldout = CreateSection("Definition", L10n.Tr("Definition"), defaultExpanded: false);
            root.Add(definitionFoldout);
            var definitionContent = AddLockable(definitionFoldout);

            var definitionField = AddAssetSlot(definitionContent, definitionProp, L10n.Tr("Definition Asset"), makeLocalOverride: MakeDefinitionLocal, makeAssetOverride: MakeDefinitionAsset,
                makeAssetTooltip: L10n.Tr("Create a shared asset from this local definition, with any Contact and Material overrides folded in, and use it so it can be shared between components."));
            var config = new VisualElement();
            definitionContent.Add(config);
            RebuildConfig(config, definitionProp);
            definitionField.TrackPropertyValue(definitionProp, _ => RebuildConfig(config, definitionProp));

            // Callbacks: top-level section.
            // How shape callbacks are dispatched: raw to a target (Shapes), area-centric to a target (Area), or this component's own area-centric UnityEvents (Events).
            // The callback Info hints render at the very bottom of the inspector (never mid-section), so they are collected here and added to root last.
            var callbacksSection = BuildEventsSection(root);

            // User Data: top-level section.
            var userDataSection = BuildUserDataSection(root, serializedObject.FindProperty(nameof(PhysicsArea.m_UserData)));

            // Live info: the final top-level section (not lockable so it stays readable during play).
            m_InfoFoldout = CreateSection("Info", L10n.Tr("Info"), defaultExpanded: false);

            // Callbacks: how many times each callback method was actually dispatched to a valid receiver, Play mode only.
            // A sub-foldout, placed before the flat fields below so every foldout (this one, and Handle inserted at index 0 further down) groups at the top.
            // Only the pair matching the definition's trigger state is shown, mirroring the events pair in the Callbacks section.
            var callbackCounts = CreateSection("InfoCallbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
            GreyFoldoutHeader(callbackCounts);

            var contactCounts = new VisualElement();
            AddInfoField(contactCounts, nameof(m_ContactBegin)).tooltip = L10n.Tr("How many times a contact-begin callback was dispatched to a valid receiver this session.");
            AddInfoField(contactCounts, nameof(m_ContactEnd)).tooltip = L10n.Tr("How many times a contact-end callback was dispatched to a valid receiver this session.");
            callbackCounts.Add(contactCounts);

            var triggerCounts = new VisualElement();
            AddInfoField(triggerCounts, nameof(m_TriggerBegin)).tooltip = L10n.Tr("How many times a trigger-begin callback was dispatched to a valid receiver this session.");
            AddInfoField(triggerCounts, nameof(m_TriggerEnd)).tooltip = L10n.Tr("How many times a trigger-end callback was dispatched to a valid receiver this session.");
            callbackCounts.Add(triggerCounts);

            // Pre-contact and pre-continuous only fire for non-trigger contacts and have no Events form, so the pair hides alongside the contact pair and in Events mode.
            var preCounts = new VisualElement();
            AddInfoField(preCounts, nameof(m_PreContact)).tooltip = L10n.Tr("How many times a pre-contact callback was dispatched to a valid receiver this session.");
            AddInfoField(preCounts, nameof(m_PreContinuous)).tooltip = L10n.Tr("How many times a pre-continuous callback was dispatched to a valid receiver this session.");
            callbackCounts.Add(preCounts);

            // Contact filtering runs for triggers and non-triggers alike, so it sits outside the pairs above and shows whenever callbacks can be dispatched at all.
            var filterCounts = new VisualElement();
            AddInfoField(filterCounts, nameof(m_ContactFilter)).tooltip = L10n.Tr("How many times a contact filter callback was dispatched to a valid receiver this session.");
            callbackCounts.Add(filterCounts);

            m_InfoFoldout.Add(callbackCounts);

            // Hide the whole foldout when callbacks are Off (nothing can be counted); otherwise show only the pair matching the definition's trigger state.
            // A source change, definition edit, or asset swap flips what is relevant.
            void RefreshCallbackCountVisibility()
            {
                var a = target as PhysicsArea;
                var off = a == null || a.callbackSource == PhysicsArea.CallbackSourceType.Off;
                callbackCounts.style.display = off ? DisplayStyle.None : DisplayStyle.Flex;
                if (off)
                    return;

                var isTrigger = a.activeDefinition.isTrigger;
                triggerCounts.style.display = isTrigger ? DisplayStyle.Flex : DisplayStyle.None;
                contactCounts.style.display = isTrigger ? DisplayStyle.None : DisplayStyle.Flex;
                preCounts.style.display = !isTrigger && a.callbackSource != PhysicsArea.CallbackSourceType.Events ? DisplayStyle.Flex : DisplayStyle.None;

                // Contact filtering has no Events form either, but it is not tied to the trigger state.
                filterCounts.style.display = a.callbackSource != PhysicsArea.CallbackSourceType.Events ? DisplayStyle.Flex : DisplayStyle.None;
            }

            RefreshCallbackCountVisibility();
            callbackCounts.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsArea.m_CallbackSource)), _ => RefreshCallbackCountVisibility());
            callbackCounts.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsArea.m_Definition)), _ => RefreshCallbackCountVisibility());
            callbackCounts.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsArea.m_DefinitionAsset)), _ => RefreshCallbackCountVisibility());

            // Shape Count applies to every area (1 for a primitive, many for an outline); kept last among the flat fields.
            m_ShapeCount = ((PhysicsArea)target).shapeCount;
            ReadCallbackCounts((PhysicsArea)target);
            AddInfoField(m_InfoFoldout, nameof(m_ShapeCount));

            root.Add(m_InfoFoldout);

            // Single-shape areas (the primitives) surface their one shape's handle; multi-shape areas (contour/sprite) have no single handle.
            Action refreshHandleInfo = null;
            if (area.producesSingleShape)
                refreshHandleInfo = AddHandleInfo(m_InfoFoldout, () => area.shape.isValid, () => area.shape.physicsHandle);

            // Shows the "no shapes" help box only when the area is diagnosably empty, and hides it otherwise.
            void RefreshShapeWarning()
            {
                // Only warn when there is an actual diagnosis: an area contributing to a composite has no shapes by design, so its reason is null and no box shows.
                var empty = area != null && area.isActiveAndEnabled && !area.hasShapes;
                var reason = empty ? PhysicsComponentDiagnostics.DescribeNoShapeReason(area) : null;
                var show = !string.IsNullOrEmpty(reason);
                shapeHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (show)
                    shapeHelp.text = reason;

                // The two boxes are mutually exclusive: the reason above is null for the missing-pose case so this one owns it.
                addPoseHelp.style.display = empty && area.needsPoseOnThisGameObject ? DisplayStyle.Flex : DisplayStyle.None;
            }

            // Deferred so a rebuild (destroy then recreate) settles to its final shape state before reading the count and warning.
            // The bound Shape Count field picks up m_ShapeCount on its next poll, keeping the count live during geometry edits and in play.
            void OnShapeChanged(PhysicsArea _) => shapeHelp.schedule.Execute(() =>
            {
                if (area != null)
                    m_ShapeCount = area.shapeCount;
                RefreshShapeWarning();
                refreshHandleInfo?.Invoke();
                syncResolvedPose();
            });

            // Enabling/disabling raises no shape event when there were no shapes.
            // Refresh on EnabledChanged instead; it fires from OnEnable/OnDisable and covers both the component and GameObject toggles.
            void OnAreaEnabledChanged() => OnShapeChanged(area);
            shapeHelp.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                area.ShapeCreated += OnShapeChanged;
                area.ShapeDestroyed += OnShapeChanged;
                area.EnabledChanged += OnAreaEnabledChanged;
                RefreshShapeWarning();
                refreshHandleInfo?.Invoke();
            });
            shapeHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                area.ShapeCreated -= OnShapeChanged;
                area.ShapeDestroyed -= OnShapeChanged;
                area.EnabledChanged -= OnAreaEnabledChanged;
            });

            // Switching between Auto and Custom, or assigning a pose by hand, changes which of the two boxes applies.
            // Neither raises a shape event while the area has no shapes, so track the two properties directly.
            shapeHelp.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsPoseProvider.m_Source)), _ => RefreshShapeWarning());
            shapeHelp.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsPoseProvider.m_Pose)), _ => RefreshShapeWarning());
            // Info panel at the bottom: shown only when this area's pose is driven by a composite (a valid, intended state, not a problem, so Info not the Warning above).
            // The shared box names the owning composite, identical to the one on the pose itself, so the relationship reads the same from either side.
            var compositeIngestionHelp = CompositeDrivenNote.Create(out var refreshDrivenNote);
            root.Add(compositeIngestionHelp);

            void RefreshCompositeIngestionHelp()
            {
                // The condition: this area's pose is referenced by a composite AND this area can actually contribute to it.
                // An area that cannot contribute to a composer gets the warning above instead, so it must not also show this note (or hide its sections).
                var contributes = area != null && area.contributesToOwningComposite;
                refreshDrivenNote(contributes ? area.resolvedPose : null);

                // Reduce noise when this area contributes to a composite: it builds no shapes of its own, so Definition (the composite supplies it), Callbacks (events fire on the composite), and User Data (rides on shapes it never creates) all have no effect and are hidden.
                // Geometry, Transformation and the pose source stay: they are the actual contribution and the navigation aid.
                var configDisplay = contributes ? DisplayStyle.None : DisplayStyle.Flex;
                definitionFoldout.style.display = configDisplay;
                callbacksSection.style.display = configDisplay;
                userDataSection.style.display = configDisplay;
            }

            // The same shape events driving the warning above also cover a pose swap into/out of Composite Mode (it rebuilds the shape either way).
            void OnAreaShapeChangedForIngestion(PhysicsArea _) => RefreshCompositeIngestionHelp();
            compositeIngestionHelp.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                area.ShapeCreated += OnAreaShapeChangedForIngestion;
                area.ShapeDestroyed += OnAreaShapeChangedForIngestion;
                RefreshCompositeIngestionHelp();
            });
            compositeIngestionHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                area.ShapeCreated -= OnAreaShapeChangedForIngestion;
                area.ShapeDestroyed -= OnAreaShapeChangedForIngestion;
            });

            // Post-build hook: lets a subclass sync state that depends on fields built above.
            // Example: the dynamic editor toggles Scale Geometry Radius once it exists.
            OnInspectorBuilt();

            ApplyPlayModeLock();

            return root;
        }

        // Geometry foldout: the Geometry Asset slot, then the flattened local geometry (no asset) or nothing (asset assigned; Select navigates to it).
        // Dynamic/outline stubs have no single Geometry field, so the foldout is skipped.
        // The dynamic area overrides this method entirely to add a Shape Type dropdown that selects the active geometry and asset.
        protected virtual VisualElement BuildGeometrySection(VisualElement root)
        {
            var geometryProp = serializedObject.FindProperty(PhysicsArea.GeometryAssetFieldName);
            var localGeometryProp = serializedObject.FindProperty(PhysicsArea.GeometryFieldName);
            if (geometryProp == null || localGeometryProp == null)
                return null;

            var geometryFoldout = CreateSection("Geometry", L10n.Tr(((PhysicsArea)target).areaSectionTitle), defaultExpanded: true);
            root.Add(geometryFoldout);
            var geometryContent = AddLockable(geometryFoldout);

            var geometryField = AddAssetSlot(geometryContent, geometryProp, L10n.Tr("Geometry Asset"), PhysicsArea.GeometryFieldName, isGeometryAsset: true);

            var geometryChild = new VisualElement();
            geometryContent.Add(geometryChild);
            RebuildGeometryPanel(geometryChild, geometryProp, PhysicsArea.GeometryFieldName);
            geometryField.TrackPropertyValue(geometryProp, _ => RebuildGeometryPanel(geometryChild, geometryProp, PhysicsArea.GeometryFieldName));

            return geometryContent;
        }

        // Transformation sub-foldout, appended as the last content inside the Geometry section: the compound placement applied on top of the GameObject hierarchy (offset position and rotation, uniform scale, and Scale Radius).
        // Placing it with the geometry keeps the placement beside what it transforms and drops one top-level foldout.
        // The struct leaves are flattened rather than drawn as a struct PropertyField, so their value column lines up with the rest of the inspector.
        // Scale Radius is shown only for radius-bearing geometry; the dynamic primitive editor refines that per active shape type (see its OnInspectorBuilt).
        protected virtual void AppendTransformation(VisualElement container)
        {
            var transformationProp = serializedObject.FindProperty(nameof(PhysicsArea.m_Transformation));
            if (transformationProp == null)
                return;

            var foldout = CreateSection("Transformation", L10n.Tr("Transformation"), defaultExpanded: false);
            container.Add(foldout);
            var content = AddLockable(foldout);

            // Offset position and rotation.
            AddStructFields(content, transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Transform)));

            // Uniform scale, applied on top of the GameObject scale.
            content.Add(new PropertyField(transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_Scale)), L10n.Tr("Scale"))
            {
                tooltip = L10n.Tr("The uniform local scale applied to this area's geometry, on top of the GameObject scale.")
            });

            // Scale Radius, hidden for geometry that has no radius.
            m_TransformationScaleRadiusField = new PropertyField(transformationProp.FindPropertyRelative(nameof(PhysicsCompoundTransform.m_ScaleRadius)), L10n.Tr("Scale Radius"))
            {
                tooltip = L10n.Tr("Whether Scale (and the GameObject scale) also scales the geometry's radius. When off, the radius keeps its authored size.")
            };
            m_TransformationScaleRadiusField.style.display = ((PhysicsArea)target).usesScaleRadius ? DisplayStyle.Flex : DisplayStyle.None;
            content.Add(m_TransformationScaleRadiusField);
        }

        // Geometry inline panel: the local geometry the area builds its shape from, either the component's own (no asset) or the assigned asset's.
        // Both show the same local values, so Make Asset and Make Local never change the numbers shown; the Geometry Display preference decides how an asset's are shown.
        protected void RebuildGeometryPanel(VisualElement container, SerializedProperty assetProp, string localPath)
        {
            container.Clear();

            if (assetProp.hasMultipleDifferentValues)
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            // A broken reference has no meaningful geometry to preview: the runtime builds nothing from it, and the local geometry it hides is not in effect.
            // Hide the panel entirely rather than show an empty or misleading box; the slot's warning icon already flags the problem.
            if (IsBrokenAssetReference(assetProp))
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            // How an assigned asset's panel shows is the Geometry Display preference; Select on the slot always reaches the asset.
            var asset = assetProp.objectReferenceValue;
            var display = PhysicsInspectorPrefs.geometryDisplay;
            if (asset != null && display == AssetPanelDisplay.Off)
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            if (asset != null && display == AssetPanelDisplay.Edit)
                container.Add(CreateSharedAssetEditNote());

            // Fields go in an inner element so disabling it (View mode) grays the fields without dimming the panel border.
            var inner = new VisualElement();
            container.Add(inner);

            // The fields are bound explicitly after building.
            // On an in-place rebuild (the asset reference changed) the new fields attach to an already-bound tree, which does not auto-bind them, so without this they render blank until the inspector is recreated.
            if (asset == null)
            {
                AddStructFields(inner, serializedObject.FindProperty(localPath));
                inner.Bind(serializedObject);
            }
            else
            {
                // The asset's local geometry, bound to the asset itself so an Edit-mode write lands there and either mode follows the asset as it changes.
                var assetObject = new SerializedObject(asset);
                AddStructFields(inner, assetObject.FindProperty(PhysicsAssetBase.ValueFieldName));
                inner.Bind(assetObject);

                if (display == AssetPanelDisplay.View)
                    inner.SetEnabled(false);
            }

            ApplyInlinePanelStyle(container, show: true);
        }

        // Draw the serialized fields a user's own area subclass adds, with no editor file required.
        // Renders fields from types outside the package assembly in a Geometry foldout, with default labels and play-mode locking.
        // Package area fields are all declared in the package assembly, so they are excluded (the hand-built sections above already place them).
        // A custom editor that overrides BuildGeometrySection owns the area-specific UI and opts out.
        // This avoids double-drawing the dynamic area's fields under its Shape Type dropdown.
        protected virtual void BuildSubclassFields(VisualElement root)
        {
            // Opt out when this editor type takes over the geometry section itself.
            var buildGeometry = GetType().GetMethod(nameof(BuildGeometrySection), BindingFlags.Instance | BindingFlags.NonPublic);
            if (buildGeometry != null && buildGeometry.DeclaringType != typeof(PhysicsAreaEditor))
                return;

            // The area names its own subclass fields under the geometry section (e.g. "Circle").
            // The shared helper draws them only when the subclass actually adds fields outside the package assembly.
            BuildExternalSubclassFields(root, "Geometry", L10n.Tr(((PhysicsArea)target).areaSectionTitle), defaultExpanded: true);
        }

        // Called once after the whole inspector is built.
        // Base does nothing; subclasses override.
        protected virtual void OnInspectorBuilt() { }

        // Callbacks foldout: the Callback Source enum, then either the explicit Callback Target slot (Shapes / Areas) or the contact/trigger UnityEvents (Events).
        // Area and Events also show the Areas Only toggle; Shapes and Area show an Info hint when the assigned target implements none of the relevant interfaces.
        // The alternatives are built once and toggled by style.display from a TrackPropertyValue on the source (never re-Bind inside the callback).
        // The Info hints sit beside the properties they describe, inside this foldout, so a note and the field it is about read together.
        private Foldout BuildEventsSection(VisualElement parent)
        {
            var eventsFoldout = CreateSection("Callbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
            parent.Add(eventsFoldout);

            var content = AddLockable(eventsFoldout);

            var sourceProp = serializedObject.FindProperty(nameof(PhysicsArea.m_CallbackSource));
            content.Add(new PropertyField(sourceProp, L10n.Tr("Callback Source"))
            {
                tooltip = L10n.Tr("How physics callbacks are delivered: none at all (Off), area-centric callbacks to a target (Area), raw engine callbacks to a target (Shapes), or this component's own area-centric events (Events).")
            });

            // Shapes / Areas: the explicit target object that implements the callback interfaces itself.
            var customTarget = new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.m_CallbackTarget)), L10n.Tr("Callback Target"))
            {
                tooltip = L10n.Tr("The object that receives physics callbacks. It implements the PhysicsCallbacks interfaces (Shapes) or the PhysicsAreaCallbacks interfaces (Area).")
            };
            content.Add(customTarget);

            // Areas Only: fire area callbacks only when both sides resolve to an area (Areas and Events modes).
            var areasOnly = new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.m_AreasOnly)), L10n.Tr("Areas Only"))
            {
                tooltip = L10n.Tr("Deliver callbacks only when the other shape is also an area. When off, callbacks still fire for non-area shapes and the other area reference is null.")
            };
            content.Add(areasOnly);

            // Events: the contact/trigger UnityEvents this component invokes when it is the callback target.
            // Contact and trigger events are mutually exclusive: a shape is a trigger or it is not, so only the matching pair is shown.
            var events = new VisualElement();

            var contactEvents = new VisualElement();
            contactEvents.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.onContactBegin))));
            contactEvents.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.onContactEnd))));
            events.Add(contactEvents);

            var triggerEvents = new VisualElement();
            triggerEvents.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.onTriggerBegin))));
            triggerEvents.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsArea.onTriggerEnd))));
            events.Add(triggerEvents);

            content.Add(events);

            // Info hint: for each callback kind this area's definition enables, the assigned target implements none of the interfaces that kind is delivered through, so it silently receives nothing.
            // Modeled on the pose's Transform Write hint: an Info box that surfaces a silent no-op rather than letting the user wonder why callbacks never arrive.
            // Sits under the Callback Target field it is about, rather than at the foot of the inspector.
            var targetProp = serializedObject.FindProperty(nameof(PhysicsArea.m_CallbackTarget));
            var targetHint = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(targetHint);
            targetHint.style.marginTop = 6;
            content.Insert(content.IndexOf(customTarget) + 1, targetHint);

            // Info hint: the callback is set up but this area's definition means the engine never produces it, either because the matching flag is off or because a trigger ignores pre-contact entirely.
            // Contact events need this area's Contact Events on (either shape in a pair is enough); trigger events need this area's Trigger Events on (and the visitor's, which cannot be known here).
            // Kept in this section rather than beside those definition flags: the problem is that callbacks never arrive, which is what the reader is looking at here.
            var flagHint = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(flagHint);
            flagHint.style.marginTop = 6;
            content.Add(flagHint);

            // Show the trigger events when the effective definition is a trigger, the contact events otherwise.
            void UpdateEventVisibility()
            {
                var isTrigger = target is PhysicsArea area && area.activeDefinition.isTrigger;
                triggerEvents.style.display = isTrigger ? DisplayStyle.Flex : DisplayStyle.None;
                contactEvents.style.display = isTrigger ? DisplayStyle.None : DisplayStyle.Flex;

                // Both hints read the definition's flags, so the same edit that flips the event pair can also flip which kinds each of them has something to say about.
                RefreshCallbackTargetHint();
                RefreshFlagHint();
            }

            // Dropping a GameObject onto the target field lets Unity pick any MonoBehaviour on it, often a physics component sitting alongside, which never handles callbacks itself.
            // Swap such a pick for the first component on that GameObject that is not ours and implements what the current mode needs, or clear it when there is none.
            void ResolvePickedTarget()
            {
                if (targetProp.hasMultipleDifferentValues || sourceProp.hasMultipleDifferentValues)
                    return;

                if (targetProp.objectReferenceValue is not MonoBehaviour picked)
                    return;

                var source = (PhysicsArea.CallbackSourceType)sourceProp.enumValueIndex;
                var resolved = ResolvePickedCallbackTarget(picked, candidate => ImplementsAnyCallbackKind(candidate, source));

                if (ReferenceEquals(resolved, picked))
                    return;

                targetProp.objectReferenceValue = resolved;
                serializedObject.ApplyModifiedProperties();
            }

            // Show one line per callback kind (Contact, Trigger, Pre Contact) whose definition flag is on but that the assigned Callback Target implements none of the matching interface(s) for.
            // An empty target field with one of those sources gets its own line instead, since nothing can be delivered anywhere.
            // Only Shapes and Area sources have an explicit target to check; Events mode is covered separately by RefreshFlagHint below.
            void RefreshCallbackTargetHint()
            {
                var text = string.Empty;
                if (target is PhysicsArea area && !targetProp.hasMultipleDifferentValues && !sourceProp.hasMultipleDifferentValues)
                {
                    var source = (PhysicsArea.CallbackSourceType)sourceProp.enumValueIndex;
                    if (source == PhysicsArea.CallbackSourceType.Shapes || source == PhysicsArea.CallbackSourceType.Area)
                    {
                        if (targetProp.objectReferenceValue is MonoBehaviour callbackTarget)
                        {
                            var definition = area.activeDefinition;

                            foreach (var kind in k_CallbackKinds)
                            {
                                if (!IsRelevant(kind, definition.isTrigger) || !IsEnabled(kind, definition) || Implements(kind, callbackTarget, source))
                                    continue;

                                text += (text.Length > 0 ? "\n" : string.Empty) + MissingImplementationMessage(kind, source);
                            }
                        }
                        else
                        {
                            text = string.Format(L10n.Tr("Callback Source is {0}, but no Callback Target is assigned, so no callbacks are delivered."), source);
                        }
                    }
                }

                var show = text.Length > 0;
                targetHint.text = text;
                targetHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(eventsFoldout, nameof(targetHint), show ? HelpBoxMessageType.Info : null);
            }

            // Every reason a callback the user has set up will not arrive, one line each, whichever source is in use.
            // Events mode reports the visible event pair's own flag, since the receiver there is this component's UnityEvents rather than an interface to check.
            // Shapes and Area modes report each kind whose interface the assigned Callback Target implements but whose definition flag is off.
            // Both also report Pre Contact Callbacks left on for a trigger, which ignores them.
            void RefreshFlagHint()
            {
                var text = string.Empty;
                if (target is PhysicsArea area && !sourceProp.hasMultipleDifferentValues)
                {
                    var source = (PhysicsArea.CallbackSourceType)sourceProp.enumValueIndex;
                    var definition = area.activeDefinition;

                    // A trigger ignores pre-contact and pre-continuous entirely, so the flag costs performance for nothing and no amount of implementing the interfaces will help.
                    if (source != PhysicsArea.CallbackSourceType.Off && definition.isTrigger && definition.preContactCallbacks)
                        text = L10n.Tr("Pre Contact Callbacks are enabled, but a trigger ignores them, so no pre-contact or pre-continuous callback will fire.");

                    if (source == PhysicsArea.CallbackSourceType.Events)
                    {
                        if (definition.isTrigger && !definition.triggerEvents)
                            text += (text.Length > 0 ? "\n" : string.Empty) + L10n.Tr("Trigger Events are disabled in this area's definition, so no trigger callback will fire.");
                        else if (!definition.isTrigger && !definition.contactEvents)
                            text += (text.Length > 0 ? "\n" : string.Empty) + L10n.Tr("Contact Events are disabled in this area's definition, so no contact callback will fire.");
                    }
                    else if ((source == PhysicsArea.CallbackSourceType.Shapes || source == PhysicsArea.CallbackSourceType.Area)
                             && targetProp.objectReferenceValue is MonoBehaviour callbackTarget && !targetProp.hasMultipleDifferentValues)
                    {
                        // The world a double-gated kind has to agree with; an unresolved pose leaves it invalid and nothing is claimed about it.
                        var world = area.resolvedPose != null ? area.resolvedPose.resolvedWorld : default;

                        foreach (var kind in k_CallbackKinds)
                        {
                            if (!IsRelevant(kind, definition.isTrigger))
                                continue;

                            if (!IsEnabled(kind, definition))
                            {
                                if (Implements(kind, callbackTarget, source))
                                    text += (text.Length > 0 ? "\n" : string.Empty) + DisabledMessage(kind, source);

                                continue;
                            }

                            // Enabled here counts for nothing when the world it simulates in has the same option turned off.
                            if (world.isValid && IsWorldEnabled(kind, world) == false)
                                text += (text.Length > 0 ? "\n" : string.Empty) + WorldDisabledMessage(kind);
                        }
                    }
                }

                var show = text.Length > 0;
                flagHint.text = text;
                flagHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(eventsFoldout, nameof(flagHint), show ? HelpBoxMessageType.Info : null);
            }

            void UpdateCallbackSourceUI()
            {
                var source = (PhysicsArea.CallbackSourceType)sourceProp.enumValueIndex;

                // Off shows only the Callback Source dropdown: there is nothing to configure and nothing that can fire.
                var useEvents = source == PhysicsArea.CallbackSourceType.Events;
                events.style.display = useEvents ? DisplayStyle.Flex : DisplayStyle.None;

                // The explicit target applies to the two target-driven modes (Shapes and Area).
                var useTarget = source == PhysicsArea.CallbackSourceType.Shapes || source == PhysicsArea.CallbackSourceType.Area;
                customTarget.style.display = useTarget ? DisplayStyle.Flex : DisplayStyle.None;

                // Areas Only applies to both area-centric modes (Area and Events), never to raw Shapes or Off.
                areasOnly.style.display = source == PhysicsArea.CallbackSourceType.Area || useEvents ? DisplayStyle.Flex : DisplayStyle.None;

                RefreshCallbackTargetHint();
                RefreshFlagHint();
            }

            UpdateEventVisibility();
            UpdateCallbackSourceUI();

            // A local definition edit or a definition asset swap can flip isTrigger, so re-pick the event pair on either.
            // Asset content edits to isTrigger (from another inspector) flow in via RefreshEffectiveDefinition through m_RefreshEventVisibility.
            m_RefreshEventVisibility = UpdateEventVisibility;
            content.TrackPropertyValue(sourceProp, _ => UpdateCallbackSourceUI());
            // Both hints read what the target implements, so a target swap re-runs each of them.
            content.TrackPropertyValue(targetProp, _ =>
            {
                ResolvePickedTarget();
                RefreshCallbackTargetHint();
                RefreshFlagHint();
            });
            content.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsArea.m_Definition)), _ => UpdateEventVisibility());
            content.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsArea.m_DefinitionAsset)), _ => UpdateEventVisibility());

            // The double-gated kinds read the world's own flags, which live on another component entirely, so no property tracker here sees them change.
            // Only this area's own world is worth reacting to; every other world's edit, including the editor's proxy world, leaves the hint as it is.
            void OnWorldDefinitionChanged(PhysicsWorld world)
            {
                if (target is not PhysicsArea changed || changed.resolvedPose == null || changed.resolvedPose.resolvedWorld != world)
                    return;

                RefreshFlagHint();
            }

            content.RegisterCallback<AttachToPanelEvent>(_ => PhysicsEvents.WorldDefinitionChange += OnWorldDefinitionChanged);
            content.RegisterCallback<DetachFromPanelEvent>(_ => PhysicsEvents.WorldDefinitionChange -= OnWorldDefinitionChanged);

            return eventsFoldout;
        }

        // Whether a candidate MonoBehaviour implements any interface this source mode dispatches to, regardless of which definition flags are currently on.
        // Used only to decide whether a dropped GameObject's component is a plausible Callback Target pick; the per-kind flag cross-check lives in RefreshCallbackTargetHint and RefreshFlagHint.
        private static bool ImplementsAnyCallbackKind(MonoBehaviour candidate, PhysicsArea.CallbackSourceType source)
        {
            foreach (var kind in k_CallbackKinds)
            {
                if (Implements(kind, candidate, source))
                    return true;
            }

            return false;
        }

        // Whether a callback kind can ever fire for the effective definition's trigger state.
        // Pre Contact Callbacks is documented to be ignored for triggers, so it shares the non-trigger branch with Contact.
        // Contact filtering runs before a contact exists and applies to triggers and non-triggers alike, so it is always relevant.
        private static bool IsRelevant(CallbackKind kind, bool isTrigger) => kind switch
        {
            CallbackKind.Trigger => isTrigger,
            CallbackKind.ContactFilter => true,
            _ => !isTrigger
        };

        // Whether the definition's matching flag is enabled for this kind.
        private static bool IsEnabled(CallbackKind kind, PhysicsShapeDefinition definition) => kind switch
        {
            CallbackKind.Contact => definition.contactEvents,
            CallbackKind.Trigger => definition.triggerEvents,
            CallbackKind.PreContact => definition.preContactCallbacks,
            CallbackKind.ContactFilter => definition.contactFilterCallbacks,
            _ => false
        };

        // Whether the target implements the interface(s) this kind dispatches to for the given source mode.
        // Pre Contact Callbacks covers two interfaces (contact and continuous, sharing one definition flag); implementing either one is enough to receive something.
        private static bool Implements(CallbackKind kind, MonoBehaviour callbackTarget, PhysicsArea.CallbackSourceType source) => source == PhysicsArea.CallbackSourceType.Shapes
            ? kind switch
            {
                CallbackKind.Contact => callbackTarget is PhysicsCallbacks.IContactCallback,
                CallbackKind.Trigger => callbackTarget is PhysicsCallbacks.ITriggerCallback,
                CallbackKind.PreContact => callbackTarget is PhysicsCallbacks.IPreContactCallback or PhysicsCallbacks.IPreContinuousCallback,
                CallbackKind.ContactFilter => callbackTarget is PhysicsCallbacks.IContactFilterCallback,
                _ => false
            }
            : kind switch
            {
                CallbackKind.Contact => callbackTarget is PhysicsAreaCallbacks.IContactCallback,
                CallbackKind.Trigger => callbackTarget is PhysicsAreaCallbacks.ITriggerCallback,
                CallbackKind.PreContact => callbackTarget is PhysicsAreaCallbacks.IPreContactCallback or PhysicsAreaCallbacks.IPreContinuousCallback,
                CallbackKind.ContactFilter => callbackTarget is PhysicsAreaCallbacks.IContactFilterCallback,
                _ => false
            };

        // The inspector field name a kind's hint messages refer to.
        private static string Label(CallbackKind kind) => kind switch
        {
            CallbackKind.Contact => "Contact Events",
            CallbackKind.Trigger => "Trigger Events",
            CallbackKind.PreContact => "Pre Contact Callbacks",
            CallbackKind.ContactFilter => "Contact Filter Callbacks",
            _ => string.Empty
        };

        // The interface(s) a kind dispatches to for the given source mode, qualified by the interface family (PhysicsCallbacks for Shapes, PhysicsAreaCallbacks for Area).
        private static string[] InterfaceNames(CallbackKind kind, PhysicsArea.CallbackSourceType source)
        {
            var family = source == PhysicsArea.CallbackSourceType.Shapes ? nameof(PhysicsCallbacks) : nameof(PhysicsAreaCallbacks);
            return kind switch
            {
                CallbackKind.Contact => new[] { $"{family}.{nameof(PhysicsCallbacks.IContactCallback)}" },
                CallbackKind.Trigger => new[] { $"{family}.{nameof(PhysicsCallbacks.ITriggerCallback)}" },
                CallbackKind.PreContact => new[] { $"{family}.{nameof(PhysicsCallbacks.IPreContactCallback)}", $"{family}.{nameof(PhysicsCallbacks.IPreContinuousCallback)}" },
                CallbackKind.ContactFilter => new[] { $"{family}.{nameof(PhysicsCallbacks.IContactFilterCallback)}" },
                _ => Array.Empty<string>()
            };
        }

        // The hint shown when a kind's definition flag is on but the assigned Callback Target implements none of its interfaces, so it silently receives nothing.
        private static string MissingImplementationMessage(CallbackKind kind, PhysicsArea.CallbackSourceType source)
        {
            var names = InterfaceNames(kind, source);
            var interfaces = names.Length == 1 ? names[0] : $"neither {names[0]} nor {names[1]}";
            var verb = names.Length == 1 ? "does not implement" : "implements";

            return L10n.Tr($"{Label(kind)} are enabled, but the assigned Callback Target {verb} {interfaces}, so it receives no callbacks.");
        }

        // The hint shown when the assigned Callback Target implements a kind's interface but its definition flag is off, so the engine never produces the callback to deliver.
        private static string DisabledMessage(CallbackKind kind, PhysicsArea.CallbackSourceType source)
        {
            var interfaces = string.Join(" or ", InterfaceNames(kind, source));

            return L10n.Tr($"The assigned Callback Target implements {interfaces}, but {Label(kind)} are disabled in this area's definition, so it will never fire.");
        }

        // Whether the world's own matching flag is enabled, or null for a kind the world does not have a say in.
        // Only pre-contact and contact filtering are gated twice; contact and trigger events are settled by the shape alone.
        private static bool? IsWorldEnabled(CallbackKind kind, PhysicsWorld world) => kind switch
        {
            CallbackKind.PreContact => world.preContactCallbacks,
            CallbackKind.ContactFilter => world.contactFilterCallbacks,
            _ => null
        };

        // The hint shown when a kind is enabled on the area but turned off on the world it simulates in, where the area's own setting counts for nothing.
        private static string WorldDisabledMessage(CallbackKind kind)
            => L10n.Tr($"{Label(kind)} are enabled on this area, but disabled on the world it is simulated in, so it will never fire.");

        // The three callback kinds this component can dispatch to an explicit Callback Target, matching the definition flags Contact Events, Trigger Events and Pre Contact Callbacks.
        private enum CallbackKind
        {
            Contact,
            Trigger,
            PreContact,
            ContactFilter
        }

        // Area's definition has per-instance overrides, which apply on top of either source (asset or local), so the Contact/Material
        // asset slots always show, in a nested collapsed "Overrides" foldout at the top of the container.
        // No asset: the editable local definition follows, flattened inline in the shared rounded panel below the Overrides foldout;
        // its contact filter and surface material fields are pulled out individually so each grays out and previews the resolved
        // value when its matching override is assigned, while the rest of the local definition stays editable regardless.
        // Asset assigned: a greyed panel previews the effective definition, the asset value with the overrides folded in.
        private void RebuildConfig(VisualElement container, SerializedProperty definitionProp)
        {
            container.Clear();

            if (definitionProp.hasMultipleDifferentValues)
            {
                // Several areas with different definition assets selected: a single-asset preview would be misleading, so show nothing.
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            // A broken reference has no meaningful values to preview and no overrides worth showing; hide the panel entirely, as the slot's warning icon already flags it.
            if (IsBrokenAssetReference(definitionProp))
            {
                ApplyInlinePanelStyle(container, show: false);
                return;
            }

            // The container itself stays unstyled; the Overrides foldout sits directly in it, and the resolved/editable content below gets its own bordered panel.
            ApplyInlinePanelStyle(container, show: false);

            var contactProp = serializedObject.FindProperty(nameof(PhysicsArea.m_ContactAsset));
            var materialProp = serializedObject.FindProperty(nameof(PhysicsArea.m_MaterialAsset));

            var overrides = CreateSection("Overrides", L10n.Tr("Definition Overrides"), defaultExpanded: false);
            container.Add(overrides);
            var contactField = AddAssetSlot(overrides, contactProp, L10n.Tr("Contact Asset"),
                makeAssetOverride: MakeContactAsset,
                makeAssetTooltip: L10n.Tr("Create a shared asset from the Contact Filter currently in effect and use it as the override, so it can be shared between components."));

            var materialField = AddAssetSlot(overrides, materialProp, L10n.Tr("Material Asset"),
                makeAssetOverride: MakeMaterialAsset,
                makeAssetTooltip: L10n.Tr("Create a shared asset from the Surface Material currently in effect and use it as the override, so it can be shared between components."));

            // The local branch below shows a different field (editable vs greyed preview) depending on override assignment, so a reference change rebuilds the whole panel.
            contactField.TrackPropertyValue(contactProp, _ => RebuildConfig(container, definitionProp));
            materialField.TrackPropertyValue(materialProp, _ => RebuildConfig(container, definitionProp));

            RefreshEffectiveDefinition();

            var panel = new VisualElement();
            container.Add(panel);

            var display = PhysicsInspectorPrefs.definitionDisplay;
            if (definitionProp.objectReferenceValue != null)
            {
                // How the panel shows is the Definition Display preference; the Overrides foldout above stays either way, and Select on the slot still reaches the asset.
                if (display == AssetPanelDisplay.Off)
                {
                    ApplyInlinePanelStyle(panel, show: false);
                    return;
                }

                if (display == AssetPanelDisplay.Edit)
                {
                    // Each section binds editable to whichever asset actually owns the value in effect, so a write can only land on that asset.
                    // The two overridable sections go to their override asset when one is assigned, else to the definition asset's own field; the rest is the definition asset's value.
                    panel.Add(CreateSharedAssetEditNote());

                    var definitionObject = new SerializedObject(definitionProp.objectReferenceValue);
                    var valueProp = definitionObject.FindProperty(PhysicsAssetBase.ValueFieldName);
                    AddAssetOverridableField(panel, valueProp, contactProp, nameof(PhysicsShapeDefinition.contactFilter));
                    AddAssetOverridableField(panel, valueProp, materialProp, nameof(PhysicsShapeDefinition.surfaceMaterial));
                    AddFlattenedChildren(panel, valueProp, nameof(PhysicsShapeDefinition.contactFilter), nameof(PhysicsShapeDefinition.surfaceMaterial));
                }
                else
                {
                    // View: a greyed preview of the effective definition, the asset value with the overrides folded in.
                    // Its fields sit in an inner element so disabling it grays them without dimming the panel border.
                    var inner = new VisualElement();
                    panel.Add(inner);
                    inner.SetEnabled(false);
                    AddFlattenedChildren(inner, editorObject.FindProperty(nameof(m_EffectiveDefinition)));
                }

                // Re-resolve the effective definition (and the event pair it selects) when a contributing asset's contents change (e.g. edited in another inspector).
                TrackAssetContents(panel, definitionProp.objectReferenceValue);
                TrackAssetContents(panel, contactProp.objectReferenceValue);
                TrackAssetContents(panel, materialProp.objectReferenceValue);
            }
            else
            {
                // No asset: edit the local definition directly, flattened so it doesn't nest a sub-foldout.
                // Contact filter and surface material come first, directly under the Overrides foldout that controls
                // them, so the pairing reads clearly: each follows the Definition Display preference when its override
                // is assigned. The rest of the local definition follows, in its normal serialized order, and stays
                // editable regardless.
                // The shared-asset notice tops the panel when an override is being edited inline, since that is the one asset in play here.
                if (display == AssetPanelDisplay.Edit && (HasUsableOverride(contactProp) || HasUsableOverride(materialProp)))
                    panel.Add(CreateSharedAssetEditNote());

                var localProp = serializedObject.FindProperty(nameof(PhysicsArea.m_Definition));
                AddOverridableLocalField(panel, localProp, contactProp, nameof(PhysicsShapeDefinition.contactFilter));
                AddOverridableLocalField(panel, localProp, materialProp, nameof(PhysicsShapeDefinition.surfaceMaterial));
                AddFlattenedChildren(panel, localProp, nameof(PhysicsShapeDefinition.contactFilter), nameof(PhysicsShapeDefinition.surfaceMaterial));

                // Re-resolve either greyed field when its contributing override asset's contents change.
                TrackAssetContents(panel, contactProp.objectReferenceValue);
                TrackAssetContents(panel, materialProp.objectReferenceValue);
            }

            ApplyInlinePanelStyle(panel, show: true);
        }

        // A local definition field whose value is overridden by an assigned override asset follows the Definition Display preference:
        // hidden (Off), greyed and bound to the resolved effective-definition mirror (View), or bound editable to the override asset itself (Edit).
        // With no usable override assigned, it is a normal editable field bound to the local definition.
        private void AddOverridableLocalField(VisualElement container, SerializedProperty localProp, SerializedProperty overrideProp, string fieldName)
        {
            if (HasUsableOverride(overrideProp))
            {
                switch (PhysicsInspectorPrefs.definitionDisplay)
                {
                    case AssetPanelDisplay.Off:
                        return;

                    case AssetPanelDisplay.Edit:
                        AddOverrideAssetField(container, overrideProp, fieldName);
                        return;
                }

                var mirrorProp = editorObject.FindProperty(nameof(m_EffectiveDefinition)).FindPropertyRelative(fieldName);
                var field = new PropertyField(mirrorProp);
                field.Bind(editorObject);
                field.SetEnabled(false);
                container.Add(field);
            }
            else
            {
                var field = new PropertyField(localProp.FindPropertyRelative(fieldName));
                field.Bind(serializedObject);
                container.Add(field);
            }
        }

        // A definition-asset field that an override asset replaces when one is assigned: bound editable to whichever asset actually owns the value in effect.
        // Used only by the Edit display mode, where every shown value must have exactly one owner to write to.
        private static void AddAssetOverridableField(VisualElement container, SerializedProperty assetValueProp, SerializedProperty overrideProp, string fieldName)
        {
            if (HasUsableOverride(overrideProp))
            {
                AddOverrideAssetField(container, overrideProp, fieldName);
                return;
            }

            var field = new PropertyField(assetValueProp.FindPropertyRelative(fieldName));
            field.Bind(assetValueProp.serializedObject);
            container.Add(field);
        }

        // The one editable field for an override asset's wrapped value, labelled as the definition field it replaces.
        // Bound to the override asset's own SerializedObject so the write lands there and reaches every user of it through the asset's Changed event.
        private static void AddOverrideAssetField(VisualElement container, SerializedProperty overrideProp, string fieldName)
        {
            var label = ObjectNames.NicifyVariableName(fieldName);
            var overrideObject = new SerializedObject(overrideProp.objectReferenceValue);
            var field = new PropertyField(overrideObject.FindProperty(PhysicsAssetBase.ValueFieldName), label);
            field.Bind(overrideObject);
            container.Add(field);

            // A contact filter or surface material draws itself as a collapsible section titled from the property it was built for, which here is the asset's wrapper field, so every one of them would read "Value".
            // The title is corrected once the drawer has built, since it does not exist yet at this point.
            field.RegisterCallback<GeometryChangedEvent>(OnBuilt);

            void OnBuilt(GeometryChangedEvent _)
            {
                var section = field.Q<Foldout>();
                if (section == null)
                    return;

                section.text = label;
                field.UnregisterCallback<GeometryChangedEvent>(OnBuilt);
            }
        }

        // Whether an override slot holds an asset the panel can meaningfully show or edit: assigned and not a broken reference.
        private static bool HasUsableOverride(SerializedProperty overrideProp)
            => overrideProp.objectReferenceValue != null && !IsBrokenAssetReference(overrideProp);

        // Copy the resolved Definition (asset value with Contact/Material overrides applied) into the editor-only mirror.
        // The greyed Definition preview is bound to the mirror, so it refreshes from this on the binding's next poll.
        private void RefreshEffectiveDefinition()
        {
            if (target is PhysicsArea area)
                m_EffectiveDefinition = area.activeDefinition;

            // The effective trigger state may have changed (asset swap or asset content edit), so re-pick which event pair shows.
            m_RefreshEventVisibility?.Invoke();
        }

        // Re-resolve the greyed Definition preview whenever a contributing asset's contents change (e.g. edited in another inspector).
        // Each asset gets its own child tracker: an element can track only one SerializedObject, and the panel already tracks the component's.
        private void TrackAssetContents(VisualElement parent, UnityEngine.Object asset)
        {
            if (asset == null)
                return;

            var tracker = new VisualElement();
            parent.Add(tracker);
            tracker.TrackSerializedObjectValue(new SerializedObject(asset), _ => RefreshEffectiveDefinition());
        }

        // Make Local for the area definition.
        // Unlike a generic copy, this bakes the Contact/Material overrides into the local definition so behavior is identical after detaching.
        // The area's activeDefinition getter returns the asset value with overrides already applied, so that value is written directly.
        // The asset and both override references are then cleared (overrides only apply on top of an assigned asset).
        // Done through SerializedProperty so the edit is one undo step and OnValidate rebuilds the live shape and the inspector's Definition section.
        private void MakeDefinitionLocal()
        {
            var area = (PhysicsArea)target;
            serializedObject.FindProperty(nameof(PhysicsArea.m_Definition)).boxedValue = area.activeDefinition;
            serializedObject.FindProperty(nameof(PhysicsArea.m_DefinitionAsset)).objectReferenceValue = null;
            serializedObject.FindProperty(nameof(PhysicsArea.m_ContactAsset)).objectReferenceValue = null;
            serializedObject.FindProperty(nameof(PhysicsArea.m_MaterialAsset)).objectReferenceValue = null;
            serializedObject.ApplyModifiedProperties();
        }

        // Make Asset for the Contact Asset override slot.
        // The slot has no local counterpart of its own, so the new asset is seeded from the Contact Filter currently in effect, which is the value the field below shows.
        // Assigning it leaves the area behaving exactly as it did; it only moves that value into a shared asset.
        private void MakeContactAsset()
        {
            var asset = CreateInstance<PhysicsContactFilter>();
            asset.value = ((PhysicsArea)target).activeDefinition.contactFilter;

            AssignOverrideAsset(asset, nameof(PhysicsArea.m_ContactAsset));
        }

        // Make Asset for the Material Asset override slot; the Surface Material counterpart of MakeContactAsset.
        private void MakeMaterialAsset()
        {
            var asset = CreateInstance<PhysicsSurfaceMaterial>();
            asset.value = ((PhysicsArea)target).activeDefinition.surfaceMaterial;

            AssignOverrideAsset(asset, nameof(PhysicsArea.m_MaterialAsset));
        }

        // Save a newly built override asset and assign it to its slot, leaving the slot empty if the user cancels.
        private void AssignOverrideAsset(PhysicsAssetBase asset, string slotPath)
        {
            if (!PhysicsAssetCreation.SaveNewAsset(asset, asset.GetType().Name))
                return;

            serializedObject.FindProperty(slotPath).objectReferenceValue = asset;
            serializedObject.ApplyModifiedProperties();
        }

        // Make Asset for the area definition.
        // Only ever fires in local mode, where a Contact/Material override may already be folded into the effective value.
        // Bakes that resolved value into the local field first (mirroring MakeDefinitionLocal) and applies it immediately,
        // so the new asset carries it in full and nothing is lost when the overrides are cleared below.
        // Two ApplyModifiedProperties calls are needed (the bake must land before CreateAssetFromLocal re-reads the local
        // field), so they are grouped into a single undo step via Undo.CollapseUndoOperations.
        // The asset file creation itself is not undoable regardless (a known caveat).
        private void MakeDefinitionAsset()
        {
            var undoGroup = Undo.GetCurrentGroup();

            var assetProp = serializedObject.FindProperty(nameof(PhysicsArea.m_DefinitionAsset));
            var localProp = serializedObject.FindProperty(nameof(PhysicsArea.m_Definition));

            var area = (PhysicsArea)target;
            localProp.boxedValue = area.activeDefinition;
            serializedObject.ApplyModifiedProperties();

            // Build the asset from the now-baked local definition through the shared leaf-by-leaf copy, which clones nested reference values too.
            var asset = CreateAssetFromLocal(assetProp, nameof(PhysicsArea.m_Definition));
            if (asset == null)
            {
                Undo.CollapseUndoOperations(undoGroup);
                return;
            }

            // Cancelling the save dialog must leave the component exactly as it was, so the bake above is reverted rather than kept.
            if (!PhysicsAssetCreation.SaveNewAsset(asset, asset.GetType().Name))
            {
                Undo.RevertAllDownToGroup(undoGroup);
                return;
            }

            assetProp.objectReferenceValue = asset;
            serializedObject.FindProperty(nameof(PhysicsArea.m_ContactAsset)).objectReferenceValue = null;
            serializedObject.FindProperty(nameof(PhysicsArea.m_MaterialAsset)).objectReferenceValue = null;
            serializedObject.ApplyModifiedProperties();

            Undo.CollapseUndoOperations(undoGroup);
        }

        // Kept for the dynamic primitive editor subclass, which toggles them per active shape type / rebuilds the Info foldout content.
        protected Foldout m_InfoFoldout;

        // The Scale Radius field inside the Transformation foldout, kept so the dynamic primitive editor can toggle it per active shape type.
        protected PropertyField m_TransformationScaleRadiusField;

        #region Internal

        // Live shape state, surfaced read-only under the Info foldout, refreshed while it's open.
        // Serialized so this editor's SerializedObject can bind them.
        // The m_ prefix is deliberate: an editor-mirror field must never share a name with an inspected component's serialized field.
        // Sharing a name collides the binding paths and the component field silently stops persisting.
        // Unity nicifies "m_Foo" to the label "Foo", so the Info labels read normally.
        [SerializeField] private int m_ShapeCount;

        // Editor-mirror of the runtime callback counters, Play mode only; see PhysicsArea.contactBegin and its siblings.
        [SerializeField] private int m_ContactBegin;
        [SerializeField] private int m_ContactEnd;
        [SerializeField] private int m_TriggerBegin;
        [SerializeField] private int m_TriggerEnd;
        [SerializeField] private int m_PreContact;
        [SerializeField] private int m_PreContinuous;
        [SerializeField] private int m_ContactFilter;

        // Editor-only mirror of the resolved Definition (asset value with Contact/Material overrides applied).
        // Shown read-only (greyed) in the Definition section when an asset is assigned, so the panel previews the effective values.
        // It must not share a name with a component field, so it is named for what it holds, not m_Definition.
        [SerializeField] private PhysicsShapeDefinition m_EffectiveDefinition;

        // Re-picks which event pair (contact or trigger) is shown, set by BuildEventsSection.
        // Invoked from RefreshEffectiveDefinition so an asset swap or asset content edit that flips isTrigger updates the events too.
        private Action m_RefreshEventVisibility;

        // The callback kinds a Shapes or Area Callback Target can be checked against; Contact and Trigger are mutually exclusive with each other (a shape is one or the other), Pre Contact shares the non-trigger branch with Contact, and Contact Filter applies to both.
        private static readonly CallbackKind[] k_CallbackKinds = { CallbackKind.Contact, CallbackKind.Trigger, CallbackKind.PreContact, CallbackKind.ContactFilter };

        #endregion
    }
}
