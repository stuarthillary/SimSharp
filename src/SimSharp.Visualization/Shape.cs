#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.IO;

namespace SimSharp.Visualization {
  /// <summary>
  /// Describes how something looks in a <see cref="Scene"/>. A shape is centered at its position.
  /// </summary>
  /// <remarks>
  /// A color is any CSS color, e.g., "steelblue" or "#4682b4". If it is not given, every entity has its own color.
  /// The label is displayed inside of a rectangle and below any other shape.
  /// </remarks>
  public sealed class Shape {
    private readonly string kind;
    private readonly double width, height;
    private readonly string content;
    private readonly string color;
    private readonly bool showLabel;

    private Shape(string kind, double width, double height, string content, string color, bool showLabel) {
      if (!(width > 0) || !(height > 0)) throw new ArgumentException("The size of a shape must be > 0.");
      this.kind = kind;
      this.width = width;
      this.height = height;
      this.content = content;
      this.color = color;
      this.showLabel = showLabel;
    }

    public static Shape Rectangle(double width, double height, string color = null, bool showLabel = true) {
      return new Shape("rect", width, height, null, color, showLabel);
    }

    public static Shape Circle(double radius, string color = null, bool showLabel = true) {
      return new Shape("circle", 2 * radius, 2 * radius, null, color, showLabel);
    }

    /// <summary>
    /// Displays a short text, e.g., an emoji.
    /// </summary>
    public static Shape Symbol(string text, double size = 24, string color = null, bool showLabel = true) {
      if (string.IsNullOrEmpty(text)) throw new ArgumentException("A text is required.", nameof(text));
      return new Shape("symbol", size, size, text, color, showLabel);
    }

    /// <summary>
    /// Displays an SVG path.
    /// </summary>
    /// <param name="data">The path, its coordinates are relative to the position of the shape.</param>
    /// <param name="height">The height, it is only used for the position of the label.</param>
    /// <param name="color">The color, or null if every entity should have its own.</param>
    /// <param name="showLabel">Whether to display the label.</param>
    public static Shape Path(string data, double height = 24, string color = null, bool showLabel = true) {
      if (string.IsNullOrEmpty(data)) throw new ArgumentException("A path is required.", nameof(data));
      return new Shape("path", height, height, data, color, showLabel);
    }

    internal void Write(TextWriter w) {
      w.Write("{\"kind\":\"" + kind + "\",\"width\":" + HtmlPlayer.Number(width) + ",\"height\":" + HtmlPlayer.Number(height));
      if (content != null) {
        w.Write(",\"content\":");
        HtmlPlayer.WriteString(w, content);
      }
      if (color != null) {
        w.Write(",\"color\":");
        HtmlPlayer.WriteString(w, color);
      }
      w.Write(showLabel ? ",\"label\":true}" : "}");
    }
  }
}
