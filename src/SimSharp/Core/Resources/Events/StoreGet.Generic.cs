#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// A <see cref="StoreGet"/> that provides the item with its type.
  /// </summary>
  public class StoreGet<T> : StoreGet {
    /// <summary>
    /// The item that was obtained from the store.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when no item has been obtained, see <see cref="Event.IsTriggered"/>.
    /// </exception>
    public new T Value {
      get {
        if (!IsTriggered || !IsOk) throw new InvalidOperationException("No item has been obtained from the store.");
        return (T)base.Value;
      }
    }

    /// <summary>
    /// The condition that the item has to fulfill, or null if any item is accepted.
    /// </summary>
    public Func<T, bool> Filter { get; }

    internal StoreGet(Simulation environment, Action<Event> callback, Action<Event> disposeCallback, Func<T, bool> filter)
      : base(environment, callback, disposeCallback) {
      Filter = filter;
    }
  }
}
