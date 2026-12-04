using RegentAgent.Operations;
using Xunit;

namespace RegentAgent.Operations.Tests;

public sealed partial class OperationsApiTests
{
    [Fact]
    public async Task OpsConcurrency_serializes_waiters_and_removes_gate_after_cancellation()
    {
        const int WaiterCount = 8;
        var key = $"ops-concurrency-test-{Guid.NewGuid():N}";
        using var firstLease = await OpsConcurrency.AcquireAsync(key, CancellationToken.None);
        var synchronization = new object();
        var active = 0;
        var maximumActive = 0;

        async Task WaitAndEnterAsync()
        {
            using var lease = await OpsConcurrency.AcquireAsync(key, CancellationToken.None);
            lock (synchronization)
            {
                active++;
                maximumActive = Math.Max(maximumActive, active);
            }
            await Task.Yield();
            lock (synchronization)
            {
                active--;
            }
        }

        var waiters = Enumerable.Range(0, WaiterCount).Select(_ => WaitAndEnterAsync()).ToArray();
        Assert.All(waiters, waiter => Assert.False(waiter.IsCompleted));

        using var cancellation = new CancellationTokenSource();
        var canceledWaiter = OpsConcurrency.AcquireAsync(key, cancellation.Token);
        Assert.False(canceledWaiter.IsCompleted);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledWaiter);

        Assert.Contains(key, GetOpsConcurrencyGateKeys());
        Assert.All(waiters, waiter => Assert.False(waiter.IsCompleted));

        firstLease.Dispose();
        await Task.WhenAll(waiters).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1, maximumActive);
        Assert.Equal(0, active);
        Assert.DoesNotContain(key, GetOpsConcurrencyGateKeys());
    }
}
