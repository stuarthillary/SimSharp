#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SimSharp.Tests {
  /// <summary>
  /// Tests canceling the puts and gets of all stores and the container.
  /// </summary>
  public class CancelPutGetTest {
    /// <summary>
    /// Provides the same access to all classes, each has a capacity of 1.
    /// </summary>
    private class Buffer {
      public Simulation Env { get; } = new Simulation();
      public Func<Event> Put { get; }
      public Func<Event> Get { get; }
      public Func<double> Content { get; }
      public TimeSeriesMonitor PutQueueLength { get; }
      public TimeSeriesMonitor GetQueueLength { get; }
      public TimeSeriesMonitor WIP { get; }

      public Buffer(string type) {
        PutQueueLength = new TimeSeriesMonitor(Env);
        GetQueueLength = new TimeSeriesMonitor(Env);
        WIP = new TimeSeriesMonitor(Env);
        switch (type) {
          case nameof(Store):
            var store = new Store(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength, WIP = WIP };
            Put = () => store.Put("item"); Get = () => store.Get(); Content = () => store.Count;
            break;
          case nameof(Stack):
            var stack = new Stack(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength, WIP = WIP };
            Put = () => stack.Put("item"); Get = () => stack.Get(); Content = () => stack.Count;
            break;
          case nameof(FilterStore):
            var filterStore = new FilterStore(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength, WIP = WIP };
            Put = () => filterStore.Put("item"); Get = () => filterStore.Get(); Content = () => filterStore.Count;
            break;
          case nameof(PriorityStore):
            var priorityStore = new PriorityStore(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength, WIP = WIP };
            Put = () => priorityStore.Put("item"); Get = () => priorityStore.Get(); Content = () => priorityStore.Count;
            break;
          case TypedStore:
            var typedStore = new Store<string>(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength, WIP = WIP };
            Put = () => typedStore.Put("item"); Get = () => typedStore.Get(); Content = () => typedStore.Count;
            break;
          case nameof(Container): // does not have WIP
            var container = new Container(Env, 1) { PutQueueLength = PutQueueLength, GetQueueLength = GetQueueLength };
            Put = () => container.Put(1); Get = () => container.Get(1); Content = () => container.Level;
            break;
          default: throw new ArgumentException(type);
        }
      }
    }

    private const string TypedStore = "Store<T>";
    private static readonly string[] types = { nameof(Store), TypedStore, nameof(Stack), nameof(FilterStore), nameof(PriorityStore), nameof(Container) };
    public static IEnumerable<object[]> Types() => types.Select(x => new object[] { x });
    public static IEnumerable<object[]> TypesAndPositions() => types.SelectMany(x => Enumerable.Range(0, 3).Select(p => new object[] { x, p }));

    [Theory]
    [MemberData(nameof(TypesAndPositions))]
    public void TestCancelGet(string type, int position) {
      var buffer = new Buffer(type);
      var gets = Enumerable.Range(0, 3).Select(_ => buffer.Get()).ToList();
      var canceled = gets[position];
      ((IDisposable)canceled).Dispose();
      ((IDisposable)canceled).Dispose(); // has no effect
      Assert.Equal(2, buffer.GetQueueLength.Current);
      if (type != nameof(Container)) Assert.Equal(2, buffer.WIP.Current);

      gets.Remove(canceled);
      foreach (var get in gets) { // the others are served in order
        Assert.Equal(get, gets.First(x => !x.IsTriggered));
        buffer.Put();
        buffer.Env.Run();
        Assert.True(get.IsProcessed);
        Assert.Equal(0, buffer.Content());
      }
      Assert.False(canceled.IsTriggered);
      buffer.Put();
      buffer.Env.Run();
      Assert.Equal(1, buffer.Content());
    }

    [Theory]
    [MemberData(nameof(TypesAndPositions))]
    public void TestCancelPut(string type, int position) {
      var buffer = new Buffer(type);
      buffer.Put(); // the capacity is reached
      var puts = Enumerable.Range(0, 3).Select(_ => buffer.Put()).ToList();
      var canceled = puts[position];
      ((IDisposable)canceled).Dispose();
      ((IDisposable)canceled).Dispose(); // has no effect
      Assert.Equal(2, buffer.PutQueueLength.Current);
      if (type != nameof(Container)) Assert.Equal(3, buffer.WIP.Current);

      puts.Remove(canceled);
      foreach (var put in puts) { // the others are served in order
        Assert.Equal(put, puts.First(x => !x.IsTriggered));
        buffer.Get();
        buffer.Env.Run();
        Assert.True(put.IsProcessed);
        Assert.Equal(1, buffer.Content());
      }
      Assert.False(canceled.IsTriggered);
      buffer.Get();
      buffer.Env.Run();
      Assert.Equal(0, buffer.Content());
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TestDisposeCompleted(string type) {
      var buffer = new Buffer(type);
      var put = buffer.Put();
      ((IDisposable)put).Dispose(); // triggered, but not processed
      Assert.True(put.IsTriggered);
      buffer.Env.Run();
      ((IDisposable)put).Dispose();
      Assert.Equal(1, buffer.Content());

      var get = buffer.Get();
      ((IDisposable)get).Dispose();
      Assert.True(get.IsTriggered);
      buffer.Env.Run();
      ((IDisposable)get).Dispose();
      Assert.Equal(0, buffer.Content());
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TestProcessesStopWaiting(string type) {
      var buffer = new Buffer(type);
      var log = new List<string>();
      buffer.Env.Process(WaitingProcess(buffer.Env, buffer.Get, log, "A", patience: 1));
      var process = buffer.Env.Process(WaitingProcess(buffer.Env, buffer.Get, log, "B", patience: 10));
      buffer.Env.Process(WaitingProcess(buffer.Env, buffer.Get, log, "C", patience: 10));
      buffer.Env.TimeoutD(2).AddCallback(_ => process.Interrupt());
      buffer.Env.TimeoutD(3).AddCallback(_ => buffer.Put());
      buffer.Env.Run();
      Assert.Equal(new[] { "A gave up at 1", "B interrupted at 2", "C served at 3" }, log);
      Assert.Equal(0, buffer.Content());
    }

    private static IEnumerable<Event> WaitingProcess(Simulation env, Func<Event> request, List<string> log, string name, double patience) {
      var req = request();
      using ((IDisposable)req) {
        yield return req | env.TimeoutD(patience);
        if (env.ActiveProcess.HandleFault()) log.Add($"{name} interrupted at {env.NowD}");
        else log.Add($"{name} {(req.IsTriggered ? "served" : "gave up")} at {env.NowD}");
      }
    }

    [Fact]
    public void TestContainerCancelUnblocksOthers() {
      var env = new Simulation();
      var container = new Container(env, capacity: 100, initial: 50);
      var largeGet = container.Get(80);
      var smallGet = container.Get(10);
      Assert.False(smallGet.IsTriggered);
      largeGet.Dispose();
      Assert.True(smallGet.IsTriggered);
      env.Run();
      Assert.Equal(40, container.Level);

      var largePut = container.Put(90);
      var smallPut = container.Put(10);
      Assert.False(smallPut.IsTriggered);
      largePut.Dispose();
      Assert.True(smallPut.IsTriggered);
      env.Run();
      Assert.Equal(50, container.Level);
    }

    [Fact]
    public void TestDisposeWithoutCallback() {
      var env = new Simulation();
      // the constructors without dispose callback remain available for derived classes
      new StorePut(env, _ => { }, "item").Dispose();
      new StoreGet(env, _ => { }).Dispose();
      new FilterStoreGet(env, _ => { }, _ => true).Dispose();
      new ContainerPut(env, _ => { }, 1).Dispose();
      new ContainerGet(env, _ => { }, 1).Dispose();
    }
  }
}
