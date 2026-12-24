using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

using Microsoft.Extensions.Logging;

using ACE.Common.Logging;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Render
{
    internal readonly record struct TerrainJob(int BlockX, int BlockY, int LodDiv, BlockSides Stitch, int Generation);
    internal readonly record struct SurfaceJob(bool Coarse, int SurfaceIndex, int Size, int Generation);
    internal readonly record struct ObjectBlockJob(int BlockX, int BlockY, bool IncludeBuildings, int Generation);
    internal readonly record struct CompletedTerrainBlock(TerrainBlock Block, int LodDiv, BlockSides Stitch, int Generation);
    internal readonly record struct CompletedObjectBlock(BuiltObjectBlock Payload, int Generation);
    internal readonly record struct CompletedSurface(PreparedSurface Surface, int Generation);

    /// <summary>
    /// Background worker pool that prepares terrain geometry, merged+mipped terrain surfaces, and static object/building payloads
    /// off the OpenGL render thread using lock-free DAT reads so portal space and landblock streaming stay smooth.
    /// </summary>
    internal sealed class WorldStreamer : IDisposable
    {
        private const int MaxCompletedSurfaces = 16;
        private const int SurfaceAttempts = 3;
        private const int MaxSurfacePoolArrayLength = 16 * 1024 * 1024;
        private const int MaxSurfacePoolArraysPerBucket = 4;

        private static readonly ILogger log = LogManager.GetLogger(typeof(WorldStreamer));

        private readonly TerrainBuilder terrainBuilder;
        private readonly ObjectBuilder objectBuilder;
        private readonly Lock queueLock = new Lock();
        private readonly PriorityQueue<TerrainJob, int> terrainQueue = new PriorityQueue<TerrainJob, int>();
        private readonly PriorityQueue<SurfaceJob, int> surfaceQueue = new PriorityQueue<SurfaceJob, int>();
        private readonly PriorityQueue<ObjectBlockJob, int> objectQueue = new PriorityQueue<ObjectBlockJob, int>();
        private readonly HashSet<(int X, int Y, int LodDiv, BlockSides Stitch)> queuedTerrain = new HashSet<(int, int, int, BlockSides)>();
        private readonly HashSet<(bool Coarse, int SurfaceIndex)> queuedSurfaces = new HashSet<(bool, int)>();
        private readonly Dictionary<(bool Coarse, int SurfaceIndex), int> surfaceFailures = new Dictionary<(bool, int), int>();
        private readonly HashSet<(int X, int Y)> queuedObjects = new HashSet<(int, int)>();
        private readonly ConcurrentQueue<CompletedTerrainBlock> completedTerrain = new ConcurrentQueue<CompletedTerrainBlock>();
        private readonly ConcurrentQueue<CompletedSurface> completedSurfaces = new ConcurrentQueue<CompletedSurface>();
        private readonly ConcurrentQueue<CompletedObjectBlock> completedObjects = new ConcurrentQueue<CompletedObjectBlock>();
        private readonly SemaphoreSlim workSignal = new SemaphoreSlim(0);
        private readonly CancellationTokenSource cts = new CancellationTokenSource();
        private readonly Thread[] workers;

        private ArrayPool<byte> surfacePool = CreateSurfacePool();
        private int completedSurfaceCount;
        private int generation;
        private bool disposed;

        private static ArrayPool<byte> CreateSurfacePool() =>
            ArrayPool<byte>.Create(MaxSurfacePoolArrayLength, MaxSurfacePoolArraysPerBucket);

        public WorldStreamer(TerrainBuilder terrainBuilder, ObjectBuilder objectBuilder, int workerCount = 0)
        {
            this.terrainBuilder = terrainBuilder ?? throw new ArgumentNullException(nameof(terrainBuilder));
            this.objectBuilder = objectBuilder ?? throw new ArgumentNullException(nameof(objectBuilder));
            var count = workerCount > 0 ? workerCount : Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
            workers = new Thread[count];
            for (var i = 0; i < count; i++)
            {
                var thread = new Thread(WorkerLoop)
                {
                    IsBackground = true,
                    Name = $"MagAC-WorldStreamer-{i}"
                };
                thread.Start();
                workers[i] = thread;
            }
        }

        public int CurrentGeneration => Volatile.Read(ref generation);
        public bool HasCompletedObjects => !completedObjects.IsEmpty;

        public void EnqueueTerrain(int blockX, int blockY, int lodDiv, BlockSides stitch, int priority)
        {
            if (disposed)
                return;

            var key = (blockX, blockY, lodDiv, stitch);
            lock (queueLock)
            {
                if (!queuedTerrain.Add(key))
                    return;
                terrainQueue.Enqueue(new TerrainJob(blockX, blockY, lodDiv, stitch, generation), priority);
            }
            workSignal.Release();
        }

        public void EnqueueSurface(bool coarse, int surfaceIndex, int size, int priority)
        {
            if (disposed)
                return;

            var key = (coarse, surfaceIndex);
            lock (queueLock)
            {
                if (surfaceFailures.GetValueOrDefault(key) >= SurfaceAttempts || !queuedSurfaces.Add(key))
                    return;
                surfaceQueue.Enqueue(new SurfaceJob(coarse, surfaceIndex, size, generation), priority);
            }
            workSignal.Release();
        }

        public void EnqueueObjectBlock(int blockX, int blockY, bool includeBuildings, int priority)
        {
            if (disposed)
                return;

            var key = (blockX, blockY);
            lock (queueLock)
            {
                if (!queuedObjects.Add(key))
                    return;
                objectQueue.Enqueue(new ObjectBlockJob(blockX, blockY, includeBuildings, generation), priority);
            }
            workSignal.Release();
        }

        public bool TryDequeueTerrain(out CompletedTerrainBlock result)
        {
            var gen = CurrentGeneration;
            while (completedTerrain.TryDequeue(out var item))
                if (item.Generation == gen)
                {
                    result = item;
                    return true;
                }
            result = default;
            return false;
        }

        public bool TryDequeueSurface(out PreparedSurface surface)
        {
            var gen = CurrentGeneration;
            while (completedSurfaces.TryDequeue(out var item))
            {
                var remaining = Interlocked.Decrement(ref completedSurfaceCount);
                if (remaining < MaxCompletedSurfaces)
                    SignalPendingSurfaceWork();

                if (item.Generation == gen)
                {
                    surface = item.Surface;
                    return true;
                }
                item.Surface?.ReturnToPool();
            }
            surface = null;
            return false;
        }

        private void SignalPendingSurfaceWork()
        {
            if (disposed)
                return;

            var hasPending = false;
            lock (queueLock)
                hasPending = surfaceQueue.Count > 0;
            if (hasPending)
                workSignal.Release();
        }

        public bool TryDequeueObjectBlock(out BuiltObjectBlock payload)
        {
            var gen = CurrentGeneration;
            while (completedObjects.TryDequeue(out var item))
                if (item.Generation == gen)
                {
                    payload = item.Payload;
                    // not until it is taken: a centre change before then would queue the built block again
                    lock (queueLock)
                        queuedObjects.Remove((payload.BlockX, payload.BlockY));
                    return true;
                }
            payload = null;
            return false;
        }

        /// <summary>
        /// Invalidates all in-flight and queued work (used on world reset or large teleport) and returns pooled surface buffers.
        /// </summary>
        public void Reset()
        {
            lock (queueLock)
            {
                Interlocked.Increment(ref generation);
                terrainQueue.Clear();
                surfaceQueue.Clear();
                objectQueue.Clear();
                queuedTerrain.Clear();
                queuedSurfaces.Clear();
                surfaceFailures.Clear();
                queuedObjects.Clear();
            }

            while (workSignal.Wait(0))
            {
            }

            DrainCompleted();
            // Swap the bounded pool on world reset so retained 4 MB mip staging buffers are released immediately on logoff.
            Volatile.Write(ref surfacePool, CreateSurfacePool());
        }

        private void DrainCompleted()
        {
            while (completedTerrain.TryDequeue(out _))
            {
            }
            while (completedSurfaces.TryDequeue(out var s))
            {
                Interlocked.Decrement(ref completedSurfaceCount);
                s.Surface?.ReturnToPool();
            }
            while (completedObjects.TryDequeue(out _))
            {
            }
        }

        private void WorkerLoop()
        {
            var token = cts.Token;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    workSignal.Wait(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                TerrainJob? terrainJob = null;
                SurfaceJob? surfaceJob = null;
                ObjectBlockJob? objectJob = null;

                // Dequeue the highest-priority (lowest numeric priority) item across all three queues so center buildings are never starved by outer coarse surfaces.
                lock (queueLock)
                {
                    var bestQueue = 0;
                    var bestPrio = int.MaxValue;
                    if (terrainQueue.TryPeek(out _, out var tp) && tp < bestPrio)
                    {
                        bestPrio = tp;
                        bestQueue = 1;
                    }
                    if (surfaceQueue.TryPeek(out _, out var sp) && sp < bestPrio && Volatile.Read(ref completedSurfaceCount) < MaxCompletedSurfaces)
                    {
                        bestPrio = sp;
                        bestQueue = 2;
                    }
                    if (objectQueue.TryPeek(out _, out var op) && op < bestPrio)
                    {
                        bestPrio = op;
                        bestQueue = 3;
                    }

                    if (bestQueue == 1)
                        terrainJob = terrainQueue.Dequeue();
                    else if (bestQueue == 2)
                        surfaceJob = surfaceQueue.Dequeue();
                    else if (bestQueue == 3)
                        objectJob = objectQueue.Dequeue();
                }

                if (terrainJob is TerrainJob tj)
                {
                    try
                    {
                        if (tj.Generation == CurrentGeneration)
                        {
                            var built = terrainBuilder.Build(tj.BlockX, tj.BlockY, tj.LodDiv, tj.Stitch);
                            if (tj.Generation == CurrentGeneration)
                                completedTerrain.Enqueue(new CompletedTerrainBlock(built, tj.LodDiv, tj.Stitch, tj.Generation));
                        }
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "Terrain block {X},{Y} failed to build", tj.BlockX, tj.BlockY);
                        if (tj.Generation == CurrentGeneration)
                            completedTerrain.Enqueue(new CompletedTerrainBlock(new TerrainBlock { BlockX = tj.BlockX, BlockY = tj.BlockY, LodDiv = tj.LodDiv, Vertices = Array.Empty<float>(), Surfaces = Array.Empty<int>() }, tj.LodDiv, tj.Stitch, tj.Generation));
                    }
                    finally
                    {
                        lock (queueLock)
                            if (tj.Generation == generation)
                                queuedTerrain.Remove((tj.BlockX, tj.BlockY, tj.LodDiv, tj.Stitch));
                    }
                }
                else if (surfaceJob is SurfaceJob sj)
                {
                    try
                    {
                        if (sj.Generation == CurrentGeneration)
                        {
                            var pool = Volatile.Read(ref surfacePool);
                            var prepared = SurfaceCache.PrepareMips(terrainBuilder, sj.Coarse, sj.SurfaceIndex, sj.Size, pool);
                            if (sj.Generation == CurrentGeneration)
                            {
                                Interlocked.Increment(ref completedSurfaceCount);
                                completedSurfaces.Enqueue(new CompletedSurface(prepared, sj.Generation));
                            }
                            else
                                prepared.ReturnToPool();
                        }
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "Terrain surface {Index} failed to build", sj.SurfaceIndex);
                        // The block is still missing it next frame, so a surface that cannot be built would be tried and logged every frame.
                        // A few more tries, for a failure that passes.
                        var key = (sj.Coarse, sj.SurfaceIndex);
                        lock (queueLock)
                            if (sj.Generation == generation)
                                surfaceFailures[key] = surfaceFailures.GetValueOrDefault(key) + 1;
                    }
                    finally
                    {
                        lock (queueLock)
                            if (sj.Generation == generation)
                                queuedSurfaces.Remove((sj.Coarse, sj.SurfaceIndex));
                    }
                }
                else if (objectJob is ObjectBlockJob oj)
                {
                    try
                    {
                        if (oj.Generation == CurrentGeneration)
                        {
                            var payload = objectBuilder.BuildBlockPayload(oj.BlockX, oj.BlockY, oj.IncludeBuildings, localToBlock: true);
                            if (oj.Generation == CurrentGeneration)
                                completedObjects.Enqueue(new CompletedObjectBlock(payload, oj.Generation));
                        }
                    }
                    catch (Exception ex)
                    {
                        log.LogError(ex, "The objects of block {X},{Y} failed to build", oj.BlockX, oj.BlockY);
                        if (oj.Generation == CurrentGeneration)
                            completedObjects.Enqueue(new CompletedObjectBlock(new BuiltObjectBlock { BlockX = oj.BlockX, BlockY = oj.BlockY }, oj.Generation));
                    }
                }
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            Reset();
            cts.Cancel();
            var allExited = true;
            foreach (var thread in workers)
                if (!thread.Join(500))
                    allExited = false;

            // Drain again after workers stop so any surfaces produced right before cancellation are returned to the pool.
            DrainCompleted();
            if (allExited)
            {
                workSignal.Dispose();
                cts.Dispose();
            }
        }
    }
}
