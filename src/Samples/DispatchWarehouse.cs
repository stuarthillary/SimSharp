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
  public class DispatchWarehouse {
    /*
     * Dispatch warehouse example
     *
     * Covers:
     *  - Resources: Store<T>
     *  - Queueing policies for items and waiting gets
     *  - Filters for the items
     *  - Comparison of several scenarios
     *  - Recording an animated replay
     *
     * Scenario:
     *  Orders with a due date wait until they are picked. Express orders
     *  are due much earlier than the others. If several pickers are idle,
     *  experienced pickers obtain the next order before temporary staff,
     *  because they are faster.
     *
     *  The same orders are processed in a different sequence each time. This
     *  does not change the average waiting time, because it does not affect
     *  when the pickers are busy. However, it matters for the longest waiting
     *  time and for the number of orders that are late.
     *
     *  In a second scenario, temporary staff is not allowed to pick express
     *  orders. They may be idle although there are orders waiting. Thus, the
     *  average waiting time also depends on the sequence.
     */
    private const int RandomSeed = 42;
    private const int NumOrders = 10000;
    private const int NumExperienced = 2;
    private const int NumTemporary = 1;
    private const double ExpressRatio = 0.3;
    private static readonly IDistribution<TimeSpan> OrderArrival = EXP(TimeSpan.FromMinutes(1.8));
    private static readonly IDistribution<TimeSpan> ExpressDue = UNIF(TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30));
    private static readonly IDistribution<TimeSpan> StandardDue = UNIF(TimeSpan.FromMinutes(60), TimeSpan.FromMinutes(180));
    private static readonly IDistribution<TimeSpan> ExperiencedPicking = UNIF(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(6));
    private static readonly IDistribution<TimeSpan> TemporaryPicking = UNIF(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(9));

    private class Order {
      public DateTime Due;
      public bool IsExpress;
      public override string ToString() => (IsExpress ? "\u26a1 " : "") + Due.ToString("HH:mm");
    }

    private class Picker {
      public string Name;
      public bool IsExperienced;
      public Order Order; // null if idle
    }

    private class Result {
      public SampleMonitor WaitingTime = new SampleMonitor();
      public int Late;
      public int PickedByTemporary;
    }

    private IEnumerable<Event> OrderGenerator(Simulation env, Store<Order> orders) {
      for (var i = 0; i < NumOrders; i++) {
        yield return env.Timeout(OrderArrival);
        var isExpress = env.Rand(UNIF(0, 1)) < ExpressRatio;
        var order = new Order { Due = env.Now + env.Rand(isExpress ? ExpressDue : StandardDue), IsExpress = isExpress };
        // Smaller values come first. The priority is ignored unless the policy of the items is Priority.
        orders.Put(order, itemPriority: (order.Due - env.StartDate).TotalMinutes);
      }
    }

    private IEnumerable<Event> Pick(Simulation env, Store<Order> orders, Picker picker, Func<Order, bool> filter, IRandom random, Result result) {
      while (true) {
        var get = orders.Get(filter, priority: picker.IsExperienced ? 1 : 2);
        yield return get;
        picker.Order = get.Value;
        yield return env.Timeout((picker.IsExperienced ? ExperiencedPicking : TemporaryPicking).Sample(random));
        if (env.Now > picker.Order.Due) result.Late++;
        if (!picker.IsExperienced) result.PickedByTemporary++;
        picker.Order = null;
      }
    }

    private Result Simulate(QueuePolicy policy, bool isRestricted, int rseed, string replayFile = null) {
      // The seed leads to the same orders and picking times in every run. This requires that the
      // picking times and the policy Random have their own random number generators.
      var env = new Simulation(new DateTime(2026, 1, 5, 8, 0, 0), rseed, TimeSpan.FromMinutes(1));
      var pickingRandom = new PcgRandom(rseed + 1);
      var result = new Result();
      var orders = new Store<Order>(env, itemPolicy: policy, getPolicy: QueuePolicy.Priority, random: new PcgRandom(rseed + 2)) {
        LeadTime = result.WaitingTime // the time that the orders spend in the store
      };
      // Without a filter, any order is accepted
      Func<Order, bool> temporaryFilter = null;
      if (isRestricted) temporaryFilter = x => !x.IsExpress;
      // Temporary staff is ready first, but is still served last
      var pickers = Enumerable.Range(1, NumTemporary).Select(x => new Picker { Name = "Temporary " + x })
        .Concat(Enumerable.Range(1, NumExperienced).Select(x => new Picker { Name = "Experienced " + x, IsExperienced = true })).ToList();
      foreach (var picker in pickers)
        env.Process(Pick(env, orders, picker, picker.IsExperienced ? null : temporaryFilter, pickingRandom, result)).Name = picker.Name;
      env.Process(OrderGenerator(env, orders)).Name = "Arrival";

      if (replayFile != null) {
        // The processes above do not know about the replay
        var recorder = new Recorder(env);
        var (scene, dashboard) = CreateReplay(recorder, orders, pickers, result);
        recorder.SaveHtmlAfter(env, TimeSpan.FromHours(8), replayFile, "Dispatch warehouse", scene, dashboard);
      }

      env.Run(); // until all orders are picked
      return result;
    }

    /// <param name="rseed">The seed of the random number generator.</param>
    /// <param name="replayFile">If given, a replay of the first hours is written to this HTML file. It shows the
    /// policy Priority when temporary staff only picks standard orders.</param>
    public void Simulate(int rseed = RandomSeed, string replayFile = null) {
      Console.WriteLine("== Dispatch warehouse ==");
      Console.WriteLine("Waiting time of {0} orders in minutes, everyone picks all orders:", NumOrders);
      Compare(isRestricted: false, rseed);
      Console.WriteLine();
      Console.WriteLine("Temporary staff only picks standard orders:");
      Compare(isRestricted: true, rseed, replayFile);
    }

    private void Compare(bool isRestricted, int rseed, string replayFile = null) {
      Console.WriteLine("{0,-10}{1,8}{2,10}{3,10}{4,10}{5,12}", "Policy", "Mean", "Std.dev.", "Longest", "Late", "Temporary");
      foreach (var policy in new[] { QueuePolicy.Fifo, QueuePolicy.Lifo, QueuePolicy.Priority, QueuePolicy.Random }) {
        var result = Simulate(policy, isRestricted, rseed, policy == QueuePolicy.Priority ? replayFile : null);
        var waiting = result.WaitingTime;
        // The last column is the ratio of orders that were picked by temporary staff
        Console.WriteLine("{0,-10}{1,8:F1}{2,10:F1}{3,10:F1}{4,10:P1}{5,12:P1}", policy, waiting.Mean, waiting.StdDev, waiting.Max,
          result.Late / (double)NumOrders, result.PickedByTemporary / (double)NumOrders);
      }
    }

    private (Scene, Dashboard) CreateReplay(Recorder recorder, Store<Order> orders, List<Picker> pickers, Result result) {
      var idle = Shape.Rectangle(130, 40, "lightgray");
      var standard = Shape.Rectangle(130, 40, "steelblue");
      var express = Shape.Rectangle(130, 40, "darkorange");
      var track = recorder.Track("Orders", orders);
      var late = recorder.Track("Late", () => result.Late);
      var scene = new Scene(800, 300)
        .Text(40, 40, "Orders by due time (\u26a1 = express), the next one is on the left")
        .Entities(track, StateList.Items, 75, 80, dx: 80, shape: Shape.Rectangle(74, 28), max: 9)
        .Value(late, 40, 270, "Late orders: ");
      for (var i = 0; i < pickers.Count; i++) {
        var picker = pickers[i];
        var x = 105 + 200 * i;
        var order = recorder.Track(picker.Name, () => picker.Order);
        scene.Draw(order, value => value == null ? idle : value.IsExpress ? express : standard, x, 170)
          .Value(recorder.Track(picker.Name + " order", () => picker.Order?.ToString() ?? "idle"), x - 65, 212, size: 14);
      }

      var waiting = recorder.Track("Waiting orders", () => orders.Count);
      var waitingTime = recorder.Track("Waiting time", result.WaitingTime);
      var dashboard = new Dashboard()
        .Line("Waiting orders", waiting)
        .Line("Waiting time in minutes", waitingTime)
        .Table("Statistics", waiting, waitingTime);
      return (scene, dashboard);
    }
  }
}
