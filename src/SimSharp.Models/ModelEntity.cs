#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

namespace SimSharp.Models {
  /// <summary>
  /// An entity that moves through a <see cref="SimulationModel"/>.
  /// </summary>
  public sealed class ModelEntity {
    /// <summary>The number of the entity, starting at 1 for each source.</summary>
    public int Number { get; }
    public string Name { get; }
    public double Priority { get; }
    /// <summary>The id of the node that has created this entity.</summary>
    public string SourceId { get; }
    /// <summary>Identifies the entity in its run.</summary>
    public string Id => SourceId + "/" + Number;
    /// <summary>The id of the node where this entity is, or the last one after it has left the model.</summary>
    public string NodeId => Location.Id;

    internal ModelRun.Node Location { get; set; }

    internal ModelEntity(SourceNode source, int number, ModelRun.Node location) {
      Number = number;
      Name = (source.EntityName ?? source.Name ?? source.Id) + " " + number;
      Priority = source.Priority;
      SourceId = source.Id;
      Location = location;
    }

    public override string ToString() => Name;
  }
}
