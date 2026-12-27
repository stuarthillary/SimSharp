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

  public class ConditionTest {
    [Fact]
    public void TestOperatorAnd() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestOperatorAndProc(env));
      env.Run();
    }
    private IEnumerable<Event> TestOperatorAndProc(Simulation env) {
      var timeout = new List<Event>();
      for (int i = 0; i < 3; i++)
        timeout.Add(env.Timeout(TimeSpan.FromSeconds(i)));

      yield return timeout[0] & timeout[1] & timeout[2];

      Assert.True(timeout.All(t => t.IsProcessed));
    }

    [Fact]
    public void TestOperatorOr() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestOperatorOrProc(env));
      env.Run();
    }
    private IEnumerable<Event> TestOperatorOrProc(Simulation env) {
      var timeout = new List<Event>();
      for (int i = 0; i < 3; i++)
        timeout.Add(env.Timeout(TimeSpan.FromSeconds(i)));

      yield return timeout[0] | timeout[1] | timeout[2];

      Assert.True(timeout[0].IsProcessed);
      Assert.False(timeout[1].IsProcessed);
      Assert.False(timeout[2].IsProcessed);
    }

    [Fact]
    public void TestOperatorNestedAnd() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestOperatorNestedAndProc(env));
      env.Run();
    }
    private IEnumerable<Event> TestOperatorNestedAndProc(Simulation env) {
      var timeout = new List<Event>();
      for (int i = 0; i < 3; i++)
        timeout.Add(env.Timeout(TimeSpan.FromSeconds(i)));

      yield return (timeout[0] & timeout[2]) | timeout[1];

      Assert.True(timeout[0].IsProcessed);
      Assert.True(timeout[1].IsProcessed);
      Assert.False(timeout[2].IsProcessed);
    }

    [Fact]
    public void TestOperatorNestedOr() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestOperatorNestedOrProc(env));
      env.Run();
    }
    private IEnumerable<Event> TestOperatorNestedOrProc(Simulation env) {
      var timeout = new List<Event>();
      for (int i = 0; i < 3; i++)
        timeout.Add(env.Timeout(TimeSpan.FromSeconds(i)));

      yield return (timeout[0] | timeout[1]) & timeout[2];

      Assert.True(timeout[0].IsProcessed);
      Assert.True(timeout[1].IsProcessed);
      Assert.True(timeout[2].IsProcessed);

      timeout = new List<Event>();
      for (int i = 0; i < 3; i++)
        timeout.Add(env.Timeout(TimeSpan.FromSeconds(i)));

      yield return (timeout[0] | timeout[2]) & timeout[1];

      Assert.True(timeout[0].IsProcessed);
      Assert.True(timeout[1].IsProcessed);
      Assert.False(timeout[2].IsProcessed);
    }

    [Fact]
    public void TestConditionWithError() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestConditionWithError_Process(env));
      env.Run();
    }
    private IEnumerable<Event> TestConditionWithError_Process(Simulation env) {
      var proc = env.Process(TestConditionWithError_Explode(env, TimeSpan.FromSeconds(0)));

      yield return proc | env.Timeout(TimeSpan.FromSeconds(1));

      Assert.True(!proc.IsOk);
      Assert.Equal("Onoes, failed after 0 delay!", proc.Value);
      env.ActiveProcess.HandleFault();
    }
    private IEnumerable<Event> TestConditionWithError_Explode(Simulation env, TimeSpan delay) {
      var timeout = env.Timeout(delay);
      yield return timeout;
      env.ActiveProcess.Fail(string.Format("Onoes, failed after {0} delay!", delay.Ticks));
    }

    [Fact]
    public void TestConditionWithUncaughtError() {
      var env = new Simulation(new DateTime(2014, 1, 1));
      env.Process(TestConditionWithUncaughtError_Process(env));
      Assert.Throws<InvalidOperationException>(() => env.Run());
      Assert.Equal(new DateTime(2014, 1, 3), env.Now);
    }

    private IEnumerable<Event> TestConditionWithUncaughtError_Process(Simulation env) {
      yield return env.Timeout(TimeSpan.FromDays(1)) | env.Process(TestConditionWithUncaughtError_Explode(env, 2));
    }

    private IEnumerable<Event> TestConditionWithUncaughtError_Explode(Simulation env, int delay) {
      yield return env.Timeout(TimeSpan.FromDays(delay));
      env.ActiveProcess.Fail();
    }

    [Fact]
    public void TestAndConditionBlocked() {
      var env = new Simulation();
      env.Process(TestAndConditionBlockedProcess(env));
      env.RunD(5);
      Assert.Equal(5, env.NowD);
    }

    private IEnumerable<Event> TestAndConditionBlockedProcess(Simulation env) {
      var t1 = env.TimeoutD(1);
      var e = new Event(env);
      yield return t1;
      yield return t1 & e;
      throw new NotImplementedException("Process should not recover");
    }

    [Fact]
    public void TestOperatorAndBlocked() {
      var env = new Simulation();
      env.Process(TestOperatorAndBlockedProcess(env));
      env.Run();
    }

    private IEnumerable<Event> TestOperatorAndBlockedProcess(Simulation env) {
      var timeout = env.TimeoutD(1);
      var @event = new Event(env);
      yield return env.TimeoutD(1);
      var condition = timeout & @event;
      Assert.False(condition.IsTriggered);
    }

    [Fact]
    public void TestAllOfGenerator() {
      var env = new Simulation();
      env.Process(TestAllOfGeneratorProcess(env));
      env.Run();
    }

    private IEnumerable<Event> TestAllOfGeneratorProcess(Simulation env) {
      var events = Enumerable.Range(0, 10).Select(x => new Timeout(env, env.ToTimeSpan(x), x));
      var allOf = new AllOf(env, events);
      yield return allOf;
      Assert.True(Enumerable.Range(0, 10).SequenceEqual(allOf.Value.Values.OfType<int>()));
      Assert.Equal(9, env.NowD);
    }

    [Fact]
    public void TestAllOfEmptyList() {
      var env = new Simulation();
      var evt = new AllOf(env, Enumerable.Empty<Event>());
      Assert.True(evt.IsTriggered);
      Assert.False(evt.IsProcessed);
      env.Run(evt);
      Assert.True(evt.IsProcessed);
      Assert.Equal(0, env.NowD);
    }

    [Fact]
    public void TestAnyOfEmptyList() {
      var env = new Simulation();
      var evt = new AnyOf(env, Enumerable.Empty<Event>());
      Assert.True(evt.IsTriggered);
      Assert.False(evt.IsProcessed);
      env.Run(evt);
      Assert.True(evt.IsProcessed);
      Assert.Equal(0, env.NowD);
    }

    private class ObservableEvent : Event {
      public int Callbacks { get { return CallbackList.Count; } }
      public ObservableEvent(Simulation env) : base(env) { }
    }

    private static IEnumerable<Event> WaitForAll(IEnumerable<Func<Event>> events) {
      foreach (var e in events) yield return e();
    }

    [Theory]
    [InlineData("a | t")]
    [InlineData("a | b | t")]
    [InlineData("a & b | t")]
    [InlineData("(a | b) & a | t")]
    public void TestConditionsDoNotAccumulateCallbacks(string condition) {
      var env = new Simulation();
      var a = new ObservableEvent(env);
      var b = new ObservableEvent(env);
      env.Process(WaitForAll(Enumerable.Range(0, 100).Select(_ => new Func<Event>(() => {
        var t = env.TimeoutD(1);
        switch (condition) {
          case "a | t": return a | t;
          case "a | b | t": return a | b | t;
          case "a & b | t": return a & b | t;
          default: return (a | b) & a | t;
        }
      }))));
      env.Run();
      Assert.Equal(100, env.NowD);
      // a single callback remains to recognize a failure
      Assert.InRange(a.Callbacks, 0, 1);
      Assert.InRange(b.Callbacks, 0, 1);
    }

    [Fact]
    public void TestRunUntilConditionDoesNotAccumulateCallbacks() {
      var env = new Simulation();
      var a = new ObservableEvent(env);
      for (var i = 0; i < 10; i++) env.Run(a | env.TimeoutD(1));
      Assert.Equal(10, env.NowD);
      Assert.InRange(a.Callbacks, 0, 1);
    }

    [Fact]
    public void TestNestedConditionIsReused() {
      var env = new Simulation();
      var both = env.TimeoutD(1.5) & env.TimeoutD(2.5);
      var time = 0.0;
      env.Process(WaitForAll(new Func<Event>[] {
        () => both | env.TimeoutD(1),
        () => both | env.TimeoutD(1),
        () => both | env.TimeoutD(10),
        () => { time = env.NowD; return env.TimeoutD(0); }
      }));
      env.Run();
      Assert.Equal(2.5, time);
      Assert.Equal(2, both.Value.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestNestedConditionResumesWhenAwaited(bool nested) {
      var env = new Simulation();
      var both = env.TimeoutD(2) & env.TimeoutD(3);
      var time = 0.0;
      env.Process(WaitForAll(new Func<Event>[] {
        () => both | env.TimeoutD(1),
        () => env.TimeoutD(4), // both events are processed in the meantime
        () => nested ? both | env.TimeoutD(10) : both,
        () => { time = env.NowD; return env.TimeoutD(0); }
      }));
      env.Run();
      Assert.Equal(5, time);
      Assert.Equal(2, both.Value.Count);
    }

    [Fact]
    public void TestNestedConditionStaysActiveForOthers() {
      var env = new Simulation();
      var both = env.TimeoutD(2) & env.TimeoutD(3);
      var time = 0.0;
      env.Process(WaitForAll(new Func<Event>[] { () => both | env.TimeoutD(1) }));
      both.AddCallback(_ => time = env.NowD);
      env.Run();
      Assert.Equal(3, time);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TestFailureAfterConditionIsReported(bool nested) {
      var env = new Simulation();
      var a = new Event(env);
      env.Process(WaitForAll(new Func<Event>[] { () => nested ? a | new Event(env) | env.TimeoutD(1) : a | env.TimeoutD(1) }));
      env.TimeoutD(5).AddCallback(_ => a.Fail());
      Assert.Throws<InvalidOperationException>(() => env.Run());
      Assert.Equal(5, env.NowD);
    }

    public static IEnumerable<object[]> ConditionsWithDuplicates() {
      var conditions = new Dictionary<string, Func<Simulation, Event, Event, Condition>> {
        { "(a | b) & a", (env, a, b) => (a | b) & a },
        { "a & (a | b)", (env, a, b) => a & (a | b) },
        { "(a | b) & (a | b)", (env, a, b) => (a | b) & (a | b) },
        { "((a | b) | b) & a", (env, a, b) => ((a | b) | b) & a },
        { "a & (((a | b) | b) | b)", (env, a, b) => a & (((a | b) | b) | b) },
        { "x & x with x = a | b", (env, a, b) => { var x = a | b; return x & x; } },
        { "a & a", (env, a, b) => a & a },
        { "a | a", (env, a, b) => a | a },
        { "AllOf(a, a, a)", (env, a, b) => new AllOf(env, a, a, a) }
      };
      foreach (var c in conditions)
        foreach (var isProcessed in new[] { false, true })
          yield return new object[] { c.Key, c.Value, isProcessed };
    }

    [Theory]
    [MemberData(nameof(ConditionsWithDuplicates))]
    public void TestDuplicateEvents(string name, Func<Simulation, Event, Event, Condition> create, bool isProcessed) {
      var env = new Simulation();
      var a = env.Timeout(TimeSpan.FromSeconds(1));
      var b = env.TimeoutD(2);
      if (isProcessed) env.RunD(1.5);
      var condition = create(env, a, b);
      var time = 0.0;
      condition.AddCallback(_ => time = env.NowD);
      env.Run();
      Assert.True(condition.IsOk, name);
      Assert.Equal(isProcessed ? 1.5 : 1, time);
      Assert.Equal(new object[] { a }, condition.Value.Keys.Cast<object>());
    }

    [Theory]
    [MemberData(nameof(ConditionsWithDuplicates))]
    public void TestDuplicateEventsFail(string name, Func<Simulation, Event, Event, Condition> create, bool isProcessed) {
      var env = new Simulation();
      var a = new Event(env);
      var b = env.TimeoutD(2);
      env.TimeoutD(1).AddCallback(_ => a.Fail("cause"));
      if (isProcessed) a.Defuse(); // nothing is waiting for it when it fails
      if (isProcessed) env.RunD(1.5);
      var condition = create(env, a, b);
      var failures = new List<object>();
      IEnumerable<Event> Proc() {
        yield return condition;
        if (env.ActiveProcess.HandleFault()) failures.Add(env.ActiveProcess.Value);
      }
      env.Process(Proc());
      env.Run();
      Assert.False(condition.IsOk, name);
      Assert.Equal(new object[] { "cause" }, failures);
    }

    [Fact]
    public void TestDuplicateEventsKeepOrderOfValues() {
      var env = new Simulation();
      var a = env.TimeoutD(1);
      var b = env.TimeoutD(2);
      var condition = (b & a) & (a & b);
      env.Run();
      Assert.Equal(new object[] { b, a }, condition.Value.Keys.Cast<object>());
    }

    [Fact]
    public void TestDuplicateEventsAfterResume() {
      var env = new Simulation();
      var a = env.TimeoutD(1);
      var condition = new AllOf(env, a, a);
      var time = 0.0;
      env.Process(WaitForAll(new Func<Event>[] { () => condition | env.TimeoutD(0.5) }));
      env.TimeoutD(0.7).AddCallback(_ => condition.AddCallback(__ => time = env.NowD));
      env.Run();
      Assert.Equal(1, time);
      Assert.Equal(new object[] { a }, condition.Value.Keys.Cast<object>());
    }

    [Fact]
    public void TestAnotherFailureIsStillReported() {
      // both fail at the same time, but only the failure of a is passed on
      var env = new Simulation();
      var a = new Event(env);
      var b = new Event(env);
      var condition = a & a & b;
      env.TimeoutD(1).AddCallback(_ => { a.Fail(); b.Fail(); });
      Assert.Throws<InvalidOperationException>(() => env.Run());
    }
  }
}
