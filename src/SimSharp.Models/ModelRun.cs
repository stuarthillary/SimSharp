#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using SimSharp.Processes;

namespace SimSharp.Models {
  /// <summary>
  /// A single simulation of a <see cref="SimulationModel"/>. Several runs of the same model are independent of each other.
  /// </summary>
  /// <remarks>
  /// All times in the results are in the time unit of the model.
  /// </remarks>
  public sealed class ModelRun {
    /// <summary>A node together with the choice of the next one.</summary>
    internal sealed class Node {
      public string Id;
      public Flow<ModelEntity> Step;
      /// <summary>Returns null at an exit.</summary>
      public Func<ModelEntity, Node> GetNext;
      /// <summary>Where entities go that give up, or null if they leave.</summary>
      public Node AfterGivingUp;
      /// <summary>The end of the parts, only for a split.</summary>
      public Node Join;
      /// <summary>Where the parts start, only for a split.</summary>
      public Node[] Parts;
    }

    /// <summary>Creates entities until it is replaced by another clock.</summary>
    private sealed class Source {
      public SourceNode Settings;
      public Node First;
      public ChangeableDuration Interarrival;
      public int Number;
      /// <summary>The current one, or null if all entities have been created.</summary>
      public object Clock;
      public bool IsComplete => Number >= Settings.MaxCount;
    }

    private sealed class Machine {
      public MachineStatus Status;
      public ChangeableDuration Processing, Patience, TimeToFailure, RepairTime;
      /// <summary>The time until an entity obtains the machine.</summary>
      public SampleMonitor WaitingTime;
      /// <summary>The time for an entity, without waiting for the machine. The number of values is that of the entities.</summary>
      public SampleMonitor Work;
      /// <summary>Null if there are no batches.</summary>
      public SampleMonitor BatchSize;
      public Flow<ModelEntity> Process;
      /// <summary>The current settings of the batches, and those of the batch that was not complete when they were changed.</summary>
      public Batching Batching, PreviousBatching;
      public Flow<MachineStatus> Repair;
      /// <summary>Those that can break down, and retired ones until their repair is completed.</summary>
      public readonly List<Unit> Units = new List<Unit>();
    }

    private sealed class Batching {
      public Step<ModelEntity> Step;
      /// <summary>The number of entities that wait for further ones.</summary>
      public int Collected;
    }

    /// <summary>A node where entities wait for something.</summary>
    private sealed class Obtaining {
      public ChangeableDuration Patience;
      /// <summary>Only of those that did not give up.</summary>
      public SampleMonitor WaitingTime;
      public Step<ModelEntity> Process;
    }

    private sealed class Storage {
      public ChangeableStore Store;
      public TimeSeriesMonitor Level;
    }

    private sealed class Unit {
      public bool IsBroken;
      /// <summary>It does not break down anymore, but a repair is completed.</summary>
      public bool IsRetired;
    }

    // Breakdowns are more important than any entity
    private const double BreakdownPriority = double.NegativeInfinity;

    private readonly ModelTimeUnit unit;
    private readonly SimTime warmUpEnd;
    private readonly List<IMonitor> monitors = new List<IMonitor>();
    private readonly Flow<ModelEntity> flow, partFlow;
    private readonly Dictionary<string, PreemptiveResource> resources = new Dictionary<string, PreemptiveResource>();
    private readonly Dictionary<string, MachineStatus> machines = new Dictionary<string, MachineStatus>();
    private readonly Dictionary<string, Source> sources = new Dictionary<string, Source>();
    private readonly Dictionary<string, Obtaining> obtaining = new Dictionary<string, Obtaining>();
    private readonly Dictionary<string, Storage> storages = new Dictionary<string, Storage>();
    private readonly Dictionary<string, Machine> machineParts = new Dictionary<string, Machine>();
    private readonly Dictionary<string, ChangeableDuration> delays = new Dictionary<string, ChangeableDuration>();
    private readonly Dictionary<string, SampleMonitor> exits = new Dictionary<string, SampleMonitor>();
    private readonly Dictionary<string, long> gaveUp = new Dictionary<string, long>();
    private readonly Dictionary<string, Node> nodes = new Dictionary<string, Node>();
    private SimulationModel model; // a copy with the current settings
    private SimTime end;
    private bool isWarmingUp;

    public Simulation Environment { get; }
    /// <summary>The resources by their id.</summary>
    public IReadOnlyDictionary<string, PreemptiveResource> Resources => resources;
    /// <summary>The storages by their id.</summary>
    public IReadOnlyDictionary<string, Store<object>> Storages { get; }
    /// <summary>The machines by the id of their node.</summary>
    public IReadOnlyDictionary<string, MachineStatus> Machines => machines;

    /// <summary>The number of entities in the model.</summary>
    public TimeSeriesMonitor WIP { get; }
    /// <summary>The time from the creation of an entity until it has reached an exit.</summary>
    public SampleMonitor TimeInSystem { get; }

    /// <summary>The time that has been simulated so far.</summary>
    public double Now => ToDouble(Environment.NowT);
    /// <summary>The end of the warm-up.</summary>
    public double WarmUpEnd => ToDouble(warmUpEnd);
    /// <summary>The time at which the simulation ends. It includes the warm-up.</summary>
    public double End => ToDouble(end);
    public bool IsFinished => Environment.NowT >= end;

    /// <summary>Occurs when a source has created an entity, before that enters the first node.</summary>
    public event Action<ModelEntity> Created;
    /// <summary>
    /// Occurs when an entity did not get what it wanted at its current node, because it had to wait for too long or there was no space.
    /// </summary>
    public event Action<ModelEntity> GaveUp;

    private ModelRun(SimulationModel original, int seed) {
      model = Copy(original);
      unit = model.TimeUnit;
      Environment = new Simulation(seed, ModelDuration.GetLength(unit)) { ThrowOnUnhandledFailure = true };
      warmUpEnd = SimTime.Zero + Environment.ToDuration(ModelDuration.ToTimeSpan(model.Run.WarmUp, unit));
      end = GetEnd();
      WIP = Add(new TimeSeriesMonitor(Environment, 0, "Entities in the model"));
      TimeInSystem = Add(new SampleMonitor("Time in the model"));

      // Everything is created in the order of the model, so that runs with the same seed are identical
      foreach (var x in model.Resources) {
        var name = x.Name ?? x.Id;
        resources.Add(x.Id, new ChangeableResource(Environment, x.Capacity) {
          Utilization = Add(new TimeSeriesMonitor(Environment, 0, "Utilization of " + name)),
          QueueLength = Add(new TimeSeriesMonitor(Environment, 0, "Queue length of " + name)),
          WaitingTime = Add(new SampleMonitor("Waiting time for " + name))
        });
      }
      foreach (var x in model.Storages) {
        var name = x.Name ?? x.Id;
        var storage = new Storage {
          Store = new ChangeableStore(Environment, Enumerable.Repeat(Item, x.Initial), x.Capacity) { LeadTime = Add(new SampleMonitor("Time in " + name)) },
          Level = Add(new TimeSeriesMonitor(Environment, x.Initial, "Items in " + name))
        };
        storage.Store.Changed += (_, change) => { if (change.List == StateList.Items) storage.Level.UpdateTo(storage.Store.Count); };
        storages.Add(x.Id, storage);
      }
      Storages = storages.ToDictionary(x => x.Key, x => (Store<object>)x.Value.Store);
      partFlow = new Flow<ModelEntity>().RepeatWhile(MoveOn, x => x.Distribute(entity => entity.Location.Step));
      foreach (var x in model.Nodes.Where(x => !(x is SourceNode))) nodes.Add(x.Id, new Node { Id = x.Id, Step = CreateStep(x) });
      var joins = ModelValidator.FindJoins(model);
      foreach (var x in model.Nodes.Where(x => !(x is SourceNode))) {
        var node = nodes[x.Id];
        if (x is SplitNode) {
          if (joins.TryGetValue(x.Id, out var join)) node.Join = nodes[join]; // otherwise, entities never get there
          node.Parts = model.Connections.Where(c => c.From == x.Id).Select(c => nodes[c.To]).ToArray();
        }
        node.GetNext = CreateChoice(x);
        var alternative = model.Connections.SingleOrDefault(c => c.From == x.Id && c.Role == ConnectionRole.GaveUp);
        if (alternative != null) node.AfterGivingUp = nodes[alternative.To];
      }

      foreach (var x in model.Nodes.OfType<MachineNode>()) UpdateBreakdowns(x);
      flow = new Flow<ModelEntity> { WIP = WIP }
        .RepeatWhile(MoveOn, x => x.Distribute(entity => entity.Location.Step))
        .Do((entity, context) => {
          var time = Environment.ToDouble(Environment.NowT - context.StartTime);
          TimeInSystem.Add(time);
          exits[entity.Location.Id].Add(time);
        });
      foreach (var x in model.Nodes.OfType<SourceNode>()) {
        var source = new Source {
          Settings = x,
          First = nodes[model.Connections.Single(c => c.From == x.Id).To],
          Interarrival = new ChangeableDuration(unit, x.Interarrival)
        };
        sources.Add(x.Id, source);
        Start(source);
      }

      isWarmingUp = warmUpEnd > SimTime.Zero;
      if (isWarmingUp) foreach (var x in monitors) x.Active = false;
    }

    /// <summary>
    /// Creates a simulation that has not been started yet. The model can be changed afterwards without affecting it.
    /// </summary>
    /// <param name="model">The model to simulate.</param>
    /// <param name="seed">Replaces the seed of the model, e.g., for several repetitions.</param>
    /// <exception cref="ModelValidationException">Thrown when the model has problems.</exception>
    public static ModelRun Create(SimulationModel model, int? seed = null) {
      var problems = ModelValidator.Validate(model);
      if (problems.Count > 0) throw new ModelValidationException(problems);
      return new ModelRun(model, seed ?? model.Run.Seed);
    }

    /// <summary>
    /// Changes the settings during the run. It continues from the current time with the new ones.
    /// </summary>
    /// <remarks>
    /// The model must have the same nodes, resources and connections, and the same time unit, seed and warm-up.
    /// Nodes that use a resource or storage must keep it. Machines cannot be switched between single entities and batches.
    /// <para>Whatever has already begun is completed as before: entities that are processed or delayed and repairs keep their duration, and
    /// entities that already wait or have been served keep their patience and what happens if they are interrupted.
    /// Entities that already wait for further ones are processed in a batch of the previous size.
    /// However, the time until the next entity or breakdown starts again if its distribution is changed.</para>
    /// <para>If a capacity is reduced, nobody is interrupted and nothing is removed. If the run is already longer than the new duration, it ends now.</para>
    /// </remarks>
    /// <param name="changed">The model with the new settings. It can be changed afterwards without affecting the run.</param>
    /// <exception cref="ModelValidationException">Thrown when the settings cannot be used. The run is not affected in this case.</exception>
    public void ChangeSettings(SimulationModel changed) {
      var problems = ModelValidator.Validate(changed);
      if (problems.Count == 0) problems = GetFixedDifferences(changed);
      if (problems.Count > 0) throw new ModelValidationException(problems);

      var previous = model;
      model = Copy(changed);
      end = GetEnd();
      if (end < Environment.NowT) end = Environment.NowT;

      for (var i = 0; i < model.Resources.Count; i++) {
        var x = model.Resources[i];
        if (x.Capacity != previous.Resources[i].Capacity) ((ChangeableResource)resources[x.Id]).SetCapacity(x.Capacity);
      }
      for (var i = 0; i < model.Storages.Count; i++) {
        var x = model.Storages[i];
        if (x.Capacity != previous.Storages[i].Capacity) storages[x.Id].Store.SetCapacity(x.Capacity);
      }
      for (var i = 0; i < model.Nodes.Count; i++) {
        switch (model.Nodes[i]) {
          case SourceNode x: Update(sources[x.Id], x); break;
          case DelayNode x: delays[x.Id].Change(x.Duration); break;
          case MachineNode x: Update(x, (MachineNode)previous.Nodes[i]); break;
          case SeizeNode _:
          case PutNode _:
          case TakeNode _: Update(obtaining[model.Nodes[i].Id], model.Nodes[i]); break;
          case RepeatNode x: nodes[x.Id].GetNext = CreateChoice(x); break;
          case BranchNode x:
            // round robin continues with the next one if nothing was changed
            if (x.Routing != ((BranchNode)previous.Nodes[i]).Routing || !GetWeights(model, x).SequenceEqual(GetWeights(previous, x)))
              nodes[x.Id].GetNext = CreateChoice(x);
            break;
        }
      }
    }

    private IReadOnlyList<ModelProblem> GetFixedDifferences(SimulationModel changed) {
      var problems = new List<ModelProblem>();
      if (!changed.Nodes.Select(x => (x.Id, x.GetType())).SequenceEqual(model.Nodes.Select(x => (x.Id, x.GetType())))
        || !changed.Resources.Select(x => x.Id).SequenceEqual(model.Resources.Select(x => x.Id))
        || !changed.Storages.Select(x => x.Id).SequenceEqual(model.Storages.Select(x => x.Id))
        || !changed.Connections.Select(x => (x.From, x.To, x.Role)).SequenceEqual(model.Connections.Select(x => (x.From, x.To, x.Role))))
        problems.Add(new ModelProblem(null, "Elements and connections cannot be added or removed during a run."));
      foreach (var (x, y) in changed.Nodes.Zip(model.Nodes)) {
        if (GetHeldResource(x) != GetHeldResource(y)) problems.Add(new ModelProblem(x.Id, "The resource cannot be changed during a run."));
        if (GetStorage(x) != GetStorage(y)) problems.Add(new ModelProblem(x.Id, "The storage cannot be changed during a run."));
        if (x is MachineNode a && y is MachineNode b && a.BatchSize.HasValue != b.BatchSize.HasValue)
          problems.Add(new ModelProblem(x.Id, "Whether it processes batches cannot be changed during a run."));
      }
      if (changed.TimeUnit != model.TimeUnit || changed.Run.Seed != model.Run.Seed || changed.Run.WarmUp != model.Run.WarmUp)
        problems.Add(new ModelProblem(null, "The time unit, the seed and the warm-up cannot be changed during a run."));
      return problems;
    }

    private static string GetHeldResource(ModelNode node) => (node as SeizeNode)?.Resource ?? (node as ReleaseNode)?.Resource;

    private static string GetStorage(ModelNode node) => (node as PutNode)?.Storage ?? (node as TakeNode)?.Storage;

    // The layout is not required
    private static SimulationModel Copy(SimulationModel model) => SimulationModel.FromJson(new SimulationModel {
      TimeUnit = model.TimeUnit, Run = model.Run, Resources = model.Resources, Storages = model.Storages, Nodes = model.Nodes, Connections = model.Connections
    }.ToJson());

    private SimTime GetEnd() => warmUpEnd + Environment.ToDuration(ModelDuration.ToTimeSpan(model.Run.Duration, unit));

    private static IEnumerable<double> GetWeights(SimulationModel model, ModelNode node)
      => model.Connections.Where(x => x.From == node.Id).Select(x => x.Weight ?? 1);

    /// <summary>
    /// The step of any node except a source. It tells how many entities are there, and when they enter and exit.
    /// </summary>
    public Step<ModelEntity> GetStep(string nodeId) => nodes[nodeId].Step;

    /// <summary>
    /// Simulates everything that is left of the warm-up and the duration that are defined by the model.
    /// </summary>
    /// <exception cref="InvalidOperationException">Thrown when the simulation is finished already.</exception>
    public void Run() {
      if (IsFinished) throw new InvalidOperationException("The model has already been simulated, create another run.");
      AdvanceTo(end);
    }

    /// <summary>
    /// Simulates until the given time, or until the end if that is earlier. The results do not depend on how
    /// often a run is paused in this way.
    /// </summary>
    /// <remarks>
    /// Events at exactly the given time are processed when the simulation continues. This does nothing if the time has passed already.
    /// </remarks>
    public void AdvanceTo(double time) => AdvanceTo(ToSimTime(time));

    /// <summary>
    /// Processes all events at the next point in time at which there are any. If there are none before the given
    /// time, this is the same as <see cref="AdvanceTo(double)"/>.
    /// </summary>
    public void AdvanceToNextEvents(double until = double.PositiveInfinity) {
      var limit = ToSimTime(until);
      var next = Environment.PeekT();
      if (next >= limit) {
        AdvanceTo(limit);
        return;
      }
      if (isWarmingUp && next >= warmUpEnd) AdvanceTo(warmUpEnd);
      while (Environment.PeekT() == next) Environment.Step();
    }

    private void AdvanceTo(SimTime time) {
      if (isWarmingUp && time >= warmUpEnd) {
        if (Environment.NowT < warmUpEnd) Environment.Run(warmUpEnd);
        isWarmingUp = false;
        foreach (var x in monitors) x.Active = true;
      }
      if (time > Environment.NowT) Environment.Run(time);
    }

    private double ToDouble(SimTime time) => Environment.ToDouble(time - SimTime.Zero);

    private SimTime ToSimTime(double time) {
      if (double.IsNaN(time)) throw new ArgumentException("The time must be a number.", nameof(time));
      if (time >= End) return end; // also if it is infinite
      return time <= 0 ? SimTime.Zero : SimTime.Zero + Environment.ToDuration(time);
    }

    /// <summary>
    /// The statistics from the end of the warm-up until now. If settings were changed during the run, they include the time before.
    /// </summary>
    public ModelResults GetResults() {
      return new ModelResults {
        Time = Now,
        MeasuredTime = Math.Max(0, Now - WarmUpEnd),
        Wip = ResultStatistic.Create(WIP),
        TimeInSystem = ResultStatistic.Create(TimeInSystem),
        Completed = TimeInSystem.Count,
        GaveUp = gaveUp.Values.Sum(),
        Machines = model.Nodes.OfType<MachineNode>().Select(x => {
          var machine = machines[x.Id];
          return new MachineResults {
            Id = x.Id,
            Processed = machineParts[x.Id].Work.Count,
            GaveUp = gaveUp[x.Id],
            Utilization = ResultStatistic.Create(machine.Utilization),
            Downtime = ResultStatistic.Create(machine.Downtime),
            Queue = ResultStatistic.Create(machine.QueueLength),
            WaitingTime = ResultStatistic.Create(machineParts[x.Id].WaitingTime),
            OutageTime = ResultStatistic.Create(machine.OutageTime),
            BatchSize = x.BatchSize == null ? null : ResultStatistic.Create(machineParts[x.Id].BatchSize)
          };
        }).ToList(),
        Resources = model.Resources.Select(x => new ResourceResults {
          Id = x.Id,
          Utilization = ResultStatistic.Create(resources[x.Id].Utilization),
          Queue = ResultStatistic.Create(resources[x.Id].QueueLength),
          WaitingTime = ResultStatistic.Create(resources[x.Id].WaitingTime)
        }).ToList(),
        Storages = model.Storages.Select(x => new StorageResults {
          Id = x.Id,
          Level = ResultStatistic.Create(storages[x.Id].Level),
          StorageTime = ResultStatistic.Create(storages[x.Id].Store.LeadTime)
        }).ToList(),
        Seizes = GetObtainResults<SeizeNode>(),
        Puts = GetObtainResults<PutNode>(),
        Takes = GetObtainResults<TakeNode>(),
        Exits = model.Nodes.OfType<ExitNode>().Select(x => new ExitResults {
          Id = x.Id,
          Completed = exits[x.Id].Count,
          TimeInSystem = ResultStatistic.Create(exits[x.Id])
        }).ToList()
      };
    }

    private List<ObtainResults> GetObtainResults<T>() where T : ModelNode => model.Nodes.OfType<T>().Select(x => new ObtainResults {
      Id = x.Id,
      Obtained = obtaining[x.Id].WaitingTime.Count,
      GaveUp = gaveUp[x.Id],
      Queue = ResultStatistic.Create(nodes[x.Id].Step.WIP), // entities are only there while they wait
      WaitingTime = ResultStatistic.Create(obtaining[x.Id].WaitingTime)
    }).ToList();

    private T Add<T>(T monitor) where T : IMonitor {
      monitors.Add(monitor);
      return monitor;
    }

    private static bool MoveOn(ModelEntity entity) {
      if (entity.Location == entity.End) return false;
      var next = entity.HasGivenUp ? entity.Location.AfterGivingUp : entity.Location.GetNext(entity);
      entity.HasGivenUp = false;
      if (next == null) return false;
      entity.Location = next;
      return true;
    }

    private void GiveUp(ModelEntity entity, FlowContext context) {
      if (!isWarmingUp) gaveUp[entity.Location.Id]++;
      GaveUp?.Invoke(entity);
      if (entity.Location.AfterGivingUp == null) context.Leave(); else entity.HasGivenUp = true;
    }

    // The parts are processes of their own, so that each one can hold resources and be interrupted
    private IEnumerable<Event> SplitUp(ModelEntity entity, FlowContext context) {
      var split = entity.Location;
      var parts = split.Parts.Select((first, i) => partFlow.Start(Environment, new ModelEntity(entity, i + 1, first, split.Join))).ToList();
      foreach (var x in context.WaitFor(new AllOf(Environment, parts))) yield return x;
    }

    private Flow<ModelEntity> CreateStep(ModelNode node) {
      var step = new Flow<ModelEntity> {
        Name = node.Name ?? node.Id,
        WIP = Add(new TimeSeriesMonitor(Environment, 0, "Entities at " + (node.Name ?? node.Id))),
        LeadTime = Add(new SampleMonitor("Time at " + (node.Name ?? node.Id)))
      };
      if (node is MachineNode || node is SeizeNode || node is PutNode || node is TakeNode) gaveUp.Add(node.Id, 0);
      switch (node) {
        case ExitNode _:
          exits.Add(node.Id, Add(new SampleMonitor("Time in the model until " + step.Name)));
          return step;
        case DelayNode x:
          var duration = new ChangeableDuration(unit, x.Duration);
          delays.Add(x.Id, duration);
          return step.Delay(duration);
        case SeizeNode _:
        case PutNode _:
        case TakeNode _:
          var parts = new Obtaining { Patience = new ChangeableDuration(unit), WaitingTime = Add(new SampleMonitor("Waiting time at " + step.Name)) };
          obtaining.Add(node.Id, parts);
          Update(parts, node);
          return step.Distribute(_ => parts.Process);
        case SplitNode _: return step.Then(SplitUp);
        case ReleaseNode x: return step.Detach(resources[x.Resource]);
        case MachineNode x:
          var machine = new MachineStatus(Environment, step.Name, x.Capacity, x.BatchSize.HasValue);
          machines.Add(x.Id, machine);
          Add(machine.Utilization);
          Add(machine.Downtime);
          Add(machine.QueueLength);
          Add(machine.OutageTime);
          var machinePart = new Machine {
            Status = machine,
            WaitingTime = Add(new SampleMonitor("Waiting time at " + step.Name)),
            Work = Add(new SampleMonitor("Work at " + step.Name)),
            BatchSize = Add(new SampleMonitor("Size of the batches at " + step.Name)),
            Processing = new ChangeableDuration(unit, x.Processing),
            Patience = new ChangeableDuration(unit),
            TimeToFailure = new ChangeableDuration(unit),
            RepairTime = new ChangeableDuration(unit)
          };
          machineParts.Add(x.Id, machinePart);
          UpdateProcess(machinePart, x);
          return step.Distribute(_ => machinePart.Process);
        default: return step; // entities only pass through
      }
    }

    // Entities that are already there continue with the previous process if it is replaced
    private void UpdateProcess(Machine machine, MachineNode node) {
      if (node.BatchSize.HasValue) {
        // it has to be completed, otherwise its entities would wait forever
        if (!(machine.PreviousBatching?.Collected > 0)) machine.PreviousBatching = machine.Batching;
        machine.Batching = CreateBatching(machine, node);
        machine.Process = new Flow<ModelEntity>().Distribute(_ => (machine.PreviousBatching?.Collected > 0 ? machine.PreviousBatching : machine.Batching).Step);
        return;
      }
      machine.Patience.Change(node.Patience);
      var attach = CreateAttach<ModelEntity>(machine.Status.Resource, x => x.Priority, false, node.Breakdown?.WhenInterrupted);
      attach.LeadTime = machine.WaitingTime;
      var work = new Flow<ModelEntity> { LeadTime = machine.Work }.Delay(machine.Processing).Detach(machine.Status.Resource);
      machine.Process = new Flow<ModelEntity>()
        .Then(CreateLimit(attach, node.Patience == null ? null : machine.Patience))
        .Distribute(entity => entity.HasGivenUp ? null : work);
    }

    private Batching CreateBatching(Machine machine, MachineNode node) {
      var result = new Batching();
      var arrivals = new Dictionary<ModelEntity, SimTime>();
      var process = new Flow<IReadOnlyList<ModelEntity>>()
        .Do(batch => {
          result.Collected -= batch.Count;
          machine.Status.StartBatch(batch);
        })
        .Then(CreateAttach<IReadOnlyList<ModelEntity>>(machine.Status.Resource, batch => batch.Min(x => x.Priority), false, node.Breakdown?.WhenInterrupted))
        .Do(batch => {
          machine.BatchSize.Add(batch.Count);
          foreach (var x in batch) {
            machine.WaitingTime.Add(Environment.ToDouble(Environment.NowT - arrivals[x]));
            arrivals[x] = Environment.NowT;
          }
        })
        .Delay(machine.Processing)
        .Detach(machine.Status.Resource)
        .Do(batch => {
          foreach (var x in batch) {
            arrivals.Remove(x, out var start);
            machine.Work.Add(Environment.ToDouble(Environment.NowT - start));
          }
        });
      var size = node.BatchSize.Value;
      var maxWait = node.MaxBatchWait.HasValue ? ModelDuration.ToTimeSpan(node.MaxBatchWait.Value, unit) : (TimeSpan?)null;
      result.Step = new BatchStep<ModelEntity>(size, process, maxWait);
      result.Step.Entered += (entity, _) => {
        arrivals.Add(entity, Environment.NowT);
        machine.Status.Collect(entity, ++result.Collected >= size);
      };
      return result;
    }

    private void Update(Obtaining parts, ModelNode node) {
      Flow<ModelEntity> Obtain(Flow<ModelEntity> flow) {
        flow.LeadTime = parts.WaitingTime;
        return flow;
      }
      switch (node) {
        case SeizeNode x:
          parts.Patience.Change(x.Patience);
          parts.Process = CreateLimit(Obtain(CreateAttach<ModelEntity>(resources[x.Resource], entity => entity.Priority, x.InterruptsOthers, x.WhenInterrupted)),
            x.Patience == null ? null : parts.Patience);
          break;
        case TakeNode x:
          parts.Patience.Change(x.Patience);
          var take = new Flow<ModelEntity>().Then((entity, context) => TakeItems(storages[x.Storage].Store, x.Count, entity, context));
          parts.Process = CreateLimit(Obtain(take), x.Patience == null ? null : parts.Patience);
          break;
        case PutNode x:
          var store = storages[x.Storage].Store;
          var put = Obtain(new Flow<ModelEntity>().Then((entity, context) => PutItems(store, x.Count, entity, context)));
          var giveUp = new Flow<ModelEntity>().Do(GiveUp);
          // those that wait come first, even if there is enough space for fewer items
          parts.Process = new Flow<ModelEntity>().Distribute(_ =>
            x.WhenFull == FullStorage.GiveUp && (store.Capacity - store.Count < x.Count || store.WaitingPuts.Any()) ? giveUp : put);
          break;
      }
    }

    // The items have no properties
    private static readonly object Item = new object();

    private static IEnumerable<Event> PutItems(Store<object> store, int count, ModelEntity entity, FlowContext context) {
      var puts = Enumerable.Range(0, count).Select(_ => store.Put(Item, putPriority: entity.Priority)).ToList();
      foreach (var put in puts) {
        foreach (var x in context.WaitFor(put)) yield return x;
        if (context.IsInterrupted) yield break;
      }
    }

    private static IEnumerable<Event> TakeItems(Store<object> store, int count, ModelEntity entity, FlowContext context) {
      var gets = Enumerable.Range(0, count).Select(_ => store.Get(entity.Priority)).ToList();
      var isCompleted = false;
      try {
        foreach (var get in gets) {
          foreach (var x in context.WaitFor(get)) yield return x;
          if (context.IsInterrupted) yield break;
        }
        isCompleted = true;
      } finally {
        if (!isCompleted) {
          // otherwise, the remaining ones would obtain the returned items
          foreach (var x in gets) x.Dispose();
          foreach (var x in gets.Where(x => x.IsTriggered)) store.Put(Item, putPriority: double.NegativeInfinity);
        }
      }
    }

    private static Flow<T> CreateAttach<T>(PreemptiveResource resource, Func<T, double> priority, bool preempt, InterruptedWork? whenInterrupted)
      => new Flow<T>().Attach(resource, priority, preempt, whenInterrupted == InterruptedWork.Restart ? PreemptionPolicy.Restart : PreemptionPolicy.Resume);

    // The patience is null if there is no limit
    private Step<ModelEntity> CreateLimit(Step<ModelEntity> step, ChangeableDuration patience)
      => patience == null ? step : new TimeLimit<ModelEntity>(patience, step, new Flow<ModelEntity>().Do(GiveUp)) { ContinuesAfterwards = true };

    private Func<ModelEntity, Node> CreateChoice(ModelNode node) {
      var ways = model.Connections.Where(x => x.From == node.Id && x.Role == null).ToList();
      var next = ways.Select(x => nodes[x.To]).ToArray();
      if (next.Length == 0) return _ => null;
      if (node is SplitNode) return entity => entity.Location.Join;
      if (node is RepeatNode repeat) {
        var back = nodes[model.Connections.Single(x => x.From == node.Id && x.Role == ConnectionRole.Again).To];
        var times = repeat.MaxTimes.HasValue ? new UniformDiscrete(repeat.Times, repeat.MaxTimes.Value + 1) : null;
        return entity => {
          if (!entity.Remaining.TryGetValue(node.Id, out var remaining)) remaining = times == null ? repeat.Times : Environment.Rand(times);
          if (remaining <= 1) {
            entity.Remaining.Remove(node.Id);
            return next[0];
          }
          entity.Remaining[node.Id] = remaining - 1;
          return back;
        };
      }
      if (!(node is BranchNode branch)) return _ => next[0];
      switch (branch.Routing) {
        case BranchRouting.Weighted:
          var distribution = new EmpiricalNonUniform<Node>(next, GetWeights(model, node).ToArray());
          return _ => Environment.Rand(distribution);
        case BranchRouting.RoundRobin:
          var index = -1;
          return _ => next[index = (index + 1) % next.Length];
        case BranchRouting.LeastBusy: return _ => next.MinBy(x => x.Step.Count);
        default: throw new ArgumentOutOfRangeException(nameof(node));
      }
    }

    private void Start(Source source) {
      var clock = source.Clock = new object();
      Environment.Process(CreateEntities(source, clock));
    }

    private IEnumerable<Event> CreateEntities(Source source, object clock) {
      while (source.Clock == clock && !source.IsComplete) {
        yield return Environment.Timeout(source.Interarrival);
        if (source.Clock != clock || source.IsComplete) break; // it was changed in the meantime
        var entity = new ModelEntity(source.Settings, ++source.Number, source.First);
        Created?.Invoke(entity);
        flow.Start(Environment, entity);
      }
      if (source.Clock == clock) source.Clock = null;
    }

    private void Update(Source source, SourceNode settings) {
      source.Settings = settings;
      if (source.Interarrival.Change(settings.Interarrival)) source.Clock = null;
      if (source.Clock == null && !source.IsComplete) Start(source);
    }

    private void Update(MachineNode node, MachineNode previous) {
      var machine = machineParts[node.Id];
      machine.Status.Name = node.Name ?? node.Id;
      machine.Processing.Change(node.Processing);
      UpdateProcess(machine, node);
      if (node.Capacity != previous.Capacity) machine.Status.SetCapacity(node.Capacity);
      UpdateBreakdowns(node);
    }

    // Every unit of the capacity breaks down on its own
    private void UpdateBreakdowns(MachineNode node) {
      var machine = machineParts[node.Id];
      void Retire(Unit unit) {
        unit.IsRetired = true;
        if (!unit.IsBroken) machine.Units.Remove(unit);
      }
      if (node.Breakdown != null) {
        machine.RepairTime.Change(node.Breakdown.RepairTime);
        machine.Repair = CreateRepair(machine, node.Breakdown);
        // those that are not broken are replaced, so that their time to failure starts again
        if (machine.TimeToFailure.Change(node.Breakdown.TimeToFailure)) foreach (var x in machine.Units.Where(x => !x.IsBroken).ToList()) Retire(x);
      }
      var count = node.Breakdown == null ? 0 : node.Capacity;
      var units = machine.Units.Where(x => !x.IsRetired).ToList();
      foreach (var x in units.Skip(count)) Retire(x);
      // those that are still repaired come back first
      var returning = machine.Units.Where(x => x.IsRetired).Take(Math.Max(0, count - units.Count)).ToList();
      foreach (var x in returning) x.IsRetired = false;
      for (var i = units.Count + returning.Count; i < count; i++) StartUnit(machine);
    }

    private Flow<MachineStatus> CreateRepair(Machine machine, Breakdown breakdown) {
      var repair = new Flow<MachineStatus> { LeadTime = machine.Status.OutageTime }
        .Attach(machine.Status.Resource, _ => BreakdownPriority, preempt: true);
      if (breakdown.RepairedBy == null) repair.Delay(machine.RepairTime);
      else {
        var resource = resources[breakdown.RepairedBy];
        repair
          .Attach(resource, _ => BreakdownPriority, breakdown.InterruptsOthers, PreemptionPolicy.Resume)
          .Delay(machine.RepairTime)
          .Detach(resource);
      }
      return repair.Detach(machine.Status.Resource);
    }

    private void StartUnit(Machine machine) {
      var unit = new Unit();
      machine.Units.Add(unit);
      var nothing = new Flow<MachineStatus>();
      new Flow<MachineStatus>().RepeatWhile(_ => !unit.IsRetired, x => x
        .Delay(machine.TimeToFailure)
        .Do(_ => unit.IsBroken = !unit.IsRetired)
        .Distribute(_ => unit.IsBroken ? machine.Repair : nothing)
        .Do(_ => {
          unit.IsBroken = false;
          if (unit.IsRetired) machine.Units.Remove(unit);
        })).Start(Environment, machine.Status);
    }
  }
}
