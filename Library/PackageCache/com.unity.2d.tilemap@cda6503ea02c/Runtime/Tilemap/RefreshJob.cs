using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Unity.Tilemaps
{
    [BurstCompile]
    internal struct RefreshJob : IJobParallelForBatch
    {
        [NativeSetThreadIndex]
        private int m_ThreadIndex;

        public EntityId tilemapEntityId;

        [ReadOnly] public NativeArray<int3> inPositions;
        [ReadOnly] public NativeArray<EntityId> inOldTileIds;
        [ReadOnly] public NativeArray<EntityId> inNewTileIds;
        [ReadOnly] public NativeHashMap<EntityId, int> inIdToIndexMap;
        [DeallocateOnJobCompletion]
        [ReadOnly] public NativeArray<int> inStructDataStart;
        [DeallocateOnJobCompletion]
        [ReadOnly] public NativeArray<byte> inTileStructDatas;
        [DeallocateOnJobCompletion]
        [ReadOnly] public NativeArray<FunctionPointer<EntityIdTileBase.RefreshTileJobDelegate>> inFunctionPointers;

        // Array backend (used when useBitset == 0). Each batch writes into its own disjoint region
        // [startIndex * perCellStride, (startIndex + count) * perCellStride) with a plain cursor, so
        // no atomics are needed. Unused slots keep their sentinel value.
        [NativeDisableUnsafePtrRestriction]
        public unsafe int3* outArray;
        public int perCellStride;

        // Bitset backend (used when useBitset != 0). outBits points at the packed bit buffer for
        // the bounding box [outBitsMin, outBitsMin + outBitsSize).
        public int useBitset;
        [NativeDisableUnsafePtrRestriction]
        public unsafe long* outBits;
        public int3 outBitsMin;
        public int3 outBitsSize;

        [BurstCompile]
        private unsafe void ExecuteList(int startIndex, int count, NativeArray<EntityId> tileIds, ref TilemapRefreshStruct tilemapRefreshStruct)
        {
            var currentStart = startIndex;
            var currentTileId = tileIds[startIndex];

            for (int i = 1; i < count; i++)
            {
                var currentIndex = startIndex + i;
                var tileId = tileIds[startIndex + i];
                if (currentTileId != tileId)
                {
                    if (currentTileId != EntityId.None)
                    {
                        var position = (int3*) inPositions.GetUnsafeReadOnlyPtr() + currentStart;
                        var tileIdx = inIdToIndexMap[currentTileId];
                        if (tileIdx >= 0)
                        {
                            var tileStructData = (byte*) inTileStructDatas.GetUnsafeReadOnlyPtr() + inStructDataStart[tileIdx];
                            var function = inFunctionPointers[tileIdx];
                            function.Invoke(currentIndex - currentStart, position, tileStructData, ref tilemapRefreshStruct);
                        }
                    }
                    currentStart = currentIndex;
                    currentTileId = tileId;
                }
            }
            if (currentTileId != EntityId.None)
            {
                var position = (int3*) inPositions.GetUnsafeReadOnlyPtr() + currentStart;
                var tileIdx = inIdToIndexMap[currentTileId];
                if (tileIdx >= 0)
                {
                    var tileStructData = (byte*) inTileStructDatas.GetUnsafeReadOnlyPtr() + inStructDataStart[tileIdx];
                    var function = inFunctionPointers[tileIdx];
                    function.Invoke(startIndex + count - currentStart, position, tileStructData, ref tilemapRefreshStruct);
                }
            }
        }

        [BurstCompile]
        public unsafe void Execute(int startIndex, int count)
        {
            var tilemapRefreshStruct = useBitset != 0
                ? new TilemapRefreshStruct(tilemapEntityId, outBits, outBitsMin, outBitsSize)
                : new TilemapRefreshStruct(tilemapEntityId, outArray, startIndex * perCellStride);
            ExecuteList(startIndex, count, inOldTileIds, ref tilemapRefreshStruct);
            ExecuteList(startIndex, count, inNewTileIds, ref tilemapRefreshStruct);
        }
    }
}
