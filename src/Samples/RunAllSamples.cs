#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.IO;

namespace SimSharp.Samples {
  class RunAllSamples {
    public static void Main(string[] args) {
      if (args.Length == 2 && args[0] == "--replay") {
        // Only run the samples that can be replayed and write the replays to the given folder
        Directory.CreateDirectory(args[1]);
        new GasStationRefueling().Simulate(replayFile: Path.Combine(args[1], "GasStationRefueling.html"));
        Console.WriteLine();
        new ForkliftTransport().Simulate(replayFile: Path.Combine(args[1], "ForkliftTransport.html"));
        return;
      }
      // Run all samples one after another
      new BankRenege().Simulate();
      Console.WriteLine();
      new GasStationRefueling().Simulate();
      Console.WriteLine();
      new ForkliftTransport().Simulate();
      Console.WriteLine();
      new MachineShop().Simulate();
      Console.WriteLine();
      new ProcessCommunication().Simulate();
      Console.WriteLine();
      new SteelFactory().Simulate();
      Console.WriteLine();
      new MachineShopSpecialist().Simulate();
      Console.WriteLine();
      new SimpleShop().Simulate();
      Console.WriteLine();
      new KanbanControl().Simulate();
      Console.WriteLine();
      new MM1Queueing().Simulate();
      Console.WriteLine();
      new PseudoRealtimeSample().Simulate();
    }
  }
}
