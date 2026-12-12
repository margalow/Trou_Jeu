using System;
using System.Collections.Generic;

namespace Unity.U2D.Physics
{
    // A subscriber list backing a public event through custom add/remove accessors, replacing the compiler's multicast delegate storage.
    // Multicast Combine/Remove copies the whole invocation list per subscribe/unsubscribe, so an event whose subscriber count scales with live objects allocates O(N) per spawn/destroy.
    // This list keeps its capacity instead: subscribe appends and unsubscribe swap-back removes, so neither allocates once the capacity has grown.
    // Raising copies the subscribers into a per-depth dispatch buffer (capacity also retained) and iterates the copy.
    // Add/remove during a raise therefore affects the live list but never the raise in flight, matching multicast snapshot semantics.
    // Differences from multicast, both acceptable for the events this backs: dispatch order is unspecified (swap-back removal reorders), and access is main-thread only.
    internal sealed class PhysicsEventList
    {
        // Add a subscriber; duplicates are allowed and are invoked once per subscription, as with multicast.
        public void Add(Action handler)
        {
            if (handler == null)
                return;

            m_Subscribers.Add(handler);
        }

        // Remove a subscriber by delegate value equality, so a fresh delegate for the same target and method still matches, as with multicast.
        // The last occurrence is removed (the multicast rule) by swapping the final entry into its slot; a handler that was never added is ignored.
        public void Remove(Action handler)
        {
            if (handler == null)
                return;

            var index = m_Subscribers.LastIndexOf(handler);
            if (index < 0)
                return;

            var last = m_Subscribers.Count - 1;
            m_Subscribers[index] = m_Subscribers[last];
            m_Subscribers.RemoveAt(last);
        }

        // Invoke every current subscriber.
        // The subscriber list is snapshotted into a dispatch buffer first, so handlers can subscribe/unsubscribe (including themselves) without affecting this raise.
        // A handler exception stops the remaining handlers, matching multicast; the buffer still resets via finally so the list stays usable.
        public void Invoke()
        {
            var subscriberCount = m_Subscribers.Count;
            if (subscriberCount == 0)
                return;

            // A nested raise from inside a handler takes the next-depth buffer, so it cannot stomp the one iterating here.
            var buffer = RentDispatchBuffer();

            try
            {
                for (var i = 0; i < subscriberCount; i++)
                    buffer.Add(m_Subscribers[i]);

                for (var i = 0; i < subscriberCount; i++)
                    buffer[i]();
            }
            finally
            {
                buffer.Clear();
                --m_Depth;
            }
        }

        // Drop every subscriber, e.g. on code unload.
        public void Clear() => m_Subscribers.Clear();

        // How many subscriptions are currently held.
        public int count => m_Subscribers.Count;

        // Return the dispatch buffer for the current raise depth, growing the pool once per new depth ever reached.
        private List<Action> RentDispatchBuffer()
        {
            while (m_DispatchBuffers.Count <= m_Depth)
                m_DispatchBuffers.Add(new List<Action>());

            return m_DispatchBuffers[m_Depth++];
        }

        #region Internal

        private readonly List<Action> m_Subscribers = new();
        private readonly List<List<Action>> m_DispatchBuffers = new();
        private int m_Depth;

        #endregion
    }

    // The one-argument counterpart of PhysicsEventList, backing events of type Action<T>.
    // Same behavior throughout: retained-capacity add/swap-back-remove, per-depth snapshot dispatch, value-equality removal, main-thread only.
    internal sealed class PhysicsEventList<T>
    {
        // Add a subscriber; duplicates are allowed and are invoked once per subscription, as with multicast.
        public void Add(Action<T> handler)
        {
            if (handler == null)
                return;

            m_Subscribers.Add(handler);
        }

        // Remove a subscriber by delegate value equality; the last occurrence is swap-back removed, and a handler that was never added is ignored.
        public void Remove(Action<T> handler)
        {
            if (handler == null)
                return;

            var index = m_Subscribers.LastIndexOf(handler);
            if (index < 0)
                return;

            var last = m_Subscribers.Count - 1;
            m_Subscribers[index] = m_Subscribers[last];
            m_Subscribers.RemoveAt(last);
        }

        // Invoke every current subscriber with the argument, via a per-depth snapshot buffer (see the non-generic Invoke for the semantics).
        public void Invoke(T argument)
        {
            var subscriberCount = m_Subscribers.Count;
            if (subscriberCount == 0)
                return;

            var buffer = RentDispatchBuffer();

            try
            {
                for (var i = 0; i < subscriberCount; i++)
                    buffer.Add(m_Subscribers[i]);

                for (var i = 0; i < subscriberCount; i++)
                    buffer[i](argument);
            }
            finally
            {
                buffer.Clear();
                --m_Depth;
            }
        }

        // Drop every subscriber, e.g. on code unload.
        public void Clear() => m_Subscribers.Clear();

        // How many subscriptions are currently held.
        public int count => m_Subscribers.Count;

        // Return the dispatch buffer for the current raise depth, growing the pool once per new depth ever reached.
        private List<Action<T>> RentDispatchBuffer()
        {
            while (m_DispatchBuffers.Count <= m_Depth)
                m_DispatchBuffers.Add(new List<Action<T>>());

            return m_DispatchBuffers[m_Depth++];
        }

        #region Internal

        private readonly List<Action<T>> m_Subscribers = new();
        private readonly List<List<Action<T>>> m_DispatchBuffers = new();
        private int m_Depth;

        #endregion
    }
}
