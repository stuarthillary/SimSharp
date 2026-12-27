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
  /// The lists of a resource, container or store that can be observed.
  /// </summary>
  public enum StateList {
    /// <summary>The requests that use a resource.</summary>
    Active,
    /// <summary>The requests that wait for a resource, or the gets that wait for a container or store.</summary>
    Waiting,
    /// <summary>The puts that wait for a container or store.</summary>
    WaitingToPut,
    /// <summary>The items in a store, or the resources of a pool that are not in use.</summary>
    Items
  }

  /// <summary>
  /// Describes that something joined or left one of the lists.
  /// </summary>
  public readonly struct StateChange {
    public StateList List { get; }
    /// <summary>
    /// True if it joined the list, false if it left.
    /// </summary>
    public bool IsJoin { get; }
    /// <summary>
    /// The event that waits or is active, e.g., a <see cref="Request"/>. For <see cref="StateList.Items"/> this
    /// is the item itself.
    /// </summary>
    public object Item { get; }
    /// <summary>
    /// Distinguishes items that are in a store several times. It is the same when the item joins and leaves.
    /// </summary>
    public long Id { get; }
    /// <summary>
    /// The rank in the list, smaller values come first. Otherwise, the order is that of joining, except that
    /// a <see cref="PreemptiveRequest"/> also takes its time and whether it preempts into account.
    /// It is only defined when joining.
    /// </summary>
    public double Priority { get; }

    private StateChange(StateList list, bool isJoin, object item, long id, double priority) {
      List = list;
      IsJoin = isJoin;
      Item = item;
      Id = id;
      Priority = priority;
    }

    public static StateChange Join(StateList list, object item, long id = 0, double priority = 0) {
      return new StateChange(list, true, item, id, priority);
    }

    public static StateChange Leave(StateList list, object item, long id = 0) {
      return new StateChange(list, false, item, id, 0);
    }
  }

  /// <summary>
  /// An object with lists that can be observed, e.g., for recording or visualizing it.
  /// </summary>
  public interface IObservableState {
    /// <summary>
    /// Raised immediately after something joined or left one of the lists.
    /// </summary>
    /// <remarks>
    /// In contrast to <c>WhenChange</c>, this does not schedule any event and also covers the
    /// queues. Handlers are called while the simulation is processing an event. They should only
    /// observe and must not interact with the simulation. Something may join and leave at the same
    /// simulation time, e.g., a request that does not have to wait.
    /// </remarks>
    event EventHandler<StateChange> Changed;

    /// <summary>
    /// The current contents of all lists, described as if everything had just joined in this order.
    /// </summary>
    /// <remarks>It must not be enumerated while the simulation continues.</remarks>
    IEnumerable<StateChange> CurrentState { get; }
  }
}
