#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion


using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SimSharp.Processes;

namespace SimSharp.Models {
  /// <summary>
  /// The state of a node, resource or storage since a certain time.
  /// </summary>
  public sealed class LiveState {
    /// <summary>The id of the node, resource or storage.</summary>
    public string Id { get; internal set; }
    public double Time { get; internal set; }
    /// <summary>The number of entities or repairs that wait.</summary>
    public int Waiting { get; internal set; }
    /// <summary>
    /// The number of entities that are processed, delayed, or split up. For a resource, this is the number of units in use, and for a storage that of the items.
    /// </summary>
    public int Active { get; internal set; }
    /// <summary>The number of units of a machine that are broken.</summary>
    public int Broken { get; internal set; }
    /// <summary>The number of entities that had to wait for too long, or did not find enough space.</summary>
    public int GaveUp { get; internal set; }
    /// <summary>The number of entities that a source has created, or that have reached an exit.</summary>
    public int Total { get; internal set; }
    /// <summary>
    /// The first ones of those that wait. For a resource, these are entities and machines to repair.
    /// </summary>
    public IReadOnlyList<LiveItem> WaitingItems { get; internal set; } = Array.Empty<LiveItem>();
    /// <summary>
    /// The first ones of those that are active. For an exit, these are the entities that have just reached it.
    /// </summary>
    public IReadOnlyList<LiveItem> ActiveItems { get; internal set; } = Array.Empty<LiveItem>();
  }

  /// <summary>An entity, or a machine that is repaired.</summary>
  public sealed class LiveItem {
    /// <summary>The id of the entity, or null for a machine.</summary>
    public string Id { get; internal set; }
    public string Name { get; internal set; }
  }

  /// <summary>
  /// Advances a run step by step and tells what has changed, so that it can be displayed while it is simulated.
  /// </summary>
  /// <remarks>
  /// It is not thread-safe.
  /// </remarks>
  public sealed class LiveRun {
    /// <summary>The number of items that are listed in a state at most.</summary>
    public const int MaxItems = 10;
    // A slice may end early, because a fast display cannot show more anyway
    private const int MaxChanges = 2000;
    private static readonly TimeSpan MaxComputingTime = TimeSpan.FromMilliseconds(250);

    private readonly Dictionary<string, Action<LiveState>> readers = new Dictionary<string, Action<LiveState>>();
    // in the order of the model
    private readonly List<string> ids = new List<string>();
    private readonly HashSet<string> changed = new HashSet<string>();

    public ModelRun Run { get; }
    /// <summary>Whether an exception was thrown. The run cannot continue afterwards.</summary>
    public bool HasFailed { get; private set; }

    /// <summary>
    /// The state of all resources, storages and nodes at the beginning, except for nodes that entities pass immediately: release, branch, repeat, and join.
    /// </summary>
    public IReadOnlyList<LiveState> InitialStates { get; }

    /// <param name="model">The model to simulate.</param>
    /// <exception cref="ModelValidationException">Thrown when the model has problems.</exception>
    public LiveRun(SimulationModel model) {
      Run = ModelRun.Create(model);
      foreach (var x in model.Resources) ObserveResource(x.Id);
      foreach (var x in model.Storages) ObserveStorage(x.Id);
      foreach (var x in model.Nodes) {
        if (x is SourceNode) ObserveSource(x.Id);
        else if (x is MachineNode) ObserveMachine(x.Id);
        else if (x is DelayNode || x is SplitNode) ObserveDelay(x.Id);
        else if (x is SeizeNode || x is PutNode || x is TakeNode) ObserveSeize(x.Id);
        else if (x is ExitNode) ObserveExit(x.Id);
      }
      changed.UnionWith(ids);
      InitialStates = TakeChanges();
    }

    /// <summary>
    /// Simulates until the given time and returns all states that have changed, in the order of their time. The run
    /// may stop earlier if there is much to simulate, see <see cref="ModelRun.Now"/>.
    /// </summary>
    public IReadOnlyList<LiveState> AdvanceTo(double time) {
      return Simulate(time, int.MaxValue);
    }

    /// <summary>
    /// Simulates until something has changed, or until the end. Everything that changes at the same time is a single step.
    /// </summary>
    /// <remarks>
    /// There might be fewer steps or none, because the run also stops if this takes too long.
    /// </remarks>
    /// <param name="count">The number of steps.</param>
    public IReadOnlyList<LiveState> Step(int count = 1) {
      if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count), "The number of steps must be > 0.");
      return Simulate(double.PositiveInfinity, count);
    }

    /// <summary>
    /// Simulates as fast as possible for a short time, or until the end. This only returns the last state of everything that has
    /// changed, which is much faster than <see cref="AdvanceTo"/>. Repeat it until the run is finished.
    /// </summary>
    public IReadOnlyList<LiveState> FastForward() {
      return Simulate(double.PositiveInfinity, int.MaxValue, onlyLast: true);
    }

    /// <summary>
    /// Changes the settings of the run, see <see cref="ModelRun.ChangeSettings"/>. Returns the current state of all nodes and resources.
    /// </summary>
    /// <exception cref="ModelValidationException">Thrown when the settings cannot be used. The run can continue with the previous ones.</exception>
    public IReadOnlyList<LiveState> ChangeSettings(SimulationModel model) {
      if (HasFailed) throw new InvalidOperationException("The simulation has failed and cannot be continued.");
      Run.ChangeSettings(model);
      changed.UnionWith(ids);
      return TakeChanges();
    }

    private IReadOnlyList<LiveState> Simulate(double until, int maxSteps, bool onlyLast = false) {
      if (HasFailed) throw new InvalidOperationException("The simulation has failed and cannot be continued.");
      var result = new List<LiveState>();
      var steps = 0;
      var watch = Stopwatch.StartNew();
      try {
        while (!Run.IsFinished && Run.Now < until && steps < maxSteps && result.Count < MaxChanges && watch.Elapsed < MaxComputingTime) {
          var before = (Run.Environment.NowT, Run.Environment.ProcessedEvents);
          Run.AdvanceToNextEvents(until);
          if (!onlyLast) {
            var changes = TakeChanges();
            if (changes.Count > 0) steps++;
            result.AddRange(changes);
          }
          // the time may be too close to the current one to be represented
          if ((Run.Environment.NowT, Run.Environment.ProcessedEvents) == before) break;
        }
        if (onlyLast) result = TakeChanges();
      } catch {
        HasFailed = true;
        throw;
      }
      return result;
    }

    private List<LiveState> TakeChanges() {
      if (changed.Count == 0) return new List<LiveState>();
      var result = ids.Where(changed.Contains).Select(id => {
        var state = new LiveState { Id = id, Time = Run.Now };
        readers[id](state);
        return state;
      }).ToList();
      changed.Clear();
      return result;
    }

    private void Observe(string id, Action<LiveState> read) {
      ids.Add(id);
      readers.Add(id, read);
    }

    private void ObserveResource(string id) {
      var resource = Run.Resources[id];
      resource.Changed += (_, __) => changed.Add(id);
      Observe(id, state => {
        LiveItem[] GetItems(IEnumerable<Request> requests) => requests.Take(MaxItems)
          .Select(x => x.Owner.Subject is ModelEntity entity
            ? new LiveItem { Id = entity.Id, Name = entity.Name }
            : new LiveItem { Name = ((MachineStatus)x.Owner.Subject).Name }).ToArray();
        state.Active = resource.InUse;
        state.Waiting = resource.WaitingRequests.Count();
        state.ActiveItems = GetItems(resource.ActiveRequests);
        state.WaitingItems = GetItems(resource.WaitingRequests);
      });
    }

    private void ObserveStorage(string id) {
      var storage = Run.Storages[id];
      storage.Changed += (_, change) => { if (change.List == StateList.Items) changed.Add(id); };
      Observe(id, state => state.Active = storage.Count);
    }

    private void ObserveSource(string id) {
      var total = 0;
      Run.Created += entity => {
        if (entity.SourceId != id) return;
        total++;
        changed.Add(id);
      };
      Observe(id, state => state.Total = total);
    }

    private void ObserveMachine(string id) {
      var machine = Run.Machines[id];
      machine.Changed += () => changed.Add(id);
      var getGaveUp = CountGaveUp(id);
      Observe(id, state => {
        var waiting = machine.Waiting.ToList();
        var processed = machine.Processed.ToList();
        state.Waiting = waiting.Count;
        state.WaitingItems = GetItems(waiting);
        state.Active = processed.Count;
        state.ActiveItems = GetItems(processed);
        state.Broken = machine.Broken;
        state.GaveUp = getGaveUp();
      });
    }

    private void ObserveDelay(string id) {
      var entities = GetEntities(id);
      Observe(id, state => {
        state.Active = entities.Count;
        state.ActiveItems = GetItems(entities.Values);
      });
    }

    // Those that have obtained the resource, space or items continue immediately
    private void ObserveSeize(string id) {
      var entities = GetEntities(id);
      var getGaveUp = CountGaveUp(id);
      Observe(id, state => {
        state.Waiting = entities.Count;
        state.WaitingItems = GetItems(entities.Values);
        state.GaveUp = getGaveUp();
      });
    }

    private Func<int> CountGaveUp(string id) {
      var count = 0;
      Run.GaveUp += entity => {
        if (entity.NodeId != id) return;
        count++;
        changed.Add(id);
      };
      return () => count;
    }

    // Those that are at a node, in the order of their arrival
    private IReadOnlyDictionary<long, ModelEntity> GetEntities(string id) {
      var step = Run.GetStep(id);
      var entities = new SortedDictionary<long, ModelEntity>();
      var numbers = new Dictionary<ModelEntity, long>();
      var last = 0L;
      step.Entered += (entity, _) => {
        entities.Add(++last, entity);
        numbers.Add(entity, last);
        changed.Add(id);
      };
      void Remove(ModelEntity entity, FlowContext context) {
        entities.Remove(numbers[entity]);
        numbers.Remove(entity);
        changed.Add(id);
      }
      step.Exited += Remove;
      step.Left += Remove;
      return entities;
    }

    private void ObserveExit(string id) {
      var total = 0;
      var arrived = new List<ModelEntity>();
      Run.GetStep(id).Exited += (entity, _) => {
        total++;
        arrived.Add(entity);
        changed.Add(id);
      };
      Observe(id, state => {
        state.Total = total;
        state.ActiveItems = GetItems(arrived);
        arrived.Clear();
      });
    }

    private static LiveItem[] GetItems(IEnumerable<ModelEntity> entities) {
      return entities.Take(MaxItems).Select(x => new LiveItem { Id = x.Id, Name = x.Name }).ToArray();
    }
  }
}
