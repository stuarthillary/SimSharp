#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using SimSharp.Processes;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  /// <summary>
  /// Frames are painted, dried in batches and assembled with two wheels, which are produced separately.
  /// While a bicycle is inspected, its documents are prepared.
  /// </summary>
  public class BicycleFactoryFlow {
    private static readonly ExponentialTime FrameArrival = EXP(TimeSpan.FromMinutes(12));
    private static readonly ExponentialTime WheelArrival = EXP(TimeSpan.FromMinutes(5.5));
    private static readonly TriangularTime Painting = TRI(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(12));
    private static readonly TimeSpan Drying = TimeSpan.FromMinutes(45);
    private static readonly TriangularTime Spoking = TRI(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(6));
    private static readonly TriangularTime Assembly = TRI(TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(13));
    private static readonly TriangularTime Inspection = TRI(TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(10));
    private static readonly ExponentialTime Documentation = EXP(TimeSpan.FromMinutes(5));

    private class Wheel { }
    private class Bicycle {
      public IReadOnlyList<Wheel> Wheels { get; set; }
    }

    public void Simulate() {
      var env = new Simulation(randomSeed: 42, defaultStep: TimeSpan.FromMinutes(1)) { ThrowOnUnhandledFailure = true };
      var painter = new Resource(env);
      var oven = new Resource(env) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the oven") };
      var wheelMaker = new Resource(env);
      var mechanic = new Resource(env) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the mechanic") };
      var inspector = new Resource(env);
      var clerk = new Resource(env);
      var wheels = new Store<Wheel>(env, capacity: 30) { WIP = new TimeSeriesMonitor(env, name: "Wheels in stock") };
      var batchSize = new SampleMonitor(name: "Frames per batch");

      // The wheels wait in the store until they are used, those that do not fit in are sold separately
      var soldWheels = 0;
      new Flow<Wheel>()
        .Attach(wheelMaker).Delay(Spoking).Detach(wheelMaker)
        .Queue(wheels, whenFull: x => x.Do(_ => soldWheels++))
        .Create(env, WheelArrival, () => new Wheel());

      var inspection = new Flow<Bicycle>().Attach(inspector).Delay(Inspection);
      var documentation = new Flow<Bicycle>().Attach(clerk).Delay(Documentation);
      var bicycles = new Flow<Bicycle>() { LeadTime = new SampleMonitor(name: "Lead time (min)") }
        .Attach(painter).Delay(Painting).Detach(painter)
        .InBatches(size: 6, maxWait: TimeSpan.FromHours(1), batch => batch
          .Attach(oven).Do(x => batchSize.Add(x.Count)).Delay(Drying).Detach(oven))
        .Attach(mechanic)
        .Take(wheels, 2, (bicycle, x) => bicycle.Wheels = x)
        .Delay(Assembly)
        .Detach(mechanic)
        .InParallel(inspection, documentation);
      bicycles.Create(env, FrameArrival, () => new Bicycle());

      env.Run(TimeSpan.FromDays(100));

      env.Log("== Bicycle factory ==");
      foreach (var monitor in new IMonitor[] { oven.Utilization, mechanic.Utilization, wheels.WIP, batchSize, bicycles.LeadTime })
        env.Log(monitor.Summarize());
      env.Log("Wheels sold separately: {0}", soldWheels);
    }
  }
}
