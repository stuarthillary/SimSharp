#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using SimSharp.Visualization;
using Xunit;

namespace SimSharp.Tests {
  public class RecorderTest {
    private static IEnumerable<Event> Use(Simulation env, Resource resource, double arrival, double duration) {
      yield return env.TimeoutD(arrival);
      using (var req = resource.Request()) {
        yield return req;
        yield return env.TimeoutD(duration);
      }
    }

    private static IEnumerable<Event> Renege(Simulation env, Resource resource, double arrival, double patience) {
      yield return env.TimeoutD(arrival);
      using (var req = resource.Request())
        yield return req | env.TimeoutD(patience);
    }

    // The contents of all lists whenever something has changed
    private static string[] Describe(Simulation env, StateTrack track) {
      return GetTimes(track).Select(t => env.ToDouble(t - SimTime.Zero) + ": " + Labels(track, StateList.Active, t)
        + " | " + Labels(track, StateList.Waiting, t) + " | " + Labels(track, StateList.WaitingToPut, t)).ToArray();
    }

    private static IEnumerable<SimTime> GetTimes(StateTrack track) {
      return track.Stays.Select(x => x.From).Concat(track.Stays.Where(x => x.To.HasValue).Select(x => x.To.Value)).Distinct().OrderBy(x => x);
    }

    private static string Labels(StateTrack track, StateList list, SimTime time) => string.Join(",", track.GetEntities(list, time).Select(x => x.Label));

    private static SimTime Minute(Simulation env, double minute) => SimTime.Zero + env.ToDuration(minute);

    [Fact]
    public void ResourceTrackContainsWhoUsesAndWaits() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var res = new Resource(env);
      env.Process(Use(env, res, 1, 5)).Name = "A";
      env.Process(Use(env, res, 2, 5)).Name = "B";
      env.Process(Renege(env, res, 3, 1)).Name = "C";
      var track = new Recorder(env).Track("res", res);
      env.Run();
      Assert.Equal(new[] { "1: A |  | ", "2: A | B | ", "3: A | B,C | ", "4: A | B | ", "6: B |  | ", "11:  |  | " },
        Describe(env, track));
      // it is the same entity while it waits and while it uses the resource
      Assert.Same(track.GetEntities(StateList.Waiting, Minute(env, 2))[0], track.GetEntities(StateList.Active, Minute(env, 6))[0]);
    }

    [Fact]
    public void ContainerTrackContainsLevelAndWaiting() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var tank = new Container(env, capacity: 10, initial: 5);
      IEnumerable<Event> Get(double arrival, double amount) {
        yield return env.TimeoutD(arrival);
        yield return tank.Get(amount);
      }
      IEnumerable<Event> Put(double arrival, double amount) {
        yield return env.TimeoutD(arrival);
        yield return tank.Put(amount);
      }
      env.Process(Get(1, 8)).Name = "G";
      env.Process(Put(2, 4)).Name = "P";
      env.Process(Put(3, 10)).Name = "Q";
      env.Process(Get(4, 1)).Name = "H";
      var track = new Recorder(env).Track("tank", tank);
      env.Run();
      Assert.Equal(new[] { "1:  | G | ", "2:  |  | ", "3:  |  | Q", "4:  |  | " }, Describe(env, track));
      Assert.Equal(new[] { (0.0, 5.0), (2, 1), (4, 10) }, track.Level.Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
    }

    private static IEnumerable<Event> At(Simulation env, double time, Action action) {
      yield return env.TimeoutD(time);
      action();
    }

    [Fact]
    public void PriorityResourceListsRequestsInTheOrderOfService() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var res = new PriorityResource(env);
      var served = new List<string>();
      IEnumerable<Event> User(string name, double priority) {
        using (var req = res.Request(priority)) {
          yield return req;
          served.Add(name);
          yield return env.TimeoutD(1);
        }
      }
      var priorities = new[] { 0, 5, 3, 4, 1, 3, 2, 5, 1 };
      for (var i = 0; i < priorities.Length; i++) env.Process(User("P" + i, priorities[i])).Name = "P" + i;
      var track = new Recorder(env).Track("res", res);
      env.Run();
      Assert.Equal("P4,P8,P6,P2,P5,P3,P1,P7", Labels(track, StateList.Waiting, SimTime.Zero));
      Assert.Equal(served.Skip(1), track.GetEntities(StateList.Waiting, SimTime.Zero).Select(x => x.Label));
    }

    [Fact]
    public void PreemptiveResourceShowsPreemption() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var res = new PreemptiveResource(env);
      IEnumerable<Event> User(double arrival, double priority, bool preempt) {
        yield return env.TimeoutD(arrival);
        using (var req = res.Request(priority, preempt)) {
          yield return req;
          yield return env.TimeoutD(5);
          env.ActiveProcess.HandleFault();
        }
      }
      env.Process(User(1, 3, false)).Name = "Low";
      env.Process(User(2, 2, false)).Name = "Mid";
      env.Process(User(2, 2, true)).Name = "Mid preempt";
      env.Process(User(3, 1, true)).Name = "High";
      var track = new Recorder(env).Track("res", res);
      env.Run();
      Assert.Equal(new[] { "1: Low |  | ", "2: Mid preempt | Mid | ", "3: High | Mid | ", "8: Mid |  | ", "13:  |  | " },
        Describe(env, track));
    }

    [Fact]
    public void ResourcePoolShowsWhoUsesWhichResource() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      object jack = new object(), john = new object();
      var pool = new ResourcePool(env, new[] { jack, john });
      IEnumerable<Event> User(double arrival, object resource) {
        yield return env.TimeoutD(arrival);
        using (var req = pool.Request(x => x == resource)) {
          yield return req;
          yield return env.TimeoutD(3);
        }
      }
      env.Process(User(1, john)).Name = "A";
      env.Process(User(2, john)).Name = "B";
      env.Process(User(3, jack)).Name = "C";
      var track = new Recorder(env).Track("pool", pool, x => x == jack ? "Jack" : "John");
      env.Run();
      Assert.Equal(TrackKind.ResourcePool, track.Kind);
      Assert.Equal(new[] { " |  | Jack,John | ", "A | John | Jack | ", "A | John | Jack | B", "A,C | John,Jack |  | B", "B,C | John,Jack |  | ", "B | John | Jack | ", " |  | Jack,John | " },
        GetTimes(track).Select(t => {
          var active = track.Stays.Where(x => x.List == StateList.Active && x.Contains(t)).OrderBy(x => x.Entity.Label).ToList();
          return string.Join(",", active.Select(x => x.Entity.Label)) + " | " + string.Join(",", active.Select(x => x.Assigned.Label))
            + " | " + Labels(track, StateList.Items, t) + " | " + Labels(track, StateList.Waiting, t);
        }));
    }

    [Fact]
    public void ResourcePoolDoesNotListCanceledRequests() {
      var env = new Simulation();
      var pool = new ResourcePool(env, new object[] { "x" });
      var first = pool.Request();
      var second = pool.Request();
      pool.Release(second);
      Assert.Equal(new[] { first }, pool.ActiveRequests);
      Assert.Empty(pool.WaitingRequests);
      pool.Release(first);
      pool.Release(first);
      Assert.Empty(pool.ActiveRequests);
      Assert.Equal(new object[] { "x" }, pool.AvailableResources);
    }

    [Theory]
    [InlineData("Store", "c,a,b")]
    [InlineData("FilterStore", "c,a,b")]
    [InlineData("PriorityStore", "a,b,c")]
    [InlineData("Stack", "b,a,c")]
    [InlineData("Store<T> Fifo", "c,a,b")]
    [InlineData("Store<T> Lifo", "b,a,c")]
    [InlineData("Store<T> Priority", "a,b,c")]
    [InlineData("Store<T> Random", "b,c,a")]
    public void StoresListItemsInTheOrderOfRemoval(string type, string expected) {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      IObservableStore store;
      Action<string> put;
      Func<StoreGet> get;
      switch (type) {
        case "Store": var s = new Store(env, 3); store = s; put = x => s.Put(x); get = s.Get; break;
        case "FilterStore": var f = new FilterStore(env, 3); store = f; put = x => f.Put(x); get = () => f.Get(); break;
        case "PriorityStore": var p = new PriorityStore(env, 3); store = p; put = x => p.Put(x, x[0]); get = p.Get; break;
        case "Store<T> Fifo":
        case "Store<T> Lifo":
        case "Store<T> Priority":
        case "Store<T> Random":
          var policy = (QueuePolicy)Enum.Parse(typeof(QueuePolicy), type.Split(' ')[1]);
          var q = new Store<string>(env, 3, policy, random: new FixedRandom(0.5, 0.9, 0.1, 0.0)); store = q; put = x => q.Put(x, x[0]); get = () => q.Get(); break;
        default: var t = new Stack(env, 3); store = t; put = x => t.Put(x); get = t.Get; break;
      }
      var got = new List<object>();
      IEnumerable<Event> Getter() {
        for (var i = 0; i < 3; i++) {
          var g = get();
          yield return g;
          got.Add(g.Value);
        }
      }
      var track = new Recorder(env).Track("store", store);
      env.Process(At(env, 1, () => { put("c"); put("a"); put("b"); }));
      env.Process(At(env, 2, () => put("d"))).Name = "Putter";
      env.Run(TimeSpan.FromMinutes(3));
      Assert.Equal(new[] { "", expected, expected }, new[] { 0, 1, 2 }.Select(x => Labels(track, StateList.Items, Minute(env, x))));
      Assert.Equal(expected, string.Join(",", store.StoredItems));
      Assert.Equal("Putter", Labels(track, StateList.WaitingToPut, Minute(env, 2)));
      // recording may also start later
      Assert.Equal(expected, Labels(new Recorder(env).Track("store", store), StateList.Items, env.NowT));

      // the first item is the next one to be removed
      env.Process(Getter());
      env.Run(TimeSpan.FromMinutes(1));
      Assert.Equal(expected.Split(',')[0], got[0]);
      Assert.Equal("", Labels(track, StateList.WaitingToPut, env.NowT));
    }

    [Fact]
    public void StoreShowsWaitingGets() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var store = new Store(env);
      IEnumerable<Event> Getter() { yield return store.Get(); }
      env.Process(Getter()).Name = "Getter";
      env.Process(At(env, 1, () => store.Put("x")));
      var track = new Recorder(env).Track("store", store);
      env.Run();
      Assert.Equal(new[] { "0:  | Getter | ", "1:  |  | " }, Describe(env, track));
    }

    [Fact]
    public void RecordingMayStartWhileRequestsAreWaiting() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var res = new PreemptiveResource(env);
      void Request(string name, double priority, bool preempt) => env.Process(At(env, 0, () => res.Request(priority, preempt))).Name = name;
      Request("User", 0, false);
      Request("B", 2, false);
      Request("A", 1, false);
      env.Run(TimeSpan.FromMinutes(1));
      var track = new Recorder(env).Track("res", res);
      Request("C", 2, true);
      Request("D", 1, false);
      env.Run(TimeSpan.FromMinutes(1));
      Assert.Equal("A,D,B,C", Labels(track, StateList.Waiting, env.NowT));
      Assert.Equal(res.WaitingRequests.Select(x => x.Owner.Name), track.GetEntities(StateList.Waiting, env.NowT).Select(x => x.Label));
    }

    [Fact]
    public void IdenticalItemsAreDistinguished() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var store = new Store(env);
      var item = new object();
      var track = new Recorder(env).Track("store", store, _ => "x");
      env.Process(At(env, 1, () => store.Put(item)));
      env.Process(At(env, 2, () => store.Put(item)));
      env.Process(At(env, 5, () => store.Get()));
      env.Run(TimeSpan.FromMinutes(6));
      Assert.Equal(new[] { (Minute(env, 1), (SimTime?)Minute(env, 5)), (Minute(env, 2), null) }, track.Stays.Select(x => (x.From, x.To)));
    }

    [Theory]
    [InlineData(typeof(Simulation))]
    [InlineData(typeof(ThreadSafeSimulation))]
    [InlineData(typeof(PseudoRealtimeSimulation))]
    public void ValuesAreRecordedWhenTheyChange(Type type) {
      var env = (Simulation)Activator.CreateInstance(type, (TimeSpan?)TimeSpan.FromMilliseconds(1));
      var value = 1;
      var recorder = new Recorder(env);
      var track = recorder.Track("value", () => value);
      env.Process(At(env, 5, () => { value = 7; value = 2; })); // only the last value at a time is of interest
      env.Process(At(env, 10, () => { }));
      env.Process(At(env, 15, () => value = 3));
      env.Run();
      Assert.Equal(new[] { (0.0, 1), (5, 2), (15, 3) }, track.Series.Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
    }

    [Fact]
    public void MonitorIsRecorded() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var monitor = new TimeSeriesMonitor(env);
      var track = new Recorder(env).Track("monitor", monitor);
      env.Process(At(env, 2, () => monitor.Increase()));
      env.Process(At(env, 3, () => monitor.UpdateTo(5)));
      env.Run();
      Assert.Equal(new[] { (2.0, 1.0), (3, 5) }, track.Series.Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
    }

    private class Car {
      public double Fuel;
      public override string ToString() => "Car";
    }

    [Fact]
    public void PropertiesOfEntitiesAreRecordedWhileTheyArePresent() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var res = new Resource(env);
      var store = new Store(env);
      var car = new Car { Fuel = 1 };
      var recorder = new Recorder(env);
      recorder.Describe<Car>(x => x.Fuel, "Fuel");
      var resTrack = recorder.Track("res", res);
      var storeTrack = recorder.Track("store", store);
      IEnumerable<Event> Drive() {
        yield return env.TimeoutD(1);
        using (var req = res.Request()) {
          yield return req;
          yield return env.TimeoutD(1);
          car.Fuel = 2;
          yield return env.TimeoutD(1);
        }
        car.Fuel = 3; // not part of any track
        yield return env.TimeoutD(1);
        car.Fuel = 4;
        yield return store.Put(car);
      }
      env.Process(Drive()).Subject = car;
      env.Run();
      var entity = resTrack.Stays.First().Entity;
      Assert.Equal("Car", entity.Label);
      Assert.Same(entity, storeTrack.GetEntities(StateList.Items, env.NowT).Single());
      Assert.Equal(new[] { (1.0, (object)1.0), (2, 2.0), (4, 4.0) }, entity.Properties["Fuel"].Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
      Assert.Throws<InvalidOperationException>(() => recorder.Describe<Car>(x => x.Fuel, "Other"));
    }

    private class ObservableCar : INotifyPropertyChanged {
      private double fuel;
      public double Fuel {
        get { Reads++; return fuel; }
        set { fuel = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Fuel))); }
      }
      public int Silent;
      public int Reads;
      public bool IsObserved => PropertyChanged != null;
      public event PropertyChangedEventHandler PropertyChanged;
    }

    [Fact]
    public void ObservablePropertiesAreOnlyReadAfterAChange() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var store = new Store(env);
      var car = new ObservableCar { Fuel = 1 };
      var recorder = new Recorder(env);
      recorder.DescribeObservable<ObservableCar>(x => x.Fuel, "Fuel");
      recorder.Describe<ObservableCar>(x => x.Silent, "Silent"); // may be combined
      var track = recorder.Track("store", store);
      IEnumerable<Event> Drive() {
        yield return env.TimeoutD(1);
        yield return store.Put(car);
        Assert.True(car.IsObserved);
        yield return env.TimeoutD(1);
        car.Silent = 1;
        yield return env.TimeoutD(1);
        car.Fuel = 9;
        car.Fuel = 2; // only the last value at a time is of interest
        yield return env.TimeoutD(1);
        yield return store.Get();
        Assert.False(car.IsObserved);
        car.Fuel = 3; // not part of any track
        yield return env.TimeoutD(1);
        car.Fuel = 4;
        yield return env.TimeoutD(1);
        yield return store.Put(car);
        yield return env.TimeoutD(1);
      }
      env.Process(Drive());
      env.Process(Enumerable.Range(0, 100).Select(_ => env.TimeoutD(0.1)));
      env.Run();
      IEnumerable<(double, object)> Points(string name) => track.Stays.First().Entity.Properties[name].Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value));
      Assert.Equal(new[] { (1.0, (object)1.0), (3, 2.0), (6, 4.0) }, Points("Fuel"));
      Assert.Equal(new[] { (1.0, (object)0), (2, 1) }, Points("Silent"));
      Assert.Equal(3, car.Reads);
      recorder.Dispose();
      Assert.False(car.IsObserved);
    }

    [Fact]
    public void GeneratedPropertiesAreRecorded() {
      var env = new Simulation(TimeSpan.FromMinutes(1));
      var truck = new GeneratedTruck { Fuel = 1 };
      var reads = 0;
      var recorder = new Recorder(env);
      recorder.DescribeObservable<GeneratedTruck>(x => { reads++; return x.Fuel; }, "Fuel");
      recorder.DescribeObservable<GeneratedTruck>(x => x.Range, "Range");
      var track = recorder.Track("store", new Store(env, new object[] { truck }));
      IEnumerable<Event> Drive() {
        yield return env.TimeoutD(1);
        truck.Fuel = 2;
        yield return env.TimeoutD(1);
        truck.Fuel = 2; // the same value is not announced
        yield return env.TimeoutD(1);
        truck.Fuel = 3;
        yield return env.TimeoutD(1);
      }
      env.Process(Drive());
      env.Run();
      IEnumerable<(double, object)> Points(string name) => track.Stays.Single().Entity.Properties[name].Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value));
      Assert.Equal(new[] { (0.0, (object)1.0), (1, 2.0), (3, 3.0) }, Points("Fuel"));
      Assert.Equal(new[] { (0.0, (object)10.0), (1, 20.0), (3, 30.0) }, Points("Range"));
      Assert.Equal(3, reads);
    }

    [Fact]
    public void MovementInterpolates() {
      SimTime T(long ticks) => new SimTime(ticks);
      var movement = Movement.At(1, 2).MoveTo(5, 10, T(100), T(200));
      Assert.Equal((1.0, 2.0), (movement.GetX(T(50)), movement.GetY(T(50))));
      Assert.Equal((2.0, 4.0), (movement.GetX(T(125)), movement.GetY(T(125))));
      Assert.Equal((5.0, 10.0), (movement.GetX(T(200)), movement.GetY(T(300))));
      // a movement may be interrupted by another one
      Assert.Equal(new Movement(3, 6, 0, 0, T(150), T(250)), movement.MoveTo(0, 0, T(150), T(250)));
      Assert.Throws<ArgumentException>(() => movement.MoveTo(0, 0, T(2), T(1)));
    }

    [Fact]
    public void ResetRequiresANewRecorder() {
      var env = new Simulation();
      var recorder = new Recorder(env);
      recorder.Track("value", () => 1);
      env.Run(TimeSpan.FromMinutes(1));
      env.Reset(1);
      Assert.Throws<InvalidOperationException>(() => recorder.Update());
      recorder.Dispose();
      env.Run(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public void RecorderDoesNotAffectTheSimulation() {
      long Run(bool record) {
        var env = new Simulation(TimeSpan.FromMinutes(1));
        var res = new Resource(env);
        for (var i = 0; i < 10; i++) env.Process(Use(env, res, i, 3));
        if (record) {
          var recorder = new Recorder(env);
          recorder.Track("res", res);
          recorder.Track("in use", () => res.InUse);
        }
        env.Run();
        return env.ProcessedEvents;
      }
      Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void DisposeStopsRecording() {
      var env = new Simulation();
      var res = new Resource(env, 2);
      var recorder = new Recorder(env);
      var track = recorder.Track("res", res);
      res.Request();
      Assert.Equal("#1", Assert.Single(track.Stays).Entity.Label);
      recorder.Dispose();
      res.Request();
      Assert.Single(track.Stays);
    }

    [Fact]
    public void TrackNamesAreUnique() {
      var env = new Simulation();
      var recorder = new Recorder(env);
      recorder.Track("x", new Resource(env));
      Assert.Throws<ArgumentException>(() => recorder.Track("x", new Container(env)));
    }

    [Fact]
    public void HtmlEscapesNames() {
      var env = new Simulation();
      var recorder = new Recorder(env);
      recorder.Track("</script>\"\\", new Container(env, double.PositiveInfinity));
      var writer = new StringWriter();
      recorder.WriteHtml(writer, "<b>");
      var html = writer.ToString();
      Assert.Contains("{\"title\":\"\\u003cb\\u003e\"", html);
      Assert.Contains("\"name\":\"\\u003c/script\\u003e\\\"\\\\\"", html);
      Assert.Contains("\"capacity\":null", html);
      Assert.DoesNotContain("/*RECORDING*/", html);
    }

    private static string GetHtml(Recorder recorder, Scene scene) {
      var writer = new StringWriter();
      recorder.WriteHtml(writer, "", scene);
      return writer.ToString();
    }

    [Fact]
    public void SceneRefersToTracks() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var recorder = new Recorder(env);
      var position = recorder.Track("position", () => Movement.At(1, 2));
      var load = recorder.Track("load", () => "x");
      var tank = recorder.Track("tank", new Container(env, 10));
      var scene = new Scene(100, 50.5)
        .Text(1, 2, "</script>")
        .Entities(tank, StateList.Waiting, 3, 4, dx: 0, dy: 5, max: 6)
        .Moving(position, Shape.Circle(4, "red", showLabel: false), 7, 8, 9, load)
        .Level(tank, 1, 1).Value(tank, 1, 1).MovingEntities("Position").Draw(Shape.Path("M0 0h1"), 1, 1);
      var html = GetHtml(recorder, scene);
      Assert.Contains("\"scene\":{\"width\":100,\"height\":50.5,\"elements\":[{\"type\":\"text\",\"x\":1,\"y\":2,\"text\":\"\\u003c/script\\u003e\",\"size\":16}", html);
      Assert.Contains("{\"type\":\"entities\",\"x\":3,\"y\":4,\"track\":2,\"list\":\"Waiting\",\"dx\":0,\"dy\":5,\"max\":6,\"shape\":{\"kind\":\"rect\"", html);
      Assert.Contains("{\"type\":\"moving\",\"x\":7,\"y\":8,\"track\":0,\"labelTrack\":1,\"scale\":9,\"shape\":{\"kind\":\"circle\",\"width\":8,\"height\":8,\"color\":\"red\"}}", html);
      Assert.DoesNotContain("\"scene\":{", GetHtml(recorder, null));
    }

    [Fact]
    public void ShapeDependsOnValue() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var recorder = new Recorder(env);
      var value = 1;
      var track = recorder.Track("value", () => value);
      IEnumerable<Event> Change() {
        foreach (var x in new[] { 5, 2, 0 }) {
          yield return env.TimeoutD(1);
          value = x;
        }
      }
      env.Process(Change());
      env.Run();
      var scene = new Scene().Draw(track, x => x == 0 ? null : Shape.Circle(1, x > 3 ? "red" : "green"), 3, 4);
      Assert.Contains("{\"type\":\"drawValue\",\"x\":3,\"y\":4,\"track\":0,\"shapes\":["
        + "{\"kind\":\"circle\",\"width\":2,\"height\":2,\"color\":\"green\",\"label\":true},"
        + "{\"kind\":\"circle\",\"width\":2,\"height\":2,\"color\":\"red\",\"label\":true}],\"states\":[0,1,0,-1]}", GetHtml(recorder, scene));
    }

    [Fact]
    public void SamplesAreAllRecorded() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var recorder = new Recorder(env);
      var monitor = new SampleMonitor();
      monitor.Add(7); // before the recording
      var track = recorder.Track("samples", monitor);
      IEnumerable<Event> Add() {
        monitor.Add(1);
        monitor.Add(1);
        yield return env.TimeoutD(2);
        monitor.Add(1);
        monitor.Active = false;
        monitor.Add(5);
      }
      env.Process(Add());
      env.Run();
      Assert.Equal(new[] { (0.0, 1.0), (0, 1), (2, 1) }, track.Samples.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
      Assert.Contains("\"kind\":\"Samples\",\"values\":[[0,1],[0,1],[2,1]]", GetHtml(recorder, null));
    }

    [Fact]
    public void TimeSeriesIsOnlyRecordedWhenObserved() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      var recorder = new Recorder(env);
      var monitor = new TimeSeriesMonitor(env);
      var track = recorder.Track("monitor", monitor);
      Assert.False(monitor.HasValue);
      IEnumerable<Event> Change() {
        yield return env.TimeoutD(1);
        monitor.UpdateTo(0);
        yield return env.TimeoutD(1);
        monitor.UpdateTo(3);
        yield return env.TimeoutD(1);
        monitor.Active = false;
        yield return env.TimeoutD(1);
        monitor.UpdateTo(4);
        monitor.Active = true;
      }
      env.Process(Change());
      env.Run();
      Assert.True(monitor.HasValue);
      Assert.Equal(new[] { (1.0, 0.0), (2, 3), (3, double.NaN), (4, 4) }, track.Series.Points.Select(x => (env.ToDouble(x.Key - SimTime.Zero), x.Value)));
      Assert.Contains("\"values\":[[1,0],[2,3],[3,null],[4,4]]", GetHtml(recorder, null));
      monitor.Reset();
      Assert.False(monitor.HasValue);
    }

    [Fact]
    public void DashboardRefersToTracks() {
      var env = new Simulation(TimeSpan.FromSeconds(1));
      env.RunD(5);
      var recorder = new Recorder(env);
      var text = recorder.Track("text", () => "x");
      var number = recorder.Track("number", () => (int?)1);
      var store = recorder.Track("store", new Store(env));
      var dashboard = new Dashboard().Line("<a>", number, store).Table("b", store);
      var writer = new StringWriter();
      recorder.WriteHtml(writer, dashboard: dashboard);
      Assert.Contains("\"dashboard\":[{\"type\":\"line\",\"title\":\"\\u003ca\\u003e\",\"tracks\":[1,2]},{\"type\":\"table\",\"title\":\"b\",\"tracks\":[2]}]", writer.ToString());
      Assert.Contains("\"start\":5,", writer.ToString());
      Assert.Throws<ArgumentException>(() => dashboard.Line("text", text));
      Assert.Throws<ArgumentException>(() => dashboard.Table("nothing"));
      Assert.Throws<ArgumentException>(() => dashboard.Line("too many", store, store, store, store, store));
      Assert.Throws<ArgumentException>(() => new Recorder(env).WriteHtml(new StringWriter(), dashboard: dashboard));
    }

    [Fact]
    public void SceneMustUseTracksOfTheRecorder() {
      var env = new Simulation();
      var track = new Recorder(env).Track("tank", new Container(env));
      var file = Path.GetTempFileName();
      try {
        File.WriteAllText(file, "x");
        Assert.Throws<ArgumentException>(() => new Recorder(env).SaveHtml(file, scene: new Scene().Level(track, 0, 0)));
        Assert.Equal("x", File.ReadAllText(file)); // it is not overwritten
      } finally {
        File.Delete(file);
      }
    }
  }

  // The setter that raises PropertyChanged is generated
  public partial class GeneratedTruck : ObservableObject {
    [ObservableProperty]
    public partial double Fuel { get; set; }

    public double Range => Fuel * 10; // is read after a change of Fuel
  }
}
