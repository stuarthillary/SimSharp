#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// A point on the simulation clock, counted in ticks since the start of the simulation.
  /// The length of a tick is defined by <see cref="Simulation.TickSize"/>.
  /// </summary>
  /// <remarks>
  /// Arithmetic throws an <see cref="OverflowException"/> instead of wrapping around.
  /// </remarks>
  public readonly struct SimTime : IEquatable<SimTime>, IComparable<SimTime> {
    public static readonly SimTime Zero = new SimTime(0);
    public static readonly SimTime MaxValue = new SimTime(long.MaxValue);

    public long Ticks { get; }

    public SimTime(long ticks) { Ticks = ticks; }

    public static SimTime operator +(SimTime time, SimDuration duration) => new SimTime(checked(time.Ticks + duration.Ticks));
    public static SimTime operator -(SimTime time, SimDuration duration) => new SimTime(checked(time.Ticks - duration.Ticks));
    public static SimDuration operator -(SimTime left, SimTime right) => new SimDuration(checked(left.Ticks - right.Ticks));

    public static bool operator ==(SimTime left, SimTime right) => left.Ticks == right.Ticks;
    public static bool operator !=(SimTime left, SimTime right) => left.Ticks != right.Ticks;
    public static bool operator <(SimTime left, SimTime right) => left.Ticks < right.Ticks;
    public static bool operator >(SimTime left, SimTime right) => left.Ticks > right.Ticks;
    public static bool operator <=(SimTime left, SimTime right) => left.Ticks <= right.Ticks;
    public static bool operator >=(SimTime left, SimTime right) => left.Ticks >= right.Ticks;

    public int CompareTo(SimTime other) => Ticks.CompareTo(other.Ticks);
    public bool Equals(SimTime other) => Ticks == other.Ticks;
    public override bool Equals(object obj) => obj is SimTime other && Equals(other);
    public override int GetHashCode() => Ticks.GetHashCode();
    public override string ToString() => Ticks.ToString();
  }

  /// <summary>
  /// A length of simulation time in ticks. The length of a tick is defined by
  /// <see cref="Simulation.TickSize"/>.
  /// </summary>
  /// <remarks>
  /// Arithmetic throws an <see cref="OverflowException"/> instead of wrapping around.
  /// </remarks>
  public readonly struct SimDuration : IEquatable<SimDuration>, IComparable<SimDuration> {
    public static readonly SimDuration Zero = new SimDuration(0);
    public static readonly SimDuration MaxValue = new SimDuration(long.MaxValue);

    public long Ticks { get; }

    public SimDuration(long ticks) { Ticks = ticks; }

    public static SimDuration operator +(SimDuration left, SimDuration right) => new SimDuration(checked(left.Ticks + right.Ticks));
    public static SimDuration operator -(SimDuration left, SimDuration right) => new SimDuration(checked(left.Ticks - right.Ticks));
    public static SimDuration operator -(SimDuration duration) => new SimDuration(checked(-duration.Ticks));
    public static SimDuration operator *(SimDuration duration, long factor) => new SimDuration(checked(duration.Ticks * factor));
    public static SimDuration operator *(long factor, SimDuration duration) => duration * factor;

    public static bool operator ==(SimDuration left, SimDuration right) => left.Ticks == right.Ticks;
    public static bool operator !=(SimDuration left, SimDuration right) => left.Ticks != right.Ticks;
    public static bool operator <(SimDuration left, SimDuration right) => left.Ticks < right.Ticks;
    public static bool operator >(SimDuration left, SimDuration right) => left.Ticks > right.Ticks;
    public static bool operator <=(SimDuration left, SimDuration right) => left.Ticks <= right.Ticks;
    public static bool operator >=(SimDuration left, SimDuration right) => left.Ticks >= right.Ticks;

    public int CompareTo(SimDuration other) => Ticks.CompareTo(other.Ticks);
    public bool Equals(SimDuration other) => Ticks == other.Ticks;
    public override bool Equals(object obj) => obj is SimDuration other && Equals(other);
    public override int GetHashCode() => Ticks.GetHashCode();
    public override string ToString() => Ticks.ToString();
  }
}
