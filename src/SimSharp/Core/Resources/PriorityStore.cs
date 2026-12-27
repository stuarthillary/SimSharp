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
  /// A PriorityStore is similar to a <see cref="Store"/>.
  /// However, items are removed from the store in order of their priority.
  /// 
  /// PriorityStore holds a variable number of individual items.
  /// Put and Get are both processed in strict FIFO order.
  /// </summary>
  public class PriorityStore : IObservableStore {

    public int Capacity { get; protected set; }

    public int Count { get { return Items.Count; } }

    /// <inheritdoc/>
    public IEnumerable<object> StoredItems { get { return Items.InOrder().Select(x => x.Item); } }

    /// <inheritdoc/>
    public IEnumerable<StorePut> WaitingPuts { get { return PutQueue.Select(x => x); } }

    /// <inheritdoc/>
    public IEnumerable<StoreGet> WaitingGets { get { return GetQueue.Select(x => x); } }

    protected Simulation Environment { get; private set; }

    protected Queue<StorePut> PutQueue { get; private set; }
    protected Queue<StoreGet> GetQueue { get; private set; }
    protected SimplePriorityQueue<StoreItem, double> Items { get; private set; }
    protected List<Event> WhenNewQueue { get; private set; }
    protected List<Event> WhenAnyQueue { get; private set; }
    protected List<Event> WhenFullQueue { get; private set; }
    protected List<Event> WhenEmptyQueue { get; private set; }
    protected List<Event> WhenChangeQueue { get; private set; }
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
        return GetQueue.Select(x => StateChange.Join(StateList.Waiting, x))
          .Concat(PutQueue.Select(x => StateChange.Join(StateList.WaitingToPut, x)))
          .Concat(Items.InOrderWithPriority().Select(x => StateChange.Join(StateList.Items, x.Key.Item, x.Key.Id, x.Value)));
      }
    }

    /// <summary>
    /// Raises <see cref="Changed"/>. Derived classes have to call this if they change the lists on their own.
    /// </summary>
    protected virtual void OnChanged(StateChange change) {
      Changed?.Invoke(this, change);
    }

    public PriorityStore(Simulation environment, int capacity = int.MaxValue) {
      if (capacity <= 0) throw new ArgumentException("Capacity must be > 0", "capacity");
      Environment = environment;
      Capacity = capacity;
      PutQueue = new Queue<StorePut>();
      GetQueue = new Queue<StoreGet>();
      Items = new SimplePriorityQueue<StoreItem, double>();
      WhenNewQueue = new List<Event>();
      WhenAnyQueue = new List<Event>();
      WhenFullQueue = new List<Event>();
      WhenEmptyQueue = new List<Event>();
      WhenChangeQueue = new List<Event>();
    }
    public PriorityStore(Simulation environment, IEnumerable<object> items, IEnumerable<double> priorities, int capacity = int.MaxValue) {
      if (capacity <= 0) throw new ArgumentException("Capacity must be > 0", "capacity");
      Environment = environment;
      Capacity = capacity;
      PutQueue = new Queue<StorePut>();
      GetQueue = new Queue<StoreGet>();
      Items = new SimplePriorityQueue<StoreItem, double>();
      var itemsList = items.ToList();
      foreach (var zip in itemsList.Zip(priorities, (a, b) => new { Item = a, Prio = b }))
        Items.Enqueue(new StoreItem() { AdmissionTime = environment.NowT, Id = ++lastItemId, Item = zip.Item }, zip.Prio);
      if (Items.Count != itemsList.Count) throw new ArgumentException("Fewer priorities than items are given.", "priorities");

      WhenNewQueue = new List<Event>();
      WhenAnyQueue = new List<Event>();
      WhenFullQueue = new List<Event>();
      WhenEmptyQueue = new List<Event>();
      WhenChangeQueue = new List<Event>();
      if (capacity < Items.Count) throw new ArgumentException("There are more initial items than there is capacity.", "items");
    }

    public virtual StorePut Put(object item, double priority = 1) {
      var put = new StorePut(Environment, TriggerGet, CancelPut, new PriorityItem(priority, item));
      PutQueue.Enqueue(put);
      OnChanged(StateChange.Join(StateList.WaitingToPut, put));
      TriggerPut();
      return put;
    }

    public virtual StoreGet Get() {
      var get = new StoreGet(Environment, TriggerPut, CancelGet);
      GetQueue.Enqueue(get);
      OnChanged(StateChange.Join(StateList.Waiting, get));
      TriggerGet();
      return get;
    }

    public virtual Event WhenNew() {
      var whenNew = new Event(Environment);
      WhenNewQueue.Add(whenNew);
      return whenNew;
    }

    public virtual Event WhenAny() {
      var whenAny = new Event(Environment);
      WhenAnyQueue.Add(whenAny);
      TriggerWhenAny();
      return whenAny;
    }

    public virtual Event WhenFull() {
      var whenFull = new Event(Environment);
      WhenFullQueue.Add(whenFull);
      TriggerWhenFull();
      return whenFull;
    }

    public virtual Event WhenEmpty() {
      var whenEmpty = new Event(Environment);
      WhenEmptyQueue.Add(whenEmpty);
      TriggerWhenEmpty();
      return whenEmpty;
    }

    public virtual Event WhenChange() {
      var whenChange = new Event(Environment);
      WhenChangeQueue.Add(whenChange);
      return whenChange;
    }

    /// <summary>
    /// Removes a put that is still waiting. The puts behind it may be able to proceed.
    /// </summary>
    protected virtual void CancelPut(Event @event) {
      if (@event is StorePut put && !put.IsTriggered && PutQueue.TryRemove(put)) {
        OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
        TriggerPut();
      }
    }

    /// <summary>
    /// Removes a get that is still waiting. The gets behind it may be able to proceed.
    /// </summary>
    protected virtual void CancelGet(Event @event) {
      if (@event is StoreGet get && !get.IsTriggered && GetQueue.TryRemove(get)) {
        OnChanged(StateChange.Leave(StateList.Waiting, get));
        TriggerGet();
      }
    }

    protected virtual void DoPut(StorePut put) {
      if (Items.Count < Capacity) {
        var pi = (PriorityItem)put.Value;
        PutWaitingTime?.Add(Environment.ToDouble(Environment.NowT - put.TimeT));
        var item = new StoreItem() { AdmissionTime = Environment.NowT, Id = ++lastItemId, Item = pi.Item };
        Items.Enqueue(item, pi.Priority);
        put.Succeed();
        OnChanged(StateChange.Join(StateList.Items, item.Item, item.Id, pi.Priority));
      }
    }

    protected virtual void DoGet(StoreGet get) {
      if (Items.Count > 0) {
        var item = Items.Dequeue();
        GetWaitingTime?.Add(Environment.ToDouble(Environment.NowT - get.TimeT));
        LeadTime?.Add(Environment.ToDouble(Environment.NowT - item.AdmissionTime));
        get.Succeed(item.Item);
        OnChanged(StateChange.Leave(StateList.Items, item.Item, item.Id));
      }
    }

    protected virtual void TriggerPut(Event @event = null) {
      while (PutQueue.Count > 0) {
        var put = PutQueue.Peek();
        DoPut(put);
        if (put.IsTriggered) {
          PutQueue.Dequeue();
          OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
          TriggerWhenNew();
          TriggerWhenAny();
          TriggerWhenFull();
          TriggerWhenChange();
        } else break;
      }
      Utilization?.UpdateTo(Count / (double)Capacity);
      WIP?.UpdateTo(Count + PutQueue.Count + GetQueue.Count);
      PutQueueLength?.UpdateTo(PutQueue.Count);
    }

    protected virtual void TriggerGet(Event @event = null) {
      while (GetQueue.Count > 0) {
        var get = GetQueue.Peek();
        DoGet(get);
        if (get.IsTriggered) {
          GetQueue.Dequeue();
          OnChanged(StateChange.Leave(StateList.Waiting, get));
          TriggerWhenEmpty();
          TriggerWhenChange();
        } else break;
      }
      Utilization?.UpdateTo(Count / (double)Capacity);
      WIP?.UpdateTo(Count + PutQueue.Count + GetQueue.Count);
      GetQueueLength?.UpdateTo(GetQueue.Count);
    }

    protected virtual void TriggerWhenNew() {
      if (WhenNewQueue.Count == 0) return;
      foreach (var evt in WhenNewQueue)
        evt.Succeed();
      WhenNewQueue.Clear();
    }

    protected virtual void TriggerWhenAny() {
      if (Items.Count > 0) {
        if (WhenAnyQueue.Count == 0) return;
        foreach (var evt in WhenAnyQueue)
          evt.Succeed();
        WhenAnyQueue.Clear();
      }
    }

    protected virtual void TriggerWhenFull() {
      if (Count == Capacity) {
        if (WhenFullQueue.Count == 0) return;
        foreach (var evt in WhenFullQueue)
          evt.Succeed();
        WhenFullQueue.Clear();
      }
    }

    protected virtual void TriggerWhenEmpty() {
      if (Count == 0) {
        if (WhenEmptyQueue.Count == 0) return;
        foreach (var evt in WhenEmptyQueue)
          evt.Succeed();
        WhenEmptyQueue.Clear();
      }
    }

    protected virtual void TriggerWhenChange() {
      if (WhenChangeQueue.Count == 0) return;
      foreach (var evt in WhenChangeQueue)
        evt.Succeed();
      WhenChangeQueue.Clear();
    }

    protected struct PriorityItem {
      public double Priority { get; }
      public object Item { get; }

      public PriorityItem(double priority, object item) {
        Priority = priority;
        Item = item;
      }
    }
  }
}
