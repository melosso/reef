using Reef.Core.Models;
using Serilog;
using System.Collections.Concurrent;

namespace Reef.Core.Services;

/// <summary>
/// Thread-safe priority queue for job execution with bounded concurrency; provides backpressure control and priority-based scheduling
/// </summary>
public class JobQueue
{
    private readonly PriorityQueue<Job, int> _queue = new();
    private readonly int _maxConcurrentJobs;
    private readonly SemaphoreSlim _concurrencyLimit;
    private readonly SemaphoreSlim _queueLock = new(1, 1);
    private readonly ConcurrentDictionary<int, bool> _enqueuedJobs = new();
    private int _totalEnqueued;
    private int _totalDequeued;

    public JobQueue(int maxConcurrentJobs = 10)
    {
        if (maxConcurrentJobs < 1)
            throw new ArgumentException("Max concurrent jobs must be at least 1", nameof(maxConcurrentJobs));

        _maxConcurrentJobs = maxConcurrentJobs;
        _concurrencyLimit = new SemaphoreSlim(maxConcurrentJobs, maxConcurrentJobs);
        Log.Debug("JobQueue initialized with max {MaxConcurrent} concurrent jobs", maxConcurrentJobs);
    }

    /// <summary>
    /// Enqueue a job for execution with priority-based ordering
    /// </summary>
    /// <param name="job">Job to enqueue</param>
    /// <returns>True if enqueued, false if already in queue</returns>
    public async Task<bool> EnqueueAsync(Job job)
    {
        // Check if job is already in queue (prevent duplicates)
        if (!_enqueuedJobs.TryAdd(job.Id, true))
        {
            Log.Debug("Job {JobId} is already in queue, skipping duplicate", job.Id);
            return false;
        }

        await _queueLock.WaitAsync();
        try
        {
            // The queue takes the lowest value first, Critical is 3 and Low is 0
            var priorityValue = -job.Priority;

            _queue.Enqueue(job, priorityValue);
            _totalEnqueued++;

            Log.Debug("Enqueued job {JobId} ({JobName}) with priority {Priority} - Queue depth: {QueueDepth}",
                job.Id, job.Name, job.Priority, _queue.Count);

            return true;
        }
        finally
        {
            _queueLock.Release();
        }
    }

    /// <summary>
    /// Dequeue the highest priority job when a slot is available; this blocks until both a slot is available AND a job is in the queue
    /// </summary>
    /// <param name="ct">Cancellation token</param>
    /// <returns>Next job to execute, or null if cancelled</returns>
    public async Task<Job?> DequeueAsync(CancellationToken ct)
    {
        // Wait for an available execution slot (this blocks if at max concurrency)
        try
        {
            await _concurrencyLimit.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return null;
        }

        // Now get a job from the queue
        await _queueLock.WaitAsync(ct);
        try
        {
            if (_queue.TryDequeue(out var job, out _))
            {
                _enqueuedJobs.TryRemove(job.Id, out _);
                _totalDequeued++;

                Log.Debug("Dequeued job {JobId} ({JobName}) with priority {Priority} - Queue depth: {QueueDepth}, Available slots: {Available}",
                    job.Id, job.Name, job.Priority, _queue.Count, _concurrencyLimit.CurrentCount);

                return job;
            }

            // No job available, release the concurrency slot
            _concurrencyLimit.Release();
            return null;
        }
        catch (Exception ex)
        {
            // If something went wrong, release the slot
            _concurrencyLimit.Release();
            Log.Error(ex, "Error dequeuing job from queue");
            throw;
        }
        finally
        {
            _queueLock.Release();
        }
    }

    /// <summary>
    /// Release an execution slot after job completes CRITICAL: Must be called after every successful dequeue
    /// </summary>
    public void ReleaseSlot()
    {
        var availableBefore = _concurrencyLimit.CurrentCount;
        _concurrencyLimit.Release();
        Log.Debug("Released execution slot - Available slots: {Before} → {After}",
            availableBefore, _concurrencyLimit.CurrentCount);
    }

    /// <summary>
    /// Clear all jobs from the queue
    /// </summary>
    public async Task ClearAsync()
    {
        await _queueLock.WaitAsync();
        try
        {
            _queue.Clear();
            _enqueuedJobs.Clear();
            Log.Debug("Queue cleared");
        }
        finally
        {
            _queueLock.Release();
        }
    }

    /// <summary>
    /// Get queue metrics for monitoring
    /// </summary>
    public async Task<JobQueueMetrics> GetMetricsAsync()
    {
        await _queueLock.WaitAsync();
        try
        {
            return new JobQueueMetrics
            {
                QueueDepth = _queue.Count,
                AvailableSlots = _concurrencyLimit.CurrentCount,
                MaxConcurrentJobs = _maxConcurrentJobs,
                ActiveJobs = _maxConcurrentJobs - _concurrencyLimit.CurrentCount,
                TotalEnqueued = _totalEnqueued,
                TotalDequeued = _totalDequeued
            };
        }
        finally
        {
            _queueLock.Release();
        }
    }

    /// <summary>
    /// Queue depth (number of jobs waiting)
    /// </summary>
    public int QueueDepth => _queue.Count;

    /// <summary>
    /// Available execution slots
    /// </summary>
    public int AvailableSlots => _concurrencyLimit.CurrentCount;

    /// <summary>
    /// Is queue empty
    /// </summary>
    public bool IsEmpty => _queue.Count == 0;
}

/// <summary>
/// Metrics for job queue monitoring
/// </summary>
public class JobQueueMetrics
{
    public int QueueDepth { get; set; }
    public int AvailableSlots { get; set; }
    public int MaxConcurrentJobs { get; set; }
    public int ActiveJobs { get; set; }
    public int TotalEnqueued { get; set; }
    public int TotalDequeued { get; set; }
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
}