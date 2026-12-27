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
  public class MM1Queueing {
    private static readonly ExponentialTime OrderArrival = EXP(TimeSpan.FromMinutes(3.33));
    private static readonly ExponentialTime ProcessingTime = EXP(TimeSpan.FromMinutes(2.5));
    private static readonly TimeSpan WarmupTime = TimeSpan.FromDays(32);
    
    private IEnumerable<Event> Source(Simulation env, Resource server) {
      while (true) {
        yield return env.Timeout(OrderArrival);
        env.Process(Order(env, server));
      }
    }

    private IEnumerable<Event> Order(Simulation env, Resource server) {
      using (var req = server.Request()) {
        yield return req;
        yield return env.Timeout(ProcessingTime);
      }
    }

    private IEnumerable<Event> HandleWarmup(Simulation env, TimeSpan warmupTime, params IMonitor[] monitors) {
      foreach (var mon in monitors) mon.Active = false;
      yield return env.Timeout(warmupTime);
      foreach (var mon in monitors) mon.Active = true;
    }

    /// <param name="repetitions">The number of simulation runs.</param>
    /// <param name="replayFile">If given, a replay of some days of the first run is written to this HTML file.</param>
    public void Simulate(int repetitions = 5, string replayFile = null) {
      var lambda = 1 / OrderArrival.Mean.TotalDays;
      var mu = 1 / ProcessingTime.Mean.TotalDays;
      var rho = lambda / mu;
      var analyticWIP = rho / (1 - rho);
      var analyticLeadtime = 1 / (mu - lambda);
      var analyticWaitingtime = rho / (mu - lambda);

      var env = new Simulation(randomSeed: 1, defaultStep: TimeSpan.FromDays(1));
      var utilization = new TimeSeriesMonitor(env, name: "Utilization");
      var wip = new TimeSeriesMonitor(env, name: "WIP", collect: true);
      var leadtime = new SampleMonitor(name: "Lead time", collect: true);
      var waitingtime = new SampleMonitor(name: "Waiting time", collect: true);

      env.Log("Analytical results of this system:");
      env.Log("Time\tUtilization.Mean\tWIP.Mean\tLeadtime.Mean\tWaitingTime.Mean");
      env.Log("{4}\t{0}\t{1}\t{2}\t{3}", rho, analyticWIP, analyticLeadtime, analyticWaitingtime, double.PositiveInfinity);
      env.Log("");

      // example to create a running report of these measures every simulated week
      //var report = Report.CreateBuilder(env)
      //  .Add("Utilization", utilization, Report.Measures.Mean | Report.Measures.StdDev)
      //  .Add("WIP", wip, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
      //  .Add("Leadtime", leadtime, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
      //  .Add("WaitingTime", waitingtime, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
      //  .SetOutput(env.Logger) // use a "new StreamWriter("report.csv")" to direct to a file
      //  .SetSeparator("\t")
      //  .SetPeriodicUpdate(TimeSpan.FromDays(7), withHeaders: true)
      //  .Build();

      var summary = Report.CreateBuilder(env)
        .Add("Utilization", utilization, Report.Measures.Mean)
        .Add("WIP", wip, Report.Measures.Mean)
        .Add("Leadtime", leadtime, Report.Measures.Mean)
        .Add("WaitingTime", waitingtime, Report.Measures.Mean)
        .SetOutput(env.Logger)
        .SetSeparator("\t")
        .SetFinalUpdate(withHeaders: false) // creates a summary of the means at the end
        .SetTimeAPI(useDApi: true)
        .Build();

      env.Log("Simulated results of this system (" + repetitions + " repetitions):");
      env.Log("");
      summary.WriteHeader(); // write the header just once

      for (var i = 0; i < repetitions; i++) {
        env.Reset(i + 1); // reset environment
        utilization.Reset(); // reset monitors
        wip.Reset();
        leadtime.Reset();
        waitingtime.Reset();
        var server = new Resource(env, capacity: 1) {
          Utilization = utilization,
          WIP = wip,
          LeadTime = leadtime,
          WaitingTime = waitingtime,
        };

        env.Process(Source(env, server));
        if (i == 0 && replayFile != null) {
          // The monitors are not active during the warmup
          env.Timeout(WarmupTime).AddCallback(_ => {
            // A recorder is only valid until the environment is reset
            var recorder = new Recorder(env);
            var scene = CreateScene(recorder, server);
            var dashboard = CreateDashboard(env, recorder, server, rho, analyticWIP, analyticLeadtime, analyticWaitingtime);
            recorder.SaveHtmlAfter(env, TimeSpan.FromDays(3), replayFile, "M/M/1 queueing", scene, dashboard);
          });
        }
        env.Process(HandleWarmup(env, WarmupTime, utilization, wip, leadtime, waitingtime));
        env.Run(TimeSpan.FromDays(365));
      }

      env.Log("");
      env.Log("Detailed results from the last run:");
      env.Log("");
      env.Log(utilization.Summarize());
      env.Log(wip.Summarize(maxBins: 10, binWidth: 2));
      env.Log(leadtime.Summarize(maxBins: 10, binWidth: 5 / 1440.0));
      env.Log(waitingtime.Summarize(maxBins: 10, binWidth: 4 / 1440.0));  ;
    }

    private Scene CreateScene(Recorder recorder, Resource server) {
      var track = recorder.Track("Server", server);
      var queue = recorder.Track("Queue length", () => server.WaitingRequests.Count());
      var order = Shape.Circle(15);
      return new Scene(760, 200)
        .Value(queue, 40, 40, "Queue: ")
        .Entities(track, StateList.Waiting, 560, 100, dx: -42, shape: order, max: 13)
        .Text(630, 40, "Server")
        .Draw(Shape.Rectangle(70, 70, "none"), 655, 105)
        .Entities(track, StateList.Active, 655, 100, shape: order);
    }

    private Dashboard CreateDashboard(Simulation env, Recorder recorder, Resource server, double analyticUtilization, double analyticWIP, double analyticLeadtime, double analyticWaitingtime) {
      // The monitors use the unit of the environment, but a day is too long for the replay
      double ToMinutes(double time) => env.ToTimeSpan(time).TotalMinutes;
      SampleMonitor InMinutes(ISampleMonitor monitor) {
        var result = new SampleMonitor();
        monitor.Updated += (_, __) => result.Add(ToMinutes(monitor.Last));
        return result;
      }

      var wip = recorder.Track("Orders in the system", server.WIP);
      var expectedWip = recorder.Track("Expected orders in the system", () => analyticWIP);
      var leadtime = recorder.Track("Lead time", InMinutes(server.LeadTime));
      var expectedLeadtime = recorder.Track("Expected lead time", () => ToMinutes(analyticLeadtime));
      var waitingtime = recorder.Track("Waiting time", InMinutes(server.WaitingTime));
      var expectedWaitingtime = recorder.Track("Expected waiting time", () => ToMinutes(analyticWaitingtime));
      var utilization = recorder.Track("Utilization", server.Utilization);
      var expectedUtilization = recorder.Track("Expected utilization", () => analyticUtilization);
      return new Dashboard()
        .Line("Orders in the system", wip, expectedWip)
        .Line("Lead time in minutes", leadtime, expectedLeadtime)
        .Table("Statistics, times in minutes", utilization, expectedUtilization, wip, expectedWip,
          leadtime, expectedLeadtime, waitingtime, expectedWaitingtime);
    }
  }
}
