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

namespace SimSharp.Tests {
  public class AnalysisTest {

    [Theory]
    [InlineData(new double[] { 3, 2, 5, 0, 1, 1, 1, 1, 1, 3, 2 }, new double[] { 10, 100, -100, 6, 2, 3, 5, -1, -4, 2, 1 }, -4, 6, 3, 6, 15, 3)]
    [InlineData(new double[] { 1, 3, 1, 0, 10, 0, 1, 1, 1, 1, 3, 2 }, new double[] { 1, 0, 1, 0, 6, 2, 3, 5, -1, -4, 2, 1 }, -4, 6, 0.64285714285714, 2.37244897959184, 9, 0)]
    [InlineData(new double[] { 1, 1, 10, 1, 1, 1, 2, 0, 0, 4, 7, 4, 3, 2 }, new double[] { -1, -1, -1, 3, -2, 5, 6, -4, 1, 0, -2, 3, 2, 1 }, -4, 6, 0.3684210526315789, 4.232686980609418, 7, 0)]
    public void TestTimeSeriesMonitor(double[] times, double[] values, double min, double max,
      double mean, double variance, double area, double median) {
      var env = new Simulation();
      var stat = new TimeSeriesMonitor(env, collect: false) { Active = false };
      var stat_collect = new TimeSeriesMonitor(env, collect: true) { Active = false };
      var count = 0;
      foreach (var v in times.Zip(values, Tuple.Create)) {
        if (v.Item1 > 0) env.RunD(v.Item1);
        if (count == 3) { stat.Active = stat_collect.Active = true; }
        stat.UpdateTo(v.Item2);
        stat_collect.UpdateTo(v.Item2);
        if (count == times.Length - 3) { stat.Active = stat_collect.Active = false; }
        count++;
      }
      Assert.Equal(min, stat.Min);
      Assert.Equal(max, stat.Max);
      Assert.Equal(mean, stat.Mean, 14);
      Assert.Equal(variance, stat.Variance, 14);
      Assert.Equal(area, stat.Area);
      Assert.True(double.IsNaN(stat.GetMedian()));
      Assert.True(double.IsNaN(stat.GetPercentile(0.25)));
      Assert.True(double.IsNaN(stat.GetPercentile(0.75)));
      Assert.Empty(stat.Series);
      Assert.Equal(min, stat_collect.Min);
      Assert.Equal(max, stat_collect.Max);
      Assert.Equal(mean, stat_collect.Mean, 14);
      Assert.Equal(variance, stat_collect.Variance, 14);
      Assert.Equal(area, stat_collect.Area);
      Assert.Equal(median, stat_collect.GetMedian());
      Assert.True(stat_collect.GetPercentile(0.25) <= median);
      Assert.True(stat_collect.GetPercentile(0.75) >= median);
      Assert.Equal(values.Length - 5, stat_collect.Series.Count());

      stat.Reset();
      Assert.False(stat.Active);
      stat_collect.Reset();
      Assert.False(stat_collect.Active);
      count = 0;
      foreach (var v in times.Zip(values, Tuple.Create)) {
        if (v.Item1 > 0) env.RunD(v.Item1);
        if (count == 3) { stat.Active = stat_collect.Active = true; }
        stat.UpdateTo(v.Item2);
        stat_collect.UpdateTo(v.Item2);
        if (count == times.Length - 3) { stat.Active = stat_collect.Active = false; }
        count++;
      }
      Assert.Equal(min, stat.Min);
      Assert.Equal(max, stat.Max);
      Assert.Equal(mean, stat.Mean, 14);
      Assert.Equal(variance, stat.Variance, 14);
      Assert.Equal(area, stat.Area);
      Assert.True(double.IsNaN(stat.GetMedian()));
      Assert.True(double.IsNaN(stat.GetPercentile(0.25)));
      Assert.True(double.IsNaN(stat.GetPercentile(0.75)));
      Assert.Empty(stat.Series);
      Assert.Equal(min, stat_collect.Min);
      Assert.Equal(max, stat_collect.Max);
      Assert.Equal(mean, stat_collect.Mean, 14);
      Assert.Equal(variance, stat_collect.Variance, 14);
      Assert.Equal(area, stat_collect.Area);
      Assert.Equal(median, stat_collect.GetMedian());
      Assert.True(stat_collect.GetPercentile(0.25) <= median);
      Assert.True(stat_collect.GetPercentile(0.75) >= median);
      Assert.Equal(values.Length - 5, stat_collect.Series.Count());
    }

    [Fact]
    public void TestTimeSeriesMonitorAutoUpdate() {
      var env = new Simulation();
      var stat = new TimeSeriesMonitor(env);
      env.Process(StatProcess(env, stat));
      env.Run();

      stat.Reset();
      env.Process(StatProcess(env, stat));
      env.Run();
    }

    private IEnumerable<Event> StatProcess(Simulation env, TimeSeriesMonitor stat) {
      stat.UpdateTo(3);
      yield return env.TimeoutD(1);
      stat.UpdateTo(1);
      yield return env.TimeoutD(1);
      Assert.Equal(3, stat.Max);
      Assert.Equal(2, stat.Mean);
      Assert.Equal(1, stat.Current);
      Assert.Equal(4, stat.Area);
      Assert.Equal(2, stat.TotalTimeD);
      Assert.Equal(1, stat.Variance);
    }

    [Theory]
    [InlineData(new double[] { 5, 5,  1, 2, 3, 4, 5, 6, 7, 8, 9, 10 })]
    [InlineData(new double[] { 5, 5, 10, 9, 8, 7, 6, 5, 4, 3, 2,  1 })]
    [InlineData(new double[] { 5, 5, -1, -2, -3, -4, -5, 6, 7, 8, 9, 10 })]
    [InlineData(new double[] { 5, 5, -10, -9, -8, -7, -6, -5, 4, 3, 2, 1 })]
    [InlineData(new double[] { 5, 5, 0 })]
    [InlineData(new double[] { 5, 5, 9 })]
    [InlineData(new double[] { 5, 5, 0, 0 })]
    [InlineData(new double[] { 5, 5, 5, 5, 5, 5, 5 })]
    [InlineData(new double[] { 5, 5, 0, 0, 5, 0, 0 })]
    [InlineData(new double[] { 5, 5, 0, 1, double.NaN, 2 })]
    [InlineData(new double[] { 5, 5, 0, 1, double.PositiveInfinity, 2 })]
    [InlineData(new double[] { 5, 5, 0, 1, double.NegativeInfinity, 2 })]
    public void TestSampleMonitor(IEnumerable<double> data) {
      var stat = new SampleMonitor(collect: false) { Active = false };
      var stat_collect = new SampleMonitor(collect: true) { Active = false };
      var data_list = data.ToList();
      if (data_list.All(x => !double.IsNaN(x) && !double.IsInfinity(x))) {
        var count = 0;
        foreach (var d in data_list) {
          if (count == 2) { stat.Active = stat_collect.Active = true; }
          stat.Add(d); stat_collect.Add(d);
          count++;
        }
        var avg = data_list.Skip(2).Average();
        var sum = data_list.Skip(2).Sum();
        var cnt = data_list.Skip(2).Count();
        var min = data_list.Skip(2).Min();
        var max = data_list.Skip(2).Max();
        var pvar = 0.0;
        foreach (var d in data_list.Skip(2)) pvar += (d - avg) * (d - avg);
        pvar /= cnt;
        var med = data_list.Skip(2).Count() % 2 == 1 ? data_list.Skip(2).OrderBy(x => x).Skip(data_list.Skip(2).Count() / 2 - 1).First()
          : data_list.Skip(2).OrderBy(x => x).Skip(data_list.Skip(2).Count() / 2 - 1).Take(2).Average();
        Assert.Equal(avg, stat.Mean);
        Assert.Equal(sum, stat.Total);
        Assert.Equal(cnt, stat.Count);
        Assert.Equal(min, stat.Min);
        Assert.Equal(max, stat.Max);
        Assert.Equal(pvar, stat.Variance, 14);
        Assert.True(double.IsNaN(stat.GetMedian()));
        Assert.Empty(stat.Samples);
        Assert.Equal(avg, stat_collect.Mean);
        Assert.Equal(sum, stat_collect.Total);
        Assert.Equal(cnt, stat_collect.Count);
        Assert.Equal(min, stat_collect.Min);
        Assert.Equal(max, stat_collect.Max);
        Assert.Equal(pvar, stat_collect.Variance, 14);
        Assert.Equal(med, stat_collect.GetMedian());
        Assert.Equal(data_list.Skip(2).Count(), stat_collect.Samples.Count());

        stat.Active = false;
        stat.Reset();
        Assert.False(stat.Active);
        stat_collect.Active = false;
        stat_collect.Reset();
        Assert.False(stat_collect.Active);

        count = 0;
        foreach (var d in data_list) {
          if (count == 2) { stat.Active = stat_collect.Active = true; }
          stat.Add(d); stat_collect.Add(d);
          count++;
        }
        Assert.Equal(avg, stat.Mean);
        Assert.Equal(sum, stat.Total);
        Assert.Equal(cnt, stat.Count);
        Assert.Equal(min, stat.Min);
        Assert.Equal(max, stat.Max);
        Assert.Equal(pvar, stat.Variance, 14);
        Assert.True(double.IsNaN(stat.GetMedian()));
        Assert.Empty(stat.Samples);
        Assert.Equal(avg, stat_collect.Mean);
        Assert.Equal(sum, stat_collect.Total);
        Assert.Equal(cnt, stat_collect.Count);
        Assert.Equal(min, stat_collect.Min);
        Assert.Equal(max, stat_collect.Max);
        Assert.Equal(pvar, stat_collect.Variance, 14);
        Assert.Equal(med, stat_collect.GetMedian());
        Assert.Equal(data_list.Skip(2).Count(), stat_collect.Samples.Count());
      } else {
        stat.Active = true;
        Assert.Throws<ArgumentException>(() => {
          foreach (var d in data_list) stat.Add(d);
        });
      }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TestTimeSeriesMonitorReadBeforeFirstSample(bool collect) {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var stat = new TimeSeriesMonitor(env, collect: collect);
      AssertIgnoresTimeBeforeFirstSample(env, stat);
      stat.Reset();
      AssertIgnoresTimeBeforeFirstSample(env, stat);
    }

    private static void AssertIgnoresTimeBeforeFirstSample(Simulation env, TimeSeriesMonitor stat) {
      PassTime(env, 5);
      Assert.Empty(stat.Series);
      Assert.Equal(0, stat.Mean);
      Assert.Equal(0, stat.Area);
      Assert.Equal(0, stat.Variance);
      stat.UpdateTo(4);
      PassTime(env, 5);
      Assert.Equal(4, stat.Mean);
      Assert.Equal(20, stat.Area);
      Assert.Equal(0, stat.Variance);
      Assert.Equal(5, stat.TotalTimeD);
    }

    private static void PassTime(Simulation env, double duration) {
      env.TimeoutD(duration);
      env.Run();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TestTimeSeriesMonitorReactivate(bool collect) {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var stat = new TimeSeriesMonitor(env, 1, collect: collect);
      PassTime(env, 5);
      stat.Active = false;
      stat.UpdateTo(3);
      PassTime(env, 5); // is not included
      stat.Active = true;
      Assert.True(stat.Active);
      PassTime(env, 5);
      Assert.Equal(1, stat.Min);
      Assert.Equal(3, stat.Max);
      Assert.Equal(2, stat.Mean);
      Assert.Equal(20, stat.Area);
      Assert.Equal(10, stat.TotalTimeD);
      Assert.Equal(collect ? new double[] { 1, 3 } : new double[0], stat.Series.Select(x => x.Level));
    }

    [Theory]
    [InlineData(new double[] { 5, 3, 1, 2, 4 }, 1, 3, 5)]
    [InlineData(new double[] { 4, 2, 1, 3 }, 1, 2.5, 4)]
    [InlineData(new double[] { 7 }, 7, 7, 7)]
    [InlineData(new double[0], double.NaN, double.NaN, double.NaN)]
    public void TestSampleMonitorPercentiles(double[] data, double min, double median, double max) {
      var stat = new SampleMonitor(collect: true);
      foreach (var d in data) stat.Add(d);
      Assert.Equal(min, stat.GetPercentile(0));
      Assert.Equal(median, stat.GetPercentile(0.5));
      Assert.Equal(max, stat.GetPercentile(1));
    }

    [Fact]
    public void TestTimeSeriesMonitorIsUpToDateWhenRead() {
      // each value is read first, because reading one may update the others
      Assert.Equal(9, CreateMonitor(true).GetMedian());
      Assert.Equal(1, CreateMonitor(true).GetPercentile(0.1));
      Assert.Equal(12, CreateMonitor(true).TotalTimeD);
      Assert.Equal(12, CreateMonitor(false).TotalTimeD);
      Assert.Equal(TimeSpan.FromSeconds(12), CreateMonitor(true).TotalTime);

      var updated = CreateMonitor(true);
      Assert.Equal(92 / 12.0, updated.Mean, 14);
      Assert.Equal(updated.Summarize(), CreateMonitor(true).Summarize());
      updated = CreateMonitor(false);
      Assert.Equal(92 / 12.0, updated.Mean, 14);
      Assert.Equal(updated.Summarize(), CreateMonitor(false).Summarize());

      // time is not included while the monitor is inactive
      var inactive = CreateMonitor(true, env => PassTime(env, 7));
      Assert.Equal(12, inactive.TotalTimeD);
    }

    /// <summary>
    /// Creates a monitor that observed level 1 for 2 seconds, and 9 for 10 seconds
    /// </summary>
    private static TimeSeriesMonitor CreateMonitor(bool collect, Action<Simulation> whenInactive = null) {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var stat = new TimeSeriesMonitor(env, 1, collect: collect);
      PassTime(env, 2);
      stat.UpdateTo(9);
      PassTime(env, 10);
      if (whenInactive != null) {
        stat.Active = false;
        whenInactive(env);
      }
      return stat;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TestTimeSeriesMonitorReactivateAtSameTime(bool collect) {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var stat = new TimeSeriesMonitor(env, 1, collect: collect);
      PassTime(env, 10);
      stat.Active = false;
      stat.Active = true; // no change
      Assert.Equal(collect ? 1 : 0, stat.Series.Count());
      stat.Active = false;
      stat.UpdateTo(5);
      stat.Active = true;
      Assert.Equal(5, stat.Max);
      PassTime(env, 10);
      Assert.Equal(1, stat.Min);
      Assert.Equal(5, stat.Max);
      Assert.Equal(3, stat.Mean);
      Assert.Equal(20, stat.TotalTimeD);
      if (collect) {
        Assert.Equal(new double[] { 1, 5 }, stat.Series.Select(x => x.Level));
        Assert.Equal(new double[] { 10, 10 }, stat.Series.Select(x => x.Duration));
      }
    }

    [Fact]
    public void TestSampleMonitorCountDoesNotOverflow() {
      var monitor = new SampleMonitor();
      monitor.Add(2);
      // pretend that there were many more samples, adding them would take too long
      typeof(SampleMonitor).GetProperty(nameof(SampleMonitor.Count)).SetValue(monitor, int.MaxValue);
      monitor.Add(2 + 2147483648.0);
      Assert.Equal(int.MaxValue + 1L, monitor.Count);
      Assert.Equal(3.0, monitor.Mean);
      Assert.True(monitor.StdDev > 0);
    }

    // the first two columns of the histogram: upper bound of the bin and its duration
    private static double[][] Histogram(string summary) {
      return summary.Split(new[] { System.Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
        .SkipWhile(x => x != "Histogram").Skip(3)
        .Select(x => x.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2).Select(double.Parse).ToArray())
        .ToArray();
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(20)]
    [InlineData(50)]
    public void TestHistogramUsesMaxBins(int maxBins) {
      var env = new Simulation();
      var series = new TimeSeriesMonitor(env, collect: true);
      for (var level = 0; level <= 100; level++) {
        series.UpdateTo(level);
        env.RunD(1);
      }

      var width = 100 / maxBins;
      // the first bin only contains the minimum
      var expected = Enumerable.Range(0, maxBins + 1).Select(x => new double[] { x * width, x == 0 ? 1 : width }).ToArray();
      Assert.Equal(expected, Histogram(series.Summarize(maxBins: maxBins)));
    }

    [Fact]
    public void TestHistogramUsesBinWidth() {
      var env = new Simulation();
      var series = new TimeSeriesMonitor(env, collect: true);
      foreach (var level in new[] { 0, 1, 2, 3, 4 }) {
        series.UpdateTo(level);
        env.RunD(1);
      }
      Assert.Equal(new[] { new[] { 0.0, 1 }, new[] { 2.0, 2 }, new[] { 4.0, 2 } }, Histogram(series.Summarize(maxBins: 10, binWidth: 2)));
    }

    [Theory]
    [InlineData(1, 100, 20, null)]
    [InlineData(1, 100, 5, null)]
    [InlineData(1, 10, 10, 2.0)]
    [InlineData(0.1, 20, 20, 0.1)] // the bounds cannot be represented exactly
    [InlineData(0.7, 90, 30, 2.1)]
    public void TestSampleHistogramIncludesUpperBounds(double step, int steps, int maxBins, double? binWidth) {
      var env = new Simulation();
      var series = new TimeSeriesMonitor(env, collect: true);
      var samples = new SampleMonitor(collect: true);
      for (var i = 0; i <= steps; i++) {
        series.UpdateTo(i * step);
        samples.Add(i * step);
        env.RunD(1);
      }
      // each level lasts for 1, i.e., the durations are equal to the counts
      var histogram = Histogram(samples.Summarize(maxBins: maxBins, binWidth: binWidth));
      Assert.Equal(Histogram(series.Summarize(maxBins: maxBins, binWidth: binWidth)), histogram);
      Assert.Equal(steps + 1, histogram.Sum(x => x[1]));
      Assert.All(histogram.Skip(1), x => Assert.Equal(histogram[1][1], x[1])); // all bins have the same number of values
    }

    [Fact]
    public void TestSampleHistogramLastBinIsUnbounded() {
      var samples = new SampleMonitor(collect: true);
      foreach (var x in new double[] { 0, 1, 2, 3, 100 }) samples.Add(x);
      var rows = samples.Summarize(maxBins: 2, binWidth: 1).Split(new[] { System.Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
      Assert.Equal(new[] { "inf", "3" }, rows.Last().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Take(2));
    }
  }
}
