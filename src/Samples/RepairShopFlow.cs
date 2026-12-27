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
  /// repairs take the technician from others, whose repair is continued later. Some repairs do
  /// not succeed at first, and customers do not wait forever until the repair of their device begins.
  /// </summary>
  public class RepairShopFlow {
    private static readonly ExponentialTime Arrival = EXP(TimeSpan.FromMinutes(20));
    private static readonly TriangularTime Inspection = TRI(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10));
    private static readonly ExponentialTime RepairTime = EXP(TimeSpan.FromMinutes(30));
    private static readonly UniformTime Patience = UNIF(TimeSpan.FromHours(1), TimeSpan.FromHours(3));
    private const double UrgentRatio = 0.2;
    private const double SuccessRatio = 0.9;
    private static readonly Uniform Ratio = UNIF(0, 1);

    private class Device {
      public bool IsUrgent { get; set; }
      public bool IsRepaired { get; set; }
    }

    public void Simulate() {
      var env = new Simulation(randomSeed: 42, defaultStep: TimeSpan.FromMinutes(1)) { ThrowOnUnhandledFailure = true };
      var benches = new Resource(env, capacity: 6) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the benches") };
      var technicians = new PreemptiveResource(env, capacity: 2) { Utilization = new TimeSeriesMonitor(env, name: "Utilization of the technicians") };
      var urgent = new SampleMonitor(name: "Lead time of urgent repairs (min)");
      var normal = new SampleMonitor(name: "Lead time of normal repairs (min)");

      // Everything that happens at the bench
      var repair = new Flow<Device>() { WIP = new TimeSeriesMonitor(env, name: "Devices waiting for or in repair") }
        .Within(Patience, x => x.Attach(benches))
        .Delay(Inspection)
        .RepeatWhile(x => !x.IsRepaired, x => x
          .Attach(technicians, priority: d => d.IsUrgent ? 0 : 1, preempt: true, whenPreempted: PreemptionPolicy.Resume)
          .Delay(RepairTime)
          .Detach(technicians)
          .Do(d => d.IsRepaired = env.Rand(Ratio) < SuccessRatio))
        .Detach(benches);

      var shop = new Flow<Device>()
        .Then(repair)
        .Do((device, context) => {
          var leadTime = env.ToDouble(env.NowT - context.StartTime);
          (device.IsUrgent ? urgent : normal).Add(leadTime);
        });

      var lost = 0;
      shop.Left += (_, __) => lost++;

      shop.Create(env, Arrival, () => new Device() { IsUrgent = env.Rand(Ratio) < UrgentRatio });
      env.Run(TimeSpan.FromDays(100));

      env.Log("== Repair shop ==");
      foreach (var monitor in new IMonitor[] { benches.Utilization, technicians.Utilization, repair.WIP, urgent, normal })
        env.Log(monitor.Summarize());
      env.Log("Customers who did not want to wait: {0}", lost);
    }
  }
}
