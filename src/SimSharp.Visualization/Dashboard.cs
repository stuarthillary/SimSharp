#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SimSharp.Visualization {
  /// <summary>
  /// Charts and tables that are displayed below the drawing of a replay. They follow its current time.
  /// </summary>
  /// <remarks>
  /// All of them display tracks with numbers: values, monitors, and samples. For a resource it is the usage,
  /// for a container the level, and for a store the number of items.
  /// </remarks>
  public sealed class Dashboard {
    /// <summary>
    /// The number of tracks that can be distinguished by color in a chart.
    /// </summary>
    public const int MaxTracksPerChart = 4;

    private class Element {
      public string Type;
      public string Title;
      public Track[] Tracks;
    }

    private readonly List<Element> elements = new List<Element>();

    /// <summary>
    /// Adds a chart of values over time. Samples are displayed as dots.
    /// </summary>
    /// <param name="title">The title, it should contain the unit.</param>
    /// <param name="tracks">The tracks, they share one axis and thus should have the same unit.</param>
    public Dashboard Line(string title, params Track[] tracks) {
      if (tracks != null && tracks.Length > MaxTracksPerChart)
        throw new ArgumentException("A chart can display up to " + MaxTracksPerChart + " tracks.", nameof(tracks));
      return Add("line", title, tracks);
    }

    /// <summary>
    /// Adds a table with statistics from the start of the recording to the current time of the replay.
    /// </summary>
    /// <remarks>
    /// Values are weighted by the time for which they lasted, samples are not. Thus, the statistics are those of
    /// <see cref="TimeSeriesMonitor"/> and <see cref="SampleMonitor"/>. However, minimum and maximum do not include
    /// values that were replaced at the same time.
    /// </remarks>
    /// <param name="title">The title of the table.</param>
    /// <param name="tracks">The tracks, each of them is a row.</param>
    public Dashboard Table(string title, params Track[] tracks) {
      return Add("table", title, tracks);
    }

    private Dashboard Add(string type, string title, Track[] tracks) {
      if (string.IsNullOrEmpty(title)) throw new ArgumentException("A title is required.", nameof(title));
      if (tracks == null || tracks.Length == 0) throw new ArgumentException("At least one track is required.", nameof(tracks));
      if (tracks.Contains(null)) throw new ArgumentNullException(nameof(tracks));
      var other = tracks.FirstOrDefault(x => !x.IsNumeric);
      if (other != null) throw new ArgumentException("The track " + other.Name + " does not contain numbers.", nameof(tracks));
      elements.Add(new Element { Type = type, Title = title, Tracks = tracks.ToArray() });
      return this;
    }

    /// <exception cref="ArgumentException">Thrown when the dashboard uses tracks of a different recorder.</exception>
    internal void Validate(IReadOnlyList<Track> tracks) {
      var unknown = elements.SelectMany(x => x.Tracks).FirstOrDefault(x => !tracks.Contains(x));
      if (unknown != null) throw new ArgumentException("The track " + unknown.Name + " of the dashboard does not belong to this recorder.", "dashboard");
    }

    internal void Write(TextWriter w, IReadOnlyList<Track> tracks) {
      var indices = new Dictionary<Track, int>();
      for (var i = 0; i < tracks.Count; i++) indices.Add(tracks[i], i);
      w.Write("[");
      HtmlPlayer.WriteList(w, elements, x => {
        w.Write("{\"type\":\"" + x.Type + "\",\"title\":");
        HtmlPlayer.WriteString(w, x.Title);
        w.Write(",\"tracks\":[" + string.Join(",", x.Tracks.Select(track => indices[track])) + "]}");
      });
      w.Write("]");
    }
  }
}
