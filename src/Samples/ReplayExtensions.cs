#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using SimSharp.Visualization;

namespace SimSharp.Samples {
  internal static class ReplayExtensions {
    /// <summary>
    /// Writes the replay after the given time and stops recording. The simulation continues, but its replay
    /// would be too long to watch.
    /// </summary>
    public static void SaveHtmlAfter(this Recorder recorder, Simulation env, TimeSpan duration, string path, string title, Scene scene, Dashboard dashboard = null) {
      env.Timeout(duration).AddCallback(_ => {
        recorder.SaveHtml(path, title, scene, dashboard);
        recorder.Dispose();
      });
    }
  }
}
