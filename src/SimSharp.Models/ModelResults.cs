#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Collections.Generic;

namespace SimSharp.Models {
  /// <summary>
  /// The statistics of a run between the end of its warm-up and a certain time. All times are in the time unit of the model.
  /// </summary>
  public sealed class ModelResults {
    /// <summary>The time until which the run was simulated.</summary>
    public double Time { get; internal set; }
    /// <summary>The time since the end of the warm-up, or 0 if that has not ended yet.</summary>
    public double MeasuredTime { get; internal set; }
    /// <summary>The number of entities in the model.</summary>
    public ResultStatistic Wip { get; internal set; }
    /// <summary>The time from the creation of an entity until it has reached an exit.</summary>
    public ResultStatistic TimeInSystem { get; internal set; }
    /// <summary>The number of entities that have reached an exit.</summary>
    public long Completed { get; internal set; }
    /// <summary>
    /// How often an entity, or a part of one, had to wait for too long or did not find enough space. Some of them may have continued on another way.
    /// </summary>
    public long GaveUp { get; internal set; }
    public IReadOnlyList<MachineResults> Machines { get; internal set; }
    public IReadOnlyList<ResourceResults> Resources { get; internal set; }
    public IReadOnlyList<StorageResults> Storages { get; internal set; }
    /// <summary>The nodes at which entities wait for a resource.</summary>
    public IReadOnlyList<ObtainResults> Seizes { get; internal set; }
    /// <summary>The nodes at which entities wait for space in a storage.</summary>
    public IReadOnlyList<ObtainResults> Puts { get; internal set; }
    /// <summary>The nodes at which entities wait for items.</summary>
    public IReadOnlyList<ObtainResults> Takes { get; internal set; }
    public IReadOnlyList<ExitResults> Exits { get; internal set; }
  }

  /// <summary>Describes the values of a variable. It is null if there are none yet.</summary>
  public sealed class ResultStatistic {
    public double Mean { get; }
    public double Max { get; }

    private ResultStatistic(double mean, double max) {
      Mean = mean;
      Max = max;
    }

    internal static ResultStatistic Create(ISampleMonitor monitor) => GetCount(monitor) > 0 ? new ResultStatistic(monitor.Mean, monitor.Max) : null;
    internal static long GetCount(ISampleMonitor monitor) => ((SampleMonitor)monitor).Count;
    // The mean is weighted by the time
    internal static ResultStatistic Create(ITimeSeriesMonitor monitor) => ((TimeSeriesMonitor)monitor).TotalTimeD > 0 ? new ResultStatistic(monitor.Mean, monitor.Max) : null;
  }

  public sealed class MachineResults {
    /// <summary>The id of the node.</summary>
    public string Id { get; internal set; }
    /// <summary>The number of entities that were processed.</summary>
    public long Processed { get; internal set; }
    /// <summary>The number of entities that had to wait for too long.</summary>
    public long GaveUp { get; internal set; }
    /// <summary>The proportion of the capacity that processes entities.</summary>
    public ResultStatistic Utilization { get; internal set; }
    /// <summary>The proportion of the capacity that is broken.</summary>
    public ResultStatistic Downtime { get; internal set; }
    /// <summary>The number of entities that wait, including interrupted ones.</summary>
    public ResultStatistic Queue { get; internal set; }
    /// <summary>
    /// The time until an entity obtains the machine. This includes neither those that gave up, nor the time after an interruption.
    /// </summary>
    public ResultStatistic WaitingTime { get; internal set; }
    /// <summary>The time from a breakdown until the end of its repair.</summary>
    public ResultStatistic OutageTime { get; internal set; }
    /// <summary>The number of entities that were processed together, or null if the machine does not process batches.</summary>
    public ResultStatistic BatchSize { get; internal set; }
  }

  public sealed class StorageResults {
    public string Id { get; internal set; }
    /// <summary>The number of items.</summary>
    public ResultStatistic Level { get; internal set; }
    /// <summary>The time from adding an item until it is taken, the oldest ones are taken first.</summary>
    public ResultStatistic StorageTime { get; internal set; }
  }

  public sealed class ResourceResults {
    public string Id { get; internal set; }
    /// <summary>The proportion of the capacity that is in use.</summary>
    public ResultStatistic Utilization { get; internal set; }
    /// <summary>The number of entities and repairs that wait.</summary>
    public ResultStatistic Queue { get; internal set; }
    /// <summary>The time until the resource is obtained by an entity or a repair, separately after each interruption.</summary>
    public ResultStatistic WaitingTime { get; internal set; }
  }

  /// <summary>Describes how entities wait for a resource, for space, or for items.</summary>
  public sealed class ObtainResults {
    /// <summary>The id of the node.</summary>
    public string Id { get; internal set; }
    /// <summary>The number of entities that have obtained what they wanted.</summary>
    public long Obtained { get; internal set; }
    /// <summary>The number of entities that had to wait for too long, or that did not find enough space.</summary>
    public long GaveUp { get; internal set; }
    /// <summary>The number of entities that wait.</summary>
    public ResultStatistic Queue { get; internal set; }
    /// <summary>The time until an entity obtains everything. This does not include those that gave up.</summary>
    public ResultStatistic WaitingTime { get; internal set; }
  }

  public sealed class ExitResults {
    /// <summary>The id of the node.</summary>
    public string Id { get; internal set; }
    /// <summary>The number of entities that have reached this exit.</summary>
    public long Completed { get; internal set; }
    /// <summary>The time from the creation of an entity until it has reached this exit.</summary>
    public ResultStatistic TimeInSystem { get; internal set; }
  }
}
