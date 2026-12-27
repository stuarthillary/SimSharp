#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp {
  /// <summary>
  /// A queue that is ordered by a <see cref="QueuePolicy"/>. For this, every policy assigns a rank
  /// when an item is added. The smallest rank comes first and equal ranks are in FIFO order.
  /// </summary>
  internal sealed class PolicyQueue<T> where T : class {
    // New items are always the last with FIFO and the first with LIFO, a list is faster in this case
    private readonly LinkedList<KeyValuePair<T, double>> list;
    private readonly SimplePriorityQueue<T, double> queue;
    private readonly IRandom random;
    private long added;

    public QueuePolicy Policy { get; }

    public int Count { get { return list != null ? list.Count : queue.Count; } }

    public T First { get { return list != null ? list.First.Value.Key : queue.First; } }

    public PolicyQueue(QueuePolicy policy, IRandom random) {
      if (policy < QueuePolicy.Fifo || policy > QueuePolicy.Random)
        throw new ArgumentOutOfRangeException(nameof(policy), policy, "The policy is unknown.");
      if (policy == QueuePolicy.Random && random == null)
        throw new ArgumentNullException(nameof(random), "A random number generator is required for the random policy.");
      Policy = policy;
      this.random = random;
      if (policy == QueuePolicy.Fifo || policy == QueuePolicy.Lifo) list = new LinkedList<KeyValuePair<T, double>>();
      else queue = new SimplePriorityQueue<T, double>();
    }

    /// <param name="item">The item to add.</param>
    /// <param name="priority">Only used by <see cref="QueuePolicy.Priority"/>.</param>
    /// <returns>The rank of the item, see <see cref="StateChange.Priority"/>.</returns>
    public double Enqueue(T item, double priority) {
      double rank;
      switch (Policy) {
        case QueuePolicy.Fifo:
          rank = 0;
          list.AddLast(new KeyValuePair<T, double>(item, rank));
          break;
        case QueuePolicy.Lifo:
          rank = -(++added);
          list.AddFirst(new KeyValuePair<T, double>(item, rank));
          break;
        default:
          rank = Policy == QueuePolicy.Random ? random.NextDouble() : priority;
          queue.Enqueue(item, rank);
          break;
      }
      return rank;
    }

    public T Dequeue() {
      if (list == null) return queue.Dequeue();
      var first = list.First.Value.Key;
      list.RemoveFirst();
      return first;
    }

    /// <summary>
    /// Removes the first item that matches.
    /// </summary>
    /// <returns>The item, or null if there is none.</returns>
    public T DequeueFirst(Func<T, bool> match) {
      if (list == null) {
        var first = queue.InOrder().FirstOrDefault(match);
        if (first != null) queue.Remove(first);
        return first;
      }
      for (var node = list.First; node != null; node = node.Next) {
        if (!match(node.Value.Key)) continue;
        list.Remove(node);
        return node.Value.Key;
      }
      return null;
    }

    public bool TryRemove(T item) {
      if (list == null) return queue.TryRemove(item);
      for (var node = list.First; node != null; node = node.Next) {
        if (!ReferenceEquals(node.Value.Key, item)) continue;
        list.Remove(node);
        return true;
      }
      return false;
    }

    public IEnumerable<T> InOrder() {
      return InOrderWithRank().Select(x => x.Key);
    }

    public IEnumerable<KeyValuePair<T, double>> InOrderWithRank() {
      return list != null ? list.Select(x => x) : queue.InOrderWithPriority();
    }
  }
}
