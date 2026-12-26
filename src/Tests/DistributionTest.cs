#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace SimSharp.Samples {
  public class DistributionData {
    [Fact]
    public void GenerateData() {
      var uniform = new Uniform(0, 1);
      var triangular = new Triangular(0, 4, 3);
      var exponential = new Exponential(1);
      var normal = new Normal(0, 1);
      var logNormal = new LogNormal(1, 0.2);
      var cauchy = new Cauchy(1, 0.5);
      var weibull = new Weibull(1.5, 1);
      var erlang = new Erlang(2, 2);

      var rand = new PcgRandom(13);
      var sb = new StringBuilder();
      sb.AppendLine("Uniform(0,1);Triangular(0,3,4);Exponential(1);Normal(0,1);LogNormal(1,0.2);Cauchy(1,0.5);Weibull(1.5,1);Erlang(2,2)");
      for (var i = 0; i < 1000; i++) {
          sb.Append(uniform.Sample(rand) + ";");
          sb.Append(triangular.Sample(rand) + ";");
          sb.Append(exponential.Sample(rand) + ";");
          sb.Append(normal.Sample(rand) + ";");
          sb.Append(logNormal.Sample(rand) + ";");
          sb.Append(cauchy.Sample(rand) + ";");
          sb.Append(weibull.Sample(rand) + ";");
          sb.AppendLine(erlang.Sample(rand).ToString());
      }
      using (var file = System.IO.File.CreateText("distribution.csv")) {
        file.Write(sb.ToString());
      }
      Assert.True(System.IO.File.Exists("distribution.csv"));
    }
  }

  public class DistributionTests {
    private const int Samples = 200000;

    private static double[] Draw(Func<IRandom, double> sample) {
      var random = new PcgRandom(1);
      return Enumerable.Range(0, Samples).Select(_ => sample(random)).ToArray();
    }

    private static double StdDev(IReadOnlyCollection<double> values) {
      var mean = values.Average();
      return Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / values.Count);
    }

    private static TimeSpan Sec(double seconds) => TimeSpan.FromSeconds(seconds);

    [Theory]
    [InlineData(0, 4, 2)]
    [InlineData(2, 10, 6)]
    [InlineData(10, 20, 15)]
    [InlineData(-4, 4, 0)]
    [InlineData(-10, -2, -6)]
    public void TestTriangularDefaultMode(double lower, double upper, double mode) {
      var dist = new Triangular(lower, upper);
      Assert.Equal(mode, dist.Mode, 10);
      Assert.Equal(mode, dist.Mean, 10); // symmetric
      Assert.InRange(Draw(dist.Sample).Average(), mode - 0.05, mode + 0.05);
      Assert.Equal(Triangular.Sample(new PcgRandom(1), lower, upper), dist.Sample(new PcgRandom(1)), 10);

      var time = new TriangularTime(Sec(lower), Sec(upper));
      Assert.Equal(Sec(mode), time.Mode);
      Assert.Equal(mode, time.Mean.TotalSeconds, 3);
      Assert.InRange(Draw(r => time.Sample(r).TotalSeconds).Average(), mode - 0.05, mode + 0.05);
    }

    [Fact]
    public void TestLogNormalStaticSample() {
      var samples = Draw(r => LogNormal.Sample(r, 5, 3));
      Assert.True(samples.Min() > 0);
      Assert.InRange(samples.Average(), 4.9, 5.1);
      Assert.InRange(StdDev(samples), 2.8, 3.2);

      samples = Draw(r => LogNormalTime.Sample(r, Sec(5), Sec(3)).TotalSeconds);
      Assert.True(samples.Min() > 0);
      Assert.InRange(samples.Average(), 4.9, 5.1);
      Assert.InRange(StdDev(samples), 2.8, 3.2);
    }

    [Fact]
    public void TestExponentialStdDev() {
      var dist = new Exponential(5);
      Assert.Equal(5, dist.StdDev);
      Assert.InRange(StdDev(Draw(dist.Sample)), 4.9, 5.1);

      var time = new ExponentialTime(Sec(5));
      Assert.Equal(Sec(5), time.StdDev);
      Assert.InRange(StdDev(Draw(r => time.Sample(r).TotalSeconds)), 4.9, 5.1);
    }

    [Theory]
    [InlineData(2, 10)]
    [InlineData(-3, 4)]
    [InlineData(5, 6)] // only a single value
    public void TestUniformDiscreteStatistics(int lower, int upperExclusive) {
      var dist = new UniformDiscrete(lower, upperExclusive);
      var values = Enumerable.Range(lower, upperExclusive - lower).Select(x => (double)x).ToArray();
      Assert.Equal(values.Average(), dist.Mean, 10);
      Assert.Equal(StdDev(values), dist.StdDev, 10);
      Assert.Equal(dist.Mean, dist.MeanTime.TotalSeconds, 3);
      Assert.Equal(dist.StdDev, dist.StdDevTime.TotalSeconds, 3);
      Assert.InRange(Draw(r => dist.Sample(r)).Average(), dist.Mean - 0.05, dist.Mean + 0.05);
    }

    [Fact]
    public void TestUniformDiscreteStatisticsLargeRange() {
      var dist = new UniformDiscrete(int.MinValue, int.MaxValue);
      Assert.Equal(-1, dist.Mean);
      Assert.Equal(uint.MaxValue / Math.Sqrt(12), dist.StdDev, 0);

      dist = new UniformDiscrete(int.MaxValue - 2, int.MaxValue);
      Assert.Equal(int.MaxValue - 1.5, dist.Mean);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(500)]
    [InlineData(1000)] // the product of the uniform numbers is too small for a double
    [InlineData(20000)]
    public void TestErlangLargeK(int k) {
      var random = new PcgRandom(1);
      var n = 2000000 / Math.Max(k, 100);
      var tolerance = 5 * Math.Sqrt(k) / Math.Sqrt(n); // five standard errors

      var dist = new Erlang(k, 2);
      Assert.InRange(dist.Sample(random, n).Average(), (k - tolerance) / 2, (k + tolerance) / 2);

      var time = new ErlangTime(k, Sec(3));
      Assert.InRange(time.Sample(random, n).Average(x => x.TotalSeconds), (k - tolerance) * 3, (k + tolerance) * 3);
    }

    [Fact]
    public void TestErlangSamplesOfSmallKAreUnchanged() {
      // results of existing models should remain the same
      var random = new PcgRandom(1);
      var reference = new PcgRandom(1);
      for (var k = 1; k <= 400; k++) {
        var prod = 1.0;
        for (var i = 0; i < k; i++) prod *= 1.0 - reference.NextDouble();
        Assert.Equal(-Math.Log(prod) / 0.7, Erlang.Sample(random, k, 0.7));
      }
    }

    [Fact]
    public void TestErlangTimeUsesMeanOfPhases() {
      var dist = new ErlangTime(3, TimeSpan.FromMinutes(5));
      Assert.Equal(15, dist.Mean.TotalMinutes, 6);
      Assert.Equal(5 * Math.Sqrt(3), dist.StdDev.TotalMinutes, 3);
      var samples = Draw(r => dist.Sample(r).TotalMinutes);
      Assert.InRange(samples.Average(), 14.9, 15.1);
      Assert.InRange(StdDev(samples), 8.5, 8.8);

      // a single phase is an exponential distribution
      Assert.Equal(new ExponentialTime(Sec(7)).Sample(new PcgRandom(1)).TotalSeconds,
        new ErlangTime(1, Sec(7)).Sample(new PcgRandom(1)).TotalSeconds, 2);
    }
  }
}