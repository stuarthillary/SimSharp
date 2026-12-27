#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;

namespace SimSharp.Visualization {
  /// <summary>
  /// The values of a property over time.
  /// </summary>
  public abstract class Series {
    internal abstract IEnumerable<KeyValuePair<SimTime, object>> GetPoints();
  }

  /// <summary>
  /// The values of a property over time.
  /// </summary>
  public sealed class Series<T> : Series {
    private readonly List<KeyValuePair<SimTime, T>> points = new List<KeyValuePair<SimTime, T>>();

    /// <summary>
    /// The times at which the value changed and the value from then on, in chronological order.
    /// </summary>
    public IReadOnlyList<KeyValuePair<SimTime, T>> Points { get { return points; } }

    internal Series() { }

    internal void Record(SimTime time, T value) {
      // only the last value at a certain time is of interest
      if (points.Count > 0 && points[points.Count - 1].Key == time) points.RemoveAt(points.Count - 1);
      if (points.Count == 0 || !EqualityComparer<T>.Default.Equals(points[points.Count - 1].Value, value))
        points.Add(new KeyValuePair<SimTime, T>(time, value));
    }

    internal override IEnumerable<KeyValuePair<SimTime, object>> GetPoints() {
      foreach (var point in points) yield return new KeyValuePair<SimTime, object>(point.Key, point.Value);
    }
  }
}
