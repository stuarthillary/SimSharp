#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;

namespace SimSharp {
  /// <summary>
  /// The base class for all events in SimSharp.
  /// An event can be in one of three states at any time:
  ///  - Alive: The event object exists, but is neither scheduled to
  ///           be executed, nor is it already executed.
  ///  - Triggered: The event has been put in the event queue and is
  ///               going to be executed.
  ///  - Processed: The event has been executed.
  /// 
  /// Usually, the event is alive until its Trigger, Succeed, or Fail
  /// method have been called. Then it becomes triggered. When the
  /// Environment progresses to the event and executes its callbacks
  /// the event becomes processed.
  /// </summary>
  public class Event {
    protected internal Simulation Environment { get; private set; }
    protected List<Action<Event>> CallbackList { get; set; }

    /// <summary>
    /// The value property can be used to return arbitrary data from a
    /// process or an event. It also represents the interrupt cause to
    /// a process.
    /// </summary>
    public object Value { get; protected set; }

    /// <summary>
    /// The IsOk flag indicates if the event succeeded or failed. An event
    /// that failed indicates to a waiting process that the action could
    /// not be performed and that the faulting situation must be handled.
    /// Typically, interrupting a process sets the IsOk flag to false.
    /// </summary>
    public bool IsOk { get; protected set; }
    /// <summary>
    /// An event is alive when it is not triggered and not processed. That
    /// is, when it exists in memory without being scheduled. Typically,
    /// a Process is alive until its last event has been processed and the
    /// process event itself is to be processed.
    /// </summary>
    public bool IsAlive { get { return !IsTriggered && !IsProcessed; } }
    /// <summary>
    /// An event becomes processed when its callbacks have been executed.
    /// Events may only be processed once and an exception will be thrown
    /// if they are to be processed multiple times.
    /// </summary>
    public bool IsProcessed { get; protected set; }
    /// <summary>
    /// An event becomes triggered when it is placed into the event queue.
    /// That is, when its callbacks are going to be executed.
    /// An even that is triggered may later not be failed or retriggered.
    /// </summary>
    public bool IsTriggered { get; protected set; }

    /// <summary>
    /// Whether the failure of this event is considered to be handled.
    /// See <see cref="Simulation.ThrowOnUnhandledFailure"/>.
    /// </summary>
    public bool IsDefused { get; private set; }

    /// <summary>
    /// Events may also be scheduled without being triggered, these have not failed.
    /// </summary>
    internal bool HasFailed { get { return IsTriggered && !IsOk; } }

    public Event(Simulation environment) {
      Environment = environment;
      CallbackList = new List<Action<Event>>();
    }

    /// <summary>
    /// This method schedules the event right now. It takes the IsOk state
    /// and uses the <see cref="Value"/> of the given <paramref name="@event"/>.
    /// Thus if the given event fails, this event will also be triggered as
    /// failing.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the event has already been triggered.
    /// </exception>
    /// <remarks>
    /// The signature of this method allows it to be used as a callback.
    /// </remarks>
    /// <param name="event">The event that triggers this event.</param>
    /// <param name="priority">The priority to rank events at the same time (smaller value = higher priority).</param>
    public virtual void Trigger(Event @event, int priority = 0) {
      if (IsTriggered)
        throw new InvalidOperationException("Event has already been triggered.");
      if (!@event.IsOk) @event.Defuse(); // the failure is passed on to this event
      IsOk = @event.IsOk;
      Value = @event.Value;
      IsTriggered = true;
      Environment.Schedule(this, priority);
    }

    /// <summary>
    /// This method schedules the event right now. It sets IsOk state to true
    /// and optionally uses also the value. If urgent is given, the event may
    /// be scheduled as urgent. Urgent events are placed in a separate event
    /// queue. The callbacks of urgent events are executed before normal events.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the event has already been triggered.
    /// </exception>
    /// <param name="value">The value that the event should use.</param>
    /// <param name="priority">The priority to rank events at the same time (smaller value = higher priority).</param>
    public virtual void Succeed(object value = null, int priority = 0) {
      if (IsTriggered)
        throw new InvalidOperationException("Event has already been triggered.");
      IsOk = true;
      Value = value;
      IsTriggered = true;
      Environment.Schedule(this, priority);
    }

    /// <summary>
    /// This method schedules the event right now. It sets IsOk state to false
    /// and optionally uses also the value. If urgent is given, the event may
    /// be scheduled as urgent. Urgent events are placed in a separate event
    /// queue. The callbacks of urgent events are executed before normal events.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the event has already been triggered.
    /// </exception>
    /// <param name="value">The value that the event should use.</param>
    /// <param name="priority">The priority to rank events at the same time (smaller value = higher priority).</param>
    public virtual void Fail(object value = null, int priority = 0) {
      if (IsTriggered)
        throw new InvalidOperationException("Event has already been triggered.");
      IsOk = false;
      Value = value;
      IsTriggered = true;
      Environment.Schedule(this, priority);
    }

    /// <summary>
    /// Marks the failure of this event as handled. This is only necessary for callbacks
    /// that handle a failure. Processes and conditions that wait for the event do this
    /// automatically.
    /// See <see cref="Simulation.ThrowOnUnhandledFailure"/>.
    /// </summary>
    public void Defuse() {
      IsDefused = true;
    }

    /// <summary>
    /// This method adds a callback to the list of callbacks. Callbacks will be
    /// executed in the order they have been added.
    /// </summary>
    /// <param name="callback">The callback to execute when the event is being
    /// processed.</param>
    public virtual void AddCallback(Action<Event> callback) {
      if (IsProcessed) throw new InvalidOperationException("Event is already processed.");
      CallbackList.Add(callback);
    }

    /// <summary>
    /// This method adds a range of callbacks to the list of callbacks. Callbacks
    /// will be executed in the order they have been added.
    /// </summary>
    /// <param name="callbacks">The callbacks to execute when the event is being
    /// processed.</param>
    public virtual void AddCallbacks(IEnumerable<Action<Event>> callbacks) {
      if (IsProcessed) throw new InvalidOperationException("Event is already processed.");
      CallbackList.AddRange(callbacks);
    }

    /// <summary>
    /// This method removes a callback to the list of callbacks.
    /// </summary>
    /// <remarks>
    /// It is not checked if the callback has actually been added before and
    /// no exception will be thrown if it had not been present.
    /// </remarks>
    /// <param name="callback">The callback to remove.</param>
    public virtual void RemoveCallback(Action<Event> callback) {
      if (IsProcessed) throw new InvalidOperationException("Event is already processed.");
      CallbackList.Remove(callback);
    }

    private bool throwsLateFailure;
    /// <summary>
    /// Removes the callback of a condition that does not wait for this event anymore.
    /// If the event fails later, it still causes the simulation to crash. For this, a
    /// single callback is shared among all conditions that this event was part of.
    /// </summary>
    internal void LeaveCondition(Action<Event> check) {
      RemoveCallback(check);
      if (throwsLateFailure) return;
      throwsLateFailure = true;
      CallbackList.Add(ThrowLateFailure);
    }

    /// <summary>
    /// Whether there are callbacks other than those that conditions use internally.
    /// </summary>
    internal bool HasCallbacksExcept(int internalCallbacks) {
      return CallbackList.Count > internalCallbacks + (throwsLateFailure ? 1 : 0);
    }

    internal static void ThrowLateFailure(Event @event) {
      if (!@event.IsOk) throw new InvalidOperationException(
@"Errors that happen after the condition has been triggered will not be
handled by the condition and cause the simulation to crash.");
    }

    /// <summary>
    /// This method processes the event, that is, it calls all the callbacks.
    /// When it finishes it will be marked IsProcessed and cannot be processed
    /// again.
    /// </summary>
    /// <remarks>
    /// If a callback stops the simulation (<see cref="StopSimulationException"/>),
    /// the callbacks after it have not been called yet. In this case, the event is
    /// not marked IsProcessed, but scheduled again so that the remaining callbacks
    /// are the first to be called when the simulation continues.
    /// </remarks>
    /// <exception cref="InvalidOperationException">When the event has already
    /// been processed.</exception>
    /// <exception cref="UnhandledFailureException">When the event failed, the failure was not
    /// handled, and <see cref="Simulation.ThrowOnUnhandledFailure"/> is true.</exception>
    public virtual void Process() {
      if (IsProcessed) throw new InvalidOperationException("Event has already been processed.");
      IsProcessed = true;
      var i = 0;
      try {
        for (; i < CallbackList.Count; i++)
          CallbackList[i](this);
      } catch (StopSimulationException) when (i < CallbackList.Count - 1) {
        CallbackList.RemoveRange(0, i + 1);
        IsProcessed = false;
        Environment.Schedule(this, int.MinValue);
        throw;
      }
      CallbackList = null;
      if (HasFailed && !IsDefused && Environment.ThrowOnUnhandledFailure)
        throw new UnhandledFailureException(this);
    }

    public static Condition operator &(Event event1, Event event2) {
      return new AllOf(event1.Environment, event1, event2);
    }
    public static Condition operator |(Event event1, Event event2) {
      return new AnyOf(event1.Environment, event1, event2);
    }
  }
}
