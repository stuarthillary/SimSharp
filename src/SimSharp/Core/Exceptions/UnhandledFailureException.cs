#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// An exception that is thrown when an event failed and nothing handled the failure.
  /// See <see cref="Simulation.ThrowOnUnhandledFailure"/>.
  /// </summary>
  public class UnhandledFailureException : Exception {
    /// <summary>
    /// The event that failed. Its <see cref="Event.Value"/> may describe the cause.
    /// If that is an exception, it is also the <see cref="Exception.InnerException"/>.
    /// </summary>
    public Event FailedEvent { get; private set; }

    public UnhandledFailureException(Event failedEvent)
      : base("An event failed and the failure was not handled. Cause: " + (failedEvent.Value ?? "none given"), failedEvent.Value as Exception) {
      FailedEvent = failedEvent;
    }
  }
}
