#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using SimSharp.Visualization;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  public class BankRenege {

    private const int NewCustomers = 10; // Total number of customers
    private static readonly IDistribution<TimeSpan> Arrival = EXP(TimeSpan.FromMinutes(10.0)); // Generate new customers roughly every x minutes
    private static readonly IDistribution<TimeSpan> Patience = UNIF(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(3)); // Customer patience

    private IEnumerable<Event> Source(Simulation env, Resource counter) {
      for (int i = 0; i < NewCustomers; i++) {
        var c = Customer(env, "Customer " + i, counter, EXP(TimeSpan.FromMinutes(12.0)));
        env.Process(c).Name = "Customer " + i;
        yield return env.Timeout(Arrival);
      }
    }

    private IEnumerable<Event> Customer(Simulation env, string name, Resource counter, IDistribution<TimeSpan> meanTimeInBank) {
      var arrive = env.Now;

      env.Log("{0} {1}: Here I am", arrive, name);

      using (var req = counter.Request()) {
        // Wait for the counter or abort at the end of our tether
        var timeout = env.Timeout(Patience);
        yield return req | timeout;

        var wait = env.Now - arrive;

        // IsProcessed may still be false if the counter became free just when the patience ran out
        if (req.IsTriggered) {
          // We got the counter
          env.Log("{0} {1}: waited {2}", env.Now, name, wait);

          yield return env.Timeout(meanTimeInBank);
          env.Log("{0} {1}: Finished", env.Now, name);
        } else {
          // We reneged
          env.Log("{0} {1}: RENEGED after {2}", env.Now, name, wait);
        }
      }
    }

    /// <param name="rseed">The seed of the random number generator.</param>
    /// <param name="replayFile">If given, a replay of the simulation is written to this HTML file.</param>
    public void Simulate(int rseed = 41, string replayFile = null) {
      // Setup and start the simulation
      var start = new DateTime(2014, 2, 1);
      // Create an environment and start the setup process
      var env = new Simulation(start, rseed, defaultStep: TimeSpan.FromMinutes(1));
      env.Log("== Bank renege ==");
      var counter = new Resource(env, capacity: 1) {
        BreakOffTime = new SampleMonitor(name: "BreakOffTime", collect: true),
        Utilization = new TimeSeriesMonitor(env, name: "Utilization"),
        WaitingTime = new SampleMonitor(name: "Waiting time", collect: true),
        QueueLength = new TimeSeriesMonitor(env, name: "Queue Length", collect: true),
      };
      env.Process(Source(env, counter));

      // The processes above do not know about the replay
      var recorder = replayFile != null ? new Recorder(env) : null;
      var (scene, dashboard) = recorder != null ? CreateReplay(recorder, counter) : default;

      env.Run();
      recorder?.SaveHtml(replayFile, "Bank renege", scene, dashboard);
      env.Log(counter.BreakOffTime.Summarize());
      env.Log(counter.Utilization.Summarize());
      env.Log(counter.WaitingTime.Summarize());
      env.Log(counter.QueueLength.Summarize());
    }

    private (Scene, Dashboard) CreateReplay(Recorder recorder, Resource counter) {
      var track = recorder.Track("Counter", counter);
      var served = recorder.Track("Served", () => ((SampleMonitor)counter.WaitingTime).Count);
      var reneged = recorder.Track("Gave up", () => ((SampleMonitor)counter.BreakOffTime).Count);
      var customer = Shape.Symbol("\U0001F9CD", 44);
      var scene = new Scene(640, 240)
        .Text(40, 40, "Waiting")
        .Entities(track, StateList.Waiting, 340, 110, dx: -80, shape: customer, max: 4)
        .Text(430, 40, "Counter")
        .Draw(Shape.Rectangle(16, 90, "peru"), 510, 110)
        .Entities(track, StateList.Active, 460, 110, shape: customer)
        .Value(served, 430, 210, "Reached the counter: ")
        .Value(reneged, 40, 210, "Gave up: ");

      var queue = recorder.Track("Queue length", counter.QueueLength);
      var waiting = recorder.Track("Waited for the counter", counter.WaitingTime);
      var breakOff = recorder.Track("Waited and gave up", counter.BreakOffTime);
      var utilization = recorder.Track("Utilization", counter.Utilization);
      var dashboard = new Dashboard()
        .Line("Waiting customers", queue)
        .Line("Waiting time in minutes", waiting, breakOff)
        .Table("Statistics", queue, waiting, breakOff, utilization);
      return (scene, dashboard);
    }
  }
}
