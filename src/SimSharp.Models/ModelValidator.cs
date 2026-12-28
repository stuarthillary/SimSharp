#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp.Models {
  /// <summary>
  /// A reason why a model cannot be simulated.
  /// </summary>
  public sealed class ModelProblem {
    /// <summary>The id of the node or resource, or null if the problem does not belong to a certain one.</summary>
    public string ElementId { get; }
    public string Message { get; }

    internal ModelProblem(string elementId, string message) {
      ElementId = elementId;
      Message = message;
    }

    public override string ToString() => ElementId == null ? Message : ElementId + ": " + Message;
  }

  public sealed class ModelValidationException : Exception {
    public IReadOnlyList<ModelProblem> Problems { get; }

    internal ModelValidationException(IReadOnlyList<ModelProblem> problems)
      : base("The model cannot be simulated:" + string.Concat(problems.Select(x => System.Environment.NewLine + x))) {
      Problems = problems;
    }
  }

  /// <summary>
  /// Checks whether a model can be simulated.
  /// </summary>
  public static class ModelValidator {
    /// <returns>All problems that were found, or an empty list if the model can be simulated.</returns>
    public static IReadOnlyList<ModelProblem> Validate(SimulationModel model) {
      if (model == null) throw new ArgumentNullException(nameof(model));
      return new Validation(model).Run();
    }

    /// <summary>
    /// Returns the join of each split, unless entities never get there. The model must be valid.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> FindJoins(SimulationModel model) {
      var validation = new Validation(model);
      validation.CheckSplits();
      return validation.Joins;
    }

    /// <summary>
    /// A split whose join has not been reached yet, on the way of an entity. It may be inside of an outer one. The entity that was split up may hold
    /// a certain resource.
    /// </summary>
    private sealed record OpenSplit(string Id, bool IsHeld, OpenSplit Outer) {
      public bool Contains(Func<OpenSplit, bool> condition) => condition(this) || Outer != null && Outer.Contains(condition);
    }

    private sealed class Validation {
      // For numbers that determine how many items or events are created at once
      private const int MaxCount = 100000;

      private readonly SimulationModel model;
      private readonly List<ModelProblem> problems = new List<ModelProblem>();

      public Dictionary<string, string> Joins { get; } = new Dictionary<string, string>();

      public Validation(SimulationModel model) {
        this.model = model;
      }

      private void Add(string elementId, string message) => problems.Add(new ModelProblem(elementId, message));

      public IReadOnlyList<ModelProblem> Run() {
        if (model.Version != SimulationModel.CurrentVersion) Add(null, "The version " + model.Version + " is not supported.");
        if (!Enum.IsDefined(model.TimeUnit)) Add(null, "The time unit is unknown.");
        if (model.Resources == null || model.Resources.Contains(null)) Add(null, "The list of resources is invalid.");
        if (model.Storages == null || model.Storages.Contains(null)) Add(null, "The list of storages is invalid.");
        if (model.Nodes == null || model.Nodes.Contains(null)) Add(null, "The list of nodes is invalid.");
        if (model.Connections == null || model.Connections.Contains(null)) Add(null, "The list of connections is invalid.");
        if (problems.Count > 0) return problems; // nothing else can be checked

        CheckRun();
        CheckIds();
        foreach (var x in model.Resources) CheckCapacity(x.Id, x.Capacity);
        foreach (var x in model.Storages) {
          if (x.Capacity.HasValue) CheckCapacity(x.Id, x.Capacity.Value);
          CheckCount(x.Id, "The number of items at the beginning", x.Initial, 0);
          if (x.Initial > x.Capacity) Add(x.Id, "There are more items at the beginning than there is space.");
        }
        foreach (var x in model.Nodes) CheckNode(x);
        if (!model.Nodes.OfType<SourceNode>().Any()) Add(null, "At least one source is required.");
        CheckConnections();
        // the ways can only be followed if the connections are correct
        if (problems.Count == 0) CheckSplits();
        if (problems.Count == 0) CheckWays();
        if (problems.Count == 0) CheckHeldResources();
        return problems;
      }

      private void CheckRun() {
        if (model.Run == null) {
          Add(null, "The settings of the run are missing.");
          return;
        }
        var problem = ModelDuration.GetProblem("duration of the run", model.Run.Duration, model.TimeUnit, false);
        if (problem != null) Add(null, problem);
        // a tiny value would be rounded to 0
        problem = ModelDuration.GetProblem("warm-up", model.Run.WarmUp, model.TimeUnit, model.Run.WarmUp == 0);
        if (problem != null) Add(null, problem);
      }

      private void CheckIds() {
        var ids = model.Resources.Select(x => x.Id).Concat(model.Storages.Select(x => x.Id)).Concat(model.Nodes.Select(x => x.Id)).ToList();
        if (ids.Any(string.IsNullOrWhiteSpace)) Add(null, "Every node, resource and storage must have an id.");
        foreach (var x in ids.Where(x => !string.IsNullOrWhiteSpace(x)).GroupBy(x => x).Where(x => x.Count() > 1))
          Add(x.Key, "The id is used several times.");
      }

      private void CheckCapacity(string id, int capacity) {
        if (capacity <= 0) Add(id, "The capacity must be greater than 0.");
      }

      private void CheckCount(string id, string name, int count, int min = 1) {
        if (count < min) Add(id, name + " must not be less than " + min + ".");
        else if (count > MaxCount) Add(id, name + " must not be greater than " + MaxCount + ".");
      }

      private void CheckStorage(string id, string storage) {
        if (storage == null) Add(id, "A storage must be chosen.");
        else if (!model.Storages.Any(x => x.Id == storage)) Add(id, "The storage " + storage + " does not exist.");
      }

      private void CheckResource(string id, string resource) {
        if (resource == null) Add(id, "A resource must be chosen.");
        else if (!model.Resources.Any(x => x.Id == resource)) Add(id, "The resource " + resource + " does not exist.");
      }

      private void CheckDuration(string id, string name, ModelDuration duration, bool allowZero = true) {
        if (duration == null) {
          Add(id, name + " is missing.");
          return;
        }
        var count = problems.Count;
        foreach (var x in duration.GetProblems(model.TimeUnit)) Add(id, name + ": " + x);
        if (problems.Count == count && !allowZero && duration.IsZero) Add(id, name + " must be greater than 0.");
      }

      private void CheckNode(ModelNode node) {
        switch (node) {
          case SourceNode x:
            CheckDuration(x.Id, "The interarrival time", x.Interarrival, allowZero: false);
            if (x.MaxCount <= 0) Add(x.Id, "The number of entities must be greater than 0.");
            // breakdowns are infinitely important
            if (!double.IsFinite(x.Priority)) Add(x.Id, "The priority must be a number.");
            break;
          case MachineNode x:
            CheckCapacity(x.Id, x.Capacity);
            CheckDuration(x.Id, "The processing time", x.Processing);
            if (x.BatchSize.HasValue) {
              CheckCount(x.Id, "The size of a batch", x.BatchSize.Value);
              if (x.Patience != null) Add(x.Id, "Entities cannot give up if they are processed in batches.");
              var problem = x.MaxBatchWait.HasValue ? ModelDuration.GetProblem("time to wait for a batch", x.MaxBatchWait.Value, model.TimeUnit, false) : null;
              if (problem != null) Add(x.Id, problem);
            }
            if (x.Patience != null) CheckDuration(x.Id, "The patience", x.Patience, allowZero: false);
            if (x.Breakdown == null) break;
            CheckDuration(x.Id, "The time to failure", x.Breakdown.TimeToFailure, allowZero: false);
            CheckDuration(x.Id, "The repair time", x.Breakdown.RepairTime);
            if (x.Breakdown.RepairedBy != null) CheckResource(x.Id, x.Breakdown.RepairedBy);
            if (!Enum.IsDefined(x.Breakdown.WhenInterrupted)) Add(x.Id, "It is unknown what happens to interrupted entities.");
            break;
          case DelayNode x:
            CheckDuration(x.Id, "The duration", x.Duration);
            break;
          case SeizeNode x:
            CheckResource(x.Id, x.Resource);
            if (x.Patience != null) CheckDuration(x.Id, "The patience", x.Patience, allowZero: false);
            if (!Enum.IsDefined(x.WhenInterrupted)) Add(x.Id, "It is unknown what happens to interrupted entities.");
            break;
          case ReleaseNode x:
            CheckResource(x.Id, x.Resource);
            break;
          case PutNode x:
            CheckStorage(x.Id, x.Storage);
            CheckCount(x.Id, "The number of items", x.Count);
            if (!Enum.IsDefined(x.WhenFull)) Add(x.Id, "It is unknown what happens if the storage is full.");
            break;
          case TakeNode x:
            CheckStorage(x.Id, x.Storage);
            CheckCount(x.Id, "The number of items", x.Count);
            if (x.Patience != null) CheckDuration(x.Id, "The patience", x.Patience, allowZero: false);
            break;
          case RepeatNode x:
            CheckCount(x.Id, "The number of times", x.Times);
            if (x.MaxTimes.HasValue) {
              CheckCount(x.Id, "The maximum number of times", x.MaxTimes.Value);
              if (x.MaxTimes < x.Times) Add(x.Id, "The maximum number of times must not be less than the minimum.");
            }
            break;
          case BranchNode x:
            if (!Enum.IsDefined(x.Routing)) Add(x.Id, "The routing is unknown.");
            break;
        }
      }

      private void CheckConnections() {
        var nodes = model.Nodes.Where(x => x.Id != null).GroupBy(x => x.Id).ToDictionary(x => x.Key, x => x.First());
        ModelNode Find(string id) => id != null && nodes.TryGetValue(id, out var node) ? node : null;

        foreach (var x in model.Connections) {
          ModelNode from = Find(x.From), to = Find(x.To);
          if (from == null) Add(null, $"The connection from {x.From ?? "?"} to {x.To ?? "?"} starts at a node that does not exist.");
          if (to == null) Add(from?.Id, $"The connection from {x.From ?? "?"} to {x.To ?? "?"} ends at a node that does not exist.");
          if (to is SourceNode) Add(to.Id, "A source must not be the end of a connection.");
          if (x.Role != null && from != null) {
            if (!Enum.IsDefined(x.Role.Value) || !CanHaveRole(from, x.Role.Value)) Add(from.Id, "The connection to " + x.To + " has a role that is not possible here.");
          }
          if (x.Weight != null) {
            if (from != null && !(from is BranchNode { Routing: BranchRouting.Weighted })) Add(from.Id, "Only the connections of a weighted branch can have a weight.");
            else if (!double.IsFinite(x.Weight.Value) || x.Weight < 0) Add(from?.Id, "The weight of a connection must not be negative.");
          }
        }

        foreach (var node in nodes.Values) {
          var all = model.Connections.Where(x => x.From == node.Id).ToList();
          var next = all.Where(x => x.Role == null).ToList();
          if (all.Count(x => x.Role == ConnectionRole.GaveUp) > 1) Add(node.Id, "There can only be one connection for those that give up.");
          switch (node) {
            case ExitNode _:
              if (next.Count > 0) Add(node.Id, "An exit must not have a connection to another node.");
              break;
            case BranchNode branch:
              if (next.Count == 0) Add(node.Id, "At least one connection to another node is required.");
              else if (next.All(x => x.Weight == 0)) Add(node.Id, "At least one connection must have a weight that is greater than 0.");
              foreach (var x in next.GroupBy(x => x.To).Where(x => x.Count() > 1)) Add(node.Id, "There are several connections to " + x.Key + ".");
              if (branch.Routing == BranchRouting.LeastBusy && next.Select(x => Find(x.To)).Any(x => x != null && !(x is MachineNode || x is DelayNode)))
                Add(node.Id, "To choose the least busy node, all connections must end at a machine or a delay.");
              break;
            case RepeatNode _:
              if (all.Count(x => x.Role == ConnectionRole.Again) != 1) Add(node.Id, "Exactly one connection is required that leads back.");
              if (next.Count != 1) Add(node.Id, "Exactly one connection is required for those that do not go back anymore.");
              break;
            case SplitNode _:
              if (next.Count < 2) Add(node.Id, "At least two connections to other nodes are required, one for each part.");
              foreach (var x in next.GroupBy(x => x.To).Where(x => x.Count() > 1)) Add(node.Id, "There are several connections to " + x.Key + ".");
              break;
            default:
              if (next.Count != 1) Add(node.Id, "Exactly one connection to another node is required, use a branch for several ones.");
              break;
          }
        }
      }

      private static bool CanHaveRole(ModelNode from, ConnectionRole role) => role == ConnectionRole.Again ? from is RepeatNode
        : from is MachineNode || from is SeizeNode || from is PutNode || from is TakeNode;

      // Follows the entities and their parts. This includes ways with a weight of 0, because the weights can be changed
      // while entities are on their way
      public void CheckSplits() {
        var next = model.Connections.ToLookup(x => x.From, x => x.To);
        var nodes = model.Nodes.ToDictionary(x => x.Id);
        var visited = new HashSet<(string, OpenSplit)>();
        var open = new Stack<(string Id, OpenSplit Split)>(model.Nodes.OfType<SourceNode>().Select(x => (x.Id, (OpenSplit)null)));
        var found = new HashSet<(string, string)>(); // each problem is only reported once
        void AddOnce(string id, string message) { if (found.Add((id, message))) Add(id, message); }
        while (open.Count > 0) {
          var (id, split) = open.Pop();
          if (!visited.Add((id, split))) continue;
          if (nodes[id] is SplitNode) {
            if (split != null && split.Contains(x => x.Id == id)) {
              AddOnce(id, "Parts can return to this node, they have to reach a join before.");
              continue;
            }
            split = new OpenSplit(id, false, split);
          } else if (nodes[id] is JoinNode) {
            if (split == null) {
              AddOnce(id, "Entities can arrive that were not split up.");
              continue;
            }
            if (!Joins.TryAdd(split.Id, id) && Joins[split.Id] != id) AddOnce(split.Id, "All parts must end at the same join.");
            split = split.Outer;
          } else if (nodes[id] is ExitNode && split != null) {
            AddOnce(split.Id, "Parts can reach the exit " + id + ", they have to end at a join.");
          }
          foreach (var x in next[id]) open.Push((x, split));
        }
      }

      private void CheckWays() {
        var ways = model.Connections.Where(x => x.Weight != 0).ToList();
        var next = ways.ToLookup(x => x.From, x => x.To);
        var previous = ways.ToLookup(x => x.To, x => x.From);

        // Entities that move items may circulate forever, e.g., vehicles
        var canLeave = Reach(model.Nodes.Where(x => x is ExitNode || x is TakeNode || x is PutNode).Select(x => x.Id), previous);
        foreach (var x in model.Nodes.Where(x => !canLeave.Contains(x.Id))) Add(x.Id, "There is no way to an exit.");

        // Entities would circulate without the clock ever advancing. Those that are sent back do not have to be considered, because this ends
        // at some time, and those that lose their patience have waited before.
        var nodes = model.Nodes.ToDictionary(x => x.Id);
        var instant = model.Nodes.Where(x => x is BranchNode || x is SeizeNode || x is ReleaseNode || x is PutNode || x is TakeNode
            || x is RepeatNode || x is SplitNode || x is JoinNode || x is DelayNode { Duration.IsZero: true } || x is MachineNode { Processing.IsZero: true })
          .Select(x => x.Id).ToHashSet();
        var instantWays = ways.Where(x => instant.Contains(x.From) && instant.Contains(x.To) && !(nodes[x.From] is SplitNode)
          && (x.Role == null || x.Role == ConnectionRole.GaveUp && nodes[x.From] is PutNode)).Select(x => (x.From, x.To)).ToList();
        var instantNext = instantWays.ToLookup(x => x.From, x => x.To);
        // An entity only passes a split immediately if all parts do, which may depend on other splits
        var splits = Joins.ToList();
        while (splits.RemoveAll(split => {
          if (!next[split.Key].All(x => instant.Contains(x) && Reach(new[] { x }, instantNext).Contains(split.Value))) return false;
          instantWays.Add((split.Key, split.Value));
          return true;
        }) > 0) instantNext = instantWays.ToLookup(x => x.From, x => x.To);
        foreach (var id in instant)
          if (Reach(instantNext[id], instantNext).Contains(id)) Add(id, "Entities can return to this node without any time passing.");
      }

      // Follows the entities, separately for each resource. This includes ways with a weight of 0, because the weights
      // can be changed while entities are on their way
      private void CheckHeldResources() {
        var next = model.Connections.ToLookup(x => x.From);
        var nodes = model.Nodes.ToDictionary(x => x.Id);
        foreach (var resource in model.Resources) {
          var visited = new HashSet<(string, bool, OpenSplit)>();
          var open = new Stack<(string Id, bool IsHeld, OpenSplit Split)>(model.Nodes.OfType<SourceNode>().Select(x => (x.Id, false, (OpenSplit)null)));
          while (open.Count > 0) {
            var (id, isHeld, split) = open.Pop();
            if (!visited.Add((id, isHeld, split))) continue;
            var isHeldByWhole = split != null && split.Contains(x => x.IsHeld);
            var hasObtained = false;
            if (nodes[id] is SplitNode) {
              split = new OpenSplit(id, isHeld, split);
              isHeld = false;
            } else if (nodes[id] is JoinNode) {
              // parts release what they still hold
              isHeld = split.IsHeld;
              split = split.Outer;
            } else if (nodes[id] is SeizeNode seize && seize.Resource == resource.Id) {
              hasObtained = true;
              if (isHeld || isHeldByWhole) Add(id, "Entities can arrive that already hold " + (resource.Name ?? resource.Id) + ", it has to be released before.");
              isHeld = true;
            } else if (nodes[id] is ReleaseNode release && release.Resource == resource.Id) {
              if (!isHeld && isHeldByWhole) Add(id, (resource.Name ?? resource.Id) + " can only be released after the join, because it was obtained before the split.");
              else if (!isHeld) Add(id, "Entities can arrive that do not hold " + (resource.Name ?? resource.Id) + ".");
              isHeld = false;
            }
            // those that have given up did not obtain it
            foreach (var x in next[id]) open.Push((x.To, isHeld && !(hasObtained && x.Role == ConnectionRole.GaveUp), split));
          }
        }
      }

      private static HashSet<string> Reach(IEnumerable<string> start, ILookup<string, string> next) {
        var result = new HashSet<string>();
        var open = new Stack<string>(start);
        while (open.Count > 0) {
          var id = open.Pop();
          if (!result.Add(id)) continue;
          foreach (var x in next[id]) open.Push(x);
        }
        return result;
      }
    }
  }
}
