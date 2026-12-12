using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;
using UnityEngine.Tilemaps;

[assembly: AlwaysLinkAssembly]

namespace Unity.Tilemaps
{
    [Preserve]
    [BurstCompile]
    internal class TilemapHelper : ITilemap
    {
        static ProfilerMarker s_RefreshTilePerfMarker = new ProfilerMarker("Tilemap.RefreshTile");
        static ProfilerMarker s_GetAllTileDataPerfMarker = new ProfilerMarker("Tilemap.GetAllTileData");
        static ProfilerMarker s_GetAllTileAnimationPerfMarker = new ProfilerMarker("Tilemap.GetAllTileAnimation");

        const int k_IndicesPerJob = 128;

        // Toggle the bitset backend for collecting unique refresh positions. When false, the
        // list+sort backend is always used. Kept as a switch so the two can be A/B compared.
        const bool k_UseBitset = true;

        // Maximum bounding-box volume (in cells) for which the bitset backend is used. 64M cells is
        // an 8MB bit buffer. Larger (i.e. sparse/scattered) regions fall back to list+sort so the
        // buffer never blows up.
        const long k_MaxBitsetVolume = 64L * 1024 * 1024;

        // The bitset backend is only chosen when its bit buffer is at most this multiple of the
        // list backend's worst-case buffer. It is allowed to use somewhat more memory than the list
        // because its writes and dedupe are cheaper (no sort). Raise it to favour the bitset,
        // lower it to favour list+sort; tune from profiling.
        const long k_BitsetMemoryBudgetFactor = 4;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void InitializeTilemapHelper()
        {
            ITilemap.RegisterCreateITilemapFunc(CreateInstance, 2);
        }

        private static ITilemap CreateInstance(Tilemap tilemap)
        {
            return new TilemapHelper(tilemap);
        }

        private struct RefreshThreadData
        {
            public NativeList<Vector3Int> m_RefreshPos;
        }

        private int m_RefreshThreadInitialCount;
        private NativeParallelHashMap<int, RefreshThreadData> m_RefreshThreadMap;

        public TilemapHelper(Tilemap tilemap) : base(tilemap)
        {
        }

        private static bool UseUnityJob(List<TileBase> tiles)
        {
            Profiler.BeginSample("TilemapHelper.Job.UseUnityJob");
            foreach (var tile in tiles)
            {
                if (tile != null && tile is not EntityIdTileBase)
                {
                    Profiler.EndSample();
                    return false;
                }
            }
            Profiler.EndSample();
            return true;
        }

        private static bool UseUnityJob(NativeArray<EntityId> tileIds)
        {
            Profiler.BeginSample("TilemapHelper.Job.UseUnityJob");
            foreach (var tileId in tileIds)
            {
                if (tileId == EntityId.None)
                    continue;

                var tile = Resources.EntityIdToObject(tileId);
                if (tile != null && tile is not EntityIdTileBase)
                {
                    Profiler.EndSample();
                    return false;
                }
            }
            Profiler.EndSample();
            return true;
        }

        internal override unsafe void HandleRefreshPositions(int count
            , NativeArray<EntityId> usedTileIds
            , NativeArray<EntityId> oldTilesIds
            , NativeArray<EntityId> newTilesIds
            , NativeArray<Vector3Int> positions)
        {
            using (s_RefreshTilePerfMarker.Auto())
            {
                var job = UseUnityJob(usedTileIds);
                if (job)
                {
                    Profiler.BeginSample("TilemapHelper.Job.PrepareRefreshPositions");
                    var positionsCount = positions.Length;
                    var structDataStart = new NativeArray<int>(usedTileIds.Length, Allocator.TempJob);
                    var refreshTileFunctionPointers =
                        new NativeArray<FunctionPointer<EntityIdTileBase.RefreshTileJobDelegate>>(usedTileIds.Length,
                            Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    var entityIdToIndexMap = new NativeHashMap<EntityId, int>(usedTileIds.Length, Allocator.TempJob);
                    var startIndex = 0;
                    var maxPerCell = 1;
                    var maxExtent = int3.zero;
                    for (var i = 0; i < usedTileIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTileIds[i]) as EntityIdTileBase;
                        var tileDataSize = 0;
                        var tileIndex = -1;
                        refreshTileFunctionPointers[i] = default;
                        if (tile != null)
                        {
                            tileDataSize = UnsafeUtility.SizeOf(tile.structType);
                            refreshTileFunctionPointers[i] = tile.refreshTileJobFunction;
                            maxPerCell = math.max(maxPerCell, tile.maxRefreshPositionCount);
                            maxExtent = math.max(maxExtent, tile.maxRefreshExtent);
                            tileIndex = i;
                        }
                        structDataStart[i] = startIndex;
                        startIndex += tileDataSize;
                        entityIdToIndexMap.Add(usedTileIds[i], tileIndex);
                    }

                    var tileStructDatas = new NativeArray<byte>(startIndex, Allocator.TempJob);
                    for (var i = 0; i < usedTileIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTileIds[i]) as EntityIdTileBase;
                        if (tile != null)
                        {
                            tile.CopyDataStruct(m_Tilemap, (byte*)tileStructDatas.GetUnsafePtr() + structDataStart[i]);
                        }
                    }

                    var tilemapEntityId = m_Tilemap.GetEntityId();

                    // Choose a backend for collecting unique refresh positions:
                    //  - Bitset: a dense bit per cell over the bounding box of the affected region.
                    //    Dedupe is automatic and writes are cheap; best when the box is compact.
                    //  - Array + sort: each job batch writes its (non-unique) positions into its own
                    //    disjoint region of a preallocated array using a plain cursor (no atomics),
                    //    then the array is filtered, sorted and deduped.
                    // The bitset is only used when its box is small enough; sparse edits produce a
                    // huge box and fall back to the array path.
                    var useBitset = false;
                    var boxMin = int3.zero;
                    var boxSize = int3.zero;
                    var bits = default(NativeArray<long>);

                    // Upper bound on non-unique writes for the array path: each cell can be refreshed
                    // from both its old and new Tile, each writing up to maxPerCell positions. This is
                    // also the per-cell stride used to give each batch a disjoint output region.
                    var perCellStride = maxPerCell * 2;
                    var maxWriteCount = positionsCount * perCellStride;

                    if (k_UseBitset && positionsCount > 0)
                    {
                        ComputeBounds(positions.Reinterpret<int3>(), out var rawMin, out var rawMax);
                        // +1 on X absorbs the Hexagonal odd-row offset applied during refresh.
                        var pad = maxExtent + new int3(1, 0, 0);

                        // Compute the box dimensions and volume in long so that extreme coordinate
                        // spans - especially likely once a Tile refreshes on the Z axis as well -
                        // cannot overflow int before the volume cap is applied.
                        var sizeX = (long) rawMax.x - rawMin.x + 2L * pad.x + 1;
                        var sizeY = (long) rawMax.y - rawMin.y + 2L * pad.y + 1;
                        var sizeZ = (long) rawMax.z - rawMin.z + 2L * pad.z + 1;
                        var volume = sizeX * sizeY * sizeZ;

                        // Prefer the bitset only when its buffer is no more than ~4x the list's
                        // worst-case buffer (it can afford a little more memory since its writes and
                        // dedupe are cheaper), and always within the absolute cap. Sparse edits - a
                        // large box holding few cells, the common failure mode in 3D - fall back to
                        // the list path where cost scales with cell count, not box volume.
                        var bitsetBytes = ((volume + 63) >> 6) * 8;
                        var listBytes = (long) maxWriteCount * UnsafeUtility.SizeOf<int3>();
                        if (volume > 0
                            && volume <= k_MaxBitsetVolume
                            && bitsetBytes <= listBytes * k_BitsetMemoryBudgetFactor)
                        {
                            useBitset = true;
                            // Safe to downcast now that volume is within the cap.
                            boxMin = rawMin - pad;
                            boxSize = new int3((int) sizeX, (int) sizeY, (int) sizeZ);
                            var wordCount = (int) ((volume + 63) >> 6);
                            bits = new NativeArray<long>(wordCount, Allocator.TempJob, NativeArrayOptions.ClearMemory);
                        }
                    }

                    // Array path buffer: allocated only when the bitset is not used. Filled with a
                    // sentinel so slots left unwritten by cells that refresh fewer than the maximum
                    // number of positions can be filtered out afterwards. Passed to the job as a raw
                    // pointer, so unlike a NativeContainer it needs no dummy value in bitset mode.
                    var positionsArray = default(NativeArray<int3>);
                    if (!useBitset)
                    {
                        positionsArray = new NativeArray<int3>(maxWriteCount, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                        var sentinel = new int3(int.MaxValue);
                        UnsafeUtility.MemCpyReplicate(positionsArray.GetUnsafePtr(), &sentinel, UnsafeUtility.SizeOf<int3>(), maxWriteCount);
                    }
                    Profiler.EndSample();

                    var refreshJob = new RefreshJob()
                    {
                        tilemapEntityId = tilemapEntityId,
                        inPositions = positions.Reinterpret<int3>(),
                        inOldTileIds = oldTilesIds,
                        inNewTileIds = newTilesIds,
                        inIdToIndexMap = entityIdToIndexMap,
                        inStructDataStart = structDataStart,
                        inTileStructDatas = tileStructDatas,
                        inFunctionPointers = refreshTileFunctionPointers,
                        useBitset = useBitset ? 1 : 0,
                        outArray = useBitset ? null : (int3*) positionsArray.GetUnsafePtr(),
                        perCellStride = perCellStride,
                        outBits = useBitset ? (long*) bits.GetUnsafePtr() : null,
                        outBitsMin = boxMin,
                        outBitsSize = boxSize,
                    };
                    var refreshJobHandle = refreshJob.ScheduleBatch(positionsCount, k_IndicesPerJob);
                    var disposeHandle = entityIdToIndexMap.Dispose(refreshJobHandle);
                    var combineHandle = JobHandle.CombineDependencies(refreshJobHandle, disposeHandle);
                    combineHandle.Complete();

                    if (useBitset)
                    {
                        Profiler.BeginSample("TilemapHelper.Job.CompactBitset");
                        CompactBitset((long*) bits.GetUnsafePtr(), bits.Length, boxMin, boxSize, out m_RefreshPos);
                        m_RefreshCount = m_RefreshPos.Length;
                        Profiler.EndSample();
                    }
                    else
                    {
                        Profiler.BeginSample("TilemapHelper.Job.Filter");
                        Filter((int3*) positionsArray.GetUnsafePtr(), maxWriteCount, out m_RefreshPos);
                        m_RefreshCount = m_RefreshPos.Length;
                        // The filtered positions may contain duplicates; flag that they still need
                        // sorting/deduping downstream.
                        m_NeedSort = true;
                        Profiler.EndSample();
                    }

                    Profiler.BeginSample("TilemapHelper.Job.RefreshStructDispose");
                    if (bits.IsCreated)
                        bits.Dispose();
                    if (positionsArray.IsCreated)
                        positionsArray.Dispose();
                    Profiler.EndSample();
                }
                else
                {
                    Profiler.BeginSample("TilemapHelper.NonJob.Refresh");
                    base.HandleRefreshPositions(count, usedTileIds, oldTilesIds, newTilesIds, positions);
                    Profiler.EndSample();
                }
            }
        }

        [BurstCompile]
        static unsafe void Filter(int3* data, int length, out NativeArray<Vector3Int> outPositions)
        {
            var sentinel = new int3(int.MaxValue);
            var n = 0;
            for (var i = 0; i < length; i++)
            {
                var v = data[i];
                if (!v.Equals(sentinel))
                    data[n++] = v;
            }

            outPositions = new NativeArray<Vector3Int>(n, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            if (n > 0)
                UnsafeUtility.MemCpy(outPositions.GetUnsafePtr(), data, (long) n * UnsafeUtility.SizeOf<int3>());
        }

        [BurstCompile]
        static void ComputeBounds(in NativeArray<int3> positions, out int3 min, out int3 max)
        {
            var arr = positions;
            min = arr[0];
            max = arr[0];
            for (var i = 1; i < arr.Length; i++)
            {
                var p = arr[i];
                min = math.min(min, p);
                max = math.max(max, p);
            }
        }

        [BurstCompile]
        static unsafe void CompactBitset(long* bits, int wordCount, in int3 min, in int3 size, out NativeArray<Vector3Int> outPositions)
        {
            // First pass: count set bits so the output array can be sized exactly.
            var count = 0;
            for (var w = 0; w < wordCount; w++)
                count += math.countbits((ulong) bits[w]);

            outPositions = new NativeArray<Vector3Int>(count, Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
            if (count == 0)
                return;

            // Second pass: decode each set bit's flat index back into a cell position.
            var outPtr = (int3*) outPositions.GetUnsafePtr();
            var sizeXY = size.x * size.y;
            var writeIndex = 0;
            for (var w = 0; w < wordCount; w++)
            {
                var word = (ulong) bits[w];
                while (word != 0)
                {
                    var index = (w << 6) + math.tzcnt(word);
                    var z = index / sizeXY;
                    var rem = index - z * sizeXY;
                    var y = rem / size.x;
                    var x = rem - y * size.x;
                    outPtr[writeIndex++] = min + new int3(x, y, z);
                    word &= word - 1;
                }
            }
        }

        internal override unsafe JobHandle HandleGetAllTileData(int usedTileCount
            , NativeArray<EntityId> usedTilesIds
            , int count
            , NativeArray<EntityId> tileIds
            , NativeArray<Vector3Int> positions
            , NativeArray<TileData> tileDataArray)
        {
            using (s_GetAllTileDataPerfMarker.Auto())
            {
                var jobHandle = default(JobHandle);
                var job = UseUnityJob(usedTilesIds);
                if (job)
                {
                    Profiler.BeginSample("TilemapHelper.Job.PrepareGetAllTileData");
                    var structDataStart = new NativeArray<int>(usedTilesIds.Length, Allocator.TempJob);
                    var getTileDataFunctionPointers =
                        new NativeArray<FunctionPointer<EntityIdTileBase.GetTileDataJobDelegate>>(usedTilesIds.Length,
                            Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    var entityIdToIndexMap = new NativeHashMap<EntityId, int>(usedTilesIds.Length, Allocator.TempJob);
                    var startIndex = 0;
                    for (var i = 0; i < usedTilesIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTilesIds[i]) as EntityIdTileBase;
                        int tileDataSize;
                        if (tile != null)
                        {
                            tileDataSize = UnsafeUtility.SizeOf(tile.structType);
                            getTileDataFunctionPointers[i] = tile.getTileDataJobFunction;
                        }
                        else
                        {
                            tileDataSize = UnsafeUtility.SizeOf<TileData>();
                            getTileDataFunctionPointers[i] = EntityIdTileBase.defaultGetTileDataJobFunction;
                        }
                        structDataStart[i] = startIndex;
                        startIndex += tileDataSize;
                        entityIdToIndexMap.Add(usedTilesIds[i], i);
                    }

                    var tileStructDatas = new NativeArray<byte>(startIndex, Allocator.TempJob);
                    for (var i = 0; i < usedTilesIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTilesIds[i]) as EntityIdTileBase;
                        var structData = (byte*) tileStructDatas.GetUnsafePtr() + structDataStart[i];
                        if (tile != null)
                        {
                            tile.CopyDataStruct(m_Tilemap, structData);
                        }
                        else
                        {
                            var defaultTileData = TileData.Default;
                            UnsafeUtility.CopyStructureToPtr(ref defaultTileData, structData);
                        }
                    }
                    Profiler.EndSample();
                    var updateJob = new GetTileDataJob()
                    {
                        tilemapData = new TilemapDataStruct(m_Tilemap),
                        inTileIds = tileIds.Reinterpret<EntityId>(),
                        inPositions = positions.Reinterpret<int3>(),
                        inIdToIndexMap = entityIdToIndexMap,
                        inStructDataStart = structDataStart,
                        inTileStructDatas = tileStructDatas,
                        inFunctionPointers = getTileDataFunctionPointers,
                        outTileDatas = tileDataArray,
                    };
                    var updateCount = tileIds.Length;
                    var updateJobHandle = updateJob.ScheduleBatch(updateCount, k_IndicesPerJob);
                    var disposeHandle = entityIdToIndexMap.Dispose(updateJobHandle);
                    jobHandle = disposeHandle;
                }
                else
                {
                    Profiler.BeginSample("TilemapHelper.NonJob.GetAllTileData");
                    jobHandle = base.HandleGetAllTileData(usedTileCount, usedTilesIds, count, tileIds, positions, tileDataArray);
                    Profiler.EndSample();
                }
                return jobHandle;
            }
        }

        internal override unsafe JobHandle HandleGetAllTileAnimation(int usedTileCount
            , NativeArray<EntityId> usedTilesIds
            , NativeArray<bool> usedTileHasAnimation
            , int count
            , NativeArray<EntityId> tileIds
            , NativeArray<Vector3Int> positions
            , NativeArray<TileAnimationEntityIdData> tileAnimationDataArray)
        {
            using (s_GetAllTileAnimationPerfMarker.Auto())
            {
                JobHandle jobHandle;
                var job = UseUnityJob(usedTilesIds);
                if (job)
                {
                    Profiler.BeginSample("TilemapHelper.PrepareGetAllTileAnimation");
                    var structDataStart = new NativeArray<int>(usedTilesIds.Length, Allocator.TempJob);
                    var getTileAnimationDataFunctionPointers =
                        new NativeArray<FunctionPointer<EntityIdTileBase.GetTileAnimationDataJobDelegate>>(usedTilesIds.Length,
                            Allocator.TempJob, NativeArrayOptions.UninitializedMemory);
                    var entityIdToIndexMap = new NativeHashMap<EntityId, int>(usedTilesIds.Length, Allocator.TempJob);
                    var startIndex = 0;
                    for (var i = 0; i < usedTilesIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTilesIds[i]) as EntityIdTileBase;
                        var tileDataSize = 0;
                        var tileIndex = -1;
                        getTileAnimationDataFunctionPointers[i] = default;
                        if (tile != null)
                        {
                            tileDataSize = UnsafeUtility.SizeOf(tile.structType);
                            getTileAnimationDataFunctionPointers[i] = tile.getTileAnimationDataJobFunction;
                            tileIndex = i;
                        }
                        structDataStart[i] = startIndex;
                        startIndex += tileDataSize;
                        entityIdToIndexMap.Add(usedTilesIds[i], tileIndex);
                    }
                    var tileStructDatas = new NativeArray<byte>(startIndex, Allocator.TempJob);
                    for (var i = 0; i < usedTilesIds.Length; i++)
                    {
                        var tile = Resources.EntityIdToObject(usedTilesIds[i]) as EntityIdTileBase;
                        if (tile != null)
                        {
                            tile.CopyDataStruct(m_Tilemap, (byte*) tileStructDatas.GetUnsafePtr() + structDataStart[i]);
                        }
                    }
                    Profiler.EndSample();

                    Profiler.BeginSample("TilemapHelper.RunGetAllTileAnimation");
                    var updateJob = new GetTileAnimationDataJob()
                    {
                        tilemapData = new TilemapDataStruct(m_Tilemap),
                        inPositions = positions.Reinterpret<int3>(),
                        inTileIds = tileIds.Reinterpret<EntityId>(),
                        inIdToIndexMap = entityIdToIndexMap,
                        inHasAnimations = usedTileHasAnimation,
                        inStructDataStart = structDataStart,
                        inTileStructDatas = tileStructDatas,
                        inFunctionPointers = getTileAnimationDataFunctionPointers,
                        outTileAnimationDatas = tileAnimationDataArray,
                    };
                    var updateCount = tileIds.Length;
                    var updateJobHandle = updateJob.ScheduleBatch(updateCount, k_IndicesPerJob);
                    var disposeHandle = entityIdToIndexMap.Dispose(updateJobHandle);
                    jobHandle = disposeHandle;
                    Profiler.EndSample();
                }
                else
                {
                    Profiler.BeginSample("TilemapHelper.NonJob.GetAllTileAnimation");
                    jobHandle = base.HandleGetAllTileAnimation(usedTileCount, usedTilesIds, usedTileHasAnimation, count, tileIds, positions, tileAnimationDataArray);
                    Profiler.EndSample();
                }
                return jobHandle;
            }
        }
    }
}
