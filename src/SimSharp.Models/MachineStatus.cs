#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Linq;

namespace SimSharp.Models {
  /// <summary>
  /// The state and the statistics of a machine during a run. It is the <see cref="Process.Subject"/> of its breakdowns.
  /// </summary>
  public sealed class MachineStatus {
    /// <summary>The name of the machine, or its id if it does not have one.</summary>
    public string Name { get; internal set; }

    /// <summary>
    /// The entities that wait and those that are processed. Breakdowns occupy it as well.
    /// </summary>
    public PreemptiveResource Resource => resource;
    private readonly ChangeablePreemptiveResource resource;

    /// <summary>The number of units that are broken, including those that wait for the repair.</summary>
    public int Broken => Resource.ActiveRequests.Count(x => x.Owner?.Subject == this);
    /// <summary>The number of units that process entities.</summary>
    public int Working => Resource.InUse - Broken;

    /// <summary>
    /// The proportion of the capacity that processes entities. This may be more than 1 for some time after the capacity was reduced during the run.
    /// </summary>
    public TimeSeriesMonitor Utilization { get; }
    /// <summary>The proportion of the capacity that is broken.</summary>
    public TimeSeriesMonitor Downtime { get; }
    /// <summary>The number of entities that wait, including interrupted ones.</summary>
    public TimeSeriesMonitor QueueLength { get; }
    /// <summary>The time from a breakdown until the end of its repair, only for completed repairs.</summary>
    public SampleMonitor OutageTime { get; }

    internal MachineStatus(Simulation env, string name, int capacity) {
      Name = name;
      Utilization = new TimeSeriesMonitor(env, 0, "Utilization of " + name);
      Downtime = new TimeSeriesMonitor(env, 0, "Downtime of " + name);
      QueueLength = new TimeSeriesMonitor(env, 0, "Queue length of " + name);
      OutageTime = new SampleMonitor("Outage time of " + name);
      resource = new ChangeablePreemptiveResource(env, capacity) { QueueLength = QueueLength };
      Resource.Changed += (_, change) => { if (change.List == StateList.Active) Update(); };
    }

    internal void SetCapacity(int capacity) {
      resource.SetCapacity(capacity);
      Update();
    }

    private void Update() {
      var broken = Broken;
      Utilization.UpdateTo((Resource.InUse - broken) / (double)Resource.Capacity);
      Downtime.UpdateTo(broken / (double)Resource.Capacity);
    }
  }
}
