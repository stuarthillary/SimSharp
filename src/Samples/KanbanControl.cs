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
  public class KanbanControl {
    private Simulation env;
    private Resource kanban;
    private Resource server;
    private TimeSeriesMonitor stockStat;
    private static readonly ExponentialTime OrderArrival = EXP(TimeSpan.FromMinutes(3.33));
    private static readonly ExponentialTime ProcessingTime = EXP(TimeSpan.FromMinutes(2.5));
    private int completedOrders;

    private IEnumerable<Event> Source() {
      while (true) {
        yield return env.Timeout(OrderArrival);
        env.Process(Order());
      }
    }

    private IEnumerable<Event> Order() {
      var kb = kanban.Request();
      yield return kb;
      env.Process(Produce(kb));
      stockStat.UpdateTo(kanban.Remaining);
      completedOrders++;
    }

    private IEnumerable<Event> Produce(Request kb) {
      using (var srv = server.Request()) {
        yield return srv;
        yield return env.Timeout(ProcessingTime);
        kanban.Release(kb);
        stockStat.UpdateTo(kanban.Remaining);
      }
    }

    /// <param name="rseed">The seed of the random number generator.</param>
    /// <param name="replayFile">If given, a replay of some hours is written to this HTML file.</param>
    public void Simulate(int rseed = 42, string replayFile = null) {
      completedOrders = 0;
      env = new Simulation(randomSeed: rseed);
      env.Log("== Kanban controlled production system ==");
      kanban = new Resource(env, capacity: 15);
      server = new Resource(env, capacity: 1);
      // In this sample stockStat is tracked manually in the process
      // it would also possible to track kanban's utilization and obtain
      // the stock as capacity * (1 - util.mean)
      stockStat = new TimeSeriesMonitor(env, name: "Kanbans in stock", collect: true);
      env.Process(Source());
      if (replayFile != null) {
        // The processes above do not know about the replay. The recording starts shortly
        // before the stock runs out for the first time (with the default seed).
        env.Timeout(TimeSpan.FromHours(202)).AddCallback(_ => {
          var recorder = new Recorder(env);
          var (scene, dashboard) = CreateReplay(recorder);
          recorder.SaveHtmlAfter(env, TimeSpan.FromHours(10), replayFile, "Kanban control", scene, dashboard);
        });
      }
      env.Run(TimeSpan.FromDays(180));
      Console.WriteLine("Kanbans in stock: {0} ; {1:F1}±{2:F1} ; {3} (Min;Mean±StdDev;Max) kanbans ", stockStat.Min, stockStat.Mean, stockStat.StdDev, stockStat.Max);
      Console.WriteLine("Produced kanbans: {0:N0}", completedOrders);
      Console.WriteLine(stockStat.Summarize(binWidth: 1));
    }

    private (Scene, Dashboard) CreateReplay(Recorder recorder) {
      var orders = recorder.Track("Kanbans", kanban);
      var production = recorder.Track("Production", server);
      var stock = recorder.Track("Stock", () => kanban.Remaining);
      var completed = recorder.Track("Completed orders", () => completedOrders);
      var card = Shape.Circle(13);
      var scene = new Scene(760, 330)
        .Text(40, 40, "Waiting for production").Text(620, 40, "Production")
        .Entities(production, StateList.Waiting, 540, 80, dx: -36, shape: card, max: 14)
        .Draw(Shape.Rectangle(70, 60, "none"), 655, 85)
        .Entities(production, StateList.Active, 655, 80, shape: card)
        .Value(stock, 40, 160, "Stock: ");
      for (var i = 0; i < kanban.Capacity; i++) {
        var position = i;
        scene.Draw(stock, value => Shape.Rectangle(30, 30, value > position ? "steelblue" : "none", showLabel: false), 55 + 38 * i, 190);
      }
      scene.Text(40, 250, "Orders that wait for stock")
        .Entities(orders, StateList.Waiting, 55, 280, dx: 36, shape: card, max: 14)
        .Value(completed, 600, 285, "Completed: ");

      var waiting = recorder.Track("Waiting orders", () => kanban.WaitingRequests.Count());
      var dashboard = new Dashboard()
        .Line("Kanbans in stock", stock)
        .Line("Orders that wait for stock", waiting)
        .Table("Statistics", stock, waiting, production);
      return (scene, dashboard);
    }
  }
}
