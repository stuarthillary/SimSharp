#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// A movement at constant speed from one position to another, or a position if nothing moves.
  /// </summary>
  /// <remarks>
  /// Models may use this to describe a position that changes continuously, although events only occur
  /// at the start and at the end. The unit of the coordinates is up to the model.
  /// </remarks>
  public readonly struct Movement : IEquatable<Movement> {
    public double FromX { get; }
    public double FromY { get; }
    public double ToX { get; }
    public double ToY { get; }
    public SimTime Start { get; }
    public SimTime End { get; }

    public Movement(double fromX, double fromY, double toX, double toY, SimTime start, SimTime end) {
      if (end < start) throw new ArgumentException("The movement must not end before it starts.", nameof(end));
      FromX = fromX;
      FromY = fromY;
      ToX = toX;
      ToY = toY;
      Start = start;
      End = end;
    }

    /// <summary>
    /// Describes something that stays at a position.
    /// </summary>
    public static Movement At(double x, double y = 0) => new Movement(x, y, x, y, SimTime.Zero, SimTime.Zero);

    /// <summary>
    /// Continues with a movement from the position at time <paramref name="start"/> to another position.
    /// </summary>
    public Movement MoveTo(double x, double y, SimTime start, SimTime end) {
      return new Movement(GetX(start), GetY(start), x, y, start, end);
    }

    public double GetX(SimTime time) => Interpolate(FromX, ToX, time);
    public double GetY(SimTime time) => Interpolate(FromY, ToY, time);

    private double Interpolate(double from, double to, SimTime time) {
      if (time >= End) return to;
      if (time <= Start) return from;
      return from + (to - from) * ((time - Start).Ticks / (double)(End - Start).Ticks);
    }

    public static bool operator ==(Movement left, Movement right) => left.Equals(right);
    public static bool operator !=(Movement left, Movement right) => !left.Equals(right);
    public bool Equals(Movement other) => FromX == other.FromX && FromY == other.FromY && ToX == other.ToX && ToY == other.ToY
      && Start == other.Start && End == other.End;
    public override bool Equals(object obj) => obj is Movement other && Equals(other);
    public override int GetHashCode() => (FromX, FromY, ToX, ToY, Start, End).GetHashCode();
    public override string ToString() => $"({FromX}, {FromY}) -> ({ToX}, {ToY})";
  }
}
