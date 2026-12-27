#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace SimSharp.Visualization {
  /// <summary>
  /// The recording of a single object or value.
  /// </summary>
  public abstract class Track {
    public string Name { get; }

    private protected Track(string name) {
      Name = name;
    }

    internal abstract string KindName { get; }
    internal virtual Series Values { get { return null; } }
    internal virtual bool IsNumeric { get { return true; } }
  }

  /// <summary>
  /// The recording of a single value.
  /// </summary>
  public sealed class ValueTrack<T> : Track {
    public Series<T> Series { get; } = new Series<T>();

    internal ValueTrack(string name) : base(name) { }

    internal override string KindName { get { return "Value"; } }
    internal override Series Values { get { return Series; } }
    internal override bool IsNumeric {
      get {
        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        var code = Type.GetTypeCode(type);
        return !type.IsEnum && code >= TypeCode.SByte && code <= TypeCode.Decimal;
      }
    }
  }

  /// <summary>
  /// The recording of the samples of a monitor, e.g., waiting times.
  /// </summary>
  /// <remarks>
  /// In contrast to a <see cref="ValueTrack{T}"/>, equal samples and those at the same time are all kept.
  /// </remarks>
  public sealed class SampleTrack : Track {
    private sealed class SampleSeries : Series {
      public readonly List<KeyValuePair<SimTime, double>> Samples = new List<KeyValuePair<SimTime, double>>();
      internal override IEnumerable<KeyValuePair<SimTime, object>> GetPoints() {
        return Samples.Select(x => new KeyValuePair<SimTime, object>(x.Key, x.Value));
      }
    }

    private readonly SampleSeries series = new SampleSeries();

    /// <summary>
    /// The samples and the times at which they were added, in chronological order.
    /// </summary>
    public IReadOnlyList<KeyValuePair<SimTime, double>> Samples { get { return series.Samples; } }

    internal SampleTrack(string name) : base(name) { }

    internal void Add(SimTime time, double value) {
      series.Samples.Add(new KeyValuePair<SimTime, double>(time, value));
    }

    internal override string KindName { get { return "Samples"; } }
    internal override Series Values { get { return series; } }
  }

  /// <summary>
  /// The kind of object that was recorded.
  /// </summary>
  public enum TrackKind { Resource, ResourcePool, Container, Store }

  /// <summary>
  /// The recording of a resource, container or store.
  /// </summary>
  /// <remarks>
  /// It consists of the time spans that entities spent in the lists of the object. Thus, the effort
  /// depends on the number of changes and not on the length of the lists.
  /// </remarks>
  public sealed class StateTrack : Track {
    private readonly struct Key : IEquatable<Key> {
      private readonly StateList list;
      private readonly object item;
      private readonly long id;

      public Key(StateChange change) {
        list = change.List;
        item = change.Item;
        id = change.Id;
      }

      public bool Equals(Key other) => list == other.list && ReferenceEquals(item, other.item) && id == other.id;
      public override bool Equals(object obj) => obj is Key other && Equals(other);
      public override int GetHashCode() => ((RuntimeHelpers.GetHashCode(item) * 397) ^ id.GetHashCode()) * 397 ^ (int)list;
    }

    private readonly Dictionary<Key, Stay> current = new Dictionary<Key, Stay>();
    private readonly List<Stay> past = new List<Stay>();
    private long lastSequence;

    public TrackKind Kind { get; }
    public double Capacity { get; }
    /// <summary>
    /// The level of a container, otherwise null.
    /// </summary>
    public Series<double> Level { get; }

    /// <summary>
    /// All stays in no particular order. Stays that took no simulation time are omitted, except those that are not over.
    /// </summary>
    public IEnumerable<Stay> Stays {
      get {
        foreach (var stay in past) yield return stay;
        foreach (var stay in current.Values)
          for (var s = stay; s != null; s = s.Outer) yield return s;
      }
    }

    internal override string KindName { get { return Kind.ToString(); } }
    internal override Series Values { get { return Level; } }

    internal StateTrack(string name, TrackKind kind, double capacity) : base(name) {
      Kind = kind;
      Capacity = capacity;
      if (kind == TrackKind.Container) Level = new Series<double>();
    }

    /// <summary>
    /// The entities that were in a list after everything at the given time had happened, in the order of the list.
    /// </summary>
    /// <remarks>This considers all stays of the recording.</remarks>
    public IReadOnlyList<Entity> GetEntities(StateList list, SimTime time) {
      var stays = Stays.Where(x => x.List == list && x.Contains(time)).ToList();
      stays.Sort(Stay.CompareOrder);
      return stays.Select(x => x.Entity).ToArray();
    }

    internal void Join(StateChange change, SimTime time, Entity entity, Entity assigned) {
      var key = new Key(change);
      current.TryGetValue(key, out var outer);
      current[key] = new Stay(entity, assigned, time, change, ++lastSequence) { Outer = outer };
    }

    /// <returns>The entity, or null if it did not join before.</returns>
    internal Entity Leave(StateChange change, SimTime time) {
      var key = new Key(change);
      if (!current.TryGetValue(key, out var stay)) return null;
      if (stay.Outer == null) current.Remove(key); else current[key] = stay.Outer;
      stay.Outer = null;
      stay.To = time;
      if (stay.From < time) past.Add(stay);
      return stay.Entity;
    }
  }
}
