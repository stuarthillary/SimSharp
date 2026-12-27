#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Collections.Generic;

namespace SimSharp {
  /// <summary>
  /// The state of a resource that is used by requests, e.g., for visualizing it.
  /// </summary>
  public interface IObservableResource : IObservableState {
    int Capacity { get; }

    int InUse { get; }

    /// <summary>
    /// The requests that are waiting, in the order in which they are considered.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    IEnumerable<Request> WaitingRequests { get; }

    /// <summary>
    /// The requests that currently use the resource, in no particular order.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    IEnumerable<Request> ActiveRequests { get; }
  }
}
