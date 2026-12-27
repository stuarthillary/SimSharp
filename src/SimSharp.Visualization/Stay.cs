#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp.Visualization {
  /// <summary>
  /// The time that an entity spent in one of the lists of a tracked object, e.g., waiting for a resource.
  /// </summary>
  public sealed class Stay {
    private readonly double priority;
    private readonly SimTime requestTime;
    private readonly int rank;
    private readonly long sequence;

    public Entity Entity { get; }
    public StateList List { get; }
    /// <summary>
    /// The resource of a pool that is used by the entity, otherwise null.
    /// </summary>
    public Entity Assigned { get; }
    public SimTime From { get; }
    /// <summary>
    /// The time at which the entity left the list, or null if it is still there. At this time, it is not in the list anymore.
    /// </summary>
    public SimTime? To { get; internal set; }

    // An identical item may be contained several times
    internal Stay Outer { get; set; }

    internal Stay(Entity entity, Entity assigned, SimTime from, StateChange change, long sequence) {
      Entity = entity;
      Assigned = assigned;
      From = from;
      List = change.List;
      priority = change.Priority;
      this.sequence = sequence;
      if (change.Item is PreemptiveRequest request && change.List == StateList.Waiting) {
        // see PreemptiveRequest.CompareTo
        requestTime = request.TimeT;
        rank = request.Preempt ? 0 : 1;
      }
    }

    public bool Contains(SimTime time) {
      return From <= time && (To == null || time < To.Value);
    }

    /// <summary>
    /// Compares the positions of two stays in the same list.
    /// </summary>
    internal static int CompareOrder(Stay a, Stay b) {
      var result = a.priority.CompareTo(b.priority);
      if (result == 0) result = a.requestTime.CompareTo(b.requestTime);
      if (result == 0) result = a.rank.CompareTo(b.rank);
      return result != 0 ? result : a.sequence.CompareTo(b.sequence);
    }
  }
}
