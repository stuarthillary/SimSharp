#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;

namespace SimSharp.Processes {
  /// <summary>
  /// The different ways to define how long something takes.
  /// </summary>
  internal static class Duration {
    public static Func<T, Simulation, SimDuration> From<T>(TimeSpan duration) {
      return (_, env) => Convert(env, duration);
    }

    public static Func<T, Simulation, SimDuration> From<T>(IDistribution<TimeSpan> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      return (_, env) => Convert(env, env.Rand(duration));
    }

    public static Func<T, Simulation, SimDuration> From<T>(IDistribution<SimDuration> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      return (_, env) => env.Rand(duration);
    }

    public static Func<T, Simulation, SimDuration> From<T>(Func<T, TimeSpan> duration) {
      if (duration == null) throw new ArgumentNullException(nameof(duration));
      return (entity, env) => Convert(env, duration(entity));
    }

    private static SimDuration Convert(Simulation env, TimeSpan duration) {
      var result = env.ToDuration(duration);
      // As for other timeouts, short delays must not be rounded to 0
      return result == SimDuration.Zero ? new SimDuration(Math.Sign(duration.Ticks)) : result;
    }
  }
}
