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
  /// has completed the last step, leaves, or fails.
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
    public Flow<T> Do(Action<T, FlowContext> action) => Then(new ActionStep<T>(action));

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
    /// Chooses one of several steps for each entity. Usually, these are flows.
    /// </summary>
    public Flow<T> Distribute(Routing routing, params Step<T>[] steps) => Then(new Distribute<T>(routing, steps));
    /// <inheritdoc cref="Distribute(Routing, Step{T}[])"/>
    /// <param name="weights">The relative frequency of each step.</param>
    public Flow<T> Distribute(IEnumerable<double> weights, params Step<T>[] steps) => Then(new Distribute<T>(weights, steps));
    /// <inheritdoc cref="Distribute(Routing, Step{T}[])"/>
    /// <param name="select">Returns the step for an entity, or null if it should continue without any.</param>
    public Flow<T> Distribute(Func<T, Step<T>> select) => Then(new Distribute<T>(select));

    /// <summary>
    /// Adds steps that are done at least once, and again as long as the condition is true.
    /// </summary>
    /// <param name="steps">Adds the steps to a new flow.</param>
    public Flow<T> RepeatWhile(Func<T, bool> condition, Action<Flow<T>> steps) => Then(new Repeat<T>(Build(steps), condition));

    /// <summary>
    /// Adds steps that have to be completed within some time. Otherwise, the entity releases the resources
    /// that were attached in these steps and leaves the flow.
    /// </summary>
    /// <param name="limit">The time after which an entity gives up. If it is 0, the entity does not wait at all.</param>
    /// <param name="steps">Adds the steps to a new flow.</param>
    /// <param name="otherwise">Adds what an entity does before it leaves to a new flow.</param>
    public Flow<T> Within(TimeSpan limit, Action<Flow<T>> steps, Action<Flow<T>> otherwise = null) => Then(new TimeLimit<T>(limit, Build(steps), BuildOptional(otherwise)));
    /// <inheritdoc cref="Within(TimeSpan, Action{Flow{T}}, Action{Flow{T}})"/>
    public Flow<T> Within(IDistribution<TimeSpan> limit, Action<Flow<T>> steps, Action<Flow<T>> otherwise = null) => Then(new TimeLimit<T>(limit, Build(steps), BuildOptional(otherwise)));
    /// <inheritdoc cref="Within(TimeSpan, Action{Flow{T}}, Action{Flow{T}})"/>
    public Flow<T> Within(IDistribution<SimDuration> limit, Action<Flow<T>> steps, Action<Flow<T>> otherwise = null) => Then(new TimeLimit<T>(limit, Build(steps), BuildOptional(otherwise)));
    /// <inheritdoc cref="Within(TimeSpan, Action{Flow{T}}, Action{Flow{T}})"/>
    public Flow<T> Within(Func<T, TimeSpan> limit, Action<Flow<T>> steps, Action<Flow<T>> otherwise = null) => Then(new TimeLimit<T>(limit, Build(steps), BuildOptional(otherwise)));

    /// <summary>
    /// Lets entities leave the flow without completing the remaining steps.
    /// </summary>
    /// <param name="condition">Whether an entity leaves, defaults to all.</param>
    public Flow<T> Leave(Func<T, bool> condition = null) {
      return Do((entity, context) => { if (condition == null || condition(entity)) context.Leave(); });
    }

    /// <summary>
    /// Puts entities into the store, where they wait until another process gets them.
    /// </summary>
    /// <param name="priority">The priority of an entity (smaller value = higher priority), if the store uses <see cref="QueuePolicy.Priority"/>.</param>
    /// <param name="whenFull">Adds what an entity does before it leaves, because the store is full, to a new flow. If this is null, entities wait until there is space.</param>
    public Flow<T> Queue(Store<T> store, Func<T, double> priority = null, Action<Flow<T>> whenFull = null) => Then(new QueueStep<T>(store, priority, BuildOptional(whenFull)));

    /// <summary>
    /// Collects entities into batches, which move through the steps as a single entity. Afterwards, the
    /// members of the batch continue individually.
    /// </summary>
    /// <param name="size">The number of entities in a batch.</param>
    /// <param name="steps">Adds the steps of the batch to a new flow.</param>
    public Flow<T> InBatches(int size, Action<Flow<IReadOnlyList<T>>> steps) => Then(new BatchStep<T>(size, Flow<IReadOnlyList<T>>.Build(steps)));
    /// <inheritdoc cref="InBatches(int, Action{Flow{IReadOnlyList{T}}})"/>
    /// <param name="maxWait">The time after which an incomplete batch starts, since its first entity has arrived.</param>
    public Flow<T> InBatches(int size, TimeSpan maxWait, Action<Flow<IReadOnlyList<T>>> steps) => Then(new BatchStep<T>(size, Flow<IReadOnlyList<T>>.Build(steps), maxWait));

    /// <summary>
    /// Does several steps at the same time and waits until all of them are completed.
    /// </summary>
    public Flow<T> InParallel(params Step<T>[] branches) => InParallel(Join.All, branches);
    /// <summary>
    /// Does several steps at the same time.
    /// </summary>
    /// <param name="join">Which steps have to be completed before the entity continues.</param>
    /// <param name="branches">The steps, which usually are flows.</param>
    public Flow<T> InParallel(Join join, params Step<T>[] branches) => Then(new ParallelStep<T>(join, branches));

    /// <summary>
    /// Takes an item from the store.
    /// </summary>
    /// <param name="use">Is called when the item was obtained.</param>
    /// <param name="filter">Whether an entity can use a certain item, defaults to all.</param>
    /// <param name="itemPriority">The priority with which an item is returned if the entity gives up, if the store uses <see cref="QueuePolicy.Priority"/>.</param>
    public Flow<T> Take<TItem>(Store<TItem> store, Action<T, TItem> use, Func<T, TItem, bool> filter = null, Func<TItem, double> itemPriority = null) {
      if (use == null) throw new ArgumentNullException(nameof(use));
      return Take(store, 1, (entity, items) => use(entity, items[0]), filter, itemPriority);
    }
    /// <summary>
    /// Takes several items from the store.
    /// </summary>
    /// <param name="count">The number of items.</param>
    /// <param name="use">Is called when all items were obtained.</param>
    /// <param name="filter">Whether an entity can use a certain item, defaults to all.</param>
    /// <param name="itemPriority">The priority with which items are returned if the entity gives up, if the store uses <see cref="QueuePolicy.Priority"/>.</param>
    public Flow<T> Take<TItem>(Store<TItem> store, int count, Action<T, IReadOnlyList<TItem>> use, Func<T, TItem, bool> filter = null, Func<TItem, double> itemPriority = null)
      => Then(new TakeStep<T, TItem>(store, count, use, filter, itemPriority));

    private static Flow<T> Build(Action<Flow<T>> steps) {
      if (steps == null) throw new ArgumentNullException(nameof(steps));
      var flow = new Flow<T>();
      steps(flow);
      return flow;
    }

    private static Flow<T> BuildOptional(Action<Flow<T>> steps) => steps == null ? null : Build(steps);

    /// <summary>
    /// Creates a process in which the entity moves through this flow. The entity is the <see cref="Process.Subject"/>.
    /// </summary>
    /// <returns>The process, which can be waited for. It fails if the entity fails.</returns>
    public Process Start(Simulation env, T entity) => Start(env, entity, null);

    internal Process Start(Simulation env, T entity, FlowOutcome outcome) {
      var process = env.Process(Pass(env, entity, outcome));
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

    private IEnumerable<Event> Pass(Simulation env, T entity, FlowOutcome outcome) {
      var context = new FlowContext(env, env.ActiveProcess);
      if (outcome != null) outcome.Context = context;
      try {
        // The same as Execute(entity, context), but with one iterator less for every entity
        try {
          Enter(entity, context);
          foreach (var @event in Execute(steps, entity, context)) yield return @event;
        } finally {
          Uncount();
        }
        Exit(entity, context, context.StartTime);
      } finally {
        context.DetachAll();
      }
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) => Execute(steps, entity, context);
  }
}
