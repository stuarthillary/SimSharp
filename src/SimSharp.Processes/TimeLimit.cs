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
  /// The cause of an interrupt by which a flow stops an entity on purpose, this is not a failure.
  /// </summary>
  internal interface ICancellation { }

  /// <summary>
  /// The cause of the interrupt when the time limit of an entity is reached.
  /// </summary>
  public sealed class TimeLimitReached : ICancellation {
    internal TimeLimitReached() { }
  }

  /// <summary>
  /// Entities that do not complete a step in time stop with it and leave the flow, unless they can continue without it.
  /// </summary>
  /// <remarks>
  /// Resources that were attached in the step are released. If the step is completed just when the
  /// limit is reached, the entity continues. The step is interrupted with <see cref="TimeLimitReached"/>
  /// as the cause, custom steps must not handle this interrupt.
  /// </remarks>
  public sealed class TimeLimit<T> : Step<T> {
    private readonly Func<T, Simulation, SimDuration> getLimit;
    private readonly Step<T> step;
    private readonly Step<T> otherwise;

    /// <summary>
    /// Whether entities that give up continue with the next step instead of leaving the flow.
    /// </summary>
    public bool ContinuesAfterwards { get; set; }

    /// <param name="limit">The time after which an entity gives up.</param>
    /// <param name="step">The step that has to be completed in time.</param>
    /// <param name="otherwise">What an entity does after it has given up, or null.</param>
    public TimeLimit(TimeSpan limit, Step<T> step, Step<T> otherwise = null) : this(Duration.From<T>(limit), step, otherwise) { }
    /// <inheritdoc cref="TimeLimit{T}(TimeSpan, Step{T}, Step{T})"/>
    public TimeLimit(IDistribution<TimeSpan> limit, Step<T> step, Step<T> otherwise = null) : this(Duration.From<T>(limit), step, otherwise) { }
    /// <inheritdoc cref="TimeLimit{T}(TimeSpan, Step{T}, Step{T})"/>
    public TimeLimit(IDistribution<SimDuration> limit, Step<T> step, Step<T> otherwise = null) : this(Duration.From<T>(limit), step, otherwise) { }
    /// <inheritdoc cref="TimeLimit{T}(TimeSpan, Step{T}, Step{T})"/>
    public TimeLimit(Func<T, TimeSpan> limit, Step<T> step, Step<T> otherwise = null) : this(Duration.From(limit), step, otherwise) { }
    private TimeLimit(Func<T, Simulation, SimDuration> getLimit, Step<T> step, Step<T> otherwise) {
      this.getLimit = getLimit;
      this.step = step ?? throw new ArgumentNullException(nameof(step));
      this.otherwise = otherwise;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      var env = context.Environment;
      var process = context.Process;
      var cause = new TimeLimitReached();
      var mark = context.Mark();
      var isActive = true;
      // Everything else that happens at the same time comes first, thus entities continue in case of a tie.
      env.Timeout(getLimit(entity, env), int.MaxValue).AddCallback(_ => {
        // The interrupt is delivered before anything else, in particular before the step can be completed.
        if (isActive && process.IsAlive) process.Interrupt(cause, int.MinValue);
      });
      try {
        foreach (var @event in step.Execute(entity, context)) yield return @event;
      } finally {
        isActive = false;
      }
      if (!context.IsInterrupted || process.Value != cause) yield break;

      process.HandleFault();
      context.DetachSince(mark);
      if (otherwise != null) {
        foreach (var @event in otherwise.Execute(entity, context)) yield return @event;
        if (context.IsInterrupted) yield break;
      }
      if (!ContinuesAfterwards) context.Leave();
    }
  }
}
