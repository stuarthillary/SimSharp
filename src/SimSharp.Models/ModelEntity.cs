#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Collections.Generic;

namespace SimSharp.Models {
  /// <summary>
  /// An entity that moves through a <see cref="SimulationModel"/>, or a part of it between a <see cref="SplitNode"/> and its <see cref="JoinNode"/>.
  /// </summary>
  public sealed class ModelEntity {
    /// <summary>The number of the entity, starting at 1 for each source.</summary>
    public int Number { get; }
    /// <summary>The entity that this is a part of, or null.</summary>
    public ModelEntity Whole { get; }
    public string Name { get; }
    public double Priority { get; }
    /// <summary>The id of the node that has created this entity.</summary>
    public string SourceId { get; }
    /// <summary>Identifies the entity in its run.</summary>
    public string Id { get; }
    /// <summary>The id of the node where this entity is, or the last one after it has left the model.</summary>
    public string NodeId => Location.Id;

    internal ModelRun.Node Location { get; set; }
    /// <summary>The node at which a part ends, otherwise null.</summary>
    internal ModelRun.Node End { get; }
    /// <summary>Whether the entity did not get what it wanted at its current location.</summary>
    internal bool HasGivenUp { get; set; }
    /// <summary>How often the entity still has to arrive at each <see cref="RepeatNode"/>.</summary>
    internal Dictionary<string, int> Remaining { get; } = new Dictionary<string, int>();

    internal ModelEntity(SourceNode source, int number, ModelRun.Node location) {
      Number = number;
      Name = (source.EntityName ?? source.Name ?? source.Id) + " " + number;
      Priority = source.Priority;
      SourceId = source.Id;
      Id = SourceId + "/" + number;
      Location = location;
    }

    internal ModelEntity(ModelEntity whole, int part, ModelRun.Node location, ModelRun.Node end) {
      Number = whole.Number;
      Whole = whole;
      Name = whole.Name + "." + part;
      Priority = whole.Priority;
      SourceId = whole.SourceId;
      Id = whole.Id + "." + part;
      Location = location;
      End = end;
    }

    public override string ToString() => Name;
  }
}
