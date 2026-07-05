using Buildsmith.Core.Orchestration;

namespace Buildsmith.Core.Tests;

/// <summary>
/// Proves the determinism-boundary contract: a step runs its work exactly once and replays the
/// recorded result thereafter — no re-execution, no re-billed tokens.
/// </summary>
public class StepRunnerTests
{
    [Fact]
    public async Task Step_RunsWorkOnce_ThenReplaysWithoutReinvoking()
    {
        var journal = new InMemoryStepJournal();
        var runner = new StepRunner(journal);
        var invocations = 0;

        Task<int> Work(CancellationToken _)
        {
            invocations++;
            return Task.FromResult(42);
        }

        var first = await runner.StepAsync("deep-dive:0", Work);
        var second = await runner.StepAsync("deep-dive:0", Work);

        Assert.Equal(42, first);
        Assert.Equal(42, second);
        Assert.Equal(1, invocations); // REPLAY did not re-invoke the work
        Assert.Equal(1, journal.Count);
    }

    [Fact]
    public async Task Step_DistinctIds_RunIndependently()
    {
        var journal = new InMemoryStepJournal();
        var runner = new StepRunner(journal);
        var counter = 0;

        var a = await runner.StepAsync("s:0", _ => Task.FromResult(++counter));
        var b = await runner.StepAsync("s:1", _ => Task.FromResult(++counter));

        Assert.Equal(1, a);
        Assert.Equal(2, b);
        Assert.Equal(2, journal.Count);
    }

    [Fact]
    public async Task Step_ReplaysComplexRecord_ByValue()
    {
        var journal = new InMemoryStepJournal();
        var runner = new StepRunner(journal);
        var calls = 0;

        Task<Point> Work(CancellationToken _)
        {
            calls++;
            return Task.FromResult(new Point(3, 4));
        }

        var first = await runner.StepAsync("p", Work);
        var second = await runner.StepAsync("p", Work);

        Assert.Equal(first, second); // deserialized replay equals the original by value
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Step_RejectsBlankStepId()
    {
        var runner = new StepRunner(new InMemoryStepJournal());
        await Assert.ThrowsAsync<ArgumentException>(
            () => runner.StepAsync(" ", _ => Task.FromResult(1)));
    }

    private sealed record Point(int X, int Y);
}
