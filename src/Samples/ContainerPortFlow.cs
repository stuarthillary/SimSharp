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
  /// Ships are towed to a berth, where a crane unloads their containers, and trucks carry these away. When a
  /// crane breaks down, the ship has to stay at its berth. How much delay does a single unreliable crane cause?
  /// </summary>
  public class ContainerPortFlow {
    private const int NumBerths = 3; // Each has its own crane
    private const int NumTugs = 2;
    private const int NumLoadingBays = 4;
    private const int YardSize = 120; // Containers
    private const double RefuelRatio = 0.4;
    private static readonly Uniform Ratio = UNIF(0, 1);
    private static readonly Uniform ContainersPerShip = UNIF(20, 50);
    private static readonly ExponentialTime ShipArrival = EXP(TimeSpan.FromHours(1.7));
    private static readonly TimeSpan MaxShipWait = TimeSpan.FromHours(12); // Then it uses a different port
    private static readonly TimeSpan TugApproach = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Towing = TimeSpan.FromMinutes(20);
    private static readonly TriangularTime Lift = TRI(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(7));
    private static readonly TriangularTime Refueling = TRI(TimeSpan.FromHours(1), TimeSpan.FromHours(2));
    private static readonly ExponentialTime TruckArrival = EXP(TimeSpan.FromMinutes(2.5));
    private static readonly TimeSpan MaxTruckWait = TimeSpan.FromHours(2); // Then it leaves without a container
    private static readonly TriangularTime TruckLoading = TRI(TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(10));
    private static readonly TimeSpan Warmup = TimeSpan.FromDays(10);
    private static readonly TimeSpan Duration = TimeSpan.FromDays(90);

    // Smaller values are more important
    private const double BreakdownPriority = 0, ShipPriority = 1;

    // Positions on the map of the port
    private static readonly (double X, double Y) Anchorage = (80, 55), Exit = (950, 105);
    private const double BerthY = 185, ShipDistance = 105, TugDistance = 26;

    private class Container { }

    private class Ship {
      public string Name { get; set; }
      public int Containers { get; set; }
      public bool NeedsFuel { get; set; }
      public bool IsRefueling { get; set; }
      public Berth Berth { get; set; }
      public Tug Tug { get; set; }
      public Movement Position { get; set; } = Movement.At(Anchorage.X, Anchorage.Y);
      public override string ToString() => Name;
    }

    private class Truck {
      public string Name { get; set; }
      public Container Load { get; set; }
      public override string ToString() => Name;
    }

    private class Tug {
      public string Name { get; set; }
      public Movement Position { get; set; }
    }

    private class Berth {
      public string Name { get; set; }
      public double X { get; set; }
      /// <summary>Where the ship that is next at this berth waits for a tug.</summary>
      public Movement MeetingPoint { get; set; }
      public PreemptiveResource Crane { get; set; }
      public bool IsCraneBroken { get; set; }
      public Ship Ship { get; set; }
      /// <summary>The steps of a ship that is unloaded at this berth.</summary>
      public Flow<Ship> Unload { get; set; }
    }

    private class Scenario {
      public string Name { get; set; }
      public bool HasBreakdowns { get; set; } = true;
      /// <summary>The mean time until a crane breaks down, for each berth.</summary>
      public double[] HoursToFailure { get; set; } = { 150, 150, 150 };
      public double RepairHours { get; set; } = 5;
    }

    private class Result {
      public double Ships, HoursInPort, BerthWaitHours, DivertedPercent, YardLevel, EmptyTrucksPercent, RepairHoursPerWeek;
    }

    /// <param name="repetitions">The number of simulations for each scenario, at least 2.</param>
    /// <param name="replayFile">If given, a replay of the first two days with an old crane is written to this HTML file.</param>
    public void Simulate(int repetitions = 10, string replayFile = null) {
      var oldCrane = new Scenario { Name = "One old crane", HoursToFailure = new[] { 15.0, 150, 150 } };
      var scenarios = new[] {
        new Scenario { Name = "No breakdowns", HasBreakdowns = false },
        new Scenario { Name = "Three good cranes" },
        oldCrane,
        new Scenario { Name = "Old crane, fast repair", HoursToFailure = oldCrane.HoursToFailure, RepairHours = 2.5 },
      };
      Console.WriteLine("== Container port ==");
      Console.WriteLine("Means of {0} simulations, for the time in port with a confidence interval of 95%.", repetitions);
      Console.WriteLine("{0,-23} {1,10} {2,18} {3,14} {4,12} {5,10} {6,16} {7,13}", "", "Ships/week", "Time in port (h)",
        "Berth wait (h)", "Diverted (%)", "Containers", "Empty trucks (%)", "Broken (h/wk)");
      foreach (var scenario in scenarios) {
        var results = Enumerable.Range(1, repetitions).Select(seed => Run(scenario, seed)).ToList();
        double Mean(Func<Result, double> get) => results.Average(get);
        var mean = Mean(x => x.HoursInPort);
        var interval = 1.96 * Math.Sqrt(results.Sum(x => Math.Pow(x.HoursInPort - mean, 2)) / (repetitions - 1) / repetitions);
        Console.WriteLine("{0,-23} {1,10:F1} {2,9:F2} +/- {3:F2} {4,14:F2} {5,12:F1} {6,10:F1} {7,16:F1} {8,13:F1}", scenario.Name, Mean(x => x.Ships), mean, interval,
          Mean(x => x.BerthWaitHours), Mean(x => x.DivertedPercent), Mean(x => x.YardLevel), Mean(x => x.EmptyTrucksPercent), Mean(x => x.RepairHoursPerWeek));
      }
      if (replayFile != null) Run(oldCrane, 1, replayFile);
    }

    private Result Run(Scenario scenario, int seed, string replayFile = null) {
      var env = new Simulation(randomSeed: seed, defaultStep: TimeSpan.FromHours(1)) { ThrowOnUnhandledFailure = true };
      var inPort = new SampleMonitor(name: "Time in port");
      var berthWait = new SampleMonitor(name: "Wait for a berth");
      var diverted = new SampleMonitor(name: "Diverted ships");
      var emptyTrucks = new SampleMonitor(name: "Trucks without a container");
      var outage = new SampleMonitor(name: "Outage of a crane");
      var yard = new Store<Container>(env, YardSize) { WIP = new TimeSeriesMonitor(env, name: "Containers in the yard") };
      var monitors = new IMonitor[] { inPort, berthWait, diverted, emptyTrucks, outage, yard.WIP };

      var berths = Enumerable.Range(0, NumBerths).Select(i => new Berth {
        Name = "Berth " + (i + 1), X = 170 + 290 * i, Crane = new PreemptiveResource(env),
        MeetingPoint = Movement.At(Anchorage.X + ShipDistance * i, Anchorage.Y + 65)
      }).ToArray();
      var tugs = Enumerable.Range(0, NumTugs).Select(i => new Tug { Name = "Tug " + (i + 1), Position = Movement.At(750 + 90 * i, Exit.Y) }).ToArray();
      var freeBerths = new ResourcePool(env, berths);
      var freeTugs = new ResourcePool(env, tugs);
      var fuelBarge = new Resource(env);
      var loadingBays = new Resource(env, NumLoadingBays);
      var repairCrew = new Resource(env);

      // Unloading continues after a repair, the ship keeps its berth in the meantime
      foreach (var berth in berths) {
        berth.Unload = new Flow<Ship>()
          .Attach(berth.Crane, _ => ShipPriority, whenPreempted: PreemptionPolicy.Resume)
          .RepeatWhile(ship => ship.Containers > 0, x => x
            .Delay(Lift)
            .Do(ship => ship.Containers--)
            .Then((ship, context) => context.WaitFor(yard.Put(new Container())))) // waits if the yard is full
          .Detach(berth.Crane);
      }
      var refuel = new Flow<Ship>()
        .Attach(fuelBarge)
        .Do(ship => ship.IsRefueling = true)
        .Delay(Refueling)
        .Do(ship => ship.IsRefueling = false)
        .Detach(fuelBarge);

      Flow<Ship> Tow(Func<Ship, (double X, double Y)> getTarget) {
        return new Flow<Ship>()
          .Do(ship => MoveTug(env, ship, TugApproach))
          .Delay(TugApproach)
          .Do(ship => {
            var target = getTarget(ship);
            ship.Position = ship.Position.MoveTo(target.X, target.Y, env.NowT, env.NowT + env.ToDuration(Towing));
            MoveTug(env, ship, Towing);
          })
          .Delay(Towing);
      }
      var ships = new Flow<Ship>()
        .Within(MaxShipWait, x => x.Attach(freeBerths), otherwise: x => x.Do(_ => diverted.Add(1)))
        .Do((ship, context) => {
          diverted.Add(0);
          berthWait.Add(env.ToDouble(env.NowT - context.StartTime));
          ship.Berth = (Berth)context.GetRequest(freeBerths).Value;
          ship.Berth.Ship = ship;
          ship.Position = ship.Berth.MeetingPoint;
        })
        .Attach(freeTugs)
        .Do((ship, context) => ship.Tug = (Tug)context.GetRequest(freeTugs).Value)
        .Then(Tow(ship => (ship.Berth.X, BerthY)))
        .Detach(freeTugs)
        .InParallel(
          new Flow<Ship>().Distribute(ship => ship.Berth.Unload),
          new Flow<Ship>().Distribute(ship => ship.NeedsFuel ? refuel : null))
        .Attach(freeTugs)
        .Do((ship, context) => ship.Tug = (Tug)context.GetRequest(freeTugs).Value)
        .Do(ship => ship.Berth.Ship = null)
        .Detach(freeBerths)
        .Then(Tow(_ => Exit))
        .Detach(freeTugs)
        .Do((ship, context) => inPort.Add(env.ToDouble(env.NowT - context.StartTime)));

      var trucks = new Flow<Truck>()
        .Within(MaxTruckWait, x => x.Take(yard, (truck, container) => truck.Load = container), otherwise: x => x.Do(_ => emptyTrucks.Add(1)))
        .Do(_ => emptyTrucks.Add(0))
        .Attach(loadingBays)
        .Delay(TruckLoading)
        .Detach(loadingBays);

      int numShips = 0, numTrucks = 0;
      ships.Create(env, ShipArrival, () => new Ship {
        Name = "Ship " + ++numShips, Containers = (int)env.Rand(ContainersPerShip), NeedsFuel = env.Rand(Ratio) < RefuelRatio
      });
      trucks.Create(env, TruckArrival, () => new Truck { Name = "T" + ++numTrucks });
      if (scenario.HasBreakdowns) {
        for (var i = 0; i < berths.Length; i++)
          BreakDown(env, berths[i], repairCrew, EXP(TimeSpan.FromHours(scenario.HoursToFailure[i])), EXP(TimeSpan.FromHours(scenario.RepairHours)), outage);
      }

      if (replayFile != null) {
        // The steps above do not know about the replay
        var recorder = new Recorder(env);
        var (scene, dashboard) = CreateReplay(recorder, freeBerths, berths, tugs, yard, loadingBays, inPort);
        env.Run(TimeSpan.FromDays(2));
        recorder.SaveHtml(replayFile, "Container port", scene, dashboard);
        return null;
      }

      foreach (var x in monitors) x.Active = false;
      env.Run(Warmup);
      foreach (var x in monitors) x.Active = true;
      env.Run(Duration);
      var weeks = Duration.TotalDays / 7;
      return new Result {
        Ships = inPort.Count / weeks, HoursInPort = inPort.Mean, BerthWaitHours = berthWait.Mean, DivertedPercent = diverted.Mean * 100,
        YardLevel = yard.WIP.Mean, EmptyTrucksPercent = emptyTrucks.Mean * 100, RepairHoursPerWeek = outage.Mean * outage.Count / weeks
      };
    }

    private static void MoveTug(Simulation env, Ship ship, TimeSpan duration) {
      var end = env.NowT + env.ToDuration(duration);
      ship.Tug.Position = ship.Tug.Position.MoveTo(ship.Position.ToX, ship.Position.ToY - TugDistance, env.NowT, end);
    }

    /// <summary>
    /// Breakdowns are a flow as well: they take the crane from the ship and keep it until it is repaired.
    /// </summary>
    private static void BreakDown(Simulation env, Berth berth, Resource repairCrew, IDistribution<TimeSpan> timeToFailure, IDistribution<TimeSpan> repairTime, ISampleMonitor outage) {
      var repair = new Flow<Berth>() { LeadTime = outage }
        .Attach(berth.Crane, _ => BreakdownPriority, preempt: true)
        .Do(x => x.IsCraneBroken = true)
        .Attach(repairCrew)
        .Delay(repairTime)
        .Detach(repairCrew)
        .Do(x => x.IsCraneBroken = false)
        .Detach(berth.Crane);
      new Flow<Berth>().RepeatWhile(_ => true, x => x.Delay(timeToFailure).Then(repair)).Start(env, berth);
    }

    private static (Scene, Dashboard) CreateReplay(Recorder recorder, ResourcePool freeBerths, Berth[] berths, Tug[] tugs, Store<Container> yard, Resource loadingBays, SampleMonitor inPort) {
      // Containers are displayed at the first place of the yard that is free
      const int columns = 30;
      var places = new Dictionary<object, int>();
      var freePlaces = new SortedSet<int>(Enumerable.Range(0, YardSize));
      yard.Changed += (_, change) => {
        if (change.List != StateList.Items) return;
        if (change.IsJoin) {
          places.Add(change.Item, freePlaces.Min);
          freePlaces.Remove(freePlaces.Min);
        } else {
          freePlaces.Add(places[change.Item]);
          places.Remove(change.Item);
        }
      };
      recorder.Describe<Ship>(x => x.Position, "Position");
      recorder.Describe<Container>(x => Movement.At(places[x] % columns, places[x] / columns), "Place");

      var berthTrack = recorder.Track("Berths", freeBerths, x => ((Berth)x).Name);
      var yardTrack = recorder.Track("Yard", yard);
      var bayTrack = recorder.Track("Loading bays", loadingBays);
      var ship = Shape.Path("M-42,-11 H30 L44,0 L30,11 H-42 Z", 22);
      var truck = Shape.Rectangle(44, 22);
      var bay = Shape.Rectangle(52, 30, "lightgray", showLabel: false);

      var scene = new Scene(1000, 595)
        .Draw(Shape.Rectangle(1000, 215, "rgba(70, 150, 200, 0.3)", showLabel: false), 500, 107.5)
        .Draw(Shape.Rectangle(1000, 12, "#8c8c8c", showLabel: false), 500, 221)
        .Text(20, 25, "Ships that wait for a berth")
        .Text(20, 335, "Yard").Value(yardTrack, 65, 335, suffix: " containers")
        .Text(20, 505, "Trucks that wait for a container")
        .Text(700, 505, "Loading bays and their queue");
      for (var i = 0; i < NumLoadingBays; i++) scene.Draw(bay, 730 + 62 * i, 530);

      foreach (var berth in berths) {
        var state = recorder.Track(berth.Name + " crane", () => berth.IsCraneBroken ? "broken" : berth.Crane.InUse > 0 ? "working" : "idle");
        var remaining = recorder.Track(berth.Name + " remaining", () => berth.Ship?.Containers ?? 0);
        var refueling = recorder.Track(berth.Name + " refueling", () => berth.Ship?.IsRefueling ?? false);
        scene
          .Draw(state, x => Shape.Rectangle(100, 34, x == "broken" ? "tomato" : x == "working" ? "mediumseagreen" : "lightgray", showLabel: false), berth.X, 250)
          .Value(state, berth.X - 45, 255, prefix: "Crane ", size: 13, color: "black")
          .Value(remaining, berth.X - 45, 286, suffix: " on board", size: 13)
          .Draw(refueling, x => x ? Shape.Symbol("\u26fd", 24, showLabel: false) : null, berth.X + 75, 250);
      }
      // The last element that an entity is part of determines where it is displayed
      scene
        .MovingEntities("Position", ship)
        .MovingEntities("Place", Shape.Rectangle(26, 24, showLabel: false), originX: 40, originY: 360, scale: 31)
        .Entities(berthTrack, StateList.Waiting, Anchorage.X, Anchorage.Y, dx: ShipDistance, shape: ship, max: 8)
        .Entities(yardTrack, StateList.Waiting, 45, 530, dx: 50, shape: truck, max: 12)
        .Entities(bayTrack, StateList.Waiting, 730, 570, dx: 50, shape: truck, max: 5)
        .Entities(bayTrack, StateList.Active, 730, 530, dx: 62, shape: truck);
      foreach (var tug in tugs)
        scene.Moving(recorder.Track(tug.Name, () => tug.Position), Shape.Path("M-13,-6 H8 L14,0 L8,6 H-13 Z", 12, "darkorange", showLabel: false));

      var waiting = recorder.Track("Waiting ships", () => freeBerths.WaitingRequests.Count());
      var time = recorder.Track("Hours in port", inPort);
      var dashboard = new Dashboard()
        .Line("Waiting ships", waiting)
        .Line("Containers in the yard", yardTrack)
        .Line("Time in port in hours", time)
        .Table("Statistics", waiting, yardTrack, time);
      return (scene, dashboard);
    }
  }
}
