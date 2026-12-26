#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  public class Request : Event, IDisposable {
    private readonly Action<Event> disposeCallback;
    public DateTime Time { get; private set; }
    public Process Owner { get; set; }

    /// <summary>
    /// The resource that the request was made to, or null if it is not known,
    /// e.g., because a derived resource creates its own requests.
    /// </summary>
    internal object Resource { get; set; }
    /// <summary>
    /// Whether the request has been released, or canceled while it was waiting.
    /// </summary>
    internal bool IsReleased { get; set; }

    internal void EnsureRequestedFrom(object resource) {
      if (Resource != null && Resource != resource)
        throw new InvalidOperationException("The request was made to a different resource and cannot be released here.");
    }

    public Request(Simulation environment, Action<Event> callback, Action<Event> disposeCallback)
      : base(environment) {
      CallbackList.Add(callback);
      this.disposeCallback = disposeCallback;
      Time = environment.Now;
      Owner = environment.ActiveProcess;
    }

    public virtual void Dispose() {
      if (disposeCallback != null) disposeCallback(this);
    }
  }
}
