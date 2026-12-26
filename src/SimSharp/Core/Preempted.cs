#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp {
  public sealed class Preempted {
    public Process By { get; private set; }
    /// <summary>
    /// The time at which the preempted process was granted the resource.
    /// </summary>
    public DateTime UsageSince => environment.ToDateTime(UsageSinceT);
    /// <inheritdoc cref="UsageSince"/>
    public SimTime UsageSinceT { get; private set; }

    private readonly Simulation environment;

    public Preempted(Simulation environment, Process by, SimTime usageSince) {
      this.environment = environment;
      By = by;
      UsageSinceT = usageSince;
    }
  }
}
