#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  public class ContainerGet : Event, IDisposable {
    private readonly Action<Event> disposeCallback;
    public double Amount { get; protected set; }
    public DateTime Time => Environment.ToDateTime(TimeT);
    /// <summary>
    /// The exact time at which the event was created.
    /// </summary>
    public SimTime TimeT { get; private set; }
    public Process Owner { get; set; }

    public ContainerGet(Simulation environment, Action<Event> callback, double amount)
      : this(environment, callback, null, amount) { }
    public ContainerGet(Simulation environment, Action<Event> callback, Action<Event> disposeCallback, double amount)
      : base(environment) {
      if (amount <= 0) throw new ArgumentException("Amount must be > 0.", "amount");
      Amount = amount;
      CallbackList.Add(callback);
      this.disposeCallback = disposeCallback;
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
