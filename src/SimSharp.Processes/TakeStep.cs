#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp.Processes {
  /// <summary>
  /// Takes items from a store, e.g., to assemble the entity.
  /// </summary>
  /// <remarks>
  /// If the entity leaves or fails before it has obtained all items, it puts them back into the store.
  /// These are treated like new items, i.e., they are the last ones in a FIFO store.
  /// </remarks>
  public sealed class TakeStep<T, TItem> : Step<T> {
    private readonly Store<TItem> store;
    private readonly int count;
    private readonly Action<T, IReadOnlyList<TItem>> use;
    private readonly Func<T, TItem, bool> filter;
    private readonly Func<TItem, double> itemPriority;

    /// <param name="store">The store that contains the items.</param>
    /// <param name="count">The number of items.</param>
    /// <param name="use">Is called when all items were obtained.</param>
    /// <param name="filter">Whether an entity can use a certain item, defaults to all.</param>
    /// <param name="itemPriority">The priority with which items are returned, if the store uses <see cref="QueuePolicy.Priority"/>.</param>
    public TakeStep(Store<TItem> store, int count, Action<T, IReadOnlyList<TItem>> use, Func<T, TItem, bool> filter = null, Func<TItem, double> itemPriority = null) {
      if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "The number of items must be > 0.");
      this.store = store ?? throw new ArgumentNullException(nameof(store));
      this.count = count;
      this.use = use ?? throw new ArgumentNullException(nameof(use));
      this.filter = filter;
      this.itemPriority = itemPriority;
    }

    protected override IEnumerable<Event> Run(T entity, FlowContext context) {
      // All items are requested at once, so that entities do not take them from each other
      var gets = new StoreGet<TItem>[count];
      for (var i = 0; i < count; i++)
        gets[i] = filter == null ? store.Get() : store.Get(x => filter(entity, x));
      var isCompleted = false;
      try {
        foreach (var get in gets) {
          foreach (var @event in context.WaitFor(get)) yield return @event;
          if (context.IsInterrupted) yield break;
        }
        isCompleted = true;
      } finally {
        if (!isCompleted) Return(gets);
      }
      use(entity, gets.Select(x => x.Value).ToList());
    }

    private void Return(StoreGet<TItem>[] gets) {
      // Otherwise, the returned items would be obtained by the remaining gets
      foreach (var get in gets) get.Dispose();
      foreach (var get in gets.Where(x => x.IsTriggered))
        store.Put(get.Value, itemPriority?.Invoke(get.Value) ?? 1);
    }
  }
}
