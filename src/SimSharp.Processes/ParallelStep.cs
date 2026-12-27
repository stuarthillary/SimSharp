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
  /// Which of several parallel steps have to be completed before an entity continues.
  /// </summary>
  public enum Join {
    /// <summary>All steps.</summary>
    All,
    /// <summary>The first one, the others are cancelled.</summary>
    First
  }

  /// <summary>
  /// The cause of the interrupt when a parallel step is not necessary anymore.
  /// </summary>
  public sealed class BranchCancelled : ICancellation {
    internal BranchCancelled() { }
  }

  /// <summary>
  /// Does several steps at the same time for the same entity.
  /// </summary>
  /// <remarks>
  /// Each branch is a process of its own and releases its resources at the end. The resources that
  /// the entity has already attached are kept, but cannot be detached by a branch.
  /// If a branch fails, the others are cancelled and the entity fails. If an entity leaves in a branch, only
  /// that branch ends. The entity continues when no branch is left, even if it has left all of them.
  /// Branches are cancelled by an interrupt with <see cref="BranchCancelled"/> as the cause, custom steps must not handle it.
  /// </remarks>
  public sealed class ParallelStep<T> : Step<T> {
    private readonly Join join;
    private readonly Flow<T>[] branches;

    public ParallelStep(Join join, params Step<T>[] branches) {
      if (branches == null) throw new ArgumentNullException(nameof(branches));
      if (branches.Length == 0 || branches.Contains(null)) throw new ArgumentException("At least one step is required and none may be null.", nameof(branches));
      if (join != Join.All && join != Join.First) throw new ArgumentOutOfRangeException(nameof(join));
      this.join = join;
      this.branches = branches.Select(x => x as Flow<T> ?? new Flow<T>().Then(x)).ToArray();
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      var env = context.Environment;
      var done = new Event(env);
      var processes = new List<Process>(branches.Length);
      var remaining = branches.Length;

      void OnEnded(Event process, FlowOutcome outcome) {
        if (done.IsTriggered || processes == null) {
          process.Defuse(); // it was cancelled
        } else if (!process.IsOk) {
          process.Defuse();
          done.Fail(process.Value);
          done.Defuse(); // the entity might wait for a lost resource at the moment
          Cancel(processes);
        } else if (--remaining == 0 || join == Join.First && !outcome.HasLeft) {
          done.Succeed();
          Cancel(processes);
        }
      }

      foreach (var branch in branches) {
        var outcome = new FlowOutcome();
        var process = branch.Start(env, entity, outcome);
        process.AddCallback(x => OnEnded(x, outcome));
        processes.Add(process);
      }
      try {
        foreach (var @event in context.WaitFor(done)) yield return @event;
      } finally {
        if (!done.IsTriggered) {
          var unfinished = processes;
          processes = null;
          Cancel(unfinished);
        }
      }
    }

    private static void Cancel(List<Process> processes) {
      // The resources are released before the entity continues
      foreach (var x in processes)
        if (x.IsAlive) x.Interrupt(new BranchCancelled(), int.MinValue);
    }
  }
}
