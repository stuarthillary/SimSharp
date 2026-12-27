#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace SimSharp.Visualization {
  /// <summary>
  /// Inserts a recording as JSON into the page Player.html.
  /// </summary>
  internal static class HtmlPlayer {
    private const string Placeholder = "/*RECORDING*/";

    public static void Write(TextWriter writer, Recorder recorder, string title, Scene scene, Dashboard dashboard) {
      string template;
      using (var stream = typeof(HtmlPlayer).Assembly.GetManifestResourceStream("SimSharp.Visualization.Player.html"))
      using (var reader = new StreamReader(stream))
        template = reader.ReadToEnd();

      var position = template.IndexOf(Placeholder, StringComparison.Ordinal);
      writer.Write(template.Substring(0, position));
      WriteRecording(writer, recorder, title, scene, dashboard);
      writer.Write(template.Substring(position + Placeholder.Length));
    }

    private static void WriteRecording(TextWriter w, Recorder recorder, string title, Scene scene, Dashboard dashboard) {
      var env = recorder.Environment;
      var stepsPerSecond = env.ToDouble(TimeSpan.FromSeconds(1));
      string Seconds(SimTime time) => Number(env.ToDouble(time - SimTime.Zero) / stepsPerSecond);

      void WriteValue(object value) {
        if (value == null) w.Write("null");
        else if (value is bool b) w.Write(b ? "true" : "false");
        else if (value is Movement m)
          w.Write("[" + string.Join(",", Number(m.FromX), Number(m.FromY), Number(m.ToX), Number(m.ToY), Seconds(m.Start), Seconds(m.End)) + "]");
        else if (IsNumber(value)) w.Write(Number(Convert.ToDouble(value, CultureInfo.InvariantCulture)));
        else WriteString(w, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty);
      }
      void WriteSeries(Series series) {
        w.Write("[");
        WriteList(w, series.GetPoints(), point => {
          w.Write("[" + Seconds(point.Key) + ",");
          WriteValue(point.Value);
          w.Write("]");
        });
        w.Write("]");
      }

      w.Write("{\"title\":");
      WriteString(w, title ?? string.Empty);
      w.Write(",\"startDate\":");
      WriteString(w, env.StartDate.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture));
      w.Write(",\"start\":" + Seconds(recorder.StartTime));
      w.Write(",\"end\":" + Seconds(env.NowT));

      if (scene != null) {
        w.Write(",\"scene\":");
        scene.Write(w, recorder.Tracks);
      }
      if (dashboard != null) {
        w.Write(",\"dashboard\":");
        dashboard.Write(w, recorder.Tracks);
      }

      // entities are only written once, the stays refer to their ids
      var entities = new SortedDictionary<int, Entity>();
      string Id(Entity entity) {
        entities[entity.Id] = entity;
        return entity.Id.ToString(CultureInfo.InvariantCulture);
      }
      w.Write(",\"tracks\":[");
      WriteList(w, recorder.Tracks, track => {
        w.Write("{\"name\":");
        WriteString(w, track.Name);
        w.Write(",\"kind\":\"" + track.KindName + "\"");
        if (track.Values != null) {
          w.Write(",\"values\":");
          WriteSeries(track.Values);
        }
        if (track is StateTrack state) {
          w.Write(",\"capacity\":" + Number(state.Capacity) + ",\"lists\":{");
          // the stays are sorted by their position in the list: entity, from, to, assigned
          WriteList(w, state.Stays.GroupBy(x => x.List), list => {
            var stays = list.ToList();
            stays.Sort(Stay.CompareOrder);
            w.Write("\"" + list.Key + "\":[");
            WriteList(w, stays, x => w.Write("[" + Id(x.Entity) + "," + Seconds(x.From)
              + (x.To == null && x.Assigned == null ? "" : "," + (x.To == null ? "null" : Seconds(x.To.Value)))
              + (x.Assigned == null ? "" : "," + Id(x.Assigned)) + "]"));
            w.Write("]");
          });
          w.Write("}");
        }
        w.Write("}");
      });
      w.Write("],\"entities\":{");
      WriteList(w, entities, entity => {
        w.Write("\"" + entity.Key.ToString(CultureInfo.InvariantCulture) + "\":{\"label\":");
        WriteString(w, entity.Value.Label);
        if (entity.Value.Properties.Count > 0) {
          w.Write(",\"properties\":{");
          WriteList(w, entity.Value.Properties, property => {
            WriteString(w, property.Key);
            w.Write(":");
            WriteSeries(property.Value);
          });
          w.Write("}");
        }
        w.Write("}");
      });
      w.Write("}}");
    }

    private static bool IsNumber(object value) {
      if (value is Enum) return false;
      var type = Type.GetTypeCode(value.GetType());
      return type >= TypeCode.SByte && type <= TypeCode.Decimal;
    }

    internal static void WriteList<T>(TextWriter w, IEnumerable<T> items, Action<T> write) {
      var first = true;
      foreach (var item in items) {
        if (!first) w.Write(",");
        first = false;
        write(item);
      }
    }

    internal static string Number(double value) {
      // JSON does not know infinity, e.g., as the capacity of a container
      if (double.IsNaN(value) || double.IsInfinity(value)) return "null";
      return value.ToString("R", CultureInfo.InvariantCulture);
    }

    internal static void WriteString(TextWriter w, string value) {
      w.Write('"');
      foreach (var c in value) {
        // < and > must not end the surrounding script element
        if (c == '"' || c == '\\') w.Write("\\" + c);
        else if (c < ' ' || c == '<' || c == '>' || c == '&' || c == '\u2028' || c == '\u2029' || char.IsSurrogate(c))
          w.Write("\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture));
        else w.Write(c);
      }
      w.Write('"');
    }
  }
}
