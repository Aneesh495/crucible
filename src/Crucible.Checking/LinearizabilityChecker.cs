namespace Crucible.Checking;

using Crucible.Abstractions;
using System.Numerics;

/// <summary>Optional exact, stable semantic equality for failed-prefix caching.</summary>
public interface ISequentialMemoizationSpec<TState> : ISequentialSpec<TState>
{
    // States used for equality and hashing must remain unchanged after they
    // are returned. Equivalent states must give identical future transitions.
    IEqualityComparer<TState> StateComparer { get; }
}

/// <summary>
/// Wing–Gong linearizability checker for finite histories.
/// Searches completed operations and any admissible completion of pending calls.
/// </summary>
public sealed class LinearizabilityChecker<TState>
{
    private readonly ISequentialSpec<TState> _spec;
    private const int MaxFailedPrefixes = 100_000;

    private readonly record struct Prefix(BigInteger Placed, TState State);

    private sealed class PrefixComparer(IEqualityComparer<TState> stateComparer) : IEqualityComparer<Prefix>
    {
        public bool Equals(Prefix x, Prefix y) =>
            x.Placed == y.Placed && stateComparer.Equals(x.State, y.State);

        public int GetHashCode(Prefix obj) => HashCode.Combine(obj.Placed,
            obj.State is null ? 0 : stateComparer.GetHashCode(obj.State!));
    }

    public LinearizabilityChecker(ISequentialSpec<TState> spec) => _spec = spec;

    public LinearizabilityResult Check(HistorySnapshot history) => CheckWithWork(history).Result;

    /// <summary>Exact checker receipt with structural precedence work, not a timing estimate.</summary>
    public (LinearizabilityResult Result, long CandidateChecks, long EdgeUpdates) CheckWithWork(HistorySnapshot history)
    {
        var invocations = history.Invocations.ToArray();
        if (invocations.Select(i => i.Id).Distinct().Count() != invocations.Length
            || invocations.Any(i => i.HasResult != i.ReturnTime.HasValue
                || (i.ReturnTime is SimTime returned && returned < i.CallTime)))
            return (LinearizabilityResult.Fail(_spec.Name, "Malformed history identity or timing."), 0, 0);
        var calls = invocations.OrderBy(i => i.Id).ToArray();
        var required = calls.Count(i => i.HasResult);
        if (required == 0)
            return (LinearizabilityResult.Ok(_spec.Name, Array.Empty<long>()), 0, 0);
        var n = calls.Length;

        // For a completed history with strictly separated intervals, every
        // pair is ordered by real time. The adjacent interval test proves the
        // unique permutation without constructing its n(n-1)/2 edges.
        if (required == n)
        {
            var ordered = calls.OrderBy(i => i.CallTime).ToArray();
            var strict = true;
            for (var i = 1; i < n; i++)
                if (!(ordered[i - 1].ReturnTime!.Value < ordered[i].CallTime))
                {
                    strict = false;
                    break;
                }
            if (strict)
            {
                var state = _spec.InitialState;
                var order = new long[n];
                for (var i = 0; i < n; i++)
                {
                    var call = ordered[i];
                    if (!_spec.TryApply(state, call, out var next, out var specResult)
                        || !ResultsMatch(call.Result, specResult))
                        return (LinearizabilityResult.Fail(_spec.Name,
                            "No linearization exists for this history."), i + 1L, 0);
                    state = next;
                    order[i] = call.Id;
                }
                return (LinearizabilityResult.Ok(_spec.Name, order), n, 0);
            }
        }

        // Index outgoing real-time constraints once. The count of unmet
        // predecessors is updated and restored as the search places each call.
        var successors = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var remaining = new int[n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                if (i == j) continue;
                var a = calls[i];
                var b = calls[j];
                if (a.ReturnTime is SimTime ra && ra < b.CallTime)
                {
                    successors[i].Add(j);
                    remaining[j]++;
                }
            }

        var perm = new int[n];
        var used = new bool[n];
        long checks = 0, updates = 0;
        // Unknown specifications keep the literal search: neither default object
        // identity nor an arbitrary hash is a proof of semantic equivalence.
        HashSet<Prefix>? failed = _spec is ISequentialMemoizationSpec<TState> memo
            ? new HashSet<Prefix>(new PrefixComparer(memo.StateComparer)) : null;
        var ok = Search(calls, successors, remaining, perm, used, 0, required, _spec.InitialState,
            BigInteger.Zero, failed, ref checks, ref updates, out var witness);
        var result = ok
            ? LinearizabilityResult.Ok(_spec.Name, witness)
            : LinearizabilityResult.Fail(_spec.Name, "No linearization exists for this history.");
        return (result, checks, updates);
    }

    private static bool ResultsMatch(object? actual, object? expected)
    {
        if (actual is null && expected is null) return true;
        if (actual is null || expected is null) return false;
        // Cross-width integral results are compatible only at the exact
        // mathematical value, including the whole unsigned 64-bit range.
        // Floating, decimal, enum and boolean values retain ordinary typed
        // equality; Convert.ToInt64 would silently round fractional values.
        static bool Integral(object value) => value is sbyte or byte or short or ushort
            or int or uint or long or ulong;
        if (Integral(actual) && Integral(expected))
            return Convert.ToDecimal(actual) == Convert.ToDecimal(expected);
        return actual.Equals(expected);
    }

    private bool Search(
        HistoryInvocation[] calls,
        List<int>[] successors,
        int[] remaining,
        int[] perm,
        bool[] used,
        int depth,
        int required,
        TState state,
        BigInteger placed,
        HashSet<Prefix>? failed,
        ref long checks,
        ref long updates,
        out List<long>? witness)
    {
        if (required == 0)
        {
            // Any remaining pending calls may be omitted from the history.
            witness = perm.Take(depth).Select(i => calls[i].Id).ToList();
            return true;
        }

        var prefix = new Prefix(placed, state);
        if (failed?.Contains(prefix) == true)
        {
            witness = null;
            return false;
        }

        for (var i = 0; i < calls.Length; i++)
        {
            if (used[i]) continue;

            // One exact count query replaces repeated global constraint scans.
            checks++;
            if (remaining[i] != 0)
                continue;

            if (!_spec.TryApply(state, calls[i], out var next, out var specResult))
                continue;
            // A pending call has no observed result to constrain its hypothetical completion.
            if (calls[i].HasResult && !ResultsMatch(calls[i].Result, specResult))
                continue;

            used[i] = true;
            perm[depth] = i;
            foreach (var successor in successors[i])
            {
                remaining[successor]--;
                updates++;
            }
            var nextPlaced = failed is null ? placed : placed | (BigInteger.One << i);
            if (Search(calls, successors, remaining, perm, used, depth + 1,
                required - (calls[i].HasResult ? 1 : 0), next,
                nextPlaced, failed, ref checks, ref updates, out witness))
                return true;
            foreach (var successor in successors[i])
            {
                remaining[successor]++;
                updates++;
            }
            used[i] = false;
        }

        // A failed prefix has explored every legal remaining branch. Its
        // precedence counts are determined by the placed set, so equivalent
        // sequential state and the same set imply the same failed subproblem.
        // The bound only limits memory; stopping insertion cannot change results.
        if (failed is not null && failed.Count < MaxFailedPrefixes)
            failed.Add(prefix);
        witness = null;
        return false;
    }
}

public sealed class LinearizabilityResult
{
    public string SpecName { get; init; } = "";
    public bool IsLinearizable { get; init; }
    public string? Detail { get; init; }
    public IReadOnlyList<long>? WitnessOrder { get; init; }

    public static LinearizabilityResult Ok(string name, IReadOnlyList<long>? witness = null) =>
        new() { SpecName = name, IsLinearizable = true, WitnessOrder = witness };

    public static LinearizabilityResult Fail(string name, string detail) =>
        new() { SpecName = name, IsLinearizable = false, Detail = detail };
}
