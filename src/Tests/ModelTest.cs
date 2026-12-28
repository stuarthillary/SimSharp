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
using System.Text.Json;
using SimSharp.Models;
using SimSharp.Processes;
using Xunit;
using static SimSharp.Distributions;

namespace SimSharp.Tests {
  public class ModelTest {
    private static string WorkshopFile => Path.Combine(AppContext.BaseDirectory, "Models", "Workshop.json");

    private static ConstantDuration Constant(double value) => new ConstantDuration { Value = value };
    private static Connection Connect(string from, string to, double? weight = null) => new Connection { From = from, To = to, Weight = weight };

    // Source "in" -> the given nodes in a row -> exit "out"
    private static SimulationModel CreateLine(double interarrival, int count, params ModelNode[] nodes) {
      var model = new SimulationModel { Run = { Duration = 1000 } };
      model.Nodes.Add(new SourceNode { Id = "in", Interarrival = Constant(interarrival), MaxCount = count });
      model.Nodes.AddRange(nodes);
      model.Nodes.Add(new ExitNode { Id = "out" });
      for (var i = 1; i < model.Nodes.Count; i++) model.Connections.Add(Connect(model.Nodes[i - 1].Id, model.Nodes[i].Id));
      return model;
    }

    private static List<string> LogExits(ModelRun run, params string[] nodes) {
      var log = new List<string>();
      foreach (var id in nodes) run.GetStep(id).Exited += (entity, _) => log.Add(run.Environment.NowD + ":" + entity + ":" + id);
      return log;
    }

    private static string GetProblems(SimulationModel model) => string.Join("\n", ModelValidator.Validate(model));

    #region Simulation
    private class Part { public bool IsDone; }

    [Fact]
    public void WorkshopIsIdenticalToAHandwrittenModel() {
      TimeSpan Minutes(double x) => TimeSpan.FromMinutes(x);
      var env = new Simulation(42, Minutes(1)) { ThrowOnUnhandledFailure = true };
      var expected = new List<double>();
      var technician = new Resource(env) { Utilization = new TimeSeriesMonitor(env, 0), WaitingTime = new SampleMonitor() };
      var mill = new PreemptiveResource(env) { QueueLength = new TimeSeriesMonitor(env, 0) };
      var polisher = new PreemptiveResource(env, 2) { QueueLength = new TimeSeriesMonitor(env, 0) };
      var time = new SampleMonitor();
      var wip = new TimeSeriesMonitor(env, 0);
      var isDone = new EmpiricalNonUniform<bool>(new[] { true, false }, new[] { 9.0, 1.0 });

      void BreakDown(PreemptiveResource machine, IDistribution<TimeSpan> timeToFailure, IDistribution<TimeSpan> repairTime) {
        new Flow<string>().RepeatWhile(_ => true, x => x
          .Delay(timeToFailure)
          .Attach(machine, _ => -1, preempt: true)
          .Attach(technician).Delay(repairTime).Detach(technician)
          .Detach(machine)).Start(env, "breakdown");
      }
      BreakDown(mill, EXP(Minutes(600)), LNORM2(Minutes(45), Minutes(30)));
      var polisherFailure = EXP(Minutes(900));
      for (var i = 0; i < 2; i++) BreakDown(polisher, polisherFailure, EXP(Minutes(60)));
      new Flow<Part> { WIP = wip }
        .Attach(mill, whenPreempted: PreemptionPolicy.Resume).Delay(TRI(Minutes(4), Minutes(11), Minutes(6))).Detach(mill)
        .Delay(Minutes(3))
        .RepeatWhile(x => !x.IsDone, x => x
          .Attach(polisher, whenPreempted: PreemptionPolicy.Restart).Delay(UNIF(Minutes(8), Minutes(16))).Detach(polisher)
          .Do(part => part.IsDone = env.Rand(isDone)))
        .Do((_, context) => {
          expected.Add(env.NowD);
          time.Add(env.ToDouble(env.NowT - context.StartTime));
        })
        .Create(env, EXP(Minutes(10)), () => new Part());
      var monitors = new IMonitor[] { technician.Utilization, technician.WaitingTime, mill.QueueLength, polisher.QueueLength, time, wip };
      foreach (var x in monitors) x.Active = false;
      env.Run(Minutes(5000));
      foreach (var x in monitors) x.Active = true;
      env.Run(Minutes(100000));

      var run = ModelRun.Create(SimulationModel.Load(WorkshopFile));
      var actual = new List<double>();
      run.GetStep("done").Exited += (_, __) => actual.Add(run.Environment.NowD);
      run.Run();

      Assert.True(expected.Count > 9000);
      Assert.Equal(expected, actual);
      Assert.Equal(env.NowT, run.Environment.NowT);
      Assert.Equal(monitors.Cast<INumericMonitor>().Select(x => x.Mean), new INumericMonitor[] {
        (INumericMonitor)run.Resources["technician"].Utilization, (INumericMonitor)run.Resources["technician"].WaitingTime,
        run.Machines["mill"].QueueLength, run.Machines["polisher"].QueueLength, run.TimeInSystem, run.WIP
      }.Select(x => x.Mean));
    }

    [Theory]
    [InlineData(InterruptedWork.Resume, 25)]
    [InlineData(InterruptedWork.Restart, 32)]
    public void BrokenMachineWaitsForTheResource(InterruptedWork whenInterrupted, double end) {
      // Both machines break down at 12, the second one is repaired from 17 to 22
      Breakdown CreateBreakdown() => new Breakdown {
        TimeToFailure = Constant(12), RepairTime = Constant(5), RepairedBy = "technician", WhenInterrupted = whenInterrupted
      };
      var model = CreateLine(5, 1, new MachineNode { Id = "b", Processing = Constant(10), Breakdown = CreateBreakdown() });
      model.Nodes.Insert(0, new MachineNode { Id = "a", Processing = Constant(1), Breakdown = CreateBreakdown() });
      model.Connections.Add(Connect("a", "out"));
      model.Resources.Add(new ModelResource { Id = "technician" });
      model.Run.Duration = 33;
      var run = ModelRun.Create(model);
      var log = LogExits(run, "b");
      run.Run();

      Assert.Equal(new[] { end + ":in 1:b" }, log);
      Assert.Equal(10, run.Machines["b"].OutageTime.Mean);
      Assert.Equal(0, run.Machines["a"].Utilization.Max); // it was only broken
      Assert.Equal(1 / 33.0 * 10, run.Machines["b"].Downtime.Mean, 10);
      // without the time during which it was broken
      Assert.Equal((end - 5 - 10) / 33, run.Machines["b"].Utilization.Mean, 10);
      Assert.Equal(5, run.Resources["technician"].WaitingTime.Max);
    }

    [Fact]
    public void UnitsOfAMachineBreakDownSeparately() {
      var model = CreateLine(1, 2, new MachineNode {
        Id = "m", Capacity = 2, Processing = Constant(10),
        Breakdown = new Breakdown { TimeToFailure = Constant(5), RepairTime = Constant(4) }
      });
      model.Run.Duration = 8;
      var run = ModelRun.Create(model);
      run.Run();
      Assert.Equal(2, run.Machines["m"].Broken);
      Assert.Equal(0, run.Machines["m"].Working);
      Assert.Equal(2, run.Machines["m"].QueueLength.Current);
    }

    [Theory]
    [InlineData(BranchRouting.RoundRobin, "a b a b")]
    [InlineData(BranchRouting.LeastBusy, "a b b b")]
    [InlineData(BranchRouting.Weighted, "b b b b")]
    public void BranchesChooseTheNextNode(BranchRouting routing, string expected) {
      var model = CreateLine(2, 4, new BranchNode { Id = "branch", Routing = routing }, new DelayNode { Id = "a", Duration = Constant(20) });
      model.Nodes.Add(new DelayNode { Id = "b", Duration = Constant(1) });
      model.Connections.Add(Connect("branch", "b"));
      model.Connections.Add(Connect("b", "out"));
      if (routing == BranchRouting.Weighted) model.Connections[1].Weight = 0;
      var run = ModelRun.Create(model);
      var log = new List<string>();
      run.GetStep("a").Entered += (_, __) => log.Add("a");
      run.GetStep("b").Entered += (_, __) => log.Add("b");
      run.Run();
      Assert.Equal(expected, string.Join(" ", log));
      Assert.Equal(4, run.TimeInSystem.Count);
    }

    [Fact]
    public void ImportantEntitiesAreProcessedFirst() {
      var model = CreateLine(1, 3, new MachineNode { Id = "m", Processing = Constant(10) });
      model.Nodes.Add(new SourceNode { Id = "urgent", Interarrival = Constant(5), MaxCount = 1, Priority = 0, EntityName = "Urgent" });
      model.Connections.Add(Connect("urgent", "m"));
      var run = ModelRun.Create(model);
      var log = LogExits(run, "m");
      run.Run();
      Assert.Equal(new[] { "11:in 1:m", "21:Urgent 1:m", "31:in 2:m", "41:in 3:m" }, log);
    }

    [Fact]
    public void WarmUpIsNotIncludedInTheResults() {
      var model = CreateLine(10, 10, new DelayNode { Id = "d", Duration = Constant(5) });
      model.TimeUnit = ModelTimeUnit.Hours;
      model.Run.WarmUp = 50;
      model.Run.Duration = 60;
      var run = ModelRun.Create(model);
      run.Run();
      Assert.Equal(TimeSpan.FromHours(110), run.Environment.Now - run.Environment.StartDate);
      Assert.Equal(6, run.TimeInSystem.Count); // 55, 65, ..., 105
      Assert.Equal(5, run.TimeInSystem.Mean, 10);
      Assert.Equal(0.5, run.WIP.Mean, 10);
      Assert.Throws<InvalidOperationException>(() => run.Run());
    }

    [Fact]
    public void RunsAreIndependentOfEachOther() {
      var model = SimulationModel.Load(WorkshopFile);
      double Simulate(int? seed) {
        var run = ModelRun.Create(model, seed);
        run.Run();
        return run.TimeInSystem.Mean;
      }
      var first = Simulate(null);
      Assert.NotEqual(first, Simulate(43));
      Assert.Equal(first, Simulate(null));
    }
    #endregion

    #region Live
    // The times at which entities have left and all results
    private static List<string> Simulate(ModelRun run, Action simulate) {
      var log = LogExits(run, "done");
      simulate();
      Assert.True(run.IsFinished);
      Assert.True(log.Count > 9000);
      foreach (var x in run.Machines.Values)
        log.AddRange(new INumericMonitor[] { x.Utilization, x.Downtime, x.QueueLength, x.OutageTime }.Select(m => Math.Round(m.Mean, 9) + " " + m.Max));
      log.Add(run.TimeInSystem.Count + " " + run.TimeInSystem.Mean + " " + Math.Round(run.WIP.Mean, 9) + " " + run.Now);
      return log;
    }

    [Fact]
    public void ResultsDoNotDependOnHowTheRunIsDivided() {
      var model = SimulationModel.Load(WorkshopFile);
      var run = ModelRun.Create(model);
      var expected = Simulate(run, run.Run);

      var sliced = ModelRun.Create(model);
      var random = new Random(1);
      Assert.Equal(expected, Simulate(sliced, () => {
        while (!sliced.IsFinished) {
          if (random.Next(3) > 0) sliced.AdvanceToNextEvents();
          else sliced.AdvanceTo(sliced.Now + random.NextDouble() * 20);
        }
      }));

      var live = new LiveRun(model);
      Assert.Equal(expected, Simulate(live.Run, () => {
        while (!live.Run.IsFinished) {
          if (random.Next(3) > 0) live.Step();
          else live.AdvanceTo(live.Run.Now + random.NextDouble() * 200);
        }
      }));

      var unchanged = ModelRun.Create(model);
      Assert.Equal(expected, Simulate(unchanged, () => {
        while (!unchanged.IsFinished) {
          unchanged.AdvanceTo(unchanged.Now + random.NextDouble() * 200);
          unchanged.ChangeSettings(model);
        }
      }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EventsAtTheEndOfTheWarmUpBelongToTheResults(bool isStepwise) {
      // entities leave at 10, 20, ..., the one at the end of the run is not included
      var model = CreateLine(10, 10, new DelayNode { Id = "d", Duration = Constant(0) });
      model.Run.WarmUp = 20;
      model.Run.Duration = 30;
      var run = ModelRun.Create(model);
      while (!run.IsFinished) if (isStepwise) run.AdvanceToNextEvents(); else run.AdvanceTo(run.Now + 5);
      Assert.Equal(3, run.TimeInSystem.Count);
      Assert.Equal(50, run.Now);
      run.AdvanceToNextEvents();
      run.AdvanceTo(100);
      Assert.Equal(50, run.Now);
    }

    [Fact]
    public void StepsShowEveryChange() {
      var model = CreateLine(4, 2, new MachineNode {
        Id = "m", Name = "Mill", Processing = Constant(10),
        Breakdown = new Breakdown { TimeToFailure = Constant(12), RepairTime = Constant(5), RepairedBy = "technician" }
      }, new DelayNode { Id = "d", Duration = Constant(1) });
      model.Resources.Add(new ModelResource { Id = "technician" });
      model.Run.Duration = 28;
      var live = new LiveRun(model);
      Assert.Equal(new[] { "technician", "in", "m", "d", "out" }, live.InitialStates.Select(x => x.Id));

      string Join(IEnumerable<LiveItem> items) => string.Join("+", items.Select(x => x.Id ?? x.Name));
      var log = new List<string>();
      while (!live.Run.IsFinished) {
        var changes = live.Step();
        Assert.True(changes.Select(x => x.Time).Distinct().Count() <= 1);
        log.Add(live.Run.Now + ": " + string.Join(", ", changes.Select(x => $"{x.Id} {x.Total} {Join(x.WaitingItems)}|{Join(x.ActiveItems)}{(x.Broken > 0 ? " broken" : "")}")));
      }
      Assert.Equal(new[] {
        "4: in 1 |, m 0 |in/1",
        "8: in 2 |, m 0 in/2|in/1",
        "12: technician 0 |Mill, m 0 in/1+in/2| broken",
        "17: technician 0 |, m 0 in/2|in/1",
        "19: m 0 |in/2, d 0 |in/1",
        "20: d 0 |, out 1 |in/1",
        "28: "
      }, log);
    }

    [Fact]
    public void SlicesContainAllChangesUntilTheirEnd() {
      var model = CreateLine(4, 20, new DelayNode { Id = "d", Duration = Constant(100) });
      var live = new LiveRun(model);
      Assert.Empty(live.AdvanceTo(1e-12)); // less than a tick
      Assert.Empty(live.AdvanceTo(4));
      Assert.Equal(4, live.Run.Now);
      Assert.Equal(new[] { 4.0, 4, 8, 8 }, live.AdvanceTo(9).Select(x => x.Time));
      Assert.Equal(9, live.Run.Now);
      var last = live.AdvanceTo(81).Last();
      Assert.Equal(20, last.Active);
      Assert.Equal(LiveRun.MaxItems, last.ActiveItems.Count);
      Assert.Equal("in/1", last.ActiveItems[0].Id);

      // source and delay change at the same time, which is a single step
      Assert.Equal(new[] { 4.0, 4, 8, 8, 12, 12 }, new LiveRun(model).Step(3).Select(x => x.Time));
      Assert.Throws<ArgumentOutOfRangeException>(() => live.Step(0));
      while (!live.Run.IsFinished) live.AdvanceTo(double.PositiveInfinity);
      Assert.Empty(live.Step());
    }
    #endregion

    #region Changes during a run
    private static List<string> Simulate(SimulationModel model, string node, params (double Time, Action Change)[] changes) {
      var run = ModelRun.Create(model);
      var log = LogExits(run, node);
      foreach (var x in changes) {
        run.AdvanceTo(x.Time);
        x.Change();
        run.ChangeSettings(model);
      }
      run.AdvanceTo(double.PositiveInfinity);
      return log.Select(x => x.Substring(0, x.IndexOf(':'))).ToList();
    }

    [Fact]
    public void ChangedDurationsApplyToTheNextEntity() {
      var machine = new MachineNode { Id = "m", Processing = Constant(4) };
      Assert.Equal(new[] { "14", "21", "31" }, Simulate(CreateLine(10, 3, machine), "m", (12, () => machine.Processing = Constant(1))));
      var delay = new DelayNode { Id = "d", Duration = Constant(4) };
      Assert.Equal(new[] { "14", "21", "31" }, Simulate(CreateLine(10, 3, delay), "d", (12, () => delay.Duration = new ConstantDuration { Value = 1 })));
    }

    [Fact]
    public void ChangedCapacitiesDoNotInterruptAnybody() {
      var machine = new MachineNode { Id = "m", Processing = Constant(10) };
      Assert.Equal(new[] { "11", "15", "15", "21" }, Simulate(CreateLine(1, 4, machine), "m", (5, () => machine.Capacity = 3)));
      machine.Capacity = 1;
      Assert.Equal(new[] { "11", "15", "15", "25" }, Simulate(CreateLine(1, 4, machine), "m", (5, () => machine.Capacity = 3), (6, () => machine.Capacity = 1)));

      // The breakdown at 12 has to wait until 21, because there are more entities than units
      machine = new MachineNode { Id = "m", Capacity = 2, Processing = Constant(20), Breakdown = new Breakdown { TimeToFailure = Constant(12), RepairTime = Constant(5) } };
      Assert.Equal(new[] { "21", "27" }, Simulate(CreateLine(1, 2, machine), "m", (5, () => machine.Capacity = 1)));
    }

    [Fact]
    public void MoreTechniciansRepairMoreMachines() {
      var model = CreateLine(1, 2, new MachineNode {
        Id = "m", Capacity = 2, Processing = Constant(10),
        Breakdown = new Breakdown { TimeToFailure = Constant(5), RepairTime = Constant(6), RepairedBy = "technician" }
      });
      model.Resources.Add(new ModelResource { Id = "technician" });
      model.Run.Duration = 14;
      var run = ModelRun.Create(model);
      run.AdvanceTo(7);
      Assert.Single(run.Resources["technician"].WaitingRequests);
      model.Resources[0].Capacity = 2;
      run.ChangeSettings(model);
      Assert.Empty(run.Resources["technician"].WaitingRequests);
      run.AdvanceTo(12);
      Assert.Equal(1, run.Machines["m"].Broken);
      run.AdvanceTo(13.5);
      Assert.Equal(0, run.Machines["m"].Broken);
    }

    [Fact]
    public void BreakdownsCanBeChanged() {
      var breakdown = new Breakdown { TimeToFailure = Constant(500), RepairTime = Constant(2) };
      var machine = new MachineNode { Id = "m", Name = "Mill", Processing = Constant(1), Breakdown = breakdown };
      var model = CreateLine(1000, 1, machine);
      model.Resources.Add(new ModelResource { Id = "technician" });
      var run = ModelRun.Create(model);
      var log = new List<string>();
      run.Machines["m"].Resource.Changed += (_, x) => {
        if (x.List == StateList.Active) log.Add((run.Machines["m"].Broken > 0 ? "broken " : "repaired ") + run.Now);
      };
      void Change(double time, Action change) {
        run.AdvanceTo(time);
        change();
        run.ChangeSettings(model);
      }
      Change(10, () => breakdown.TimeToFailure = Constant(5)); // does not wait until 500
      Change(23, () => machine.Breakdown = null); // the repair is completed
      Change(40, () => machine.Breakdown = breakdown);
      Change(46, () => { breakdown.RepairedBy = "technician"; breakdown.RepairTime = Constant(3); machine.Name = "Drill"; });
      run.AdvanceTo(53);
      Assert.Equal(1, run.Resources["technician"].InUse);
      Assert.Equal("Drill", run.Machines["m"].Name);
      run.AdvanceTo(56);
      Assert.Equal(new[] { "broken 15", "repaired 17", "broken 22", "repaired 24", "broken 45", "repaired 47", "broken 52", "repaired 55" }, log);
    }

    [Fact]
    public void MachineBreaksDownOnceIfBreakdownsAreSwitchedOffAndOn() {
      var breakdown = new Breakdown { TimeToFailure = Constant(5), RepairTime = Constant(20) };
      var machine = new MachineNode { Id = "m", Processing = Constant(1), Breakdown = breakdown };
      var model = CreateLine(1000, 1, machine);
      var run = ModelRun.Create(model);
      run.AdvanceTo(6);
      foreach (var x in new[] { null, breakdown, null, breakdown }) {
        machine.Breakdown = x;
        run.ChangeSettings(model);
      }
      run.AdvanceTo(24); // it is repaired at 25, and a second unit would have failed at 11
      Assert.Empty(run.Machines["m"].Resource.WaitingRequests);
      run.AdvanceTo(29);
      Assert.Equal(0, run.Machines["m"].Broken);
      run.AdvanceTo(31);
      Assert.Equal(1, run.Machines["m"].Broken);
    }

    [Fact]
    public void InterruptedWorkCanBeChanged() {
      // at 12, the entity has been processed for 2 (since 10), and at 26 for 6 (since 20), the repairs end at 14 and 28
      var machine = new MachineNode {
        Id = "m", Processing = Constant(8), Breakdown = new Breakdown { TimeToFailure = Constant(12), RepairTime = Constant(2) }
      };
      Assert.Equal(new[] { "20", "36" }, Simulate(CreateLine(10, 2, machine), "m", (15, () => machine.Breakdown.WhenInterrupted = InterruptedWork.Restart)));
    }

    [Fact]
    public void SourcesCanBeChanged() {
      var model = CreateLine(100, 2, new DelayNode { Id = "d", Duration = Constant(0) });
      var source = (SourceNode)model.Nodes[0];
      var run = ModelRun.Create(model);
      var log = LogExits(run, "d");
      void Change(double time, Action change) {
        run.AdvanceTo(time);
        change();
        run.ChangeSettings(model);
      }
      Change(5, () => source.Interarrival = Constant(10)); // does not wait until 100
      Change(18, () => source.EntityName = "Part"); // does not start again
      Change(40, () => source.MaxCount = 4); // it was finished
      Change(55, () => source.MaxCount = 3);
      Change(56, () => source.MaxCount = 4);
      Change(62, () => source.MaxCount = 1);
      run.Run();
      Assert.Equal(new[] { "15:in 1:d", "25:Part 2:d", "50:Part 3:d", "60:Part 4:d" }, log);
    }

    [Fact]
    public void BranchesCanBeChanged() {
      var branch = new BranchNode { Id = "branch" };
      var model = CreateLine(1, 9, branch, new DelayNode { Id = "a", Duration = Constant(1) });
      model.Nodes.Add(new DelayNode { Id = "b", Duration = Constant(1) });
      model.Connections.Add(Connect("branch", "b", 0));
      model.Connections.Add(Connect("b", "out"));
      var run = ModelRun.Create(model);
      var log = "";
      run.GetStep("a").Entered += (_, __) => log += "a";
      run.GetStep("b").Entered += (_, __) => log += "b";
      run.AdvanceTo(2.5);
      model.Connections[1].Weight = 0;
      model.Connections[3].Weight = 1;
      run.ChangeSettings(model);
      run.AdvanceTo(4.5);
      model.Connections[1].Weight = model.Connections[3].Weight = null;
      branch.Routing = BranchRouting.RoundRobin;
      for (var time = 4.5; time < 10; time++) {
        run.AdvanceTo(time);
        run.ChangeSettings(model); // the order continues
      }
      Assert.Equal("aabbababa", log);
    }

    [Fact]
    public void TheEndCanBeChanged() {
      var model = CreateLine(10, 100, new DelayNode { Id = "d", Duration = Constant(1) });
      model.Run.Duration = 35;
      var run = ModelRun.Create(model);
      run.Run();
      Assert.Equal(3, run.TimeInSystem.Count);
      model.Run.Duration = 55;
      run.ChangeSettings(model);
      Assert.False(run.IsFinished);
      run.AdvanceTo(45);
      Assert.Equal(4, run.TimeInSystem.Count);
      model.Run.Duration = 20;
      run.ChangeSettings(model);
      Assert.True(run.IsFinished);
      Assert.Equal(45, run.End);
    }

    public static TheoryData<string, Action<SimulationModel>> FixedSettings => new TheoryData<string, Action<SimulationModel>> {
      { "mill: The capacity", x => ((MachineNode)x.Nodes[1]).Capacity = 0 },
      { "during a run", x => x.TimeUnit = ModelTimeUnit.Hours },
      { "during a run", x => x.Run.Seed++ },
      { "during a run", x => x.Run.WarmUp++ },
      { "during a run", x => x.Resources.Add(new ModelResource { Id = "other" }) },
      { "during a run", x => x.Connections[1].To = "polisher" },
      { "during a run", x => x.Nodes[2] = new MachineNode { Id = "transport", Processing = Constant(1) } },
    };

    [Theory]
    [MemberData(nameof(FixedSettings), DisableDiscoveryEnumeration = true)]
    public void RejectedChangesDoNotAffectTheRun(string expected, Action<SimulationModel> change) {
      var run = ModelRun.Create(SimulationModel.Load(WorkshopFile));
      var other = ModelRun.Create(SimulationModel.Load(WorkshopFile));
      run.AdvanceTo(6000);
      var model = SimulationModel.Load(WorkshopFile);
      ((SourceNode)model.Nodes[0]).Interarrival = Constant(1);
      change(model);
      Assert.Contains(expected, Assert.Throws<ModelValidationException>(() => run.ChangeSettings(model)).Message);
      run.AdvanceTo(20000);
      other.AdvanceTo(20000);
      Assert.Equal(other.TimeInSystem.Mean, run.TimeInSystem.Mean);
      Assert.Equal(other.TimeInSystem.Count, run.TimeInSystem.Count);
    }

    [Fact]
    public void LiveRunShowsTheStatesAfterAChange() {
      var machine = new MachineNode { Id = "m", Processing = Constant(10) };
      var model = CreateLine(1, 3, machine);
      var live = new LiveRun(model);
      live.AdvanceTo(5);
      machine.Capacity = 2;
      var states = live.ChangeSettings(model);
      Assert.Equal(new[] { "in", "m", "out" }, states.Select(x => x.Id));
      Assert.All(states, x => Assert.Equal(5, x.Time));
      Assert.Equal((2, 1, 3), (states[1].Active, states[1].Waiting, states[0].Total));
      Assert.Equal(11, live.Step().First().Time);
    }
    #endregion

    #region Resources of entities
    private static SeizeNode Seize(string id, string resource) => new SeizeNode { Id = id, Resource = resource };
    private static ReleaseNode Release(string id, string resource) => new ReleaseNode { Id = id, Resource = resource };
    private static DelayNode Delay(string id, double duration) => new DelayNode { Id = id, Duration = Constant(duration) };

    private static SimulationModel AddResources(SimulationModel model, params string[] ids) {
      model.Resources.AddRange(ids.Select(x => new ModelResource { Id = x }));
      return model;
    }

    [Fact]
    public void RepairShopIsIdenticalToAHandwrittenModel() {
      TimeSpan Minutes(double x) => TimeSpan.FromMinutes(x);
      var env = new Simulation(42, Minutes(1)) { ThrowOnUnhandledFailure = true };
      var expected = new List<double>();
      // in contrast to the sample, urgent devices also obtain a bench first
      var benches = new PriorityResource(env, 6) { Utilization = new TimeSeriesMonitor(env, 0) };
      var technicians = new PreemptiveResource(env, 2) { Utilization = new TimeSeriesMonitor(env, 0) };
      var isRepaired = new EmpiricalNonUniform<bool>(new[] { true, false }, new[] { 9.0, 1.0 });
      var lost = 0;
      var shop = new Flow<(Part Part, double Priority)>()
        .Within(UNIF(Minutes(60), Minutes(180)), x => x.Attach(benches, d => d.Priority))
        .Delay(TRI(Minutes(2), Minutes(10), Minutes(6)))
        .RepeatWhile(x => !x.Part.IsDone, x => x
          .Attach(technicians, d => d.Priority, preempt: true, whenPreempted: PreemptionPolicy.Resume)
          .Delay(EXP(Minutes(30)))
          .Detach(technicians)
          .Do(d => d.Part.IsDone = env.Rand(isRepaired)))
        .Detach(benches)
        .Do(_ => expected.Add(env.NowD));
      shop.Left += (_, __) => lost++;
      shop.Create(env, EXP(Minutes(25)), () => (new Part(), 1));
      shop.Create(env, EXP(Minutes(100)), () => (new Part(), 0));
      env.Run(Minutes(144000));

      var model = SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", "RepairShop.json"));
      var live = new LiveRun(model);
      var actual = new List<double>();
      live.Run.GetStep("out").Exited += (_, __) => actual.Add(live.Run.Environment.NowD);
      var gaveUp = 0;
      while (!live.Run.IsFinished)
        foreach (var x in live.AdvanceTo(live.Run.Now + 1000)) if (x.Id == "bench") gaveUp = x.GaveUp;
      Assert.True(expected.Count > 5000);
      Assert.Equal(expected, actual);
      Assert.True(lost > 100);
      Assert.Equal(lost, gaveUp);
      Assert.Equal(((INumericMonitor)benches.Utilization).Mean, ((INumericMonitor)live.Run.Resources["benches"].Utilization).Mean, 9);
      Assert.Equal(((INumericMonitor)technicians.Utilization).Mean, ((INumericMonitor)live.Run.Resources["technicians"].Utilization).Mean, 9);
    }

    [Fact]
    public void KanbansInUseAreAsExpected() {
      var model = SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", "KanbanControl.json"));
      model.Run.Duration *= 3;
      var run = ModelRun.Create(model);
      run.Run();
      // M/M/1 with at most 15 orders in production
      var rho = 2.5 / 3.33;
      var expected = rho * (1 - Math.Pow(rho, 15)) / (1 - rho) / 15;
      Assert.Equal(expected, ((INumericMonitor)run.Resources["kanban"].Utilization).Mean, 2);
    }

    public static TheoryData<string> ModelFiles => new TheoryData<string>(Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Models")).Select(Path.GetFileName));

    [Theory]
    [MemberData(nameof(ModelFiles))]
    public void AllModelsOfTheSamplesCanBeSimulated(string file) {
      var run = ModelRun.Create(SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", file)));
      run.Run();
      var results = run.GetResults();
      Assert.True(results.Completed > 0 || results.Puts.Any(x => x.Obtained > 0)); // forklifts never leave
    }

    [Fact]
    public void ResourcesAreHeldAcrossSteps() {
      // the machine is blocked until the packer is available
      var model = AddResources(CreateLine(1, 3, Seize("1", "machine"), Delay("2", 2), Seize("3", "packer"), Release("4", "machine"), Delay("5", 5), Release("6", "packer")), "machine", "packer");
      Assert.Equal(new[] { "3", "8", "13" }, Simulate(model, "4"));
      Assert.Equal(new[] { "8", "13", "18" }, Simulate(model, "6"));
    }

    [Fact]
    public void ResourcesAreReleasedAtTheExit() {
      Assert.Equal(new[] { "6", "11", "16" }, Simulate(AddResources(CreateLine(1, 3, Seize("s", "r"), Delay("d", 5)), "r"), "out"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImpatientEntitiesLeave(bool isMachine) {
      // at 13, one obtains it just in time
      var patience = Constant(4);
      var model = isMachine
        ? CreateLine(3, 4, new MachineNode { Id = "m", Processing = Constant(10), Patience = patience })
        : AddResources(CreateLine(3, 4, new SeizeNode { Id = "m", Resource = "r", Patience = patience }, Delay("d", 10), Release("e", "r")), "r");
      Assert.Equal(new[] { "13", "23" }, Simulate(model, "out"));

      var live = new LiveRun(model);
      var states = new List<LiveState>();
      while (!live.Run.IsFinished) states.AddRange(live.AdvanceTo(double.PositiveInfinity));
      var node = states.Where(x => x.Id == "m").ToList();
      Assert.Equal(new[] { 10.0, 16 }, node.GroupBy(x => x.GaveUp).Where(x => x.Key > 0).Select(x => x.First().Time));
      Assert.Equal((0, 2), (node.Last().Waiting, node.Last().GaveUp));
      Assert.Equal(2, live.Run.TimeInSystem.Count);
      Assert.Equal(0, live.Run.WIP.Current);
    }

    [Fact]
    public void EntitiesThatGiveUpReleaseWhatTheyHold() {
      // the second one gives up at 9, just when the third one arrives
      var model = AddResources(CreateLine(3, 3, Seize("1", "a"), new SeizeNode { Id = "2", Resource = "b", Patience = Constant(3) }, Release("3", "a"), Delay("4", 100), Release("5", "b")), "a", "b");
      Assert.Equal(new[] { "3", "6", "9" }, Simulate(model, "1"));
      Assert.Equal(new[] { "3" }, Simulate(model, "2"));
      model.Nodes.OfType<SourceNode>().Single().Interarrival = Constant(1);
      // at 1, 2 and 3: the second one leaves at 5, and the third one waits for a until then
      Assert.Equal(new[] { "1", "2", "5" }, Simulate(model, "1"));
    }

    [Fact]
    public void PatienceCanBeChanged() {
      var machine = new MachineNode { Id = "m", Processing = Constant(10) };
      // Those at 6 and 9 wait without a limit, the one at 12 until 14, and the one at 15 without a limit again
      Assert.Equal(new[] { "13", "23", "33", "43" }, Simulate(CreateLine(3, 5, machine), "m",
        (10, () => machine.Patience = Constant(2)), (13.5, () => machine.Patience = null)));
    }

    [Fact]
    public void PatienceDoesNotApplyToInterruptedEntities() {
      Assert.Equal(new[] { "16" }, Simulate(CreateLine(1, 1, new MachineNode {
        Id = "m", Processing = Constant(10), Patience = Constant(1), Breakdown = new Breakdown { TimeToFailure = Constant(6), RepairTime = Constant(5) }
      }), "m"));
    }

    [Theory]
    [InlineData(false, InterruptedWork.Resume, "11", "21")]
    [InlineData(true, InterruptedWork.Resume, "14", "21")]
    [InlineData(true, InterruptedWork.Restart, "14", "24")]
    public void UrgentEntitiesInterruptOthers(bool interrupts, InterruptedWork whenInterrupted, params string[] expected) {
      var model = AddResources(CreateLine(1, 1, new SeizeNode {
        Id = "s", Resource = "r", InterruptsOthers = interrupts, WhenInterrupted = whenInterrupted
      }, Delay("d", 10), Release("e", "r")), "r");
      model.Nodes.Add(new SourceNode { Id = "urgent", Interarrival = Constant(4), MaxCount = 1, Priority = 0 });
      model.Connections.Add(Connect("urgent", "s"));
      Assert.Equal(expected, Simulate(model, "e"));
    }

    [Theory]
    [InlineData(false, 9, "11")] // repaired from 11 to 14
    [InlineData(true, 3, "17")] // repaired from 5 to 8, and from 13 to 16
    public void RepairsInterruptEntities(bool interrupts, double outage, string end) {
      var model = AddResources(CreateLine(1, 1, Seize("s", "r"), Delay("d", 10), Release("e", "r")), "r");
      model.Run.Duration = 18;
      model.Nodes.Add(new MachineNode { Id = "m", Processing = Constant(1), Breakdown = new Breakdown {
        TimeToFailure = Constant(5), RepairTime = Constant(3), RepairedBy = "r", InterruptsOthers = interrupts
      } });
      model.Nodes.Add(new SourceNode { Id = "other", Interarrival = Constant(1000) });
      model.Connections.Add(Connect("other", "m"));
      model.Connections.Add(Connect("m", "out"));
      var run = ModelRun.Create(model);
      var log = LogExits(run, "e");
      run.Run();
      Assert.Equal(new[] { end + ":in 1:e" }, log);
      Assert.Equal(outage, run.Machines["m"].OutageTime.Max);
    }

    [Fact]
    public void LiveRunShowsWhoHoldsAResource() {
      var model = AddResources(CreateLine(1, 3, Seize("s", "r"), Delay("d", 10), Release("e", "r")), "r");
      var live = new LiveRun(model);
      Assert.Equal(new[] { "r", "in", "s", "d", "out" }, live.InitialStates.Select(x => x.Id));
      var states = live.AdvanceTo(5).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.Last());
      Assert.Equal("in/1", states["r"].ActiveItems.Single().Id);
      Assert.Equal(new[] { "in/2", "in/3" }, states["r"].WaitingItems.Select(x => x.Id));
      Assert.Equal(new[] { "in/2", "in/3" }, states["s"].WaitingItems.Select(x => x.Id));
      Assert.Equal("in/1", states["d"].ActiveItems.Single().Id);
    }

    public static TheoryData<string, ModelNode[]> InvalidResources => new TheoryData<string, ModelNode[]> {
      { "1: A resource must be chosen", new ModelNode[] { Seize("1", null) } },
      { "1: The resource x does not exist", new ModelNode[] { Seize("1", "x") } },
      { "1: Entities can arrive that do not hold r", new ModelNode[] { Release("1", "r") } },
      { "2: Entities can arrive that already hold r", new ModelNode[] { Seize("1", "r"), Seize("2", "r") } },
      { "1: The patience must be greater", new ModelNode[] { new SeizeNode { Id = "1", Resource = "r", Patience = Constant(0) } } },
      { "m: The patience: The mean", new ModelNode[] { new MachineNode { Id = "m", Processing = Constant(1), Patience = new NormalDuration { StandardDeviation = 1 } } } },
    };

    [Theory]
    [MemberData(nameof(InvalidResources), DisableDiscoveryEnumeration = true)]
    public void InvalidUseOfResourcesIsFound(string expected, ModelNode[] nodes) {
      Assert.Contains(expected, GetProblems(AddResources(CreateLine(1, 1, nodes), "r")));
    }

    [Fact]
    public void ResourcesOnlySomeEntitiesHoldAreFound() {
      var model = AddResources(CreateLine(1, 9, new BranchNode { Id = "b" }, Seize("s", "r"), Delay("d", 1), Release("e", "r")), "r");
      Assert.Empty(GetProblems(model));
      model.Connections.Add(Connect("b", "d", 0)); // the weight may be changed later
      Assert.Contains("e: Entities can arrive that do not hold r", GetProblems(model));
      model = AddResources(CreateLine(1, 9, Seize("s", "r"), Release("e", "r"), new BranchNode { Id = "b" }), "r");
      model.Connections.Add(Connect("b", "s"));
      Assert.Contains("Entities can return", GetProblems(model));
    }

    [Fact]
    public void HeldResourceCannotBeChangedDuringARun() {
      var model = AddResources(CreateLine(1, 9, Seize("s", "r"), Delay("d", 1), Release("e", "r")), "r", "other");
      var run = ModelRun.Create(model);
      run.AdvanceTo(5);
      ((SeizeNode)model.Nodes[1]).Resource = ((ReleaseNode)model.Nodes[3]).Resource = "other";
      Assert.Contains("s: The resource cannot be changed", Assert.Throws<ModelValidationException>(() => run.ChangeSettings(model)).Message);
    }
    #endregion

    #region Storages, loops, batches and parts
    private static Connection Way(string from, string to, ConnectionRole role) => new Connection { From = from, To = to, Role = role };
    private static MachineNode Machine(string id, double processing) => new MachineNode { Id = id, Processing = Constant(processing) };
    private static PutNode Put(string id, int count = 1, FullStorage whenFull = FullStorage.Wait) => new PutNode { Id = id, Storage = "s", Count = count, WhenFull = whenFull };
    private static TakeNode Take(string id, int count = 1, ModelDuration patience = null) => new TakeNode { Id = id, Storage = "s", Count = count, Patience = patience };
    private static SimulationModel AddStorage(SimulationModel model, int? capacity = null, int initial = 0) {
      model.Storages.Add(new ModelStorage { Id = "s", Capacity = capacity, Initial = initial });
      return model;
    }
    // Another source "in2" -> the node -> "out"
    private static SimulationModel AddSource(SimulationModel model, double interarrival, int count, ModelNode node, double priority = 1) {
      model.Nodes.Add(new SourceNode { Id = "in" + model.Nodes.Count, Interarrival = Constant(interarrival), MaxCount = count, Priority = priority });
      model.Connections.Add(Connect(model.Nodes[^1].Id, node.Id));
      model.Nodes.Add(node);
      model.Connections.Add(Connect(node.Id, "out"));
      return model;
    }

    [Fact]
    public void EntitiesWaitForItems() {
      // items are added at 1, 2, ... 6, orders arrive at 2 and 4 and take 3 of them
      var model = AddSource(AddStorage(CreateLine(1, 6, Put("p"))), 2, 2, Take("t", 3));
      Assert.Equal(new[] { "3", "6" }, Simulate(model, "t"));
      var results = GetResults(model);
      AssertStatistic(1.5, 2, results.Takes[0].WaitingTime);
      Assert.Equal(2, results.Takes[0].Obtained);
      Assert.Equal(6, results.Puts[0].Obtained);
      AssertStatistic(1 / 6.0, 1, results.Storages[0].StorageTime); // only the first one is not taken immediately
    }

    [Fact]
    public void LevelIsAsCalculated() {
      // 2 at the beginning, 3 from 10, 1 from 20, 0 from 40
      var model = AddSource(AddSource(AddStorage(CreateLine(10, 1, Put("p")), initial: 2), 20, 1, Take("a", 2)), 40, 1, Take("b"));
      AssertStatistic((2 * 10 + 3 * 10 + 1 * 20) / 100.0, 3, GetResults(model, 100).Storages[0].Level);
      // the oldest ones are taken first
      AssertStatistic((20 + 20 + 30) / 3.0, 30, GetResults(model, 100).Storages[0].StorageTime);
    }

    [Theory]
    [InlineData(FullStorage.Wait, "1", "2", "11", "21")]
    [InlineData(FullStorage.GiveUp, "1", "2")]
    public void StoragesMayBeFull(FullStorage whenFull, params string[] expected) {
      var model = AddSource(AddStorage(CreateLine(1, 4, Put("p", whenFull: whenFull)), 2), 11, 1, Take("t"));
      model = AddSource(model, 21, 1, Take("t2"));
      Assert.Equal(expected, Simulate(model, "p"));
      Assert.Equal(whenFull == FullStorage.Wait ? 0 : 2, GetResults(model).GaveUp);
    }

    [Fact]
    public void ItemsAreAddedTogetherOrNotAtAll() {
      var model = AddStorage(CreateLine(1, 3, Put("p", 2, FullStorage.GiveUp)), 5);
      var run = ModelRun.Create(model);
      run.Run();
      Assert.Equal(4, run.Storages["s"].Count);
      Assert.Equal(1, run.GetResults().GaveUp);
    }

    [Fact]
    public void ThoseThatGiveUpMayContinue() {
      // the machine is busy from 1 to 11, the others wait until 5 and 6
      var machine = Machine("m", 10);
      machine.Patience = Constant(3);
      var model = CreateLine(1, 3, machine);
      model.Nodes.Add(Delay("other", 1));
      model.Connections.Add(Way("m", "other", ConnectionRole.GaveUp));
      model.Connections.Add(Connect("other", "out"));
      var run = ModelRun.Create(model);
      var log = LogExits(run, "other", "out");
      run.Run();
      Assert.Equal(new[] { "6:in 2:other", "6:in 2:out", "7:in 3:other", "7:in 3:out", "11:in 1:out" }, log);
      var results = run.GetResults();
      Assert.Equal(1, results.Machines[0].Processed);
      Assert.Equal(2, results.Machines[0].GaveUp);
      AssertStatistic(0, 0, results.Machines[0].WaitingTime);
      Assert.Equal(3, results.Completed);
    }

    [Fact]
    public void ItemsAreReturnedByThoseThatGiveUp() {
      // The first one has 2 of 3 items and gives up at 6, so that the second one gets them
      var model = AddSource(AddStorage(CreateLine(1, 1, Take("t", 3, Constant(5))), 2, 2), 3, 1, Take("t2", 2));
      var run = ModelRun.Create(model);
      var log = LogExits(run, "t", "t2");
      run.Run();
      Assert.Equal(new[] { "6:in3 1:t2" }, log);
      Assert.Equal(0, run.Storages["s"].Count);
    }

    [Fact]
    public void ImportantEntitiesObtainItemsFirst() {
      var model = AddSource(AddStorage(CreateLine(10, 2, Put("p"))), 1, 1, Take("t"));
      model = AddSource(model, 2, 1, Take("urgent"), priority: 0);
      Assert.Equal(new[] { "10" }, Simulate(model, "urgent"));
      Assert.Equal(new[] { "20" }, Simulate(model, "t"));
    }

    [Fact]
    public void CapacityOfAStorageCanBeChanged() {
      var model = AddStorage(CreateLine(1, 5, Put("p")), 1);
      Assert.Equal(new[] { "1", "10", "10", "20", "20" }, Simulate(model, "p",
        (10, () => model.Storages[0].Capacity = 3), (15, () => model.Storages[0].Capacity = 1), (20, () => model.Storages[0].Capacity = null)));
    }

    private static SimulationModel CreateLoop(int times, int? maxTimes = null) {
      var model = CreateLine(1, 2, Delay("work", 10), new RepeatNode { Id = "r", Times = times, MaxTimes = maxTimes });
      model.Connections.Add(Way("r", "work", ConnectionRole.Again));
      return model;
    }

    [Theory]
    [InlineData(1, "11", "12")]
    [InlineData(3, "31", "32")]
    public void StepsAreRepeated(int times, params string[] expected) => Assert.Equal(expected, Simulate(CreateLoop(times), "out"));

    [Fact]
    public void LoopsMayBeNested() {
      // (work 10, rest 1) x 2 x 3
      var model = CreateLoop(2);
      ((SourceNode)model.Nodes[0]).MaxCount = 1;
      model.Nodes.Add(new RepeatNode { Id = "outer", Times = 3 });
      model.Nodes.Add(Delay("rest", 1));
      model.Connections.RemoveAll(x => x.To == "out");
      model.Connections.AddRange(new[] { Connect("r", "rest"), Connect("rest", "outer"), Way("outer", "work", ConnectionRole.Again), Connect("outer", "out") });
      Assert.Equal(new[] { (1 + 3 * 21).ToString() }, Simulate(model, "out"));
    }

    [Fact]
    public void NumberOfRepetitionsMayBeRandom() {
      var model = CreateLoop(2, 5);
      ((SourceNode)model.Nodes[0]).MaxCount = 4000;
      model.Run.Duration = 5000;
      var run = ModelRun.Create(model);
      var counts = new Dictionary<int, int>();
      var entered = new Dictionary<ModelEntity, int>();
      run.GetStep("work").Entered += (x, _) => entered[x] = entered.GetValueOrDefault(x) + 1;
      run.GetStep("out").Exited += (x, _) => counts[entered[x]] = counts.GetValueOrDefault(entered[x]) + 1;
      run.Run();
      Assert.Equal(new[] { 2, 3, 4, 5 }, counts.Keys.OrderBy(x => x));
      Assert.All(counts.Values, x => Assert.InRange(x, 900, 1100));
    }

    private static MachineNode CreateOven(int size, double? maxWait = null) {
      var result = Machine("oven", 10);
      result.BatchSize = size;
      result.MaxBatchWait = maxWait;
      return result;
    }

    [Fact]
    public void BatchesAreProcessedTogether() {
      // The batches are complete at 3 and 6, the last entity waits from 7 to 12 and then for the oven until 23
      var model = CreateLine(1, 7, CreateOven(3, 5));
      Assert.Equal(new[] { "13", "13", "13", "23", "23", "23", "33" }, Simulate(model, "out"));
      var oven = GetResults(model, 100).Machines[0];
      Assert.Equal(7, oven.Processed);
      AssertStatistic(7 / 3.0, 3, oven.BatchSize);
      AssertStatistic(0.3, 1, oven.Utilization);
      var waits = new[] { 2, 1, 0, 9, 8, 7, 16 };
      AssertStatistic(waits.Average(), 16, oven.WaitingTime);
      AssertStatistic(waits.Sum() / 100.0, 4, oven.Queue);
    }

    [Fact]
    public void IncompleteBatchesWaitWithoutALimit() => Assert.Equal(new[] { "13", "13", "13" }, Simulate(CreateLine(1, 5, CreateOven(3)), "out"));

    [Theory]
    [InlineData(InterruptedWork.Resume, "13")]
    [InlineData(InterruptedWork.Restart, "18")]
    public void BatchesAreInterruptedByBreakdowns(InterruptedWork whenInterrupted, string end) {
      // processed from 2 to 7 and again from 12
      var oven = CreateOven(2);
      oven.Processing = Constant(6);
      oven.Breakdown = new Breakdown { TimeToFailure = Constant(7), RepairTime = Constant(5), WhenInterrupted = whenInterrupted };
      Assert.Equal(new[] { end, end }, Simulate(CreateLine(1, 2, oven), "out"));
    }

    [Fact]
    public void BatchesAreAsImportantAsTheirMostImportantEntity() {
      // the oven is busy until 12, the batch with the urgent entity arrives last
      var oven = CreateOven(2);
      var model = CreateLine(1, 5, oven);
      model.Nodes.Add(new SourceNode { Id = "urgent", Interarrival = Constant(5.5), MaxCount = 1, Priority = 0 });
      model.Connections.Add(Connect("urgent", "oven"));
      var run = ModelRun.Create(model);
      var log = LogExits(run, "out");
      run.Run();
      Assert.Equal(new[] { "12:in 1:out", "12:in 2:out", "22:in 5:out", "22:urgent 1:out", "32:in 3:out", "32:in 4:out" }, log);
    }

    [Fact]
    public void ABatchIsCompletedWithThePreviousSize() {
      // 1 and 2 already wait for a third one, afterwards there are 2 per batch
      var oven = CreateOven(3);
      var model = CreateLine(1, 5, oven);
      oven.Capacity = 5;
      Assert.Equal(new[] { "13", "13", "13", "15", "15" }, Simulate(model, "out", (2.5, () => oven.BatchSize = 2)));
    }

    [Fact]
    public void LiveRunShowsBatches() {
      var live = new LiveRun(CreateLine(1, 5, CreateOven(3)));
      var oven = live.AdvanceTo(2.5).Last(x => x.Id == "oven");
      Assert.Equal((2, 0), (oven.Waiting, oven.Active));
      oven = live.AdvanceTo(5.5).Last(x => x.Id == "oven");
      Assert.Equal((2, 3), (oven.Waiting, oven.Active));
      Assert.Equal(new[] { "in 4", "in 5" }, oven.WaitingItems.Select(x => x.Name));
      Assert.Equal(new[] { "in 1", "in 2", "in 3" }, oven.ActiveItems.Select(x => x.Name));
    }

    // "in" -> split -> the nodes of each part -> join -> "after" -> "out"
    private static SimulationModel CreateSplit(int count, params ModelNode[][] parts) {
      var model = CreateLine(1, count, new SplitNode { Id = "split" });
      model.Connections.RemoveAt(1);
      model.Nodes.AddRange(new ModelNode[] { new JoinNode { Id = "join" }, Delay("after", 1) });
      foreach (var part in parts) {
        model.Nodes.AddRange(part);
        var ids = part.Select(x => x.Id).Prepend("split").Append("join").ToList();
        model.Connections.AddRange(ids.Zip(ids.Skip(1), (from, to) => Connect(from, to)));
      }
      model.Connections.AddRange(new[] { Connect("join", "after"), Connect("after", "out") });
      return model;
    }

    [Fact]
    public void PartsMoveAtTheSameTime() {
      var model = CreateSplit(2, new ModelNode[] { Machine("a", 5) }, new ModelNode[] { Delay("b", 3), Delay("c", 4) }, new ModelNode[0]);
      // a: 1 to 6 and 6 to 11, b and c: 1 to 8 and 2 to 9
      Assert.Equal(new[] { "9", "12" }, Simulate(model, "out"));
      var results = GetResults(model);
      Assert.Equal(2, results.Completed);
      AssertStatistic((8 + 10) / 2.0, 10, results.TimeInSystem);
      Assert.Equal(2, results.Wip.Max); // parts are not counted

      var live = new LiveRun(model);
      var states = live.AdvanceTo(3).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.Last());
      Assert.Equal(2, states["split"].Active);
      Assert.Equal(("in/1.1", "in 1.1"), (states["a"].ActiveItems[0].Id, states["a"].ActiveItems[0].Name));
      Assert.Equal(new[] { "in 1.2", "in 2.2" }, states["b"].ActiveItems.Select(x => x.Name));
    }

    [Fact]
    public void PartsMayBeSplitAgain() {
      var model = CreateSplit(1, new ModelNode[] { Delay("a", 2) }, new ModelNode[] { new SplitNode { Id = "split2" }, Delay("b", 5), new JoinNode { Id = "join2" }, Delay("c", 3) });
      model.Nodes.Add(Delay("d", 6));
      model.Connections.AddRange(new[] { Connect("split2", "d"), Connect("d", "join2") });
      var run = ModelRun.Create(model);
      var log = LogExits(run, "b", "d", "c", "out");
      run.Run();
      Assert.Equal(new[] { "6:in 1.2.1:b", "7:in 1.2.2:d", "10:in 1.2:c", "11:in 1:out" }, log);
    }

    [Fact]
    public void ResourcesAreKeptWhileAnEntityIsSplitUp() {
      var model = AddResources(CreateSplit(2, new ModelNode[] { Delay("a", 5) }, new ModelNode[] { Seize("x", "worker"), Delay("b", 3) }), "dock", "worker");
      model.Nodes.AddRange(new ModelNode[] { Seize("dock1", "dock"), Release("dock2", "dock") });
      model.Connections.RemoveAll(x => x.To == "split" || x.To == "out");
      model.Connections.AddRange(new[] { Connect("in", "dock1"), Connect("dock1", "split"), Connect("after", "dock2"), Connect("dock2", "out") });
      // the worker is released at the join
      Assert.Equal(new[] { "7", "13" }, Simulate(model, "out"));
      AssertStatistic(0.6, 1, GetResults(model, 10).Resources[1].Utilization);
    }

    [Fact]
    public void ImpatientPartsEndAlone() {
      var machine = Machine("a", 10);
      machine.Patience = Constant(2);
      var model = CreateSplit(2, new ModelNode[] { machine }, new ModelNode[] { Delay("b", 3) });
      Assert.Equal(new[] { "6", "12" }, Simulate(model, "out"));
      Assert.Equal((1, 2), (GetResults(model).GaveUp, GetResults(model).Completed));
    }

    [Fact]
    public void BicycleFactoryIsIdenticalToAHandwrittenModel() {
      TimeSpan Minutes(double x) => TimeSpan.FromMinutes(x);
      var env = new Simulation(42, Minutes(1)) { ThrowOnUnhandledFailure = true };
      Resource painter = new Resource(env), oven = new Resource(env), mechanic = new Resource(env), inspector = new Resource(env), clerk = new Resource(env), wheelMaker = new Resource(env);
      var wheels = new Store<object>(env, 30);
      var expected = new List<double>();
      var sizes = new List<double>();
      var sold = 0;
      new Flow<Part>()
        .Attach(painter).Delay(TRI(Minutes(5), Minutes(12))).Detach(painter)
        .InBatches(6, Minutes(60), batch => batch.Attach(oven).Do(x => sizes.Add(x.Count)).Delay(Minutes(45)).Detach(oven))
        .Attach(mechanic).Take(wheels, 2, (_, __) => { }).Delay(TRI(Minutes(6), Minutes(13))).Detach(mechanic)
        .InParallel(new Flow<Part>().Attach(inspector).Delay(TRI(Minutes(4), Minutes(10))), new Flow<Part>().Attach(clerk).Delay(EXP(Minutes(5))))
        .Do(_ => expected.Add(env.NowD))
        .Create(env, EXP(Minutes(12)), () => new Part());
      new Flow<object>()
        .Attach(wheelMaker).Delay(TRI(Minutes(3), Minutes(6))).Detach(wheelMaker)
        .Queue(wheels, whenFull: x => x.Do(_ => sold++))
        .Create(env, EXP(Minutes(5.5)), () => new object());
      env.Run(Minutes(144000));

      var run = ModelRun.Create(SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", "BicycleFactory.json")));
      var actual = new List<double>();
      run.GetStep("bicycles").Exited += (_, __) => actual.Add(run.Environment.NowD);
      run.Run();
      Assert.True(expected.Count > 10000);
      Assert.Equal(expected, actual);
      var results = run.GetResults();
      Assert.Equal(sold, results.Puts[0].GaveUp);
      AssertStatistic(sizes.Average(), 6, results.Machines.Single(x => x.Id == "oven").BatchSize);
    }

    [Fact]
    public void VehiclesMayCirculateForever() {
      // two vehicles need 10 for a round trip
      var model = AddStorage(CreateLine(1, 2, Take("t"), Delay("drive", 10)), initial: 100);
      model.Nodes.RemoveAt(3);
      model.Connections[^1].To = "t";
      Assert.Empty(ModelValidator.Validate(model));
      var results = GetResults(model, 100);
      Assert.Equal(20, results.Takes[0].Obtained);
      Assert.Equal(0, results.Completed);
      Assert.Contains("There is no way to an exit", GetProblems(CreateEndless()));

      SimulationModel CreateEndless() {
        var endless = CreateLine(1, 1, Delay("a", 1), Delay("b", 1));
        endless.Connections[^1].To = "a";
        return endless;
      }
    }

    public static TheoryData<string, SimulationModel> InvalidStructures {
      get {
        SimulationModel Change(SimulationModel model, Action<SimulationModel> change) { change(model); return model; }
        ModelNode[] Part(params ModelNode[] nodes) => nodes;
        SimulationModel CreateParts() => CreateSplit(1, Part(Delay("a", 1)), Part(Delay("b", 1)));
        MachineNode impatient = CreateOven(2), hurried = CreateOven(2, 0);
        impatient.Patience = Constant(1);
        return new TheoryData<string, SimulationModel> {
          { "p: The storage s does not exist", CreateLine(1, 1, Put("p")) },
          { "t: A storage must be chosen", CreateLine(1, 1, new TakeNode { Id = "t" }) },
          { "p: The number of items", AddStorage(CreateLine(1, 1, Put("p", 0))) },
          { "s: There are more items", AddStorage(CreateLine(1, 1, Put("p")), 1, 2) },
          { "s: The capacity", AddStorage(CreateLine(1, 1, Put("p")), 0) },
          { "s: The id is used several times", AddStorage(CreateLine(1, 1, Delay("s", 1))) },
          { "oven: Entities cannot give up", CreateLine(1, 1, impatient) },
          { "oven: The time to wait for a batch", CreateLine(1, 1, hurried) },
          { "oven: The size of a batch", CreateLine(1, 1, CreateOven(0)) },
          { "r: Exactly one connection is required that leads back", CreateLine(1, 1, new RepeatNode { Id = "r" }) },
          { "r: The maximum number of times", CreateLoop(3, 2) },
          { "d: The connection to out has a role", Change(CreateLine(1, 1, Delay("d", 1)), x => x.Connections[1].Role = ConnectionRole.GaveUp) },
          { "split: At least two connections", CreateSplit(1, Part(Delay("a", 1))) },
          { "split: Parts can reach the exit out", Change(CreateParts(), x => x.Connections.Single(c => c.From == "a").To = "out") },
          { "join: Entities can arrive that were not split up", Change(CreateParts(), x => x.Connections[0].To = "a") },
          { "split: Parts can return", Change(CreateParts(), x => x.Connections.Single(c => c.From == "a").To = "split") },
          { "split: All parts must end at the same join", Change(CreateParts(), x => {
            x.Nodes.Add(new JoinNode { Id = "join2" });
            x.Connections.Single(c => c.From == "a").To = "join2";
            x.Connections.Add(Connect("join2", "after"));
          }) },
          { "x: resource can only be released after the join", Change(AddResources(CreateSplit(1, Part(Release("x", "resource")), Part(Delay("b", 1))), "resource"), x => {
            x.Nodes.Add(Seize("before", "resource"));
            x.Connections[0].To = "before";
            x.Connections.Add(Connect("before", "split"));
          }) },
          // everything between the split and the way back takes no time, otherwise it would be valid
          { "split: Entities can return to this node", CreateCircle(0) },
        };
      }
    }

    // A vehicle that takes and returns an item forever, with two parts in between
    private static SimulationModel CreateCircle(double duration) {
      var model = AddStorage(CreateSplit(1, new ModelNode[] { Delay("a", 0) }, new ModelNode[] { Delay("b", duration) }), initial: 1);
      model.Nodes.RemoveAll(x => x.Id == "after" || x.Id == "out");
      model.Connections.RemoveAll(x => x.From == "join" || x.From == "after" || x.From == "in");
      model.Nodes.AddRange(new ModelNode[] { Take("t"), Put("p") });
      model.Connections.AddRange(new[] { Connect("in", "t"), Connect("t", "split"), Connect("join", "p"), Connect("p", "t") });
      return model;
    }

    [Theory]
    [MemberData(nameof(InvalidStructures), DisableDiscoveryEnumeration = true)]
    public void InvalidStructuresAreFound(string expected, SimulationModel model) => Assert.Contains(expected, GetProblems(model));

    [Fact]
    public void ItIsSufficientIfOnePartTakesTime() {
      var model = CreateCircle(1);
      Assert.Empty(ModelValidator.Validate(model));
      Assert.InRange(GetResults(model, 100).Takes[0].Obtained, 99, 100);
    }

    [Fact]
    public void ShortLoopsMayTakeNoTime() {
      // unloads 20 items at once
      var model = AddStorage(CreateLine(1, 1, Put("p"), new RepeatNode { Id = "r", Times = 20 }));
      model.Connections.Add(Way("r", "p", ConnectionRole.Again));
      Assert.Empty(ModelValidator.Validate(model));
      var run = ModelRun.Create(model);
      run.Run();
      Assert.Equal(20, run.Storages["s"].Count);
    }

    [Fact]
    public void StructureCannotBeChangedDuringARun() {
      var oven = Machine("oven", 1);
      var model = AddStorage(CreateLine(1, 5, oven, Put("p")));
      model.Storages.Add(new ModelStorage { Id = "s2" });
      var run = ModelRun.Create(model);
      run.AdvanceTo(2);
      oven.BatchSize = 2;
      ((PutNode)model.Nodes[2]).Storage = "s2";
      var message = Assert.Throws<ModelValidationException>(() => run.ChangeSettings(model)).Message;
      Assert.Contains("oven: Whether it processes batches", message);
      Assert.Contains("p: The storage cannot", message);
    }
    #endregion

    #region Fast-forward
    [Theory]
    [InlineData("Workshop.json")]
    [InlineData("RepairShop.json")]
    [InlineData("BicycleFactory.json")]
    [InlineData("ForkliftTransport.json")]
    public void FastForwardLeadsToTheSameStatesAndResults(string file) {
      var model = SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", file));
      model.Run.Duration = 5000;
      var slow = new LiveRun(model);
      var expected = slow.InitialStates.ToDictionary(x => x.Id);
      while (!slow.Run.IsFinished) foreach (var x in slow.AdvanceTo(double.PositiveInfinity)) expected[x.Id] = x;

      var fast = new LiveRun(model);
      var actual = fast.InitialStates.ToDictionary(x => x.Id);
      foreach (var x in fast.AdvanceTo(1000)) actual[x.Id] = x;
      while (!fast.Run.IsFinished) {
        var states = fast.FastForward();
        Assert.Equal(states.Count, states.Select(x => x.Id).Distinct().Count());
        foreach (var x in states) actual[x.Id] = x;
      }
      Assert.Empty(fast.FastForward());
      string GetText(LiveState x, bool isExit) => string.Join("|", x.Waiting, x.Active, x.Broken, x.GaveUp, x.Total,
        string.Join(",", x.WaitingItems.Select(i => i.Name)), isExit ? "" : string.Join(",", x.ActiveItems.Select(i => i.Name)));
      var exits = model.Nodes.OfType<ExitNode>().Select(x => x.Id).ToHashSet(); // they list all that have arrived in the meantime
      foreach (var id in expected.Keys) Assert.Equal(GetText(expected[id], exits.Contains(id)), GetText(actual[id], exits.Contains(id)));
      Assert.Equal(System.Text.Json.JsonSerializer.Serialize(slow.Run.GetResults()), System.Text.Json.JsonSerializer.Serialize(fast.Run.GetResults()));
    }
    #endregion

    #region Results
    private static ModelResults GetResults(SimulationModel model, double until = double.PositiveInfinity) {
      var run = ModelRun.Create(model);
      run.AdvanceTo(until);
      return run.GetResults();
    }

    private static void AssertStatistic(double mean, double max, ResultStatistic actual) {
      Assert.Equal(mean, actual.Mean, 9);
      Assert.Equal(max, actual.Max, 9);
    }

    [Fact]
    public void ResultsOfAMachineAreAsCalculated() {
      // arrivals at 2, 4, 6, and 8; processed from 2 to 7 and from 7 to 12; the third one gives up at 10 and the last one waits
      var model = CreateLine(2, 4, new MachineNode { Id = "m", Processing = Constant(5), Patience = Constant(4) });
      model.Run.Duration = 11;
      var results = GetResults(model);
      Assert.Equal((11.0, 11.0, 1L, 1L), (results.Time, results.MeasuredTime, results.Completed, results.GaveUp));
      AssertStatistic(5, 5, results.TimeInSystem);
      AssertStatistic((5 + 7 + 4 + 3) / 11.0, 3, results.Wip);
      var machine = Assert.Single(results.Machines);
      Assert.Equal(("m", 1L, 1L), (machine.Id, machine.Processed, machine.GaveUp));
      AssertStatistic(9 / 11.0, 1, machine.Utilization);
      AssertStatistic(0, 0, machine.Downtime);
      AssertStatistic((3 + 4 + 3) / 11.0, 2, machine.Queue);
      AssertStatistic(1.5, 3, machine.WaitingTime); // 0 and 3
      Assert.Null(machine.OutageTime);
      var exit = Assert.Single(results.Exits);
      Assert.Equal(("out", 1L), (exit.Id, exit.Completed));
      AssertStatistic(5, 5, exit.TimeInSystem);
    }

    [Fact]
    public void ResultsOfAResourceAreAsCalculated() {
      // held from 1 to 5, 5 to 9, and 9 to 13
      var model = AddResources(CreateLine(1, 3, Seize("s", "r"), Delay("d", 4), Release("e", "r")), "r");
      model.Run.Duration = 20;
      var results = GetResults(model);
      var resource = Assert.Single(results.Resources);
      AssertStatistic(12 / 20.0, 1, resource.Utilization);
      AssertStatistic((3 + 6) / 20.0, 2, resource.Queue);
      AssertStatistic(3, 6, resource.WaitingTime);
      var seize = Assert.Single(results.Seizes);
      Assert.Equal(("s", 3L, 0L), (seize.Id, seize.Obtained, seize.GaveUp));
      AssertStatistic((3 + 6) / 20.0, 2, seize.Queue);
      AssertStatistic(3, 6, seize.WaitingTime);
      Assert.Empty(results.Machines);
    }

    [Fact]
    public void ResultsIncludeBreakdowns() {
      // broken from 6 to 11 and from 17 to 22, processed from 1 to 6 and from 11 to 16
      var model = CreateLine(1, 1, new MachineNode { Id = "m", Processing = Constant(10), Breakdown = new Breakdown { TimeToFailure = Constant(6), RepairTime = Constant(5) } });
      model.Run.Duration = 20;
      var machine = GetResults(model).Machines.Single();
      AssertStatistic(0.5, 1, machine.Utilization);
      AssertStatistic(8 / 20.0, 1, machine.Downtime);
      AssertStatistic(5, 5, machine.OutageTime);
      AssertStatistic(0, 0, machine.WaitingTime); // it was interrupted later
    }

    [Fact]
    public void ResultsDoNotIncludeTheWarmUp() {
      var model = CreateLine(2, 4, new MachineNode { Id = "m", Processing = Constant(5), Patience = Constant(1) });
      model.Run.WarmUp = 6;
      model.Run.Duration = 4;
      var results = GetResults(model, 5.5); // the second one has given up at 5
      Assert.Equal((0.0, 0L, 0L), (results.MeasuredTime, results.Completed, results.GaveUp));
      Assert.Null(results.Wip);
      Assert.Null(results.TimeInSystem);
      Assert.Null(results.Machines.Single().Utilization);
      results = GetResults(model); // the first one is completed and the third one starts at 7, the last one gives up at 9
      Assert.Equal((4.0, 1L, 1L), (results.MeasuredTime, results.Completed, results.GaveUp));
      AssertStatistic(1, 1, results.Machines.Single().Utilization);
      AssertStatistic((1 + 1) / 4.0, 1, results.Machines.Single().Queue);
    }

    [Fact]
    public void ResultsAreSeparateForEachExit() {
      var model = CreateLine(1, 4, new BranchNode { Id = "b", Routing = BranchRouting.RoundRobin });
      model.Nodes.Add(Delay("d", 3));
      model.Nodes.Add(new ExitNode { Id = "late" });
      model.Connections.Add(Connect("b", "d"));
      model.Connections.Add(Connect("d", "late"));
      var results = GetResults(model);
      Assert.Equal(new[] { ("out", 2L, 0.0), ("late", 2L, 3.0) }, results.Exits.Select(x => (x.Id, x.Completed, x.TimeInSystem.Mean)));
      AssertStatistic(1.5, 3, results.TimeInSystem);
    }

    [Fact]
    public void ResultsConsiderAChangedCapacity() {
      var model = AddResources(CreateLine(1, 1, Seize("s", "r"), Delay("d", 100)), "r");
      model.Resources[0].Capacity = 2;
      model.Run.Duration = 21;
      var run = ModelRun.Create(model);
      run.AdvanceTo(11);
      model.Resources[0].Capacity = 1;
      run.ChangeSettings(model);
      run.Run();
      AssertStatistic((10 * 0.5 + 10) / 21, 1, run.GetResults().Resources.Single().Utilization);
    }
    #endregion

    #region Files
    [Fact]
    public void SavedModelIsIdentical() {
      var model = SimulationModel.Load(WorkshopFile);
      ((MachineNode)model.Nodes[1]).Capacity = 7;
      model.Layout["mill"].X = 123.5;
      var json = model.ToJson();
      var loaded = SimulationModel.FromJson(json);
      Assert.Equal(json, loaded.ToJson());
      Assert.Equal(7, ((MachineNode)loaded.Nodes[1]).Capacity);
      Assert.Equal(123.5, loaded.Layout["mill"].X);
      Assert.Equal(7, loaded.Layout.Count);
      Assert.Equal(30, Assert.IsType<LogNormalDuration>(((MachineNode)loaded.Nodes[1]).Breakdown.RepairTime).StandardDeviation);
    }

    [Fact]
    public void TypeMayBeTheLastProperty() {
      var model = SimulationModel.FromJson("{ \"version\": 1, /* comment */ \"nodes\": [{ \"id\": \"x\", \"type\": \"exit\" }], }");
      Assert.Equal("x", Assert.IsType<ExitNode>(model.Nodes.Single()).Id);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{ \"version\": 2, \"unknown\": 1 }", "version 2")]
    [InlineData("{ \"version\": 1, \"node\": [] }", "node")]
    [InlineData("{ \"version\": 1, \"nodes\": [{ \"id\": \"x\" }] }")]
    [InlineData("{ \"version\": 1, \"nodes\": [{ \"type\": \"robot\" }] }", "robot")]
    [InlineData("{ \"version\": 1, \"timeUnit\": \"weeks\" }")]
    [InlineData("{ \"version\": 1")]
    public void InvalidFilesAreRejected(string json, string message = "") {
      var e = Assert.ThrowsAny<JsonException>(() => SimulationModel.FromJson(json));
      Assert.Contains(message, e.Message);
    }
    #endregion

    #region Validation
    [Fact]
    public void WorkshopIsValid() => Assert.Empty(ModelValidator.Validate(SimulationModel.Load(WorkshopFile)));

    [Fact]
    public void IncompleteModelsHaveProblems() {
      Assert.Contains("source", GetProblems(new SimulationModel()));
      Assert.NotEmpty(ModelValidator.Validate(SimulationModel.FromJson("{ \"version\": 1, \"run\": null, \"layout\": null }")));
      Assert.NotEmpty(ModelValidator.Validate(SimulationModel.FromJson("{ \"version\": 1, \"nodes\": [null], \"resources\": null }")));
      var model = new SimulationModel {
        Nodes = { new SourceNode(), new MachineNode { Id = "m", Breakdown = new Breakdown() }, new DelayNode { Id = "d" }, new BranchNode { Id = "b" }, new ExitNode() },
        Connections = { new Connection() }
      };
      Assert.NotEmpty(ModelValidator.Validate(model));
    }

    public static TheoryData<string, Action<SimulationModel>> InvalidChanges => new TheoryData<string, Action<SimulationModel>> {
      { "mill: The id", x => x.Resources[0].Id = "mill" },
      { "must have an id", x => x.Resources[0].Id = "" },
      { "technician: The capacity", x => x.Resources[0].Capacity = 0 },
      { "mill: The resource nobody", x => ((MachineNode)x.Nodes[1]).Breakdown.RepairedBy = "nobody" },
      { "mill: The processing time is missing", x => ((MachineNode)x.Nodes[1]).Processing = null },
      { "mill: The processing time: The mode", x => ((MachineNode)x.Nodes[1]).Processing = new TriangularDuration { Min = 1, Max = 2, Mode = 3 } },
      { "mill: The time to failure must be", x => ((MachineNode)x.Nodes[1]).Breakdown.TimeToFailure = Constant(0) },
      { "arrivals: The interarrival time must be", x => ((SourceNode)x.Nodes[0]).Interarrival = Constant(0) },
      { "arrivals: The interarrival time: The mean must be greater", x => ((SourceNode)x.Nodes[0]).Interarrival = new ExponentialDuration() },
      { "arrivals: The priority", x => ((SourceNode)x.Nodes[0]).Priority = double.NegativeInfinity },
      { "100 years", x => ((DelayNode)x.Nodes[2]).Duration = Constant(1e12) },
      { "transport: The duration: The value must not be negative", x => ((DelayNode)x.Nodes[2]).Duration = Constant(-1) },
      { "transport: The duration: The value must be a number", x => ((DelayNode)x.Nodes[2]).Duration = Constant(double.NaN) },
      { "transport: Exactly one connection", x => x.Connections.RemoveAt(2) },
      { "transport: Exactly one connection", x => x.Connections.Add(Connect("transport", "done")) },
      { "transport: Only the connections of a weighted branch", x => x.Connections[2].Weight = 1 },
      { "transport: The connection from transport to nowhere", x => x.Connections[2].To = "nowhere" },
      { "arrivals: A source", x => x.Connections[2].To = "arrivals" },
      { "done: An exit", x => x.Connections.Add(Connect("done", "mill")) },
      { "inspection: There are several", x => x.Connections[4].To = "polisher" },
      { "inspection: The weight", x => x.Connections[4].Weight = -1 },
      { "inspection: At least one connection must", x => x.Connections[4].Weight = x.Connections[5].Weight = 0 },
      { "polisher: There is no way to an exit", x => x.Connections[4].Weight = 0 },
      { "inspection: To choose the least busy", x => {
        ((BranchNode)x.Nodes[4]).Routing = BranchRouting.LeastBusy;
        x.Connections[4].Weight = x.Connections[5].Weight = null;
      } },
      { "inspection: Entities can return", x => ((MachineNode)x.Nodes[3]).Processing = Constant(0) },
      { "duration of the run", x => x.Run.Duration = 0 },
      { "warm-up", x => x.Run.WarmUp = -1 },
    };

    [Theory]
    [MemberData(nameof(InvalidChanges), DisableDiscoveryEnumeration = true)]
    public void ProblemsAreFound(string expected, Action<SimulationModel> change) {
      var model = SimulationModel.Load(WorkshopFile);
      change(model);
      Assert.Contains(expected, GetProblems(model));
      var e = Assert.Throws<ModelValidationException>(() => ModelRun.Create(model));
      Assert.Contains(expected, e.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1e-9)] // less than a tick
    public void AllValidDurationsCanBeSampled(double min) {
      var durations = new ModelDuration[] {
        Constant(3), new UniformDuration { Min = min, Max = 2 }, new TriangularDuration { Min = min, Mode = min, Max = 2 },
        new ExponentialDuration { Mean = 2 }, new LogNormalDuration { Mean = 2, StandardDeviation = 1 }, new NormalDuration { Mean = 2, StandardDeviation = 1 }
      };
      foreach (var unit in Enum.GetValues<ModelTimeUnit>())
        foreach (var x in durations) {
          var model = CreateLine(1, 100, new DelayNode { Id = "d", Duration = x });
          model.TimeUnit = unit;
          var run = ModelRun.Create(model);
          run.Run();
          Assert.Equal(100, run.TimeInSystem.Count);
          Assert.InRange(run.TimeInSystem.Mean, 0.3, 3.1);
        }
    }
    #endregion
  }
}
