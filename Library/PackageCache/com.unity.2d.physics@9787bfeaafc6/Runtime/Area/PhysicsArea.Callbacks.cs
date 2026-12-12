using System;
using System.Threading;

using UnityEngine;
using UnityEngine.Events;

namespace Unity.U2D.Physics
{
    // Callback dispatch: how this area's shape contact/trigger callbacks are routed, and the UnityEvents fired in Events mode.
    public abstract partial class PhysicsArea
    {
        /// <summary>
        /// How this area's shape callbacks are dispatched.
        /// </summary>
        public enum CallbackSourceType
        {
            /// <summary>
            /// No callbacks are dispatched from this area.
            /// </summary>
            /// <remarks>
            /// The shapes register no callback target, so nothing is delivered regardless of the shape's contact or trigger event settings.
            /// </remarks>
            Off,

            /// <summary>
            /// Sends area-centric callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsAreaCallbacks"/> interfaces, working with resolved areas rather than shapes.
            /// </remarks>
            Area,

            /// <summary>
            /// Sends raw engine callbacks to the explicitly assigned callback target.
            /// </summary>
            /// <remarks>
            /// The target object implements the relevant <see cref="PhysicsCallbacks"/> interfaces itself, working with the shape-level physics API.
            /// </remarks>
            Shapes,

            /// <summary>
            /// This component receives the callbacks and invokes its own area-centric UnityEvents.
            /// </summary>
            /// <remarks>
            /// Methods can be wired up in the inspector with no script of your own.
            /// </remarks>
            Events
        }

        // A UnityEvent carrying a PhysicsAreaCallbacks.ContactBeginEvent.
        // Serialized so the Events callback source can be wired up in the inspector; not part of the public surface.
        [Serializable]
        internal sealed class ContactBeginUnityEvent : UnityEvent<PhysicsAreaCallbacks.ContactBeginEvent>
        {
        }

        // A UnityEvent carrying a PhysicsAreaCallbacks.ContactEndEvent.
        [Serializable]
        internal sealed class ContactEndUnityEvent : UnityEvent<PhysicsAreaCallbacks.ContactEndEvent>
        {
        }

        // A UnityEvent carrying a PhysicsAreaCallbacks.TriggerBeginEvent.
        [Serializable]
        internal sealed class TriggerBeginUnityEvent : UnityEvent<PhysicsAreaCallbacks.TriggerBeginEvent>
        {
        }

        // A UnityEvent carrying a PhysicsAreaCallbacks.TriggerEndEvent.
        [Serializable]
        internal sealed class TriggerEndUnityEvent : UnityEvent<PhysicsAreaCallbacks.TriggerEndEvent>
        {
        }

        /// <summary>
        /// How this area's shape callbacks are dispatched: raw engine callbacks to an explicit target (Shapes), area-centric callbacks to an explicit target (Area), or this component's own area-centric UnityEvents (Events).
        /// </summary>
        /// <remarks>
        /// Changing this does not take effect until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        public CallbackSourceType callbackSource
        {
            get => m_CallbackSource;
            set => m_CallbackSource = value;
        }

        /// <summary>
        /// The explicit callback receiver.
        /// </summary>
        /// <remarks>
        /// Used when <see cref="callbackSource"/> is <see cref="CallbackSourceType.Shapes"/> or <see cref="CallbackSourceType.Area"/>.
        /// Assigning a non-null value throws unless <see cref="callbackSource"/> is already <see cref="CallbackSourceType.Shapes"/> or <see cref="CallbackSourceType.Area"/>, so set the source first; clearing to null is always allowed.
        /// Assigning any physics component throws, since those receive callbacks rather than handling them.
        /// Changing this does not take effect until you call <see cref="ApplyDefinition"/>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">Thrown when assigning a non-null value while <see cref="callbackSource"/> uses neither <see cref="CallbackSourceType.Shapes"/> nor <see cref="CallbackSourceType.Area"/>.</exception>
        /// <exception cref="ArgumentException">Thrown when assigning a physics component.</exception>
        public MonoBehaviour callbackTarget
        {
            get => m_CallbackTarget;
            set
            {
                if (value != null)
                {
                    PhysicsSourceGuard.Require(callbackSource == CallbackSourceType.Shapes || callbackSource == CallbackSourceType.Area, nameof(callbackTarget), nameof(callbackSource), $"{nameof(CallbackSourceType.Shapes)} or {nameof(CallbackSourceType.Area)}");

                    if (PhysicsCallbackTarget.IsPackageComponent(value))
                        throw new ArgumentException($"Cannot set '{nameof(callbackTarget)}' to a {value.GetType().Name}: a physics component receives callbacks rather than handling them, so they would never reach your own code.", nameof(value));
                }

                m_CallbackTarget = value;
            }
        }

        // The callback target to actually dispatch to, which is never one of the package's own components.
        private MonoBehaviour dispatchTarget => PhysicsCallbackTarget.Dispatchable(m_CallbackTarget);

        /// <summary>
        /// Whether area callbacks fire only when both sides resolve to an area.
        /// </summary>
        /// <remarks>
        /// Used in <see cref="CallbackSourceType.Area"/> and <see cref="CallbackSourceType.Events"/> modes.
        /// A dispatch-time filter, read when the callback fires; it never touches the native shape, so changing it takes effect immediately.
        /// When false, a callback still fires if the other shape is a non-area shape, and that shape's area reference is null.
        /// </remarks>
        public bool areasOnly
        {
            get => m_AreasOnly;
            set => m_AreasOnly = value;
        }

        /// <summary>
        /// The native shape callback target to set on each shape this area builds.
        /// </summary>
        /// <remarks>
        /// Returns null for Off, which registers no target at all, so the engine reports nothing for these shapes.
        /// Outside the editor, Shapes mode returns <see cref="dispatchTarget"/> directly, routing raw engine callbacks with no indirection. In the editor this component always intercepts instead, even in Shapes mode, so every mode's dispatches can be counted for the Info foldout.
        /// Area and Events always return this component, which resolves areas and relays to the interface target or the UnityEvents.
        /// </remarks>
        protected object resolvedCallbackTarget
        {
            get
            {
                if (callbackSource == CallbackSourceType.Off)
                    return null;

#if UNITY_EDITOR
                return this;
#else
                return callbackSource == CallbackSourceType.Shapes ? dispatchTarget : this;
#endif
            }
        }

        // Shape contact/trigger callbacks the engine delivers to this component when callbackSource is Area or Events (and, in the editor only, Shapes too).
        // Each impl resolves the owning area on both sides, applies the Areas Only filter, builds the area-centric event, then dispatches to the interface target (Area) or this component's UnityEvents (Events).
        // Explicit interface implementations: this is plumbing, not part of the public surface.
        // Outside the editor, Shapes mode never reaches these (the engine calls the explicit target directly; see resolvedCallbackTarget).
        void PhysicsCallbacks.IContactCallback.OnContactBegin2D(PhysicsEvents.ContactBeginEvent beginEvent)
        {
#if UNITY_EDITOR
            // Editor-only: forward the untouched engine event to the raw target so its dispatch can still be counted.
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.IContactCallback rawTarget)
                {
                    rawTarget.OnContactBegin2D(beginEvent);
                    contactBegin++;
                }

                return;
            }
#endif

            // Only the first contact between the two areas' groups begins the area-level contact; later shape pairs of the same pairing are dropped.
            // The engine stamps every event as first when the world disallows event grouping, so per-shape delivery resumes when that option is off.
            if (!beginEvent.firstGroup)
                return;

            if (!TryResolveAreas(beginEvent.shapeA, beginEvent.shapeB, out var areaA, out var areaB))
                return;

            var areaEvent = new PhysicsAreaCallbacks.ContactBeginEvent(areaA, areaB, beginEvent);
            if (callbackSource == CallbackSourceType.Area)
            {
                if (dispatchTarget is PhysicsAreaCallbacks.IContactCallback target)
                {
                    target.OnContactBegin2D(areaEvent);
#if UNITY_EDITOR
                    contactBegin++;
#endif
                }
            }
            else
            {
                onContactBegin.Invoke(areaEvent);
#if UNITY_EDITOR
                contactBegin++;
#endif
            }
        }

        void PhysicsCallbacks.IContactCallback.OnContactEnd2D(PhysicsEvents.ContactEndEvent endEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.IContactCallback rawTarget)
                {
                    rawTarget.OnContactEnd2D(endEvent);
                    contactEnd++;
                }

                return;
            }
#endif

            // Only the last contact between the two areas' groups ends the area-level contact; earlier shape pairs of the same pairing are dropped.
            // The engine stamps every event as last when the world disallows event grouping, so per-shape delivery resumes when that option is off.
            if (!endEvent.lastGroup)
                return;

            if (!TryResolveAreas(endEvent.shapeA, endEvent.shapeB, out var areaA, out var areaB))
                return;

            var areaEvent = new PhysicsAreaCallbacks.ContactEndEvent(areaA, areaB, endEvent);
            if (callbackSource == CallbackSourceType.Area)
            {
                if (dispatchTarget is PhysicsAreaCallbacks.IContactCallback target)
                {
                    target.OnContactEnd2D(areaEvent);
#if UNITY_EDITOR
                    contactEnd++;
#endif
                }
            }
            else
            {
                onContactEnd.Invoke(areaEvent);
#if UNITY_EDITOR
                contactEnd++;
#endif
            }
        }

        void PhysicsCallbacks.ITriggerCallback.OnTriggerBegin2D(PhysicsEvents.TriggerBeginEvent beginEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.ITriggerCallback rawTarget)
                {
                    rawTarget.OnTriggerBegin2D(beginEvent);
                    triggerBegin++;
                }

                return;
            }
#endif

            // Only the first event between the two areas' groups begins the area-level trigger; later shape pairs of the same pairing are dropped.
            // The engine stamps every event as first when the world disallows event grouping, so per-shape delivery resumes when that option is off.
            if (!beginEvent.firstGroup)
                return;

            if (!TryResolveAreas(beginEvent.triggerShape, beginEvent.visitorShape, out var triggerArea, out var visitorArea))
                return;

            var areaEvent = new PhysicsAreaCallbacks.TriggerBeginEvent(triggerArea, visitorArea, beginEvent);
            if (callbackSource == CallbackSourceType.Area)
            {
                if (dispatchTarget is PhysicsAreaCallbacks.ITriggerCallback target)
                {
                    target.OnTriggerBegin2D(areaEvent);
#if UNITY_EDITOR
                    triggerBegin++;
#endif
                }
            }
            else
            {
                onTriggerBegin.Invoke(areaEvent);
#if UNITY_EDITOR
                triggerBegin++;
#endif
            }
        }

        void PhysicsCallbacks.ITriggerCallback.OnTriggerEnd2D(PhysicsEvents.TriggerEndEvent endEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.ITriggerCallback rawTarget)
                {
                    rawTarget.OnTriggerEnd2D(endEvent);
                    triggerEnd++;
                }

                return;
            }
#endif

            // Only the last event between the two areas' groups ends the area-level trigger; earlier shape pairs of the same pairing are dropped.
            // The engine stamps every event as last when the world disallows event grouping, so per-shape delivery resumes when that option is off.
            if (!endEvent.lastGroup)
                return;

            if (!TryResolveAreas(endEvent.triggerShape, endEvent.visitorShape, out var triggerArea, out var visitorArea))
                return;

            var areaEvent = new PhysicsAreaCallbacks.TriggerEndEvent(triggerArea, visitorArea, endEvent);
            if (callbackSource == CallbackSourceType.Area)
            {
                if (dispatchTarget is PhysicsAreaCallbacks.ITriggerCallback target)
                {
                    target.OnTriggerEnd2D(areaEvent);
#if UNITY_EDITOR
                    triggerEnd++;
#endif
                }
            }
            else
            {
                onTriggerEnd.Invoke(areaEvent);
#if UNITY_EDITOR
                triggerEnd++;
#endif
            }
        }

        // These fire per contact update rather than on a begin or end, so there is no group stamp to filter on and every shape pair is delivered.
        // Events mode has no form of these, because a UnityEvent cannot pass the event by reference and the manifold edit would be lost.
        void PhysicsCallbacks.IPreContactCallback.OnPreContact2D(ref PhysicsEvents.PreContactEvent preContactEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.IPreContactCallback rawTarget)
                {
                    rawTarget.OnPreContact2D(ref preContactEvent);
                    Interlocked.Increment(ref preContact);
                }

                return;
            }
#endif

            if (callbackSource != CallbackSourceType.Area)
                return;

            if (!TryResolveAreas(preContactEvent.shapeA, preContactEvent.shapeB, out var areaA, out var areaB))
                return;

            if (dispatchTarget is not PhysicsAreaCallbacks.IPreContactCallback target)
                return;

            // The area event carries a copy of the engine event, so write it back afterwards or the manifold edit never reaches the solver.
            var areaEvent = new PhysicsAreaCallbacks.PreContactEvent(areaA, areaB, preContactEvent);
            target.OnPreContact2D(ref areaEvent);
            preContactEvent = areaEvent.preContactEvent;

#if UNITY_EDITOR
            Interlocked.Increment(ref preContact);
#endif
        }

        bool PhysicsCallbacks.IPreContinuousCallback.OnPreContinuous2D(PhysicsEvents.PreContinuousEvent preContinuousEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.IPreContinuousCallback rawTarget)
                {
                    Interlocked.Increment(ref preContinuous);
                    return rawTarget.OnPreContinuous2D(preContinuousEvent);
                }

                return true;
            }
#endif

            if (callbackSource != CallbackSourceType.Area)
                return true;

            if (!TryResolveAreas(preContinuousEvent.shapeA, preContinuousEvent.shapeB, out var areaA, out var areaB))
                return true;

            if (dispatchTarget is not PhysicsAreaCallbacks.IPreContinuousCallback target)
                return true;

#if UNITY_EDITOR
            Interlocked.Increment(ref preContinuous);
#endif

            return target.OnPreContinuous2D(new PhysicsAreaCallbacks.PreContinuousEvent(areaA, areaB, preContinuousEvent));
        }

        // Runs before the pair has a contact at all, so there is no group stamp to filter on and every shape pair is delivered.
        // Events mode has no form of this, because the decision has to be returned and a UnityEvent has no return value.
        bool PhysicsCallbacks.IContactFilterCallback.OnContactFilter2D(PhysicsEvents.ContactFilterEvent contactFilterEvent)
        {
#if UNITY_EDITOR
            if (callbackSource == CallbackSourceType.Shapes)
            {
                if (dispatchTarget is PhysicsCallbacks.IContactFilterCallback rawTarget)
                {
                    Interlocked.Increment(ref contactFilter);
                    return rawTarget.OnContactFilter2D(contactFilterEvent);
                }

                return true;
            }
#endif

            if (callbackSource != CallbackSourceType.Area)
                return true;

            if (!TryResolveAreas(contactFilterEvent.shapeA, contactFilterEvent.shapeB, out var areaA, out var areaB))
                return true;

            if (dispatchTarget is not PhysicsAreaCallbacks.IContactFilterCallback target)
                return true;

#if UNITY_EDITOR
            Interlocked.Increment(ref contactFilter);
#endif

            return target.OnContactFilter2D(new PhysicsAreaCallbacks.ContactFilterEvent(areaA, areaB, contactFilterEvent));
        }

        // Resolve each shape's owning area, dropping the callback when Areas Only is set and either side is not an area.
        // The side this component owns always resolves to an area; only the other shape can be null (a non-area shape).
        private bool TryResolveAreas(PhysicsShape shapeA, PhysicsShape shapeB, out PhysicsArea areaA, out PhysicsArea areaB)
        {
            areaA = shapeA.isValid ? shapeA.owner as PhysicsArea : null;
            areaB = shapeB.isValid ? shapeB.owner as PhysicsArea : null;

            return !areasOnly || (areaA != null && areaB != null);
        }
    }
}
