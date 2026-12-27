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
  /// A container holds a variable amount of a single continuous entity, e.g. water, coal, grain, etc.
  /// 
  /// Put and Get are in FIFO order only when they can be satisfied.
  /// Any put or get that can be satisfied takes precedence.
  /// Put events that attempt to add more to the Container than there is capacity for and
  /// Get events that remove more than there is are backlogged.
  /// </summary>
  public class Container : IObservableState {

    public double Capacity { get; protected set; }

    public double Level { get; protected set; }

    /// <summary>
    /// The puts that are waiting for free capacity, in the order in which they were made.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    public IEnumerable<ContainerPut> WaitingPuts { get { return PutQueue.Select(x => x); } }

    /// <summary>
    /// The gets that are waiting for a sufficient level, in the order in which they were made.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    public IEnumerable<ContainerGet> WaitingGets { get { return GetQueue.Select(x => x); } }

    protected Simulation Environment { get; private set; }

    protected Queue<ContainerPut> PutQueue { get; private set; }
    protected Queue<ContainerGet> GetQueue { get; private set; }
    protected SimplePriorityQueue<Event, double> WhenAtLeastQueue { get; private set; }
    protected SimplePriorityQueue<Event, double> WhenAtMostQueue { get; private set; }
    protected List<Event> WhenChangeQueue { get; private set; }

    public ITimeSeriesMonitor Fillrate { get; set; }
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
          .Concat(PutQueue.Select(x => StateChange.Join(StateList.WaitingToPut, x)));
      }
    }

    /// <summary>
    /// Raised immediately after <see cref="Level"/> has changed. The same restrictions as for <see cref="Changed"/> apply.
    /// </summary>
    public event EventHandler LevelChanged;

    /// <summary>
    /// Raises <see cref="LevelChanged"/>. Derived classes have to call this if they change the level on their own.
    /// </summary>
    protected virtual void OnLevelChanged() {
      LevelChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Raises <see cref="Changed"/>. Derived classes have to call this if they change the lists on their own.
    /// </summary>
    protected virtual void OnChanged(StateChange change) {
      Changed?.Invoke(this, change);
    }

    public Container(Simulation environment, double capacity = double.MaxValue, double initial = 0) {
      if (capacity <= 0) throw new ArgumentException("Capacity must be > 0", "capacity");
      if (initial < 0) throw new ArgumentException("Initial must be >= 0", "initial");
      if (initial > capacity) throw new ArgumentException("Initial must be <= capacity", "initial");
      Environment = environment;
      Capacity = capacity;
      Level = initial;
      PutQueue = new Queue<ContainerPut>();
      GetQueue = new Queue<ContainerGet>();
      WhenAtLeastQueue = new SimplePriorityQueue<Event, double>();
      WhenAtMostQueue = new SimplePriorityQueue<Event, double>(new ReverseComparer<double>());
      WhenChangeQueue = new List<Event>();
    }

    public virtual ContainerPut Put(double amount) {
      if (amount < 0) throw new ArgumentException("Cannot put negative amount", "amount");
      if (amount > Capacity) throw new ArgumentException("Cannot put more than capacity", "amount");
      var put = new ContainerPut(Environment, TriggerGet, CancelPut, amount);
      PutQueue.Enqueue(put);
      OnChanged(StateChange.Join(StateList.WaitingToPut, put));
      TriggerPut();
      return put;
    }

    public virtual ContainerGet Get(double amount) {
      if (amount < 0) throw new ArgumentException("Cannot get negative amount", "amount");
      if (amount > Capacity) throw new ArgumentException("Cannot get more than capacity", "amount");
      var get = new ContainerGet(Environment, TriggerPut, CancelGet, amount);
      GetQueue.Enqueue(get);
      OnChanged(StateChange.Join(StateList.Waiting, get));
      TriggerGet();
      return get;
    }

    public virtual Event WhenAtLeast(double level) {
      var whenAtLeast = new Event(Environment);
      WhenAtLeastQueue.Enqueue(whenAtLeast, level);
      TriggerWhenAtLeast();
      return whenAtLeast;
    }

    public virtual Event WhenFull() {
      return WhenAtLeast(Capacity);
    }

    public virtual Event WhenAtMost(double level) {
      var whenAtMost = new Event(Environment);
      WhenAtMostQueue.Enqueue(whenAtMost, level);
      TriggerWhenAtMost();
      return whenAtMost;
    }

    public virtual Event WhenEmpty() {
      return WhenAtMost(0);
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
      if (@event is ContainerPut put && !put.IsTriggered && PutQueue.TryRemove(put)) {
        OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
        TriggerPut();
      }
    }

    /// <summary>
    /// Removes a get that is still waiting. The gets behind it may be able to proceed.
    /// </summary>
    protected virtual void CancelGet(Event @event) {
      if (@event is ContainerGet get && !get.IsTriggered && GetQueue.TryRemove(get)) {
        OnChanged(StateChange.Leave(StateList.Waiting, get));
        TriggerGet();
      }
    }

    protected virtual void DoPut(ContainerPut put) {
      if (Capacity - Level >= put.Amount) {
        PutWaitingTime?.Add(Environment.ToDouble(Environment.NowT - put.TimeT));
        Level += put.Amount;
        put.Succeed();
        OnLevelChanged();
      }
    }

    protected virtual void DoGet(ContainerGet get) {
      if (Level >= get.Amount) {
        GetWaitingTime?.Add(Environment.ToDouble(Environment.NowT - get.TimeT));
        Level -= get.Amount;
        get.Succeed();
        OnLevelChanged();
      }
    }

    protected virtual void TriggerPut(Event @event = null) {
      while (PutQueue.Count > 0) {
        var put = PutQueue.Peek();
        DoPut(put);
        if (put.IsTriggered) {
          PutQueue.Dequeue();
          OnChanged(StateChange.Leave(StateList.WaitingToPut, put));
          TriggerWhenAtLeast();
          TriggerWhenChange();
        } else break;
      }
      Fillrate?.UpdateTo(Level / Capacity);
      PutQueueLength?.UpdateTo(PutQueue.Count);
    }

    protected virtual void TriggerGet(Event @event = null) {
      while (GetQueue.Count > 0) {
        var get = GetQueue.Peek();
        DoGet(get);
        if (get.IsTriggered) {
          GetQueue.Dequeue();
          OnChanged(StateChange.Leave(StateList.Waiting, get));
          TriggerWhenAtMost();
          TriggerWhenChange();
        } else break;
      }
      Fillrate?.UpdateTo(Level / Capacity);
      GetQueueLength?.UpdateTo(GetQueue.Count);
    }

    protected virtual void TriggerWhenAtLeast() {
      while (WhenAtLeastQueue.Count > 0 && Level >= WhenAtLeastQueue.Peek) {
        var whenAtLeast = WhenAtLeastQueue.Dequeue();
        whenAtLeast.Succeed();
      }
    }

    protected virtual void TriggerWhenAtMost() {
      while (WhenAtMostQueue.Count > 0 && Level <= WhenAtMostQueue.Peek) {
        var whenAtMost = WhenAtMostQueue.Dequeue();
        whenAtMost.Succeed();
      }
    }

    protected virtual void TriggerWhenChange() {
      if (WhenChangeQueue.Count == 0) return;
      foreach (var evt in WhenChangeQueue)
        evt.Succeed();
      WhenChangeQueue.Clear();
    }
  }
}
