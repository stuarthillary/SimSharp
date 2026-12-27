#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Collections.Generic;

namespace SimSharp {
  /// <summary>
  /// The state of a store that holds individual items, e.g., for visualizing it.
  /// </summary>
  public interface IObservableStore : IObservableState {
    int Capacity { get; }

    int Count { get; }

    /// <summary>
    /// The items in the store, in the order in which they are considered for removal.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    IEnumerable<object> StoredItems { get; }

    /// <summary>
    /// The puts that are waiting for free capacity, in the order in which they are considered.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    IEnumerable<StorePut> WaitingPuts { get; }

    /// <summary>
    /// The gets that are waiting for an item, in the order in which they are considered.
    /// </summary>
    /// <remarks>This is a read-only view of the current state, it must not be enumerated while the simulation continues.</remarks>
    IEnumerable<StoreGet> WaitingGets { get; }
  }
}
