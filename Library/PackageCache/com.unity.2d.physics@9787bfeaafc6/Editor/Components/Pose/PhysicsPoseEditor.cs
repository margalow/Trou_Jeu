using System;

using Unity.U2D.Physics.Assets;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.U2D.Physics.Editor
{
    [CustomEditor(typeof(PhysicsPose))]
    [CanEditMultipleObjects]
    internal sealed class PhysicsPoseEditor : PhysicsWorldProviderEditor
    {
        // A pose is editable during play only when the user opts in, since applying a body definition writes the body's whole state at once.
        // The live linear velocity, angular velocity and awake state are read back into the definition first so a write preserves them, and their authored fields are hidden while playing.
        protected override PhysicsPlayModeEditPrefs.PlayModeEditTargets playModeEditTarget => PhysicsPlayModeEditPrefs.PlayModeEditTargets.Pose;

        // Which definition fields are shown depends on play state, so the inline panel is rebuilt alongside the graying.
        protected override void ApplyPlayModeLock()
        {
            base.ApplyPlayModeLock();
            m_RebuildDefinitionPanel?.Invoke();
        }

        protected override void OnPostSimulate(PhysicsWorld world, float deltaTime)
        {
            // The subscription is to a static event, so a step can still reach an editor whose target is no longer a pose.
            var pose = target as PhysicsPose;
            if (pose == null)
                return;

            // Do nothing unless the Info foldout is expanded and this is our body's world.
            if (m_InfoFoldout == null || !m_InfoFoldout.value || !pose.body.isValid || pose.body.world != world)
                return;

            if (!ThrottleInfo(deltaTime))
                return;

            RefreshInfoMirror();
        }

        // Copy the live body's state into the editor mirror fields bound under Info.
        // Runs per step while playing (see OnPostSimulate) and on body/enabled events in edit mode, so the edit-time body reads live too.
        private void RefreshInfoMirror()
        {
            if (target is not PhysicsPose pose || !pose.body.isValid)
                return;

            var body = pose.body;
            m_Awake = body.awake;
            var massConfiguration = body.massConfiguration;
            m_Mass = massConfiguration.mass;
            m_CenterOfMass = massConfiguration.center;
            m_RotationalInertia = massConfiguration.rotationalInertia;
            m_ShapeCount = body.shapeCount;
            m_JointCount = body.jointCount;
            m_Position = body.position;
            m_Rotation = body.rotation.degrees;
            m_LinearVelocity = body.linearVelocity;
            m_AngularVelocity = body.angularVelocity;
            m_BodyUpdate = pose.bodyUpdate;
        }

        public override VisualElement CreateInspectorGUI()
        {
            BeginInspector();

            var root = new VisualElement();

            // A multi-edit spanning different simulations cannot be edited in the scene; say so at the very top.
            AppendMultiWorldNotice(root);

            // Warning panel at the top: shown when this pose is enabled but failed to create a body.
            // Stays live in play and refreshes on the pose's body events and its EnabledChanged signal (no polling).
            var pose = (PhysicsPose)target;
            var sourceProp = serializedObject.FindProperty(nameof(PhysicsWorldProvider.m_Source));
            var simulationWorldProp = serializedObject.FindProperty(nameof(PhysicsWorldProvider.m_SimulationWorld));
            var bodyHelp = new HelpBox(L10n.Tr("This pose has no valid world, so no body was created."), HelpBoxMessageType.Warning);
            ApplyHelpBoxPanelStyle(bodyHelp);
            bodyHelp.style.marginTop = 4;
            bodyHelp.style.marginBottom = 8;

            // Starts hidden, so a rebuilt inspector never paints the warning before anything has checked whether it applies.
            bodyHelp.style.display = DisplayStyle.None;
            root.Add(bodyHelp);

            // The surfaced custom properties, first of the sections but below the warning, which has to stay at the very top to be seen.
            AppendCustomPropertiesSection(root);

            // Simulation dependency foldout, kept first so the world wiring reads before the authoring content.
            // It is the shared section provided by the world-provider base: the Simulation Source picker and the reference the chosen source uses.
            BuildSimulationSection(root);

            // Definition foldout: the Definition Asset slot, then the flattened local definition when no asset is assigned.
            // When an asset is assigned, nothing is shown inline (Select navigates to the asset).
            var definitionProp = serializedObject.FindProperty(nameof(PhysicsPose.m_DefinitionAsset));
            var definitionFoldout = CreateSection("Definition", L10n.Tr("Definition"), defaultExpanded: false);
            root.Add(definitionFoldout);
            var definitionContent = AddLockable(definitionFoldout);

            var definitionField = AddAssetSlot(definitionContent, definitionProp, L10n.Tr("Definition Asset"), nameof(PhysicsPose.m_Definition));
            var config = new VisualElement();
            definitionContent.Add(config);

            // Declared here, built further down with the other notes: rebuilding the local panel below has to re-place it, and that rebuild is wired up before the note itself exists.
            HelpBox writeModeHelp = null;

            // Position/rotation are always hidden: a PhysicsPose always places its body from the Transform, not the definition.
            // While playing, the motion fields the live body owns are hidden too, so the field list depends on play state and the panel is rebuilt whenever that changes.
            void RebuildDefinitionPanel()
            {
                // A Play Mode transition destroys the inspected pose before its replacement exists, leaving nothing for the rebuild to read.
                // The Inspector is recreated for the new object straight after, which runs this again with the right field list.
                if (definitionProp.serializedObject.targetObject == null)
                    return;

                var hidden = Application.isPlaying ? PhysicsPoseDefinition.HiddenPlayModeDefinitionFields : PhysicsPoseDefinition.HiddenDefinitionFields;
                RebuildLocalPanel(config, definitionProp, nameof(PhysicsPose.m_Definition), hidden);

                // The rebuild discards the fields, so the note has to be put back beside its property each time.
                PlaceWriteModeHelp();
            }

            m_RebuildDefinitionPanel = RebuildDefinitionPanel;
            RebuildDefinitionPanel();
            definitionField.TrackPropertyValue(definitionProp, _ => RebuildDefinitionPanel());

            // Composite Mode has no user control of its own: the pose holds the composite that claimed it, set when a Pose layer takes the pose and cleared when that layer is removed.
            // This editor only reads it, to surface the driven-by box and the "no body" warning.
            var compositeProp = serializedObject.FindProperty(nameof(PhysicsPose.m_Composite));

            // Events: top-level section.
            // How body callbacks are dispatched: Target (default) sends to an explicit object; Events invokes this component's own UnityEvents.
            // The callback Info hint renders at the very bottom of the inspector (never mid-section), so it is collected here and added to root last.
            var callbacksSection = BuildEventsSection(root);

            // User Data: top-level section.
            var userDataSection = BuildUserDataSection(root, serializedObject.FindProperty(nameof(PhysicsPose.m_UserData)));

            // Live info: the final top-level section (not lockable so it stays readable during play).
            // Sub-foldouts (Mass Configuration, Callbacks) are added first so they group with Handle (inserted at index 0 below) at the top;
            // the flat fields follow last.
            m_InfoFoldout = CreateSection("Info", L10n.Tr("Info"), defaultExpanded: false);

            // Mass Configuration: the body's computed mass, center of mass and rotational inertia (the three parts of PhysicsBody.massConfiguration).
            var massConfiguration = CreateSection("InfoMassConfiguration", L10n.Tr("Mass Configuration"), defaultExpanded: false);
            GreyFoldoutHeader(massConfiguration);
            AddInfoField(massConfiguration, nameof(m_Mass));
            AddInfoField(massConfiguration, nameof(m_CenterOfMass));
            AddInfoField(massConfiguration, nameof(m_RotationalInertia));
            m_InfoFoldout.Add(massConfiguration);

            // Callbacks: how many times the body-update callback was actually dispatched to a valid receiver, Play mode only.
            // A sub-foldout for consistency with the area editor's grouping, even though there is only one counter here.
            var callbacks = CreateSection("InfoCallbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
            GreyFoldoutHeader(callbacks);
            AddInfoField(callbacks, nameof(m_BodyUpdate)).tooltip = L10n.Tr("How many times the body-update callback was dispatched to a valid receiver this session.");
            m_InfoFoldout.Add(callbacks);

            // Hide the foldout when callbacks are Off, since nothing can be counted.
            void RefreshCallbackCountVisibility() => callbacks.style.display = pose != null && pose.callbackSource != PhysicsPose.CallbackSourceType.Off ? DisplayStyle.Flex : DisplayStyle.None;
            RefreshCallbackCountVisibility();
            callbacks.TrackPropertyValue(serializedObject.FindProperty(nameof(PhysicsPose.m_CallbackSource)), _ => RefreshCallbackCountVisibility());

            AddInfoField(m_InfoFoldout, nameof(m_Awake));
            AddInfoField(m_InfoFoldout, nameof(m_ShapeCount));
            AddInfoField(m_InfoFoldout, nameof(m_JointCount));
            AddInfoField(m_InfoFoldout, nameof(m_Position));
            AddInfoField(m_InfoFoldout, nameof(m_Rotation));
            AddInfoField(m_InfoFoldout, nameof(m_LinearVelocity));
            AddInfoField(m_InfoFoldout, nameof(m_AngularVelocity));

            root.Add(m_InfoFoldout);

            // The pose's single body handle, surfaced at the top of Info.
            var refreshHandleInfo = AddHandleInfo(m_InfoFoldout, () => pose.body.isValid, () => pose.body.physicsHandle);

            // Whether this pose has genuinely failed to create a body, which means a Simulation World source whose asset is unassigned or whose world is not live.
            // The Default World source always resolves to a live world and creates a valid body, so it stays silent.
            // A Composite Mode pose never has a body by design, so it is excluded here too; that is not a failure.
            // A prefab open in the Project window is never active, so this stays silent there: nothing was instantiated, so no body is expected of it.
            bool HasNoBody() => pose != null && pose.isActiveAndEnabled && !pose.compositeMode && !pose.body.isValid;

            void RefreshBodyWarning()
            {
                // A preview scene's worlds are torn down and rebuilt across a play-mode transition, and its poses have no body in between.
                // That is a passing state rather than a failure, so nothing is reported while a rebuild is outstanding; its completion signal brings this straight back.
                bodyHelp.style.display = HasNoBody() && !PhysicsPreviewWorlds.rebuildPending ? DisplayStyle.Flex : DisplayStyle.None;
            }

            bodyHelp.TrackPropertyValue(sourceProp, _ => RefreshBodyWarning());
            bodyHelp.TrackPropertyValue(simulationWorldProp, _ => RefreshBodyWarning());
            bodyHelp.TrackPropertyValue(compositeProp, _ => RefreshBodyWarning());

            // A primary enabling/disabling does not change instance (so no InstanceChanged).
            // The pose still gains or loses its body, so body events must also refresh the shared source read-out.
            void OnBodyChanged(PhysicsPose _) => bodyHelp.schedule.Execute(() =>
            {
                RefreshBodyWarning();
                refreshHandleInfo();
                RefreshInfoMirror();
            });

            // When CreateBody fails, enabling/disabling the pose fires no body event (its simulation has no world yet).
            // The pose therefore raises EnabledChanged after OnEnable/OnDisable to refresh this warning.
            void OnEnabledChanged() => bodyHelp.schedule.Execute(() =>
            {
                RefreshBodyWarning();
                refreshHandleInfo();
                RefreshInfoMirror();
            });

            // The warning holds off while preview worlds are being rebuilt, so it has to look again once that finishes.
            void OnPreviewWorldsRebuilt() => RefreshBodyWarning();

            bodyHelp.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                pose.BodyCreated += OnBodyChanged;
                pose.BodyDestroyed += OnBodyChanged;
                pose.EnabledChanged += OnEnabledChanged;
                PhysicsPreviewWorlds.rebuildCompleted += OnPreviewWorldsRebuilt;
                RefreshBodyWarning();
                refreshHandleInfo();
                RefreshInfoMirror();
            });

            bodyHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                pose.BodyCreated -= OnBodyChanged;
                pose.BodyDestroyed -= OnBodyChanged;
                pose.EnabledChanged -= OnEnabledChanged;
                PhysicsPreviewWorlds.rebuildCompleted -= OnPreviewWorldsRebuilt;
            });

            // Info panel at the bottom: shown when the body's Transform Write Mode is Off, in edit and play.
            // A moving body then never updates the Transform, so the two can become out of sync.
            // Convention: warnings go at the top, info boxes at the bottom (all share the rounded panel style).
            // Reactivity is event-driven only, never polled.
            var writeModeProp = serializedObject.FindProperty(WriteModePropertyPath);
            writeModeHelp = new HelpBox(L10n.Tr("Transform Write Mode is Off.\nA moving body will not update the Transform, so the two can become out of sync."), HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(writeModeHelp);
            writeModeHelp.style.marginTop = 6;

            // Sits directly under the Transform Write Mode field rather than at the foot of the inspector, so the note and the property it is about read together.
            // The local panel is rebuilt whenever the definition asset changes, so the note is re-inserted after every rebuild.
            // With an asset assigned the panel shows the asset's fields disabled, so the note appears greyed alongside them.
            void PlaceWriteModeHelp()
            {
                // The panel rebuild above is wired before the note is built, so a change arriving that early has nothing to place yet.
                if (writeModeHelp == null)
                    return;

                var field = config.Query<PropertyField>()
                    .Where(f => f.bindingPath != null && f.bindingPath.EndsWith(WriteModeFieldName, StringComparison.Ordinal))
                    .First();

                if (field?.parent == null)
                {
                    writeModeHelp.RemoveFromHierarchy();
                    return;
                }

                field.parent.Insert(field.parent.IndexOf(field) + 1, writeModeHelp);
            }

            PlaceWriteModeHelp();

            // Also hidden in Composite Mode: with no body there is no Transform to write, so the note describes nothing (and the Definition section that owns the field is hidden too).
            // Also hidden for a Static body: it never moves, so it can neither drift from the Transform nor need writing back, and the note describes nothing.
            void RefreshWriteModeHelp()
            {
                var show = pose != null && !pose.compositeMode && pose.activeDefinition.type != PhysicsBody.BodyType.Static && pose.activeDefinition.transformWriteMode == PhysicsBody.TransformWriteMode.Off;
                writeModeHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;

                // The note sits inside the Definition section, so a collapsed header has to say something is in there.
                SetSectionNotice(definitionFoldout, nameof(writeModeHelp), show ? HelpBoxMessageType.Info : null);
            }

            // Local edits change the tracked property.
            // An asset swap or an edit to the assigned asset comes through the slot tracker and the asset's Changed event.
            // The subscription is swapped to follow the current asset.
            PhysicsAssetBase subscribedAsset = null;

            void ResubscribeAsset()
            {
                if (subscribedAsset != null)
                    subscribedAsset.Changed -= RefreshWriteModeHelp;
                subscribedAsset = definitionProp.objectReferenceValue as PhysicsAssetBase;
                if (subscribedAsset != null)
                    subscribedAsset.Changed += RefreshWriteModeHelp;
                RefreshWriteModeHelp();
            }

            writeModeHelp.TrackPropertyValue(writeModeProp, _ => RefreshWriteModeHelp());
            writeModeHelp.TrackPropertyValue(serializedObject.FindProperty(BodyTypePropertyPath), _ => RefreshWriteModeHelp());
            writeModeHelp.TrackPropertyValue(definitionProp, _ => ResubscribeAsset());
            writeModeHelp.RegisterCallback<AttachToPanelEvent>(_ => ResubscribeAsset());
            writeModeHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                if (subscribedAsset != null)
                    subscribedAsset.Changed -= RefreshWriteModeHelp;
                subscribedAsset = null;
            });

            // Info panel at the bottom: this pose asks for body-update callbacks, but its world has Auto Body Update Callbacks off, so none are delivered.
            // Read from the pose's own body world; a pose with no valid body (or in Composite Mode) has no world to read, so the hint stays hidden.
            // Suppressed when the callback source is Off, since the user opted out deliberately.
            var callbackSourceProp = serializedObject.FindProperty(nameof(PhysicsPose.m_CallbackSource));
            var worldCallbacksHelp = new HelpBox(L10n.Tr("World Body Update Callbacks are Off."), HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(worldCallbacksHelp);
            worldCallbacksHelp.style.marginTop = 6;
            root.Add(worldCallbacksHelp);

            void RefreshWorldCallbacksHelp()
            {
                var show = pose != null
                    && pose.callbackSource != PhysicsPose.CallbackSourceType.Off
                    && pose.body.isValid
                    && !pose.body.world.autoBodyUpdateCallbacks;
                worldCallbacksHelp.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
            }

            void OnBodyChangedForWorldHint(PhysicsPose _) => RefreshWorldCallbacksHelp();
            worldCallbacksHelp.TrackPropertyValue(callbackSourceProp, _ => RefreshWorldCallbacksHelp());
            worldCallbacksHelp.RegisterCallback<AttachToPanelEvent>(_ =>
            {
                pose.BodyCreated += OnBodyChangedForWorldHint;
                pose.BodyDestroyed += OnBodyChangedForWorldHint;
                RefreshWorldCallbacksHelp();
            });
            worldCallbacksHelp.RegisterCallback<DetachFromPanelEvent>(_ =>
            {
                pose.BodyCreated -= OnBodyChangedForWorldHint;
                pose.BodyDestroyed -= OnBodyChangedForWorldHint;
            });

            // Info panel: names the PhysicsAreaComposite that drives this pose, shown only while a Pose layer references it.
            // Identical box to the one on a driven area, so the relationship reads the same from either side.
            // There is no control here: the relationship is authored on the composite's Pose layer, and detaching means deleting that layer.
            var referencedHelp = CompositeDrivenNote.Create(out var refreshDrivenNote);

            // Keep the composite box first among the bottom info boxes (before the world-callback hint), so the composite relationship reads before the incidental notes.
            root.Insert(root.IndexOf(worldCallbacksHelp), referencedHelp);

            void RefreshReferencedHelp()
            {
                refreshDrivenNote(pose);

                // Reduce noise in Composite Mode: with no body, the pose is a pure shape source, so its Definition, Callbacks and User Data never apply and are hidden.
                // Simulation stays visible as a navigation aid (it still names what the pose is wired to, even though it is unused here).
                var configDisplay = pose != null && pose.compositeMode ? DisplayStyle.None : DisplayStyle.Flex;
                definitionFoldout.style.display = configDisplay;
                callbacksSection.style.display = configDisplay;
                userDataSection.style.display = configDisplay;
                RefreshWriteModeHelp();

                // A stranded pose needs no repair: the reference is to the composite itself, so deleting that composite reads as no claim and the pose builds its own body again.
            }

            referencedHelp.TrackPropertyValue(compositeProp, _ => RefreshReferencedHelp());
            referencedHelp.RegisterCallback<AttachToPanelEvent>(_ => RefreshReferencedHelp());

            ApplyPlayModeLock();

            return root;
        }

        // Callbacks foldout: the Callback Source enum, then either the explicit Callback Target slot (Target) or the body-update UnityEvent (Events).
        // The alternatives are built once and toggled by style.display from a TrackPropertyValue on the source (never re-Bind inside the callback).
        // An Info hint surfaces when the assigned target implements no matching callback interface; it sits under the Callback Target field, inside this foldout.
        private Foldout BuildEventsSection(VisualElement parent)
        {
            var eventsFoldout = CreateSection("Callbacks", L10n.Tr("Callbacks"), defaultExpanded: false);
            parent.Add(eventsFoldout);

            var content = AddLockable(eventsFoldout);

            var sourceProp = serializedObject.FindProperty(nameof(PhysicsPose.m_CallbackSource));
            content.Add(new PropertyField(sourceProp, L10n.Tr("Callback Source"))
            {
                tooltip = L10n.Tr("How physics callbacks are delivered: none at all (Off), pose-centric callbacks to a target (Pose), raw engine callbacks to a target (Bodies), or this component's own events (Events).")
            });

            // Target: the explicit target object that implements the callback interfaces itself.
            var targetProp = serializedObject.FindProperty(nameof(PhysicsPose.m_CallbackTarget));
            var customTarget = new PropertyField(targetProp, L10n.Tr("Callback Target"))
            {
                tooltip = L10n.Tr("The object that receives physics callbacks. It implements PhysicsCallbacks.IBodyUpdateCallback (Bodies) or PhysicsPoseCallbacks.IBodyUpdateCallback (Pose).")
            };
            content.Add(customTarget);

            // Events: the body-update UnityEvent this component invokes when it is the callback target.
            var events = new VisualElement();
            events.Add(new PropertyField(serializedObject.FindProperty(nameof(PhysicsPose.onBodyUpdate))));
            content.Add(events);

            // Info hint: the assigned target receives nothing because it implements no matching callback interface.
            // Modeled on the Transform Write hint: surface a silent no-op rather than leaving the user wondering why callbacks never arrive.
            // Sits under the Callback Target field it is about, rather than at the foot of the inspector.
            var targetHint = new HelpBox(string.Empty, HelpBoxMessageType.Info);
            ApplyHelpBoxPanelStyle(targetHint);
            targetHint.style.marginTop = 6;
            content.Insert(content.IndexOf(customTarget) + 1, targetHint);

            // Dropping a GameObject onto the target field lets Unity pick any MonoBehaviour on it, often this very pose, which would send every callback back to itself.
            // Swap such a pick for the first component on that GameObject that is not ours and implements what the current mode needs, or clear it when there is none.
            void ResolvePickedTarget()
            {
                if (targetProp.hasMultipleDifferentValues || sourceProp.hasMultipleDifferentValues)
                    return;

                if (targetProp.objectReferenceValue is not MonoBehaviour picked)
                    return;

                var source = (PhysicsPose.CallbackSourceType)sourceProp.enumValueIndex;
                var resolved = ResolvePickedCallbackTarget(picked, candidate => source == PhysicsPose.CallbackSourceType.Bodies
                    ? candidate is PhysicsCallbacks.IBodyUpdateCallback
                    : candidate is PhysicsPoseCallbacks.IBodyUpdateCallback);

                if (ReferenceEquals(resolved, picked))
                    return;

                targetProp.objectReferenceValue = resolved;
                serializedObject.ApplyModifiedProperties();
            }

            // Show the hint only when an external-target source has a target assigned that doesn't implement the interface that source dispatches to.
            void RefreshCallbackTargetHint()
            {
                var show = false;
                var callbackTarget = targetProp.objectReferenceValue;
                if (callbackTarget != null && !targetProp.hasMultipleDifferentValues && !sourceProp.hasMultipleDifferentValues)
                {
                    var source = (PhysicsPose.CallbackSourceType)sourceProp.enumValueIndex;
                    if (source == PhysicsPose.CallbackSourceType.Bodies && callbackTarget is not PhysicsCallbacks.IBodyUpdateCallback)
                    {
                        show = true;
                        targetHint.text = L10n.Tr("The assigned Callback Target doesn't implement PhysicsCallbacks.IBodyUpdateCallback, so it receives no callbacks.");
                    }
                    else if (source == PhysicsPose.CallbackSourceType.Pose && callbackTarget is not PhysicsPoseCallbacks.IBodyUpdateCallback)
                    {
                        show = true;
                        targetHint.text = L10n.Tr("The assigned Callback Target doesn't implement PhysicsPoseCallbacks.IBodyUpdateCallback, so it receives no callbacks.");
                    }
                }

                targetHint.style.display = show ? DisplayStyle.Flex : DisplayStyle.None;
                SetSectionNotice(eventsFoldout, nameof(targetHint), show ? HelpBoxMessageType.Info : null);
            }

            void UpdateCallbackSourceUI()
            {
                var source = (PhysicsPose.CallbackSourceType)sourceProp.enumValueIndex;

                // Off shows only the Callback Source dropdown: there is nothing to configure and nothing that can fire.
                var useEvents = source == PhysicsPose.CallbackSourceType.Events;
                events.style.display = useEvents ? DisplayStyle.Flex : DisplayStyle.None;

                // The explicit target applies to the two target-driven modes (Bodies and Pose).
                var useTarget = source == PhysicsPose.CallbackSourceType.Bodies || source == PhysicsPose.CallbackSourceType.Pose;
                customTarget.style.display = useTarget ? DisplayStyle.Flex : DisplayStyle.None;

                RefreshCallbackTargetHint();
            }

            UpdateCallbackSourceUI();
            content.TrackPropertyValue(sourceProp, _ => UpdateCallbackSourceUI());
            content.TrackPropertyValue(targetProp, _ =>
            {
                ResolvePickedTarget();
                RefreshCallbackTargetHint();
            });

            return eventsFoldout;
        }

        #region Internal

        // Live body state, surfaced read-only under the Info foldout.
        // Private storage (not API), serialized so this editor's SerializedObject can bind them; refreshed while the foldout is open.
        [SerializeField] private bool m_Awake;

        // The three parts of PhysicsBody.massConfiguration, grouped under a "Mass Configuration" foldout.
        [SerializeField] private float m_Mass;
        [SerializeField] private Vector2 m_CenterOfMass;
        [SerializeField] private float m_RotationalInertia;

        [SerializeField] private int m_ShapeCount;
        [SerializeField] private int m_JointCount;
        [SerializeField] private Vector2 m_Position;
        [SerializeField] private float m_Rotation;
        [SerializeField] private Vector2 m_LinearVelocity;
        [SerializeField] private float m_AngularVelocity;

        // Editor-mirror of the runtime callback counter, Play mode only; see PhysicsPose.bodyUpdate.
        [SerializeField] private int m_BodyUpdate;

        private Foldout m_InfoFoldout;

        // Rebuilds the inline definition panel, so a play-mode change can re-run it with the right field list.
        // Owned by CreateInspectorGUI, which captures the panel and the property the rebuild needs; null until the inspector is built.
        private Action m_RebuildDefinitionPanel;

        // The body definition's Transform Write Mode serialized backing-field name, derived from the enum type so a rename is compile-checked.
        // The serialized name is m_ + the type name, which resolves to "m_TransformWriteMode".
        // The public property transformWriteMode is camelCase and the private backing field is not nameof-reachable.
        private const string WriteModeFieldName = "m_" + nameof(PhysicsBody.TransformWriteMode);

        // The local definition's Transform Write Mode property path, used to locate and track that field.
        private static readonly string WriteModePropertyPath = $"{nameof(PhysicsPose.m_Definition)}.{WriteModeFieldName}";

        // The body definition's Body Type serialized backing-field name, derived the same way, resolving to "m_BodyType".
        private const string BodyTypeFieldName = "m_" + nameof(PhysicsBody.BodyType);

        // The local definition's Body Type property path, tracked so the Transform Write hint re-evaluates when the type changes.
        private static readonly string BodyTypePropertyPath = $"{nameof(PhysicsPose.m_Definition)}.{BodyTypeFieldName}";

        #endregion
    }
}
