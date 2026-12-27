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
  class SimpleShop {
    static TimeSpan delay = TimeSpan.Zero;
    private static readonly BoundedTime MachineProc = POS(N(TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(5)));
    private static readonly BoundedTime PackerProc = POS(N(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(2)));

    static IEnumerable<Event> Machine(Simulation env, Resource packer) {
      while (true) {
        yield return env.Timeout(MachineProc);
        var token = packer.Request();
        yield return token;
        delay += env.Now - token.Time;
        env.Process(Pack(env, packer, token));
      }
    }

    static IEnumerable<Event> Pack(Simulation env, Resource packer, Request token) {
      yield return env.Timeout(PackerProc);
      packer.Release(token);
    }

    /// <param name="replayFile">If given, a replay of the first minutes is written to this HTML file.</param>
    public void Simulate(string replayFile = null) {
      var env = new Simulation(randomSeed: 41);
      var packer = new Resource(env, 1);
      var machine1 = env.Process(Machine(env, packer));
      var machine2 = env.Process(Machine(env, packer));
      machine1.Name = "Machine 1";
      machine2.Name = "Machine 2";
      if (replayFile != null) {
        // The processes above do not know about the replay
        var recorder = new Recorder(env);
        recorder.SaveHtmlAfter(env, TimeSpan.FromMinutes(30), replayFile, "Simple shop", CreateScene(recorder, packer, machine1, machine2));
      }
      env.Run(TimeSpan.FromHours(8));
      Console.WriteLine("The machines were delayed for {0}", delay);
    }

    private Scene CreateScene(Recorder recorder, Resource packer, params Process[] machines) {
      var parcel = Shape.Symbol("\U0001F4E6", 32);
      var track = recorder.Track("Packer", packer);
      var scene = new Scene(640, 260)
        .Text(430, 60, "Packer").Draw(Shape.Rectangle(100, 90, "none"), 470, 125);
      for (var i = 0; i < machines.Length; i++) {
        var machine = machines[i];
        var isBlocked = recorder.Track(machine.Name, () => packer.WaitingRequests.Any(x => x.Owner == machine));
        scene.Draw(isBlocked, value => Shape.Rectangle(110, 50, value ? "tomato" : "mediumseagreen"), 100, 70 + 110 * i);
      }
      return scene
        .Entities(track, StateList.Waiting, 330, 120, dx: -80, shape: parcel)
        .Entities(track, StateList.Active, 470, 120, shape: parcel)
        .Value(recorder.Track("Delay", () => Math.Round(delay.TotalMinutes, 1)), 45, 245, "Total delay: ", " minutes");
    }
  }
}
