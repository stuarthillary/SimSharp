#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using SimSharp.Visualization;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  public class ForkliftTransport {
    /*
     * Forklift transport example
     *
     * Covers:
     *  - Resources: Store<T>
     *  - Resources: Resource
     *  - Positions that change continuously
     *  - Recording an animated replay
     *
     * Scenario:
     *  Pallets arrive at an inbound rack. Forklifts drive them to an
     *  outbound rack, from where trucks collect several pallets at once.
     *  After a number of transports a forklift has to recharge, but
     *  there is only one charger.
     */
    private const int RandomSeed = 42;
    private const int NumForklifts = 3;
    private const int RackSize = 8;
    private const int TruckSize = 4;
    private const int TransportsPerCharge = 5;
    private const double Speed = 2; // meters / second
    private static readonly TimeSpan HandlingTime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ChargingTime = TimeSpan.FromMinutes(1);
    private static readonly IDistribution<TimeSpan> PalletArrival = EXP(TimeSpan.FromSeconds(20));
    private static readonly IDistribution<TimeSpan> TruckArrival = UNIF(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(100));
    private static readonly TimeSpan SimTime = TimeSpan.FromMinutes(30);

    // Positions in meters
    private static readonly (double X, double Y) Inbound = (0, 0), Outbound = (30, 0), Charger = (15, 10);

    private class Forklift {
      public string Name;
      public Movement Position;
      public string Load;
      public int Transports;
    }

    private Event Drive(Simulation env, Forklift forklift, (double X, double Y) target) {
      double dx = target.X - forklift.Position.GetX(env.NowT), dy = target.Y - forklift.Position.GetY(env.NowT);
      var duration = TimeSpan.FromSeconds(Math.Sqrt(dx * dx + dy * dy) / Speed);
      forklift.Position = forklift.Position.MoveTo(target.X, target.Y, env.NowT, env.NowT + env.ToDuration(duration));
      return env.Timeout(duration);
    }

    private IEnumerable<Event> Transport(Simulation env, Forklift forklift, Store<string> inbound, Store<string> outbound, Resource charger) {
      while (true) {
        yield return Drive(env, forklift, Inbound);
        var get = inbound.Get();
        yield return get;
        forklift.Load = get.Value;
        yield return env.Timeout(HandlingTime);

        yield return Drive(env, forklift, Outbound);
        yield return env.Timeout(HandlingTime);
        yield return outbound.Put(forklift.Load); // wait if the rack is full
        forklift.Load = null;
        forklift.Transports++;

        if (forklift.Transports % TransportsPerCharge == 0) {
          yield return Drive(env, forklift, Charger);
          using (var req = charger.Request()) {
            yield return req;
            yield return env.Timeout(ChargingTime);
          }
        }
      }
    }

    private IEnumerable<Event> PalletGenerator(Simulation env, Store<string> inbound) {
      var i = 0;
      while (true) {
        yield return env.Timeout(PalletArrival);
        i++;
        yield return inbound.Put("P" + i);
      }
    }

    private IEnumerable<Event> TruckGenerator(Simulation env, Store<string> outbound) {
      while (true) {
        yield return env.Timeout(TruckArrival);
        for (var i = 0; i < TruckSize; i++) yield return outbound.Get();
      }
    }

    /// <param name="rseed">The seed of the random number generator.</param>
    /// <param name="replayFile">If given, a replay of the simulation is written to this HTML file.</param>
    public void Simulate(int rseed = RandomSeed, string replayFile = null) {
      // Setup and start the simulation
      var env = new Simulation(rseed);
      env.Log("== Forklift transport ==");
      var inbound = new Store<string>(env, RackSize) { LeadTime = new SampleMonitor(name: "Time in inbound rack") };
      var outbound = new Store<string>(env, RackSize);
      var charger = new Resource(env) { Utilization = new TimeSeriesMonitor(env, name: "Charger utilization") };
      var forklifts = Enumerable.Range(1, NumForklifts).Select(x => new Forklift { Name = "Forklift " + x, Position = Movement.At(Charger.X, Charger.Y) }).ToList();
      foreach (var forklift in forklifts)
        env.Process(Transport(env, forklift, inbound, outbound, charger)).Name = forklift.Name;
      env.Process(PalletGenerator(env, inbound)).Name = "Arrival";
      env.Process(TruckGenerator(env, outbound)).Name = "Truck";

      // The processes above do not know about the replay
      var recorder = replayFile != null ? new Recorder(env) : null;
      var scene = recorder != null ? CreateScene(recorder, inbound, outbound, charger, forklifts) : null;

      // Execute!
      env.Run(SimTime);
      recorder?.SaveHtml(replayFile, "Forklift transport", scene);
      env.Log("{0} pallets were transported.", forklifts.Sum(x => x.Transports));
      env.Log(inbound.LeadTime.Summarize());
      env.Log(charger.Utilization.Summarize());
    }

    private Scene CreateScene(Recorder recorder, Store<string> inbound, Store<string> outbound, Resource charger, List<Forklift> forklifts) {
      const double originX = 170, originY = 170, scale = 15; // pixels per meter
      var inboundTrack = recorder.Track("Inbound rack", inbound);
      var outboundTrack = recorder.Track("Outbound rack", outbound);
      var chargerTrack = recorder.Track("Charger", charger);
      var rack = Shape.Rectangle(60, 250, "none");
      var pallet = Shape.Rectangle(44, 24);

      var scene = new Scene(800, 400)
        .Text(40, 35, "Inbound").Draw(rack, 70, 170)
        .Entities(inboundTrack, StateList.Items, 70, 65, dx: 0, dy: 30, shape: pallet)
        .Text(700, 35, "Outbound").Draw(rack, 730, 170)
        .Entities(outboundTrack, StateList.Items, 730, 65, dx: 0, dy: 30, shape: pallet)
        .Draw(Shape.Symbol("\u26a1", 32), originX + scale * Charger.X + 50, originY + scale * Charger.Y)
        .Value(chargerTrack, originX + scale * Charger.X + 75, originY + scale * Charger.Y + 5, suffix: " charging");
      for (var i = 0; i < forklifts.Count; i++) {
        var forklift = forklifts[i];
        // drive next to each other
        var position = recorder.Track(forklift.Name, () => forklift.Position);
        var load = recorder.Track(forklift.Name + " load", () => forklift.Load ?? "");
        scene.Moving(position, Shape.Circle(14), originX, originY + 50 * (i - 1), scale, load);
      }
      return scene;
    }
  }
}
