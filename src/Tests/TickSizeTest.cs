#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SimSharp.Tests {

  public class TickSizeTest {
    private static readonly DateTime Start = new DateTime(1970, 1, 1);

    [Fact]
    public void TestDefaultClockCountsDateTimeTicks() {
      var env = new Simulation();
      Assert.Equal(TimeUnit.DateTimeTick, env.TickSize);
      env.Timeout(TimeSpan.FromTicks(7));
      env.Run();
      Assert.Equal(new SimTime(7), env.NowT);
      Assert.Equal(Start.AddTicks(7), env.Now);
    }

    [Fact]
    public void TestEventsWithinADateTimeTickAreDistinct() {
      var env = new Simulation(TimeUnit.Nanosecond);
      var log = new List<string>();
      IEnumerable<Event> Proc(string name, double delay) {
        yield return env.TimeoutD(delay);
        log.Add(name + env.NowT);
      }
      env.Process(Proc("a", 3));
      env.Process(Proc("b", 1));
      env.Process(Proc("c", 2));
      env.Run();
      Assert.Equal(new[] { "b1", "c2", "a3" }, log);
      Assert.Equal(3.0, env.NowD);
      Assert.Equal(Start, env.Now); // closest calendar date
    }

    [Fact]
    public void TestStepIsIndependentOfTickSize() {
      var env = new Simulation(TimeUnit.Microsecond, defaultStep: TimeUnit.Minute);
      env.TimeoutD(1.5);
      env.Run();
      Assert.Equal(new SimTime(90000000), env.NowT);
      Assert.Equal(1.5, env.NowD);
      Assert.Equal(Start.AddSeconds(90), env.Now);
    }

    [Theory]
    [InlineData(29, 0)]
    [InlineData(30, 1)]
    [InlineData(89, 1)]
    [InlineData(90, 2)]
    public void TestDurationsAreRoundedToClosestTick(int seconds, long ticks) {
      var env = new Simulation(TimeUnit.Minute, defaultStep: TimeUnit.Second);
      Assert.Equal(new SimDuration(ticks), env.ToDuration(TimeSpan.FromSeconds(seconds)));
      Assert.Equal(new SimDuration(ticks), env.ToDuration((double)seconds));
      Assert.Equal(new SimDuration(-ticks), env.ToDuration(TimeSpan.FromSeconds(-seconds)));
      Assert.Equal(new SimDuration(-ticks), env.ToDuration((double)-seconds));
    }

    [Fact]
    public void TestPositiveDelaysTakeAtLeastOneTick() {
      var delays = new Action<Simulation>[] {
        env => env.Timeout(TimeSpan.FromSeconds(1)),
        env => env.TimeoutD(1),
        env => env.TimeoutD(new Constant<double>(1)),
        env => env.Timeout(new Constant<TimeSpan>(TimeSpan.FromSeconds(1))),
        env => env.Schedule(TimeSpan.FromSeconds(1), new Event(env)),
        env => env.ScheduleD(1, new Event(env))
      };
      foreach (var delay in delays) {
        foreach (var env in new[] { new Simulation(TimeUnit.Minute, TimeUnit.Second), new ThreadSafeSimulation(TimeUnit.Minute, TimeUnit.Second) }) {
          delay(env);
          Assert.Equal(new SimTime(1), env.PeekT());
        }
      }
    }

    [Fact]
    public void TestZeroDelaysRemainZero() {
      var env = new Simulation(TimeUnit.Minute);
      env.Timeout(TimeSpan.Zero);
      env.TimeoutD(0);
      env.Timeout(SimDuration.Zero);
      env.Run();
      Assert.Equal(3, env.ProcessedEvents);
      Assert.Equal(SimTime.Zero, env.NowT);
    }

    [Fact]
    public void TestShortNegativeDelaysThrow() {
      var env = new Simulation(TimeUnit.Minute, defaultStep: TimeUnit.Second);
      Assert.Throws<ArgumentException>(() => env.TimeoutD(-1));
      Assert.Throws<ArgumentException>(() => env.ScheduleD(-1, new Event(env)));
      Assert.Throws<ArgumentException>(() => env.Timeout(TimeSpan.FromSeconds(-1)));
    }

    [Fact]
    public void TestRemainingWorkIsFinished() {
      // the remaining work of 20s is less than half a tick
      var env = new Simulation(TimeUnit.Minute);
      var iterations = 0;
      IEnumerable<Event> Proc() {
        var remaining = TimeSpan.FromSeconds(80);
        while (remaining > TimeSpan.Zero && ++iterations < 100) {
          var start = env.Now;
          yield return env.Timeout(remaining);
          remaining -= env.Now - start;
        }
      }
      env.Process(Proc());
      env.Run();
      Assert.Equal(2, iterations);
      Assert.Equal(new SimTime(2), env.NowT);
    }

    [Fact]
    public void TestDelaysOfDefaultClockAreOnlyRounded() {
      // shorter than a tick, the results of existing models must not change
      var env = new Simulation();
      env.TimeoutD(1e-9);
      env.Run();
      Assert.Equal(SimTime.Zero, env.NowT);
    }

    [Fact]
    public void TestConversionsOfAllUnits() {
      var units = new[] { TimeUnit.Picosecond, TimeUnit.Nanosecond, TimeUnit.DateTimeTick, TimeUnit.Microsecond,
        TimeUnit.Millisecond, TimeUnit.Second, TimeUnit.Minute, TimeUnit.Hour, TimeUnit.Day };
      foreach (var tick in units) {
        foreach (var step in units.SkipWhile(x => x != tick)) {
          var env = new Simulation(tick, step);
          Assert.Equal(3.0, env.ToDouble(env.ToDuration(3.0)));
          Assert.Equal(new SimDuration(env.ToDuration(1.0).Ticks * 3), env.ToDuration(3.0));
        }
        var oneDay = new Simulation(tick);
        Assert.Equal(TimeSpan.FromDays(1), oneDay.ToTimeSpan(oneDay.ToDuration(TimeSpan.FromDays(1))));
      }
    }

    [Fact]
    public void TestRunUntilAndRunFor() {
      var env = new Simulation(TimeUnit.Nanosecond);
      env.Run(new SimDuration(10));
      env.Run(new SimDuration(10));
      Assert.Equal(new SimTime(20), env.NowT);
      env.Run(new SimTime(25));
      Assert.Equal(new SimTime(25), env.NowT);
      Assert.Throws<InvalidOperationException>(() => env.Run(new SimTime(25)));
      env.RunD(5);
      Assert.Equal(new SimTime(30), env.NowT);
      Assert.Equal(SimTime.MaxValue, env.PeekT());
      Assert.Equal(double.MaxValue, env.PeekD());
      Assert.Equal(DateTime.MaxValue, env.Peek());
      env.Timeout(new SimDuration(4));
      Assert.Equal(new SimTime(34), env.PeekT());
    }

    [Fact]
    public void TestOverflowThrows() {
      var env = new Simulation(TimeUnit.Picosecond);
      env.Run(new SimDuration(1));
      Assert.Throws<OverflowException>(() => env.Timeout(SimDuration.MaxValue));
      Assert.Throws<OverflowException>(() => env.Timeout(TimeSpan.FromDays(200)));
      Assert.Throws<OverflowException>(() => env.TimeoutD(1e30));
      Assert.Throws<OverflowException>(() => env.TimeoutD(double.NaN));
      Assert.Throws<ArgumentException>(() => env.Timeout(new SimDuration(-1)));
      Assert.Throws<ArgumentException>(() => new Simulation(default(TimeUnit)));
    }

    [Fact]
    public void TestRunsBeyondTheCalendar() {
      // resources and monitors must not depend on the calendar date
      var env = new Simulation(TimeUnit.Day);
      env.Run(new SimDuration(10000000));
      Assert.Throws<ArgumentOutOfRangeException>(() => env.Now);
      var wait = new SampleMonitor("wait");
      var res = new PreemptiveResource(env, 1) { WaitingTime = wait };
      IEnumerable<Event> Proc() {
        using (var req = res.Request()) {
          yield return req;
          yield return env.TimeoutD(5);
        }
      }
      env.Process(Proc());
      env.Process(Proc());
      env.Run();
      Assert.Equal(10000010.0, env.NowD);
      Assert.Equal(5.0, wait.Max);
    }

    [Fact]
    public void TestDefaultClockMayPassTheCalendar() {
      // the delay is accepted, only reading the calendar date fails
      var env = new Simulation();
      env.Timeout(TimeSpan.FromDays(4000000));
      Assert.Throws<ArgumentOutOfRangeException>(() => env.Peek());
      env.Run();
      Assert.Equal(4000000 * TimeSpan.TicksPerDay, env.NowT.Ticks);
      Assert.Throws<ArgumentOutOfRangeException>(() => env.Now);
    }

    [Fact]
    public void TestStatisticsWithinADateTimeTick() {
      var env = new Simulation(TimeUnit.Picosecond);
      var wait = new SampleMonitor("wait");
      var lead = new SampleMonitor("lead");
      var utilization = new TimeSeriesMonitor(env, "utilization");
      var res = new Resource(env, 1) { WaitingTime = wait, LeadTime = lead, Utilization = utilization };
      IEnumerable<Event> Proc() {
        using (var req = res.Request()) {
          yield return req;
          yield return env.TimeoutD(20);
        }
      }
      env.Process(Proc());
      env.Process(Proc());
      env.RunD(80);
      Assert.Equal(new[] { 0.0, 20.0 }, new[] { wait.Min, wait.Max });
      Assert.Equal(new[] { 20.0, 40.0 }, new[] { lead.Min, lead.Max });
      Assert.Equal(0.5, utilization.Mean);
    }

    [Fact]
    public void TestPreemptionReportsExactTime() {
      var env = new Simulation(TimeUnit.Nanosecond);
      var res = new PreemptiveResource(env, 1);
      Preempted preempted = null;
      IEnumerable<Event> Victim() {
        yield return env.TimeoutD(3);
        using (var req = res.Request(priority: 2)) {
          yield return req;
          yield return env.TimeoutD(100);
          if (env.ActiveProcess.HandleFault()) preempted = (Preempted)env.ActiveProcess.Value;
        }
      }
      IEnumerable<Event> Other() {
        yield return env.TimeoutD(8);
        using (var req = res.Request(priority: 1, preempt: true)) yield return req;
      }
      env.Process(Victim());
      env.Process(Other());
      env.Run();
      Assert.Equal(new SimTime(3), preempted.UsageSinceT);
    }

    [Fact]
    public void TestPeriodicReport() {
      var env = new Simulation(TimeUnit.Nanosecond);
      var output = new StringWriter();
      var level = new TimeSeriesMonitor(env, 1);
      Report.CreateBuilder(env).Add("Level", level, Report.Measures.Last).SetOutput(output)
        .SetTimeAPI(useDApi: true).SetSeparator(";").SetPeriodicUpdateD(10, withHeaders: false).Build();
      env.RunD(25);
      Assert.Equal(new[] { "0;1", "10;1", "20;1", "25;1" },
        output.ToString().Split(new[] { System.Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries));
      // this would otherwise report forever at the same time
      Assert.Throws<ArgumentException>(() => Report.CreateBuilder(env).SetPeriodicUpdateD(0.1));
    }

    [Fact]
    public void TestReset() {
      var env = new Simulation(TimeUnit.Nanosecond);
      env.RunD(10);
      env.Reset(1);
      Assert.Equal(SimTime.Zero, env.NowT);
      Assert.Equal(TimeUnit.Nanosecond, env.TickSize);
    }

    [Fact]
    public void TestPseudoRealtime() {
      var env = new PseudoRealtimeSimulation(TimeUnit.Millisecond);
      var clock = System.Diagnostics.Stopwatch.StartNew();
      env.TimeoutD(200);
      env.Run();
      Assert.Equal(new SimTime(200), env.NowT);
      Assert.InRange(clock.ElapsedMilliseconds, 180, 5000);
    }
  }
}
