# Sim# Documentation

The documentation covers the following aspects:

* [Introduction](#introduction)
* [Modeling](#modeling)
  + [Processes](#processes)
  + [Resources](#resources)
  + [Flows](#flows)
  + [Models as Files](#models-as-files)
  + [Samples](#samples)
  + [Environments](#environments)
  + [Simulation Time](#simulation-time)
  + [Distributions](#distributions)
* [Monitoring](#monitoring)
  + [Reports](#reports)
  + [Recording and Replay](#recording-and-replay)
* [Upgrading from 3.4](#upgrading-from-34)


## Introduction

Sim# is available as a [nuget package](https://www.nuget.org/packages/SimSharp/). To use Sim# in your code simply add this package to your .NET project using Visual Studio or the dotnet command line tool:

```
dotnet add package SimSharp
```

It is available for .NET 10 and .NET Standard 2.0. The latter can also be used with .NET Framework, for which version 4.7.2 or later is recommended.

## Modeling

Sim# is a _process-based_ discrete event simulation framework. Models are defined by creating *processes* that interact with each other or with shared *resources*. Both processes and resources reference a common *environment* which also contains the simulation time, random number generators, and the event queue.

### Processes

A process is defined by a more or less complex sequence of *events* and is implemented in form of a method. At any time only one process may be active. In this time the process can do calculations and return a next event or finish eventually. A process that returns an event becomes passive and is activated again when the event is processed or when it is interrupted.

The following simple snippet defines a process that outputs the simulation time whenever it is active.

```c#
static IEnumerable<Event> AProcess(Simulation env) {
  env.Log("The time is {0}", env.NowD);
  yield return env.TimeoutD(3.0);
  env.Log("The time is {0}", env.NowD);
  yield return env.TimeoutD(3.0);
  env.Log("The time is {0}", env.NowD);
}

static void Main(string[] args) {
  var env = new Simulation();
  env.Process(AProcess(env));
  env.Run();
}
// outputs:
//The time is 0
//The time is 3
//The time is 6
```

#### Failures

Events and processes may fail, e.g., by calling `env.ActiveProcess.Fail(cause)`. A process that waits for a failed event has to call `HandleFault()`, otherwise it fails itself. By default, a failure is ignored if nothing is waiting for the event. Mistakes in a model are easier to find when such failures are reported:

```csharp
var env = new Simulation() { ThrowOnUnhandledFailure = true };
```

In this case, `Run` throws an `UnhandledFailureException`. Callbacks that handle a failure need to call `Defuse()` on the event.

### Resources

Resources in a model describe shared items that processes may compete for or which are used to achieve communication between processes. The standard resources provided by Sim# can be distinguished into three categories:

* *Spectrum*: Discrete or Continuous
* *Mixture*: Homogeneous or Heterogeneous
* *Contract*: Lease or Consume

Discrete resources usually consider a finite number of entities which are represented by a discrete number or instances of an object. On the other hand, continuous resources usually just capture the total quantity in a continuous number.

Continuous resources implicitly assume a single homogeneous entity of varying size. However, discrete resources may either be homogeneous or heterogeneous. In the later case the entities have further, potentially unique properties, while for a homogeneous resource all entities are exactly alike and only their number is of interest.

Finally, the contract category describes whether a certain amount or quantity of the resource is leased and has to be returned or whether it is consumed. For instance, a worker will usually be modelled as being leased, while a warehouse may be a resource that allows stocking and consuming items. 

The following resources are implemented:

* **Resource, PriorityResource, PreemptiveResource** - Discrete, Homogeneous, Lease
* **ResourcePool** - Discrete, Heterogeneous, Lease
* **Store, Store&lt;T&gt;, FilterStore, PriorityStore** - Discrete, Heterogeneous, Consume
* **Container** - Continuous, Homogeneous, Consume

A *Resource* contains a discrete number of homogeneous entities that can be requested and which have to be released back to the resource eventually. It employs a FIFO queue to arrange requests. There exist variants in form of a *PriorityResource* and a *PreemptiveResource* to which requests with a certain priority may be made in both cases. Preemptive resources may additionally retract a processes' lease prematurely. The process that holds the lease is interrupted and has to handle the preemption or fault otherwise. When it requests the resource again, it is the last one among those of the same priority, unless it passes the preempted request to keep its place: `resource.Request(priority, preempt, preemptedRequest)`.

The *ResourcePool* is similar to the above Resource, but consists of identifiable entities. This type is not part of SimPy and has been introduced in Sim\#. This may be useful, for instance when modeling a pool of employees with their individual characteristics, e.g., qualifications. An entity from the resource pool may only be borrowed for some time and has to be returned. Requests to a ResourcePool may specify a filter to define the properties of the individual to be requested (e.g. some qualification).

A *Store* contains a discrete set of heterogeneous items that can be added to and removed from. Stores may have a maximum capacity. A so called *FilterStore* exists to retrieve items that fulfill some criteria. Store and ResourcePool are very similar, however in a Store the item does not need to return (consume instead of lease). A *PriorityStore* exists in which items have some form of priority and they are consumed in priority order, while still each put and get operation is executed in FIFO order.

A *Store&lt;T&gt;* holds items of a certain type, so that no cast is necessary. The order in which items are removed, and in which waiting gets and puts are processed, can be chosen individually: `Fifo` (default), `Lifo`, `Priority` (smaller values first) or `Random`.

```csharp
var rack = new Store<Pallet>(env, capacity: 20, itemPolicy: QueuePolicy.Lifo, getPolicy: QueuePolicy.Priority);
var get = rack.Get(priority: 0); // is served before those with a higher value
yield return get;
Pallet pallet = get.Value;
```

The policy `Random` requires a random number generator, e.g., `random: new PcgRandom(42)`. A separate instance does not affect the other random numbers of the model.

A get may also have a filter. It obtains the first matching item according to the policy of the items, and waits if there is none. In the meantime, gets behind it may be served:

```csharp
var get = rack.Get(x => x.Weight < 500);
```

A *Container* contains a continuous amount of some substance. Again, the substance may be stocked in the container and consumed.

A process may stop waiting for a resource, store, or container. The request should then be canceled, otherwise it remains in the queue and is still fulfilled later. This is done by disposing it, e.g., at the end of a `using` block:

  ```csharp
using (var get = store.Get()) {
  yield return get | env.Timeout(TimeSpan.FromMinutes(5));
  if (get.IsTriggered) {
    // use get.Value
  }
} // canceled if it is still waiting
  ```

For stores and containers, disposing a completed put or get has no effect. Use `IsTriggered` to check if it was successful, because the item may be handed over at the same time as the timeout occurs. In this case `IsProcessed` may still be false. The same applies to requests to a resource.

A request to a resource is released when it is disposed. It may also be released earlier within the `using` block, because releasing a request again has no effect. Releasing it to a different resource than it was requested from throws an `InvalidOperationException`.

In any case, it is simple to extend the standard resources given that the code is open source. The classes are of moderate complexity, e.g. the *Resource* class is described in about 200 lines of code.

### Flows

Many models describe entities, e.g., orders or patients, that move through a sequence of steps. The project `SimSharp.Processes` contains such steps, so that they do not have to be written as a process. It is a prototype, which is not part of the nuget package yet, and its API may change.

```csharp
var flow = new Flow<Order>()
  .Attach(server)          // wait for the resource and keep it
  .Delay(ProcessingTime)
  .Do(order => order.IsDone = true)
  .Detach(server);         // release the resource
flow.Create(env, OrderArrival, () => new Order());
```

`Create` lets new entities arrive, while `Start` lets a single entity enter the flow and returns its process. Each entity is a process of its own and the `Subject` of that process. The number of events is the same as for a handwritten process, but moving through the steps has some overhead: an M/M/1 model takes about 1.2 times as long and allocates about 1.2 times the memory.

`Attach` can be used with `Resource`, `PriorityResource`, `PreemptiveResource` and `ResourcePool`. Priorities and filters may depend on the entity. Resources that are still attached when an entity has completed the last step, leaves, or fails, are released automatically.

An entity that is interrupted fails, unless the reason is that it has lost a *PreemptiveResource* for which another policy was chosen:

| Policy | After losing the resource, the entity |
| --- | --- |
| `Fail` (default) | fails and releases all of its resources |
| `Resume` | requests the resource again and continues with the remaining delay |
| `Restart` | requests the resource again and repeats the whole delay |

```csharp
flow.Attach(technician, priority: x => x.IsUrgent ? 0 : 1, preempt: true, whenPreempted: PreemptionPolicy.Resume);
```

An entity that requests the resource again keeps its place, i.e., it is served before others of the same priority that have requested it later.

`Restart` only affects delays. If the entity is waiting in a queue, for items, a batch, or parallel steps, these go on while the resource is lost, and the entity continues when it has got it back.

Other resources are kept while waiting for the lost one. As with handwritten processes, this may lead to a deadlock when entities wait for each other.

#### Routing Entities

`Distribute` sends each entity to one of several steps, which usually are flows. Afterwards, all of them continue with the next step.

```csharp
flow.Distribute(Routing.LeastBusy, checkout1, checkout2);   // or RoundRobin, Random
flow.Distribute(new[] { 0.95, 0.05 }, pack, inspect);       // relative frequencies
flow.Distribute(order => order.IsGift ? giftWrap : null);   // null: continue without any
flow.RepeatWhile(part => part.IsDefective, x => x.Attach(machine).Delay(ProcessingTime).Detach(machine));
```

`LeastBusy` considers the number of entities in each step, whether they are waiting or being served. `RepeatWhile` does the steps at least once.

#### Leaving Early

`Within` lets entities give up if they do not complete some steps in time. They release what they have attached in these steps, optionally do something else, and leave the flow:

```csharp
flow.Within(Patience, x => x.Attach(counter), otherwise: x => x.Do(customer => customer.IsAngry = true))
  .Delay(ServiceTime);
```

In case of a tie, the entity is served. With a limit of zero entities do not wait at all, which can be used to limit how many of them may wait. In the following, customers are turned away if ten others are waiting:

```csharp
flow.Within(TimeSpan.Zero, x => x.Attach(waitingRoom)) // a Resource with a capacity of 10
  .Attach(counter).Detach(waitingRoom);
```

`Leave(condition)` lets entities leave at a certain point. An entity that leaves does not fail, its process succeeds. When it leaves, it also leaves all flows that the current one is part of, except for [parallel steps](#batches-parallel-steps-and-assembly).

#### Queues

Entities that wait for a resource form a queue already. `Queue` is useful if another process decides who is next. The entity waits in a `Store<T>`, which defines the capacity and the order, and continues when the other process gets it:

```csharp
var orders = new Store<Order>(env, capacity: 20, itemPolicy: QueuePolicy.Priority);
flow.Queue(orders, priority: x => x.Urgency, whenFull: x => x.Do(order => order.IsRejected = true));
```

If the store is full, entities leave after doing the steps of `whenFull`. Without it, they wait until there is space. Entities that give up while they are in the store are removed by a get, thus the monitors of the store include them.

#### Batches, Parallel Steps, and Assembly

`InBatches` collects entities, which then move through some steps as a single entity. Afterwards, they continue individually. An incomplete batch starts when its first entity has waited for `maxWait`; without it, entities wait until the batch is complete.

```csharp
flow.InBatches(size: 20, maxWait: TimeSpan.FromMinutes(30),
  batch => batch.Attach(oven).Delay(BakingTime).Detach(oven));
```

The batch attaches resources on its own, while its members keep theirs. A member that is interrupted or gives up drops out. If the batch has already started, it continues with the others, even if none is left, and still contains that member. If the batch fails or leaves, its members do the same.

`InParallel` does several steps at the same time. The entity continues when all of them are completed, or after the first one with `Join.First`, which cancels the others:

```csharp
flow.InParallel(bloodTest, xRay);
flow.InParallel(Join.First, courier1, courier2);
```

The branches use the same entity object. Each of them releases its resources at the end and cannot detach those that were attached before. If a branch fails, the others are cancelled and the entity fails. In contrast to other steps, an entity that leaves in a branch only ends that branch.

`Take` obtains items from a `Store<T>`, e.g., to assemble them. The items may be entities of another flow that ends with `Queue`:

```csharp
flow.Take(wheels, 2, (bicycle, parts) => bicycle.Wheels = parts);
```

An entity that gives up before it has obtained all items puts them back into the store. They are treated like new ones, i.e., they are the last in a FIFO store. If the items come from another flow, that one has already continued with the steps after `Queue`, which are not undone. If the store uses priorities, `itemPriority` defines those of the returned items.

#### Observing Steps

Every step has the events `Entered`, `Exited`, `Left`, and `Failed` and the monitors `WIP` and `LeadTime`. A flow is a step as well, so flows can be nested in order to observe a part of them. To access a step, create it and add it with `Then`:

```csharp
var service = new Delay<Order>(ProcessingTime) { WIP = new TimeSeriesMonitor(env, name: "In service") };
flow.Then(service);
```

#### Custom Steps

Everything else can be described by a method that yields events. It is part of the entity's process:

```csharp
IEnumerable<Event> Refuel(Truck truck, FlowContext context) {
  yield return fuelTank.Get(truck.MissingFuel);
  yield return env.Timeout(truck.RefuelTime);
}
flow.Then(Refuel);
```

If such a method does not react to an interrupt, the entity fails. It may call `context.HandlePreemption()` and yield the events of `context.Reattach()` to get lost resources back, or `context.Process.HandleFault()` to handle other interrupts. While waiting for an event, `context.WaitFor(event)` does this automatically if its events are yielded. The time limits of `Within` and the cancellation of parallel steps are interrupts as well. Their causes are of type `TimeLimitReached` and `BranchCancelled` and must not be handled. With `context.Leave()` the entity leaves the flow, the method should end right after it.

### Environments

Sim# offers several different simulation environments. The default environment is called `Simulation` and is the fastest. There is also a `ThreadSafeSimulation` which synchronises access to the event queue. This is useful if there is a separate thread that may create processes or which may fire events. It should be noted that the simulation itself is not multi-threaded. At any time there may only be a single process that is active. The "simulation thread" is that thread that called the `Run()` method.

A `ThreadSafeSimulation` can also run in the background by calling `RunAsync()`. Such a run can be stopped with `StopAsync()` as soon as `RunAsync()` has returned. Calling `StopAsync()` when the simulation is not running has no effect on later runs.

#### Realtime Simulation

Starting with Sim# 3.3 we introduce a `PseudoRealtimeSimulation` environment that derives from `ThreadSafeSimulation`. It will put the simulation thread to sleep for the duration given by the next event in the queue, i.e., a delay of 5 seconds will put the simulation to sleep 5 seconds. An actual realtime guarantee is however not made. In fact, the overhead of the environment, for instance waking up processes, adding and removing from the event queue, and so on are not accounted for. Thus, this may lag behind the actual wall clock time.

However, this environment allows *switching between real and virtual time* and also accepts a realtime scale so that it can be used to perform faster and slower than the actual real time by a certain factor. It offers to method to control the speed:

* `SetVirtualtime()` will process items as fast as `ThreadSafeSimulation`
* `SetRealtime(double scale)` will switch the simulation into realtime mode.

These methods are thread safe and may be called from different threads.

Obtaining the current simulation time using `Now` in realtime mode will account for the duration that the simulation is sleeping. Thus, calling this property from a different thread will always receive the actual simulation time, i.e., the time of the last event plus the elapsed time.

### Simulation Time

The simulation clock counts integer ticks since the start of the simulation. There are three ways to work with it:

| | Current time | Delay | Run |
|---|---|---|---|
| Calendar | `env.Now` (`DateTime`) | `env.Timeout(TimeSpan)` | `env.Run(TimeSpan)`, `env.Run(DateTime)` |
| D-API | `env.NowD` (`double`) | `env.TimeoutD(double)` | `env.RunD(double)` |
| Ticks | `env.NowT` (`SimTime`) | `env.Timeout(SimDuration)` | `env.Run(SimDuration)`, `env.Run(SimTime)` |

`NowT` is the exact time, `Now` and `NowD` are derived from it. `SimTime` is a point in time and `SimDuration` is a length of time, so `Run(SimTime)` runs *until* a time and `Run(SimDuration)` runs *for* a duration. All three may be mixed in the same model.

#### Choosing the Tick Size

By default, a tick is 100ns long, which is the resolution of `DateTime`. A different length can be given as first argument:

```csharp
var env = new Simulation(TimeUnit.Nanosecond, defaultStep: TimeUnit.Microsecond, random: new PcgRandom(42));
env.TimeoutD(1.5);               // 1.5us = 1500 ticks
env.Timeout(new SimDuration(3)); // 3 ticks = 3ns
env.Run();                       // env.NowT is 1500, env.NowD is 1.5
```

The *tick size* is the resolution of the clock, while the *default step* is the unit of the D-API. They are independent, e.g., a model may use minutes in the D-API and still have a resolution of microseconds. When a tick size is given, the default step is equal to the tick size unless specified. Without a tick size, the default step is one second.

`TimeUnit` provides units from `Picosecond` to `Day`. Other lengths can be created with `TimeUnit.FromTimeSpan`. `ThreadSafeSimulation` and `PseudoRealtimeSimulation` have the same constructor.

Methods such as `env.ToDuration(TimeSpan)`, `env.ToTimeSpan(SimDuration)`, and `env.ToDateTime(SimTime)` convert between the representations.

#### Rounding

* Times and delays are rounded to the closest tick, midpoints are rounded away from zero.
* Positive delays given as `TimeSpan` or `double` take at least one tick. Otherwise, a process that repeatedly waits for a short time would never advance the clock. A delay of exactly 0 remains 0. This rule does not apply to simulations that are created without a tick size.

Choose a tick size that is much shorter than the delays in your model. With a tick size of one minute, a delay of one second takes one minute.

#### Limits

* The clock has a range of 2^63 ticks. This is about 292 years for nanoseconds, but only 106 days for picoseconds. An `OverflowException` is thrown when an event is scheduled beyond that.
* `Now` is rounded to 100ns if the ticks are shorter. It throws an `ArgumentOutOfRangeException` if the time is beyond the year 9999, `NowT` and `NowD` can still be used in this case.
* `NowD` is a `double` and cannot distinguish individual ticks after 2^53 ticks. This is about 104 days for nanoseconds and 2.5 hours for picoseconds. It also affects the durations in a `TimeSeriesMonitor`.
* In a `PseudoRealtimeSimulation`, the part of a tick that has already passed is lost whenever a delay is interrupted, e.g., because an earlier event is scheduled or the speed is changed. Avoid coarse ticks in this environment.

### Distributions
Starting from Sim# 3.4, distributions are included as classes. This allows parameterizing processes with the actual distributions instead of having to predetermine the distribution within the process. For instance, a process that describes a customer arrival can now be specified and instantiated with different distribution types, e.g., exponential, triangular, and others. Creating a distribution is easy and cheap. For best readability, it is advised to include `SimSharp.Distributions` in the using section as a `using static`.

  ```csharp
using SimSharp;
using static SimSharp.Distributions;

namespace MyApplication {
  public class MyModel {
    IEnumerable<Event> CustomerArrival(Simulation env, IDistribution<TimeSpan> arrivalDist) {
      while (true) {
        yield return env.Timeout(arrivalDist);
        // Logic of creating a customer
      }
    }

    public void Run() {
      var env = new Simulation();
      // Exponential distribution with a mean of 5
      env.Process(CustomerArrival(env, EXP(TimeSpan.FromMinutes(5))));
      env.Run(TimeSpan.FromHours(24));
    }
  }
}
```

#### Distributions of Ticks

Distributions of `TimeSpan` have a resolution of 100ns. If the clock has shorter ticks, use distributions of `SimDuration` instead. Their parameters are given in ticks and their samples are whole ticks:

```csharp
var env = new Simulation(TimeUnit.Picosecond);
env.Timeout(EXP(new SimDuration(250)));    // mean of 250ps
env.Timeout(POS(EXP(new SimDuration(5)))); // at least one tick
env.Timeout(TICKS(ERL(3, 0.02)));          // Erlang with a rate of 0.02 per tick
```

`UNIF`, `TRI`, `EXP`, `N`, `LNORM2`, `CAUCHY`, `POS`, and `NEG` accept `SimDuration`. `TICKS` rounds the samples of any other distribution of `double`. Alternatively, `env.TimeoutD` accepts distributions of `double` in units of the default step.

Samples may be rounded to 0 ticks, which is not changed by `Timeout`. Use `POS` to reject these samples.

The random number generators of Sim# create 2^32 different values. Thus, if a distribution covers more ticks than that, not every tick can be sampled.

### Models as Files

> This is a prototype, the project SimSharp.Models is not published yet and requires .NET 10.

A simple model can be described by data instead of code, so that it can be saved, loaded, and edited by other tools. `SimulationModel` is a graph of nodes, which entities follow from a source to an exit. It is saved as JSON:

```csharp
var model = SimulationModel.Load("Workshop.json");
var run = ModelRun.Create(model);
run.Run();
Console.WriteLine(run.TimeInSystem.Mean); // in the time unit of the model
```

The nodes are `source`, `machine`, `delay`, `seize`, `release`, `put`, `take`, `branch`, `repeat`, `split`, `join`, and `exit`. Machines may break down, and a repair may require a resource that is shared by several machines:

```json
{
  "type": "machine",
  "id": "mill",
  "processing": { "type": "triangular", "min": 4, "mode": 6, "max": 11 },
  "breakdown": {
    "timeToFailure": { "type": "exponential", "mean": 600 },
    "repairTime": { "type": "logNormal", "mean": 45, "standardDeviation": 30 },
    "repairedBy": "technician",
    "whenInterrupted": "resume"
  }
}
```

Entities can also hold a resource while they pass several nodes. They wait for one unit at a `seize` node and return it at a `release` node, or when they leave the model:

```json
{
  "type": "seize",
  "id": "waitForBench",
  "resource": "bench",
  "interruptsOthers": false,
  "patience": { "type": "normal", "mean": 60, "standardDeviation": 10 }
}
```

* Entities with a smaller `priority`, which is a setting of their source, are served first. With `interruptsOthers`, they also take the resource from less important entities. Those wait until they have it again. Whether their work then continues or starts again is `whenInterrupted` of the node where they obtained the resource.
* Machines and `seize` nodes can have a `patience`. Entities that have to wait for longer give up. They leave the model and are not included in `TimeInSystem`, unless there is another connection for them, see below.
* Repairs come before all entities that wait for the same resource. If `interruptsOthers` is set in the `breakdown`, they also take it from an entity. Without this, a machine is never repaired if the entity in it holds the only technician.

A `storage` contains items that entities add at a `put` node and take at a `take` node, e.g., the wheels for a bicycle. The items have no properties, only their number matters. The storage may have a `capacity`, and `initial` items at the beginning:

```json
"storages": [{ "id": "wheels", "capacity": 30, "initial": 10 }],
"nodes": [
  { "type": "put", "id": "store", "storage": "wheels", "count": 1, "whenFull": "giveUp" },
  { "type": "take", "id": "getWheels", "storage": "wheels", "count": 2 }
]
```

* If there is no space, entities wait at a `put` node, or give up immediately with `"whenFull": "giveUp"`. At a `take` node they wait until they have all items. It can have a `patience`, too.
* A machine with a `batchSize` processes several entities together. They wait until the batch is complete, or for `maxBatchWait` at most since the first one has arrived. Entities of a batch cannot give up.
* A `repeat` node sends entities back until they have been there for a number of `times`, or for a random number between `times` and `maxTimes`. It belongs after the steps that are repeated.
* A `split` node divides an entity into parts, one for each connection, that move on at the same time. All of them have to end at the same `join` node, from where the entity continues. It keeps its resources in the meantime, but the parts cannot release them. If a part gives up and has no other way, only this part ends.

Usually, a node has a single connection to the next one. A second one with a `role` tells where entities go in a special case: `again` is the way back from a `repeat` node, and `gaveUp` is for those that give up at a machine, `seize`, `take`, or `put` node:

```json
"connections": [
  { "from": "store", "to": "stored" },
  { "from": "store", "to": "sold", "role": "gaveUp" }
]
```

Entities do not have to reach an exit if they use a storage on their way. In this way, vehicles or a supplier can circulate forever.

The positions of the elements are saved in `layout` and do not affect the simulation. A model may be incomplete while it is edited: `ModelValidator.Validate` returns all problems with the id of the element, and `ModelRun.Create` throws a `ModelValidationException` if there are any.

These are complete models, most of them describe the same system as one of the samples below. The results are similar, but not identical:

* [Workshop](../src/Samples/Models/Workshop.json): breakdowns, a shared technician, and rework
* [BankRenege](../src/Samples/Models/BankRenege.json): patience
* [KanbanControl](../src/Samples/Models/KanbanControl.json): a limited number of kanbans
* [SimpleShop](../src/Samples/Models/SimpleShop.json): machines that are blocked until the next step is available
* [RepairShop](../src/Samples/Models/RepairShop.json): two resources at the same time, and urgent repairs that interrupt others. In contrast to the sample, urgent devices also obtain a bench first
* [MachineShop](../src/Samples/Models/MachineShop.json): repairs that interrupt the other jobs of the repairman
* [BicycleFactory](../src/Samples/Models/BicycleFactory.json): batches, a storage, and two steps at the same time
* [ForkliftTransport](../src/Samples/Models/ForkliftTransport.json): two storages and vehicles that circulate. Driving is a delay, their positions are not displayed
* [SemiconductorLine](../src/Samples/Models/SemiconductorLine.json): four rounds through the same machines, and batches that are interrupted by breakdowns
* [ContainerPort](../src/Samples/Models/ContainerPort.json): a storage, a random number of rounds, and steps at the same time. In contrast to the sample, each crane can work at any berth

There is always enough material in the shops. It is created faster than it is processed, so the queue in front of the first step grows all the time and `WIP` and `TimeInSystem` are not meaningful.

#### Editing and Playing a Model

SimSharp.Studio is an editor for these files that runs in the browser. It is only available on the same computer:

```
dotnet run --project src/SimSharp.Studio -- --model Workshop.json
```

Then open http://localhost:5180, or choose another port with `--port`. Without `--model`, an example is displayed.

* Drag elements from the list on the left onto the canvas. To connect them, drag from the circle of an element to the next one. Drag from a resource to a machine that it should repair, or to a *Seize* or *Release* element that should use it. In the same way, connect a storage with *Put* and *Take* elements.
* Draw a second connection from a *Repeat* element, or from an element where entities can give up. Select a connection to change when entities follow it.
* The settings of the selected element or connection are on the right. If nothing is selected, these are the settings of the model and the run. `Delete` removes the selection, `Ctrl+Z` undoes a change.
* Drag the background to move the view and use the mouse wheel to zoom.
* Everything that prevents a simulation is listed on the right and marked on the canvas. Incomplete models can be saved as well.
* *Save* writes the file that was given by `--model`, which does not have to exist before. Files that were opened on the page can only be downloaded. Comments in a file are lost.

*Run* plays the model in the same drawing. It can be paused, continued until the next change, and played at different speeds. The time either passes steadily, or the periods in which nothing changes are skipped.

*Fast-forward* runs the model as fast as possible, either from the beginning or from the current time. Only the results are updated in the meantime, the drawing follows when the run is paused or finished.

The results are displayed below the drawing and updated while the model plays: how many entities were completed or gave up and how long they took, how much machines, resources and storages are used, and how long entities wait for them. They start after the warm-up. Click on a name to select the element.

The settings can also be changed while the model plays or is paused, e.g., to see what a second technician would do. The run continues with them immediately, and *Restart* uses them from the beginning. The results of a run include the time before a change, so restart it to compare settings:

* What has already begun keeps its duration, e.g., an entity that is processed. The time until the next arrival or breakdown starts again if its distribution is changed.
* If a capacity is reduced, nobody is interrupted and no items are removed. For some time, there may be more in use than available.
* If the size of the batches is changed, entities that already wait for further ones still form a batch of the previous size.
* If a setting is not valid, the run continues with the previous ones until it is corrected.
* Elements and connections, the resource or storage that an element uses, whether a machine processes batches, the time unit, the warm-up and the seed can only be changed after going *Back to editing*. Changes that were made during the run remain, and can be undone there.

To play a model in another application, use `LiveRun`, which simulates in slices and returns the states that have changed. The results do not depend on how a run is divided:

```csharp
var live = new LiveRun(model);
foreach (var state in live.AdvanceTo(60)) // or Step() until the next change
  Console.WriteLine($"{state.Time}: {state.Active} active and {state.Waiting} waiting at {state.Id}");
```

`ModelRun.GetResults` returns the statistics between the end of the warm-up and the current time, e.g., `live.Run.GetResults().Machines[0].Utilization.Mean`. `ChangeSettings` of `LiveRun` and `ModelRun` continues with the settings of a changed model.

### Samples

Processes that interact with common resources may create highly dynamic behavior which may not be analytically tractable and thus have to be simulated. Sim# includes a number of samples that, while being easy to understand and simple, show how to model certain processes such as preemption, interruption, handover of resource requests and more. A short summary of the provided samples together with the highlights are given in the following:

##### [BankRenege](../src/Samples/BankRenege.cs)

- Timeout when waiting for a resource
- Track and print statistics

The bank renege sample uses a single shared resource (bank teller) that customers queue for. There is a single queue and each customer has a certain patience for waiting in the queue. When the patience has run out, the customer will leave the queue without doing business. The queue is not explicitly added to the model, but is part of the Resource that models the bank teller. This resource can automatically track statistics on the queue's length and waiting time.

##### [DispatchWarehouse](../src/Samples/DispatchWarehouse.cs)

- Queueing policies and filters of a Store&lt;T&gt;
- Comparison of several scenarios

Orders with a due date wait in a store until they are picked. The sample processes the same orders with every `QueuePolicy`. The average waiting time does not depend on the policy, but the longest waiting time and the number of late orders do. Idle pickers wait in the store as well, and experienced pickers obtain the next order before temporary staff. In a second scenario, temporary staff uses a filter, because they are not allowed to pick express orders. The replay shows the first hours of this scenario with the policy `Priority`.

##### [GasStationRefueling](../src/Samples/GasStationRefueling.cs)

- Combination of discrete (fuel pump) and continuous resource (tank)
- Use of *When*-events to react to resupply of the tank

The gas station refueling sample uses both a discrete (fuel pump) and a continuous (tank) resource. Cars are queuing at the fuel pump and consume gasoline from the tank. When the tank runs below a certain threshold a truck is dispatched to refill it. *When*-events of resources were introduced as part of the Sim# 3.1 release (they are ported from the [desmod](https://desmod.readthedocs.io/en/latest/) package - an extension of SimPy). Note that the Sim# is a discrete event simulation kernel, thus there cannot be a continuous drain from the tank.

##### [ForkliftTransport](../src/Samples/ForkliftTransport.cs)

- Resources: Store&lt;T&gt;, Resource
- Positions that change continuously

This model describes forklifts that transport pallets between two racks and share a charger. It shows how to describe movements and how to create an animated replay.

##### [KanbanControl](../src/Samples/KanbanControl.cs)

- Usage of Monitors to track variables in user code

The kanban control sample shows how a simple production system that uses kanban can be modeled. It shows how to use monitors to track a variable of interest (the number of kanbans in stock over time).

##### [MachineShop](../src/Samples/MachineShop.cs) and [MachineShopSpecialist](../src/Samples/MachineShopSpecialist.cs)

- Interrupting other processes
- Usage of PreemptiveResource and ResourcePool

In this model a production system with machine break-downs is described. In the event of a break-down the current job is interrupted and suspended until a repairman has been dispatched to fix it. The -Specialist model additionally shows how to use the ResourcePool to model repairman with different characteristics.

##### [MM1Queueing](../src/Samples/MM1Queueing.cs)

- Comparison of analytic with simulated results
- Tracking of statistics
- Reports

The "Hello World" of simulation models. It shows how to perform repetitions and track statistical properties. It also prints the analytical properties of this system - which are known in this case.

##### [ProcessCommunication](../src/Samples/ProcessCommunication.cs)

- Interaction between processes
- Store&lt;T&gt; resource

This model describes a simple producer-consumer situation. It shows how processes may interact with each other using a Store&lt;T&gt; resource.

##### [SimpleShop](../src/Samples/SimpleShop.cs) and [SteelFactory](../src/Samples/SteelFactory.cs)

* Acquiring and releasing a resource in separate processes

These model describe a two-step production. The first step may be blocked by the second. The models should show how one process may obtain a resource, but another processes releases that resource.

##### [RepairShopFlow](../src/Samples/RepairShopFlow.cs)

* Usage of a flow instead of handwritten processes
* Preemption of resources that are attached to an entity
* Repeating steps and leaving early

In this model devices are repaired by technicians and occupy a workbench in the meantime. Urgent repairs interrupt others, which are continued later. Some repairs have to be repeated and some customers leave because they have to wait for too long.

##### [BicycleFactoryFlow](../src/Samples/BicycleFactoryFlow.cs)

* Batches, parallel steps, and assembly with a flow

In this model painted frames are dried in batches and assembled with wheels, which are produced separately. The inspection and the preparation of the documents happen at the same time.

##### [SemiconductorLineFlow](../src/Samples/SemiconductorLineFlow.cs)

* Breakdowns that are modeled as a flow and interrupt the entities at a tool
* Repeated visits, rework, batches, and priorities
* Comparison of scenarios with several repetitions

In this model lots of wafers visit the same tools once for each layer. The tools break down and share a few technicians. The exposure of a lot continues after the repair, while etching and oxidation have to start again. It compares the effect of additional tools with that of another technician. As every tool also has to be repaired, one at the wrong place can even make the line slower. The replay shows the first two weeks of the line without additional tools or technicians.

##### [ContainerPortFlow](../src/Samples/ContainerPortFlow.cs)

* Animated replay of a flow, including movements and breakdowns
* Several resources that are attached at the same time and individual resources of a *ResourcePool*
* Parallel steps, time limits, and a store with a limited capacity between two flows

In this model ships are towed to a berth, where a crane unloads their containers while some of them are refueled. Trucks carry the containers away. When a crane breaks down, the ship has to stay at its berth and others have to wait. Ships that would have to wait for too long use a different port. It shows how much delay a single unreliable crane causes, and compares faster repairs with a better crane. The replay shows the first two days with the unreliable crane.

##### [WorkshopModel](../src/Samples/WorkshopModel.cs)

* Loading a model from a [file](../src/Samples/Models/Workshop.json)

In this model parts are milled and polished, and some have to be polished again. The machines break down and share one technician.

##### [PseudoRealtimeSample](../src/Samples/PseudoRealtimeSample.cs)

* Running a process that awaits some timeout in realtime

This model describes a single process that will define a timeout which is awaited in realtime.

## Monitoring

Monitoring has been introduced with Sim# 3.2. Instead of following the SimPy approach which is difficult to translate to .NET. The implementation in Sim# is more akin to [Salabim](https://www.salabim.org).

There are two different kinds of monitors:

1. *SampleMonitor* - is used when the distribution of a variable is characterized by independent samples. For instance, the lead time of a process is such a variable. For each process there is an individual lead time which together form some kind of distribution.
2. *TimeSeriesMonitor* - is used when the variable is a time series, that is, when a variable may change its state over time. For instance, the utilization of a resource may change over time and a weighted average with respect to the duration of each level is required.

Each resource class defines certain variables and the respective type of monitor for that variable. By default no monitoring is tacking place, but such variables may be assigned a monitor and subsequently this will be tracked. In the following snippet a server is created where its *utilization* and the *waiting time* in the queue are tracked:

```c#
var env = new Simulation();
var server = new Resource(env, capacity: 5) {
  Utilization = new TimeSeriesMonitor(env),
  WaitingTime = new SampleMonitor()
};
```

Monitors may be created with ```collect: true```. This means the monitor will keep the datapoints and thus can compute median, percentiles, and print a histogram of the data. By default collect is false, which still allows computing min, max, mean, standard deviation, count, and sum and in a memory efficient way.

As has been mentioned above, the KanbanControl sample shows how to use monitors in the code that describes the model in order to track own variables of interest.

### Reports

A report may be defined that summarizes many monitors and prints the selected statistical properties in one line. A report may be directed to a different file and may be performed only at the end, for every update to the statistic or periodically. This enables a quick way to follow some basic statistics in the execution of a model.

Examples of how to use reports are present in the [MM1Queueing](../src/Samples/MM1Queueing.cs) sample:

```c#
var report = Report.CreateBuilder(env)
  .Add("Utilization", utilization, Report.Measures.Mean | Report.Measures.StdDev)
  .Add("WIP", wip, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
  .Add("Leadtime", leadtime, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
  .Add("WaitingTime", waitingtime, Report.Measures.Min | Report.Measures.Mean | Report.Measures.Max)
  .SetOutput(env.Logger) // use a "new StreamWriter("report.csv")" to direct to a file
  .SetSeparator("\t")
  .SetPeriodicUpdate(TimeSpan.FromDays(7), withHeaders: true)
  .Build();
```

### Recording and Replay

The project `SimSharp.Visualization` is a prototype that records the state of resources over time and replays it in the browser. It can be paused, stepped and played from any point. All resources, containers and stores are supported. The processes do not need to know about the recorder, but should be given a name:

```c#
env.Process(Car(env, pumps)).Name = "Car 1";

var recorder = new Recorder(env);
recorder.Track("Pumps", pumps);
env.Run(TimeSpan.FromHours(8));
recorder.SaveHtml("replay.html");
```

Items of a store and resources of a `ResourcePool` are described by their `ToString` method. A different description can be given, e.g., `recorder.Track("Orders", store, x => ((Order)x).Id)`.

Monitors and any other values of the model can be recorded as well:

```c#
recorder.Track("Temperature", () => furnace.Temperature);
recorder.Track("Stock", stockMonitor);
```

Such a value is read whenever the clock is about to advance and only recorded if it has changed. For a position that changes continuously, use the type `Movement`. The model only needs to change it when a movement starts and the replay calculates the positions in between:

```c#
crane.Position = crane.Position.MoveTo(x, y, env.NowT, env.NowT + duration);
```

Properties may also belong to the processes and items that are displayed. If a process represents an object of the model, assign that object to its `Subject`:

```c#
env.Process(Drive(car)).Subject = car;

recorder.Describe<Car>(x => x.FuelLevel, "Fuel"); // before the first call of Track
```

These properties are also read whenever the clock is about to advance, which is slow if thousands of entities are displayed. In that case, implement `INotifyPropertyChanged` and use `DescribeObservable` instead of `Describe`. The properties are then only read after the object has raised `PropertyChanged`. Changes that are not announced will be missing.

The [CommunityToolkit.Mvvm](https://www.nuget.org/packages/CommunityToolkit.Mvvm) package can generate the code that raises the event. It does not depend on a user interface and is not required by Sim#:

```c#
public partial class Car : ObservableObject {
  [ObservableProperty]
  public partial double FuelLevel { get; set; }
}

recorder.DescribeObservable<Car>(x => x.FuelLevel, "Fuel");
```

This requires C# 14, which is the default for .NET 10. For older targets, set `LangVersion` in the project file.

#### Animation

By default, the replay lists the contents of the tracks. A `Scene` describes a drawing in which they are displayed. The model does not need to know about it:

```c#
var pumpsTrack = recorder.Track("Pumps", pumps);
var tankTrack = recorder.Track("Tank", tank);
var truckTrack = recorder.Track("Truck", () => truck.Position); // a Movement
var car = Shape.Symbol("\U0001F697", 40);

var scene = new Scene(width: 600, height: 300)
  .Text(40, 40, "Gas station")
  .Entities(pumpsTrack, StateList.Waiting, x: 200, y: 100, dx: -60, shape: car)
  .Entities(pumpsTrack, StateList.Active, x: 320, y: 100, dx: 0, dy: 80, shape: car)
  .Level(tankTrack, x: 480, y: 60, width: 60, height: 150)
  .Moving(truckTrack, Shape.Rectangle(80, 30), originX: 50, originY: 250, scale: 10);
recorder.SaveHtml("replay.html", "Gas station", scene);
```

An entity slides to its new place when it moves from one list to another. This only takes place in the replay and does not take any simulation time. If the duration matters, use a `Movement`. With `MovingEntities`, processes and items are displayed at a position that is one of their described properties.

A shape can also depend on a value, e.g., to display whether a machine is broken:

```c#
var isBroken = recorder.Track("Machine 1", () => machine.Broken);
scene.Draw(isBroken, value => Shape.Rectangle(100, 40, value ? "tomato" : "mediumseagreen"), x: 90, y: 50);
```

Most of the [samples](../src/Samples) have a scene. Run them with `--replay <folder>` to create their replays. Those that simulate a long time only record the beginning.

#### Charts and Tables

A `Dashboard` adds charts and statistics to the replay. They follow the current time of the replay, and a click in a chart jumps to that time:

```c#
var queue = recorder.Track("Queue length", counter.QueueLength); // a TimeSeriesMonitor
var waiting = recorder.Track("Waiting time", counter.WaitingTime); // a SampleMonitor

var dashboard = new Dashboard()
  .Line("Waiting customers", queue)
  .Line("Waiting time in minutes", waiting)
  .Table("Statistics", queue, waiting);
recorder.SaveHtml("replay.html", "Bank", scene, dashboard);
```

Any track with numbers can be used, a monitor is not necessary. For a resource it is the usage, for a container the level, and for a store the number of items. The statistics are calculated from the recording. They are the same as those of the monitors if the whole time is recorded, except that minimum and maximum do not include values that were replaced at the same time. The dashboard is optional, as is the scene. The samples [BankRenege](../src/Samples/BankRenege.cs), [GasStationRefueling](../src/Samples/GasStationRefueling.cs), [KanbanControl](../src/Samples/KanbanControl.cs), and [MM1Queueing](../src/Samples/MM1Queueing.cs) have one.

#### Observing the State

The recorder uses the state that is described by the interface `IObservableState`. Its event `Changed` tells what joined or left a list, e.g., the waiting requests. The interfaces `IObservableResource` and `IObservableStore` also provide the current lists, e.g., `WaitingRequests`. You can use these for a different visualization. In contrast to `WhenChange()`, the event `Changed` is a normal .NET event that does not add events to the simulation. The event `Simulation.ClockAdvancing` is raised before the time changes. If you derive from a resource and change its lists on your own, you have to call `OnChanged`.

## Upgrading from 3.4

Most models that only use the simulation do not need to be adapted. The new clock does not change the results as long as the simulation is created without a tick size. Adding one may change them, because delays given as `double` are rounded differently. However, some bugs were fixed that affected the results. The most important changes are listed below.

### Changed Results

`ErlangTime`, i.e., `ERL(int, TimeSpan)`, now takes the mean of each phase. Previously, it used the seconds of the `TimeSpan` as a rate, so that `ERL(3, TimeSpan.FromMinutes(5))` had a mean of 0.01 seconds instead of 15 minutes. **Models that use it will produce different results.** To keep the previous behavior, replace a `TimeSpan` of `x` seconds by one of `1 / x` seconds. The property `Lambda` was renamed to `PhaseMean`. `Erlang`, i.e., `ERL(int, double)`, still takes a rate.

`Reset(int)` now keeps the random number generator that was given to the simulation and calls its `Reinitialise` method. Previously, it was replaced by a `PcgRandom`. This only makes a difference if you use a different generator, or the obsolete class `Environment`. Note that the seed also affects other code that shares the same generator, e.g., another simulation.

Models may also produce different results if they

* use `Triangular` or `TriangularTime` without a mode and with a lower bound other than 0. The mode is now the center of the interval.
* call the static methods `LogNormal.Sample` or `LogNormalTime.Sample` with a mean and standard deviation. These returned normally distributed values.
* choose elements without repetition, e.g., with `RandChoiceNoRepetition`. The first elements were always chosen.
* have more than 1024 pending events. Events with the same time and priority could be processed in the wrong order.
* interrupt a process several times at the same time, or before it has started. A process now always starts normally and is interrupted at its first `yield`. Call `HandleFault` after it instead of before.
* handle a fault and then yield an event that has already been processed. The process now continues with the outcome of that event. Previously, the same fault was delivered again.
* use `Preempted.UsageSince`. This is now the time at which the resource was granted instead of requested.
* read the `Mean` or `StdDev` of `UniformDiscrete`, or the `StdDev` of `Exponential` or `ExponentialTime`. The samples were not affected.

The statistics of monitors may differ as well:

* The histogram of a `SampleMonitor` counts values that are equal to the upper bound of a bin in that bin. They were counted in the next one.
* The histogram of a `TimeSeriesMonitor` uses `maxBins` to calculate the width of the bins. It was always 1/20 of the range.
* A `TimeSeriesMonitor` that is created without an initial value ignores the time before the first one.
* The median and percentiles of a `TimeSeriesMonitor` include the time since the last change.
* The `InterruptTime` of a `PreemptiveResource` is the time that the preempted request had been using the resource. It was usually 0.
* `GetPercentile(0)` of a `SampleMonitor` returns the minimum. It was the average of the two smallest samples.

### Changed Code

The properties `Simulation.ProcessedEvents` and `SampleMonitor.Count` are of type `long` now, because an `int` overflows in long simulations. Code that assigns them to an `int` needs to be changed.

`Step()` throws an `EmptyScheduleException` if no events are scheduled. Previously, this was a `NullReferenceException`.

Code that extends Sim# may need to be adapted:

| Sim# 3.4 | Now |
|---|---|
| Override `Now`, or set it in a derived simulation | Use `NowT` |
| Override `Peek()` | Override `PeekT()` |
| Override `Run(DateTime)` or `Run(TimeSpan)` | Override `Run(SimTime)` or `Run(SimDuration)` |
| Override `Schedule(TimeSpan, Event, int)` | Override `Schedule(SimDuration, Event, int)` |
| `DoSchedule` and `ScheduleStopEvent` with a `DateTime` | Use a `SimTime` |
| `EventQueue` and `EventQueueNode` with `DateTime` priorities | Use `SimTime` priorities |
| `new Preempted(by, usageSince)` | `new Preempted(environment, by, usageSince)` with a `SimTime` |
| `StoreItem.AdmissionDate` | `StoreItem.AdmissionTime`, which is a `SimTime` |
| `_rtDelayCtrl` of `PseudoRealtimeSimulation` | Is `null` if there is no delay, only use it while holding `_locker` |

In addition, a delay that ends after the year 9999 is now accepted. An exception is only thrown when the date is read, e.g., by `Now`.
