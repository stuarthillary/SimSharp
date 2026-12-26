#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  /// <summary>
  /// Wraps a continuous distribution, whose values are in ticks of the simulation clock, and rounds
  /// its samples to the closest tick. Midpoints are rounded away from zero.
  /// </summary>
  /// <remarks>
  /// The samples of a positive distribution may be rounded to 0 when they are in the order of a tick.
  /// Use <see cref="Distributions.POS(IDistribution{SimDuration}, int)"/> to exclude these.
  /// </remarks>
  public class TickDistribution : Distribution<SimDuration>, IStatefulDistribution<SimDuration> {
    /// <summary>
    /// The continuous distribution that is wrapped, its parameters are in ticks.
    /// </summary>
    public IDistribution<double> Continuous { get; }

    public TickDistribution(IDistribution<double> continuous) {
      Continuous = continuous ?? throw new ArgumentNullException(nameof(continuous));
    }

    /// <exception cref="OverflowException">Thrown when the sample exceeds the range of <see cref="SimDuration"/>.</exception>
    public override SimDuration Sample(IRandom random) {
      return new SimDuration(checked((long)Math.Round(Continuous.Sample(random), MidpointRounding.AwayFromZero)));
    }

    /// <summary>
    /// Resets the state of the wrapped distribution if it has any.
    /// </summary>
    public void Reset() {
      if (Continuous is IStatefulDistribution<double> d) d.Reset();
    }
  }

  /// <summary>
  /// The uniform distribution on an interval of ticks. All ticks have the same probability.
  /// </summary>
  public class UniformTicks : Distribution<SimDuration> {
    public SimDuration Lower { get; }
    /// <summary>
    /// The exclusive upper bound.
    /// </summary>
    public SimDuration Upper { get; }

    public UniformTicks(SimDuration lower, SimDuration upperExclusive) {
      if (lower >= upperExclusive) throw new ArgumentException("must be < upperExclusive", nameof(lower));
      Lower = lower;
      Upper = upperExclusive;
    }

    public override SimDuration Sample(IRandom random) {
      return Lower + new SimDuration((long)((Upper - Lower).Ticks * random.NextDouble()));
    }
  }

  /// <summary>
  /// This wraps any distribution and obtains samples only within certain bounds using rejection sampling.
  /// </summary>
  public class BoundedTicks : Bounded<SimDuration> {
    /// <summary>
    /// Creates a new bounded distribution that wraps a distribution of ticks.
    /// </summary>
    /// <param name="distribution">The distribution to be wrapped</param>
    /// <param name="lower">The lower bound or the minimum number of ticks if omitted</param>
    /// <param name="upper">The upper bound or <see cref="SimDuration.MaxValue"/> if omitted</param>
    /// <param name="ntries">The number of tries during rejection sampling</param>
    /// <param name="excludeLower">Whether the lower bound is exclusive</param>
    /// <param name="excludeUpper">Whether the upper bound is exclusive</param>
    public BoundedTicks(IDistribution<SimDuration> distribution, SimDuration? lower = null, SimDuration? upper = null,
        int ntries = 100, bool excludeLower = false, bool excludeUpper = false)
        : base(distribution, lower ?? new SimDuration(long.MinValue), upper ?? SimDuration.MaxValue, ntries, excludeLower, excludeUpper) {
    }
    protected override bool OutsideBounds(SimDuration s) =>
      excludeLower && s <= lower || !excludeLower && s < lower
      || excludeUpper && s >= upper || !excludeUpper && s > upper;
  }
}
