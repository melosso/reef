using Jint;
using Jint.Runtime;

namespace Reef.Core.Workflows.Engine;

// The engine's own limit counts released memory too, which stops long loops that use little memory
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
        // The heap size is only exact after a collection
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        // All running steps share one heap, so each of them adds its limit
        if (GC.GetTotalMemory(false) - _heap > _limit * Volatile.Read(ref _running)) throw new MemoryLimitExceededException("Memory limit exceeded");
    }
}
