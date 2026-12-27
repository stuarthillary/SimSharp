#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using Xunit.Abstractions;

namespace SimSharp.Tests {

  public class EnvironmentTests {
    private readonly ITestOutputHelper _testOutputHelper;
    public EnvironmentTests(ITestOutputHelper testOutputHelper)
    {
        _testOutputHelper = testOutputHelper;
    }

    private static IEnumerable<Event> AProcess(Simulation env, List<string> log) {
      while (env.Now < new DateTime(1970, 1, 1, 0, 2, 0)) {
        log.Add(env.Now.ToString("mm"));
        yield return env.Timeout(TimeSpan.FromMinutes(1));
      }
    }

    [Fact]
    public void TestEventQueueEmpty() {
      /*The simulation should stop if there are no more events, that means, no
        more active process.*/
      var log = new List<string>();
      var env = new Simulation();
      env.Process(AProcess(env, log));
      env.Run(TimeSpan.FromMinutes(10));
      Assert.True(log.SequenceEqual(new[] { "00", "01" }));
    }

    [Fact]
    public void TestRunNegativeUntil() {
      /*Test passing a negative time to run.*/
      var env = new Simulation();
      var errorThrown = false;
      try {
        env.Run(new DateTime(1969, 12, 30));
      } catch (InvalidOperationException) {
        errorThrown = true;
      }
      Assert.True(errorThrown);
    }

    [Fact]
    public void TestRunResume() {
      /* Stopped simulation can be resumed. */
      var env = new Simulation();
      var events = new List<Event>() {
        env.Timeout(TimeSpan.FromMinutes(5)),
        env.Timeout(TimeSpan.FromMinutes(10)),
        env.Timeout(TimeSpan.FromMinutes(15)),
        env.Timeout(TimeSpan.FromMinutes(20))
      };

      Assert.Equal(new DateTime(1970, 1, 1), env.Now);
      Assert.Equal(new DateTime(1970, 1, 1, 0, 5, 0), env.Peek());
      Assert.DoesNotContain(events, x => x.IsProcessed);

      env.Run(TimeSpan.FromMinutes(10));
      Assert.Equal(new DateTime(1970, 1, 1, 0, 10, 0), env.Now);
      Assert.Equal(new DateTime(1970, 1, 1, 0, 10, 0), env.Peek());
      Assert.True(events[0].IsProcessed);
      Assert.False(events[1].IsProcessed);
      Assert.False(events[2].IsProcessed);

      env.Run(TimeSpan.FromMinutes(5));
      Assert.Equal(new DateTime(1970, 1, 1, 0, 15, 0), env.Now);
      Assert.Equal(new DateTime(1970, 1, 1, 0, 15, 0), env.Peek());
      Assert.True(events[0].IsProcessed);
      Assert.True(events[1].IsProcessed);
      Assert.False(events[2].IsProcessed);

      env.Run(TimeSpan.FromMinutes(1));
      Assert.Equal(new DateTime(1970, 1, 1, 0, 16, 0), env.Now);
      Assert.Equal(new DateTime(1970, 1, 1, 0, 20, 0), env.Peek());
      Assert.True(events[0].IsProcessed);
      Assert.True(events[1].IsProcessed);
      Assert.True(events[2].IsProcessed);

      env.Run();
      Assert.Equal(new DateTime(1970, 1, 1, 0, 20, 0), env.Now);
      Assert.Equal(DateTime.MaxValue, env.Peek());
    }

    [Fact]
    public void TestRunUntilValue() {
      /* Anything that can be converted to a float is a valid until value. */
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Run(new DateTime(2014, 3, 1));
      Assert.Equal(new DateTime(2014, 3, 1), env.Now);
    }

    [Fact]
    public void TestRunWithProcessedEvent() {
      var env = new Simulation();
      var timeout = new Timeout(env, env.ToTimeSpan(1), "spam");
      var val = env.Run(timeout);
      Assert.Equal(1, env.NowD);
      Assert.Equal("spam", val);
      val = env.Run(timeout);
      Assert.Equal(1, env.NowD);
      Assert.Equal("spam", val);
    }

    [Fact]
    public void TestRunWithUntriggeredEvent() {
      Assert.Throws<InvalidOperationException>(() => {
        var env = new Simulation();
        env.Run(new Event(env));
      });
    }

    public static IEnumerable<object[]> SimulationTypes() {
      yield return new object[] { typeof(Simulation) };
      yield return new object[] { typeof(ThreadSafeSimulation) };
      yield return new object[] { typeof(PseudoRealtimeSimulation) };
    }

    // times are in milliseconds, because PseudoRealtimeSimulation runs in realtime
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    private static IEnumerable<Event> WaitLate(Simulation env, Func<Event> target, List<string> log, string name) {
      yield return env.Timeout(Ms(10)); // start waiting only after Run has been called
      yield return target();
      var result = env.ActiveProcess.HandleFault() ? "interrupted" : "resumed";
      log.Add($"{name} {result} at {(env.Now - env.StartDate).TotalMilliseconds}");
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventResumesLateWaiters(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var log = new List<string>();
      var evt = new Timeout(env, Ms(50), "spam");
      evt.AddCallback(_ => log.Add("early"));
      env.Process(WaitLate(env, () => evt, log, "A"));
      env.Process(WaitLate(env, () => evt, log, "B"));
      env.Timeout(Ms(50), priority: 1).AddCallback(_ => log.Add("same time"));

      Assert.Equal("spam", env.Run(evt));
      Assert.Equal(new[] { "early" }, log);
      Assert.False(evt.IsProcessed);
      Assert.Equal(env.StartDate + Ms(50), env.Peek());

      // the remaining callbacks come first, even before urgent events
      env.Timeout(TimeSpan.Zero, priority: -10).AddCallback(_ => log.Add("urgent"));
      env.Run();
      Assert.Equal(new[] { "early", "A resumed at 50", "B resumed at 50", "urgent", "same time" }, log);
      Assert.True(evt.IsProcessed);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventTwiceWithLateWaiter(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var log = new List<string>();
      var evt = new Timeout(env, Ms(50), "spam");
      env.Process(WaitLate(env, () => evt, log, "A"));

      Assert.Equal("spam", env.Run(evt));
      Assert.Empty(log);
      Assert.Equal("spam", env.Run(evt));
      Assert.Equal(new[] { "A resumed at 50" }, log);
      Assert.True(evt.IsProcessed);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventTriggersLateCondition(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var log = new List<string>();
      var evt = env.Timeout(Ms(50));
      env.Process(WaitLate(env, () => evt | env.Timeout(Ms(100)), log, "A"));

      env.Run(evt);
      env.Run();
      Assert.Equal(new[] { "A resumed at 50" }, log);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventInterruptLateWaiter(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var log = new List<string>();
      var evt = env.Timeout(Ms(50));
      var process = env.Process(WaitLate(env, () => evt, log, "A"));

      env.Run(evt);
      process.Interrupt();
      env.Run();
      Assert.Equal(new[] { "A interrupted at 50" }, log);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventWithoutLateWaiters(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var evt = env.Timeout(Ms(50));

      env.Run(evt);
      Assert.True(evt.IsProcessed);
      Assert.Equal(DateTime.MaxValue, env.Peek()); // nothing is scheduled again
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunEventAgainAfterStopAsyncStopsOnce(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var evt = env.Timeout(Ms(50));
      env.Timeout(Ms(20)).AddCallback(_ => env.StopAsync());
      env.Timeout(Ms(90));

      env.Run(evt);
      Assert.Equal(env.StartDate + Ms(20), env.Now);
      env.Run(evt);
      Assert.Equal(env.StartDate + Ms(50), env.Now);
      Assert.True(evt.IsProcessed);
      env.Run();
      Assert.Equal(env.StartDate + Ms(90), env.Now);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunIgnoresStopEventAfterStopAsync(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var evt = env.Timeout(Ms(50));
      env.Timeout(Ms(20)).AddCallback(_ => env.StopAsync());
      env.Timeout(Ms(90));

      env.Run(evt);
      Assert.Equal(env.StartDate + Ms(20), env.Now);
      env.Run();
      Assert.Equal(env.StartDate + Ms(90), env.Now);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunIgnoresStopEventAfterException(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var evt = env.Timeout(Ms(50));
      env.Timeout(Ms(20)).AddCallback(_ => throw new ApplicationException());
      env.Timeout(Ms(90));

      Assert.Throws<ApplicationException>(() => env.Run(evt));
      env.Run();
      Assert.Equal(env.StartDate + Ms(90), env.Now);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunIgnoresStopEventTriggeredLater(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      var evt = new Event(env);

      Assert.Throws<InvalidOperationException>(() => env.Run(evt));
      evt.Succeed();
      env.Timeout(Ms(40));
      env.Run();
      Assert.True(evt.IsProcessed);
      Assert.Equal(env.StartDate + Ms(40), env.Now);
    }

    public static IEnumerable<object[]> EarlyEndedTimedRuns() {
      foreach (var type in SimulationTypes())
        foreach (var lastEvent in new[] { 30, 90 }) // before and after the stop date
          foreach (var growQueue in new[] { false, true })
            yield return new object[] { type[0], lastEvent, growQueue };
    }

    [Theory]
    [MemberData(nameof(EarlyEndedTimedRuns))]
    public void TestRunIgnoresStopDateAfterStopAsync(Type type, int lastEvent, bool growQueue) {
      var env = (Simulation)Activator.CreateInstance(type);
      env.Timeout(Ms(20)).AddCallback(_ => env.StopAsync());
      env.Timeout(Ms(lastEvent));
      if (growQueue) env.Timeout(Ms(10)).AddCallback(_ => {
        for (var i = 0; i < 3000; i++) env.Timeout(Ms(15));
      });

      env.Run(Ms(50));
      Assert.Equal(env.StartDate + Ms(20), env.Now);
      env.Run();
      Assert.Equal(env.StartDate + Ms(lastEvent), env.Now);
    }

    [Theory]
    [MemberData(nameof(SimulationTypes))]
    public void TestRunIgnoresStopDateAfterException(Type type) {
      var env = (Simulation)Activator.CreateInstance(type);
      env.Timeout(Ms(20)).AddCallback(_ => throw new ApplicationException());
      env.Timeout(Ms(30));

      Assert.Throws<ApplicationException>(() => env.Run(Ms(50)));
      env.Run();
      Assert.Equal(env.StartDate + Ms(30), env.Now);
    }

    [Fact]
    public void TestResetDuringTimedRunWithManyEvents() {
      var env = new Simulation();
      env.Timeout(Ms(10)).AddCallback(_ => {
        for (var i = 0; i < 3000; i++) env.Timeout(Ms(5));
        env.Reset(randomSeed: 1);
        env.StopAsync();
      });
      env.Run(Ms(50));
      Assert.Equal(env.StartDate, env.Now);
      Assert.Equal(DateTime.MaxValue, env.Peek());
    }

    private class LockCheckingSimulation : ThreadSafeSimulation {
      public bool AlwaysLocked { get; private set; } = true;

      protected override EventQueueNode DoSchedule(SimTime time, Event @event, int priority = 0) {
        AlwaysLocked &= Monitor.IsEntered(_locker);
        return base.DoSchedule(time, @event, priority);
      }
    }

    [Fact]
    public void TestThreadSafeTimedRunSchedulesWithLock() {
      var env = new LockCheckingSimulation();
      env.Run(Ms(50));
      Assert.True(env.AlwaysLocked);
    }

    [Fact]
    public void TestReproducibility() {
      var env = new Simulation(randomSeed: 42);
      var proc = env.Process(ReproducibleProcess(env));
      var env2 = new Simulation(randomSeed: 42);
      var proc2 = env2.Process(ReproducibleProcess(env2));
      env.Run(); env2.Run();
      Assert.Equal((double)proc.Value, (double)proc2.Value);
      Assert.Equal(5, env.ProcessedEvents); // initialize + 3 timeouts + process events
      Assert.Equal(5, env2.ProcessedEvents);
      env.Reset(randomSeed: 13);
      proc = env.Process(ReproducibleProcess(env));
      env2 = new Simulation(randomSeed: 13);
      proc2 = env2.Process(ReproducibleProcess(env2));
      env.Run(); env2.Run();
      Assert.Equal((double)proc.Value, (double)proc2.Value);
      Assert.Equal(5, env.ProcessedEvents);
      Assert.Equal(5, env2.ProcessedEvents);
      env.Reset(randomSeed: 17);
      proc = env.Process(ReproducibleProcess(env));
      env2.Reset(randomSeed: 17);
      proc2 = env2.Process(ReproducibleProcess(env2));
      env.Run(); env2.Run();
      Assert.Equal((double)proc.Value, (double)proc2.Value);
      Assert.Equal(5, env.ProcessedEvents);
      Assert.Equal(5, env2.ProcessedEvents);
    }

    private IEnumerable<Event> ReproducibleProcess(Simulation env) {
      var t1 = env.Rand(new Uniform(1, 3));
      yield return env.TimeoutD(t1);
      var t2 = env.Rand(new Normal(3, 0.1));
      yield return env.TimeoutD(t2);
      var t3 = env.Rand(new Exponential(2));
      yield return env.TimeoutD(t3);
      env.ActiveProcess.Succeed(t1 + t2 + t3);
    }

    [Fact]
    public void EnvironmentBackwardsCompat() {
      // make sure it returns the same normal-distributed random numbers as the 3.0.11 Environment
#pragma warning disable CS0618 // Type or member is obsolete
      var env = new Environment(randomSeed: 10);
#pragma warning restore CS0618 // Type or member is obsolete
      var rndNumbers = Enumerable.Range(0, 10).Select(x => env.RandNormal(0, 1)).ToArray();
      var old = new[] { 1.439249790053017, 0.539700657754765, -0.35962836744484883,
0.37645276686883905, 0.037506631053281031, -0.92536789644140882, -0.87027850838312693,
0.65864875161591829, 0.46713487767696055, -0.37878389025311837};
      Assert.Equal(old, rndNumbers);
    }

    public static IEnumerable<object[]> AllSimulations() {
      yield return new object[] { new Simulation() };
      yield return new object[] { new ThreadSafeSimulation() };
      yield return new object[] { new PseudoRealtimeSimulation() };
      var virtualTime = new PseudoRealtimeSimulation();
      virtualTime.SetVirtualtime();
      yield return new object[] { virtualTime };
    }

    [Theory]
    [MemberData(nameof(AllSimulations))]
    public void StepWithoutEventsTest(Simulation env) {
      Assert.Throws<EmptyScheduleException>(() => env.Step());
      Assert.Equal(env.StartDate, env.Now);
      Assert.Equal(0, env.ProcessedEvents);

      // the simulation can still be used
      var timeout = env.Timeout(TimeSpan.FromMilliseconds(10));
      env.Step();
      Assert.True(timeout.IsProcessed);
      Assert.Throws<EmptyScheduleException>(() => env.Step());
      Assert.Equal(env.StartDate + TimeSpan.FromMilliseconds(10), env.Now);
      Assert.Equal(1, env.ProcessedEvents);
    }

    [Fact]
    public void PseudoRealtimeStepWithoutRunTest() {
      var env = new PseudoRealtimeSimulation();
      var immediate = env.Timeout(TimeSpan.Zero);
      var delayed = env.Timeout(TimeSpan.FromMilliseconds(50));
      env.Step();
      Assert.True(immediate.IsProcessed);
      Assert.False(delayed.IsProcessed);
      env.Step();
      Assert.True(delayed.IsProcessed);
      Assert.Equal(env.StartDate + TimeSpan.FromMilliseconds(50), env.Now);
      Assert.Equal(2, env.ProcessedEvents);
    }

    [Fact]
    public void PseudoRealtimeStepAfterStopAsyncTest() {
      var env = new PseudoRealtimeSimulation();
      env.Timeout(TimeSpan.FromMilliseconds(10)).AddCallback(_ => env.StopAsync());
      var delayed = env.Timeout(TimeSpan.FromMilliseconds(60));
      env.Run();
      Assert.False(delayed.IsProcessed);
      env.StopAsync(); // has no effect, because the simulation is not running
      env.Step();
      Assert.True(delayed.IsProcessed);
      Assert.Equal(env.StartDate + TimeSpan.FromMilliseconds(60), env.Now);

      delayed = env.Timeout(TimeSpan.FromMilliseconds(10));
      env.Run(); // may be run again
      Assert.True(delayed.IsProcessed);
    }

    [Fact]
    public void PseudoRealtimeEnvTestStopTest() {
      var sw = Stopwatch.StartNew();
      var env = new PseudoRealtimeSimulation();
      env.Run(TimeSpan.FromSeconds(1));
      sw.Stop();
      _testOutputHelper.WriteLine($"Elapsed: {sw.Elapsed} should be at or close to {TimeSpan.FromSeconds(1)}");

      sw.Restart();
      var simTime = env.Now;
      var t = Task.Run(() => env.Run(TimeSpan.FromMinutes(1)));
      Task.Delay(TimeSpan.FromMilliseconds(200)).Wait();
      env.StopAsync();
      t.Wait();
      sw.Stop();
      _testOutputHelper.WriteLine($"Elapsed: {sw.Elapsed} should be at or close to {TimeSpan.FromMilliseconds(200)}");
      Assert.True(true);
    }

    // The following tests run at a scale of 1000, where the timeout takes 10 seconds. They interrupt
    // it much earlier and only check the model time, so that they do not depend on exact timing.
    private static readonly TimeSpan LongDelay = TimeSpan.FromSeconds(10000);

    private static Task RunUntilDelayIsOngoing(PseudoRealtimeSimulation env) {
      env.SetRealtime(1000);
      var run = env.RunAsync();
      Assert.True(SpinWait.SpinUntil(() => env.Now >= env.StartDate + TimeSpan.FromSeconds(100), TimeSpan.FromSeconds(5)));
      return run;
    }

    [Fact]
    public void PseudoRealtimeScaledStopAsyncTest() {
      var env = new PseudoRealtimeSimulation();
      var timeout = env.Timeout(LongDelay);
      var run = RunUntilDelayIsOngoing(env);
      env.StopAsync();
      Assert.True(run.Wait(TimeSpan.FromSeconds(5)));
      Assert.False(timeout.IsProcessed);
      Assert.InRange(env.Now, env.StartDate + TimeSpan.FromSeconds(100), env.StartDate + LongDelay);
    }

    [Theory]
    [InlineData(true)] // the speed is changed
    [InlineData(false)] // an earlier event is added
    public void PseudoRealtimeScaledInterruptedDelayTest(bool changeScale) {
      var env = new PseudoRealtimeSimulation();
      var fired = new List<DateTime>();
      env.Timeout(LongDelay).AddCallback(_ => fired.Add(env.Now));
      var run = RunUntilDelayIsOngoing(env);
      if (changeScale) env.SetRealtime(500);
      else env.Timeout(TimeSpan.FromSeconds(8000)).AddCallback(_ => fired.Add(env.Now));
      Thread.Sleep(100);
      Assert.Empty(fired); // the remaining time is still being delayed
      Assert.True(env.Now < env.StartDate + LongDelay);

      env.SetVirtualtime(); // do not wait for the remaining time
      Assert.True(run.Wait(TimeSpan.FromSeconds(5)));
      Assert.Equal(changeScale ? 1 : 2, fired.Count);
      Assert.Equal(env.StartDate + LongDelay, fired.Last());
    }

    [Theory]
    [InlineData(2000.0)]
    [InlineData(500.0)]
    [InlineData(null)] // virtual time
    public void PseudoRealtimeNowAfterScaleChangeTest(double? scale) {
      var env = new PseudoRealtimeSimulation();
      env.Timeout(LongDelay);
      var run = RunUntilDelayIsOngoing(env);
      var sw = Stopwatch.StartNew();
      var before = env.Now;
      if (scale.HasValue) env.SetRealtime(scale.Value);
      else env.SetVirtualtime();
      var after = env.Now;
      sw.Stop();
      env.StopAsync();
      Assert.True(run.Wait(TimeSpan.FromSeconds(5)));

      Assert.True(after >= before, $"Time went back from {before} to {after}");
      if (scale.HasValue) { // in virtual time, the simulation may have finished already
        var max = before + TimeSpan.FromSeconds(sw.Elapsed.TotalSeconds * 2000 + 1);
        Assert.True(after <= max, $"Time advanced from {before} to {after}, but at most {max} was expected");
      }
    }

    [Fact]
    public void PseudoRealtimeEnvTest() {
      var delay = TimeSpan.FromSeconds(1);
      var env = new PseudoRealtimeSimulation();
      env.Process(RealtimeDelay(env, delay));
      var sw = Stopwatch.StartNew();
      env.Run();
      sw.Stop();
      var elapsed = sw.Elapsed;
      _testOutputHelper.WriteLine($"Elapsed: {elapsed} should be at or close to {delay}");
      Assert.True(true); // there's no "realtime" guarantee
    }

    private IEnumerable<Event> RealtimeDelay(Simulation env, TimeSpan delay) {
      yield return env.Timeout(delay);
    }

    [Fact]
    public void PseudoRealtimeMixedTest() {
      var rtDelay7s = TimeSpan.FromSeconds(7.0);
      var rtDelay1s = TimeSpan.FromSeconds(1.0);
      var vtDelay5s = TimeSpan.FromSeconds(5.0);
      var env = new PseudoRealtimeSimulation();

      // process 1
      env.Process(MixedTestRealtimeDelay(env, rtDelay7s, vtDelay: TimeSpan.Zero));
      // process 2
      env.Process(MixedTestRealtimeDelay(env, rtDelay1s, vtDelay5s));

      var sw = Stopwatch.StartNew();
      env.Run();
      sw.Stop();
      _testOutputHelper.WriteLine($"Elapsed: {sw.Elapsed} should be at or close to {TimeSpan.FromSeconds(2)}");
      Assert.True(true); // there's no "realtime" guarantee
    }

    private IEnumerable<Event> MixedTestRealtimeDelay(PseudoRealtimeSimulation env, TimeSpan rtDelay, TimeSpan vtDelay) {
      var sw = Stopwatch.StartNew();
      yield return env.Timeout(rtDelay);
      sw.Stop();
      Assert.True(env.Now == env.StartDate + rtDelay);
      // it's not guaranteed that we'd pass rtDelay in wall-clock time when we may switch between real and virtual time

      if (vtDelay > TimeSpan.Zero) {
        env.SetVirtualtime();

        sw.Restart();
        yield return env.Timeout(vtDelay);
        sw.Stop();
        Assert.True(env.Now == env.StartDate + rtDelay + vtDelay);
        _testOutputHelper.WriteLine($"{sw.Elapsed} should be at or close to {TimeSpan.Zero}");
        Assert.True(true);

        env.SetRealtime();
      }
    }

    [Fact]
    public async void PseudoRealtimeMultiThreadedTest() {
      var env = new PseudoRealtimeSimulation();
      using (var sync = new AutoResetEvent(false)) {
        env.Process(MultiThreadedRealtimeProcess(env, sync));
        var sw = Stopwatch.StartNew();
        await env.RunAsync();
        _testOutputHelper.WriteLine($"Elapsed: {sw.Elapsed} should be at or close to {TimeSpan.FromSeconds(3.5)}");
        Assert.True(true); // there's no "realtime" guarantee
      }
    }

    private IEnumerable<Event> MultiThreadedRealtimeProcess(PseudoRealtimeSimulation env, AutoResetEvent wh) {
      Task.Run(() => MultiThreadInteractor(env, wh));

      var simulatedDelay = TimeSpan.FromSeconds(1);
      var wallClock = Stopwatch.StartNew();
      yield return env.Timeout(simulatedDelay); // after 500ms, realtime scale is set to 0.5
      _testOutputHelper.WriteLine($"Elapsed: {wallClock.Elapsed} should be at or close to {TimeSpan.FromMilliseconds(1500)}");
      Assert.True(env.Now == env.StartDate + simulatedDelay);
      wallClock.Restart();
      yield return env.Timeout(simulatedDelay); // still runs at 0.5 scale
      _testOutputHelper.WriteLine($"Elapsed: {wallClock.Elapsed} should be at or close to {TimeSpan.FromMilliseconds(2000)}");
      Assert.True(env.Now == env.StartDate + TimeSpan.FromSeconds(2));
      wh.Set(); // SYNC1
      wallClock.Restart();
      yield return env.Timeout(simulatedDelay); // after the synchronization, realtime scale is set to 2
      _testOutputHelper.WriteLine($"Elapsed: {wallClock.Elapsed} should be at or close to {TimeSpan.FromMilliseconds(500)}");
      Assert.True(env.Now == env.StartDate + TimeSpan.FromSeconds(3));
      wh.Set(); // SYNC2
      wallClock.Restart();
      yield return env.Timeout(simulatedDelay); // after the syncrhonization, virtual time is used
      _testOutputHelper.WriteLine($"Elapsed: {wallClock.Elapsed} should be at or close to {TimeSpan.Zero}");
      Assert.True(env.Now == env.StartDate + TimeSpan.FromSeconds(4));
    }

    private void MultiThreadInteractor(PseudoRealtimeSimulation env, AutoResetEvent wh) {
      Task.Delay(500).Wait();
      env.SetRealtime(0.5);
      wh.WaitOne(); // SYNC1
      env.SetRealtime(2);
      wh.WaitOne(); // SYNC2
      env.SetVirtualtime();
    }

    [Fact]
    public async void PseudoRealtimeMultiThreadedTest2() {
      var env = new PseudoRealtimeSimulation();
      env.PseudoRealtimeProcess(AnotherMultiThreadedRealtimeProcess(env));
      var sw = Stopwatch.StartNew();
      await env.RunAsync();
      _testOutputHelper.WriteLine($"{sw.Elapsed} should be at or close to {TimeSpan.FromSeconds(1.5)}");
      Assert.True(true); // there's no "realtime" guarantee
    }

    private IEnumerable<Event> AnotherMultiThreadedRealtimeProcess(PseudoRealtimeSimulation env) {
      Task.Run(() => AnotherMultiThreadInteractor(env));
      var simulatedDelay = TimeSpan.FromSeconds(5);
      var sw = Stopwatch.StartNew();
      yield return env.Timeout(simulatedDelay);
      var elapsed = sw.Elapsed;
      _testOutputHelper.WriteLine($"{elapsed} should be at or close to {TimeSpan.FromSeconds(1)}");
    }

    private void AnotherMultiThreadInteractor(PseudoRealtimeSimulation env) {
      Task.Delay(500).Wait();
      env.Process(AProcessOnAnotherThread(env));
    }

    private IEnumerable<Event> AProcessOnAnotherThread(PseudoRealtimeSimulation env) {
      var sw = Stopwatch.StartNew();
      yield return env.Timeout(TimeSpan.FromSeconds(1));
      var elapsed = sw.Elapsed;
      _testOutputHelper.WriteLine($"{elapsed} should be at or close to {TimeSpan.FromSeconds(1)}");
      env.SetVirtualtime();
    }

    [Fact]
    public void TestSameTimeEventsStayInOrderWhenQueueGrows() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var rnd = new System.Random(1);
      var actual = new List<int>();
      var expected = new List<int>();
      // exceeds the initial queue capacity (1024) more than once
      for (var i = 0; i < 3000; i++) {
        if (rnd.Next(2) == 0) {
          var id = i;
          expected.Add(id);
          env.TimeoutD(50).AddCallback(_ => actual.Add(id));
        } else env.TimeoutD(rnd.Next(1, 50));
      }
      env.Run();
      Assert.Equal(expected, actual);
    }

    [Fact]
    public void TestPrioritiesAreKeptWhenQueueGrows() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var rnd = new System.Random(1);
      var actual = new List<int>();
      var scheduled = new List<Tuple<int, int>>();
      for (var i = 0; i < 3000; i++) {
        var id = i;
        var priority = rnd.Next(-1, 2);
        scheduled.Add(Tuple.Create(id, priority));
        var evt = new Event(env);
        evt.AddCallback(_ => actual.Add(id));
        env.Schedule(TimeSpan.FromSeconds(5), evt, priority);
      }
      env.Run();
      // OrderBy is stable, i.e. events of the same priority remain in the order in which they were scheduled
      Assert.Equal(scheduled.OrderBy(x => x.Item2).Select(x => x.Item1), actual);
    }

    [Fact]
    public void TestEventsAtStopTimeAreNotProcessedWhenQueueGrows() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var processedAtStop = 0;
      var processedBefore = 0;
      // the queue has to grow after the stop event has been scheduled
      env.TimeoutD(1).AddCallback(_ => {
        for (var i = 0; i < 3000; i++) {
          if (i % 2 == 0) env.TimeoutD(4).AddCallback(__ => processedAtStop++);
          else env.TimeoutD(3).AddCallback(__ => processedBefore++);
        }
      });
      env.RunD(5);
      Assert.Equal(5, env.NowD);
      Assert.Equal(1500, processedBefore);
      Assert.Equal(0, processedAtStop);
      env.Run();
      Assert.Equal(1500, processedAtStop);
    }

    [Fact]
    public void TestEventQueueResize() {
      var queue = new EventQueue(2);
      var time = new SimTime(10);
      var second = queue.Enqueue(time, null);
      var third = queue.Enqueue(time, null);
      queue.Resize(4);
      Assert.Equal(4, queue.MaxSize);
      Assert.Equal(2, queue.Count);
      Assert.True(queue.Contains(second));
      Assert.True(queue.Contains(third));
      var fourth = queue.Enqueue(time, null);
      var first = queue.Enqueue(new SimTime(9), null);
      Assert.Throws<ArgumentException>(() => queue.Resize(3));
      Assert.True(queue.IsValidQueue());
      Assert.Same(first, queue.Dequeue());
      Assert.Same(second, queue.Dequeue());
      Assert.Same(third, queue.Dequeue());
      Assert.Same(fourth, queue.Dequeue());
    }

    private static double[] Draw(Simulation env) => env.Rand(new Uniform(0, 1), 10).ToArray();
    private static double[] Draw(IRandom random) => new Uniform(0, 1).Sample(random, 10).ToArray();

    [Fact]
    public void TestResetKeepsCustomRandom() {
      var random = new SystemRandom(3);
      var env = new Simulation(random, new DateTime(1970, 1, 1));
      Draw(env);
      env.Reset(1);
      Assert.Equal(Draw(new SystemRandom(1)), Draw(env));

      // the simulation still uses the same instance
      random.Reinitialise(2);
      Assert.Equal(Draw(new SystemRandom(2)), Draw(env));
    }

    [Fact]
    public void TestResetSeedsDefaultRandom() {
      foreach (var env in new[] { new Simulation(), new Simulation(5), new ThreadSafeSimulation(5), new PseudoRealtimeSimulation(5) }) {
        Draw(env);
        env.Reset(1);
        Assert.Equal(Draw(new PcgRandom(1)), Draw(env));
      }
    }

    // simulations that have already processed a lot of events
    private class LongSimulation : Simulation {
      public LongSimulation() { ProcessedEvents = int.MaxValue; }
    }
    private class LongThreadSafeSimulation : ThreadSafeSimulation {
      public LongThreadSafeSimulation() { ProcessedEvents = int.MaxValue; }
    }
    private class LongPseudoRealtimeSimulation : PseudoRealtimeSimulation {
      public LongPseudoRealtimeSimulation() { ProcessedEvents = int.MaxValue; }
    }

    [Fact]
    public void TestProcessedEventsDoesNotOverflow() {
      foreach (var env in new Simulation[] { new LongSimulation(), new LongThreadSafeSimulation(), new LongPseudoRealtimeSimulation() }) {
        env.Timeout(TimeSpan.Zero);
        env.Run();
        Assert.Equal(int.MaxValue + 1L, env.ProcessedEvents);
      }
    }
  }
}
