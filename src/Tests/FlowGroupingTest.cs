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
  public class FlowGroupingTest {
    private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);

    private readonly Simulation env = new Simulation(randomSeed: 1) { ThrowOnUnhandledFailure = true };
    private readonly List<string> log = new List<string>();

    private void Log(string text) => log.Add($"{(env.Now - env.StartDate).TotalMinutes}:{text}");
    private string LogText => string.Join(" ", log);

    private void At(double minutes, Action action) => env.Timeout(Minutes(minutes)).AddCallback(_ => action());

    private void PreemptAt(PreemptiveResource resource, double start, double duration) {
      At(start, () => new Flow<int>().Attach(resource, x => 0, preempt: true).Delay(Minutes(duration)).Start(env, 0));
    }

    private static string Join<T>(IEnumerable<T> items) => string.Join("+", items);

    #region Batches
    [Fact]
    public void BatchMovesAsASingleEntity() {
      var oven = new Resource(env);
      var flow = new Flow<int>()
        .InBatches(2, x => x.Attach(oven).Do(b => Log("bake" + Join(b))).Delay(Minutes(10)).Detach(oven))
        .Do(x => Log("done" + x));
      for (var i = 0; i < 5; i++) {
        var id = i;
        At(i, () => flow.Start(env, id));
      }
      env.Run();
      // 4 waits for another entity. The next batch obtains the oven before the members of the previous one continue.
      Assert.Equal("1:bake0+1 11:bake2+3 11:done0 11:done1 21:done2 21:done3", LogText);
      Assert.Equal(1, flow.Count);
    }

    [Fact]
    public void IncompleteBatchStartsAfterSomeTime() {
      var flow = new Flow<int>().InBatches(3, Minutes(5), x => x.Do(b => Log(Join(b))));
      foreach (var x in new[] { 1, 6, 7, 8, 9 }) At(x, () => flow.Start(env, x)); // 6 arrives just in time
      env.Run();
      Assert.Equal("6:1+6 9:7+8+9", LogText);
    }

    [Fact]
    public void WaitingTimeStartsWithTheFirstEntityOfABatch() {
      var flow = new Flow<int>().InBatches(2, Minutes(5), x => x.Do(b => Log(Join(b))));
      Process first = null;
      At(0, () => { first = flow.Start(env, 0); first.AddCallback(x => x.Defuse()); });
      At(3, () => first.Interrupt()); // nobody is left
      At(4, () => flow.Start(env, 4));
      env.Run();
      Assert.Equal("9:4", LogText);
    }

    [Fact]
    public void MembersKeepTheirResources() {
      var cart = new Resource(env, capacity: 2);
      var oven = new Resource(env);
      var flow = new Flow<int>().Attach(cart)
        .InBatches(2, x => x.Attach(oven).Delay(Minutes(1)).Do(_ => Log(cart.InUse + "," + oven.InUse)))
        .Do((_, context) => Log(cart.InUse + "," + oven.InUse + "," + context.IsAttached(cart) + "," + context.IsAttached(oven)));
      flow.Start(env, 0);
      flow.Start(env, 1);
      env.Run();
      Assert.Equal("1:2,1 1:2,0,True,False 1:1,0,True,False", LogText);
    }

    [Fact]
    public void InterruptedMemberDropsOutOfAFormingBatch() {
      var flow = new Flow<int>().InBatches(2, x => x.Do(b => Log(Join(b))));
      var process = flow.Start(env, 0);
      process.AddCallback(x => x.Defuse());
      At(1, () => process.Interrupt());
      At(2, () => flow.Start(env, 1));
      At(3, () => flow.Start(env, 2));
      env.Run();
      Assert.Equal("3:1+2", LogText);
      Assert.False(process.IsOk);
    }

    [Fact]
    public void InterruptedMemberDoesNotStopTheBatch() {
      var flow = new Flow<int>().InBatches(2, x => x.Delay(Minutes(5)).Do(b => Log(Join(b)))).Do(x => Log("done" + x));
      var process = flow.Start(env, 0);
      flow.Start(env, 1);
      process.AddCallback(x => { x.Defuse(); Log("failed"); });
      At(1, () => process.Interrupt());
      env.Run();
      Assert.Equal("1:failed 5:0+1 5:done1", LogText);
    }

    [Fact]
    public void EntitiesCanGiveUpWaitingForABatch() {
      var flow = new Flow<int>()
        .Within(Minutes(2), x => x.InBatches(2, y => y.Do(b => Log(Join(b)))), otherwise: x => x.Do(y => Log("gave-up" + y)));
      var process = flow.Start(env, 0);
      At(3, () => flow.Start(env, 1));
      At(4, () => flow.Start(env, 2));
      env.Run();
      Assert.Equal("2:gave-up0 4:1+2", LogText);
      Assert.True(process.IsOk);
    }

    [Fact]
    public void MembersLeaveWithTheBatch() {
      var flow = new Flow<int>().InBatches(2, x => x.Delay(Minutes(1)).Leave()).Do(_ => Log("not reached"));
      flow.Left += (x, _) => Log("left" + x);
      var processes = new[] { flow.Start(env, 0), flow.Start(env, 1) };
      env.Run();
      Assert.Equal("1:left0 1:left1", LogText);
      Assert.All(processes, x => Assert.True(x.IsOk));
    }

    [Fact]
    public void MembersFailWithTheBatch() {
      var oven = new PreemptiveResource(env);
      var flow = new Flow<int>().InBatches(2, x => x.Attach(oven).Delay(Minutes(5))).Do(_ => Log("not reached"));
      flow.Failed += (x, _) => Log("failed" + x);
      var processes = new[] { flow.Start(env, 0), flow.Start(env, 1) };
      foreach (var x in processes) x.AddCallback(y => y.Defuse());
      PreemptAt(oven, 2, 1);
      env.Run();
      Assert.Equal("2:failed0 2:failed1", LogText);
      Assert.All(processes, x => Assert.IsType<Preempted>(x.Value));
    }

    [Fact]
    public void FailureOfABatchWithoutMembersIsReported() {
      var oven = new PreemptiveResource(env);
      var process = new Flow<int>().InBatches(1, x => x.Attach(oven).Delay(Minutes(5))).Start(env, 0);
      process.AddCallback(x => x.Defuse());
      At(1, () => process.Interrupt());
      PreemptAt(oven, 2, 1);
      Assert.Throws<UnhandledFailureException>(() => env.Run());
    }

    [Theory]
    [InlineData(3, 1, "5:done")] // it is back before the batch has ended
    [InlineData(3, 4, "7:done")]
    public void MemberCanLoseAResourceDuringTheBatch(double start, double duration, string expected) {
      var tool = new PreemptiveResource(env);
      new Flow<int>().Attach(tool, whenPreempted: PreemptionPolicy.Resume).InBatches(1, x => x.Delay(Minutes(5)))
        .Do(_ => { Assert.Equal(1, tool.InUse); Log("done"); }).Start(env, 0);
      PreemptAt(tool, start, duration);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Fact]
    public void BatchFailsWhileAMemberWaitsForALostResource() {
      var tool = new PreemptiveResource(env);
      var oven = new PreemptiveResource(env);
      var process = new Flow<int>().Attach(tool, whenPreempted: PreemptionPolicy.Resume)
        .InBatches(1, x => x.Attach(oven).Delay(Minutes(9))).Do(_ => Log("not reached")).Start(env, 0);
      process.AddCallback(x => { x.Defuse(); Log("failed"); });
      PreemptAt(tool, 1, 5);
      PreemptAt(oven, 2, 1);
      env.Run();
      Assert.Equal("6:failed", LogText);
      Assert.False(process.IsOk);
      Assert.Equal(0, tool.InUse + oven.InUse);
    }
    #endregion

    #region Parallel
    private Flow<int> Branch(string name, double duration, Resource resource = null) {
      var flow = new Flow<int>();
      if (resource != null) flow.Attach(resource);
      return flow.Delay(Minutes(duration)).Do(_ => Log(name));
    }

    [Theory]
    [InlineData(Processes.Join.All, "2:a 5:b 5:done0")]
    [InlineData(Processes.Join.First, "2:a 2:done0")]
    public void JoinDefinesWhenAnEntityContinues(Join join, string expected) {
      var a = new Resource(env);
      var b = new Resource(env);
      new Flow<int>().InParallel(join, Branch("a", 2, a), Branch("b", 5, b))
        // The resources of the branches are released before
        .Do(_ => Log("done" + (a.InUse + b.InUse))).Start(env, 0);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Fact]
    public void CancelledBranchesStopWaiting() {
      var b = new Resource(env);
      var c = new Resource(env);
      new Flow<int>().Attach(b).Delay(Minutes(9)).Start(env, 1);
      var waiting = new Attach<int>(ResourceAdapter.For<int>(b));
      waiting.Left += (_, __) => Log("left");
      waiting.Failed += (_, __) => Log("failed");
      var process = new Flow<int>().Attach(c)
        .InParallel(Processes.Join.First, Branch("a", 2), waiting)
        .Do((_, context) => {
          Assert.True(context.IsAttached(c));
          Assert.Empty(b.WaitingRequests);
        }).Start(env, 0);
      env.Run();
      Assert.Equal("2:a 2:left", LogText);
      Assert.True(process.IsOk);
    }

    [Fact]
    public void FirstBranchesMayEndAtTheSameTime() {
      new Flow<int>().InParallel(Processes.Join.First, Branch("a", 2), Branch("b", 2)).Do(_ => Log("done")).Start(env, 0);
      env.Run();
      Assert.Equal(1, log.Count(x => x == "2:done"));
    }

    [Fact]
    public void EntityFailsWithABranch() {
      var a = new PreemptiveResource(env);
      var b = new Resource(env);
      var process = new Flow<int>()
        .InParallel(new Flow<int>().Attach(a).Delay(Minutes(5)), Branch("b", 9, b))
        .Do(_ => Log("not reached")).Start(env, 0);
      process.AddCallback(x => { x.Defuse(); Log("failed" + b.InUse); });
      PreemptAt(a, 2, 1);
      env.Run();
      Assert.Equal("2:failed0", LogText);
      Assert.IsType<Preempted>(process.Value);
    }

    [Theory]
    [InlineData(Processes.Join.All, "1:gave-up 5:b 5:done")]
    [InlineData(Processes.Join.First, "1:gave-up 5:b 5:done")]
    public void OnlyTheBranchEndsWhenTheEntityLeavesIt(Join join, string expected) {
      var impatient = new Flow<int>().Within(Minutes(1), x => x.Delay(Minutes(9)), otherwise: x => x.Do(_ => Log("gave-up")));
      new Flow<int>().InParallel(join, impatient, Branch("b", 5)).Do(_ => Log("done")).Start(env, 0);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Theory]
    [InlineData(Processes.Join.All)]
    [InlineData(Processes.Join.First)]
    public void EntityContinuesWhenItHasLeftAllBranches(Join join) {
      new Flow<int>().InParallel(join, new Flow<int>().Leave(), new Flow<int>().Delay(Minutes(1)).Leave()).Do(_ => Log("done")).Start(env, 0);
      env.Run();
      Assert.Equal("1:done", LogText);
    }

    [Theory]
    [InlineData(0)] // the branches have not started yet
    [InlineData(1)]
    public void BranchesAreCancelledWhenTheEntityIsInterrupted(double interruptAt) {
      var a = new Resource(env);
      var b = new Resource(env);
      var process = new Flow<int>().InParallel(Branch("a", 2, a), Branch("b", 5, b)).Start(env, 0);
      process.AddCallback(x => x.Defuse());
      At(interruptAt, () => process.Interrupt("cause"));
      env.Run();
      Assert.Empty(log);
      Assert.Equal("cause", process.Value);
      Assert.Equal(0, a.InUse + b.InUse);
    }

    [Fact]
    public void ParallelStepsCanHaveATimeLimit() {
      var a = new Resource(env);
      var process = new Flow<int>()
        .Within(Minutes(3), x => x.InParallel(Branch("a", 5, a), Branch("b", 1)), otherwise: x => x.Do(_ => Log("gave-up"))).Start(env, 0);
      env.Run();
      Assert.Equal("1:b 3:gave-up", LogText);
      Assert.True(process.IsOk);
      Assert.Equal(0, a.InUse);
    }

    [Fact]
    public void ResourceCanBeLostDuringParallelSteps() {
      var tool = new PreemptiveResource(env);
      new Flow<int>().Attach(tool, whenPreempted: PreemptionPolicy.Resume).InParallel(Branch("a", 2), Branch("b", 5))
        .Do(_ => Log("done" + tool.InUse)).Start(env, 0);
      PreemptAt(tool, 1, 6);
      env.Run();
      Assert.Equal("2:a 5:b 7:done1", LogText);
    }
    #endregion

    #region Take
    [Fact]
    public void EntitiesTakeItemsInOrder() {
      var wheels = new Store<int>(env);
      var flow = new Flow<string>().Take(wheels, 2, (x, items) => Log(x + Join(items)));
      flow.Start(env, "a");
      flow.Start(env, "b");
      for (var i = 1; i < 5; i++) {
        var id = i;
        At(i, () => wheels.Put(id));
      }
      env.Run();
      Assert.Equal("2:a1+2 4:b3+4", LogText);
    }

    [Fact]
    public void EntityDefinesWhichItemsItCanUse() {
      var store = new Store<int>(env, new[] { 1, 2, 3, 4 });
      new Flow<int>().Take(store, (x, item) => Log(x + "<" + item), filter: (x, item) => item > x).Start(env, 2);
      env.Run();
      Assert.Equal("0:2<3", LogText);
      Assert.Equal(new[] { 1, 2, 4 }, store.StoredItems);
    }

    [Fact]
    public void ItemsAreReturnedWhenTheEntityGivesUp() {
      var store = new Store<int>(env, new[] { 1, 2 });
      new Flow<int>().Within(Minutes(1), x => x.Take(store, 3, (_, __) => Log("not reached")), otherwise: x => x.Do(_ => Log("gave-up"))).Start(env, 0);
      new Flow<int>().Take(store, (_, item) => Log("other" + item)).Start(env, 1); // waits behind the first one
      env.Run();
      Assert.Equal(new[] { "1:gave-up", "1:other1" }, log.OrderBy(x => x, StringComparer.Ordinal));
      Assert.Equal(new[] { 2 }, store.StoredItems);
      Assert.Empty(store.WaitingGets);
    }

    [Fact]
    public void ReturnedItemsKeepTheirPriority() {
      var store = new Store<int>(env, new int[0], itemPolicy: QueuePolicy.Priority);
      store.Put(5, itemPriority: 5);
      store.Put(7, itemPriority: 7);
      new Flow<int>().Within(Minutes(1), x => x.Take(store, 3, (_, __) => Log("not reached"), itemPriority: x2 => x2)).Start(env, 0);
      At(2, () => store.Put(6, itemPriority: 6));
      env.Run();
      Assert.Empty(log);
      Assert.Equal(new[] { 5, 6, 7 }, store.StoredItems);
      Assert.Empty(store.WaitingGets);
    }

    [Fact]
    public void PartsHaveTheirOwnFlow() {
      var finished = new Store<string>(env);
      var painting = new Flow<string>().Delay(Minutes(3)).Queue(finished).Do(x => Log(x + "-used"));
      var car = new Flow<string>().Take(finished, 2, (x, parts) => Log(x + "=" + Join(parts)));
      car.Start(env, "car");
      painting.Start(env, "door");
      At(1, () => painting.Start(env, "hood"));
      env.Run();
      Assert.Equal("3:door-used 4:car=door+hood 4:hood-used", LogText);
    }
    #endregion

    [Fact]
    public void PartIsReturnedWithoutItsFlow() {
      var finished = new Store<string>(env);
      new Flow<string>().Queue(finished).Do(x => Log(x + "-taken")).Start(env, "door");
      new Flow<string>().Within(Minutes(2), x => x.Take(finished, 2, (_, __) => Log("not reached"))).Start(env, "car");
      env.Run();
      // The flow of the part has already continued when the car obtained it
      Assert.Equal("0:door-taken", LogText);
      Assert.Equal(new[] { "door" }, finished.StoredItems);
    }

    private class Job {
      public TimeSpan A, B;
      public double Arrival;
      public Event Baked;
    }

    [Fact]
    public void BatchesAndParallelStepsAreIdenticalToHandwrittenProcesses() {
      double[] Simulate(Func<Simulation, Resource, Resource, SampleMonitor, Action<Job>> model) {
        var simulation = new Simulation(randomSeed: 7);
        var a = new Resource(simulation) { WaitingTime = new SampleMonitor() };
        var b = new Resource(simulation) { WaitingTime = new SampleMonitor() };
        var leadTime = new SampleMonitor();
        var start = model(simulation, a, b, leadTime);
        IEnumerable<Event> Source() {
          for (var i = 0; i < 3000; i++) {
            yield return simulation.Timeout(EXP(Minutes(10)));
            // The random numbers must not depend on the order of the processes
            start(new Job { A = simulation.Rand(EXP(Minutes(6))), B = simulation.Rand(EXP(Minutes(8))), Arrival = simulation.NowD });
          }
        }
        simulation.Process(Source());
        simulation.Run();
        Assert.Equal(3000, leadTime.Count);
        return new[] { leadTime.Mean, leadTime.StdDev, ((SampleMonitor)a.WaitingTime).Mean, ((SampleMonitor)b.WaitingTime).Mean };
      }

      var expected = Simulate((simulation, a, b, leadTime) => {
        var waiting = new Store<Job>(simulation);
        IEnumerable<Event> Oven() {
          while (true) {
            var jobs = new List<Job>();
            while (jobs.Count < 3) {
              var get = waiting.Get();
              yield return get;
              jobs.Add(get.Value);
            }
            yield return simulation.Timeout(Minutes(25));
            foreach (var x in jobs) x.Baked.Succeed();
          }
        }
        IEnumerable<Event> Use(Resource resource, TimeSpan duration) {
          using (var req = resource.Request()) {
            yield return req;
            yield return simulation.Timeout(duration);
          }
        }
        IEnumerable<Event> Process(Job job) {
          job.Baked = new Event(simulation);
          waiting.Put(job);
          yield return job.Baked;
          yield return simulation.Process(Use(a, job.A)) & simulation.Process(Use(b, job.B));
          leadTime.Add(simulation.NowD - job.Arrival);
        }
        simulation.Process(Oven());
        return job => simulation.Process(Process(job));
      });
      var actual = Simulate((simulation, a, b, leadTime) => {
        var oven = new Resource(simulation);
        var flow = new Flow<Job>()
          .InBatches(3, x => x.Attach(oven).Delay(Minutes(25)))
          .InParallel(new Flow<Job>().Attach(a).Delay(x => x.A), new Flow<Job>().Attach(b).Delay(x => x.B))
          .Do(x => leadTime.Add(simulation.NowD - x.Arrival));
        return job => flow.Start(simulation, job);
      });
      Assert.Equal(expected, actual);
    }

    [Fact]
    public void InvalidArgumentsAreRejected() {
      var flow = new Flow<int>();
      Assert.Throws<ArgumentOutOfRangeException>(() => flow.InBatches(0, x => { }));
      Assert.Throws<ArgumentOutOfRangeException>(() => flow.InBatches(1, Minutes(-1), x => { }));
      Assert.Throws<ArgumentException>(() => flow.InParallel());
      Assert.Throws<ArgumentException>(() => flow.InParallel(flow, null));
      Assert.Throws<ArgumentOutOfRangeException>(() => flow.Take(new Store<int>(env), 0, (_, __) => { }));
    }
  }
}
