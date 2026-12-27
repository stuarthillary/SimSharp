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
  /// Something that waits for or uses a tracked object, usually a process or the object that it represents.
  /// It may also be an item of a store or a resource of a pool.
  /// </summary>
  public sealed class Entity {
    private readonly Dictionary<string, Series<object>> properties = new Dictionary<string, Series<object>>();

    /// <summary>
    /// Identifies the entity among all tracks of a recorder.
    /// </summary>
    public int Id { get; }
    /// <summary>
    /// The name of the process or item when it was first observed, or a generated label.
    /// </summary>
    public string Label { get; }
    /// <summary>
    /// The properties that are defined by <see cref="Recorder.Describe{T}(Func{T, object}, string)"/> or
    /// <see cref="Recorder.DescribeObservable{T}(Func{T, object}, string)"/>. They are only recorded while the entity is part of any track.
    /// </summary>
    public IReadOnlyDictionary<string, Series<object>> Properties { get { return properties; } }

    // the number of lists that currently contain the entity
    internal int Presence { get; set; }

    internal Entity(int id, string label) {
      Id = id;
      Label = label;
    }

    internal void Record(string property, SimTime time, object value) {
      if (!properties.TryGetValue(property, out var series)) properties.Add(property, series = new Series<object>());
      series.Record(time, value);
    }
  }
}
