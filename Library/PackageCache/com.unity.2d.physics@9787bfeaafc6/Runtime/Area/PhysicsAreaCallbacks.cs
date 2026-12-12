namespace Unity.U2D.Physics
{
    /// <summary>
    /// Lets you react to contacts and trigger overlaps in terms of the area components you placed, rather than the lower-level shapes the engine reports.
    /// Implement <see cref="IContactCallback"/> or <see cref="ITriggerCallback"/> on a class, then set an area's Callback Source to Area and point it at that object. If you would rather not write a script at all, set Callback Source to Events instead and wire the methods up in the Inspector.
    /// </summary>
    /// <remarks>
    /// Each event names the <see cref="PhysicsArea"/> on both sides, worked out from which area owns each shape, and also carries the original engine event so the shape-level detail is still there when you need it.
    /// A class can implement these interfaces and the engine <see cref="PhysicsCallbacks"/> interfaces at the same time. The methods share names, such as <c>OnContactBegin2D</c>, but differ in their parameter type, so the compiler keeps them apart.
    /// </remarks>
    public readonly struct PhysicsAreaCallbacks
    {
        #region Events

        /// <summary>
        /// Reports a beginning contact between the shapes of two PhysicsArea components.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// </remarks>
        public readonly struct ContactBeginEvent
        {
            /// <summary>
            /// The area owning the first shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactBeginEvent.shapeA"/>.
            /// </remarks>
            public PhysicsArea areaA { get; }

            /// <summary>
            /// The area owning the second shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactBeginEvent.shapeB"/>.
            /// </remarks>
            public PhysicsArea areaB { get; }

            /// <summary>
            /// The original engine event, carrying the shape-level contact data.
            /// </summary>
            public PhysicsEvents.ContactBeginEvent beginEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal ContactBeginEvent(PhysicsArea areaA, PhysicsArea areaB, PhysicsEvents.ContactBeginEvent beginEvent)
            {
                this.areaA = areaA;
                this.areaB = areaB;
                this.beginEvent = beginEvent;
            }
        }

        /// <summary>
        /// Reports an ending contact between the shapes of two PhysicsArea components.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// </remarks>
        public readonly struct ContactEndEvent
        {
            /// <summary>
            /// The area owning the first shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactEndEvent.shapeA"/>.
            /// </remarks>
            public PhysicsArea areaA { get; }

            /// <summary>
            /// The area owning the second shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactEndEvent.shapeB"/>.
            /// </remarks>
            public PhysicsArea areaB { get; }

            /// <summary>
            /// The original engine event, carrying the shape-level contact data.
            /// </summary>
            public PhysicsEvents.ContactEndEvent endEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal ContactEndEvent(PhysicsArea areaA, PhysicsArea areaB, PhysicsEvents.ContactEndEvent endEvent)
            {
                this.areaA = areaA;
                this.areaB = areaB;
                this.endEvent = endEvent;
            }
        }

        /// <summary>
        /// Reports a PhysicsArea beginning to overlap a trigger PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// </remarks>
        public readonly struct TriggerBeginEvent
        {
            /// <summary>
            /// The area owning the trigger shape.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.TriggerBeginEvent.triggerShape"/>.
            /// </remarks>
            public PhysicsArea triggerArea { get; }

            /// <summary>
            /// The area owning the shape that entered the trigger.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.TriggerBeginEvent.visitorShape"/>.
            /// </remarks>
            public PhysicsArea visitorArea { get; }

            /// <summary>
            /// The original engine event, carrying the shape-level trigger data.
            /// </summary>
            public PhysicsEvents.TriggerBeginEvent beginEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal TriggerBeginEvent(PhysicsArea triggerArea, PhysicsArea visitorArea, PhysicsEvents.TriggerBeginEvent beginEvent)
            {
                this.triggerArea = triggerArea;
                this.visitorArea = visitorArea;
                this.beginEvent = beginEvent;
            }
        }

        /// <summary>
        /// Reports a PhysicsArea ending its overlap with a trigger PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// </remarks>
        public readonly struct TriggerEndEvent
        {
            /// <summary>
            /// The area owning the trigger shape.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.TriggerEndEvent.triggerShape"/>.
            /// </remarks>
            public PhysicsArea triggerArea { get; }

            /// <summary>
            /// The area owning the shape that left the trigger.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.TriggerEndEvent.visitorShape"/>.
            /// </remarks>
            public PhysicsArea visitorArea { get; }

            /// <summary>
            /// The original engine event, carrying the shape-level trigger data.
            /// </summary>
            public PhysicsEvents.TriggerEndEvent endEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal TriggerEndEvent(PhysicsArea triggerArea, PhysicsArea visitorArea, PhysicsEvents.TriggerEndEvent endEvent)
            {
                this.triggerArea = triggerArea;
                this.visitorArea = visitorArea;
                this.endEvent = endEvent;
            }
        }

        /// <summary>
        /// Reports a contact between the shapes of two PhysicsArea components that is about to be solved, giving the opportunity to modify it first.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// This is not a readonly struct, because the contact manifold it carries is meant to be modified.
        /// </remarks>
        public struct PreContactEvent
        {
            /// <summary>
            /// The area owning the first shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.PreContactEvent.shapeA"/>.
            /// </remarks>
            public PhysicsArea areaA { get; }

            /// <summary>
            /// The area owning the second shape in the contact.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.PreContactEvent.shapeB"/>.
            /// </remarks>
            public PhysicsArea areaB { get; }

            /// <summary>
            /// The original engine event, carrying the shape-level contact data and the contact manifold.
            /// Modify the manifold on this to change the contact before it is solved.
            /// </summary>
            public PhysicsEvents.PreContactEvent preContactEvent;

            /// <summary>
            /// Cancels the contact so it is not solved this step.
            /// </summary>
            public void Cancel() => preContactEvent.Cancel();

            // Built by the area relay after resolving each shape's owner.
            internal PreContactEvent(PhysicsArea areaA, PhysicsArea areaB, PhysicsEvents.PreContactEvent preContactEvent)
            {
                this.areaA = areaA;
                this.areaB = areaB;
                this.preContactEvent = preContactEvent;
            }
        }

        /// <summary>
        /// Reports that a fast-moving shape of a PhysicsArea component is predicted to hit the shape of another PhysicsArea component this step.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// </remarks>
        public readonly struct PreContinuousEvent
        {
            /// <summary>
            /// The area owning the first shape in the predicted hit.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.PreContinuousEvent.shapeA"/>.
            /// </remarks>
            public PhysicsArea areaA { get; }

            /// <summary>
            /// The area owning the second shape in the predicted hit.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.PreContinuousEvent.shapeB"/>.
            /// </remarks>
            public PhysicsArea areaB { get; }

            /// <summary>
            /// The original engine event, carrying the predicted point of impact and its normal.
            /// </summary>
            public PhysicsEvents.PreContinuousEvent preContinuousEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal PreContinuousEvent(PhysicsArea areaA, PhysicsArea areaB, PhysicsEvents.PreContinuousEvent preContinuousEvent)
            {
                this.areaA = areaA;
                this.areaB = areaB;
                this.preContinuousEvent = preContinuousEvent;
            }
        }

        /// <summary>
        /// Reports that the shapes of two PhysicsArea components have been found touching, before the contact between them is created.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/> and <see cref="IContactFilterCallback"/>.
        /// </remarks>
        public readonly struct ContactFilterEvent
        {
            /// <summary>
            /// The area owning the first shape that was found touching.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactFilterEvent.shapeA"/>.
            /// </remarks>
            public PhysicsArea areaA { get; }

            /// <summary>
            /// The area owning the second shape that was found touching.
            /// </summary>
            /// <remarks>
            /// Matches <see cref="PhysicsEvents.ContactFilterEvent.shapeB"/>.
            /// </remarks>
            public PhysicsArea areaB { get; }

            /// <summary>
            /// The original engine event, carrying the two shapes and the world they are in.
            /// </summary>
            public PhysicsEvents.ContactFilterEvent contactFilterEvent { get; }

            // Built by the area relay after resolving each shape's owner.
            internal ContactFilterEvent(PhysicsArea areaA, PhysicsArea areaB, PhysicsEvents.ContactFilterEvent contactFilterEvent)
            {
                this.areaA = areaA;
                this.areaB = areaB;
                this.contactFilterEvent = contactFilterEvent;
            }
        }

        #endregion

        #region Interfaces

        /// <summary>
        /// Implement this interface on a callback target to receive area-centric contact callbacks from a PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// The area delivers these callbacks when its <c>Callback Source</c> is set to <c>Area</c> and this object is its callback target.
        /// </remarks>
        public interface IContactCallback
        {
            /// <summary>
            /// Called when a contact involving one of the area's shapes begins.
            /// </summary>
            /// <param name="beginEvent">The area-centric contact begin event.</param>
            public void OnContactBegin2D(ContactBeginEvent beginEvent);

            /// <summary>
            /// Called when a contact involving one of the area's shapes ends.
            /// </summary>
            /// <param name="endEvent">The area-centric contact end event.</param>
            public void OnContactEnd2D(ContactEndEvent endEvent);
        }

        /// <summary>
        /// Implement this interface on a callback target to receive area-centric trigger callbacks from a PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// The area delivers these callbacks when its <c>Callback Source</c> is set to <c>Area</c> and this object is its callback target.
        /// An area receives them whether it owns the trigger shape or the visiting shape, so check <see cref="TriggerBeginEvent.triggerArea"/> and <see cref="TriggerBeginEvent.visitorArea"/> to tell which side it is on.
        /// </remarks>
        public interface ITriggerCallback
        {
            /// <summary>
            /// Called when one of the area's shapes begins overlapping a trigger.
            /// </summary>
            /// <param name="beginEvent">The area-centric trigger begin event.</param>
            public void OnTriggerBegin2D(TriggerBeginEvent beginEvent);

            /// <summary>
            /// Called when one of the area's shapes stops overlapping a trigger.
            /// </summary>
            /// <param name="endEvent">The area-centric trigger end event.</param>
            public void OnTriggerEnd2D(TriggerEndEvent endEvent);
        }

        /// <summary>
        /// Implement this interface on a callback target to receive area-centric pre-contact callbacks from a PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// The area delivers these callbacks when its <c>Callback Source</c> is set to <c>Area</c> and this object is its callback target.
        /// The area must also have its <c>Pre Contact Callbacks</c> option set, as must the world it is simulated in.
        /// This runs while the simulation is stepping and can be called from any thread, so the implementation must be thread-safe. Changing the manifold on the event is what the callback is for and is safe, but the world is write locked for the duration, so writing to a body, shape or joint deadlocks, and a query against the world can corrupt it or crash. Keep everything else to simple reads such as <see cref="PhysicsShape.ownerUserData"/>.
        /// </remarks>
        public interface IPreContactCallback
        {
            /// <summary>
            /// Called when a contact involving one of the area's shapes is updated, before it is solved.
            /// </summary>
            /// <param name="preContactEvent">The area-centric pre-contact event, passed by reference so its manifold can be modified.</param>
            public void OnPreContact2D(ref PreContactEvent preContactEvent);
        }

        /// <summary>
        /// Implement this interface on a callback target to receive area-centric pre-continuous callbacks from a PhysicsArea.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// The area delivers these callbacks when its <c>Callback Source</c> is set to <c>Area</c> and this object is its callback target.
        /// The area must also have its <c>Pre Contact Callbacks</c> option set, as must the world it is simulated in.
        /// This runs while the simulation is stepping and can be called from any thread, so the implementation must be thread-safe. The world is write locked for the duration, so writing to a body, shape or joint deadlocks, and a query against the world can corrupt it or crash. Keep to simple reads such as <see cref="PhysicsShape.ownerUserData"/>, and encode anything else the decision needs there beforehand.
        /// </remarks>
        public interface IPreContinuousCallback
        {
            /// <summary>
            /// Called when one of the area's fast-moving shapes is predicted to hit another shape this step.
            /// </summary>
            /// <param name="preContinuousEvent">The area-centric pre-continuous event.</param>
            /// <returns>True to stop the shape at the predicted point of impact, false to let it continue.</returns>
            public bool OnPreContinuous2D(PreContinuousEvent preContinuousEvent);
        }

        /// <summary>
        /// Implement this interface on a callback target to decide, per pair of areas, whether a contact between them is created at all.
        /// </summary>
        /// <remarks>
        /// See <see cref="PhysicsArea"/>.
        /// The area delivers this callback when its <c>Callback Source</c> is set to <c>Area</c> and this object is its callback target.
        /// The area must also have its <c>Contact Filter Callbacks</c> option set, as must the world it is simulated in, and it applies to Dynamic bodies only.
        /// This runs while the simulation is stepping and can be called from any thread, so the implementation must be thread-safe. The world is write locked for the duration, so any write to a body, shape or joint deadlocks, and a query against the world can corrupt it or crash. Keep to simple reads such as <see cref="PhysicsShape.ownerUserData"/>, and encode anything else the decision needs there beforehand.
        /// Unlike the other area callbacks, this one runs before the pair has a contact, so it reports each shape pair rather than being grouped per area pair.
        /// </remarks>
        public interface IContactFilterCallback
        {
            /// <summary>
            /// Called when two of the areas' shapes are found touching, to decide whether the contact between them is created.
            /// </summary>
            /// <param name="contactFilterEvent">The area-centric contact filter event.</param>
            /// <returns>True to create the contact, false to discard it so it is never solved.</returns>
            public bool OnContactFilter2D(ContactFilterEvent contactFilterEvent);
        }

        #endregion
    }
}
