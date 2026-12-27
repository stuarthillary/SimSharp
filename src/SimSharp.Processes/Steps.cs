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
  /// Delays an entity for some time.
  /// </summary>
  public sealed class Delay<T> : Step<T> {
    private readonly Func<T, Simulation, SimDuration> getDuration;

    public Delay(TimeSpan duration) { getDuration = Duration.From<T>(duration); }
    public Delay(IDistribution<TimeSpan> duration) { getDuration = Duration.From<T>(duration); }
    public Delay(IDistribution<SimDuration> duration) { getDuration = Duration.From<T>(duration); }
    /// <param name="duration">Returns the duration for an entity.</param>
    public Delay(Func<T, TimeSpan> duration) { getDuration = Duration.From(duration); }

    internal override bool TryStart(T entity, FlowContext context, out Event wait) {
      context.DelayStart = context.Environment.NowT;
      context.DelayDuration = getDuration(entity, context.Environment);
      wait = context.Environment.Timeout(context.DelayDuration);
      return true;
    }

    // This is only necessary after the first interrupt
    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      var env = context.Environment;
      var start = context.DelayStart;
      var duration = context.DelayDuration;
      var remaining = duration;
      while (context.IsInterrupted) {
        var elapsed = env.NowT - start;
        if (!context.HandlePreemption()) yield break;
        foreach (var @event in context.Reattach()) yield return @event;
        if (context.IsInterrupted) yield break;
        if (context.MustRestart) {
          remaining = duration;
          context.MustRestart = false;
        } else remaining -= elapsed;
        if (remaining <= SimDuration.Zero) yield break;
        start = env.NowT;
        yield return env.Timeout(remaining);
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

    internal override bool TryStart(T entity, FlowContext context, out Event wait) {
      var request = context.Attach(adapter, entity, whenPreempted);
      wait = context.GetPendingRequest();
      return wait == null || wait == request;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      if (context.IsInterrupted && !context.HandlePreemption()) return Enumerable.Empty<Event>();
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

    internal override bool TryStart(T entity, FlowContext context, out Event wait) {
      context.Detach(resource);
      wait = null;
      return true;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) => Enumerable.Empty<Event>();
  }

  /// <summary>
  /// Calls a method that does not take any time.
  /// </summary>
  public sealed class ActionStep<T> : Step<T> {
    private readonly Action<T, FlowContext> action;

    public ActionStep(Action<T, FlowContext> action) {
      this.action = action ?? throw new ArgumentNullException(nameof(action));
    }

    internal override bool TryStart(T entity, FlowContext context, out Event wait) {
      action(entity, context);
      wait = null;
      return true;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) => Enumerable.Empty<Event>();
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
