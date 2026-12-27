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
  public class FlowTest {
    private static TimeSpan Minutes(double minutes) => TimeSpan.FromMinutes(minutes);
    private static double NowOf(Simulation env) => (env.Now - env.StartDate).TotalMinutes;

    private readonly Simulation env = new Simulation(randomSeed: 1) { ThrowOnUnhandledFailure = true };
    private readonly List<string> log = new List<string>();

    private void Log(string text) => log.Add($"{NowOf(env)}:{text}");
    private string LogText => string.Join(" ", log);

    // Takes the resource from less important entities for some time
    private void PreemptAt(PreemptiveResource resource, double start, double duration) {
      IEnumerable<Event> Preempt() {
        yield return env.Timeout(Minutes(start));
        using (var req = resource.Request(priority: 0, preempt: true)) {
          yield return req;
          yield return env.Timeout(Minutes(duration));
        }
      }
      env.Process(Preempt());
    }

    [Fact]
    public void FlowIsIdenticalToAHandwrittenProcess() {
      var arrival = EXP(Minutes(3.33));
      var processing = EXP(Minutes(2.5));

      double[] Simulate(Action<Simulation, Resource> model) {
        var simulation = new Simulation(randomSeed: 42);
        var utilization = new TimeSeriesMonitor(simulation);
        var wip = new TimeSeriesMonitor(simulation);
        var leadTime = new SampleMonitor();
        var waitingTime = new SampleMonitor();
        var server = new Resource(simulation) { Utilization = utilization, WIP = wip, LeadTime = leadTime, WaitingTime = waitingTime };
        model(simulation, server);
        simulation.Run(TimeSpan.FromDays(30));
        Assert.True(leadTime.Count > 1000);
        return new[] { utilization.Mean, wip.Mean, leadTime.Mean, waitingTime.Mean, leadTime.Count, simulation.ProcessedEvents };
      }

      IEnumerable<Event> Order(Simulation simulation, Resource server) {
        using (var req = server.Request()) {
          yield return req;
          yield return simulation.Timeout(processing);
        }
      }
      IEnumerable<Event> Source(Simulation simulation, Resource server) {
        while (true) {
          yield return simulation.Timeout(arrival);
          simulation.Process(Order(simulation, server));
        }
      }

      var expected = Simulate((simulation, server) => simulation.Process(Source(simulation, server)));
      var actual = Simulate((simulation, server) => new Flow<object>()
        .Attach(server).Delay(processing).Detach(server)
        .Create(simulation, arrival, () => new object()));
      Assert.Equal(expected, actual);
    }

    [Fact]
    public void EntitiesMoveThroughStepsInOrder() {
      var number = 0;
      var server = new Resource(env);
      var flow = new Flow<string>()
        .Attach(server).Do(x => Log(x + "+")).Delay(Minutes(5)).Detach(server).Do(x => Log(x + "-"));
      flow.Create(env, CONST(Minutes(1)), () => "e" + number++, maxCount: 3);
      env.Run();
      Assert.Equal("1:e0+ 6:e0- 6:e1+ 11:e1- 11:e2+ 16:e2-", LogText);
    }

    [Fact]
    public void SourceEndsWhenInterrupted() {
      var flow = new Flow<int>().Do(_ => Log("x"));
      var source = flow.Create(env, CONST(Minutes(1)), () => 0);
      env.Timeout(Minutes(2.5)).AddCallback(_ => source.Interrupt());
      env.Run();
      Assert.Equal("1:x 2:x", LogText);
      Assert.True(source.IsOk);
    }

    [Fact]
    public void ResourcesOfAllTypesCanBeAttached() {
      var resource = new Resource(env);
      var priority = new PriorityResource(env);
      var preemptive = new PreemptiveResource(env);
      var pool = new ResourcePool(env, new object[] { "a", "b" });
      var all = new IObservableResource[] { resource, priority, preemptive, pool };
      var flow = new Flow<string>()
        .Attach(resource).Attach(priority).Attach(preemptive).Attach(pool, (entity, x) => (string)x == entity)
        .Do((_, context) => {
          Assert.All(all, x => Assert.True(context.IsAttached(x)));
          Assert.All(all, x => Assert.Equal(1, x.InUse));
          Log((string)context.GetRequest(pool).Value);
        })
        .Detach(priority).Detach(pool).Detach(resource).Detach(preemptive)
        .Do((_, context) => {
          Assert.All(all, x => Assert.False(context.IsAttached(x)));
          Assert.All(all, x => Assert.Equal(0, x.InUse));
        });
      var process = flow.Start(env, "b");
      env.Run();
      Assert.Equal("0:b", LogText);
      Assert.True(process.IsProcessed);
    }

    [Fact]
    public void EntityDefinesThePriority() {
      var server = new PriorityResource(env);
      var flow = new Flow<int>().Attach(server, x => x).Do(x => Log(x.ToString())).Delay(Minutes(1)).Detach(server);
      foreach (var x in new[] { 5, 3, 1, 2 }) flow.Start(env, x);
      env.Run();
      Assert.Equal("0:5 1:1 2:2 3:3", LogText);
    }

    [Fact]
    public void RemainingResourcesAreReleasedAtTheEnd() {
      var server = new Resource(env);
      new Flow<int>().Attach(server).Delay(Minutes(1)).Start(env, 0);
      env.Run();
      Assert.Equal(0, server.InUse);
    }

    [Fact]
    public void DetachOfAnUnattachedResourceThrows() {
      new Flow<int>().Detach(new Resource(env)).Start(env, 0);
      Assert.Throws<InvalidOperationException>(() => env.Run());
    }

    [Theory]
    [InlineData(1)] // e waits for the second resource
    [InlineData(4)] // e is delayed
    public void InterruptedEntityFailsAndReleasesItsResources(double interruptAt) {
      var first = new Resource(env);
      var second = new Resource(env);
      new Flow<string>().Attach(second).Delay(Minutes(3)).Start(env, "other");
      var flow = new Flow<string>().Attach(first).Attach(second).Delay(Minutes(5)).Do(_ => Log("not reached"));
      var failed = 0;
      flow.Failed += (_, __) => failed++;
      flow.Exited += (_, __) => Log("not reached");
      var process = flow.Start(env, "e");
      process.AddCallback(x => x.Defuse());
      env.Timeout(Minutes(interruptAt)).AddCallback(_ => process.Interrupt("cause"));
      env.Run();
      Assert.Empty(log);
      Assert.False(process.IsOk);
      Assert.Equal("cause", process.Value);
      Assert.Equal(1, failed);
      Assert.Equal(0, flow.Count);
      foreach (var x in new[] { first, second }) {
        Assert.Equal(0, x.InUse);
        Assert.Empty(x.WaitingRequests);
      }
    }

    [Fact]
    public void UnhandledFailureOfAnEntityIsReported() {
      var process = new Flow<int>().Delay(Minutes(5)).Start(env, 0);
      env.Timeout(Minutes(1)).AddCallback(_ => process.Interrupt());
      Assert.Throws<UnhandledFailureException>(() => env.Run());
    }

    [Theory]
    // The delay of 10 begins at 0, the resource is lost from 4 to 7
    [InlineData(PreemptionPolicy.Resume, "13:done")]
    [InlineData(PreemptionPolicy.Restart, "17:done")]
    [InlineData(PreemptionPolicy.Fail, "4:failed")]
    public void PolicyDefinesWhatHappensAfterPreemption(PreemptionPolicy policy, string expected) {
      var server = new PreemptiveResource(env);
      var flow = new Flow<int>().Attach(server, whenPreempted: policy).Delay(Minutes(10)).Detach(server).Do(_ => Log("done"));
      flow.Failed += (_, __) => Log("failed");
      flow.Start(env, 0).AddCallback(x => x.Defuse());
      PreemptAt(server, 4, 3);
      env.Run();
      Assert.Equal(expected, LogText);
      Assert.Equal(0, server.InUse);
    }

    [Theory]
    // a is interrupted from 2 to 4, and once more from 5 to 6
    [InlineData(PreemptionPolicy.Resume, false, false, "8:a 13:b 18:c")]
    [InlineData(PreemptionPolicy.Resume, false, true, "8:a 13:b 18:c")]
    [InlineData(PreemptionPolicy.Restart, false, false, "11:a 16:b 21:c")]
    // but more important ones come first
    [InlineData(PreemptionPolicy.Resume, true, false, "9:urgent 12:a 17:b 22:c")]
    [InlineData(PreemptionPolicy.Resume, true, true, "9:urgent 12:a 17:b 22:c")]
    public void InterruptedEntityKeepsItsPlace(PreemptionPolicy policy, bool withUrgent, bool preempt, string expected) {
      var server = new PreemptiveResource(env);
      var flow = new Flow<string>()
        .Attach(server, x => x == "urgent" ? 0.5 : 1, preempt, policy).Delay(Minutes(5)).Detach(server).Do(Log);
      foreach (var x in new[] { "a", "b", "c" }) flow.Start(env, x); // all at the same time
      if (withUrgent) env.Timeout(Minutes(3)).AddCallback(_ => flow.Start(env, "urgent"));
      PreemptAt(server, 2, 2);
      if (!withUrgent) PreemptAt(server, 5, 1);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Fact]
    public void DelayCanBePreemptedRepeatedly() {
      var server = new PreemptiveResource(env);
      new Flow<int>().Attach(server, whenPreempted: PreemptionPolicy.Resume).Delay(Minutes(10)).Detach(server).Do(_ => Log("done")).Start(env, 0);
      PreemptAt(server, 2, 1);
      PreemptAt(server, 5, 2);
      PreemptAt(server, 6, 2); // has to wait for the previous one
      env.Run();
      Assert.Equal("15:done", LogText);
    }

    [Theory]
    [InlineData(PreemptionPolicy.Resume, "14:done")]
    // Losing b while waiting for a also discards the progress
    [InlineData(PreemptionPolicy.Restart, "18:done")]
    public void ResourceCanBeLostWhileWaitingForAnother(PreemptionPolicy policyOfB, string expected) {
      var a = new PreemptiveResource(env);
      var b = new PreemptiveResource(env);
      new Flow<int>()
        .Attach(a, whenPreempted: PreemptionPolicy.Resume).Attach(b, whenPreempted: policyOfB)
        .Delay(Minutes(10)).Do(_ => Log("done")).Start(env, 0);
      PreemptAt(a, 4, 3);
      PreemptAt(b, 5, 3);
      env.Run();
      Assert.Equal(expected, LogText);
    }

    [Fact]
    public void AttachAlsoWaitsForResourcesThatWereLostBefore() {
      IEnumerable<Event> Wait(int entity, FlowContext context) {
        yield return env.Timeout(Minutes(10));
        if (context.HandlePreemption()) Log("lost"); // does not wait for getting it back
      }
      var a = new PreemptiveResource(env);
      var b = new Resource(env);
      new Flow<int>().Attach(a, whenPreempted: PreemptionPolicy.Resume).Then(Wait).Attach(b)
        .Do(_ => {
          Assert.Equal(1, a.InUse);
          Assert.Equal(1, b.InUse);
          Log("both");
        }).Start(env, 0);
      PreemptAt(a, 2, 6);
      env.Run();
      Assert.Equal("2:lost 8:both", LogText);
      Assert.Equal(0, a.InUse + b.InUse);
    }

    [Fact]
    public void ResourcesCanBeLostAtTheSameTime() {
      var a = new PreemptiveResource(env);
      var b = new PreemptiveResource(env);
      new Flow<int>()
        .Attach(a, whenPreempted: PreemptionPolicy.Resume).Attach(b, whenPreempted: PreemptionPolicy.Resume)
        .Delay(Minutes(10)).Do(_ => Log("done")).Start(env, 0);
      PreemptAt(a, 4, 3);
      PreemptAt(b, 4, 1);
      env.Run();
      Assert.Equal("13:done", LogText);
      Assert.Equal(0, a.InUse + b.InUse);
    }

    [Fact]
    public void ResourceCanBeLostWhileAttachingAnother() {
      var a = new PreemptiveResource(env);
      var b = new Resource(env);
      new Flow<int>().Attach(b).Delay(Minutes(5)).Start(env, 0);
      new Flow<int>().Attach(a, whenPreempted: PreemptionPolicy.Resume).Attach(b)
        .Do((_, context) => {
          Assert.Same(context.GetRequest(a), a.ActiveRequests.Single());
          Log("both");
        }).Start(env, 1);
      PreemptAt(a, 2, 6);
      env.Run();
      Assert.Equal("8:both", LogText);
    }

    [Theory]
    // Events at the same time are processed in the order in which they were scheduled
    [InlineData(PreemptionPolicy.Resume, true, "8:done")]
    [InlineData(PreemptionPolicy.Restart, true, "12:done")]
    [InlineData(PreemptionPolicy.Resume, false, "5:done")]
    [InlineData(PreemptionPolicy.Restart, false, "5:done")]
    public void PreemptionAtTheEndOfTheDelay(PreemptionPolicy policy, bool preemptFirst, string expected) {
      var server = new PreemptiveResource(env);
      if (preemptFirst) PreemptAt(server, 4, 3);
      else env.Timeout(Minutes(1)).AddCallback(_ => PreemptAt(server, 3, 3));
      new Flow<int>().Attach(server, whenPreempted: policy).Delay(Minutes(4)).Detach(server).Delay(Minutes(1)).Do(_ => Log("done")).Start(env, 0);
      env.Run();
      Assert.Equal(expected, LogText);
      Assert.Equal(0, server.InUse);
    }

    [Fact]
    public void EntityTakesTheResourceFromALessImportantOne() {
      var server = new PreemptiveResource(env);
      var flow = new Flow<int>()
        .Attach(server, priority: x => x, preempt: true, whenPreempted: PreemptionPolicy.Resume)
        .Do(x => Log("start" + x)).Delay(Minutes(5)).Detach(server).Do(x => Log("end" + x));
      flow.Start(env, 1);
      env.Timeout(Minutes(2)).AddCallback(_ => flow.Start(env, 0));
      env.Timeout(Minutes(3)).AddCallback(_ => flow.Start(env, 2)); // is not important enough
      env.Run();
      Assert.Equal("0:start1 2:start0 7:end0 10:end1 10:start2 15:end2", LogText);
    }

    [Fact]
    public void InterruptForAnotherReasonIsNotHandled() {
      var server = new PreemptiveResource(env);
      var process = new Flow<int>().Attach(server, whenPreempted: PreemptionPolicy.Resume).Delay(Minutes(10)).Start(env, 0);
      process.AddCallback(x => x.Defuse());
      env.Timeout(Minutes(1)).AddCallback(_ => process.Interrupt("break-down"));
      env.Run();
      Assert.Equal("break-down", process.Value);
      Assert.Equal(0, server.InUse);
    }

    [Fact]
    public void CustomStepMayHandleInterrupts() {
      IEnumerable<Event> Wait(string entity, FlowContext context) {
        yield return env.Timeout(Minutes(10));
        if (context.Process.HandleFault()) Log("interrupted");
        yield return env.Timeout(Minutes(1));
      }
      var process = new Flow<string>().Then(Wait).Do(_ => Log("done")).Start(env, "e");
      env.Timeout(Minutes(3)).AddCallback(_ => process.Interrupt());
      env.Run();
      Assert.Equal("3:interrupted 4:done", LogText);
      Assert.Equal("e", process.Subject);
    }

    [Fact]
    public void CustomStepMayYieldAProcessedEventAfterAnInterrupt() {
      IEnumerable<Event> Wait(int entity, FlowContext context) {
        var processed = env.Timeout(Minutes(1));
        yield return processed;
        yield return env.Timeout(Minutes(10));
        if (context.Process.HandleFault()) Log("interrupted");
        yield return processed;
      }
      var process = new Flow<int>().Then(Wait).Delay(Minutes(1)).Do(_ => Log("done")).Start(env, 0);
      env.Timeout(Minutes(3)).AddCallback(_ => process.Interrupt());
      env.Run();
      Assert.Equal("3:interrupted 4:done", LogText);
    }

    [Fact]
    public void CustomStepThatIgnoresAnInterruptFails() {
      IEnumerable<Event> Wait(int entity, FlowContext context) {
        yield return env.Timeout(Minutes(10));
        yield return env.Timeout(Minutes(1));
        Log("not reached");
      }
      var process = new Flow<int>().Then(Wait).Start(env, 0);
      process.AddCallback(x => x.Defuse());
      env.Timeout(Minutes(3)).AddCallback(_ => process.Interrupt());
      env.Run();
      Assert.False(process.IsOk);
      Assert.Empty(log);
    }

    [Fact]
    public void StepsTrackStatistics() {
      var server = new Resource(env);
      var waiting = new Attach<int>(ResourceAdapter.For<int>(server)) {
        WIP = new TimeSeriesMonitor(env), LeadTime = new SampleMonitor(collect: true)
      };
      waiting.Entered += (x, _) => Log("in" + x);
      waiting.Exited += (x, _) => Log("out" + x);
      // Flows can be nested, the resource is kept
      var service = new Flow<int>().Then(waiting).Delay(Minutes(2));
      var flow = new Flow<int>() { LeadTime = new SampleMonitor(collect: true) }.Then(service).Detach(server);
      for (var i = 0; i < 3; i++) flow.Start(env, i);
      env.Run();
      Assert.Equal("0:in0 0:in1 0:in2 0:out0 2:out1 4:out2", LogText);
      Assert.Equal(new[] { 0.0, 120, 240 }, waiting.LeadTime.Samples);
      Assert.Equal(new[] { 120.0, 240, 360 }, flow.LeadTime.Samples);
      Assert.Equal(3, waiting.WIP.Max);
      Assert.Equal(1, waiting.WIP.Mean, 10); // (2 * 2 + 1 * 2 + 0 * 2) / 6
      Assert.Equal(0, waiting.Count);
    }

    [Fact]
    public void StepsCountTheirEntitiesWithoutAMonitor() {
      var flow = new Flow<int>().Delay(Minutes(2));
      flow.Start(env, 0);
      flow.Start(env, 1);
      env.Run(Minutes(1));
      Assert.Equal(2, flow.Count);
      Assert.Equal(2, flow.Steps[0].Count);
      env.Run();
      Assert.Equal(0, flow.Count);
    }

    [Fact]
    public void ShortDelaysAreNotRoundedToZero() {
      var simulation = new Simulation(TimeUnit.Second);
      new Flow<int>().Delay(TimeSpan.FromMilliseconds(1)).Start(simulation, 0);
      simulation.Run();
      Assert.Equal(1, simulation.NowD);
    }

    [Fact]
    public void AttachedResourcesAreRecordedByEntity() {
      var server = new Resource(env);
      new Flow<string>().Attach(server).Delay(Minutes(1)).Start(env, "order");
      env.Run(Minutes(0.5));
      Assert.Equal("order", server.ActiveRequests.Single().Owner.Subject);
    }
  }
}
