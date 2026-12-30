using System.Text.Json;
using Crucible.Abstractions;
using Crucible.Checking;

var cases = new List<object>();
for (var kind = 0; kind < 3; kind++)
{
    var name = new[] { "register", "queue", "stack" }[kind];
    foreach (var timing in new[] { "sequential", "overlap" })
    {
        var secondStart = timing == "overlap" ? 1 : 3;
        var firstEnd = 2;
        var secondEnd = timing == "overlap" ? 4 : 5;
        var insert = new[] { "write", "enqueue", "push" }[kind];
        var take = new[] { "read", "dequeue", "pop" }[kind];
        foreach (var value in new[] { 10, 20, 99 })
        {
            var ops = new[]
            {
                new Op(0, insert, 10, 0, firstEnd, true),
                new Op(1, insert, 20, secondStart, secondEnd, true),
                new Op(2, take, null, 6, 8, value)
            };
            var history = new ExecutionHistory();
            foreach (var op in ops)
            {
                var id = history.Begin(op.Actor, op.Method, op.Argument, SimTime.Zero.Add(op.Start));
                history.Complete(id, op.Result, SimTime.Zero.Add(op.End));
            }
            var snapshot = history.Snapshot();
            var result = kind switch
            {
                0 => new LinearizabilityChecker<int?>(new RegisterSpec()).Check(snapshot),
                1 => new LinearizabilityChecker<List<int>>(new QueueSpec()).Check(snapshot),
                _ => new LinearizabilityChecker<List<long>>(new StackSpec()).Check(snapshot)
            };
            cases.Add(new { id = $"{name}-{timing}-{value}", kind = name, timing, ops, result.IsLinearizable, result.WitnessOrder, result.Detail });
        }
    }
}
Console.WriteLine(JsonSerializer.Serialize(cases, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
record Op(int Actor, string Method, int? Argument, int Start, int End, object? Result);
