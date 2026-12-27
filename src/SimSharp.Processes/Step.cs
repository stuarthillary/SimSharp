#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;

namespace SimSharp.Processes {
  /// <summary>
  /// A part of a flow, e.g., a delay. A step may be used by any number of entities at the same time.
  /// </summary>
  /// <remarks>
  /// Like resources, steps with monitors belong to a single run and have to be created again when the simulation is reset.
  /// </remarks>
  /// <typeparam name="T">The type of the entities.</typeparam>
  public abstract class Step<T> {
    public string Name { get; set; }

    /// <summary>
    /// The number of entities that are currently in this step.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>Tracks the number of entities in this step.</summary>
    public ITimeSeriesMonitor WIP { get; set; }
    /// <summary>Tracks the time that entities have spent in this step. Only those that have completed it are included.</summary>
    public ISampleMonitor LeadTime { get; set; }

    /// <summary>Occurs when an entity enters this step.</summary>
    public event Action<T, FlowContext> Entered;
    /// <summary>Occurs when an entity has completed this step.</summary>
    public event Action<T, FlowContext> Exited;
    /// <summary>Occurs when an entity leaves the flow in this step, because an interrupt or a failed event was not handled.</summary>
    public event Action<T, FlowContext> Failed;

    /// <summary>Occurs when an entity leaves the flow in this step, e.g., because it has waited for too long.</summary>
    public event Action<T, FlowContext> Left;

    /// <summary>
    /// Describes what happens to an entity in this step.
    /// </summary>
    /// <remarks>
    /// This is part of the process of the entity. When the process is interrupted, see <see cref="FlowContext.IsInterrupted"/>.
    /// </remarks>
    protected abstract IEnumerable<Event> Run(T entity, FlowContext context);

    internal IEnumerable<Event> Execute(T entity, FlowContext context) {
      var env = context.Environment;
      var start = env.NowT;
      context.MustRestart = false;
      Count++; // also without a monitor
      WIP?.UpdateTo(Count);
      try {
        Entered?.Invoke(entity, context);
        foreach (var @event in Run(entity, context)) {
          if (context.IsStopped) break; // the step did not react
          yield return @event;
        }
      } finally {
        Count--;
        WIP?.UpdateTo(Count);
      }
      if (context.HasLeft || context.IsInterrupted && context.Process.Value is TimeLimitReached) {
        Left?.Invoke(entity, context);
      } else if (context.IsInterrupted) {
        Failed?.Invoke(entity, context);
      } else {
        LeadTime?.Add(env.ToDouble(env.NowT - start));
        Exited?.Invoke(entity, context);
      }
    }
  }
}
