#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion


using System;
using System.Collections.Generic;
using System.Linq;
using SimSharp.Models;

namespace SimSharp.Studio {
  /// <summary>
  /// Keeps the runs that are currently displayed. A page does not tell when it is closed, therefore
  /// only the runs that were used most recently are kept.
  /// </summary>
  public sealed class RunStore {
    private const int MaxRuns = 10;

    // the last one was used most recently
    private readonly List<(string Id, LiveRun Run)> runs = new List<(string, LiveRun)>();

    public string Add(LiveRun run) {
      var id = Guid.NewGuid().ToString("N");
      lock (runs) {
        runs.Add((id, run));
        if (runs.Count > MaxRuns) runs.RemoveAt(0);
      }
      return id;
    }

    /// <returns>Null if the run does not exist anymore.</returns>
    public LiveRun Find(string id) {
      lock (runs) {
        var entry = runs.FirstOrDefault(x => x.Id == id);
        if (entry.Run == null) return null;
        runs.Remove(entry);
        runs.Add(entry);
        return entry.Run;
      }
    }
  }
}
