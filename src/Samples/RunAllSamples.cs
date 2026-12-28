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
        string GetFile(string name) => Path.Combine(args[1], name + ".html");
        new BankRenege().Simulate(replayFile: GetFile(nameof(BankRenege)));
        Console.WriteLine();
        new GasStationRefueling().Simulate(replayFile: GetFile(nameof(GasStationRefueling)));
        Console.WriteLine();
        new ForkliftTransport().Simulate(replayFile: GetFile(nameof(ForkliftTransport)));
        Console.WriteLine();
        new MachineShop().Simulate(replayFile: GetFile(nameof(MachineShop)));
        Console.WriteLine();
        new SteelFactory().Simulate(replayFile: GetFile(nameof(SteelFactory)));
        Console.WriteLine();
        new MachineShopSpecialist().Simulate(replayFile: GetFile(nameof(MachineShopSpecialist)));
        Console.WriteLine();
        new SimpleShop().Simulate(replayFile: GetFile(nameof(SimpleShop)));
        Console.WriteLine();
        new KanbanControl().Simulate(replayFile: GetFile(nameof(KanbanControl)));
        Console.WriteLine();
        new MM1Queueing().Simulate(replayFile: GetFile(nameof(MM1Queueing)));
        Console.WriteLine();
        new DispatchWarehouse().Simulate(replayFile: GetFile(nameof(DispatchWarehouse)));
        Console.WriteLine();
        new SemiconductorLineFlow().Simulate(replayFile: GetFile(nameof(SemiconductorLineFlow)));
        Console.WriteLine();
        new ContainerPortFlow().Simulate(replayFile: GetFile(nameof(ContainerPortFlow)));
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
      new DispatchWarehouse().Simulate();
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
      new RepairShopFlow().Simulate();
      Console.WriteLine();
      new BicycleFactoryFlow().Simulate();
      Console.WriteLine();
      new SemiconductorLineFlow().Simulate();
      Console.WriteLine();
      new ContainerPortFlow().Simulate();
      Console.WriteLine();
      new WorkshopModel().Simulate();
      Console.WriteLine();
      new PseudoRealtimeSample().Simulate();
    }
  }
}
