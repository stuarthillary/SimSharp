#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Collections.Specialized;

namespace SimSharp {
  /// <summary>
  /// Conditions are events that execute when any or all of its sub-events are executed.
  /// </summary>
  /// <remarks>
  /// Once a condition has been processed, it is removed from those of its sub-events that
  /// have not been processed. If a sub-event is a condition itself and nothing else is waiting
  /// for it, it is suspended. It continues, and considers all events that were processed in the
  /// meantime, when something is waiting for it again. Until then, it will not be triggered.
  /// </remarks>
  public abstract class Condition : Event {

    public new OrderedDictionary Value {
      get { return (OrderedDictionary)base.Value; }
      set { base.Value = value; }
    }

    protected List<Event> Events { get; private set; }

    protected List<Event> FiredEvents { get; private set; }

    protected Condition(Simulation environment, params Event[] events)
      : this(environment, (IEnumerable<Event>)events) { }
    protected Condition(Simulation environment, IEnumerable<Event> events)
      : base(environment) {
      CallbackList.Add(CollectValues);
      Events = new List<Event>(events);
      FiredEvents = new List<Event>();

      foreach (var @event in Events) {
        if (Environment != @event.Environment)
          throw new ArgumentException("It is not allowed to mix events from different environments");
        if (@event.IsProcessed) Check(@event);
        else @event.AddCallback(Check);
      }

      if (IsAlive && Evaluate())
        Succeed();
    }

    protected void Check(Event @event) {
      if (IsTriggered || IsProcessed) {
        if (IsPassedOn(@event)) @event.Defuse();
        else ThrowLateFailure(@event);
        return;
      }
      FiredEvents.Add(@event);

      if (!@event.IsOk) {
        @event.Defuse(); // the failure is passed on to this condition
        Fail(@event.Value);
      } else if (Evaluate()) {
        Succeed();
      }
    }

    /// <summary>
    /// Whether this condition has already failed for the same reason. This happens when an event
    /// is contained more than once, e.g., in (a | b) &amp; a.
    /// </summary>
    private bool IsPassedOn(Event @event) {
      if (@event.IsOk) return false;
      var cause = GetCause(@event);
      return FiredEvents.Exists(x => !x.IsOk && GetCause(x) == cause);
    }

    private bool Contains(Event @event) {
      return Events.Exists(x => x == @event || x is Condition condition && condition.Contains(@event));
    }

    private static Event GetCause(Event failed) {
      while (failed is Condition condition) {
        var cause = condition.FiredEvents.Find(x => !x.IsOk);
        if (cause == null) break; // the condition itself was failed
        failed = cause;
      }
      return failed;
    }

    public override void Process() {
      try {
        base.Process();
      } finally {
        // the condition is processed again if the simulation was stopped in between its callbacks
        if (IsProcessed) Detach();
      }
    }

    private bool suspended;

    private void Detach() {
      var cause = HasFailed ? GetCause(this) : null;
      foreach (var @event in Events) {
        if (@event.IsProcessed) continue;
        // the same failure is still on its way through this sub-event, see Check
        if (cause != null && @event is Condition failing && failing.Contains(cause)) continue;
        @event.LeaveCondition(Check);
        // CollectValues is always among the callbacks of a condition
        if (@event is Condition condition && condition.IsAlive && !condition.suspended && !condition.HasCallbacksExcept(1)) {
          condition.suspended = true;
          condition.Detach();
        }
      }
    }

    private void Resume() {
      if (!suspended) return;
      suspended = false;
      var fired = new HashSet<Event>(FiredEvents);
      foreach (var @event in Events) {
        if (fired.Contains(@event)) continue;
        if (@event.IsProcessed) Check(@event);
        else @event.AddCallback(Check);
      }
    }

    public override void AddCallback(Action<Event> callback) {
      base.AddCallback(callback);
      Resume();
    }

    public override void AddCallbacks(IEnumerable<Action<Event>> callbacks) {
      base.AddCallbacks(callbacks);
      Resume();
    }

    protected virtual IEnumerable<KeyValuePair<object, object>> GetValues() {
      var values = new List<KeyValuePair<object, object>>();
      foreach (var e in Events) {
        var condition = e as Condition;
        if (condition != null) {
          values.AddRange(condition.GetValues());
        } else if (e.IsProcessed) {
          values.Add(new KeyValuePair<object, object>(e, e.Value));
        }
      }
      return values;
    }

    protected virtual void CollectValues(Event @event) {
      if (@event.IsOk) {
        var value = new OrderedDictionary();
        foreach (var v in GetValues()) {
          // an event may be part of several sub-events, its value is the same each time
          if (!value.Contains(v.Key)) value.Add(v.Key, v.Value);
        }
        Value = value;
      }
    }

    protected abstract bool Evaluate();
  }
}
