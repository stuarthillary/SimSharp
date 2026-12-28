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
      public Func<Node> GetNext;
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
      public Flow<ModelEntity> Process;
      public Flow<MachineStatus> Repair;
      /// <summary>Those that can break down, and retired ones until their repair is completed.</summary>
      public readonly List<Unit> Units = new List<Unit>();
    }

    private sealed class Seizing {
      public ChangeableDuration Patience;
      public Flow<ModelEntity> Process;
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
    private readonly Flow<ModelEntity> flow;
    private readonly Dictionary<string, PreemptiveResource> resources = new Dictionary<string, PreemptiveResource>();
    private readonly Dictionary<string, MachineStatus> machines = new Dictionary<string, MachineStatus>();
    private readonly Dictionary<string, Source> sources = new Dictionary<string, Source>();
    private readonly Dictionary<string, Seizing> seizing = new Dictionary<string, Seizing>();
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
      foreach (var x in model.Nodes.Where(x => !(x is SourceNode))) nodes.Add(x.Id, new Node { Id = x.Id, Step = CreateStep(x) });
      foreach (var x in model.Nodes.Where(x => !(x is SourceNode))) nodes[x.Id].GetNext = CreateChoice(x);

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
    /// Nodes that seize or release a resource must keep it.
    /// <para>Whatever has already begun is completed as before: entities that are processed or delayed and repairs keep their duration, and
    /// entities that already wait or have been served keep their patience and what happens if they are interrupted.
    /// However, the time until the next entity or breakdown starts again if its distribution is changed.</para>
    /// <para>If a capacity is reduced, nobody is interrupted. If the run is already longer than the new duration, it ends now.</para>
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
      for (var i = 0; i < model.Nodes.Count; i++) {
        switch (model.Nodes[i]) {
          case SourceNode x: Update(sources[x.Id], x); break;
          case DelayNode x: delays[x.Id].Change(x.Duration); break;
          case MachineNode x: Update(x, (MachineNode)previous.Nodes[i]); break;
          case SeizeNode x: Update(seizing[x.Id], x); break;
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
        || !changed.Connections.Select(x => (x.From, x.To)).SequenceEqual(model.Connections.Select(x => (x.From, x.To))))
        problems.Add(new ModelProblem(null, "Elements and connections cannot be added or removed during a run."));
      foreach (var x in changed.Nodes.Zip(model.Nodes).Where(x => GetHeldResource(x.First) != GetHeldResource(x.Second)))
        problems.Add(new ModelProblem(x.First.Id, "The resource cannot be changed during a run."));
      if (changed.TimeUnit != model.TimeUnit || changed.Run.Seed != model.Run.Seed || changed.Run.WarmUp != model.Run.WarmUp)
        problems.Add(new ModelProblem(null, "The time unit, the seed and the warm-up cannot be changed during a run."));
      return problems;
    }

    private static string GetHeldResource(ModelNode node) => (node as SeizeNode)?.Resource ?? (node as ReleaseNode)?.Resource;

    // The layout is not required
    private static SimulationModel Copy(SimulationModel model) => SimulationModel.FromJson(new SimulationModel {
      TimeUnit = model.TimeUnit, Run = model.Run, Resources = model.Resources, Nodes = model.Nodes, Connections = model.Connections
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
            Processed = ResultStatistic.GetCount(nodes[x.Id].Step.LeadTime),
            GaveUp = gaveUp[x.Id],
            Utilization = ResultStatistic.Create(machine.Utilization),
            Downtime = ResultStatistic.Create(machine.Downtime),
            Queue = ResultStatistic.Create(machine.QueueLength),
            WaitingTime = ResultStatistic.Create(machineParts[x.Id].WaitingTime),
            OutageTime = ResultStatistic.Create(machine.OutageTime)
          };
        }).ToList(),
        Resources = model.Resources.Select(x => new ResourceResults {
          Id = x.Id,
          Utilization = ResultStatistic.Create(resources[x.Id].Utilization),
          Queue = ResultStatistic.Create(resources[x.Id].QueueLength),
          WaitingTime = ResultStatistic.Create(resources[x.Id].WaitingTime)
        }).ToList(),
        Seizes = model.Nodes.OfType<SeizeNode>().Select(x => {
          var step = nodes[x.Id].Step; // entities are only there while they wait
          return new SeizeResults {
            Id = x.Id,
            Obtained = ResultStatistic.GetCount(step.LeadTime),
            GaveUp = gaveUp[x.Id],
            Queue = ResultStatistic.Create(step.WIP),
            WaitingTime = ResultStatistic.Create(step.LeadTime)
          };
        }).ToList(),
        Exits = model.Nodes.OfType<ExitNode>().Select(x => new ExitResults {
          Id = x.Id,
          Completed = exits[x.Id].Count,
          TimeInSystem = ResultStatistic.Create(exits[x.Id])
        }).ToList()
      };
    }

    private T Add<T>(T monitor) where T : IMonitor {
      monitors.Add(monitor);
      return monitor;
    }

    private static bool MoveOn(ModelEntity entity) {
      var next = entity.Location.GetNext();
      if (next == null) return false;
      entity.Location = next;
      return true;
    }

    private Flow<ModelEntity> CreateStep(ModelNode node) {
      var step = new Flow<ModelEntity> {
        Name = node.Name ?? node.Id,
        WIP = Add(new TimeSeriesMonitor(Environment, 0, "Entities at " + (node.Name ?? node.Id))),
        LeadTime = Add(new SampleMonitor("Time at " + (node.Name ?? node.Id)))
      };
      if (node is MachineNode || node is SeizeNode) {
        gaveUp.Add(node.Id, 0);
        step.Left += (_, __) => { if (!isWarmingUp) gaveUp[node.Id]++; };
      }
      switch (node) {
        case ExitNode _:
          exits.Add(node.Id, Add(new SampleMonitor("Time in the model until " + step.Name)));
          return step;
        case DelayNode x:
          var duration = new ChangeableDuration(unit, x.Duration);
          delays.Add(x.Id, duration);
          return step.Delay(duration);
        case SeizeNode x:
          var parts = new Seizing { Patience = new ChangeableDuration(unit) };
          seizing.Add(x.Id, parts);
          Update(parts, x);
          return step.Distribute(_ => parts.Process);
        case ReleaseNode x: return step.Detach(resources[x.Resource]);
        case MachineNode x:
          var machine = new MachineStatus(Environment, step.Name, x.Capacity);
          machines.Add(x.Id, machine);
          Add(machine.Utilization);
          Add(machine.Downtime);
          Add(machine.QueueLength);
          Add(machine.OutageTime);
          var machinePart = new Machine {
            Status = machine,
            WaitingTime = Add(new SampleMonitor("Waiting time at " + step.Name)),
            Processing = new ChangeableDuration(unit, x.Processing),
            Patience = new ChangeableDuration(unit),
            TimeToFailure = new ChangeableDuration(unit),
            RepairTime = new ChangeableDuration(unit)
          };
          machineParts.Add(x.Id, machinePart);
          machinePart.Process = CreateProcess(machinePart, x);
          return step.Distribute(_ => machinePart.Process);
        default: return step; // entities only pass through
      }
    }

    // Entities that are already there continue with the previous process if it is replaced
    private static Flow<ModelEntity> CreateProcess(Machine machine, MachineNode node) {
      machine.Patience.Change(node.Patience);
      var attach = CreateAttach(machine.Status.Resource, false, node.Breakdown?.WhenInterrupted, node.Patience == null ? null : machine.Patience);
      attach.LeadTime = machine.WaitingTime;
      return new Flow<ModelEntity>()
        .Then(attach)
        .Delay(machine.Processing)
        .Detach(machine.Status.Resource);
    }

    private void Update(Seizing seizing, SeizeNode node) {
      seizing.Patience.Change(node.Patience);
      seizing.Process = CreateAttach(resources[node.Resource], node.InterruptsOthers, node.WhenInterrupted, node.Patience == null ? null : seizing.Patience);
    }

    // The patience is null if there is no limit
    private static Flow<ModelEntity> CreateAttach(PreemptiveResource resource, bool preempt, InterruptedWork? whenInterrupted, ChangeableDuration patience) {
      var whenPreempted = whenInterrupted == InterruptedWork.Restart ? PreemptionPolicy.Restart : PreemptionPolicy.Resume;
      void Attach(Flow<ModelEntity> flow) => flow.Attach(resource, entity => entity.Priority, preempt, whenPreempted);
      var result = new Flow<ModelEntity>();
      if (patience == null) Attach(result); else result.Within(patience, Attach);
      return result;
    }

    private Func<Node> CreateChoice(ModelNode node) {
      var ways = model.Connections.Where(x => x.From == node.Id).ToList();
      var next = ways.Select(x => nodes[x.To]).ToArray();
      if (next.Length == 0) return () => null;
      if (!(node is BranchNode branch)) return () => next[0];
      switch (branch.Routing) {
        case BranchRouting.Weighted:
          var distribution = new EmpiricalNonUniform<Node>(next, GetWeights(model, node).ToArray());
          return () => Environment.Rand(distribution);
        case BranchRouting.RoundRobin:
          var index = -1;
          return () => next[index = (index + 1) % next.Length];
        case BranchRouting.LeastBusy: return () => next.MinBy(x => x.Step.Count);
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
      machine.Process = CreateProcess(machine, node);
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
