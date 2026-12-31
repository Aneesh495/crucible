namespace Crucible.Checking;

using Crucible.Abstractions;

public sealed class RegisterSpec : ISequentialMemoizationSpec<int?>
{
    public string Name => "register";
    public IEqualityComparer<int?> StateComparer => EqualityComparer<int?>.Default;

    public int? InitialState => null;

    public bool TryApply(int? state, HistoryInvocation invocation, out int? next, out object? result)
    {
        result = null;
        next = state;
        switch (invocation.Method)
        {
            case "write":
                if (invocation.Argument is not int v)
                {
                    result = null;
                    return false;
                }
                next = v;
                result = true;
                return true;
            case "read":
                result = state;
                return true;
            case "compareAndSwap":
                if (invocation.Argument is not (int expected, int update))
                {
                    result = null;
                    return false;
                }
                if (state == expected)
                {
                    next = update;
                    result = true;
                }
                else
                {
                    result = false;
                }
                return true;
            default:
                result = null;
                return false;
        }
    }
}

public sealed class StackSpec : ISequentialMemoizationSpec<List<long>>
{
    public string Name => "stack";
    public IEqualityComparer<List<long>> StateComparer => OrderedListComparer<long>.Instance;

    public List<long> InitialState => new();

    public bool TryApply(List<long> state, HistoryInvocation invocation, out List<long> next, out object? result)
    {
        next = new List<long>(state);
        result = null;
        switch (invocation.Method)
        {
            case "push":
                long val;
                if (invocation.Argument is long l) val = l;
                else if (invocation.Argument is int i) val = i;
                else return false;

                next.Add(val);
                result = true;
                return true;

            case "pop":
                if (next.Count == 0)
                {
                    result = null;
                    return true;
                }
                var top = next[^1];
                next.RemoveAt(next.Count - 1);
                result = top;
                return true;

            case "size":
                result = (long)next.Count;
                return true;

            default:
                next = state;
                return false;
        }
    }
}

public sealed class QueueSpec : ISequentialMemoizationSpec<List<int>>
{
    public string Name => "queue";
    public IEqualityComparer<List<int>> StateComparer => OrderedListComparer<int>.Instance;

    public List<int> InitialState => new();

    public bool TryApply(List<int> state, HistoryInvocation invocation, out List<int> next, out object? result)
    {
        next = new List<int>(state);
        result = null;
        switch (invocation.Method)
        {
            case "enqueue":
                int v;
                if (invocation.Argument is int i) v = i;
                else if (invocation.Argument is long l && l >= int.MinValue && l <= int.MaxValue) v = (int)l;
                else return false;
                next.Add(v);
                result = true;
                return true;
            case "dequeue":
                if (next.Count == 0)
                {
                    result = null;
                    return true;
                }
                var head = next[0];
                next.RemoveAt(0);
                result = head;
                return true;
            case "size":
                result = next.Count;
                return true;
            default:
                result = null;
                next = state;
                return false;
        }
    }
}

public sealed class SetSpec : ISequentialMemoizationSpec<HashSet<string>>
{
    public string Name => "set";
    public IEqualityComparer<HashSet<string>> StateComparer { get; } = HashSet<string>.CreateSetComparer();

    public HashSet<string> InitialState => new(StringComparer.Ordinal);

    public bool TryApply(HashSet<string> state, HistoryInvocation invocation, out HashSet<string> next, out object? result)
    {
        next = new HashSet<string>(state, StringComparer.Ordinal);
        result = null;
        switch (invocation.Method)
        {
            case "add":
                if (invocation.Argument is not string s)
                    return false;
                var added = next.Add(s);
                result = added;
                return true;
            case "remove":
                if (invocation.Argument is not string r)
                    return false;
                var removed = next.Remove(r);
                result = removed;
                return true;
            case "contains":
                if (invocation.Argument is not string c)
                    return false;
                result = next.Contains(c);
                return true;
            default:
                result = null;
                next = state;
                return false;
        }
    }
}

// Built-in list specifications return fresh state for each transition and do
// not mutate an earlier state. Ordered equality is essential for FIFO/LIFO.
internal sealed class OrderedListComparer<T> : IEqualityComparer<List<T>>
{
    public static OrderedListComparer<T> Instance { get; } = new();
    public bool Equals(List<T>? x, List<T>? y) => ReferenceEquals(x, y)
        || (x is not null && y is not null && x.SequenceEqual(y));

    public int GetHashCode(List<T> obj)
    {
        var hash = new HashCode();
        hash.Add(obj.Count);
        foreach (var item in obj) hash.Add(item);
        return hash.ToHashCode();
    }
}
