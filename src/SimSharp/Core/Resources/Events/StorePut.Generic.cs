#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// A <see cref="StorePut"/> that provides the item with its type.
  /// </summary>
  public class StorePut<T> : StorePut {
    /// <summary>
    /// The item to put in the store. In contrast to <see cref="Event.Value"/>, it is also available afterwards.
    /// </summary>
    public T Item { get; }

    /// <summary>
    /// The priority of the item, it is only used if the items are ordered by <see cref="QueuePolicy.Priority"/>.
    /// </summary>
    public double ItemPriority { get; }

    internal StorePut(Simulation environment, Action<Event> callback, Action<Event> disposeCallback, T item, double itemPriority)
      : base(environment, callback, disposeCallback, item) {
      Item = item;
      ItemPriority = itemPriority;
    }
  }
}
