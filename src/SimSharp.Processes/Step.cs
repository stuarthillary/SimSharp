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

    /// <summary>
    /// Starts the step without the overhead of an iterator, if it waits for a single event at most.
    /// </summary>
    /// <remarks>
    /// The step is completed when the event is processed. If the entity is interrupted in the meantime,
    /// the step is continued by <see cref="Run"/>, which has to handle the interrupt.
    /// </remarks>
    /// <param name="wait">The event to wait for, or null if the step is completed already.</param>
    /// <returns>False if <see cref="Run"/> has to be used.</returns>
    internal virtual bool TryStart(T entity, FlowContext context, out Event wait) {
      wait = null;
      return false;
    }

    internal IEnumerable<Event> Execute(T entity, FlowContext context) {
      return Execute(self ?? (self = new[] { this }), entity, context);
    }
    private Step<T>[] self;

    /// <summary>
    /// Executes the steps one after another, until the entity leaves or fails.
    /// </summary>
    internal static IEnumerable<Event> Execute(IReadOnlyList<Step<T>> steps, T entity, FlowContext context) {
      var env = context.Environment;
      for (var i = 0; i < steps.Count; i++) {
        var step = steps[i];
        var start = env.NowT;
        try {
          step.Enter(entity, context);
          var isCompleted = false;
          if (step.TryStart(entity, context, out var wait)) {
            if (wait != null) yield return wait;
            isCompleted = wait == null || !context.IsInterrupted;
          }
          if (!isCompleted) {
            foreach (var @event in step.Run(entity, context)) {
              if (context.IsStopped) break; // the step did not react
              yield return @event;
            }
          }
        } finally {
          step.Uncount();
        }
        step.Exit(entity, context, start);
        if (context.IsStopped) yield break;
      }
    }

    private protected void Enter(T entity, FlowContext context) {
      context.MustRestart = false;
      Count++; // also without a monitor
      WIP?.UpdateTo(Count);
      Entered?.Invoke(entity, context);
    }

    private protected void Uncount() {
      Count--;
      WIP?.UpdateTo(Count);
    }

    private protected void Exit(T entity, FlowContext context, SimTime start) {
      if (context.HasLeft || context.IsInterrupted && context.Process.Value is TimeLimitReached) {
        Left?.Invoke(entity, context);
      } else if (context.IsInterrupted) {
        Failed?.Invoke(entity, context);
      } else {
        LeadTime?.Add(context.Environment.ToDouble(context.Environment.NowT - start));
        Exited?.Invoke(entity, context);
      }
    }
  }
}
