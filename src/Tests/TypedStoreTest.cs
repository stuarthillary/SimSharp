#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using SimSharp.Visualization;
using Xunit;
using static SimSharp.Distributions;

namespace SimSharp.Tests {
  /// <summary>
  /// Returns the given numbers one after another.
  /// </summary>
  internal sealed class FixedRandom : IRandom {
    private readonly Queue<double> numbers;
    public FixedRandom(params double[] numbers) { this.numbers = new Queue<double>(numbers); }
    public double NextDouble() => numbers.Dequeue();
    public int Next() => throw new NotSupportedException();
    public int Next(int upperBound) => throw new NotSupportedException();
    public int Next(int lowerBound, int upperBound) => throw new NotSupportedException();
    public void Reinitialise(int seed) => throw new NotSupportedException();
  }

  public class TypedStoreTest {
    // The random numbers for a, b, c, and d lead to the order c, a, d, b
    private static IRandom Random() => new FixedRandom(0.3, 0.9, 0.1, 0.5);
    private static readonly string[] names = { "a", "b", "c", "d" };
    // b and d have the same priority
    private static readonly double[] priorities = { 3, 1, 2, 1 };

    public static IEnumerable<object[]> Orders() {
      yield return new object[] { QueuePolicy.Fifo, "a,b,c,d" };
      yield return new object[] { QueuePolicy.Lifo, "d,c,b,a" };
      yield return new object[] { QueuePolicy.Priority, "b,d,c,a" };
      yield return new object[] { QueuePolicy.Random, "c,a,d,b" };
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void ItemPolicyDefinesTheOrderOfRemoval(QueuePolicy policy, string expected) {
      var env = new Simulation();
      var store = new Store<string>(env, itemPolicy: policy, random: Random());
      for (var i = 0; i < names.Length; i++) store.Put(names[i], itemPriority: priorities[i]);
      Assert.Equal(expected, string.Join(",", store.StoredItems));
      var got = names.Select(_ => store.Get().Value).ToList();
      Assert.Equal(expected, string.Join(",", got));
      Assert.Equal(0, store.Count);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void GetPolicyDefinesWhoIsServedNext(QueuePolicy policy, string expected) {
      var env = new Simulation();
      var store = new Store<int>(env, getPolicy: policy, random: Random());
      var served = new List<string>();
      var track = new Recorder(env).Track("store", store);
      IEnumerable<Event> Getter(string name, double priority) {
        var get = store.Get(priority);
        yield return get;
        Assert.Equal(served.Count, get.Value);
        served.Add(name);
      }
      for (var i = 0; i < names.Length; i++) env.Process(Getter(names[i], priorities[i])).Name = names[i];
      env.RunD(1);
      Assert.Equal(expected, string.Join(",", store.WaitingGets.Select(x => x.Owner.Name)));
      Assert.Equal(expected, string.Join(",", track.GetEntities(StateList.Waiting, env.NowT).Select(x => x.Label)));
      // recording may also start later
      Assert.Equal(expected, string.Join(",", new Recorder(env).Track("store", store).GetEntities(StateList.Waiting, env.NowT).Select(x => x.Label)));
      for (var i = 0; i < names.Length; i++) {
        store.Put(i);
        env.RunD(1);
      }
      Assert.Equal(expected, string.Join(",", served));
      Assert.Empty(track.GetEntities(StateList.Waiting, env.NowT));
      Assert.Empty(track.GetEntities(StateList.Items, env.NowT));
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void PutPolicyDefinesWhichPutIsNext(QueuePolicy policy, string expected) {
      var env = new Simulation();
      // the first put does not wait, but also takes a random number
      var random = new FixedRandom(0, 0.3, 0.9, 0.1, 0.5);
      var store = new Store<string>(env, 1, putPolicy: policy, random: random);
      store.Put("first");
      for (var i = 0; i < names.Length; i++) store.Put(names[i], putPriority: priorities[i]);
      Assert.Equal(expected, string.Join(",", store.WaitingPuts.Select(x => x.Item)));
      var got = new List<string>();
      for (var i = 0; i <= names.Length; i++) {
        got.Add(store.Get().Value);
        env.Run();
      }
      Assert.Equal("first," + expected, string.Join(",", got));
    }

    [Theory]
    [InlineData(QueuePolicy.Fifo)]
    [InlineData(QueuePolicy.Lifo)]
    [InlineData(QueuePolicy.Priority)]
    public void BehavesLikeTheUntypedStores(QueuePolicy policy) {
      // the same random model with both kinds of stores
      string Simulate(Func<Simulation, (Func<int, double, Event> put, Func<Event> get)> create, Func<Event, object> value) {
        var env = new Simulation(randomSeed: 42);
        var (put, get) = create(env);
        var log = new List<string>();
        IEnumerable<Event> Producer(int id) {
          for (var i = 0; i < 50; i++) {
            yield return env.TimeoutD(env.Rand(UNIF(0, 10)));
            yield return put(id * 100 + i, Math.Floor(env.Rand(UNIF(0, 3))));
            log.Add($"put {id * 100 + i} at {env.NowD}");
          }
        }
        IEnumerable<Event> Consumer(int id) {
          while (true) {
            var g = get();
            yield return g;
            log.Add($"{id} got {value(g)} at {env.NowD}");
            yield return env.TimeoutD(env.Rand(UNIF(0, 10)));
          }
        }
        for (var i = 0; i < 3; i++) { env.Process(Producer(i)); env.Process(Consumer(i)); }
        env.Run();
        Assert.Equal(300, log.Count);
        return string.Join("\n", log);
      }

      var expected = Simulate(env => {
        switch (policy) {
          case QueuePolicy.Lifo: var l = new Stack(env, 2); return ((x, p) => l.Put(x), () => l.Get());
          case QueuePolicy.Priority: var q = new PriorityStore(env, 2); return ((x, p) => q.Put(x, p), () => q.Get());
          default: var s = new Store(env, 2); return ((x, p) => s.Put(x), () => s.Get());
        }
      }, x => x.Value);
      var actual = Simulate(env => {
        var s = new Store<int>(env, 2, policy);
        return ((x, p) => s.Put(x, p), () => s.Get());
      }, x => ((StoreGet<int>)x).Value);
      Assert.Equal(expected, actual);
    }

    [Fact]
    public void ValueIsOnlyAvailableWhenAnItemWasObtained() {
      var env = new Simulation();
      var store = new Store<int>(env);
      var get = store.Get();
      Assert.Throws<InvalidOperationException>(() => get.Value);
      var put = store.Put(5);
      env.Run();
      Assert.Equal(5, get.Value);
      Assert.Equal(5, ((Event)get).Value);
      Assert.Equal(5, put.Item);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void CanceledGetsAndPutsAreSkipped(QueuePolicy policy, string expected) {
      var env = new Simulation();
      var order = expected.Split(',');
      var store = new Store<string>(env, 1, getPolicy: policy, random: Random());
      var gets = names.Select((x, i) => store.Get(priorities[i])).ToList();
      StoreGet<string> GetOf(string name) => gets[Array.IndexOf(names, name)];
      // cancel the one that is next and one from the middle
      GetOf(order[0]).Dispose();
      GetOf(order[2]).Dispose();
      foreach (var name in new[] { order[1], order[3] }) {
        store.Put(name);
        env.Run();
        Assert.Equal(name, GetOf(name).Value);
      }
      Assert.False(GetOf(order[0]).IsTriggered || GetOf(order[2]).IsTriggered);
      Assert.Empty(store.WaitingGets);

      store = new Store<string>(env, 1, putPolicy: policy, random: new FixedRandom(0, 0.3, 0.9, 0.1, 0.5));
      store.Put("first");
      var puts = names.Select((x, i) => store.Put(x, putPriority: priorities[i])).ToList();
      puts[Array.IndexOf(names, order[0])].Dispose();
      puts[Array.IndexOf(names, order[2])].Dispose();
      var got = new List<string>();
      for (var i = 0; i < 3; i++) {
        got.Add(store.Get().Value);
        env.Run();
      }
      Assert.Equal(new[] { "first", order[1], order[3] }, got);
      Assert.Equal(0, store.Count);
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void FilterObtainsTheFirstMatchAccordingToTheItemPolicy(QueuePolicy policy, string expected) {
      var env = new Simulation();
      var order = expected.Split(',');
      var store = new Store<string>(env, itemPolicy: policy, random: Random());
      for (var i = 0; i < names.Length; i++) store.Put(names[i], itemPriority: priorities[i]);
      var track = new Recorder(env).Track("store", store);
      // the second and the last would match
      Assert.Equal(order[1], store.Get(x => x == order[1] || x == order[3]).Value);
      Assert.Equal(new[] { order[0], order[2], order[3] }, store.StoredItems);
      Assert.Equal(store.StoredItems, track.GetEntities(StateList.Items, env.NowT).Select(x => x.Label));
      Assert.True(store.IsAvailable(x => x == order[3]));
      Assert.False(store.IsAvailable(x => x == order[1]));
    }

    [Theory]
    [MemberData(nameof(Orders))]
    public void FilteredGetsAreServedAccordingToTheGetPolicy(QueuePolicy policy, string expected) {
      var env = new Simulation();
      var order = expected.Split(',');
      var store = new Store<int>(env, getPolicy: policy, random: Random());
      var gets = names.Select((name, i) => name == order[0] ? store.Get(x => x < 0, priorities[i])
        : name == order[2] ? store.Get(priorities[i]) : store.Get(x => x > 10, priorities[i])).ToList();
      StoreGet<int> GetOf(int position) => gets[Array.IndexOf(names, order[position])];
      store.Put(20);
      env.Run();
      Assert.Equal(20, GetOf(1).Value); // the first one does not match and is skipped
      store.Put(5);
      env.Run();
      Assert.Equal(5, GetOf(2).Value); // accepts any item
      store.Put(6);
      env.Run();
      Assert.Equal(1, store.Count); // nobody wants this item
      GetOf(0).Dispose();
      store.Put(30);
      env.Run();
      Assert.Equal(30, GetOf(3).Value);
      Assert.Equal(new[] { 6 }, store.StoredItems);
      Assert.Empty(store.WaitingGets);
      Assert.False(GetOf(0).IsTriggered);
    }

    [Fact]
    public void FilteredGetMakesRoomForWaitingPuts() {
      var env = new Simulation();
      var store = new Store<int>(env, 2);
      store.Put(1); store.Put(2);
      var put = store.Put(3);
      var get3 = store.Get(x => x == 3);
      env.Run();
      Assert.False(put.IsTriggered || get3.IsTriggered); // items that do not match use up the capacity
      Assert.Equal(2, store.Get(x => x == 2).Value);
      env.Run();
      Assert.Equal(3, get3.Value);
      Assert.Equal(new[] { 1 }, store.StoredItems);
      Assert.Equal(1, store.Get(null).Value);
    }

    [Fact]
    public void FilteringBehavesLikeTheFilterStore() {
      string Simulate(Func<Simulation, (Func<int, Event> put, Func<Func<int, bool>, Event> get, Func<int> count)> create, Func<Event, object> value) {
        var env = new Simulation(randomSeed: 42);
        var (put, get, count) = create(env);
        var log = new List<string>();
        IEnumerable<Event> Producer(int id) {
          for (var i = 0; i < 50; i++) {
            yield return env.TimeoutD(env.Rand(UNIF(0, 10)));
            yield return put(id * 100 + i);
            log.Add($"put {id * 100 + i} at {env.NowD}");
          }
        }
        IEnumerable<Event> Consumer(int id) {
          while (true) {
            // the last consumer accepts any item
            var g = get(id == 3 ? (Func<int, bool>)null : x => x % 3 == id);
            yield return g;
            log.Add($"{id} got {value(g)} at {env.NowD}, {count()} left");
            yield return env.TimeoutD(env.Rand(UNIF(0, 12)));
          }
        }
        for (var i = 0; i < 3; i++) env.Process(Producer(i));
        for (var i = 0; i < 4; i++) env.Process(Consumer(i));
        env.Run();
        Assert.Equal(300, log.Count);
        return string.Join("\n", log);
      }

      var expected = Simulate(env => {
        var s = new FilterStore(env, 5);
        return (x => s.Put(x), f => f == null ? s.Get() : s.Get(x => f((int)x)), () => s.Count);
      }, x => x.Value);
      var actual = Simulate(env => {
        var s = new Store<int>(env, 5);
        return (x => s.Put(x), f => s.Get(f), () => s.Count);
      }, x => ((StoreGet<int>)x).Value);
      Assert.Equal(expected, actual);
    }

    [Fact]
    public void EqualItemsAreStoredIndividually() {
      var env = new Simulation();
      var store = new Store<string>(env, new[] { "x", "x" }, 3, QueuePolicy.Lifo);
      var track = new Recorder(env).Track("store", store);
      store.Put("x");
      Assert.Equal(3, track.GetEntities(StateList.Items, env.NowT).Count);
      store.Get();
      Assert.Equal(2, store.Count);
      Assert.Equal(2, track.GetEntities(StateList.Items, env.NowT).Count);
    }

    [Fact]
    public void MonitorsAreUpdated() {
      var env = new Simulation();
      var utilization = new TimeSeriesMonitor(env);
      var store = new Store<int>(env, 2) {
        Utilization = utilization, LeadTime = new SampleMonitor(),
        PutWaitingTime = new SampleMonitor(), GetWaitingTime = new SampleMonitor()
      };
      IEnumerable<Event> Model() {
        store.Put(1); store.Put(2); store.Put(3);
        Assert.Equal(1, utilization.Current);
        yield return env.TimeoutD(4);
        yield return store.Get();
        yield return store.Get();
        yield return store.Get();
        var get = store.Get();
        yield return env.TimeoutD(2);
        store.Put(4);
        yield return get;
      }
      env.Process(Model());
      env.Run();
      Assert.Equal(8, store.LeadTime.Sum); // 4 + 4 + 0 + 0
      Assert.Equal(4, store.PutWaitingTime.Sum);
      Assert.Equal(2, store.GetWaitingTime.Sum);
      Assert.Equal(0, utilization.Current);
    }

    [Fact]
    public void WhenEventsAreTriggered() {
      var env = new Simulation();
      var store = new Store<int>(env, 2);
      Assert.True(store.WhenEmpty().IsTriggered);
      Event any = store.WhenAny(), isNew = store.WhenNew(), full = store.WhenFull(), change = store.WhenChange();
      Assert.DoesNotContain(new[] { any, isNew, full, change }, x => x.IsTriggered);
      store.Put(1);
      Assert.True(any.IsTriggered && isNew.IsTriggered && change.IsTriggered);
      Assert.False(full.IsTriggered);
      store.Put(2);
      Assert.True(full.IsTriggered);
      Event empty = store.WhenEmpty();
      change = store.WhenChange();
      store.Get();
      Assert.True(change.IsTriggered);
      Assert.False(empty.IsTriggered);
      store.Get();
      Assert.True(empty.IsTriggered);
    }

    [Fact]
    public void InvalidArgumentsAreRejected() {
      var env = new Simulation();
      Assert.Throws<ArgumentException>(() => new Store<int>(env, 0));
      Assert.Throws<ArgumentException>(() => new Store<int>(env, new[] { 1, 2 }, 1));
      Assert.Throws<ArgumentException>(() => new Store<string>(env, new string[] { null }));
      Assert.Throws<ArgumentNullException>(() => new Store<int>(env, itemPolicy: QueuePolicy.Random));
      Assert.Throws<ArgumentOutOfRangeException>(() => new Store<int>(env, getPolicy: (QueuePolicy)4));
      var store = new Store<string>(env);
      Assert.Throws<ArgumentNullException>(() => store.Put(null));
      Assert.Throws<ArgumentException>(() => store.Put("a", double.NaN));
      Assert.Throws<ArgumentException>(() => store.Get(double.NaN));
      Assert.Equal(0, store.Count);
      Assert.Empty(store.WaitingGets);
    }
  }
}
