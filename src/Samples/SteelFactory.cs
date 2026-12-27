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

namespace SimSharp.Samples {
  public class SteelFactory {
    /*
     * Steel Factory
     * 
     * Covers:
     *  - Passing and manually releasing a resource request
     *
     * Scenario:
     *  A steel factory has two continuous casters that produce slabs.
     *  They require a crante that transports the cast slabs, before
     *  they can start to produce again.
     */
    class Slab {
      public double CastTime { get; private set; }
      public Slab(double castTime) {
        CastTime = castTime;
      }
    }

    private IEnumerable<Event> Cast(Simulation env, Resource crane, string name, IEnumerable<Slab> castQueue) {
      foreach (var slab in castQueue) {
        yield return env.TimeoutD(slab.CastTime);
        env.Log("Caster {0} finished at {1}", name, env.Now);
        var token = crane.Request();
        yield return token;
        env.Process(Transport(env, crane, token, name));
      }
    }

    private IEnumerable<Event> Transport(Simulation env, Resource crane, Request token, string caster) {
      env.Log("Crane transporting from caster {0} at {1}", caster, env.Now);
      yield return env.TimeoutD(4);
      crane.Release(token);
    }

    /// <param name="replayFile">If given, a replay of the simulation is written to this HTML file.</param>
    public void Simulate(string replayFile = null) {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      env.Log("== Steel Factory ==");
      var crane = new Resource(env, 1);
      var cc1 = env.Process(Cast(env, crane, "CC1", new[] { new Slab(4), new Slab(4), new Slab(8), new Slab(3), new Slab(2) }));
      var cc2 = env.Process(Cast(env, crane, "CC2", new[] { new Slab(2), new Slab(3), new Slab(3), new Slab(4), new Slab(3) }));
      cc1.Name = "CC1";
      cc2.Name = "CC2";

      // The processes above do not know about the replay
      var recorder = replayFile != null ? new Recorder(env) : null;
      var scene = recorder != null ? CreateScene(env, recorder, crane, cc1, cc2) : null;

      env.Run(TimeSpan.FromMinutes(100));
      recorder?.SaveHtml(replayFile, "Steel factory", scene);
    }

    private Scene CreateScene(Simulation env, Recorder recorder, Resource crane, params Process[] casters) {
      const double yardX = 600, yardY = 140;
      double GetY(Process caster) => 80 + 120 * Array.IndexOf(casters, caster);

      // The model only knows how long a transport takes. For the drawing, the crane drives
      // to the caster in the first minute and moves the slab to the yard in the other three.
      var position = Movement.At(yardX, yardY);
      var load = "";
      var delivered = 0;
      crane.Changed += (_, change) => {
        if (change.List != StateList.Active) return;
        if (!change.IsJoin) {
          load = "";
          delivered++;
          return;
        }
        var caster = ((Request)change.Item).Owner;
        position = position.MoveTo(200, GetY(caster), env.NowT, env.NowT + env.ToDuration(1));
        env.TimeoutD(1).AddCallback(e => {
          position = position.MoveTo(yardX, yardY, env.NowT, env.NowT + env.ToDuration(3));
          load = "Slab of " + caster.Name;
        });
      };

      recorder.Track("Crane requests", crane);
      var scene = new Scene(720, 280);
      foreach (var caster in casters) {
        var state = recorder.Track(caster.Name, () => caster.IsProcessed ? "finished" : crane.WaitingRequests.Any(x => x.Owner == caster) ? "waiting for crane" : "casting");
        scene.Draw(state, x => Shape.Rectangle(100, 50, x == "casting" ? "orange" : x == "finished" ? "silver" : "tomato"), 90, GetY(caster))
          .Value(state, 40, GetY(caster) + 45, size: 12);
      }
      return scene
        .Text(620, 60, "Yard").Draw(Shape.Rectangle(70, 130, "none"), 655, yardY)
        .Value(recorder.Track("Delivered", () => delivered), 625, 145, suffix: " slabs", size: 14)
        .Moving(recorder.Track("Crane", () => position), Shape.Symbol("\U0001F3D7", 40), label: recorder.Track("Load", () => load));
    }
  }
}
