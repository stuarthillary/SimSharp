#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;

namespace SimSharp.Models {
  /// <summary>
  /// A duration whose parameters can be changed during a run. This affects all durations that are sampled later.
  /// </summary>
  internal sealed class ChangeableDuration : IDistribution<TimeSpan> {
    private readonly ModelTimeUnit unit;
    private ModelDuration settings;
    private IDistribution<TimeSpan> distribution;

    public ChangeableDuration(ModelTimeUnit unit, ModelDuration settings = null) {
      this.unit = unit;
      Change(settings);
    }

    /// <summary>
    /// Returns whether there is a difference. Null is ignored, because the previous duration may still be required.
    /// </summary>
    public bool Change(ModelDuration value) {
      // the same distribution must be kept, because it may have a state
      if (value == null || ModelSerializer.AreEqual(value, settings)) return false;
      settings = value;
      distribution = value.ToDistribution(unit);
      return true;
    }

    public TimeSpan Sample(IRandom random) => distribution.Sample(random);
    public IEnumerable<TimeSpan> Sample(IRandom random, int n) => distribution.Sample(random, n);
  }

  /// <summary>
  /// If the capacity is reduced, those that use the resource can finish, but nobody else obtains it until enough of them have.
  /// </summary>
  internal sealed class ChangeableResource : Resource {
    public ChangeableResource(Simulation environment, int capacity) : base(environment, capacity) { }

    public void SetCapacity(int capacity) {
      Capacity = capacity;
      TriggerRequest();
    }
  }

  /// <inheritdoc cref="ChangeableResource"/>
  internal sealed class ChangeablePreemptiveResource : PreemptiveResource {
    public ChangeablePreemptiveResource(Simulation environment, int capacity) : base(environment, capacity) { }

    public void SetCapacity(int capacity) {
      Capacity = capacity;
      TriggerRequest();
    }

    protected override void DoRequest(PreemptiveRequest request) {
      // Otherwise, it would interrupt a user without obtaining the resource
      if (InUse <= Capacity) base.DoRequest(request);
    }
  }
}
