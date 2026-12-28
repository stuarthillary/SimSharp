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

    private sealed class Validation {
      private readonly SimulationModel model;
      private readonly List<ModelProblem> problems = new List<ModelProblem>();

      public Validation(SimulationModel model) {
        this.model = model;
      }

      private void Add(string elementId, string message) => problems.Add(new ModelProblem(elementId, message));

      public IReadOnlyList<ModelProblem> Run() {
        if (model.Version != SimulationModel.CurrentVersion) Add(null, "The version " + model.Version + " is not supported.");
        if (!Enum.IsDefined(model.TimeUnit)) Add(null, "The time unit is unknown.");
        if (model.Resources == null || model.Resources.Contains(null)) Add(null, "The list of resources is invalid.");
        if (model.Nodes == null || model.Nodes.Contains(null)) Add(null, "The list of nodes is invalid.");
        if (model.Connections == null || model.Connections.Contains(null)) Add(null, "The list of connections is invalid.");
        if (problems.Count > 0) return problems; // nothing else can be checked

        CheckRun();
        CheckIds();
        foreach (var x in model.Resources) CheckCapacity(x.Id, x.Capacity);
        foreach (var x in model.Nodes) CheckNode(x);
        if (!model.Nodes.OfType<SourceNode>().Any()) Add(null, "At least one source is required.");
        CheckConnections();
        // the ways can only be followed if the connections are correct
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
        var ids = model.Resources.Select(x => x.Id).Concat(model.Nodes.Select(x => x.Id)).ToList();
        if (ids.Any(string.IsNullOrWhiteSpace)) Add(null, "Every node and resource must have an id.");
        foreach (var x in ids.Where(x => !string.IsNullOrWhiteSpace(x)).GroupBy(x => x).Where(x => x.Count() > 1))
          Add(x.Key, "The id is used several times.");
      }

      private void CheckCapacity(string id, int capacity) {
        if (capacity <= 0) Add(id, "The capacity must be greater than 0.");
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
          if (x.Weight != null) {
            if (from != null && !(from is BranchNode { Routing: BranchRouting.Weighted })) Add(from.Id, "Only the connections of a weighted branch can have a weight.");
            else if (!double.IsFinite(x.Weight.Value) || x.Weight < 0) Add(from?.Id, "The weight of a connection must not be negative.");
          }
        }

        foreach (var node in nodes.Values) {
          var next = model.Connections.Where(x => x.From == node.Id).ToList();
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
            default:
              if (next.Count != 1) Add(node.Id, "Exactly one connection to another node is required, use a branch for several ones.");
              break;
          }
        }
      }

      private void CheckWays() {
        var ways = model.Connections.Where(x => x.Weight != 0).ToList();
        var next = ways.ToLookup(x => x.From, x => x.To);
        var previous = ways.ToLookup(x => x.To, x => x.From);

        var canLeave = Reach(model.Nodes.OfType<ExitNode>().Select(x => x.Id), previous);
        foreach (var x in model.Nodes.Where(x => !canLeave.Contains(x.Id))) Add(x.Id, "There is no way to an exit.");

        // Entities would circulate without the clock ever advancing
        var instant = model.Nodes.Where(x => x is BranchNode || x is SeizeNode || x is ReleaseNode || x is DelayNode { Duration.IsZero: true } || x is MachineNode { Processing.IsZero: true })
          .Select(x => x.Id).ToHashSet();
        var instantNext = ways.Where(x => instant.Contains(x.From) && instant.Contains(x.To)).ToLookup(x => x.From, x => x.To);
        foreach (var id in instant)
          if (Reach(instantNext[id], instantNext).Contains(id)) Add(id, "Entities can return to this node without any time passing.");
      }

      // Follows the entities, separately for each resource. This includes ways with a weight of 0, because the weights
      // can be changed while entities are on their way
      private void CheckHeldResources() {
        var next = model.Connections.ToLookup(x => x.From, x => x.To);
        var nodes = model.Nodes.ToDictionary(x => x.Id);
        foreach (var resource in model.Resources) {
          var visited = new HashSet<(string Id, bool IsHeld)>();
          var open = new Stack<(string Id, bool IsHeld)>(model.Nodes.OfType<SourceNode>().Select(x => (x.Id, false)));
          while (open.Count > 0) {
            var (id, isHeld) = open.Pop();
            if (!visited.Add((id, isHeld))) continue;
            if (nodes[id] is SeizeNode seize && seize.Resource == resource.Id) {
              if (isHeld) Add(id, "Entities can arrive that already hold " + (resource.Name ?? resource.Id) + ", it has to be released before.");
              isHeld = true;
            } else if (nodes[id] is ReleaseNode release && release.Resource == resource.Id) {
              if (!isHeld) Add(id, "Entities can arrive that do not hold " + (resource.Name ?? resource.Id) + ".");
              isHeld = false;
            }
            foreach (var x in next[id]) open.Push((x, isHeld));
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
