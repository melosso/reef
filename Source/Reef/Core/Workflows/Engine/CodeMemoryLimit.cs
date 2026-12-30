using Jint;
using Jint.Runtime;

namespace Reef.Core.Workflows.Engine;

// The built-in engine limit includes released memory
public sealed class CodeMemoryLimit : Constraint, IDisposable
{
    private static int _running;
    private readonly long _limit;
    private readonly long _heap = GC.GetTotalMemory(false);
    private long _next;

    public CodeMemoryLimit(long limit)
    {
        _limit = limit;
        _next = GC.GetAllocatedBytesForCurrentThread() + limit;
        Interlocked.Increment(ref _running);
    }

    public void Dispose() => Interlocked.Decrement(ref _running);

    public override void Reset() { }

    public override void Check()
    {
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        if (allocated < _next) return;
        _next = allocated + _limit;
        // GetTotalMemory is exact after a collection
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        // shortcut: the total includes other work in the process, use a child process for an exact limit per step
        if (GC.GetTotalMemory(false) - _heap > _limit * Volatile.Read(ref _running)) throw new MemoryLimitExceededException("Memory limit exceeded");
    }
}
