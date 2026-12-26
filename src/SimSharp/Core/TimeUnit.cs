#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// A physical length of time, used as the length of a clock tick and as the unit of the D-API.
  /// </summary>
  /// <remarks>
  /// It is stored as an exact ratio to the 100ns tick of <see cref="TimeSpan"/>, so that units
  /// shorter than 100ns can be represented and conversions do not accumulate errors.
  /// </remarks>
  public readonly struct TimeUnit : IEquatable<TimeUnit> {
    private readonly long _numerator, _denominator; // length = numerator / denominator * 100ns

    public static readonly TimeUnit Picosecond = new TimeUnit(1, 100000);
    public static readonly TimeUnit Nanosecond = new TimeUnit(1, 100);
    /// <summary>
    /// 100ns, the resolution of <see cref="DateTime"/> and <see cref="TimeSpan"/>.
    /// </summary>
    public static readonly TimeUnit DateTimeTick = new TimeUnit(1, 1);
    public static readonly TimeUnit Microsecond = new TimeUnit(10, 1);
    public static readonly TimeUnit Millisecond = new TimeUnit(TimeSpan.TicksPerMillisecond, 1);
    public static readonly TimeUnit Second = new TimeUnit(TimeSpan.TicksPerSecond, 1);
    public static readonly TimeUnit Minute = new TimeUnit(TimeSpan.TicksPerMinute, 1);
    public static readonly TimeUnit Hour = new TimeUnit(TimeSpan.TicksPerHour, 1);
    public static readonly TimeUnit Day = new TimeUnit(TimeSpan.TicksPerDay, 1);

    // numerator or denominator is always 1, i.e. the ratio is irreducible
    private TimeUnit(long numerator, long denominator) {
      _numerator = numerator;
      _denominator = denominator;
    }

    /// <summary>
    /// Creates a unit of an arbitrary length that is a multiple of 100ns.
    /// </summary>
    public static TimeUnit FromTimeSpan(TimeSpan length) {
      if (length <= TimeSpan.Zero) throw new ArgumentException("The length must be > 0.", nameof(length));
      return new TimeUnit(length.Ticks, 1);
    }

    internal bool IsValid => _numerator > 0; // false for default(TimeUnit)
    internal bool IsDateTimeTick => _numerator == 1 && _denominator == 1;

    internal double TotalSeconds => _numerator / (double)_denominator / TimeSpan.TicksPerSecond;

    /// <summary>
    /// Converts a number of this unit to a number of the other unit.
    /// </summary>
    internal double ConvertTo(TimeUnit other, double count) {
      // a single multiplication or division by an integral factor where possible, to avoid rounding errors
      var up = (double)_numerator * other._denominator;
      var down = (double)_denominator * other._numerator;
      return up >= down ? count * (up / down) : count / (down / up);
    }

    /// <summary>
    /// Converts to the closest number of units, midpoints are rounded away from zero.
    /// </summary>
    internal long FromTimeSpanRounded(TimeSpan span) => Scale(span.Ticks, _denominator, _numerator, round: true);
    /// <summary>
    /// Converts to the number of units that have completely passed (for positive spans).
    /// </summary>
    internal long FromTimeSpanTruncated(TimeSpan span) => Scale(span.Ticks, _denominator, _numerator, round: false);
    /// <summary>
    /// Converts to the closest <see cref="TimeSpan"/>, midpoints are rounded away from zero.
    /// </summary>
    internal TimeSpan ToTimeSpan(long count) => new TimeSpan(Scale(count, _numerator, _denominator, round: true));

    // calculates value * mul / div, where either mul or div is 1
    private static long Scale(long value, long mul, long div, bool round) {
      if (div == 1) return checked(value * mul);
      var quotient = value / div;
      var remainder = Math.Abs(value % div);
      if (round && remainder >= div - remainder) quotient += Math.Sign(value);
      return quotient;
    }

    public static bool operator ==(TimeUnit left, TimeUnit right) => left.Equals(right);
    public static bool operator !=(TimeUnit left, TimeUnit right) => !left.Equals(right);
    public bool Equals(TimeUnit other) => _numerator == other._numerator && _denominator == other._denominator;
    public override bool Equals(object obj) => obj is TimeUnit other && Equals(other);
    public override int GetHashCode() => (_numerator, _denominator).GetHashCode();
    public override string ToString() => _denominator == 1
      ? new TimeSpan(_numerator).ToString()
      : (100000 / _denominator) + "ps";
  }
}
