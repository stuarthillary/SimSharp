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
    private const double BreakdownPriority = 0, InterruptedPriority = 1, UrgentPriority = 2, NormalPriority = 3;

    private class Lot {
      public bool IsUrgent { get; set; }
      public int RemainingLayers { get; set; } = Layers;
      public bool IsExposed { get; set; }
      /// <summary>A lot that was interrupted is still in the tool and has to be the next one after the repair.</summary>
      public bool IsInTool { get; set; }
      public double Priority => IsInTool ? InterruptedPriority : IsUrgent ? UrgentPriority : NormalPriority;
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
    public void Simulate(int repetitions = 20) {
      var scenarios = new[] {
        new Scenario { Name = "Current line" },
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
    }

    private Result Run(Scenario scenario, int seed) {
      var env = new Simulation(randomSeed: seed, defaultStep: TimeSpan.FromHours(1)) { ThrowOnUnhandledFailure = true };
      var normal = new SampleMonitor();
      var urgent = new SampleMonitor();
      var outage = new SampleMonitor();
      var interruptions = new SampleMonitor();
      var technicianWait = new SampleMonitor();
      var wip = new TimeSeriesMonitor(env);
      var monitors = new IMonitor[] { normal, urgent, outage, interruptions, technicianWait, wip };

      PreemptiveResource[] CreateTools(int count) {
        return Enumerable.Range(0, count).Select(_ => new PreemptiveResource(env) { InterruptTime = interruptions }).ToArray();
      }
      var scanners = CreateTools(scenario.Scanners);
      var etchers = CreateTools(scenario.Etchers);
      var furnace = CreateTools(1).Single();
      var inspector = new PriorityResource(env);
      var technicians = new Resource(env, scenario.Technicians) { WaitingTime = technicianWait };

      if (scenario.HasBreakdowns) {
        foreach (var x in scanners) BreakDown(env, x, technicians, EXP(TimeSpan.FromHours(60)), EXP(TimeSpan.FromHours(6)), outage);
        foreach (var x in etchers) BreakDown(env, x, technicians, EXP(TimeSpan.FromHours(40)), EXP(TimeSpan.FromHours(5)), outage);
        BreakDown(env, furnace, technicians, EXP(TimeSpan.FromHours(100)), EXP(TimeSpan.FromHours(8)), outage);
      }

      // The exposure continues after a repair, but etching has to be done again
      var expose = scanners.Select(x => Use(x, Exposure, PreemptionPolicy.Resume)).ToArray();
      var etch = etchers.Select(x => Use(x, Etching, PreemptionPolicy.Restart)).ToArray();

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
          .InBatches(FurnaceSize, MaxFurnaceWait, batch => batch
            // Batches are only processed again as a whole
            .Attach(furnace, lots => lots.Min(x => x.Priority), whenPreempted: PreemptionPolicy.Restart)
            .Do(lots => SetInTool(lots, true))
            .Delay(Oxidation)
            .Do(lots => SetInTool(lots, false))
            .Detach(furnace)))
        .Do((lot, context) => (lot.IsUrgent ? urgent : normal).Add(env.ToDouble(env.NowT - context.StartTime) / 24));
      line.Create(env, LotArrival, () => new Lot { IsUrgent = env.Rand(Ratio) < UrgentRatio });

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
        .Do(lot => lot.IsInTool = true)
        .Delay(duration)
        .Do(lot => lot.IsInTool = false)
        .Detach(tool);
    }

    private static void SetInTool(IEnumerable<Lot> lots, bool value) {
      foreach (var x in lots) x.IsInTool = value;
    }

    /// <summary>
    /// Breakdowns are a flow as well: they take the tool from the lot and keep it until it is repaired.
    /// </summary>
    private static void BreakDown(Simulation env, PreemptiveResource tool, Resource technicians, IDistribution<TimeSpan> timeToFailure, IDistribution<TimeSpan> repairTime, ISampleMonitor outage) {
      var repair = new Flow<string>() { LeadTime = outage }
        .Attach(tool, _ => BreakdownPriority, preempt: true)
        .Attach(technicians)
        .Delay(repairTime)
        .Detach(technicians)
        .Detach(tool);
      new Flow<string>().RepeatWhile(_ => true, x => x.Delay(timeToFailure).Then(repair)).Start(env, "Breakdown");
    }
  }
}
