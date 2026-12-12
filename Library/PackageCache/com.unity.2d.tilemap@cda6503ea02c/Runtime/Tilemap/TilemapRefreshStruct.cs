using System;
using System.Threading;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;

namespace Unity.Tilemaps
{
    /// <summary>
    /// Struct containing Tilemap information for use in jobs to refresh Tiles
    /// </summary>
    [BurstCompile]
    public struct TilemapRefreshStruct
    {
        private EntityId m_TilemapEntityId;

        // Array backend: refreshed positions are written sequentially at m_Cursor into a region of a
        // preallocated buffer owned exclusively by this job batch, so writes need no atomics. The
        // positions (with duplicates) are filtered, sorted and deduped after the job.
        [NativeDisableUnsafePtrRestriction]
        private unsafe int3* m_OutArray;
        private int m_Cursor;

        // Bitset backend: a dense bit per cell in the bounding box [m_Min, m_Min + m_Size). Setting
        // an already-set bit is a no-op, so dedupe is automatic. m_Bits holds m_Size volume bits
        // packed into 64-bit words.
        [NativeDisableUnsafePtrRestriction]
        private unsafe long* m_Bits;
        private int3 m_Min;
        private int3 m_Size;

        private int m_UseBitset;

        internal unsafe TilemapRefreshStruct(EntityId tilemapEntityId, int3* outArray, int cursor)
        {
            m_TilemapEntityId = tilemapEntityId;
            m_OutArray = outArray;
            m_Cursor = cursor;
            m_Bits = null;
            m_Min = default;
            m_Size = default;
            m_UseBitset = 0;
        }

        internal unsafe TilemapRefreshStruct(EntityId tilemapEntityId, long* bits, int3 min, int3 size)
        {
            m_TilemapEntityId = tilemapEntityId;
            m_OutArray = null;
            m_Cursor = 0;
            m_Bits = bits;
            m_Min = min;
            m_Size = size;
            m_UseBitset = 1;
        }

        /// <summary>
        /// Refreshes the given position on the Tilemap
        /// </summary>
        /// <param name="position">Position to refresh on the Tilemap</param>
        public unsafe void RefreshTile(int3 position)
        {
            if (m_UseBitset != 0)
                SetBit(position);
            else
                m_OutArray[m_Cursor++] = position;
        }

        /// <summary>
        /// Refreshes the given positions on the Tilemap
        /// </summary>
        /// <param name="positions">Positions to refresh on the Tilemap</param>
        public unsafe void RefreshTiles(NativeArray<int3> positions)
        {
            if (m_UseBitset != 0)
            {
                for (var i = 0; i < positions.Length; i++)
                    SetBit(positions[i]);
            }
            else
            {
                var length = positions.Length;
                UnsafeUtility.MemCpy(m_OutArray + m_Cursor, positions.GetUnsafeReadOnlyPtr(), (long) length * UnsafeUtility.SizeOf<int3>());
                m_Cursor += length;
            }
        }

        /// <summary>
        /// Refreshes the given positions on the Tilemap
        /// </summary>
        /// <param name="positions">Positions to refresh on the Tilemap</param>
        public unsafe void RefreshTiles(NativeSlice<int3> positions)
        {
            if (m_UseBitset != 0)
            {
                foreach (var position in positions)
                    SetBit(position);
            }
            else
            {
                foreach (var position in positions)
                    m_OutArray[m_Cursor++] = position;
            }
        }

        private unsafe void SetBit(int3 position)
        {
            var local = position - m_Min;
            // The box is sized from each Tile's maxRefreshExtent, so all writes should land inside
            // it. This guard only prevents memory corruption if an extent is under-reported; a
            // triggered guard means maxRefreshExtent is too small for this Tile.
            if (math.any(local < 0) | math.any(local >= m_Size))
                return;

            var index = (local.z * m_Size.y + local.y) * m_Size.x + local.x;
            var mask = 1L << (index & 63);
            var word = m_Bits + (index >> 6);

            // Atomic OR via compare-exchange so concurrent jobs can set bits in the same word.
            long old;
            do
            {
                old = *word;
                if ((old & mask) == mask)
                    return;
            } while (Interlocked.CompareExchange(ref *word, old | mask, old) != old);
        }
    }
}
