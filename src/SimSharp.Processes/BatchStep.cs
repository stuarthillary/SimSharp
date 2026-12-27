#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp.Processes {
  /// <summary>
  /// Collects entities into batches, which move through a flow as a single entity. Afterwards, the
  /// members of the batch continue individually.
  /// </summary>
  /// <remarks>
  /// The batch attaches resources on its own, while the members keep those that they have already attached.
  /// A member that is interrupted, or reaches a time limit, drops out. If the batch has already started, it
  /// continues with the others, but still contains that member. If the batch fails or leaves, its members do the same.
  /// </remarks>
  public sealed class BatchStep<T> : Step<T> {
    private sealed class Member {
      public T Entity;
      public Event Done;
    }

    private sealed class Batch {
      public readonly List<Member> Members = new List<Member>();
      public readonly FlowOutcome Outcome = new FlowOutcome();
    }

    private readonly int size;
    private readonly TimeSpan? maxWait;
    private readonly Flow<IReadOnlyList<T>> flow;
    private Batch forming;

    /// <param name="size">The number of entities in a batch.</param>
    /// <param name="flow">The steps of the batch.</param>
    /// <param name="maxWait">The time after which an incomplete batch starts, since its first entity has arrived.
    /// If this is null, entities wait until the batch is complete.</param>
    public BatchStep(int size, Flow<IReadOnlyList<T>> flow, TimeSpan? maxWait = null) {
      if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size), "The size must be > 0.");
      if (maxWait < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maxWait), "The time must not be negative.");
      this.size = size;
      this.flow = flow ?? throw new ArgumentNullException(nameof(flow));
      this.maxWait = maxWait;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      var env = context.Environment;
      var member = new Member { Entity = entity, Done = new Event(env) };
      var batch = forming ?? (forming = CreateBatch(env));
      batch.Members.Add(member);
      if (batch.Members.Count >= size) Start(env, batch);
      try {
        foreach (var @event in context.WaitFor(member.Done)) yield return @event;
      } finally {
        if (!member.Done.IsTriggered) DropOut(batch, member);
      }
      if (!context.IsInterrupted && batch.Outcome.HasLeft) context.Leave();
    }

    private Batch CreateBatch(Simulation env) {
      var batch = new Batch();
      if (maxWait.HasValue) {
        // Entities that arrive at the same time are still included
        env.Timeout(maxWait.Value, int.MaxValue).AddCallback(_ => {
          if (batch == forming) Start(env, batch);
        });
      }
      return batch;
    }

    private void DropOut(Batch batch, Member member) {
      batch.Members.Remove(member);
      // The next batch starts to wait when its first entity arrives
      if (batch == forming && batch.Members.Count == 0) forming = null;
    }

    private void Start(Simulation env, Batch batch) {
      forming = null;
      flow.Start(env, batch.Members.Select(x => x.Entity).ToList(), batch.Outcome).AddCallback(process => {
        // Without members nobody else handles the failure
        if (batch.Members.Count > 0) process.Defuse();
        foreach (var member in batch.Members) {
          if (process.IsOk) {
            member.Done.Succeed();
          } else {
            member.Done.Fail(process.Value);
            member.Done.Defuse(); // the member might wait for a lost resource at the moment
          }
        }
      });
    }
  }
}
