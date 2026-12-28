#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.IO;
using SimSharp.Models;

namespace SimSharp.Samples {
  /// <summary>
  /// The model is not defined by code, but loaded from the file Models/Workshop.json.
  /// </summary>
  public class WorkshopModel {
    public void Simulate() {
      var model = SimulationModel.Load(Path.Combine(AppContext.BaseDirectory, "Models", "Workshop.json"));
      var run = ModelRun.Create(model);
      run.Run();

      Console.WriteLine("== {0} ==", model.Name);
      Console.WriteLine(model.Description);
      Console.WriteLine("Completed parts: {0}, mean time: {1:F1} {2}, mean number in the workshop: {3:F2}",
        run.TimeInSystem.Count, run.TimeInSystem.Mean, model.TimeUnit.ToString().ToLowerInvariant(), run.WIP.Mean);
      foreach (var machine in run.Machines.Values)
        Console.WriteLine("{0,-10} working {1,6:P1}, broken {2,6:P1}, mean queue {3:F2}, mean outage {4:F1}",
          machine.Name, machine.Utilization.Mean, machine.Downtime.Mean, machine.QueueLength.Mean, machine.OutageTime.Mean);
      Console.WriteLine("Technician busy {0:P1}", run.Resources["technician"].Utilization.Mean);
    }
  }
}
