#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp {
  /// <summary>
  /// A store for items of a certain type. It holds a variable number of individual items.
  ///
  /// The order in which items are removed, and in which waiting gets and puts are processed,
  /// can be chosen individually. All of them default to FIFO order as in <see cref="Store"/>.
  ///
  /// A get may have a filter, it then obtains the first item that matches as in <see cref="FilterStore"/>.
  /// </summary>
  /// <remarks>
  /// A get whose filter does not match any item is skipped, so that those behind it may be served.
  /// For the puts, only the first one according to the policy is considered at any time.
  /// </remarks>
  /// <typeparam name="T">The type of the items.</typeparam>
  public class Store<T> : IObservableStore {

    /// <summary>
    /// The maximum number of items. Derived classes that increase it have to call <see cref="TriggerPut"/> afterwards.
    /// </summary>
    public int Capacity { get; protected set; }

    public int Count { get { return items.Count; } }

    /// <summary>The order in which items are removed.</summary>
    public QueuePolicy ItemPolicy { get { return items.Policy; } }

    /// <summary>The order in which waiting gets are processed.</summary>
    public QueuePolicy GetPolicy { get { return getQueue.Policy; } }

    /// <summary>The order in which waiting puts are processed.</summary>
    public QueuePolicy PutPolicy { get { return putQueue.Policy; } }

    /// <inheritdoc cref="IObservableStore.StoredItems"/>
    public IEnumerable<T> StoredItems { get { return items.InOrder().Select(x => (T)x.Item); } }
    IEnumerable<object> IObservableStore.StoredItems { get { return items.InOrder().Select(x => x.Item); } }

    /// <inheritdoc cref="IObservableStore.WaitingPuts"/>
    public IEnumerable<StorePut<T>> WaitingPuts { get { return putQueue.InOrder(); } }
    IEnumerable<StorePut> IObservableStore.WaitingPuts { get { return WaitingPuts; } }

    /// <inheritdoc cref="IObservableStore.WaitingGets"/>
    public IEnumerable<StoreGet<T>> WaitingGets { get { return getQueue.InOrder(); } }
    IEnumerable<StoreGet> IObservableStore.WaitingGets { get { return WaitingGets; } }

    protected Simulation Environment { get; }

    private readonly PolicyQueue<StorePut<T>> putQueue;
    private readonly PolicyQueue<StoreGet<T>> getQueue;
    private readonly PolicyQueue<Entry> items;
    private readonly List<Event> whenNewQueue = new List<Event>();
    private readonly List<Event> whenAnyQueue = new List<Event>();
    private readonly List<Event> whenFullQueue = new List<Event>();
    private readonly List<Event> whenEmptyQueue = new List<Event>();
    private readonly List<Event> whenChangeQueue = new List<Event>();
    private long lastItemId;

    public ITimeSeriesMonitor Utilization { get; set; }
    public ITimeSeriesMonitor WIP { get; set; }
    public ISampleMonitor LeadTime { get; set; }
    public ITimeSeriesMonitor PutQueueLength { get; set; }
    public ISampleMonitor PutWaitingTime { get; set; }
    public ITimeSeriesMonitor GetQueueLength { get; set; }
    public ISampleMonitor GetWaitingTime { get; set; }

    /// <inheritdoc/>
    public event EventHandler<StateChange> Changed;

    /// <inheritdoc/>
    public IEnumerable<StateChange> CurrentState {
      get {
        return getQueue.InOrderWithRank().Select(x => StateChange.Join(StateList.Waiting, x.Key, priority: x.Value))
          .Concat(putQueue.InOrderWithRank().Select(x => StateChange.Join(StateList.WaitingToPut, x.Key, priority: x.Value)))
          .Concat(items.InOrderWithRank().Select(x => StateChange.Join(StateList.Items, x.Key.Item, x.Key.Id, x.Value)));
      }
    }

    /// <summary>
    /// Raises <see cref="Changed"/>.
    /// </summary>
    protected virtual void OnChanged(StateChange change) {
      Changed?.Invoke(this, change);
    }

    /// <summary>
    /// Creates an empty store.
    /// </summary>
    /// <param name="environment">The simulation that the store belongs to.</param>
    /// <param name="capacity">The maximum number of items.</param>
    /// <param name="itemPolicy">The order in which items are removed.</param>
    /// <param name="getPolicy">The order in which waiting gets are processed.</param>
    /// <param name="putPolicy">The order in which waiting puts are processed.</param>
    /// <param name="random">The random number generator, it is required if any policy is <see cref="QueuePolicy.Random"/>.
    /// Use a separate instance if the policy should not affect the other random numbers of the model.</param>
    public Store(Simulation environment, int capacity = int.MaxValue, QueuePolicy itemPolicy = QueuePolicy.Fifo,
      QueuePolicy getPolicy = QueuePolicy.Fifo, QueuePolicy putPolicy = QueuePolicy.Fifo, IRandom random = null) {
      if (capacity <= 0) throw new ArgumentException("Capacity must be > 0", nameof(capacity));
      Environment = environment;
      Capacity = capacity;
      items = new PolicyQueue<Entry>(itemPolicy, random);
      getQueue = new PolicyQueue<StoreGet<T>>(getPolicy, random);
      putQueue = new PolicyQueue<StorePut<T>>(putPolicy, random);
    }

    /// <summary>
    /// Creates a store that already contains items.
    /// </summary>
    /// <remarks>
    /// The items are added in the given order and have a priority of 1. For different priorities, create an
    /// empty store and call <see cref="Put"/> before the simulation is run.
    /// </remarks>
    /// <param name="environment">The simulation that the store belongs to.</param>
    /// <param name="initialItems">The items that are in the store at the beginning.</param>
    /// <param name="capacity">The maximum number of items.</param>
    /// <param name="itemPolicy">The order in which items are removed.</param>
    /// <param name="getPolicy">The order in which waiting gets are processed.</param>
    /// <param name="putPolicy">The order in which waiting puts are processed.</param>
    /// <param name="random">The random number generator, it is required if any policy is <see cref="QueuePolicy.Random"/>.
    /// Use a separate instance if the policy should not affect the other random numbers of the model.</param>
    public Store(Simulation environment, IEnumerable<T> initialItems, int capacity = int.MaxValue, QueuePolicy itemPolicy = QueuePolicy.Fifo,
      QueuePolicy getPolicy = QueuePolicy.Fifo, QueuePolicy putPolicy = QueuePolicy.Fifo, IRandom random = null)
      : this(environment, capacity, itemPolicy, getPolicy, putPolicy, random) {
      if (initialItems == null) throw new ArgumentNullException(nameof(initialItems));
      foreach (var item in initialItems) {
        if (item == null) throw new ArgumentException("Items of a store cannot be null.", nameof(initialItems));
        if (items.Count == capacity) throw new ArgumentException("There are more initial items than there is capacity.", nameof(initialItems));
        AddItem(item, 1, out _);
      }
    }

    /// <summary>
    /// Puts an item in the store as soon as there is free capacity.
    /// </summary>
    /// <param name="item">The item, it cannot be null.</param>
    /// <param name="itemPriority">The priority with which the item is removed (smaller value = higher priority).
    /// It is ignored unless <see cref="ItemPolicy"/> is <see cref="QueuePolicy.Priority"/>.</param>
    /// <param name="putPriority">The priority with which a waiting put is processed (smaller value = higher priority).
    /// It is ignored unless <see cref="PutPolicy"/> is <see cref="QueuePolicy.Priority"/>.</param>
    public virtual StorePut<T> Put(T item, double itemPriority = 1, double putPriority = 1) {
      EnsureIsNumber(itemPriority, nameof(itemPriority));
      EnsureIsNumber(putPriority, nameof(putPriority));
      var put = new StorePut<T>(Environment, TriggerGet, CancelPut, item, itemPriority);
      var rank = putQueue.Enqueue(put, putPriority);
      OnChanged(StateChange.Join(StateList.WaitingToPut, put, priority: rank));
      TriggerPut();
      return put;
    }

    /// <summary>
    /// Removes an item from the store as soon as there is one.
    /// </summary>
    /// <param name="priority">The priority with which a waiting get is processed (smaller value = higher priority).
    /// It is ignored unless <see cref="GetPolicy"/> is <see cref="QueuePolicy.Priority"/>.</param>
    public virtual StoreGet<T> Get(double priority = 1) {
      return Get(null, priority);
    }

    /// <summary>
    /// Removes the first item that matches the filter, according to <see cref="ItemPolicy"/>, as soon as there is one.
    /// </summary>
    /// <remarks>
    /// The filter may be called many times for the same item. It should only depend on the item and must not
    /// interact with the simulation. The effort increases with the number of items in the store.
    ///
    /// Items that do not match any get remain in the store and use up its capacity.
    /// </remarks>
    /// <param name="filter">The condition that the item has to fulfill, or null to accept any item.</param>
    /// <param name="priority">The priority with which a waiting get is processed (smaller value = higher priority).
    /// It is ignored unless <see cref="GetPolicy"/> is <see cref="QueuePolicy.Priority"/>.</param>
    public virtual StoreGet<T> Get(Func<T, bool> filter, double priority = 1) {
      EnsureIsNumber(priority, nameof(priority));
      var get = new StoreGet<T>(Environment, TriggerPut, CancelGet, filter);
      var rank = getQueue.Enqueue(get, priority);
      OnChanged(StateChange.Join(StateList.Waiting, get, priority: rank));
      TriggerGet();
      return get;
    }

    /// <summary>
    /// Whether there is an item in the store that matches the filter.
    /// </summary>
    public virtual bool IsAvailable(Func<T, bool> filter) {
      return StoredItems.Any(filter);
    }

    private static void EnsureIsNumber(double priority, string name) {
      if (double.IsNaN(priority)) throw new ArgumentException("The priority must be a number.", name);
    }

    public virtual Event WhenNew() {
      var whenNew = new Event(Environment);
      whenNewQueue.Add(whenNew);
      return whenNew;
    }

    public virtual Event WhenAny() {
      var whenAny = new Event(Environment);
      whenAnyQueue.Add(whenAny);
      TriggerWhenAny();
      return whenAny;
    }

    public virtual Event WhenFull() {
      var whenFull = new Event(Environment);
      whenFullQueue.Add(whenFull);
      TriggerWhenFull();
      return whenFull;
    }

    public virtual Event WhenEmpty() {
      var whenEmpty = new Event(Environment);
      whenEmptyQueue.Add(whenEmpty);
      TriggerWhenEmpty();
      return whenEmpty;
    }

    public virtual Event WhenChange() {
      var whenChange = new Event(Environment);
      whenChangeQueue.Add(whenChange);
      return whenChange;
    }

    /// <summary>
    /// Removes a put that is still waiting. The puts behind it may be able to proceed.
    /// </summary>
    private void CancelPut(Event @event) {
      if (@event is StorePut<T> put && !put.IsTriggered && putQueue.TryRemove(put)) {
        OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
        TriggerPut();
      }
    }

    /// <summary>
    /// Removes a get that is still waiting. The gets behind it may be able to proceed.
    /// </summary>
    private void CancelGet(Event @event) {
      if (@event is StoreGet<T> get && !get.IsTriggered && getQueue.TryRemove(get)) {
        OnChanged(StateChange.Leave(StateList.Waiting, get));
        TriggerGet();
      }
    }

    private Entry AddItem(object item, double priority, out double rank) {
      var entry = new Entry(item, ++lastItemId, Environment.NowT);
      rank = items.Enqueue(entry, priority);
      return entry;
    }

    /// <summary>
    /// Processes the waiting puts for which there is free capacity.
    /// </summary>
    protected void TriggerPut(Event @event = null) {
      while (putQueue.Count > 0 && items.Count < Capacity) {
        var put = putQueue.Dequeue();
        PutWaitingTime?.Add(Environment.ToDouble(Environment.NowT - put.TimeT));
        var entry = AddItem(((Event)put).Value, put.ItemPriority, out var rank);
        put.Succeed();
        OnChanged(StateChange.Join(StateList.Items, entry.Item, entry.Id, rank));
        OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
        TriggerAll(whenNewQueue);
        TriggerWhenAny();
        TriggerWhenFull();
        TriggerAll(whenChangeQueue);
      }
      UpdateMonitors();
      PutQueueLength?.UpdateTo(putQueue.Count);
    }

    private void TriggerGet(Event @event = null) {
      // without a filter, it is not necessary to search
      while (getQueue.Count > 0 && items.Count > 0 && getQueue.First.Filter == null)
        DoGet(getQueue.Dequeue(), items.Dequeue());

      if (getQueue.Count > 0 && items.Count > 0) {
        foreach (var get in getQueue.InOrder().ToList()) {
          var entry = get.Filter == null ? items.Dequeue() : items.DequeueFirst(x => get.Filter((T)x.Item));
          if (entry == null) continue;
          getQueue.TryRemove(get);
          DoGet(get, entry);
          if (items.Count == 0) break;
        }
      }
      UpdateMonitors();
      GetQueueLength?.UpdateTo(getQueue.Count);
    }

    /// <summary>
    /// Hands over an item. Both have already been removed from their queue.
    /// </summary>
    private void DoGet(StoreGet<T> get, Entry entry) {
      GetWaitingTime?.Add(Environment.ToDouble(Environment.NowT - get.TimeT));
      LeadTime?.Add(Environment.ToDouble(Environment.NowT - entry.AdmissionTime));
      get.Succeed(entry.Item);
      OnChanged(StateChange.Leave(StateList.Items, entry.Item, entry.Id));
      OnChanged(StateChange.Leave(StateList.Waiting, get));
      TriggerWhenEmpty();
      TriggerAll(whenChangeQueue);
    }

    private void UpdateMonitors() {
      Utilization?.UpdateTo(Count / (double)Capacity);
      WIP?.UpdateTo(Count + putQueue.Count + getQueue.Count);
    }

    private void TriggerWhenAny() {
      if (Count > 0) TriggerAll(whenAnyQueue);
    }

    private void TriggerWhenFull() {
      if (Count == Capacity) TriggerAll(whenFullQueue);
    }

    private void TriggerWhenEmpty() {
      if (Count == 0) TriggerAll(whenEmptyQueue);
    }

    private static void TriggerAll(List<Event> events) {
      foreach (var evt in events)
        evt.Succeed();
      events.Clear();
    }

    /// <summary>
    /// An item in the store. This is a class, so that equal items are distinguished. The item is
    /// not typed, so that items of a value type are boxed only once.
    /// </summary>
    private sealed class Entry {
      public object Item { get; }
      public long Id { get; }
      public SimTime AdmissionTime { get; }

      public Entry(object item, long id, SimTime admissionTime) {
        Item = item;
        Id = id;
        AdmissionTime = admissionTime;
      }
    }
  }
}
