#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using SimSharp.Processes;
using Xunit;
using static SimSharp.Distributions;

namespace SimSharp.Tests {
  public class FlowRoutingTest {
    private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    private readonly Simulation env = new Simulation(randomSeed: 1) { ThrowOnUnhandledFailure = true };
    private readonly List<string> log = new List<string>();

    private void Log(string text) => log.Add($"{(env.Now - env.StartDate).TotalMinutes}:{text}");
    private string LogText => string.Join(" ", log);

    private void At(double minutes, Action action) => env.Timeout(Minutes(minutes)).AddCallback(_ => action());

    // Uses the resource from the current time
    private void Occupy(Resource resource, double duration) {
      new Flow<string>().Attach(resource).Delay(Minutes(duration)).Start(env, "other");
    }

    #region Leaving
    [Fact]
    public void EntitiesMayContinueAfterTheTimeLimit() {
      var resource = new Resource(env);
      var work = new Flow<string>().Attach(resource).Delay(Minutes(2));
      var flow = new Flow<string>()
        .Then(new TimeLimit<string>(Minutes(3), work, new Flow<string>().Do(x => Log(x + "-gives-up"))) { ContinuesAfterwards = true })
        .Do(Log);
      flow.Start(env, "a");
      flow.Start(env, "b"); // obtains the resource at 2 and could finish at 4
      env.Run();
      Assert.Equal("2:a 3:b-gives-up 3:b", LogText);
      Assert.Equal(0, resource.InUse);
    }

    [Fact]
    public void ImpatientCustomersAreIdenticalToAHandwrittenProcess() {
      var arrival = EXP(Minutes(10));
      var patience = UNIF(Minutes(1), Minutes(3));
      var service = EXP(Minutes(12));

      List<string> Simulate(Func<Simulation, Resource, Action<int, string>, Action<int>> model) {
        var result = new List<string>();
        var simulation = new Simulation(randomSeed: 41);
        var counter = new Resource(simulation) {
          BreakOffTime = new SampleMonitor(), WaitingTime = new SampleMonitor(),
          Utilization = new TimeSeriesMonitor(simulation), QueueLength = new TimeSeriesMonitor(simulation)
        };
        var start = model(simulation, counter, (i, text) => result.Add(simulation.NowT + " " + i + " " + text));
        IEnumerable<Event> Source() {
          for (var i = 0; i < 1000; i++) {
            start(i);
            yield return simulation.Timeout(arrival);
          }
        }
        simulation.Process(Source());
        simulation.Run();
        Assert.True(((SampleMonitor)counter.BreakOffTime).Count > 100);
        result.Add(string.Join(" ", ((SampleMonitor)counter.BreakOffTime).Mean, ((SampleMonitor)counter.WaitingTime).Mean,
          ((TimeSeriesMonitor)counter.Utilization).Mean, ((TimeSeriesMonitor)counter.QueueLength).Mean));
        return result;
      }

      var expected = Simulate((simulation, counter, write) => {
        IEnumerable<Event> Customer(int i) {
          using (var req = counter.Request()) {
            yield return req | simulation.Timeout(patience);
            if (req.IsTriggered) {
              write(i, "served");
              yield return simulation.Timeout(service);
              write(i, "finished");
            } else write(i, "reneged");
          }
        }
        return i => simulation.Process(Customer(i));
      });
      var actual = Simulate((simulation, counter, write) => {
        var flow = new Flow<int>()
          .Within(patience, x => x.Attach(counter), otherwise: x => x.Do(i => write(i, "reneged")))
          .Do(i => write(i, "served")).Delay(service).Do(i => write(i, "finished"));
        return i => flow.Start(simulation, i);
      });
      Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(2, "2:gave-up")]
    [InlineData(3, "3:served")] // in case of a tie the entity is served
    [InlineData(4, "3:served")]
    public void LimitDefinesHowLongAnEntityWaits(double limit, string expected) {
      var server = new Resource(env);
      Occupy(server, 3);
      var flow = new Flow<int>().Within(Minutes(limit), x => x.Attach(server), otherwise: x => x.Do(_ => Log("gave-up"))).Do(_ => Log("served"));
      var process = flow.Start(env, 0);
      env.Run();
      Assert.Equal(expected, LogText);
      Assert.True(process.IsProcessed && process.IsOk);
      Assert.Equal(0, server.InUse);
      Assert.Empty(server.WaitingRequests);
    }

    [Fact]
    public void LimitOfZeroLimitsTheNumberOfEntities() {
      var room = new Resource(env, capacity: 2);
      var server = new Resource(env);
      var flow = new Flow<int>()
        .Within(TimeSpan.Zero, x => x.Attach(room), otherwise: x => x.Do(i => Log("rejected" + i)))
        .Attach(server).Delay(Minutes(2)).Do(i => Log("done" + i));
      for (var i = 0; i < 4; i++) flow.Start(env, i);
      At(1, () => flow.Start(env, 4));
      At(2, () => flow.Start(env, 5)); // a place becomes available at the same time
      env.Run();
      Assert.Equal("0:rejected2 0:rejected3 1:rejected4 2:done0 4:done1 6:done5", LogText);
    }

    [Fact]
    public void OnlyResourcesOfTheLimitedStepsAreReleased() {
      var a = new Resource(env);
      var b = new Resource(env);
      var c = new Resource(env);
      var d = new Resource(env);
      Occupy(d, 10);
      new Flow<int>().Attach(a).Attach(b)
        .Within(Minutes(2), x => x.Detach(a).Attach(c).Attach(d), otherwise: x => x.Do((_, context) => {
          Assert.Equal(new[] { false, true, false, false }, new[] { a, b, c, d }.Select(context.IsAttached));
          Log("released");
        }).Delay(Minutes(1)).Do(_ => Log("left")))
        .Do(_ => Log("not reached"))
        .Start(env, 0);
      env.Run();
      Assert.Equal("2:released 3:left", LogText);
      Assert.All(new[] { a, b, c, d }, x => Assert.Equal(0, x.InUse));
    }

    [Theory]
    [InlineData(5, 2, "2:inner")]
    [InlineData(2, 5, "2:outer")]
    [InlineData(2, 2, "2:outer")]
    public void LimitsCanBeNested(double outer, double inner, string expected) {
      new Flow<int>().Within(Minutes(outer), x => x
        .Within(Minutes(inner), y => y.Delay(Minutes(9)), otherwise: y => y.Do(_ => Log("inner"))),
        otherwise: x => x.Do(_ => Log("outer"))).Start(env, 0);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Theory]
    [InlineData(PreemptionPolicy.Resume)]
    [InlineData(PreemptionPolicy.Fail)]
    public void LimitIsReachedWhenAResourceIsLost(PreemptionPolicy policy) {
      var server = new PreemptiveResource(env);
      var preempting = new Flow<int>().Attach(server, x => 0, preempt: true).Delay(Minutes(2));
      // The limit has the lowest priority, thus the preemption is handled first
      var process = new Flow<int>()
        .Within(Minutes(3), x => x.Attach(server, whenPreempted: policy).Delay(Minutes(9)), otherwise: x => x.Delay(Minutes(1)).Do(_ => Log("left")))
        .Start(env, 0);
      process.AddCallback(x => x.Defuse());
      At(3, () => preempting.Start(env, 1));
      env.Run();
      Assert.Equal(policy == PreemptionPolicy.Resume, process.IsOk);
      Assert.Equal(policy == PreemptionPolicy.Resume ? "4:left" : "", LogText);
      Assert.Equal(0, server.InUse);
    }

    [Fact]
    public void LimitIsNotRelevantAfterTheSteps() {
      var process = new Flow<int>().Within(Minutes(2), x => x.Delay(Minutes(1))).Delay(Minutes(5)).Do(_ => Log("done")).Start(env, 0);
      env.Run();
      Assert.Equal("6:done", LogText);
      Assert.True(process.IsOk);
    }

    [Fact]
    public void OtherInterruptsWithinALimitFail() {
      var flow = new Flow<int>().Within(Minutes(5), x => x.Delay(Minutes(9)), otherwise: x => x.Do(_ => Log("not reached")));
      var process = flow.Start(env, 0);
      process.AddCallback(x => x.Defuse());
      At(1, () => process.Interrupt("cause"));
      env.Run();
      Assert.Equal("cause", process.Value);
      Assert.Empty(log);
    }

    [Fact]
    public void EntitiesCanLeaveAllFlows() {
      var server = new Resource(env);
      var inner = new Flow<int>().Attach(server).Delay(Minutes(1)).Leave(x => x == 1).Do(x => Log("stayed" + x));
      var flow = new Flow<int>() { LeadTime = new SampleMonitor() }.Then(inner).Do(x => Log("end" + x)).Detach(server);
      flow.Left += (x, _) => Log("left" + x);
      flow.Exited += (x, _) => Log("exited" + x);
      flow.Failed += (x, _) => Log("failed" + x);
      var processes = Enumerable.Range(0, 3).Select(x => flow.Start(env, x)).ToList();
      env.Run();
      Assert.Equal("1:stayed0 1:end0 1:exited0 2:left1 3:stayed2 3:end2 3:exited2", LogText);
      Assert.All(processes, x => Assert.True(x.IsOk));
      Assert.Equal(2, ((SampleMonitor)flow.LeadTime).Count);
      Assert.Equal(0, flow.Count + inner.Count + server.InUse);
    }

    [Fact]
    public void ReachedLimitIsNotAFailureOfTheStep() {
      var delay = new Delay<int>(Minutes(9));
      delay.Left += (_, __) => Log("left");
      delay.Failed += (_, __) => Log("failed");
      new Flow<int>().Within(Minutes(1), x => x.Then(delay)).Start(env, 0);
      env.Run();
      Assert.Equal("1:left", LogText);
    }
    #endregion

    #region Distribute and repeat
    private Flow<int> Branch(string name, double duration = 0) => new Flow<int>().Do(x => Log(name + x)).Delay(Minutes(duration));

    [Fact]
    public void RoundRobinTakesTurns() {
      var flow = new Flow<int>().Distribute(Routing.RoundRobin, Branch("a"), Branch("b"), Branch("c"));
      for (var i = 0; i < 5; i++) flow.Start(env, i);
      env.Run();
      Assert.Equal("0:a0 0:b1 0:c2 0:a3 0:b4", LogText);
    }

    [Fact]
    public void LeastBusyChoosesTheStepWithTheFewestEntities() {
      var flow = new Flow<int>().Distribute(Routing.LeastBusy, Branch("a", 10), Branch("b", 3)).Do(x => Log("-" + x));
      for (var i = 0; i < 3; i++) flow.Start(env, i);
      At(4, () => flow.Start(env, 3));
      env.Run();
      Assert.Equal("0:a0 0:b1 0:a2 3:-1 4:b3 7:-3 10:-0 10:-2", LogText);
    }

    [Fact]
    public void StepCanBeSelectedByEntity() {
      var a = Branch("a");
      var flow = new Flow<int>().Distribute(x => x % 2 == 0 ? a : null).Do(x => Log("-" + x));
      for (var i = 0; i < 3; i++) flow.Start(env, i);
      env.Run();
      Assert.Equal(new[] { "0:-0", "0:-1", "0:-2", "0:a0", "0:a2" }, log.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void StepsCanBeChosenRandomly() {
      int[] Count(Func<Step<int>[], Flow<int>> create) {
        var counts = new int[3];
        var flow = create(Enumerable.Range(0, 3).Select(i => (Step<int>)new Flow<int>().Do(_ => counts[i]++)).ToArray());
        for (var i = 0; i < 10000; i++) flow.Start(env, i);
        env.Run();
        return counts;
      }
      Assert.All(Count(x => new Flow<int>().Distribute(Routing.Random, x)), x => Assert.InRange(x, 3100, 3570));
      var weighted = Count(x => new Flow<int>().Distribute(new[] { 0.0, 3, 1 }, x));
      Assert.Equal(0, weighted[0]);
      Assert.InRange(weighted[1], 7300, 7700);
      Assert.Equal(10000, weighted.Sum());
    }

    [Fact]
    public void InvalidDistributionsAreRejected() {
      var a = Branch("a");
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(Routing.Random));
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(Routing.Random, a, null));
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(new[] { 1.0 }, a, a));
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(new[] { 1.0, -1 }, a, a));
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(new[] { 1.0, double.NaN }, a, a));
      Assert.Throws<ArgumentException>(() => new Flow<int>().Distribute(new[] { 0.0, 0 }, a, a));
    }

    [Fact]
    public void StepsAreRepeatedWhileTheConditionIsTrue() {
      var remaining = new Dictionary<string, int> { ["a"] = 2, ["b"] = 0, ["c"] = 9 };
      var flow = new Flow<string>()
        .RepeatWhile(x => remaining[x]-- > 0, x => x.Delay(Minutes(1)).Do(y => Log(y)).Leave(y => y == "c"))
        .Do(x => Log(x + "-"));
      foreach (var x in remaining.Keys.ToList()) flow.Start(env, x);
      env.Run();
      Assert.Equal("1:a 1:b 1:b- 1:c 2:a 3:a 3:a-", LogText);
    }
    #endregion

    #region Queue
    // Gets entities one after another
    private void Serve(Store<int> store, double start, double duration) {
      IEnumerable<Event> Server() {
        yield return env.Timeout(Minutes(start));
        while (true) {
          var get = store.Get();
          yield return get;
          Log("get" + get.Value);
          yield return env.Timeout(Minutes(duration));
        }
      }
      env.Process(Server());
    }

    [Fact]
    public void EntitiesWaitInTheQueueUntilTheyAreRemoved() {
      var store = new Store<int>(env, itemPolicy: QueuePolicy.Priority);
      var flow = new Flow<int>().Queue(store, priority: x => -x).Do(x => Log("-" + x));
      for (var i = 0; i < 3; i++) flow.Start(env, i);
      Serve(store, 1, 2);
      env.Run();
      Assert.Equal("1:get2 1:-2 3:get1 3:-1 5:get0 5:-0", LogText);
    }

    [Fact]
    public void EntitiesWaitUntilThereIsSpace() {
      var store = new Store<int>(env, capacity: 1);
      var flow = new Flow<int>().Queue(store).Do(x => Log("-" + x));
      for (var i = 0; i < 3; i++) flow.Start(env, i);
      Serve(store, 1, 1);
      env.Run();
      Assert.Equal("1:get0 1:-0 2:get1 2:-1 3:get2 3:-2", LogText);
    }

    [Fact]
    public void EntitiesLeaveWhenTheQueueIsFull() {
      var store = new Store<int>(env, capacity: 2);
      var flow = new Flow<int>().Queue(store, whenFull: x => x.Do(y => Log("rejected" + y))).Do(x => Log("-" + x));
      for (var i = 0; i < 4; i++) flow.Start(env, i);
      Serve(store, 1, 1);
      env.Run();
      Assert.Equal("0:rejected2 0:rejected3 1:get0 1:-0 2:get1 2:-1", LogText);
    }

    [Fact]
    public void EntitiesThatGiveUpAreRemovedFromTheQueue() {
      var store = new Store<int>(env, capacity: 2);
      // 1 is in the store when it gives up, 2 still waits for a place
      var flow = new Flow<int>()
        .Within(x => Minutes(x == 1 || x == 2 ? 1 : 100), x => x.Queue(store), otherwise: x => x.Do(y => Log("gave-up" + y)))
        .Do(x => Log("-" + x));
      for (var i = 0; i < 4; i++) flow.Start(env, i);
      At(2, () => Assert.Equal(new[] { 0, 3 }, store.StoredItems));
      Serve(store, 3, 1);
      env.Run(Minutes(50));
      Assert.Equal("1:gave-up1 1:gave-up2 3:get0 3:-0 4:get3 4:-3", LogText);
      Assert.Empty(store.WaitingPuts);
      Assert.Single(store.WaitingGets); // only the server
    }

    [Fact]
    public void EqualEntitiesAreDistinguishedInTheQueue() {
      var store = new Store<int>(env);
      var patient = new Flow<int>().Queue(store).Do(_ => Log("served"));
      var impatient = new Flow<int>().Within(Minutes(1), x => x.Then(patient), otherwise: x => x.Do(_ => Log("gave-up")));
      patient.Start(env, 7); // is removed instead of the second one, which looks the same
      impatient.Start(env, 7);
      Serve(store, 2, 1);
      env.Run();
      Assert.Equal("1:gave-up 2:get7 2:served", LogText);
    }

    [Fact]
    public void FlowsCanShareAQueue() {
      var store = new Store<int>(env);
      store.LeadTime = new SampleMonitor();
      var patient = new Flow<int>().Queue(store).Do(x => Log("served" + x));
      var impatient = new Flow<int>().Within(Minutes(1), x => x.Queue(store), otherwise: x => x.Do(y => Log("gave-up" + y)));
      patient.Start(env, 7); // looks the same as the one that gives up
      patient.Start(env, 8);
      impatient.Start(env, 7);
      Serve(store, 2, 1);
      env.Run();
      Assert.Equal("1:gave-up7 2:get8 2:served8 3:get7 3:served7", LogText);
      // Those that give up are included in the statistics of the store
      Assert.Equal(3, ((SampleMonitor)store.LeadTime).Count);
    }

    [Fact]
    public void ResourceCanBeLostWhileInTheQueue() {
      var store = new Store<int>(env);
      var server = new PreemptiveResource(env);
      new Flow<int>().Attach(server, whenPreempted: PreemptionPolicy.Resume).Queue(store).Do(x => Log("-" + x)).Start(env, 0);
      At(1, () => new Flow<int>().Attach(server, x => 0, preempt: true).Delay(Minutes(4)).Start(env, 1));
      Serve(store, 3, 1);
      env.Run();
      Assert.Equal("3:get0 5:-0", LogText);
    }
    #endregion
  }
}
