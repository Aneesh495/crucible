namespace Crucible.Checking;

using Crucible.Abstractions;

/// <summary>
/// Wing–Gong linearizability checker for finite histories.
/// Searches for a total order of completed invocations consistent with the sequential spec
/// and real-time precedence (if A returns before B begins, A must precede B in the order).
/// </summary>
public sealed class LinearizabilityChecker<TState>
{
    private readonly ISequentialSpec<TState> _spec;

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
        var completed = history.Completed.OrderBy(i => i.Id).ToArray();
        var pending = history.Pending.ToArray();
        if (pending.Length > 0)
        {
            return (LinearizabilityResult.Fail(
                _spec.Name,
                $"{pending.Length} invocation(s) still pending."), 0, 0);
        }

        if (completed.Length == 0)
            return (LinearizabilityResult.Ok(_spec.Name), 0, 0);
        var n = completed.Length;

        // Index outgoing real-time constraints once. The count of unmet
        // predecessors is updated and restored as the search places each call.
        var successors = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var remaining = new int[n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                if (i == j) continue;
                var a = completed[i];
                var b = completed[j];
                if (a.ReturnTime is SimTime ra && ra < b.CallTime)
                {
                    successors[i].Add(j);
                    remaining[j]++;
                }
            }

        var perm = new int[n];
        var used = new bool[n];
        long checks = 0, updates = 0;
        var ok = Search(completed, successors, remaining, perm, used, 0, _spec.InitialState, ref checks, ref updates, out var witness);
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
        HistoryInvocation[] completed,
        List<int>[] successors,
        int[] remaining,
        int[] perm,
        bool[] used,
        int depth,
        TState state,
        ref long checks,
        ref long updates,
        out List<long>? witness)
    {
        if (depth == completed.Length)
        {
            witness = perm.Select(i => completed[i].Id).ToList();
            return true;
        }

        for (var i = 0; i < completed.Length; i++)
        {
            if (used[i]) continue;

            // One exact count query replaces repeated global constraint scans.
            checks++;
            if (remaining[i] != 0)
                continue;

            if (!_spec.TryApply(state, completed[i], out var next, out var specResult))
                continue;
            if (!ResultsMatch(completed[i].Result, specResult))
                continue;

            used[i] = true;
            perm[depth] = i;
            foreach (var successor in successors[i])
            {
                remaining[successor]--;
                updates++;
            }
            if (Search(completed, successors, remaining, perm, used, depth + 1, next, ref checks, ref updates, out witness))
                return true;
            foreach (var successor in successors[i])
            {
                remaining[successor]++;
                updates++;
            }
            used[i] = false;
        }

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
