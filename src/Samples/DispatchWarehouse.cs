#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using static SimSharp.Distributions;

namespace SimSharp.Samples {
  public class DispatchWarehouse {
    /*
     * Dispatch warehouse example
     *
     * Covers:
     *  - Resources: Store<T>
     *  - Queueing policies for items and waiting gets
     *  - Comparison of several scenarios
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
        var order = new Order { Due = env.Now + env.Rand(isExpress ? ExpressDue : StandardDue) };
        // Smaller values come first. The priority is ignored unless the policy of the items is Priority.
        orders.Put(order, itemPriority: (order.Due - env.StartDate).TotalMinutes);
      }
    }

    private IEnumerable<Event> Picker(Simulation env, Store<Order> orders, bool isExperienced, Result result) {
      while (true) {
        var get = orders.Get(priority: isExperienced ? 1 : 2);
        yield return get;
        yield return env.Timeout(isExperienced ? ExperiencedPicking : TemporaryPicking);
        if (env.Now > get.Value.Due) result.Late++;
        if (!isExperienced) result.PickedByTemporary++;
      }
    }

    private Result Simulate(QueuePolicy policy, int rseed) {
      // The seed leads to the same orders and picking times for every policy. This requires
      // that the policy Random has its own random number generator.
      var env = new Simulation(rseed, TimeSpan.FromMinutes(1));
      var result = new Result();
      var orders = new Store<Order>(env, itemPolicy: policy, getPolicy: QueuePolicy.Priority, random: new PcgRandom(rseed)) {
        LeadTime = result.WaitingTime // the time that the orders spend in the store
      };
      // Temporary staff is ready first, but is still served last
      for (var i = 0; i < NumTemporary; i++) env.Process(Picker(env, orders, false, result));
      for (var i = 0; i < NumExperienced; i++) env.Process(Picker(env, orders, true, result));
      env.Process(OrderGenerator(env, orders));
      env.Run(); // until all orders are picked
      return result;
    }

    public void Simulate(int rseed = RandomSeed) {
      Console.WriteLine("== Dispatch warehouse ==");
      Console.WriteLine("Waiting time of {0} orders in minutes:", NumOrders);
      Console.WriteLine("{0,-10}{1,8}{2,10}{3,10}{4,10}", "Policy", "Mean", "Std.dev.", "Longest", "Late");
      Result result = null;
      foreach (var policy in new[] { QueuePolicy.Fifo, QueuePolicy.Lifo, QueuePolicy.Priority, QueuePolicy.Random }) {
        result = Simulate(policy, rseed);
        var waiting = result.WaitingTime;
        Console.WriteLine("{0,-10}{1,8:F1}{2,10:F1}{3,10:F1}{4,10:P1}", policy, waiting.Mean, waiting.StdDev, waiting.Max, result.Late / (double)NumOrders);
      }
      // This does not depend on the policy of the items
      Console.WriteLine("Temporary staff picked {0:P1} of the orders.", result.PickedByTemporary / (double)NumOrders);
    }
  }
}
