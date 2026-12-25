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
  public static class Extensions {
    public static IEnumerable<T> MaxItems<T>(this IEnumerable<T> source, Func<T, IComparable> selector) {
      var enumerator = source.GetEnumerator();
      if (!enumerator.MoveNext()) return Enumerable.Empty<T>();
      var item = enumerator.Current;
      var max = selector(item);
      var result = new List<T> { item };
      
      while (enumerator.MoveNext()) {
        item = enumerator.Current;
        var comparable = selector(item);
        var comparison = comparable.CompareTo(max);
        if (comparison > 0) {
          result.Clear();
          result.Add(item);
          max = comparable;
        } else if (comparison == 0) {
          result.Add(item);
        }
      }
      return result;
    }

    /// <summary>
    /// Removes an item from a queue and keeps the order of the others.  O(n)
    /// </summary>
    /// <returns>True if the item was in the queue, false otherwise.</returns>
    internal static bool TryRemove<T>(this Queue<T> queue, T item) where T : class {
      var found = false;
      for (var i = queue.Count; i > 0; i--) {
        var current = queue.Dequeue();
        if (ReferenceEquals(current, item)) found = true;
        else queue.Enqueue(current);
      }
      return found;
    }
  }
}
