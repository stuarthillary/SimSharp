#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  public sealed class PreemptiveRequest : Request, IComparable<PreemptiveRequest>, IComparable {
    public double Priority { get; private set; }
    public bool Preempt { get; private set; }
    public bool IsPreempted { get; internal set; }
    /// <summary>
    /// The time at which the resource was granted, or null if the request is still waiting.
    /// </summary>
    public DateTime? UsageSince => UsageSinceT.HasValue ? Environment.ToDateTime(UsageSinceT.Value) : (DateTime?)null;
    /// <inheritdoc cref="UsageSince"/>
    public SimTime? UsageSinceT { get; private set; }

    // The place in the queue, this is the time of the first request if the resource was lost and is requested again
    private SimTime rankTime;
    private bool isRepeated;

    internal void TakePlaceOf(PreemptiveRequest preempted) {
      rankTime = preempted.rankTime;
      isRepeated = true;
    }

    public PreemptiveRequest(Simulation environment, Action<Event> callback, Action<Event> disposeCallback, double priority = 1, bool preempt = false)
      : base(environment, callback, disposeCallback) {
      Priority = priority;
      Preempt = preempt;
      rankTime = TimeT;
    }

    public override void Succeed(object value = null, int priority = 0) {
      base.Succeed(value, priority);
      UsageSinceT = Environment.NowT;
    }

    /// <summary>
    /// The order in which waiting requests are served. In contrast to <see cref="CompareTo(PreemptiveRequest)"/>,
    /// repeated requests keep their place.
    /// </summary>
    internal static int CompareInQueue(PreemptiveRequest x, PreemptiveRequest y) {
      var result = x.Priority.CompareTo(y.Priority);
      if (result == 0) result = x.rankTime.CompareTo(y.rankTime);
      // Among requests of the same time, those that already had the resource come first
      if (result == 0) result = y.isRepeated.CompareTo(x.isRepeated);
      return result != 0 ? result : x.CompareTo(y);
    }

    /// <summary>
    /// Whether this request is more important. Among those of the same priority, a repeated request neither
    /// takes the resource from later ones, nor do those that it was served before take the resource from it.
    /// </summary>
    internal bool CanPreempt(PreemptiveRequest user) {
      return user.CompareTo(this) > 0 && CompareInQueue(user, this) > 0;
    }

    public int CompareTo(PreemptiveRequest other) {
      if (Priority > other.Priority) return 1;
      else if (Priority < other.Priority) return -1;
      if (TimeT > other.TimeT) return 1;
      else if (TimeT < other.TimeT) return -1;
      if (!Preempt && other.Preempt) return 1;
      else if (Preempt && !other.Preempt) return -1;
      return 0;
    }

    public int CompareTo(object obj) {
      if (obj is PreemptiveRequest other) return CompareTo(other);
      if (obj == null) return 1;
      throw new ArgumentException("Can only compare to other objects of type PreemptiveRequest");
    }
  }
}
