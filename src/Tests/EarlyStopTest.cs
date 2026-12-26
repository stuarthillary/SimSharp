#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SimSharp.Tests {
  /// <summary>
  /// Tests stopping a run that was requested, but which has not started yet.
  /// </summary>
  public class EarlyStopTest {
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The run only starts when the gate is opened, as if the thread was started late.
    /// </summary>
    private class LateSimulation : ThreadSafeSimulation {
      public ManualResetEventSlim Gate { get; } = new ManualResetEventSlim();
      public override object Run(Event stopEvent = null) {
        Gate.Wait(MaxWait);
        return base.Run(stopEvent);
      }
    }

    private class LateRealtimeSimulation : PseudoRealtimeSimulation {
      public ManualResetEventSlim Gate { get; } = new ManualResetEventSlim();
      public override object Run(Event stopEvent = null) {
        Gate.Wait(MaxWait);
        return base.Run(stopEvent);
      }
    }

    private static (ThreadSafeSimulation, ManualResetEventSlim) Create(bool realtime) {
      if (realtime) {
        var rt = new LateRealtimeSimulation();
        return (rt, rt.Gate);
      }
      var env = new LateSimulation();
      return (env, env.Gate);
    }

    [Theory]
    [InlineData(false, "none")]
    [InlineData(false, "date")]
    [InlineData(false, "duration")]
    [InlineData(false, "event")]
    [InlineData(true, "none")]
    [InlineData(true, "date")]
    [InlineData(true, "duration")]
    [InlineData(true, "event")]
    public async Task TestStopBeforeRunHasStarted(bool realtime, string until) {
      var (env, gate) = Create(realtime);
      var timeout = env.Timeout(TimeSpan.FromMilliseconds(10));
      var ms20 = TimeSpan.FromMilliseconds(20);
      var run = until == "date" ? env.RunAsync(env.StartDate + ms20)
        : until == "duration" ? env.RunAsync(ms20)
        : env.RunAsync(until == "event" ? timeout : null);
      env.StopAsync();
      gate.Set();
      await run;
      Assert.False(timeout.IsProcessed);
      Assert.Equal(env.StartDate, env.Now);

      // the next run is not stopped, neither by the request nor by the date or event of the first run
      env.Timeout(TimeSpan.FromMilliseconds(30));
      await env.RunAsync();
      Assert.True(timeout.IsProcessed);
      Assert.Equal(env.StartDate + TimeSpan.FromMilliseconds(30), env.Now);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TestStopWithoutRunHasNoEffect(bool realtime) {
      var (env, gate) = Create(realtime);
      gate.Set();
      var timeout = env.Timeout(TimeSpan.FromMilliseconds(10));
      env.StopAsync();
      await env.RunAsync();
      Assert.True(timeout.IsProcessed);

      var second = env.Timeout(TimeSpan.FromMilliseconds(10));
      env.StopAsync();
      env.Run();
      Assert.True(second.IsProcessed);
    }

    [Fact]
    public async Task TestStopOfInvalidRunDoesNotAffectLaterRun() {
      var env = new ThreadSafeSimulation();
      var timeout = env.Timeout(TimeSpan.FromSeconds(1));
      var run = env.RunAsync(env.StartDate); // the end date has to be in the future
      env.StopAsync();
      await Assert.ThrowsAsync<InvalidOperationException>(() => run);
      env.Run();
      Assert.True(timeout.IsProcessed);
    }
  }
}
