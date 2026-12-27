#region License Information
/*
 * This file is part of SimSharp which is licensed under the MIT license.
 * See the LICENSE file in the project root for more information.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;

namespace SimSharp {
  /// <summary>
  /// A PreemptiveResource is similar to a <see cref="PriorityResource"/>. However,
  /// it may be possible to interrupt a lower-priority user and hand over the resource.
  /// 
  /// PreemptiveResource holds a fixed amount of anonymous entities.
  /// Requests are processed in this order: priority, time, preemption, and finally FIFO.
  /// Releases are processed in FIFO order (usually no simulation time passes for a Release).
  /// </summary>
  /// <remarks>
  /// Working with PreemptiveResource, a process holding a request must always call
  /// <see cref="Process.HandleFault"/> after yielding an event and handle a potential
  /// interruption.
  /// </remarks>
  public class PreemptiveResource : IObservableResource {

    public int Capacity { get; protected set; }

    public int InUse { get { return Users.Count; } }

    public int Remaining { get { return Capacity - InUse; } }

    /// <inheritdoc/>
    public IEnumerable<Request> WaitingRequests { get { return RequestQueue.InOrder(); } }

    /// <inheritdoc/>
    public IEnumerable<Request> ActiveRequests { get { return Users.Select(x => x); } }

    protected Simulation Environment { get; private set; }

    protected SimplePriorityQueue<PreemptiveRequest> RequestQueue { get; private set; }
    protected Queue<Release> ReleaseQueue { get; private set; }
    protected HashSet<PreemptiveRequest> Users { get; private set; }
    protected List<Event> WhenAnyQueue { get; private set; }
    protected List<Event> WhenFullQueue { get; private set; }
    protected List<Event> WhenEmptyQueue { get; private set; }
    protected List<Event> WhenChangeQueue { get; private set; }

    public ITimeSeriesMonitor Utilization { get; set; }
    public ITimeSeriesMonitor WIP { get; set; }
    public ITimeSeriesMonitor QueueLength { get; set; }
    public ISampleMonitor LeadTime { get; set; }
    public ISampleMonitor WaitingTime { get; set; }
    public ISampleMonitor BreakOffTime { get; set; }
    /// <summary>
    /// For each preempted request, the time that it had been using the resource until it was preempted.
    /// This does not include the time that it had to wait for the resource.
    /// </summary>
    public ISampleMonitor InterruptTime { get; set; }

    /// <inheritdoc/>
    public event EventHandler<StateChange> Changed;

    /// <inheritdoc/>
    public IEnumerable<StateChange> CurrentState {
      get {
        return RequestQueue.InOrder().Select(x => StateChange.Join(StateList.Waiting, x, priority: x.Priority))
          .Concat(Users.Select(x => StateChange.Join(StateList.Active, x)));
      }
    }

    /// <summary>
    /// Raises <see cref="Changed"/>. Derived classes have to call this if they change the lists on their own.
    /// </summary>
    protected virtual void OnChanged(StateChange change) {
      Changed?.Invoke(this, change);
    }

    public PreemptiveResource(Simulation environment, int capacity = 1) {
      if (capacity <= 0) throw new ArgumentException("Capacity must be > 0.", "capacity");
      Environment = environment;
      Capacity = capacity;
      RequestQueue = new SimplePriorityQueue<PreemptiveRequest>(PreemptiveRequest.CompareInQueue);
      ReleaseQueue = new Queue<Release>();
      Users = new HashSet<PreemptiveRequest>();
      WhenAnyQueue = new List<Event>();
      WhenFullQueue = new List<Event>();
      WhenEmptyQueue = new List<Event>();
      WhenChangeQueue = new List<Event>();
    }

    public virtual PreemptiveRequest Request(double priority = 1, bool preempt = false) {
      return Enqueue(new PreemptiveRequest(Environment, TriggerRelease, DisposeCallback, priority, preempt) { Resource = this });
    }

    /// <summary>
    /// Requests the resource again after it was lost to a more important request.
    /// </summary>
    /// <remarks>
    /// The new request keeps the place of the preempted one, i.e., it is served before all requests
    /// of the same priority that were made later. It does not take the resource from any of these. The monitors treat it like any other request.
    /// </remarks>
    /// <param name="priority">The priority of the new request (smaller value = higher priority).</param>
    /// <param name="preempt">Whether the new request may take the resource from a less important one.</param>
    /// <param name="preempted">The request that was preempted.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="preempted"/> was not preempted.</exception>
    /// <exception cref="InvalidOperationException">Thrown when <paramref name="preempted"/> was made to a different resource.</exception>
    public virtual PreemptiveRequest Request(double priority, bool preempt, PreemptiveRequest preempted) {
      if (preempted == null) throw new ArgumentNullException(nameof(preempted));
      preempted.EnsureRequestedFrom(this);
      if (!preempted.IsPreempted) throw new ArgumentException("The request was not preempted.", nameof(preempted));
      var request = new PreemptiveRequest(Environment, TriggerRelease, DisposeCallback, priority, preempt) { Resource = this };
      request.TakePlaceOf(preempted);
      return Enqueue(request);
    }

    private PreemptiveRequest Enqueue(PreemptiveRequest request) {
      RequestQueue.Enqueue(request);
      OnChanged(StateChange.Join(StateList.Waiting, request, priority: request.Priority));
      TriggerRequest();
      return request;
    }

    /// <summary>
    /// Returns what the request has obtained, or cancels the request if it is still waiting.
    /// </summary>
    /// <remarks>
    /// Releasing a request again has no effect, so it may be released within a using block.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the request was made to a different resource.</exception>
    public virtual Release Release(PreemptiveRequest request) {
      request.EnsureRequestedFrom(this);
      var release = new Release(Environment, request, TriggerRequest);
      ReleaseQueue.Enqueue(release);
      TriggerRelease();
      return release;
    }

    public virtual Event WhenAny() {
      var whenAny = new Event(Environment);
      WhenAnyQueue.Add(whenAny);
      TriggerWhenAny();
      return whenAny;
    }

    public virtual Event WhenFull() {
      var whenFull = new Event(Environment);
      WhenFullQueue.Add(whenFull);
      TriggerWhenFull();
      return whenFull;
    }

    public virtual Event WhenEmpty() {
      var whenEmpty = new Event(Environment);
      WhenEmptyQueue.Add(whenEmpty);
      TriggerWhenEmpty();
      return whenEmpty;
    }

    public virtual Event WhenChange() {
      var whenChange = new Event(Environment);
      WhenChangeQueue.Add(whenChange);
      return whenChange;
    }

    protected void DisposeCallback(Event @event) {
      var request = @event as PreemptiveRequest;
      if (request != null) Release(request);
    }

    protected virtual void DoRequest(PreemptiveRequest request) {
      if (Users.Count >= Capacity && request.Preempt) {
        // Check if we can preempt another process
        // The least important user is the one that would be served last
        var preempt = Users.Aggregate((max, x) => PreemptiveRequest.CompareInQueue(x, max) >= 0 ? x : max);
        if (request.CanPreempt(preempt)) {
          var usageSince = preempt.UsageSinceT.Value; // all users have been granted the resource
          InterruptTime?.Add(Environment.ToDouble(Environment.NowT - usageSince));
          preempt.IsPreempted = true;
          Users.Remove(preempt);
          OnChanged(StateChange.Leave(StateList.Active, preempt));
          preempt.Owner?.Interrupt(new Preempted(Environment, request.Owner, usageSince));
        }
      }
      if (Users.Count < Capacity) {
        WaitingTime?.Add(Environment.ToDouble(Environment.NowT - request.TimeT));
        Users.Add(request);
        request.Succeed();
        OnChanged(StateChange.Join(StateList.Active, request));
      }
    }

    protected virtual void DoRelease(Release release) {
      var req = (PreemptiveRequest)release.Request;
      if (Users.Remove(req)) OnChanged(StateChange.Leave(StateList.Active, req));
      else if (!req.IsPreempted)
        throw new InvalidOperationException("Released request does not have a user.");
      LeadTime?.Add(Environment.ToDouble(Environment.NowT - release.Request.TimeT));
      release.Succeed();
    }

    protected virtual void TriggerRequest(Event @event = null) {
      while (RequestQueue.Count > 0) {
        var request = RequestQueue.First;
        DoRequest(request);
        if (request.IsTriggered) {
          RequestQueue.Dequeue();
          OnChanged(StateChange.Leave(StateList.Waiting, request));
          TriggerWhenEmpty();
          TriggerWhenChange();
        } else break;
      }
      Utilization?.UpdateTo(InUse / (double)Capacity);
      WIP?.UpdateTo(InUse + RequestQueue.Count);
      QueueLength?.UpdateTo(RequestQueue.Count);
    }

    protected virtual void TriggerRelease(Event @event = null) {
      while (ReleaseQueue.Count > 0) {
        var release = ReleaseQueue.Peek();
        if (release.Request.IsReleased) {
          release.Succeed(); // there is nothing left to release
          ReleaseQueue.Dequeue();
        } else if (release.Request.IsAlive) {
          if (!RequestQueue.TryRemove((PreemptiveRequest)release.Request))
            throw new InvalidOperationException("Failed to cancel a request.");
          OnChanged(StateChange.Leave(StateList.Waiting, release.Request));
          BreakOffTime?.Add(Environment.ToDouble(Environment.NowT - release.Request.TimeT));
          release.Request.IsReleased = true;
          release.Succeed();
          ReleaseQueue.Dequeue();
        } else {
          DoRelease(release);
          if (release.IsTriggered) {
            release.Request.IsReleased = true;
            ReleaseQueue.Dequeue();
            TriggerWhenAny();
            TriggerWhenFull();
            TriggerWhenChange();
          } else break;
        }
      }
      Utilization?.UpdateTo(InUse / (double)Capacity);
      WIP?.UpdateTo(InUse + RequestQueue.Count);
      QueueLength?.UpdateTo(RequestQueue.Count);
    }

    protected virtual void TriggerWhenAny() {
      if (Remaining > 0) {
        if (WhenAnyQueue.Count == 0) return;
        foreach (var evt in WhenAnyQueue)
          evt.Succeed();
        WhenAnyQueue.Clear();
      }
    }

    protected virtual void TriggerWhenFull() {
      if (InUse == 0) {
        if (WhenFullQueue.Count == 0) return;
        foreach (var evt in WhenFullQueue)
          evt.Succeed();
        WhenFullQueue.Clear();
      }
    }

    protected virtual void TriggerWhenEmpty() {
      if (Remaining == 0) {
        if (WhenEmptyQueue.Count == 0) return;
        foreach (var evt in WhenEmptyQueue)
          evt.Succeed();
        WhenEmptyQueue.Clear();
      }
    }

    protected virtual void TriggerWhenChange() {
      if (WhenChangeQueue.Count == 0) return;
      foreach (var evt in WhenChangeQueue)
        evt.Succeed();
      WhenChangeQueue.Clear();
    }
  }
}
