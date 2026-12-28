#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System.Text.Json.Serialization;

namespace SimSharp.Models {
  /// <summary>
  /// An element of the model that entities pass through.
  /// </summary>
  [JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
  [JsonDerivedType(typeof(SourceNode), "source")]
  [JsonDerivedType(typeof(MachineNode), "machine")]
  [JsonDerivedType(typeof(DelayNode), "delay")]
  [JsonDerivedType(typeof(SeizeNode), "seize")]
  [JsonDerivedType(typeof(ReleaseNode), "release")]
  [JsonDerivedType(typeof(BranchNode), "branch")]
  [JsonDerivedType(typeof(ExitNode), "exit")]
  public abstract class ModelNode {
    /// <summary>Must be different from the ids of all other nodes and resources.</summary>
    [JsonPropertyOrder(-2)]
    public string Id { get; set; }
    [JsonPropertyOrder(-1)]
    public string Name { get; set; }
  }

  /// <summary>
  /// Creates entities.
  /// </summary>
  public sealed class SourceNode : ModelNode {
    /// <summary>The time before each entity, including the first one.</summary>
    public ModelDuration Interarrival { get; set; }
    /// <summary>The number of entities to create, or null if there is no limit.</summary>
    public int? MaxCount { get; set; }
    /// <summary>The name of the entities, to which a number is added. Defaults to the name of the source.</summary>
    public string EntityName { get; set; }
    /// <summary>
    /// The priority of the entities at machines and resources (smaller value = higher priority). They only interrupt
    /// each other if a <see cref="SeizeNode"/> allows this.
    /// </summary>
    public double Priority { get; set; } = 1;
  }

  /// <summary>
  /// Processes entities. They wait in front of it if it is busy or broken.
  /// </summary>
  public sealed class MachineNode : ModelNode {
    /// <summary>The number of entities that can be processed at the same time.</summary>
    public int Capacity { get; set; } = 1;
    public ModelDuration Processing { get; set; }
    /// <summary>
    /// How long entities wait until they give up and leave the model, or null if there is no limit. This does not apply to entities
    /// that were interrupted by a breakdown.
    /// </summary>
    public ModelDuration Patience { get; set; }
    /// <summary>Null if the machine does not break down.</summary>
    public Breakdown Breakdown { get; set; }
  }

  /// <summary>
  /// How a machine breaks down.
  /// </summary>
  /// <remarks>
  /// If a machine has a capacity of more than 1, it consists of units that break down and are repaired independently of
  /// each other. An entity is only interrupted if there is no idle unit, i.e., those break down first.
  /// </remarks>
  public sealed class Breakdown {
    /// <summary>The time from the end of a repair until the next breakdown. It also passes while the machine is idle.</summary>
    public ModelDuration TimeToFailure { get; set; }
    /// <summary>The duration of a repair, without the time until the required resource is available.</summary>
    public ModelDuration RepairTime { get; set; }
    /// <summary>The id of the resource that is occupied by a repair, or null if none is required.</summary>
    public string RepairedBy { get; set; }
    /// <summary>
    /// Whether a repair takes the resource from an entity if it is not available. Repairs are always more important
    /// than entities that wait, and never interrupt each other.
    /// </summary>
    public bool InterruptsOthers { get; set; }
    public InterruptedWork WhenInterrupted { get; set; }
  }

  /// <summary>
  /// What happens to an entity that was interrupted, as soon as it has the machine or resource again.
  /// </summary>
  public enum InterruptedWork {
    /// <summary>Processing continues for the remaining time.</summary>
    Resume,
    /// <summary>Processing starts again, with the same duration.</summary>
    Restart
  }

  /// <summary>
  /// Takes some time for each entity, without a limit on their number, e.g., a transport.
  /// </summary>
  public sealed class DelayNode : ModelNode {
    public ModelDuration Duration { get; set; }
  }

  /// <summary>
  /// Entities wait until they obtain a resource, and keep it until they reach a <see cref="ReleaseNode"/> or leave the model.
  /// </summary>
  public sealed class SeizeNode : ModelNode {
    /// <summary>The id of the resource, of which an entity obtains one unit.</summary>
    public string Resource { get; set; }
    /// <summary>
    /// Whether the resource is taken from a less important entity if it is not available, see <see cref="SourceNode.Priority"/>.
    /// </summary>
    public bool InterruptsOthers { get; set; }
    /// <summary>What happens to an entity from here that loses the resource while it is processed or delayed.</summary>
    public InterruptedWork WhenInterrupted { get; set; }
    /// <summary>How long entities wait until they give up and leave the model, or null if there is no limit.</summary>
    public ModelDuration Patience { get; set; }
  }

  /// <summary>
  /// Entities return the resource that they obtained at a <see cref="SeizeNode"/>.
  /// </summary>
  public sealed class ReleaseNode : ModelNode {
    /// <summary>The id of the resource.</summary>
    public string Resource { get; set; }
  }

  /// <summary>
  /// Chooses one of several connections for each entity.
  /// </summary>
  public sealed class BranchNode : ModelNode {
    public BranchRouting Routing { get; set; }
  }

  public enum BranchRouting {
    /// <summary>Random, according to the weights of the connections.</summary>
    Weighted,
    /// <summary>The connections take turns.</summary>
    RoundRobin,
    /// <summary>
    /// The machine or delay with the fewest entities, including those that wait, or the first one of these.
    /// </summary>
    LeastBusy
  }

  /// <summary>
  /// Entities leave the model.
  /// </summary>
  public sealed class ExitNode : ModelNode { }
}
