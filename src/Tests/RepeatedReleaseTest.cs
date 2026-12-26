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
  /// Tests releasing and canceling requests more than once for all resources.
  /// </summary>
  public class RepeatedReleaseTest {
    /// <summary>
    /// Provides the same access to all classes, each has a capacity of 2.
    /// </summary>
    private class Server {
      public Func<Request> Request { get; }
      public Func<Request, Release> Release { get; }
      public Func<int> InUse { get; }
      public Func<int> Remaining { get; }
      public Func<Event> WhenChange { get; }
      public SampleMonitor LeadTime { get; } = new SampleMonitor();
      public SampleMonitor BreakOffTime { get; } = new SampleMonitor();

      public Server(Simulation env, string type) {
        switch (type) {
          case nameof(Resource):
            var res = new Resource(env, 2) { LeadTime = LeadTime, BreakOffTime = BreakOffTime };
            Request = () => res.Request(); Release = r => res.Release(r); WhenChange = () => res.WhenChange();
            InUse = () => res.InUse; Remaining = () => res.Remaining;
            break;
          case nameof(PriorityResource):
            var prio = new PriorityResource(env, 2) { LeadTime = LeadTime, BreakOffTime = BreakOffTime };
            Request = () => prio.Request(); Release = r => prio.Release(r); WhenChange = () => prio.WhenChange();
            InUse = () => prio.InUse; Remaining = () => prio.Remaining;
            break;
          case nameof(PreemptiveResource):
            var pre = new PreemptiveResource(env, 2) { LeadTime = LeadTime, BreakOffTime = BreakOffTime };
            Request = () => pre.Request(); Release = r => pre.Release((PreemptiveRequest)r); WhenChange = () => pre.WhenChange();
            InUse = () => pre.InUse; Remaining = () => pre.Remaining;
            break;
          case nameof(ResourcePool):
            var pool = new ResourcePool(env, new object[] { "a", "b" }) { LeadTime = LeadTime, BreakOffTime = BreakOffTime };
            Request = () => pool.Request(); Release = r => pool.Release(r); WhenChange = () => pool.WhenChange();
            InUse = () => pool.InUse; Remaining = () => pool.Remaining;
            break;
          default: throw new ArgumentException(type);
        }
      }
    }

    public static IEnumerable<object[]> Types =>
      new[] { nameof(Resource), nameof(PriorityResource), nameof(PreemptiveResource), nameof(ResourcePool) }.Select(x => new object[] { x });

    [Theory]
    [MemberData(nameof(Types))]
    public void TestReleaseTwice(string type) {
      var env = new Simulation();
      var server = new Server(env, type);
      var req = server.Request();
      server.Request();
      env.Run();
      server.Release(req);
      env.Run();
      var change = server.WhenChange();
      var again = server.Release(req);
      req.Dispose();
      env.Run();
      Assert.True(again.IsProcessed && again.IsOk);
      Assert.False(change.IsTriggered);
      Assert.Equal(1, server.InUse());
      Assert.Equal(1, server.Remaining());
      Assert.Equal(1, server.LeadTime.Count);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TestReleaseWithinUsing(string type) {
      var env = new Simulation();
      var server = new Server(env, type);
      var finished = 0;
      IEnumerable<Event> Customer() {
        using (var req = server.Request()) {
          yield return req;
          yield return env.TimeoutD(1);
          yield return server.Release(req);
          Assert.True(server.InUse() <= 2);
          yield return env.TimeoutD(1); // others use the resource in the meantime
        }
        finished++;
      }
      for (var i = 0; i < 5; i++) env.Process(Customer());
      env.Run();
      Assert.Equal(5, finished);
      Assert.Equal(4, env.NowD); // served in pairs at 0, 1 and 2, the last one leaves at 4
      Assert.Equal(0, server.InUse());
      Assert.Equal(2, server.Remaining());
      Assert.Equal(5, server.LeadTime.Count);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TestCancelTwice(string type) {
      var env = new Simulation();
      var server = new Server(env, type);
      var first = server.Request();
      server.Request();
      var canceled = server.Request();
      var waiting = server.Request();
      env.Run();
      server.Release(canceled);
      server.Release(canceled); // before the first release has been processed
      env.Run();
      canceled.Dispose();
      server.Release(first);
      env.Run();
      Assert.False(canceled.IsTriggered);
      Assert.True(waiting.IsProcessed);
      Assert.Equal(2, server.InUse());
      Assert.Equal(1, server.BreakOffTime.Count);
      Assert.Equal(1, server.LeadTime.Count);
    }

    [Theory]
    [MemberData(nameof(Types))]
    public void TestReleaseToOtherResourceThrows(string type) {
      var env = new Simulation();
      var server = new Server(env, type);
      var other = new Server(env, type);
      var granted = server.Request();
      server.Request();
      var waiting = server.Request();
      var otherReq = other.Request();
      env.Run();
      Assert.Throws<InvalidOperationException>(() => other.Release(granted));
      Assert.Throws<InvalidOperationException>(() => other.Release(waiting));
      Assert.Equal(2, server.InUse());
      Assert.Equal(1, other.InUse());
      Assert.Equal(1, other.Remaining());
      // both resources can still be used
      other.Release(otherReq);
      server.Release(granted);
      env.Run();
      Assert.Equal(0, other.InUse());
      Assert.True(waiting.IsProcessed);
    }

    [Fact]
    public void TestReleasePreemptedTwice() {
      var env = new Simulation();
      var leadTime = new SampleMonitor();
      var res = new PreemptiveResource(env) { LeadTime = leadTime };
      var low = res.Request(priority: 2);
      env.Run();
      var high = res.Request(priority: 1, preempt: true);
      env.Run();
      Assert.True(low.IsPreempted);
      res.Release(low);
      res.Release(low);
      env.Run();
      Assert.Equal(1, leadTime.Count);
      Assert.Equal(1, res.InUse);
      Assert.True(high.IsProcessed);
    }
  }
}
