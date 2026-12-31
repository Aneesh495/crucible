namespace Crucible.Tests;

using Crucible.Abstractions;
using Crucible.Checking;
using Xunit;

public class CheckingTests
{
    [Fact]
    public void Register_history_is_linearizable()
    {
        var history = new ExecutionHistory();
        var t0 = SimTime.Zero;
        var w1 = history.Begin(0, "write", 42, t0);
        history.Complete(w1, true, t0.Add(1));
        var r1 = history.Begin(1, "read", null, t0.Add(2));
        history.Complete(r1, 42, t0.Add(3));
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.True(checker.Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Register_violation_detected()
    {
        var history = new ExecutionHistory();
        var t0 = SimTime.Zero;
        var w1 = history.Begin(0, "write", 1, t0);
        history.Complete(w1, true, t0.Add(1));
        var r1 = history.Begin(1, "read", null, t0.Add(2));
        history.Complete(r1, 99, t0.Add(3));
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.False(checker.Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Queue_spec_accepts_fifo()
    {
        var history = new ExecutionHistory();
        var t = SimTime.Zero;
        var e1 = history.Begin(0, "enqueue", 1, t);
        history.Complete(e1, true, t.Add(1));
        var e2 = history.Begin(0, "enqueue", 2, t.Add(2));
        history.Complete(e2, true, t.Add(3));
        var d1 = history.Begin(1, "dequeue", null, t.Add(4));
        history.Complete(d1, 1, t.Add(5));
        var checker = new LinearizabilityChecker<List<int>>(new QueueSpec());
        Assert.True(checker.Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Stack_spec_accepts_lifo()
    {
        var history = new ExecutionHistory();
        var t = SimTime.Zero;
        var p1 = history.Begin(0, "push", 10L, t);
        history.Complete(p1, true, t.Add(1));
        var p2 = history.Begin(0, "push", 20L, t.Add(2));
        history.Complete(p2, true, t.Add(3));
        var pop1 = history.Begin(1, "pop", null, t.Add(4));
        history.Complete(pop1, 20L, t.Add(5));
        var pop2 = history.Begin(1, "pop", null, t.Add(6));
        history.Complete(pop2, 10L, t.Add(7));
        var checker = new LinearizabilityChecker<List<long>>(new StackSpec());
        Assert.True(checker.Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Stack_spec_rejects_fifo()
    {
        var history = new ExecutionHistory();
        var t = SimTime.Zero;
        var p1 = history.Begin(0, "push", 10L, t);
        history.Complete(p1, true, t.Add(1));
        var p2 = history.Begin(0, "push", 20L, t.Add(2));
        history.Complete(p2, true, t.Add(3));
        var pop1 = history.Begin(1, "pop", null, t.Add(4));
        // Returning 10 first instead of 20 violates LIFO:
        history.Complete(pop1, 10L, t.Add(5));
        var checker = new LinearizabilityChecker<List<long>>(new StackSpec());
        Assert.False(checker.Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Pending_only_history_is_not_a_completed_linearization()
    {
        var history = new ExecutionHistory();
        history.Begin(0, "read", null, SimTime.Zero);
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.False(checker.Check(history.Snapshot()).IsLinearizable);
        Assert.True(checker.Check(new ExecutionHistory().Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Completion_is_single_and_never_precedes_invocation()
    {
        var history = new ExecutionHistory();
        var id = history.Begin(0, "write", 1, SimTime.FromMilliseconds(5));
        Assert.Throws<InvalidOperationException>(() => history.Complete(id, true, SimTime.Zero));
        history.Complete(id, true, SimTime.FromMilliseconds(6));
        Assert.Throws<InvalidOperationException>(() => history.Complete(id, false, SimTime.FromMilliseconds(7)));
        Assert.Equal(true, history.Snapshot().Completed.Single().Result);
    }

    [Fact]
    public void Invalid_detached_history_cannot_be_certified()
    {
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        var malformed = new HistoryInvocation
        {
            Id = 1,
            Method = "read",
            CallTime = SimTime.FromMilliseconds(5),
            ReturnTime = SimTime.Zero,
            HasResult = true,
            Result = null
        };
        Assert.False(checker.Check(new HistorySnapshot(new[] { malformed })).IsLinearizable);
        var valid = new HistoryInvocation
        {
            Id = 1,
            Method = "read",
            CallTime = SimTime.Zero,
            ReturnTime = SimTime.Zero,
            HasResult = true,
            Result = null
        };
        Assert.False(checker.Check(new HistorySnapshot(new[] { valid, valid })).IsLinearizable);
    }

    [Fact]
    public void Fractional_results_are_not_rounded_into_linearizability()
    {
        var history = new ExecutionHistory();
        var id = history.Begin(0, "read", null, SimTime.Zero);
        history.Complete(id, 1.4, SimTime.Zero);
        var checker = new LinearizabilityChecker<int>(new ConstantResultSpec(1.1));
        Assert.False(checker.Check(history.Snapshot()).IsLinearizable);
        Assert.True(new LinearizabilityChecker<int>(new ConstantResultSpec(1.4))
            .Check(history.Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Queue_rejects_out_of_range_integer_argument()
    {
        var spec = new QueueSpec();
        Assert.False(spec.TryApply(new List<int>(), new HistoryInvocation
        {
            Method = "enqueue",
            Argument = (long)int.MaxValue + 1
        }, out _, out _));
        Assert.True(spec.TryApply(new List<int>(), new HistoryInvocation
        {
            Method = "enqueue",
            Argument = (long)int.MaxValue
        }, out var next, out _));
        Assert.Equal(int.MaxValue, Assert.Single(next));
    }


    [Fact]
    public void Indexed_precedence_matches_literal_finite_orders()
    {
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        for (var mask = 0; mask < 64; mask++)
        {
            var calls = new HistoryInvocation[3];
            for (var i = 0; i < 3; i++)
            {
                var call = (mask >> (i * 2)) & 3;
                var isWrite = i != 1;
                calls[i] = new HistoryInvocation
                {
                    Id = i + 1,
                    Method = isWrite ? "write" : "read",
                    Argument = isWrite ? i + 1 : null,
                    CallTime = SimTime.FromMilliseconds(call),
                    ReturnTime = SimTime.FromMilliseconds(call + 1),
                    HasResult = true,
                    Result = isWrite ? (object)true : (mask % 3 == 0 ? null : mask % 3 == 1 ? 1 : 3)
                };
            }
            var valid = orders.Any(order =>
            {
                int? state = null;
                for (var i = 0; i < order.Length; i++)
                {
                    var current = calls[order[i]];
                    for (var j = i + 1; j < order.Length; j++)
                        if (calls[order[j]].ReturnTime!.Value < current.CallTime)
                            return false;
                    if (current.Method == "write")
                        state = (int)current.Argument!;
                    else if (!Equals(current.Result, state))
                        return false;
                }
                return true;
            });
            var answer = checker.CheckWithWork(new HistorySnapshot(calls));
            Assert.Equal(valid, answer.Result.IsLinearizable);
        }
    }

    [Fact]
    public void Long_sequential_history_checks_only_the_current_dependency_count()
    {
        var history = new ExecutionHistory();
        var expected = new List<long>();
        for (var i = 0; i < 64; i++)
        {
            var id = history.Begin(0, "write", i, SimTime.FromMilliseconds(2 * i));
            history.Complete(id, true, SimTime.FromMilliseconds(2 * i + 1));
            expected.Add(id);
        }
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        var work = checker.CheckWithWork(history.Snapshot());
        Assert.True(work.Result.IsLinearizable);
        Assert.Equal(expected.ToArray(), work.Result.WitnessOrder!.ToArray());
        Assert.Equal(64L, work.CandidateChecks);
        Assert.Equal(2016L, work.EdgeUpdates);
    }

    [Fact]
    public void Dead_equivalent_prefixes_do_not_repeat_factorial_work()
    {
        var history = new ExecutionHistory();
        // All eight writes overlap. Every completed order reaches the same
        // register state, but the subsequent read demands an impossible value.
        for (var i = 0; i < 8; i++)
        {
            var id = history.Begin(i, "write", 17, SimTime.Zero);
            history.Complete(id, true, SimTime.FromMilliseconds(1));
        }
        var read = history.Begin(8, "read", null, SimTime.FromMilliseconds(2));
        history.Complete(read, 99, SimTime.FromMilliseconds(3));
        var snapshot = history.Snapshot();
        var literal = new LinearizabilityChecker<int?>(new LiteralRegisterSpec()).CheckWithWork(snapshot);
        var optimized = new LinearizabilityChecker<int?>(new RegisterSpec()).CheckWithWork(snapshot);
        Assert.False(literal.Result.IsLinearizable);
        Assert.False(optimized.Result.IsLinearizable);
        Assert.Equal(219201L, literal.CandidateChecks);
        Assert.Equal(1280L, optimized.CandidateChecks);
    }

    [Fact]
    public void Equal_placed_sets_with_distinct_states_are_not_pruned()
    {
        var history = new ExecutionHistory();
        var a = history.Begin(0, "write", 1, SimTime.Zero);
        var b = history.Begin(1, "write", 2, SimTime.Zero);
        history.Complete(a, true, SimTime.FromMilliseconds(1));
        history.Complete(b, true, SimTime.FromMilliseconds(1));
        var r = history.Begin(2, "read", null, SimTime.FromMilliseconds(2));
        history.Complete(r, 1, SimTime.FromMilliseconds(3));
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.Equal(new[] { b, a, r }, checker.Check(history.Snapshot()).WitnessOrder!.ToArray());
    }

    private sealed class LiteralRegisterSpec : ISequentialSpec<int?>
    {
        private readonly RegisterSpec _spec = new();
        public string Name => _spec.Name;
        public int? InitialState => _spec.InitialState;
        public bool TryApply(int? state, HistoryInvocation invocation, out int? next, out object? result)
            => _spec.TryApply(state, invocation, out next, out result);
    }

    private sealed class ConstantResultSpec(object? expected) : ISequentialSpec<int>
    {
        public string Name => "constant";
        public int InitialState => 0;
        public bool TryApply(int state, HistoryInvocation invocation, out int next, out object? result)
        {
            next = state;
            result = expected;
            return true;
        }
    }
}
