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
  /// Delays an entity for some time.
  /// </summary>
  public sealed class Delay<T> : Step<T> {
    private readonly Func<T, Simulation, SimDuration> getDuration;

    public Delay(TimeSpan duration) : this(_ => duration) { }
    public Delay(IDistribution<TimeSpan> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      getDuration = (_, env) => ToDuration(env, env.Rand(duration));
    }
    public Delay(IDistribution<SimDuration> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      getDuration = (_, env) => env.Rand(duration);
    }
    /// <param name="duration">Returns the duration for an entity.</param>
    public Delay(Func<T, TimeSpan> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      getDuration = (entity, env) => ToDuration(env, duration(entity));
    }

    private static SimDuration ToDuration(Simulation env, TimeSpan duration) {
      var result = env.ToDuration(duration);
      // As for other timeouts, short delays must not be rounded to 0
      return result == SimDuration.Zero ? new SimDuration(Math.Sign(duration.Ticks)) : result;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      var env = context.Environment;
      var duration = getDuration(entity, env);
      var remaining = duration;
      while (true) {
        var start = env.NowT;
        yield return env.Timeout(remaining);
        if (!context.IsInterrupted) yield break;
        var elapsed = env.NowT - start;
        if (!context.HandlePreemption()) yield break;
        foreach (var @event in context.Reattach()) yield return @event;
        if (context.IsInterrupted) yield break;
        if (context.MustRestart) {
          remaining = duration;
          context.MustRestart = false;
        } else remaining -= elapsed;
        if (remaining <= SimDuration.Zero) yield break;
      }
    }
  }

  /// <summary>
  /// Requests a resource and waits until it is obtained. The entity keeps it until it is detached,
  /// or until the entity has left the flow.
  /// </summary>
  public sealed class Attach<T> : Step<T> {
    private readonly IResourceAdapter<T> adapter;
    private readonly PreemptionPolicy whenPreempted;

    /// <param name="adapter">Defines how the resource is requested, see <see cref="ResourceAdapter"/>.</param>
    /// <param name="whenPreempted">What to do when the resource is lost to a more important request.</param>
    public Attach(IResourceAdapter<T> adapter, PreemptionPolicy whenPreempted = PreemptionPolicy.Fail) {
      this.adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
      this.whenPreempted = whenPreempted;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      context.Attach(adapter, entity, whenPreempted);
      return context.Reattach();
    }
  }

  /// <summary>
  /// Releases a resource that is attached to the entity. This does not take any time.
  /// </summary>
  public sealed class Detach<T> : Step<T> {
    private readonly IObservableResource resource;

    public Detach(IObservableResource resource) {
      this.resource = resource ?? throw new ArgumentNullException(nameof(resource));
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      context.Detach(resource);
      yield break;
    }
  }

  /// <summary>
  /// A step that is defined by a method, which may yield events like any other process.
  /// </summary>
  public sealed class CustomStep<T> : Step<T> {
    private readonly Func<T, FlowContext, IEnumerable<Event>> run;

    public CustomStep(Func<T, FlowContext, IEnumerable<Event>> run) {
      this.run = run ?? throw new ArgumentNullException(nameof(run));
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) => run(entity, context);
  }
}
