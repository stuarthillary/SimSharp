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
using SimSharp.Visualization;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  /// <summary>
  /// Lots of wafers visit the same tools several times, once for each layer. The tools break down
  /// and are repaired by a few technicians. Is it better to buy another tool or to employ another technician?
  /// </summary>
  public class SemiconductorLineFlow {
    private const int Layers = 4;
    private const double UrgentRatio = 0.1;
    private const double ReworkRatio = 0.08; // Exposures that have to be repeated
    private static readonly Uniform Ratio = UNIF(0, 1);
    private static readonly ExponentialTime LotArrival = EXP(TimeSpan.FromHours(4.6));
    private static readonly TriangularTime Exposure = TRI(TimeSpan.FromHours(0.5), TimeSpan.FromHours(1.1));
    private static readonly TriangularTime Inspection = TRI(TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(20));
    private static readonly TriangularTime Etching = TRI(TimeSpan.FromHours(1), TimeSpan.FromHours(1.6));
    private static readonly TimeSpan Oxidation = TimeSpan.FromHours(4);
    private const int FurnaceSize = 6; // Lots
    private static readonly TimeSpan MaxFurnaceWait = TimeSpan.FromHours(12);
    private static readonly TimeSpan Warmup = TimeSpan.FromDays(60);
    private static readonly TimeSpan Duration = TimeSpan.FromDays(365);

    // Smaller values are more important
    private const double BreakdownPriority = 0, UrgentPriority = 1, NormalPriority = 2;

    private class Lot {
      public int Number { get; set; }
      public bool IsUrgent { get; set; }
      public int RemainingLayers { get; set; } = Layers;
      public bool IsExposed { get; set; }
      public double Priority => IsUrgent ? UrgentPriority : NormalPriority;
      public override string ToString() => (IsUrgent ? "\u26a1" : "") + Number;
    }

    private class Tool {
      public string Name { get; set; }
      public PreemptiveResource Resource { get; set; }
      public bool IsBroken { get; set; }
      public override string ToString() => Name;
    }

    private class Scenario {
      public string Name { get; set; }
      public int Technicians { get; set; } = 1;
      public int Scanners { get; set; } = 1;
      public int Etchers { get; set; } = 2;
      public bool HasBreakdowns { get; set; } = true;
    }

    private class Result {
      public double LotsPerWeek, WIP, NormalDays, UrgentDays, OutageHours, TechnicianWaitHours, Interruptions;
    }

    /// <param name="repetitions">The number of years to simulate for each scenario, at least 2.</param>
    /// <param name="replayFile">If given, a replay of the first two weeks of the current line is written to this HTML file.</param>
    public void Simulate(int repetitions = 20, string replayFile = null) {
      var currentLine = new Scenario { Name = "Current line" };
      var scenarios = new[] {
        currentLine,
        new Scenario { Name = "Second technician", Technicians = 2 },
        new Scenario { Name = "Second scanner", Scanners = 2 },
        new Scenario { Name = "Third etcher", Etchers = 3 },
        new Scenario { Name = "No breakdowns", HasBreakdowns = false },
      };
      Console.WriteLine("== Semiconductor line ==");
      Console.WriteLine("Means of {0} years, for the cycle time of normal lots with a confidence interval of 95%.", repetitions);
      Console.WriteLine("{0,-18} {1,9} {2,6} {3,17} {4,18} {5,10} {6,19} {7,13}", "", "Lots/week", "WIP",
        "Cycle time (days)", "Urgent lots (days)", "Outage (h)", "Technician wait (h)", "Interruptions");
      foreach (var scenario in scenarios) {
        var results = Enumerable.Range(1, repetitions).Select(seed => Run(scenario, seed)).ToList();
        double Mean(Func<Result, double> get) => results.Average(get);
        var mean = Mean(x => x.NormalDays);
        var interval = 1.96 * Math.Sqrt(results.Sum(x => Math.Pow(x.NormalDays - mean, 2)) / (repetitions - 1) / repetitions);
        Console.WriteLine("{0,-18} {1,9:F1} {2,6:F1} {3,10:F2} +/- {4:F2} {5,18:F2} {6,10:F1} {7,19:F1} {8,13:F0}", scenario.Name, Mean(x => x.LotsPerWeek), Mean(x => x.WIP),
          mean, interval, Mean(x => x.UrgentDays), Mean(x => x.OutageHours), Mean(x => x.TechnicianWaitHours), Mean(x => x.Interruptions));
      }
      if (replayFile != null) Run(currentLine, 1, replayFile);
    }

    private Result Run(Scenario scenario, int seed, string replayFile = null) {
      var env = new Simulation(randomSeed: seed, defaultStep: TimeSpan.FromHours(1)) { ThrowOnUnhandledFailure = true };
      var normal = new SampleMonitor();
      var urgent = new SampleMonitor();
      var outage = new SampleMonitor();
      var interruptions = new SampleMonitor();
      var technicianWait = new SampleMonitor();
      var wip = new TimeSeriesMonitor(env);
      var monitors = new IMonitor[] { normal, urgent, outage, interruptions, technicianWait, wip };

      Tool[] CreateTools(string name, int count) {
        return Enumerable.Range(1, count).Select(i => new Tool {
          Name = count > 1 ? name + " " + i : name, Resource = new PreemptiveResource(env) { InterruptTime = interruptions }
        }).ToArray();
      }
      var scanners = CreateTools("Scanner", scenario.Scanners);
      var etchers = CreateTools("Etcher", scenario.Etchers);
      var furnace = CreateTools("Furnace", 1).Single();
      var inspector = new PriorityResource(env);
      var technicians = new Resource(env, scenario.Technicians) { WaitingTime = technicianWait };

      if (scenario.HasBreakdowns) {
        foreach (var x in scanners) BreakDown(env, x, technicians, EXP(TimeSpan.FromHours(60)), EXP(TimeSpan.FromHours(6)), outage);
        foreach (var x in etchers) BreakDown(env, x, technicians, EXP(TimeSpan.FromHours(40)), EXP(TimeSpan.FromHours(5)), outage);
        BreakDown(env, furnace, technicians, EXP(TimeSpan.FromHours(100)), EXP(TimeSpan.FromHours(8)), outage);
      }

      // The exposure continues after a repair, but etching has to be done again. A lot that was
      // interrupted is the next one after the repair, only urgent lots may be processed before.
      var expose = scanners.Select(x => Use(x.Resource, Exposure, PreemptionPolicy.Resume)).ToArray();
      var etch = etchers.Select(x => Use(x.Resource, Etching, PreemptionPolicy.Restart)).ToArray();

      // Batches are only processed again as a whole
      var oxidation = new Flow<IReadOnlyList<Lot>>()
        .Attach(furnace.Resource, lots => lots.Min(x => x.Priority), whenPreempted: PreemptionPolicy.Restart)
        .Delay(Oxidation)
        .Detach(furnace.Resource);
      var batching = new BatchStep<Lot>(FurnaceSize, oxidation, MaxFurnaceWait);

      var line = new Flow<Lot>() { WIP = wip }
        .RepeatWhile(lot => --lot.RemainingLayers > 0, layer => layer
          .RepeatWhile(lot => !lot.IsExposed, x => x
            .Distribute(Routing.LeastBusy, expose)
            .Attach(inspector, lot => lot.Priority)
            .Delay(Inspection)
            .Detach(inspector)
            .Do(lot => lot.IsExposed = env.Rand(Ratio) >= ReworkRatio))
          .Do(lot => lot.IsExposed = false) // for the next layer
          .Distribute(Routing.LeastBusy, etch)
          .Then(batching))
        .Do((lot, context) => (lot.IsUrgent ? urgent : normal).Add(env.ToDouble(env.NowT - context.StartTime) / 24));
      var numLots = 0;
      line.Create(env, LotArrival, () => new Lot { Number = ++numLots, IsUrgent = env.Rand(Ratio) < UrgentRatio });

      if (replayFile != null) {
        // The steps above do not know about the replay
        var recorder = new Recorder(env);
        var (scene, dashboard) = CreateReplay(recorder, scanners, inspector, etchers, batching, oxidation, furnace, technicians, wip, normal, urgent);
        env.Run(TimeSpan.FromDays(14));
        recorder.SaveHtml(replayFile, "Semiconductor line", scene, dashboard);
        return null;
      }

      foreach (var x in monitors) x.Active = false;
      env.Run(Warmup);
      foreach (var x in monitors) x.Active = true;
      env.Run(Duration);
      return new Result {
        LotsPerWeek = (normal.Count + urgent.Count) / (Duration.TotalDays / 7),
        WIP = wip.Mean, NormalDays = normal.Mean, UrgentDays = urgent.Mean,
        OutageHours = outage.Mean, TechnicianWaitHours = technicianWait.Mean, Interruptions = interruptions.Count
      };
    }

    private static Flow<Lot> Use(PreemptiveResource tool, IDistribution<TimeSpan> duration, PreemptionPolicy whenPreempted) {
      return new Flow<Lot>()
        .Attach(tool, lot => lot.Priority, whenPreempted: whenPreempted)
        .Delay(duration)
        .Detach(tool);
    }

    /// <summary>
    /// Breakdowns are a flow as well: they take the tool from the lot and keep it until it is repaired.
    /// </summary>
    private static void BreakDown(Simulation env, Tool tool, Resource technicians, IDistribution<TimeSpan> timeToFailure, IDistribution<TimeSpan> repairTime, ISampleMonitor outage) {
      var repair = new Flow<Tool>() { LeadTime = outage }
        .Attach(tool.Resource, _ => BreakdownPriority, preempt: true)
        .Do(x => x.IsBroken = true)
        .Attach(technicians)
        .Delay(repairTime)
        .Detach(technicians)
        .Do(x => x.IsBroken = false)
        .Detach(tool.Resource);
      new Flow<Tool>().RepeatWhile(_ => true, x => x.Delay(timeToFailure).Then(repair)).Start(env, tool);
    }

    private static (Scene, Dashboard) CreateReplay(Recorder recorder, Tool[] scanners, PriorityResource inspector, Tool[] etchers,
        BatchStep<Lot> batching, Flow<IReadOnlyList<Lot>> oxidation, Tool furnace, Resource technicians, TimeSeriesMonitor wip, SampleMonitor normal, SampleMonitor urgent) {
      // The lots that wait until their batch is complete
      var collected = new List<Lot>();
      batching.Entered += (lot, _) => collected.Add(lot);
      oxidation.Entered += (lots, _) => collected.RemoveAll(lots.Contains);

      var lotShape = Shape.Rectangle(38, 24);
      Shape GetToolShape(string state) => Shape.Rectangle(110, 40, state == "broken" ? "tomato" : state == "working" ? "mediumseagreen" : "lightgray", showLabel: false);
      var scene = new Scene(1000, 440)
        .Text(20, 30, "1. Exposure").Text(530, 30, "2. Inspection, some lots return to 1.")
        .Text(20, 150, "3. Etching").Text(530, 150, "4. Oxidation in batches, then the next layer starts at 1.")
        .Text(20, 340, "Broken tools that wait for a technician").Text(530, 340, "In repair");

      void AddTool(string name, IObservableResource resource, Func<string> getState, double x, double y, Shape shape) {
        var track = recorder.Track(name, resource);
        var state = recorder.Track(name + " state", getState);
        scene.Draw(state, GetToolShape, x, y).Value(state, x - 54, y + 36, prefix: name + ": ", size: 13)
          // the next one is on the right
          .Entities(track, StateList.Waiting, x - 85, y, dx: -44, shape: shape, max: 8)
          .Entities(track, StateList.Active, x, y, shape: shape);
      }
      string GetState(Tool tool) => tool.IsBroken ? "broken" : tool.Resource.InUse > 0 ? "working" : "idle";

      for (var i = 0; i < scanners.Length; i++) {
        var tool = scanners[i];
        AddTool(tool.Name, tool.Resource, () => GetState(tool), 430, 65 + 70 * i, lotShape);
      }
      AddTool("Inspector", inspector, () => inspector.InUse > 0 ? "working" : "idle", 930, 65, lotShape);
      for (var i = 0; i < etchers.Length; i++) {
        var tool = etchers[i];
        AddTool(tool.Name, tool.Resource, () => GetState(tool), 430, 185 + 70 * i, lotShape);
      }
      for (var i = 0; i < FurnaceSize; i++) {
        var index = i;
        var name = recorder.Track("Batch place " + (i + 1), () => index < collected.Count ? collected[index].ToString() : "");
        scene.Draw(name, x => Shape.Rectangle(40, 26, x == "" ? "lightgray" : "steelblue", showLabel: false), 550 + 44 * i, 185)
          .Value(name, 536 + 44 * i, 190, size: 13, color: "white");
      }
      AddTool(furnace.Name, furnace.Resource, () => GetState(furnace), 930, 255, Shape.Rectangle(38, 24, "steelblue", showLabel: false));

      // A broken tool is displayed here and not where it is used, because these elements are the last ones
      var technicianTrack = recorder.Track("Technicians", technicians);
      var broken = Shape.Rectangle(80, 28, "tomato");
      scene
        .Entities(technicianTrack, StateList.Waiting, 60, 375, dx: 90, shape: broken)
        .Entities(technicianTrack, StateList.Active, 570, 375, dx: 90, shape: broken);

      var lots = recorder.Track("Lots in the line", wip);
      var normalTime = recorder.Track("Normal lots", normal);
      var urgentTime = recorder.Track("Urgent lots", urgent);
      scene.Value(lots, 20, 425, suffix: " lots in the line, \u26a1 = urgent, blue at the furnace = a batch of up to " + FurnaceSize + " lots");
      var dashboard = new Dashboard()
        .Line("Lots in the line", lots)
        .Line("Cycle time in days", normalTime, urgentTime)
        .Table("Statistics", lots, normalTime, urgentTime);
      return (scene, dashboard);
    }
  }
}
