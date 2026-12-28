#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace SimSharp.Models {
  /// <summary>
  /// Describes a simulation by data, so that it can be edited and saved. It cannot be simulated
  /// itself, see <see cref="ModelRun.Create"/>.
  /// </summary>
  /// <remarks>
  /// The model is a graph: entities enter at a <see cref="SourceNode"/> and follow the connections until they reach an <see cref="ExitNode"/>.
  /// All durations are numbers in the <see cref="TimeUnit"/> of the model.
  /// </remarks>
  public sealed class SimulationModel {
    /// <summary>The version of the format that is written, and the only one that can be read.</summary>
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public string Name { get; set; }
    public string Description { get; set; }
    public ModelTimeUnit TimeUnit { get; set; } = ModelTimeUnit.Minutes;
    public RunSettings Run { get; set; } = new RunSettings();
    public List<ModelResource> Resources { get; set; } = new List<ModelResource>();
    public List<ModelNode> Nodes { get; set; } = new List<ModelNode>();
    public List<Connection> Connections { get; set; } = new List<Connection>();
    /// <summary>
    /// The positions of nodes and resources by their id. They do not affect the simulation, and may be missing.
    /// </summary>
    public Dictionary<string, Position> Layout { get; set; } = new Dictionary<string, Position>();

    /// <summary>
    /// Reads a model from JSON. It may be incomplete, see <see cref="ModelValidator"/>.
    /// </summary>
    /// <exception cref="JsonException">Thrown when the text is not a model of a supported version.</exception>
    public static SimulationModel FromJson(string json) => ModelSerializer.Read(json);
    public string ToJson() => ModelSerializer.Write(this);

    /// <inheritdoc cref="FromJson"/>
    public static SimulationModel Load(string path) => FromJson(File.ReadAllText(path));
    public void Save(string path) => File.WriteAllText(path, ToJson());
  }

  public enum ModelTimeUnit { Seconds, Minutes, Hours, Days }

  public sealed class RunSettings {
    /// <summary>Runs with the same seed have the same results.</summary>
    public int Seed { get; set; } = 1;
    /// <summary>The time that is included in the results. It starts after the warm-up.</summary>
    public double Duration { get; set; } = 1000;
    /// <summary>The time at the beginning that is not included in the results.</summary>
    public double WarmUp { get; set; }
  }

  /// <summary>
  /// Something of which there is a limited number, e.g., technicians. It is shared by all nodes that refer to it.
  /// </summary>
  public sealed class ModelResource {
    /// <summary>Must be different from the ids of all other resources and nodes.</summary>
    public string Id { get; set; }
    public string Name { get; set; }
    public int Capacity { get; set; } = 1;
  }

  /// <summary>
  /// The way from one node to another.
  /// </summary>
  public sealed class Connection {
    public string From { get; set; }
    public string To { get; set; }
    /// <summary>
    /// How often this way is chosen in relation to the others, defaults to 1. Only for connections
    /// from a <see cref="BranchNode"/> with <see cref="BranchRouting.Weighted"/>.
    /// </summary>
    public double? Weight { get; set; }
  }

  /// <summary>
  /// The center of an element, y increases to the bottom.
  /// </summary>
  public sealed class Position {
    public double X { get; set; }
    public double Y { get; set; }
  }
}
