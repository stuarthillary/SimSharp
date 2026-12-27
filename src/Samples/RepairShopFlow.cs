#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using SimSharp.Processes;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  /// <summary>
  /// Devices are repaired by technicians, for which they also occupy a workbench. Urgent
  /// repairs take the technician from others, whose repair is continued later.
  /// </summary>
  public class RepairShopFlow {
    private static readonly ExponentialTime Arrival = EXP(TimeSpan.FromMinutes(20));
    private static readonly TriangularTime Inspection = TRI(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10));
    private static readonly ExponentialTime RepairTime = EXP(TimeSpan.FromMinutes(30));
    private const double UrgentRatio = 0.2;
    private static readonly Uniform IsUrgent = UNIF(0, 1);

    private class Device {
      public bool IsUrgent { get; set; }
    }

    public void Simulate() {
      var env = new Simulation(randomSeed: 42, defaultStep: TimeSpan.FromMinutes(1)) { ThrowOnUnhandledFailure = true };
      var benches = new Resource(env, capacity: 6) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the benches") };
      var technicians = new PreemptiveResource(env, capacity: 2) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the technicians") };
      var urgent = new SampleMonitor(name: "Lead time of urgent repairs (min)");
      var normal = new SampleMonitor(name: "Lead time of normal repairs (min)");

      // Everything that happens at the bench
      var repair = new Flow<Device>() { WIP = new TimeSeriesMonitor(env, name: "Devices waiting for or in repair") }
        .Attach(benches)
        .Delay(Inspection)
        .Attach(technicians, priority: x => x.IsUrgent ? 0 : 1, preempt: true, whenPreempted: PreemptionPolicy.Resume)
        .Delay(RepairTime)
        .Detach(technicians)
        .Detach(benches);

      var shop = new Flow<Device>()
        .Then(repair)
        .Do((device, context) => {
          var leadTime = env.ToDouble(env.NowT - context.StartTime);
          (device.IsUrgent ? urgent : normal).Add(leadTime);
        });

      shop.Create(env, Arrival, () => new Device() { IsUrgent = env.Rand(IsUrgent) < UrgentRatio });
      env.Run(TimeSpan.FromDays(100));

      env.Log("== Repair shop ==");
      foreach (var monitor in new IMonitor[] { benches.Utilization, technicians.Utilization, repair.WIP, urgent, normal })
        env.Log(monitor.Summarize());
    }
  }
}
