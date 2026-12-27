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
  /// A sequence of steps that entities move through. A flow is a step itself and can be part of another flow.
  /// </summary>
  /// <remarks>
  /// Each entity is a separate process. All resources that are still attached are released when the entity
  /// has completed the last step or fails.
  /// </remarks>
  /// <typeparam name="T">The type of the entities.</typeparam>
  public sealed class Flow<T> : Step<T> {
    private readonly List<Step<T>> steps = new List<Step<T>>();

    public IReadOnlyList<Step<T>> Steps { get { return steps; } }

    /// <summary>
    /// Adds a step to the end of this flow.
    /// </summary>
    /// <returns>This flow.</returns>
    public Flow<T> Then(Step<T> step) {
      steps.Add(step ?? throw new ArgumentNullException(nameof(step)));
      return this;
    }

    /// <summary>
    /// Adds a step that is defined by a method, which may yield events like any other process.
    /// </summary>
    public Flow<T> Then(Func<T, FlowContext, IEnumerable<Event>> step) => Then(new CustomStep<T>(step));

    /// <summary>
    /// Adds a step that does not take any time, e.g., to change the entity.
    /// </summary>
    public Flow<T> Do(Action<T> action) {
      if (action == null) throw new ArgumentNullException(nameof(action));
      return Do((entity, _) => action(entity));
    }
    /// <inheritdoc cref="Do(Action{T})"/>
    public Flow<T> Do(Action<T, FlowContext> action) {
      if (action == null) throw new ArgumentNullException(nameof(action));
      IEnumerable<Event> Run(T entity, FlowContext context) {
        action(entity, context);
        yield break;
      }
      return Then(Run);
    }

    /// <summary>Delays entities for some time.</summary>
    public Flow<T> Delay(TimeSpan duration) => Then(new Delay<T>(duration));
    /// <inheritdoc cref="Delay(TimeSpan)"/>
    public Flow<T> Delay(IDistribution<TimeSpan> duration) => Then(new Delay<T>(duration));
    /// <inheritdoc cref="Delay(TimeSpan)"/>
    public Flow<T> Delay(IDistribution<SimDuration> duration) => Then(new Delay<T>(duration));
    /// <inheritdoc cref="Delay(TimeSpan)"/>
    public Flow<T> Delay(Func<T, TimeSpan> duration) => Then(new Delay<T>(duration));

    /// <summary>Waits until the entity has obtained the resource, which it keeps until it is detached.</summary>
    public Flow<T> Attach(Resource resource) => Then(new Attach<T>(ResourceAdapter.For<T>(resource)));
    /// <inheritdoc cref="Attach(Resource)"/>
    /// <param name="priority">The priority of an entity (smaller value = higher priority), defaults to 1.</param>
    public Flow<T> Attach(PriorityResource resource, Func<T, double> priority = null) => Then(new Attach<T>(ResourceAdapter.For(resource, priority)));
    /// <inheritdoc cref="Attach(Resource)"/>
    /// <param name="priority">The priority of an entity (smaller value = higher priority), defaults to 1.</param>
    /// <param name="preempt">Whether an entity may take the resource from a less important one.</param>
    /// <param name="whenPreempted">What an entity does when it loses the resource to a more important one.</param>
    public Flow<T> Attach(PreemptiveResource resource, Func<T, double> priority = null, bool preempt = false, PreemptionPolicy whenPreempted = PreemptionPolicy.Fail)
      => Then(new Attach<T>(ResourceAdapter.For(resource, priority, preempt), whenPreempted));
    /// <inheritdoc cref="Attach(Resource)"/>
    /// <param name="filter">Whether an entity can use a certain resource of the pool, defaults to all.</param>
    public Flow<T> Attach(ResourcePool resource, Func<T, object, bool> filter = null) => Then(new Attach<T>(ResourceAdapter.For(resource, filter)));

    /// <summary>Releases the resource that was attached before.</summary>
    public Flow<T> Detach(IObservableResource resource) => Then(new Detach<T>(resource));

    /// <summary>
    /// Creates a process in which the entity moves through this flow. The entity is the <see cref="Process.Subject"/>.
    /// </summary>
    /// <returns>The process, which can be waited for. It fails if the entity fails.</returns>
    public Process Start(Simulation env, T entity) {
      var process = env.Process(Pass(env, entity));
      process.Subject = entity;
      return process;
    }

    /// <summary>
    /// Creates entities and lets them move through this flow.
    /// </summary>
    /// <param name="interarrivalTime">The time before each entity, including the first one.</param>
    /// <param name="createEntity">Creates the next entity.</param>
    /// <param name="maxCount">The number of entities to create, or null if there is no limit.</param>
    /// <returns>The process that creates the entities. It ends when it is interrupted.</returns>
    public Process Create(Simulation env, IDistribution<TimeSpan> interarrivalTime, Func<T> createEntity, int? maxCount = null) {
      if (interarrivalTime == null) throw new ArgumentNullException(nameof(interarrivalTime));
      return Create(env, () => env.Timeout(interarrivalTime), createEntity, maxCount);
    }
    /// <inheritdoc cref="Create(Simulation, IDistribution{TimeSpan}, Func{T}, int?)"/>
    public Process Create(Simulation env, IDistribution<SimDuration> interarrivalTime, Func<T> createEntity, int? maxCount = null) {
      if (interarrivalTime == null) throw new ArgumentNullException(nameof(interarrivalTime));
      return Create(env, () => env.Timeout(interarrivalTime), createEntity, maxCount);
    }

    private Process Create(Simulation env, Func<Event> wait, Func<T> createEntity, int? maxCount) {
      if (createEntity == null) throw new ArgumentNullException(nameof(createEntity));
      IEnumerable<Event> Source() {
        for (var i = 0L; !maxCount.HasValue || i < maxCount; i++) {
          yield return wait();
          if (env.ActiveProcess.HandleFault()) yield break;
          Start(env, createEntity());
        }
      }
      return env.Process(Source());
    }

    private IEnumerable<Event> Pass(Simulation env, T entity) {
      var context = new FlowContext(env, env.ActiveProcess);
      try {
        foreach (var @event in Execute(entity, context)) yield return @event;
      } finally {
        context.DetachAll();
      }
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      foreach (var step in steps) {
        foreach (var @event in step.Execute(entity, context)) yield return @event;
        if (context.IsInterrupted) yield break;
      }
    }
  }
}
