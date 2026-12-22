using System.Threading.Channels;

namespace TLPlus.Core;

internal sealed record RecordingOptions
{
    public TimeSpan Interval { get; init; } = TimeSpan.FromMinutes(5);
    public int Threshold { get; init; } = 1024 * 1024;
    public int MemoryLimit { get; init; } = 8 * 1024 * 1024;
    public int RecordLimit { get; init; } = 512 * 1024;
    public int FileLimit { get; init; } = 10 * 1024 * 1024;
    public long StorageLimit { get; init; } = 250L * 1024 * 1024;
    public TimeSpan Retention { get; init; } = TimeSpan.FromDays(30);
}

// One instance per opt-in. Only the reader touches JSON, compression, timers and disk.
// Charge pending traces, then exchange their reservations for serialized batch sizes.
internal sealed class RecordingWriter : IDisposable
{
    private readonly RecordingOptions options;
    private readonly TimeProvider time;
    private readonly IRecordingStore store;
    private readonly string version;
    private readonly Channel<TranslationTrace?> input = Channel.CreateBounded<TranslationTrace?>(
        new BoundedChannelOptions(4096) { SingleReader = true, AllowSynchronousContinuations = false });
    private readonly CancellationTokenSource stop = new();
    private int reserved, dirty, stopped, dropped, saved;
    private long lastFlush, written;
    public int Buffered => Volatile.Read(ref reserved);
    public int Dropped => Volatile.Read(ref dropped);
    public int Saved => Volatile.Read(ref saved);
    public long Written => Interlocked.Read(ref written);
    public long LastFlush => Interlocked.Read(ref lastFlush);
    public bool Stopped => Volatile.Read(ref stopped) != 0;
    public Task Completion { get; }

    public RecordingWriter(IRecordingStore store, string version, RecordingOptions options, TimeProvider time)
    {
        this.store = store;
        this.version = version;
        this.options = options;
        this.time = time;
        Completion = Task.Run(Run);
    }

    internal bool Reserve(int bytes)
    {
        int current;
        do
        {
            current = Buffered;
            if (bytes > options.MemoryLimit - current) return false;
        } while (Interlocked.CompareExchange(ref reserved, current + bytes, current) != current);
        return true;
    }

    internal void Release(int bytes) => Interlocked.Add(ref reserved, -bytes);
    internal void Drop() => Interlocked.Increment(ref dropped);

    internal void Submit(TranslationTrace trace)
    {
        if (input.Writer.TryWrite(trace))
        {
            Volatile.Write(ref dirty, 1);
            return;
        }
        Release(trace.Cost);
        Drop();
    }

    // One marker per set of new records, even with repeated clicks. A second flush after
    // another submission must cover that submission, even when the first is still queued.
    public void Flush()
    {
        if (!Stopped && Interlocked.Exchange(ref dirty, 0) != 0)
            input.Writer.TryWrite(null);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref stopped, 1) != 0) return;
        input.Writer.TryComplete();
        _ = stop.CancelAsync();
    }

    private async Task Run()
    {
        using var timer = time.CreateTimer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        var batch = new List<byte[]>();
        int size = 0;
        async Task Save()
        {
            if (batch.Count == 0) return;
            timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            try
            {
                var now = time.GetUtcNow();
                var header = RecordingJson.Header(version, now);
                long bytes;
                try { bytes = store.Save(header, batch, now, options); }
                catch (IOException) when (!Stopped)
                {
                    // Hold the same bounded batch. A shutdown interrupts the delay.
                    try { await Task.Delay(TimeSpan.FromSeconds(5), time, stop.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { }
                    bytes = store.Save(header, batch, now, options);
                }
                Interlocked.Add(ref written, bytes);
                Interlocked.Add(ref saved, batch.Count);
                Interlocked.Exchange(ref lastFlush, now.ToUnixTimeSeconds());
            }
            catch (Exception) { Interlocked.Add(ref dropped, batch.Count); }
            finally
            {
                Release(size);
                size = 0;
                batch.Clear();
            }
        }

        await foreach (var trace in input.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (trace == null)
            {
                await Save().ConfigureAwait(false);
                continue;
            }

            byte[] line;
            try { line = RecordingJson.Serialize(trace); }
            catch (Exception)
            {
                Release(trace.Cost);
                Drop();
                continue;
            }
            int cost = line.Length + 1;
            if (cost > options.RecordLimit || !Reserve(cost - trace.Cost))
            {
                Release(trace.Cost);
                Drop();
                continue;
            }
            if (size == 0) timer.Change(options.Interval, Timeout.InfiniteTimeSpan);
            size += cost;
            batch.Add(line);
            if (size >= options.Threshold) await Save().ConfigureAwait(false);
        }
        await Save().ConfigureAwait(false);
    }
}
