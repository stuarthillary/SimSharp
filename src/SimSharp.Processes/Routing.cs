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
  /// How entities are distributed among several steps.
  /// </summary>
  public enum Routing {
    /// <summary>The steps take turns.</summary>
    RoundRobin,
    /// <summary>All steps have the same probability.</summary>
    Random,
    /// <summary>The step with the fewest entities is chosen, or the first one of these.</summary>
    LeastBusy
  }

  /// <summary>
  /// Chooses one of several steps for each entity. Usually, these are flows. Afterwards, all entities
  /// continue with the step that follows this one.
  /// </summary>
  public sealed class Distribute<T> : Step<T> {
    private readonly Func<T, Simulation, Step<T>> select;

    public Distribute(Routing routing, params Step<T>[] steps) {
      steps = Copy(steps);
      switch (routing) {
        case Routing.RoundRobin:
          var next = 0;
          select = (_, __) => {
            var step = steps[next];
            next = (next + 1) % steps.Length;
            return step;
          };
          break;
        case Routing.Random:
          var distribution = new EmpiricalUniform<Step<T>>(steps);
          select = (_, env) => env.Rand(distribution);
          break;
        case Routing.LeastBusy: select = (_, __) => steps.Aggregate((best, x) => x.Count < best.Count ? x : best); break;
        default: throw new ArgumentOutOfRangeException(nameof(routing));
      }
    }

    /// <param name="weights">The relative frequency of each step.</param>
    /// <param name="steps">The steps to choose from.</param>
    public Distribute(IEnumerable<double> weights, params Step<T>[] steps) {
      steps = Copy(steps);
      var copy = weights?.ToArray() ?? throw new ArgumentNullException(nameof(weights));
      if (copy.Length != steps.Length) throw new ArgumentException("The number of weights and steps must be the same.", nameof(weights));
      if (copy.Any(x => !(x >= 0) || double.IsInfinity(x)) || copy.All(x => x == 0))
        throw new ArgumentException("The weights must not be negative and at least one has to be > 0.", nameof(weights));
      var distribution = new EmpiricalNonUniform<Step<T>>(steps, copy);
      select = (_, env) => env.Rand(distribution);
    }

    /// <param name="select">Returns the step for an entity, or null if it should continue without any.</param>
    public Distribute(Func<T, Step<T>> select) {
      if (select == null) throw new ArgumentNullException(nameof(select));
      this.select = (entity, _) => select(entity);
    }

    private static Step<T>[] Copy(Step<T>[] steps) {
      if (steps == null) throw new ArgumentNullException(nameof(steps));
      if (steps.Length == 0 || steps.Contains(null)) throw new ArgumentException("At least one step is required and none may be null.", nameof(steps));
      return steps.ToArray();
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      return select(entity, context.Environment)?.Execute(entity, context) ?? Enumerable.Empty<Event>();
    }
  }

  /// <summary>
  /// Repeats a step, which is done at least once.
  /// </summary>
  public sealed class Repeat<T> : Step<T> {
    private readonly Step<T> step;
    private readonly Func<T, bool> condition;

    /// <param name="step">The step to repeat.</param>
    /// <param name="condition">Whether an entity that has completed the step has to do it again.</param>
    public Repeat(Step<T> step, Func<T, bool> condition) {
      this.step = step ?? throw new ArgumentNullException(nameof(step));
      this.condition = condition ?? throw new ArgumentNullException(nameof(condition));
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      do {
        foreach (var @event in step.Execute(entity, context)) yield return @event;
      } while (!context.IsStopped && condition(entity));
    }
  }
}
