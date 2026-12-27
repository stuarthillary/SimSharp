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
  /// A drawing in which recorded tracks are displayed. The model does not need to know about it.
  /// </summary>
  /// <remarks>
  /// The origin is at the top left, x increases to the right and y increases to the bottom. Elements are
  /// drawn in the order in which they were added, but entities are always in front.
  /// 
  /// An entity is only displayed once. If it is part of several elements, e.g., a car uses a pump and waits for
  /// fuel, the element that was added last determines its position and shape.
  /// This also applies if that element does not have enough space for it and only displays a number instead.
  /// </remarks>
  public sealed class Scene {
    private class Element {
      public string Type;
      public Track[] Tracks;
      public Action<TextWriter, Func<Track, int>> Write;
    }

    private static readonly Shape DefaultShape = Shape.Rectangle(70, 26);

    private readonly List<Element> elements = new List<Element>();

    public double Width { get; }
    public double Height { get; }

    public Scene(double width = 800, double height = 400) {
      if (!(width > 0)) throw new ArgumentException("The width must be > 0.", nameof(width));
      if (!(height > 0)) throw new ArgumentException("The height must be > 0.", nameof(height));
      Width = width;
      Height = height;
    }

    /// <summary>
    /// Adds a text that does not change. It starts at the given position.
    /// </summary>
    public Scene Text(double x, double y, string text, double size = 16, string color = null) {
      return Add("text", x, y, (w, _) => {
        Write(w, "text", text);
        Write(w, "size", size);
        Write(w, "color", color);
      });
    }

    /// <summary>
    /// Adds a shape that does not change.
    /// </summary>
    public Scene Draw(Shape shape, double x, double y) {
      if (shape == null) throw new ArgumentNullException(nameof(shape));
      return Add("draw", x, y, (w, _) => Write(w, shape));
    }

    /// <summary>
    /// Adds a shape that depends on a value, e.g., the color of a machine that may be broken.
    /// The label is the name of the track.
    /// </summary>
    /// <param name="track">The track of the value.</param>
    /// <param name="getShape">Returns the shape for a value or null if nothing should be displayed. It is called when the recording is written.</param>
    /// <param name="x">The horizontal position of the center.</param>
    /// <param name="y">The vertical position of the center.</param>
    public Scene Draw<T>(ValueTrack<T> track, Func<T, Shape> getShape, double x, double y) {
      if (track == null) throw new ArgumentNullException(nameof(track));
      if (getShape == null) throw new ArgumentNullException(nameof(getShape));
      return Add("drawValue", x, y, (w, index) => {
        // every shape is only written once, the states refer to them and belong to the values of the track
        var shapes = new List<string>();
        var states = track.Series.Points.Select(point => {
          var shape = getShape(point.Value);
          if (shape == null) return -1;
          var text = new StringWriter();
          shape.Write(text);
          var state = shapes.IndexOf(text.ToString());
          if (state >= 0) return state;
          shapes.Add(text.ToString());
          return shapes.Count - 1;
        }).ToList();
        w.Write(",\"track\":" + index(track) + ",\"shapes\":[" + string.Join(",", shapes) + "],\"states\":[" + string.Join(",", states) + "]");
      }, track);
    }

    /// <summary>
    /// Displays the entities in a list in a row, e.g., those that wait for a resource.
    /// </summary>
    /// <remarks>
    /// Entities that use a resource with a capacity of up to 50 keep their position, all others move up.
    /// In a <see cref="ResourcePool"/>, the position belongs to the resource that is used, in the order of the pool.
    /// </remarks>
    /// <param name="track">The track of the resource, container or store.</param>
    /// <param name="list">The list to display.</param>
    /// <param name="x">The horizontal position of the first entity.</param>
    /// <param name="y">The vertical position of the first entity.</param>
    /// <param name="dx">The horizontal distance to the next entity.</param>
    /// <param name="dy">The vertical distance to the next entity.</param>
    /// <param name="shape">The shape of the entities, defaults to a rectangle with the label.</param>
    /// <param name="max">The number of entities to display. If there are more, their number is displayed instead of the last one.</param>
    public Scene Entities(StateTrack track, StateList list, double x, double y, double dx = 76, double dy = 0, Shape shape = null, int max = 10) {
      if (track == null) throw new ArgumentNullException(nameof(track));
      if (max <= 0) throw new ArgumentException("The number of entities must be > 0.", nameof(max));
      return Add("entities", x, y, (w, index) => {
        w.Write(",\"track\":" + index(track) + ",\"list\":\"" + list + "\"");
        Write(w, "dx", dx);
        Write(w, "dy", dy);
        Write(w, "max", max);
        Write(w, shape ?? DefaultShape);
      }, track);
    }

    /// <summary>
    /// Displays the entities that have a position while they are part of any track.
    /// </summary>
    /// <param name="property">The name of a property of type <see cref="Movement"/> that was given to <see cref="Recorder.Describe{T}(Func{T, object}, string)"/>.</param>
    /// <param name="shape">The shape of the entities, defaults to a rectangle with the label.</param>
    /// <param name="originX">The horizontal position in the scene that corresponds to 0 in the model.</param>
    /// <param name="originY">The vertical position in the scene that corresponds to 0 in the model.</param>
    /// <param name="scale">The length in the scene that corresponds to 1 in the model.</param>
    public Scene MovingEntities(string property, Shape shape = null, double originX = 0, double originY = 0, double scale = 1) {
      if (string.IsNullOrEmpty(property)) throw new ArgumentException("The name of a property is required.", nameof(property));
      return Add("movingEntities", originX, originY, (w, _) => {
        Write(w, "property", property);
        Write(w, "scale", scale);
        Write(w, shape ?? DefaultShape);
      });
    }

    /// <summary>
    /// Displays a shape that moves.
    /// </summary>
    /// <param name="position">The track of the position.</param>
    /// <param name="shape">The shape, defaults to a rectangle with the label.</param>
    /// <param name="originX">The horizontal position in the scene that corresponds to 0 in the model.</param>
    /// <param name="originY">The vertical position in the scene that corresponds to 0 in the model.</param>
    /// <param name="scale">The length in the scene that corresponds to 1 in the model.</param>
    /// <param name="label">A track whose value is displayed as label, defaults to the name of <paramref name="position"/>.</param>
    public Scene Moving(ValueTrack<Movement> position, Shape shape = null, double originX = 0, double originY = 0, double scale = 1, Track label = null) {
      if (position == null) throw new ArgumentNullException(nameof(position));
      if (label is StateTrack) throw new ArgumentException("The label must be the track of a value.", nameof(label));
      return Add("moving", originX, originY, (w, index) => {
        w.Write(",\"track\":" + index(position));
        if (label != null) w.Write(",\"labelTrack\":" + index(label));
        Write(w, "scale", scale);
        Write(w, shape ?? DefaultShape);
      }, label == null ? new Track[] { position } : new[] { position, label });
    }

    /// <summary>
    /// Displays the level of a container, the number of items in a store, or the usage of a resource as a bar
    /// that is filled from the bottom. If the capacity is not limited, it is relative to the highest recorded level.
    /// </summary>
    /// <param name="track">The track of the resource, container or store.</param>
    /// <param name="x">The left side of the bar.</param>
    /// <param name="y">The top of the bar.</param>
    /// <param name="width">The width of the bar.</param>
    /// <param name="height">The height of the bar.</param>
    /// <param name="color">The color of the filled part.</param>
    public Scene Level(StateTrack track, double x, double y, double width = 40, double height = 100, string color = null) {
      if (track == null) throw new ArgumentNullException(nameof(track));
      return Add("level", x, y, (w, index) => {
        w.Write(",\"track\":" + index(track));
        Write(w, "width", width);
        Write(w, "height", height);
        Write(w, "color", color);
      }, track);
    }

    /// <summary>
    /// Displays a value as text. It starts at the given position.
    /// </summary>
    /// <param name="track">The track of the value. For a resource, container or store it is the same as for <see cref="Level"/>.</param>
    /// <param name="x">The left side of the text.</param>
    /// <param name="y">The baseline of the text.</param>
    /// <param name="prefix">The text in front of the value.</param>
    /// <param name="suffix">The text after the value.</param>
    /// <param name="size">The size of the text.</param>
    /// <param name="color">The color of the text.</param>
    public Scene Value(Track track, double x, double y, string prefix = null, string suffix = null, double size = 16, string color = null) {
      if (track == null) throw new ArgumentNullException(nameof(track));
      return Add("value", x, y, (w, index) => {
        w.Write(",\"track\":" + index(track));
        Write(w, "prefix", prefix);
        Write(w, "suffix", suffix);
        Write(w, "size", size);
        Write(w, "color", color);
      }, track);
    }

    private Scene Add(string type, double x, double y, Action<TextWriter, Func<Track, int>> write, params Track[] tracks) {
      elements.Add(new Element {
        Type = type,
        Tracks = tracks,
        Write = (w, index) => {
          Write(w, "x", x);
          Write(w, "y", y);
          write(w, index);
        }
      });
      return this;
    }

    private static void Write(TextWriter w, string name, double value) {
      w.Write(",\"" + name + "\":" + HtmlPlayer.Number(value));
    }

    private static void Write(TextWriter w, string name, string value) {
      if (value == null) return;
      w.Write(",\"" + name + "\":");
      HtmlPlayer.WriteString(w, value);
    }

    private static void Write(TextWriter w, Shape shape) {
      w.Write(",\"shape\":");
      shape.Write(w);
    }

    /// <exception cref="ArgumentException">Thrown when the scene uses tracks of a different recorder.</exception>
    internal void Validate(IReadOnlyList<Track> tracks) {
      var unknown = elements.SelectMany(x => x.Tracks).FirstOrDefault(x => !tracks.Contains(x));
      if (unknown != null) throw new ArgumentException("The track " + unknown.Name + " of the scene does not belong to this recorder.", "scene");
    }

    internal void Write(TextWriter w, IReadOnlyList<Track> tracks) {
      var indices = new Dictionary<Track, int>();
      for (var i = 0; i < tracks.Count; i++) indices.Add(tracks[i], i);
      w.Write("{\"width\":" + HtmlPlayer.Number(Width) + ",\"height\":" + HtmlPlayer.Number(Height) + ",\"elements\":[");
      HtmlPlayer.WriteList(w, elements, x => {
        w.Write("{\"type\":\"" + x.Type + "\"");
        x.Write(w, track => indices[track]);
        w.Write("}");
      });
      w.Write("]}");
    }
  }
}
