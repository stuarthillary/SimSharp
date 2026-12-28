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
  [JsonDerivedType(typeof(PutNode), "put")]
  [JsonDerivedType(typeof(TakeNode), "take")]
  [JsonDerivedType(typeof(BranchNode), "branch")]
  [JsonDerivedType(typeof(RepeatNode), "repeat")]
  [JsonDerivedType(typeof(SplitNode), "split")]
  [JsonDerivedType(typeof(JoinNode), "join")]
  [JsonDerivedType(typeof(ExitNode), "exit")]
  public abstract class ModelNode {
    /// <summary>Must be different from the ids of all other nodes, resources and storages.</summary>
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
    /// <summary>The number of entities, or batches of them, that can be processed at the same time.</summary>
    public int Capacity { get; set; } = 1;
    /// <summary>The time for an entity, or for a whole batch.</summary>
    public ModelDuration Processing { get; set; }
    /// <summary>
    /// The number of entities that are processed together, or null if each one is processed on its own. They wait until the batch is complete
    /// and then for the machine. A batch is as important as its most important entity.
    /// </summary>
    public int? BatchSize { get; set; }
    /// <summary>
    /// The time after which a batch does not wait for further entities, since its first one has arrived. If this is null, it waits until it is complete.
    /// </summary>
    public double? MaxBatchWait { get; set; }
    /// <summary>
    /// How long entities wait until they give up, or null if there is no limit. This does not apply to entities
    /// that were interrupted by a breakdown, and is not possible for batches.
    /// </summary>
    /// <remarks>
    /// Entities that give up follow the connection with <see cref="ConnectionRole.GaveUp"/>, or leave the model if there is none.
    /// </remarks>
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
    /// <summary>How long entities wait until they give up, or null if there is no limit.</summary>
    /// <inheritdoc cref="MachineNode.Patience" path="/remarks"/>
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
  /// Entities add items to a storage and continue. The items have no properties, only their number matters.
  /// </summary>
  public sealed class PutNode : ModelNode {
    /// <summary>The id of the storage.</summary>
    public string Storage { get; set; }
    /// <summary>The number of items that each entity adds.</summary>
    public int Count { get; set; } = 1;
    public FullStorage WhenFull { get; set; }
  }

  /// <summary>
  /// What entities do if there is not enough space for their items.
  /// </summary>
  public enum FullStorage {
    /// <summary>They wait. Each item is added as soon as there is space for it.</summary>
    Wait,
    /// <summary>
    /// They add none of their items and follow the connection with <see cref="ConnectionRole.GaveUp"/>, or leave the model if there is none.
    /// </summary>
    GiveUp
  }

  /// <summary>
  /// Entities take items out of a storage and continue when they have all of them. More important entities are served first.
  /// </summary>
  public sealed class TakeNode : ModelNode {
    /// <summary>The id of the storage.</summary>
    public string Storage { get; set; }
    /// <summary>The number of items that each entity takes.</summary>
    public int Count { get; set; } = 1;
    /// <summary>
    /// How long entities wait until they give up, or null if there is no limit. They return the items that they already have.
    /// </summary>
    /// <inheritdoc cref="MachineNode.Patience" path="/remarks"/>
    public ModelDuration Patience { get; set; }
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
  /// Sends entities back until they have been here for a certain number of times.
  /// </summary>
  /// <remarks>
  /// It has a connection with <see cref="ConnectionRole.Again"/>, and another one that entities follow in the end. If they come here
  /// again afterwards, the count starts from the beginning.
  /// </remarks>
  public sealed class RepeatNode : ModelNode {
    /// <summary>How often an entity has to arrive here until it continues. If this is 1, it is never sent back.</summary>
    public int Times { get; set; } = 2;
    /// <summary>If this is given, the number is random for each entity, from <see cref="Times"/> to this one. All are equally likely.</summary>
    public int? MaxTimes { get; set; }
  }

  /// <summary>
  /// Splits entities into parts, one for each connection, which move on at the same time. The entity itself waits until
  /// all of them have reached the <see cref="JoinNode"/>, and continues from there.
  /// </summary>
  /// <remarks>
  /// All ways from here must end at the same <see cref="JoinNode"/>. The entity keeps the resources that it holds, but its parts cannot release them.
  /// If a part has to wait for too long and there is no other way for it, only this part ends.
  /// </remarks>
  public sealed class SplitNode : ModelNode { }

  /// <summary>
  /// The parts of an entity end here, see <see cref="SplitNode"/>. They release the resources that they still hold.
  /// </summary>
  public sealed class JoinNode : ModelNode { }

  /// <summary>
  /// Entities leave the model.
  /// </summary>
  public sealed class ExitNode : ModelNode { }
}
