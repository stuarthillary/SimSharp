#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static SimSharp.Distributions;

namespace SimSharp.Tests {
  public class TickDistributionTest {
    private const int Samples = 200000;

    private static SimDuration T(long ticks) => new SimDuration(ticks);

    private static double[] Draw(IDistribution<SimDuration> dist) =>
      dist.Sample(new PcgRandom(1), Samples).Select(x => (double)x.Ticks).ToArray();

    private static void AssertMoments(IDistribution<SimDuration> dist, double mean, double stdDev) {
      var values = Draw(dist);
      var m = values.Average();
      Assert.InRange(m, mean - 0.02 * stdDev, mean + 0.02 * stdDev);
      Assert.InRange(Math.Sqrt(values.Sum(x => (x - m) * (x - m)) / values.Length), 0.97 * stdDev, 1.03 * stdDev);
    }

    [Fact]
    public void TestMoments() {
      AssertMoments(UNIF(T(100), T(700)), 399.5, 600 / Math.Sqrt(12));
      AssertMoments(TRI(T(0), T(600)), 300, 600 / Math.Sqrt(24));
      AssertMoments(TRI(T(0), T(600), T(600)), 400, 600 / Math.Sqrt(18));
      AssertMoments(EXP(T(500)), 500, 500);
      AssertMoments(N(T(1000), T(50)), 1000, 50);
      AssertMoments(LNORM2(T(1000), T(200)), 1000, 200);
      AssertMoments(TICKS(ERL(4, 0.01)), 400, 200);
    }

    [Fact]
    public void TestCauchyQuartiles() {
      var values = Draw(CAUCHY(T(1000), T(100))).OrderBy(x => x).ToArray();
      Assert.InRange(values[Samples / 4], 890, 910);
      Assert.InRange(values[Samples / 2], 990, 1010);
      Assert.InRange(values[Samples * 3 / 4], 1090, 1110);
    }

    [Fact]
    public void TestUniformTicksAreEquallyLikely() {
      // rounding to the closest tick would give the bounds only half of the probability
      var counts = Draw(UNIF(T(-1), T(3))).GroupBy(x => x).OrderBy(x => x.Key).ToList();
      Assert.Equal(new[] { -1.0, 0, 1, 2 }, counts.Select(x => x.Key));
      Assert.All(counts, x => Assert.InRange(x.Count(), 0.97 * Samples / 4, 1.03 * Samples / 4));
    }

    [Fact]
    public void TestSamplesAreRounded() {
      SimDuration Round(double x) => TICKS(CONST(x)).Sample(new PcgRandom(1));
      Assert.Equal(T(1), Round(1.49));
      Assert.Equal(T(2), Round(1.5));
      Assert.Equal(T(-2), Round(-1.5));
      Assert.Throws<OverflowException>(() => Round(1e19));
      Assert.Throws<OverflowException>(() => Round(double.NaN));
    }

    [Fact]
    public void TestPositiveExcludesSamplesRoundedToZero() {
      Assert.Contains(0.0, Draw(EXP(T(1))));
      Assert.Equal(1.0, Draw(POS(EXP(T(1)))).Min());
      Assert.Equal(-1.0, Draw(NEG(N(T(0), T(1)))).Max());
      Assert.False(POS(CONST(SimDuration.Zero)).TrySample(new PcgRandom(1), out _));
    }

    [Fact]
    public void TestInvalidParameters() {
      Assert.Throws<ArgumentException>(() => EXP(T(0)));
      Assert.Throws<ArgumentException>(() => N(T(0), T(-1)));
      Assert.Throws<ArgumentException>(() => UNIF(T(1), T(1)));
      Assert.Throws<ArgumentException>(() => CAUCHY(T(1), T(0)));
      Assert.Throws<ArgumentNullException>(() => TICKS(null));
    }

    [Fact]
    public void TestReset() {
      // the normal distribution keeps a spare sample, which must not survive the reset
      foreach (var dist in new IStatefulDistribution<SimDuration>[] { N(T(0), T(1000)), POS(N(T(0), T(1000))) }) {
        var first = dist.Sample(new PcgRandom(3));
        dist.Reset();
        Assert.Equal(first, dist.Sample(new PcgRandom(3)));
      }
    }

    [Fact]
    public void TestTimeout() {
      var env = new Simulation(TimeUnit.Picosecond, random: new PcgRandom(1));
      var log = new List<SimTime>();
      IEnumerable<Event> Proc() {
        while (true) {
          yield return env.Timeout(POS(EXP(T(5))));
          log.Add(env.NowT);
        }
      }
      env.Process(Proc());
      env.Run(T(10000)); // 10ns
      Assert.InRange(log.Count, 1000, 2500);
      Assert.Equal(log.Count, log.Distinct().Count());

      var other = new Simulation(TimeUnit.Nanosecond);
      other.Timeout(new PcgRandom(1), CONST(T(7)));
      other.Run();
      Assert.Equal(new SimTime(7), other.NowT);
    }
  }
}
