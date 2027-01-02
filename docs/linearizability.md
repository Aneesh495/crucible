# Finite-history linearizability: real-time constraints and exact search

The checker in [LinearizabilityChecker.cs](../src/Crucible.Checking/LinearizabilityChecker.cs)
answers whether a finite recorded history admits a legal sequential
explanation. This is a safety property, not a guarantee of progress,
fairness, unbounded correctness, or the behavior of every possible
schedule. A positive result contains the invocation-ID witness used by
the model; a negative result means the implemented specification cannot
explain this finite history.

## 1. History and real-time order

Each recorded invocation has a unique ID, method, argument, call time,
and optionally return time and observed result. A completed invocation has
both a return time and result marker (the result itself may be null).
Completed operations returning before their own call and duplicate IDs
are malformed. The checker rejects them before constructing a graph.

For operations i and j define the real-time edge

```text
i < H j   iff  i has a return and return(i) < call(j)
```

(The expression denotes a strict order, not invocation-ID order.)
The strict comparison is important: equal simulated clock endpoints do
not by themselves prove which event preceded the other. Every legal
sequential witness must be a topological order of these real-time
constraints for the operations it includes. It is not enough to sort
invocations by their start times.

A pending invocation has no observed result. It may be omitted, or
hypothetically completed if its position and sequential result satisfy
the specification. For example, an unfinished write(42) can explain a
completed read(42) that starts after the write was called. It cannot
explain a completed read that returned before the write was called.
The witness may therefore include pending operations without asserting
that the real execution completed them.

[ExecutionHistory.cs](../src/Crucible.Checking/ExecutionHistory.cs) records
invocations and detaches their mutable metadata on read/snapshot. Opaque
argument/result objects are not generally deep-copied; callers must
provide stable values when a specification depends on them.

## 2. Sequential specifications

A specification supplies an initial state and deterministic transition:

```text
TryApply(state, invocation) -> accepted?, nextState, result
```

A rejected operation cannot extend a witness. A completed invocation
additionally requires its observed result to match the specification's
computed result. Integral values of different widths are compared at
their exact mathematical value, without narrowing an unsigned value or
rounding floating values to integers. Other values retain typed equality;
null is a legitimate observed value.

Built-in [SequentialSpecs.cs](../src/Crucible.Checking/SequentialSpecs.cs)
implement registers, FIFO queues, LIFO stacks and sets. For a register,
write replaces the stored value, read returns it, and compare-and-swap
conditionally updates it. Queue and stack state ordering is significant;
set equality depends on membership rather than iteration order.
The built-in list/set transitions return new containers, rather than
mutating previously compared states.

## 3. Indexed topological search

Let n be the invocation count. The general path builds one successor
list per invocation and initializes each node's remaining-predecessor
count. It then searches an incrementally constructed sequence of used IDs.

```text
search(state, placed, remaining, mandatoryLeft):
    if mandatoryLeft == 0:
        return the current witness
    for each unused operation i in stable ID order:
        count a candidate check
        if remaining[i] != 0: continue
        accepted, next, result = spec.TryApply(state, i)
        if !accepted: continue
        if completed(i) and result != observed(i): continue
        mark i used
        decrement remaining[j] for each successor j of i
        if search(next, placed + i, remaining, ...):
            return witness
        restore successor counts and unused flag
    return failure
```

The invariant after each placement is that remaining[j] equals the
number of its predecessors outside the placed set. Thus a zero-count
candidate never violates an already recorded real-time edge. Restoring
the exact successor counts when a branch fails recovers the prior state.
Witness prefixes are admitted only via successful sequential
transitions and exact observed completed results. Inductively, an
accepted witness explains every completed call while satisfying the
real-time constraints. Conversely, any legal finite extension selects
an available candidate at each step; the exhaustive search explores
that branch unless an equivalent failed subproblem was already proved.

This algorithm stops when every completed call has been placed.
Remaining pending calls may be omitted. If a pending call is needed to
explain a completed result, a valid transition through it appears in the
search before that mandatory call. Such a pending call's own hypothetical
result is unconstrained, because no outcome was observed.

### Memoization is semantic, not just hashing

For a specification implementing ISequentialMemoizationSpec, the failed
prefix key is (placed set, exact sequential state), with the set stored
as a BigInteger bitset. The remaining-predecessor vector is determined
entirely by the set. Mandatory calls remaining also depend only on the
set. Under the specification's stated contract, equivalent states give
identical future transitions; two equal keys therefore have exactly the
same legal suffix problem even when their earlier witness orders differ.

Only a fully explored failed key is inserted. Hashes are used as lookup
accelerators; an equality comparer still resolves collisions. The
cache has a 100,000-entry limit; stopping insertions can cost time but
cannot invalidate a negative or positive result. Unknown specifications
without an exact stable semantic comparer use the literal search.
Mutable cached states or a custom comparer that merges distinguishable
states would violate the specification contract; the checker cannot
establish that contract automatically.

## 4. Strict sequential fast path

There is a common special case in which the general search is
unnecessary: every call is completed and consecutive intervals in
call-time order satisfy return(i) < call(i+1).

Proof: by valid invocation intervals, the call time of each operation is
at or before its return. Adjacent strict separation implies return(i)
< call(j) for every i<j in the sorted order. Thus every pair of operations
is real-time ordered, and the only legal permutation is that chronology.
If any result mismatches the single sequential execution, no alternate
permutation can repair it. If every transition succeeds, the chronology
itself is a witness.

The implementation sorts by call time, checks strict separation, and
applies the specification iteratively exactly once per operation. It
constructs no predecessor graph and performs no recursive backtracking.
Equal endpoints, overlaps, and pending operations deliberately use the
general path rather than assuming a total order.

The structural counters in CheckWithWork describe candidate checks and
predecessor updates, not a timing estimate. For 64 strictly sequential
valid writes the old graph path applied 2016 edge updates (=64*63/2).
The strict path performs 64 transitions and zero edge updates. A sorted
20,000-operation native fixture with reverse invocation IDs verifies
the chronological witness and rejects a deliberately wrong final result.

## 5. Cost and limits

* The general graph construction checks ordered pairs, taking O(n^2)
  structural time and O(n+m) graph space for m real-time edges.
* At each searched prefix, the candidate scan can inspect O(n) unused
  positions and placement/unplacement updates outgoing edges. A history
  with many overlapping operations can have factorially many
  permutations; memoization reduces repeated equivalent suffixes but
  does not guarantee polynomial search.
* The strict path needs O(n log n) sorting, O(n) interval/transition
  work and O(n) storage. Sequential spec operations may themselves be
  nonconstant (for example, copying a list-backed queue); these bounds
  describe the checker structure apart from specification cost.
* The general search is recursive and remains bounded in practice by
  available stack/time/state space. The strict fast path is not a
  whole-checker stack-resilience guarantee.

There is no correctness claim here for overlapping operations with an
incorrect or nondeterministic specification, probabilistic equality,
infinite histories, or progress. The simulator's schedule exploration
and classification are distinct from checking one finite history.

## 6. Reproducible verification

[CheckingTests.cs](../tests/Crucible.Tests/CheckingTests.cs) contains
literal independent subset/permutation oracles for pending extensions
and small three-invocation real-time orders, exact state memoization
comparisons for the four built-in specifications, cross-width integer
and malformed-history controls, and the strict-chain 20,000-call test.
An equal-endpoint fixture requires reorderability. A separate recorder
test checks mutation of returned invocation metadata cannot corrupt the
authoritative history. The tests run in the normal native xUnit suite:

```sh
dotnet restore --locked-mode
dotnet test --configuration Release --no-restore
```

See the current [CI workflow](../.github/workflows/ci.yml) for toolchain
and operating-system coverage. The older verification report documents
historical runs; its test count is not a claim of the current suite size.

Primary reference: J. M. Wing and C. Gong, *Testing and verifying
concurrent objects*, Journal of Parallel and Distributed Computing
17 (1993), 164–182. This implementation adapts finite-history search;
the indexed counters, pending-call handling, and strict-order fast
path described above are its particular implementation choices.
