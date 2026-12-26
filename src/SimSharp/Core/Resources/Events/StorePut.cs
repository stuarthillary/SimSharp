#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  public class StorePut : Event, IDisposable {
    private readonly Action<Event> disposeCallback;
    public DateTime Time => Environment.ToDateTime(TimeT);
    /// <summary>
    /// The exact time at which the event was created.
    /// </summary>
    public SimTime TimeT { get; private set; }
    public Process Owner { get; set; }

    public StorePut(Simulation environment, Action<Event> callback, object value)
      : this(environment, callback, null, value) { }
    public StorePut(Simulation environment, Action<Event> callback, Action<Event> disposeCallback, object value)
      : base(environment) {
      if (value == null) throw new ArgumentNullException("value", "Value to put in a Store cannot be null.");
      CallbackList.Add(callback);
      this.disposeCallback = disposeCallback;
      Value = value;
      TimeT = environment.NowT;
      Owner = environment.ActiveProcess;
    }

    /// <summary>
    /// Cancels the event if it is still waiting. It will then never be triggered.
    /// If it has already been triggered, this has no effect.
    /// </summary>
    /// <remarks>
    /// The event may be triggered at the same time at which a process stops waiting for it.
    /// Check <see cref="Event.IsTriggered"/> to see if it was successful, <see cref="Event.IsProcessed"/>
    /// may still be false in this case.
    /// </remarks>
    public virtual void Dispose() {
      disposeCallback?.Invoke(this);
    }
  }
}
