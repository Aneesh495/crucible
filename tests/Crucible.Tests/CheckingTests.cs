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
    public void Pending_only_history_may_be_dropped()
    {
        var history = new ExecutionHistory();
        history.Begin(0, "read", null, SimTime.Zero);
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.True(checker.Check(history.Snapshot()).IsLinearizable);
        Assert.Empty(checker.Check(history.Snapshot()).WitnessOrder!);
        Assert.True(checker.Check(new ExecutionHistory().Snapshot()).IsLinearizable);
    }

    [Fact]
    public void Pending_write_can_explain_a_completed_read()
    {
        var history = new ExecutionHistory();
        var w = history.Begin(0, "write", 42, SimTime.Zero);
        var r = history.Begin(1, "read", null, SimTime.FromMilliseconds(1));
        history.Complete(r, 42, SimTime.FromMilliseconds(2));
        var result = new LinearizabilityChecker<int?>(new RegisterSpec()).Check(history.Snapshot());
        Assert.True(result.IsLinearizable);
        Assert.Equal(new[] { w, r }, result.WitnessOrder!.ToArray());
    }

    [Fact]
    public void Pending_operation_may_be_omitted_but_cannot_move_before_its_call()
    {
        var history = new ExecutionHistory();
        var r = history.Begin(0, "read", null, SimTime.Zero);
        history.Complete(r, 42, SimTime.FromMilliseconds(1));
        history.Begin(1, "write", 42, SimTime.FromMilliseconds(2));
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        Assert.False(checker.Check(history.Snapshot()).IsLinearizable);

        var other = new ExecutionHistory();
        other.Begin(0, "unrecognized", null, SimTime.Zero);
        var read = other.Begin(1, "read", null, SimTime.Zero);
        other.Complete(read, null, SimTime.FromMilliseconds(1));
        var result = checker.Check(other.Snapshot());
        Assert.True(result.IsLinearizable);
        Assert.Equal(new[] { read }, result.WitnessOrder!.ToArray());
    }

    [Fact]
    public void Pending_extensions_match_literal_subsets_and_permutations()
    {
        int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        for (var timing = 0; timing < 64; timing++)
        {
            for (var required = 0; required < 8; required++)
            {
                for (var observation = 0; observation < 3; observation++)
                {
                    var calls = new HistoryInvocation[3];
                    for (var i = 0; i < 3; i++)
                    {
                        var call = (timing >> (2 * i)) & 3;
                        var completed = (required & (1 << i)) != 0;
                        var isWrite = i != 1;
                        calls[i] = new HistoryInvocation
                        {
                            Id = i + 1,
                            Method = isWrite ? "write" : "read",
                            Argument = isWrite ? i + 1 : null,
                            CallTime = SimTime.FromMilliseconds(call),
                            ReturnTime = completed ? SimTime.FromMilliseconds(call + 1) : null,
                            HasResult = completed,
                            Result = completed ? (isWrite ? (object)true : observation == 0 ? null : observation == 1 ? 1 : 3) : null
                        };
                    }

                    var expected = false;
                    for (var selected = 0; selected < 8 && !expected; selected++)
                    {
                        if ((selected & required) != required)
                            continue;
                        foreach (var full in orders)
                        {
                            var order = full.Where(k => (selected & (1 << k)) != 0).ToArray();
                            int? state = null;
                            var valid = true;
                            for (var p = 0; p < order.Length && valid; p++)
                            {
                                var current = calls[order[p]];
                                for (var q = p + 1; q < order.Length; q++)
                                {
                                    if (calls[order[q]].ReturnTime is SimTime returned && returned < current.CallTime)
                                        valid = false;
                                }
                                if (current.Method == "write")
                                    state = (int)current.Argument!;
                                else if (current.HasResult && !Equals(current.Result, state))
                                    valid = false;
                            }
                            if (valid)
                            {
                                expected = true;
                                break;
                            }
                        }
                    }

                    var actual = checker.Check(new HistorySnapshot(calls));
                    Assert.Equal(expected, actual.IsLinearizable);
                    if (expected)
                    {
                        var witness = actual.WitnessOrder!;
                        Assert.Equal(witness.Count, witness.Distinct().Count());
                        foreach (var call in calls.Where(c => c.HasResult))
                            Assert.Contains(call.Id, witness);
                    }
                }
            }
        }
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
        Assert.Equal(0L, work.EdgeUpdates);
    }

    [Fact]
    public void Large_strict_history_uses_time_order_and_rejects_a_late_invalid_result()
    {
        const int count = 20000;
        var calls = Enumerable.Range(0, count).Select(i => new HistoryInvocation
        {
            Id = count - i,
            Method = i % 2 == 0 ? "write" : "read",
            Argument = i % 2 == 0 ? i : null,
            Result = i % 2 == 0 ? (object)true : i - 1,
            HasResult = true,
            CallTime = SimTime.FromMilliseconds(i * 2),
            ReturnTime = SimTime.FromMilliseconds(i * 2 + 1)
        }).Reverse().ToArray();
        var checker = new LinearizabilityChecker<int?>(new RegisterSpec());
        var good = checker.CheckWithWork(new HistorySnapshot(calls));
        Assert.True(good.Result.IsLinearizable);
        Assert.Equal(Enumerable.Range(1, count).Reverse().Select(i => (long)i).ToArray(),
            good.Result.WitnessOrder!.ToArray());
        Assert.Equal((long)count, good.CandidateChecks);
        Assert.Equal(0L, good.EdgeUpdates);
        calls[0].Result = -1;
        var bad = checker.CheckWithWork(new HistorySnapshot(calls));
        Assert.False(bad.Result.IsLinearizable);
        Assert.Equal((long)count, bad.CandidateChecks);
        Assert.Equal(0L, bad.EdgeUpdates);
    }

    [Fact]
    public void Equal_interval_endpoints_must_not_force_an_order()
    {
        var history = new ExecutionHistory();
        var read = history.Begin(1, "read", null, SimTime.Zero);
        var write = history.Begin(0, "write", 42, SimTime.FromMilliseconds(1));
        history.Complete(read, 42, SimTime.FromMilliseconds(1));
        history.Complete(write, true, SimTime.FromMilliseconds(2));
        var answer = new LinearizabilityChecker<int?>(new RegisterSpec()).Check(history.Snapshot());
        Assert.True(answer.IsLinearizable);
        Assert.Equal(new[] { write, read }, answer.WitnessOrder!.ToArray());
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
        var literal = new LinearizabilityChecker<int?>(new LiteralSpec<int?>(new RegisterSpec())).CheckWithWork(snapshot);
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

    [Fact]
    public void Built_in_memo_keys_match_literal_search_on_small_histories()
    {
        for (var seed = 0; seed < 64; seed++)
        {
            // Independent call/return timing, operation arguments and observations.
            var first = seed & 1;
            var second = (seed >> 1) & 1;
            int? observed = ((seed >> 2) % 3) switch { 0 => null, 1 => 0, _ => 1 };
            var calls = new[] { seed & 3, (seed >> 2) & 3, (seed >> 4) & 3 };
            HistorySnapshot Make(string insert, string read, object a, object b, object? result)
            {
                return new HistorySnapshot(new[]
                {
                    Invocation(1, insert, a, true, calls[0]),
                    Invocation(2, insert, b, true, calls[1]),
                    Invocation(3, read, null, result, calls[2])
                });
            }
            Compare(new RegisterSpec(), Make("write", "read", first, second, observed));
            Compare(new QueueSpec(), Make("enqueue", "dequeue", first, second, observed));
            Compare(new StackSpec(), Make("push", "pop", (long)first, (long)second, observed));
            var set = new HistorySnapshot(new[]
            {
                Invocation(1, "add", first.ToString(), true, calls[0]),
                Invocation(2, "add", second.ToString(), (seed & 8) != 0, calls[1]),
                Invocation(3, "contains", first.ToString(), (seed & 16) != 0, calls[2])
            });
            Compare(new SetSpec(), set);
        }

        static HistoryInvocation Invocation(long id, string method, object? argument, object? result, int call)
            => new()
            {
                Id = id,
                Method = method,
                Argument = argument,
                Result = result,
                HasResult = true,
                CallTime = SimTime.FromMilliseconds(call),
                ReturnTime = SimTime.FromMilliseconds(call + 1)
            };

        static void Compare<TState>(ISequentialSpec<TState> spec, HistorySnapshot snapshot)
        {
            var literal = new LinearizabilityChecker<TState>(new LiteralSpec<TState>(spec)).Check(snapshot);
            var memoized = new LinearizabilityChecker<TState>(spec).Check(snapshot);
            Assert.Equal(literal.IsLinearizable, memoized.IsLinearizable);
            Assert.Equal(literal.WitnessOrder?.ToArray(), memoized.WitnessOrder?.ToArray());
        }
    }

    [Fact]
    public void Recorder_invocations_are_detached_from_authoritative_history()
    {
        var history = new ExecutionHistory();
        var w = history.Begin(0, "write", 42, SimTime.Zero);
        var exposed = Assert.Single(history.Invocations);
        exposed.HasResult = true;
        exposed.ReturnTime = SimTime.Zero;
        exposed.Result = false;
        Assert.False(Assert.Single(history.Snapshot().Invocations).HasResult);
        history.Complete(w, true, SimTime.FromMilliseconds(1));

        var read = history.Begin(1, "read", null, SimTime.FromMilliseconds(2));
        history.Complete(read, 42, SimTime.FromMilliseconds(3));
        var first = history.Invocations;
        first[0].Result = false;
        first[1].Result = 99;
        first[1].ReturnTime = SimTime.Zero;
        var second = history.Invocations;
        Assert.Equal(true, second[0].Result);
        Assert.Equal(42, second[1].Result);
        Assert.Equal(SimTime.FromMilliseconds(3), second[1].ReturnTime);
        Assert.NotSame(first[0], second[0]);
        var result = new LinearizabilityChecker<int?>(new RegisterSpec()).Check(history.Snapshot());
        Assert.True(result.IsLinearizable);
        Assert.Equal(new[] { w, read }, result.WitnessOrder!.ToArray());
    }

    private sealed class LiteralSpec<TState>(ISequentialSpec<TState> spec) : ISequentialSpec<TState>
    {
        public string Name => spec.Name;
        public TState InitialState => spec.InitialState;
        public bool TryApply(TState state, HistoryInvocation invocation, out TState next, out object? result)
            => spec.TryApply(state, invocation, out next, out result);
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
