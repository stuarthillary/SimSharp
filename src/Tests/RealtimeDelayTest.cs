#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace SimSharp.Tests {
  public class RealtimeDelayTest {
    private static readonly TimeSpan Timelimit = TimeSpan.FromSeconds(30);

    private class ObservableSimulation : PseudoRealtimeSimulation {
      public CancellationTokenSource DelayControl => _rtDelayCtrl;

      public async Task<CancellationTokenSource> WaitForDelay(Task run) {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Timelimit && !run.IsCompleted) {
          var control = DelayControl;
          if (control != null) return control;
          await Task.Delay(1);
        }
        if (run.IsCompleted) await run; // throws the exception if it failed
        throw new InvalidOperationException("There was no delay.");
      }
    }

    private static async Task<object> Finish(Task<object> run) {
      Assert.Same(run, await Task.WhenAny(run, Task.Delay(Timelimit)));
      return await run;
    }

    [Fact]
    public async Task TestDelayControlIsDisposed() {
      var env = new ObservableSimulation();
      env.TimeoutD(0.3);
      var run = env.RunAsync();
      var control = await env.WaitForDelay(run);
      await Finish(run);
      Assert.Throws<ObjectDisposedException>(() => control.Token);
      Assert.Null(env.DelayControl);
    }

    [Fact]
    public async Task TestDelayControlIsDisposedWhenCanceled() {
      var env = new ObservableSimulation();
      env.Timeout(TimeSpan.FromHours(1));
      var run = env.RunAsync();
      var control = await env.WaitForDelay(run);
      env.SetVirtualtime();
      await Finish(run);
      Assert.Throws<ObjectDisposedException>(() => control.Token);
      Assert.Null(env.DelayControl);
      Assert.Equal(3600, env.NowD);
    }

    [Fact]
    public void TestControlSpeedBetweenDelays() {
      // there is no delay that could be canceled
      var env = new PseudoRealtimeSimulation();
      env.TimeoutD(0.01);
      env.Run();
      env.SetRealtime(100);
      env.TimeoutD(2);
      env.TimeoutD(1); // scheduled before the first event in the queue
      env.Run();
      env.SetVirtualtime();
      env.TimeoutD(1000);
      env.Run();
      Assert.Equal(1002.01, env.NowD, 6);
    }

    [Fact]
    public async Task TestControlSpeedConcurrently() {
      var env = new PseudoRealtimeSimulation();
      env.SetRealtime(1000);
      IEnumerable<Event> Proc() {
        for (var i = 0; i < 100; i++) yield return env.TimeoutD(i % 5);
      }
      env.Process(Proc());
      var run = env.RunAsync();
      var control = Task.Run(() => {
        for (var i = 0; !run.IsCompleted; i++) {
          env.SetRealtime(1000 + i % 2);
          if (i % 100 == 0) env.Timeout(TimeSpan.Zero);
          if (i % 1000 == 0) Thread.Sleep(1);
        }
      });
      await Finish(run);
      await control;
      Assert.True(env.NowD >= 200 - 1e-6);
    }

    [Fact]
    public async Task TestLongDelay() {
      var env = new ObservableSimulation();
      env.Timeout(TimeSpan.FromDays(60));
      var run = env.RunAsync();
      await env.WaitForDelay(run);
      await Task.Delay(50);
      Assert.False(run.IsCompleted);
      env.SetVirtualtime();
      await Finish(run);
      Assert.Equal(new DateTime(1970, 1, 1).AddDays(60), env.Now);
    }

    [Fact]
    public async Task TestStopDuringLongDelay() {
      var env = new ObservableSimulation();
      env.Timeout(TimeSpan.FromDays(60));
      var run = env.RunAsync();
      await env.WaitForDelay(run);
      env.StopAsync();
      await Finish(run);
      Assert.True(env.Now < new DateTime(1970, 1, 2));
      Assert.Equal(new DateTime(1970, 1, 1).AddDays(60), env.Peek());
    }

    [Fact]
    public void TestDelayInSeveralParts() {
      var env = new PseudoRealtimeSimulation();
      typeof(PseudoRealtimeSimulation).GetField("_maxTimerDelay", BindingFlags.Instance | BindingFlags.NonPublic)
        .SetValue(env, TimeSpan.FromMilliseconds(30));
      env.TimeoutD(0.4);
      var clock = Stopwatch.StartNew();
      env.Run();
      Assert.InRange(clock.ElapsedMilliseconds, 370, 10000);
      Assert.Equal(0.4, env.NowD, 10);
      Assert.Equal(1, env.ProcessedEvents);
    }
  }
}
