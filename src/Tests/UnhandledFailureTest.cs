#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using Xunit;

namespace SimSharp.Tests {
  public class UnhandledFailureTest {
    public static IEnumerable<object[]> Environments() {
      yield return new object[] { new Simulation() { ThrowOnUnhandledFailure = true } };
      yield return new object[] { new ThreadSafeSimulation() { ThrowOnUnhandledFailure = true } };
      yield return new object[] { new PseudoRealtimeSimulation() { ThrowOnUnhandledFailure = true } };
    }

    private static IEnumerable<Event> FailingProcess(Simulation env, object cause = null) {
      yield return env.TimeoutD(0.01);
      env.ActiveProcess.Fail(cause);
    }

    private static IEnumerable<Event> WaitingProcess(Simulation env, Event @event, bool handle, Action onHandled = null) {
      yield return @event;
      if (!handle) yield break;
      if (env.ActiveProcess.HandleFault()) onHandled?.Invoke();
      yield return env.TimeoutD(0.01);
    }

    [Fact]
    public void TestIgnoredByDefault() {
      var env = new Simulation();
      Assert.False(env.ThrowOnUnhandledFailure);
      new Event(env).Fail();
      env.Process(FailingProcess(env));
      env.Run();
      Assert.Equal("cause", env.Run(env.Process(FailingProcess(env, "cause"))));
    }

    [Theory]
    [MemberData(nameof(Environments))]
    public void TestEventFails(Simulation env) {
      var cause = new ArgumentException("cause");
      var evt = new Event(env);
      evt.Fail(cause);
      var other = env.TimeoutD(0.01);
      var ex = Assert.Throws<UnhandledFailureException>(() => env.Run());
      Assert.Same(evt, ex.FailedEvent);
      Assert.Same(cause, ex.InnerException);
      Assert.True(evt.IsProcessed);
      env.Run(); // may be continued
      Assert.True(other.IsProcessed);
    }

    [Theory]
    [MemberData(nameof(Environments))]
    public void TestProcessFails(Simulation env) {
      var process = env.Process(FailingProcess(env, "cause"));
      var ex = Assert.Throws<UnhandledFailureException>(() => env.Run());
      Assert.Same(process, ex.FailedEvent);
      Assert.Contains("cause", ex.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestWaitingProcess(bool handle) {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var handled = false;
      var waiting = env.Process(WaitingProcess(env, env.Process(FailingProcess(env)), handle, () => handled = true));
      if (handle) env.Run();
      else Assert.Same(waiting, Assert.Throws<UnhandledFailureException>(() => env.Run()).FailedEvent);
      Assert.Equal(handle, handled);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestCondition(bool handle) {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var condition = env.Process(FailingProcess(env)) & env.TimeoutD(5);
      if (handle) {
        env.Process(WaitingProcess(env, condition, true));
        env.Run();
      } else Assert.Same(condition, Assert.Throws<UnhandledFailureException>(() => env.Run()).FailedEvent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestCallback(bool defuse) {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var process = env.Process(FailingProcess(env));
      process.AddCallback(e => { if (defuse) e.Defuse(); });
      if (defuse) env.Run();
      else Assert.Throws<UnhandledFailureException>(() => env.Run());
      Assert.Equal(defuse, process.IsDefused);
    }

    [Fact]
    public void TestTriggeredEventTakesOverFailure() {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var target = new Event(env);
      env.Process(FailingProcess(env)).AddCallback(e => target.Trigger(e));
      Assert.Same(target, Assert.Throws<UnhandledFailureException>(() => env.Run()).FailedEvent);
      env.Run();
    }

    [Theory]
    [MemberData(nameof(Environments))]
    public void TestRunUntilEventFails(Simulation env) {
      var process = env.Process(FailingProcess(env, "cause"));
      Assert.Same(process, Assert.Throws<UnhandledFailureException>(() => env.Run(process)).FailedEvent);
      env.Run(); // is not reported again
    }

    [Fact]
    public void TestRunUntilEventFailsKeepsWaitingProcesses() {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var evt = new Event(env);
      var handled = false;
      env.TimeoutD(1).AddCallback(_ => env.Process(WaitingProcess(env, evt, true, () => handled = true)));
      env.TimeoutD(2).AddCallback(_ => evt.Fail());
      Assert.Throws<UnhandledFailureException>(() => env.Run(evt));
      Assert.False(handled);
      env.Run();
      Assert.True(handled);
    }

    [Fact]
    public void TestRunUntilEventFailsIsReportedOnce() {
      var env = new Simulation() { ThrowOnUnhandledFailure = true };
      var evt = new Event(env);
      var called = false;
      // is called after the simulation was stopped and does not handle the failure
      env.TimeoutD(1).AddCallback(_ => evt.AddCallback(__ => called = true));
      env.TimeoutD(2).AddCallback(_ => evt.Fail());
      Assert.Throws<UnhandledFailureException>(() => env.Run(evt));
      Assert.False(called);
      env.Run();
      Assert.True(called);
    }

    [Theory]
    [MemberData(nameof(Environments))]
    public void TestTimedRunsAndInterruptsAreNoFailures(Simulation env) {
      var evt = new Event(env);
      var handled = 0;
      var process = env.Process(WaitingProcess(env, evt, true, () => handled++));
      env.TimeoutD(0.01).AddCallback(_ => process.Interrupt());
      env.RunD(0.02);
      Assert.Equal(1, handled);

      // the second interrupt is delivered after the process has ended
      process = env.Process(WaitingProcess(env, evt, true, () => env.ActiveProcess.Succeed()));
      env.TimeoutD(0.01).AddCallback(_ => { process.Interrupt(); process.Interrupt(); });
      env.RunD(0.05);
      Assert.True(process.IsProcessed);
      Assert.True(process.IsOk);
    }
  }
}
