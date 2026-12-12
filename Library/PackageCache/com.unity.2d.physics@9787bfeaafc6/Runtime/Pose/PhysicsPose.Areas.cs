using Unity.Collections;
using UnityEngine;

namespace Unity.U2D.Physics
{
    // Enumerating the areas attached to this pose, without storing any of them.
    public sealed partial class PhysicsPose
    {
        /// <summary>
        /// The distinct areas whose shapes are attached to this pose's body.
        /// </summary>
        /// <remarks>
        /// The areas are read from the body's shapes, so this reports what physics actually holds rather than where the components sit in the hierarchy: an area anywhere in the scene that resolves to this pose is included.
        /// Enumerate it with <c>foreach</c>, which disposes the temporary native buffers it uses when the loop ends.
        /// A pose with no body yields nothing, which includes a pose in Composite Mode; read that pose's areas through its <see cref="composite"/> instead.
        /// See <see cref="body"/> and <see cref="compositeMode"/>.
        /// </remarks>
        public AreaEnumerable areas => new(m_Body);

        /// <summary>
        /// The <c>foreach</c> source returned by <see cref="areas"/>.
        /// </summary>
        public readonly struct AreaEnumerable
        {
            /// <summary>
            /// Begin enumerating.
            /// </summary>
            /// <returns>An enumerator over the distinct areas attached to the pose.</returns>
            public AreaEnumerator GetEnumerator() => new(m_Body);

            // Built by PhysicsPose.areas; holds only the body handle, so nothing is allocated until the enumeration starts.
            internal AreaEnumerable(PhysicsBody body) => m_Body = body;

            private readonly PhysicsBody m_Body;
        }

        /// <summary>
        /// Walks a pose's body shapes and reports each distinct owning area once.
        /// </summary>
        /// <remarks>
        /// A ref struct so its native buffers cannot outlive the loop, and so nothing is boxed onto the managed heap.
        /// </remarks>
        public ref struct AreaEnumerator
        {
            /// <summary>
            /// The area at the current position.
            /// </summary>
            public PhysicsArea Current { get; private set; }

            /// <summary>
            /// Advance to the next distinct area.
            /// </summary>
            /// <returns>False once every shape has been visited.</returns>
            public bool MoveNext()
            {
                // A shape whose owner is not an area, or an area already reported, is skipped rather than ending the walk.
                // Several shapes on one body commonly share an owner, so the seen set is what makes this report areas rather than shapes.
                while (++m_Index < m_Shapes.Length)
                {
                    if (m_Shapes[m_Index].owner is not PhysicsArea area)
                        continue;

                    if (!m_Seen.Add(area.GetEntityId()))
                        continue;

                    Current = area;
                    return true;
                }

                Current = null;
                return false;
            }

            /// <summary>
            /// Release the temporary native buffers; called for you when a <c>foreach</c> loop ends.
            /// </summary>
            public void Dispose()
            {
                if (m_Shapes.IsCreated)
                    m_Shapes.Dispose();

                if (m_Seen.IsCreated)
                    m_Seen.Dispose();
            }

            // An invalid body yields nothing: the shapes array is never created and the first MoveNext ends the walk.
            internal AreaEnumerator(PhysicsBody body)
            {
                Current = null;
                m_Index = -1;

                if (!body.isValid)
                {
                    m_Shapes = default;
                    m_Seen = default;
                    return;
                }

                m_Shapes = body.GetShapes();
                m_Seen = new NativeHashSet<EntityId>(body.shapeCount, Allocator.Temp);
            }

            private NativeArray<PhysicsShape> m_Shapes;
            private NativeHashSet<EntityId> m_Seen;
            private int m_Index;
        }
    }
}
